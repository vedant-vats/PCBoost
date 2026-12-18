using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PCBoost.Core;

public enum SettingId { PowerPlan, GameMode, GpuScheduling, MemoryIntegrity }

/// <summary>Reads and writes the Windows settings PCBoost manages. Values are opaque strings that can be stored and restored.</summary>
public interface ISystemSettings
{
    string? Read(SettingId id);
    bool IsOn(SettingId id);
    void Turn(SettingId id, bool on);
    void Restore(SettingId id, string? value);
    string ActivePlanName();
}

public interface IRegistry
{
    object? Get(RegistryHive hive, string key, string name);
    /// <summary>Writes a DWORD, or deletes the value when <paramref name="value"/> is null.</summary>
    void SetDword(RegistryHive hive, string key, string name, int? value);
}

public sealed class WindowsRegistry : IRegistry
{
    public object? Get(RegistryHive hive, string key, string name)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var k = root.OpenSubKey(key);
        return k?.GetValue(name);
    }

    public void SetDword(RegistryHive hive, string key, string name, int? value)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        if (value is null)
        {
            using var existing = root.OpenSubKey(key, writable: true);
            existing?.DeleteValue(name, throwOnMissingValue: false);
            return;
        }
        using var k = root.CreateSubKey(key);
        k.SetValue(name, value.Value, RegistryValueKind.DWord);
    }
}

