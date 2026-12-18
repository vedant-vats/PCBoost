using System.Diagnostics;

namespace PCBoost.Core;

public readonly record struct CommandResult(int ExitCode, string Output);

public static class Commands
{
    static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    /// <summary>Runs a Windows tool by its full System32 path, without a window.</summary>
    public static CommandResult Run(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(System32, exe))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = System32,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new InvalidOperationException($"Couldn't start {exe}.");
        var error = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        error.Wait();
        return new(p.ExitCode, output);
    }

    public static bool Exists(string exe) => File.Exists(Path.Combine(System32, exe));
}
