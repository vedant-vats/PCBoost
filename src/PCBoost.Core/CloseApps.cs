using System.ComponentModel;
using System.Diagnostics;

namespace PCBoost.Core;

public static class CloseApps
{
    public static readonly string[] Defaults = ["OneDrive", "ms-teams", "Teams", "Widgets", "PhoneExperienceHost"];

    // Ending any of these signs the user out or crashes Windows.
    static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
        "dwm", "explorer", "fontdrvhost", "sihost", "PCBoost",
    };

    /// <summary>Cleans up a typed app name. Returns null with a reason when it can't be used.</summary>
    public static string? Normalize(string input, out string? problem)
    {
        var name = input.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        problem = name.Length == 0 ? "Type an app name."
            : name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Use the process name, for example Discord."
            : Blocked.Contains(name) ? $"{name} can't be on the list, because closing it would disrupt Windows or PCBoost."
            : null;
        return problem is null ? name : null;
    }

    /// <summary>Closes the listed apps and returns the names that were running and are now closed.</summary>
    public static IReadOnlyList<string> Close(IEnumerable<string> names)
    {
        var closed = new List<string>();
        foreach (var raw in names)
        {
            if (Normalize(raw, out _) is not { } name) continue;
            var any = false;
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    try { p.Kill(); any |= p.WaitForExit(3000); }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
                }
            }
            if (any) closed.Add(name);
        }
        return closed;
    }
}