/// <param name="registry">Where the settings live.</param>
/// <param name="runPowercfg">Runs powercfg with the given arguments.</param>
/// <param name="onAcPower">True when the PC is plugged in (or has no battery).</param>
/// <param name="integrityRunning">Whether Memory Integrity is running now, or null when unknown.</param>
public sealed partial class WindowsSettings(
    IRegistry registry, Func<string[], CommandResult> runPowercfg, Func<bool> onAcPower, Func<bool?> integrityRunning) : ISystemSettings
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid UltimateTemplate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
    /// <summary>Fixed ID for the Ultimate plan PCBoost adds, so it can be found and removed in any display language.</summary>
    public static readonly Guid UltimateCopy = new("5c1f0d3e-7a52-4c0b-9d64-2b8e1f6a9c10");
    public static readonly Guid BestPerformanceOverlay = new("ded574b5-45a0-4f42-8737-46345c09c238");

    const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";

    static (RegistryHive Hive, string Key, string Name, int On, int Off) Location(SettingId id) => id switch
    {
        SettingId.GameMode => (RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 0),
        SettingId.GpuScheduling => (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, 1),
        SettingId.MemoryIntegrity => (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    public string? Read(SettingId id)
    {
        if (id == SettingId.PowerPlan) return $"{ActiveScheme()};{Overlay()}";
        var l = Location(id);
        return registry.Get(l.Hive, l.Key, l.Name) is int v ? v.ToString(CultureInfo.InvariantCulture) : null;
    }

    public bool IsOn(SettingId id)
    {
        if (id == SettingId.PowerPlan)
        {
            var active = ActiveScheme();
            return Plans().Any(p => p.Id == active && IsUltimate(p)) || (active == Balanced && Overlay() == BestPerformanceOverlay);
        }
        var value = Read(id);
        if (value is null)
            return id switch
            {
                SettingId.GameMode => true, // on until someone turns it off
                SettingId.MemoryIntegrity => integrityRunning() == true, // Windows can turn it on without saving a value
                _ => false,
            };
        return value == Location(id).On.ToString(CultureInfo.InvariantCulture);
    }

    public void Turn(SettingId id, bool on)
    {
        if (id == SettingId.PowerPlan)
        {
            if (on) UseFastestPlan(); else ApplyPower(Balanced, Guid.Empty);
            return;
        }
        var l = Location(id);
        registry.SetDword(l.Hive, l.Key, l.Name, on ? l.On : l.Off);
    }

    public void Restore(SettingId id, string? value)
    {
        if (id == SettingId.PowerPlan)
        {
            var parts = (value ?? "").Split(';');
            if (!Guid.TryParse(parts[0], out var scheme))
                throw new InvalidOperationException("The saved power plan is not valid.");
            var overlay = parts.Length > 1 && Guid.TryParse(parts[1], out var o) ? o : Guid.Empty;
            ApplyPower(scheme, overlay);
            if (scheme != UltimateCopy && Plans().Any(p => p.Id == UltimateCopy))
                runPowercfg(["/delete", UltimateCopy.ToString()]);
            return;
        }
        int? number = null;
        if (value is not null)
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 2)
                throw new InvalidOperationException("The saved value is not valid.");
            number = n;
        }
        var l = Location(id);
        registry.SetDword(l.Hive, l.Key, l.Name, number);
    }

    public string ActivePlanName()
    {
        var active = ActiveScheme();
        var name = Plans().FirstOrDefault(p => p.Id == active).Name ?? "Unknown";
        return active == Balanced && Overlay() == BestPerformanceOverlay ? $"{name}, best performance mode" : name;
    }

    void UseFastestPlan()
    {
        var ultimate = Plans().FirstOrDefault(IsUltimate).Id;
        if (ultimate == Guid.Empty)
        {
            runPowercfg(["-duplicatescheme", UltimateTemplate.ToString(), UltimateCopy.ToString()]);
            ultimate = Plans().FirstOrDefault(IsUltimate).Id;
        }
        if (ultimate != Guid.Empty)
        {
            runPowercfg(["/setactive", ultimate.ToString()]);
            if (ActiveScheme() == ultimate) return;
        }
        // Many laptops only allow Balanced plus a power mode.
        ApplyPower(Balanced, BestPerformanceOverlay);
    }

    void ApplyPower(Guid scheme, Guid overlay)
    {
        // Windows applies the power mode to the current power source, and the saved value is the plugged-in one.
        var changeOverlay = Overlay() != overlay;
        if (changeOverlay && !onAcPower())
            throw new InvalidOperationException("Plug in your PC first. Windows keeps a separate power mode for battery.");

        if (ActiveScheme() != scheme)
        {
            Check(runPowercfg(["/setactive", scheme.ToString()]), "Windows didn't accept the power plan.");
            if (ActiveScheme() != scheme) throw new InvalidOperationException("Windows didn't switch the power plan.");
        }
        if (changeOverlay)
            Check(runPowercfg(["/overlaysetactive", overlay.ToString()]), "Windows didn't accept the power mode.");
    }

    static void Check(CommandResult r, string message)
    {
        if (r.ExitCode != 0) throw new InvalidOperationException(message);
    }

    static bool IsUltimate((Guid Id, string Name) p) =>
        p.Id == UltimateTemplate || p.Id == UltimateCopy || p.Name == "Ultimate Performance";

    Guid ActiveScheme() =>
        Guid.TryParse(GuidPattern().Match(runPowercfg(["/getactivescheme"]).Output).Value, out var g)
            ? g : throw new InvalidOperationException("Couldn't read the current power plan.");

    Guid Overlay() =>
        registry.Get(RegistryHive.LocalMachine, PowerKey, "ActiveOverlayAcPowerScheme") is string s && Guid.TryParse(s, out var g)
            ? g : Guid.Empty;

    List<(Guid Id, string Name)> Plans()
    {
        var plans = new List<(Guid, string)>();
        foreach (var line in runPowercfg(["/list"]).Output.Split('\n'))
        {
            var m = GuidPattern().Match(line);
            if (!m.Success) continue;
            int open = line.IndexOf('(', m.Index), close = line.LastIndexOf(')');
            plans.Add((Guid.Parse(m.Value), open >= 0 && close > open ? line[(open + 1)..close] : ""));
        }
        return plans;
    }

    [GeneratedRegex("[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();
}
