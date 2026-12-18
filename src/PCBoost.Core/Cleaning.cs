using System.Management;
using System.Runtime.InteropServices;

namespace PCBoost.Core;

public enum CleanGroup { Files, AskFirst }
public enum CleanAction { Folders, WindowsUpdate, DeliveryOptimization, RecycleBin, ComponentCleanup, Trim }

/// <param name="Title">Name shown in the list.</param>
/// <param name="Description">What gets removed.</param>
/// <param name="Action">How it's cleaned.</param>
/// <param name="Group">Whether it's ticked by default or asks first.</param>
/// <param name="Folders">Folders that are emptied.</param>
/// <param name="Warning">What the user must agree to before this runs. Null when no extra question is needed.</param>
public sealed record CleanItem(
    string Title, string Description, CleanAction Action, CleanGroup Group, string[] Folders, string? Warning = null);

public sealed record CleanOutcome(long FreedBytes, string Message, bool Failed = false);

public static partial class Cleaning
{
    public static IReadOnlyList<CleanItem> Items()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        // An empty base would turn these into paths on the current drive.
        if (local.Length == 0 || data.Length == 0 || windows.Length == 0)
            throw new InvalidOperationException("Couldn't find the Windows folders.");

        return
        [
            new("Your temporary files", "Files apps left in your Temp folder. Files in use are skipped.", CleanAction.Folders, CleanGroup.Files, [$@"{local}\Temp"]),
            new("Windows temporary files", "Files Windows and installers left behind.", CleanAction.Folders, CleanGroup.Files, [$@"{windows}\Temp"]),
            new("Crash dumps and error reports", "Saved when apps crash. Only useful for debugging.", CleanAction.Folders, CleanGroup.Files,
                [$@"{local}\CrashDumps", $@"{data}\Microsoft\Windows\WER\ReportArchive", $@"{data}\Microsoft\Windows\WER\ReportQueue"]),
            new("Windows web cache", "Web content saved by Windows apps. It downloads again when needed.", CleanAction.Folders, CleanGroup.Files, [$@"{local}\Microsoft\Windows\INetCache"]),
            new("Old thumbnail cache", "Thumbnails Windows has already marked for deletion.", CleanAction.Folders, CleanGroup.Files, [$@"{local}\Microsoft\Windows\Explorer\ThumbCacheToDelete"]),
            new("Windows Update downloads", "Downloaded update files. Windows Update stops briefly while they're removed.", CleanAction.WindowsUpdate, CleanGroup.Files, [$@"{windows}\SoftwareDistribution\Download"]),
            new("Delivery Optimization cache", "Update files kept to share with other PCs.", CleanAction.DeliveryOptimization, CleanGroup.Files,
                [$@"{windows}\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache", $@"{windows}\SoftwareDistribution\DeliveryOptimization"]),
            new("SSD TRIM on the Windows drive", "Tells the SSD which blocks are free. Doesn't free any space.", CleanAction.Trim, CleanGroup.Files, []),

            new("Recycle Bin", "Everything in the Recycle Bin, on all drives.", CleanAction.RecycleBin, CleanGroup.AskFirst, [],
                "Files in the Recycle Bin will be gone for good."),
            new("Windows component cleanup", "Removes old versions of Windows updates. Takes 5 to 15 minutes.", CleanAction.ComponentCleanup, CleanGroup.AskFirst, [],
                "Component cleanup takes 5 to 15 minutes and can't be stopped. Keep PCBoost open until it finishes."),
            new("Shader cache", "Only worth resetting if games stutter or glitch, usually after a driver update.", CleanAction.Folders, CleanGroup.AskFirst,
                [$@"{local}\NVIDIA\DXCache", $@"{local}\NVIDIA\GLCache", $@"{local}\D3DSCache"],
                "After a shader reset, the first launch of every game is slower while shaders rebuild."),
        ];
    }

    /// <summary>Size in bytes, or null when it can't be known in advance.</summary>
    public static long? Measure(CleanItem item) => item.Action switch
    {
        CleanAction.ComponentCleanup or CleanAction.Trim => null,
        CleanAction.RecycleBin => RecycleBinBytes(),
        _ => item.Folders.Sum(FolderCleaner.Measure),
    };

    public static CleanOutcome Run(CleanItem item)
    {
        try
        {
            return item.Action switch
            {
                CleanAction.Folders => EmptyFolders(item),
                CleanAction.WindowsUpdate => WithServicesStopped(["wuauserv", "bits"], () => EmptyFolders(item)),
                CleanAction.DeliveryOptimization => ClearDeliveryOptimization(item),
                CleanAction.RecycleBin => EmptyRecycleBin(),
                CleanAction.ComponentCleanup => ComponentCleanup(),
                _ => Commands.Run("defrag.exe", SystemDrive, "/L").ExitCode == 0
                    ? new(0, "Done") : new(0, "Windows couldn't run TRIM on this drive", true),
            };
        }
        catch (Exception e) { return new(0, e.Message, true); }
    }

    static string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
    public static DriveInfo Drive => new(SystemDrive);
    public static long FreeBytes() => Drive.AvailableFreeSpace;

    static CleanOutcome EmptyFolders(CleanItem item)
    {
        long freed = 0;
        var skipped = 0;
        foreach (var f in item.Folders)
        {
            var r = FolderCleaner.Empty(f);
            freed += r.FreedBytes;
            skipped += r.Skipped;
        }
        return new(freed, skipped == 0 ? "Done" : $"Done, skipped {skipped:N0} in use or protected");
    }

    static CleanOutcome WithServicesStopped(string[] names, Func<CleanOutcome> work)
    {
        var stopped = new List<string>();
        try
        {
            foreach (var name in names)
            {
                if (ServiceState(name) != "Running") continue;
                stopped.Add(name);
                InvokeService(name, "StopService");
                for (var i = 0; i < 60 && ServiceState(name) != "Stopped"; i++) Thread.Sleep(500);
                if (ServiceState(name) != "Stopped")
                    return new(0, "Windows Update is busy. Try again later.", true);
            }
            return work();
        }
        finally
        {
            stopped.Reverse();
            foreach (var name in stopped) InvokeService(name, "StartService");
        }
    }

    static ManagementObject Service(string name) => new($"Win32_Service.Name='{name}'");
    static string ServiceState(string name) { using var s = Service(name); return (string)s["State"]; }
    static void InvokeService(string name, string method) { using var s = Service(name); s.InvokeMethod(method, null); }

    static CleanOutcome ClearDeliveryOptimization(CleanItem item)
    {
        var before = item.Folders.Sum(FolderCleaner.Measure);
        var r = Commands.Run(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
            "$ErrorActionPreference='Stop'; Delete-DeliveryOptimizationCache -Force");
        return r.ExitCode == 0
            ? new(Math.Max(0, before - item.Folders.Sum(FolderCleaner.Measure)), "Done")
            : new(0, "Windows didn't clear this cache", true);
    }

    static CleanOutcome ComponentCleanup()
    {
        var before = FreeBytes();
        var code = Commands.Run("Dism.exe", "/Online", "/Cleanup-Image", "/StartComponentCleanup").ExitCode;
        return code is 0 or 3010
            ? new(Math.Max(0, FreeBytes() - before), code == 3010 ? "Done, restart to finish" : "Done")
            : new(0, $"DISM stopped with code {code}", true);
    }

    static CleanOutcome EmptyRecycleBin()
    {
        var before = RecycleBinBytes();
        SHEmptyRecycleBin(0, null, 0x7); // PCBoost has already asked, so no confirmation, progress window or sound
        var left = RecycleBinBytes();
        return new(Math.Max(0, before - left), left == 0 ? "Done" : "Some files couldn't be removed", left != 0);
    }

    static long RecycleBinBytes()
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? info.Bytes : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RecycleBinInfo { public int Size; public long Bytes; public long Count; }

    [LibraryImport("shell32", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBin(string? root, ref RecycleBinInfo info);

    [LibraryImport("shell32", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBin(nint window, string? root, uint flags);
}
