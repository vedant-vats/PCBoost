using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;

namespace PCBoost.Core;

public sealed record GpuReading(double? Temperature, double? Watts, double? ClockMhz);
public sealed record AppMemory(string Name, long Bytes);

public static partial class SystemInfo
{
    public static DateTimeOffset BootTime => DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

    public static string Cpu() => Query(@"root\cimv2", "SELECT Name FROM Win32_Processor", "Name").FirstOrDefault()?.ToString()?.Trim() ?? "Unknown";
    public static string Gpus() => string.Join(", ", Query(@"root\cimv2", "SELECT Name FROM Win32_VideoController", "Name"));

    /// <summary>Whether Memory Integrity is running now. Null when Windows doesn't say.</summary>
    public static bool? MemoryIntegrityRunning()
    {
        try
        {
            return Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT * FROM Win32_DeviceGuard", "SecurityServicesRunning")
                .OfType<uint[]>().Any(s => s.Contains(2u));
        }
        catch (ManagementException) { return null; }
    }

    public static IReadOnlyList<string> StartupApps() =>
        [.. Query(@"root\cimv2", "SELECT Name FROM Win32_StartupCommand", "Name").Select(n => n.ToString()!).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];

    public static IReadOnlyList<AppMemory> TopApps(int count)
    {
        var all = new List<AppMemory>();
        foreach (var p in Process.GetProcesses())
            using (p) all.Add(new(p.ProcessName, p.WorkingSet64));
        return [.. all.OrderByDescending(a => a.Bytes).Take(count)];
    }

    /// <summary>Null when there's no NVIDIA driver or it doesn't answer.</summary>
    public static GpuReading? Gpu()
    {
        if (!Commands.Exists("nvidia-smi.exe")) return null;
        var r = Commands.Run("nvidia-smi.exe", "--query-gpu=temperature.gpu,power.draw,clocks.gr", "--format=csv,noheader,nounits");
        return r.ExitCode == 0 ? ParseGpu(r.Output) : null;
    }

    public static GpuReading? ParseGpu(string csv)
    {
        var parts = csv.Split('\n')[0].Split(',');
        return parts.Length < 3 ? null : new(Number(parts[0]), Number(parts[1]), Number(parts[2]));
        static double? Number(string s) => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    public static (long Total, long Available) Memory()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref m) ? ((long)m.Total, (long)m.Available) : (0, 0);
    }

    public static bool OnAcPower() => !GetSystemPowerStatus(out var s) || s.AcLine != 0;

    /// <summary>True when someone else is signed in, which happens after typing another account's admin password.</summary>
    public static bool RunsAsAnotherUser()
    {
        if (!WTSQuerySessionInformation(0, -1, 5 /* user name */, out var text, out _)) return false;
        try { return Marshal.PtrToStringUni(text) is { Length: > 0 } name && !name.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase); }
        finally { WTSFreeMemory(text); }
    }

    static List<object> Query(string scope, string query, string property)
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var results = searcher.Get();
        var values = new List<object>();
        foreach (var item in results)
            using (item) if (item[property] is { } v) values.Add(v);
        return values;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus { public uint Length, Load; public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended; }

    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, Saver; public int LifeTime, FullLifeTime; }

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);

    [LibraryImport("wtsapi32", EntryPoint = "WTSQuerySessionInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformation(nint server, int session, int infoClass, out nint buffer, out int bytes);

    [LibraryImport("wtsapi32")]
    private static partial void WTSFreeMemory(nint memory);
}
