using Microsoft.Win32;
using PCBoost.Core;

namespace PCBoost.Tests;

public sealed class FakeRegistry : IRegistry
{
    public Dictionary<string, object> Values { get; } = [];
    static string Path(RegistryHive hive, string key, string name) => $@"{hive}\{key}\{name}";
    public object? Get(RegistryHive hive, string key, string name) => Values.GetValueOrDefault(Path(hive, key, name));
    public void SetDword(RegistryHive hive, string key, string name, int? value)
    {
        if (value is null) Values.Remove(Path(hive, key, name)); else Values[Path(hive, key, name)] = value.Value;
    }
}

/// <summary>Pretends to be powercfg. Nothing on the real PC changes.</summary>
public sealed class FakePowercfg(FakeRegistry registry)
{
    const string OverlayPath = @"LocalMachine\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\ActiveOverlayAcPowerScheme";
    public Dictionary<Guid, string> Plans { get; } = new() { [WindowsSettings.Balanced] = "Balanced" };
    public Guid Active { get; set; } = WindowsSettings.Balanced;
    public bool AllowUltimate { get; set; } = true;
    public string UltimateName { get; set; } = "Ultimate Performance";
    public string? Overlay => registry.Values.GetValueOrDefault(OverlayPath) as string;

    public CommandResult Run(string[] args)
    {
        switch (args[0])
        {
            case "/getactivescheme": return new(0, $"Power Scheme GUID: {Active}  ({Plans[Active]})");
            case "/list": return new(0, string.Join("\r\n", Plans.Select(p => $"GUID: {p.Key}  ({p.Value}){(p.Key == Active ? " *" : "")}")));
            case "-duplicatescheme" when AllowUltimate: Plans[Guid.Parse(args[2])] = UltimateName; return new(0, "");
            case "/setactive" when Plans.ContainsKey(Guid.Parse(args[1])): Active = Guid.Parse(args[1]); return new(0, "");
            case "/overlaysetactive": registry.Values[OverlayPath] = args[1]; return new(0, "");
            case "/delete": Plans.Remove(Guid.Parse(args[1])); return new(0, "");
            default: return new(1, "");
        }
    }
}
