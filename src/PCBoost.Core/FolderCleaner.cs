using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PCBoost.Core;

public readonly record struct FolderResult(long FreedBytes, int Skipped);

/// <summary>
/// Empties a folder but keeps the folder itself. Links are never followed or deleted. Each file is deleted through
/// an open handle whose real path is checked first, so swapping a folder for a link mid-clean can't redirect it.
/// </summary>
public static unsafe partial class FolderCleaner
{
    static readonly HashSet<string> NeverTouch = new(StringComparer.OrdinalIgnoreCase) { "Prefetch", "DerivedDataCache" };

    public static bool IsProtected(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(NeverTouch.Contains);

    public static long Measure(string root) => CanEnter(root) ? MeasureFolder(new(root)) : 0;

    public static FolderResult Empty(string root)
    {
        if (!CanEnter(root) || RealPath(root) is not { } realRoot) return default;
        long freed = 0;
        var skipped = 0;
        EmptyFolder(new(root), realRoot.TrimEnd('\\') + "\\", ref freed, ref skipped);
        return new(freed, skipped);
    }

    static bool CanEnter(string root)
    {
        var dir = new DirectoryInfo(root);
        return dir.Exists && dir.Parent is not null && !IsProtected(dir.FullName) && !IsLink(dir);
    }

    static bool IsLink(FileSystemInfo i) => i.Attributes.HasFlag(FileAttributes.ReparsePoint);

    static FileSystemInfo[] Entries(DirectoryInfo dir)
    {
        try { return dir.GetFileSystemInfos(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static long MeasureFolder(DirectoryInfo dir)
    {
        long total = 0;
        foreach (var entry in Entries(dir))
        {
            if (IsLink(entry) || NeverTouch.Contains(entry.Name)) continue;
            total += entry is FileInfo f ? SizeOf(f) : MeasureFolder((DirectoryInfo)entry);
        }
        return total;
    }

    static long SizeOf(FileInfo file)
    {
        try { return file.Length; }
        catch (IOException) { return 0; } // deleted since it was listed
    }

    static void EmptyFolder(DirectoryInfo dir, string realRoot, ref long freed, ref int skipped)
    {
        foreach (var entry in Entries(dir))
        {
            if (IsLink(entry) || NeverTouch.Contains(entry.Name)) { skipped++; continue; }
            if (entry is FileInfo f)
            {
                var size = SizeOf(f);
                if (Delete(f.FullName, realRoot)) freed += size; else skipped++;
            }
            else
            {
                EmptyFolder((DirectoryInfo)entry, realRoot, ref freed, ref skipped);
                Delete(entry.FullName, realRoot); // stays if anything inside was skipped
            }
        }
    }

    static bool Delete(string path, string realRoot)
    {
        using var h = Open(path, DeleteAccess | ReadAttributes);
        if (h.IsInvalid || RealPath(h) is not { } real || !real.StartsWith(realRoot, StringComparison.OrdinalIgnoreCase)) return false;
        uint flags = 0x1 | 0x10; // delete, ignore read-only
        return SetFileInformationByHandle(h, 21 /* FileDispositionInfoEx */, &flags, sizeof(uint));
    }

    static string? RealPath(string path)
    {
        using var h = Open(path, ReadAttributes);
        return h.IsInvalid ? null : RealPath(h);
    }

    static string? RealPath(SafeFileHandle h)
    {
        var buffer = new char[32768];
        fixed (char* p = buffer)
        {
            var length = GetFinalPathNameByHandle(h, p, (uint)buffer.Length, 0);
            return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length);
        }
    }

    const uint DeleteAccess = 0x10000, ReadAttributes = 0x80;

    // Share everything, open existing, BACKUP_SEMANTICS (folders) | OPEN_REPARSE_POINT (the link, not its target).
    static SafeFileHandle Open(string path, uint access) =>
        CreateFile(path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path, access, 7, 0, 3, 0x02000000 | 0x00200000, 0);

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, void* info, uint size);
}
