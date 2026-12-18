using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBoost.Core;

public enum ChangeKind { Setting, Clean, CloseApps }

public sealed record Change
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset Time { get; init; }
    public ChangeKind Kind { get; init; }
    public SettingId? Setting { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }
    public string Summary { get; init; } = "";
    public DateTimeOffset? RevertedAt { get; init; }

    [JsonIgnore] public bool CanRevert => Kind == ChangeKind.Setting && Setting is not null && RevertedAt is null;
}

public sealed class AppState
{
    public bool WelcomeSeen { get; set; }
    public bool LegacyChecked { get; set; }
    public List<string> AppsToClose { get; set; } = [.. CloseApps.Defaults];
    public List<Change> Changes { get; set; } = [];
}

/// <summary>Keeps the backup of every change as JSON. Saves are atomic, so a crash can't leave half a file.</summary>
public sealed class StateStore
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    readonly string _file;

    public AppState State { get; }
    /// <summary>Set when the saved file couldn't be read. The unreadable file is kept next to the new one.</summary>
    public string? LoadProblem { get; }
    public string Folder { get; }

    public StateStore(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        _file = Path.Combine(folder, "history.json");
        State = new();
        if (!File.Exists(_file)) return;
        try
        {
            State = JsonSerializer.Deserialize<AppState>(File.ReadAllText(_file), Json) ?? throw new JsonException();
            State.Changes ??= [];
            State.AppsToClose ??= [];
        }
        catch (JsonException)
        {
            var kept = Path.Combine(folder, $"history.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(_file, kept);
            State = new();
            LoadProblem = $"The history file couldn't be read. PCBoost started a new one and kept the old file at {kept}.";
        }
    }

    public void Save()
    {
        var temp = _file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(State, Json));
        File.Move(temp, _file, overwrite: true);
    }

    /// <summary>Opens the shared data folder, writable by administrators only.</summary>
    public static StateStore OpenProtected()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCBoost");
        var dir = Directory.CreateDirectory(folder);
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException($"{folder} is a link to another folder. Remove it and start PCBoost again.");

        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var acl = new DirectorySecurity();
        acl.SetOwner(admins);
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        acl.AddAccessRule(new(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new(users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(acl);
        return new(folder);
    }
}

/// <summary>Changes settings and records each change first, so it can be undone.</summary>
public sealed class ChangeService(StateStore store, ISystemSettings system)
{
    readonly Lock _gate = new();

    public IReadOnlyList<Change> Changes { get { lock (_gate) return [.. store.State.Changes.OrderByDescending(c => c.Time)]; } }
    public bool IsOn(SettingId id) => system.IsOn(id);
    public bool CanUndo(SettingId id) { lock (_gate) return Active(id).Any(); }
    /// <summary>True when the setting differs from what it was at the given start-up, so Windows hasn't picked it up yet.</summary>
    public bool NeedsRestart(SettingId id, DateTimeOffset boot)
    {
        lock (_gate)
        {
            var all = store.State.Changes.Where(c => c.Setting == id).OrderBy(c => c.Time).ToList();
            var undoneSince = all.LastOrDefault(c => c.Time <= boot && c.RevertedAt > boot);
            var changedSince = all.FirstOrDefault(c => c.Time > boot);
            if (undoneSince is null && changedSince is null) return false;
            return system.Read(id) != (undoneSince is not null ? undoneSince.After : changedSince!.Before);
        }
    }

    IEnumerable<Change> Active(SettingId id) => store.State.Changes.Where(c => c.Setting == id && c.CanRevert).OrderBy(c => c.Time);

    public void Set(SettingId id, bool on)
    {
        lock (_gate)
        {
            if (system.IsOn(id) == on) return;
            var before = system.Read(id);
            var change = new Change { Time = DateTimeOffset.Now, Kind = ChangeKind.Setting, Setting = id, Before = before, Summary = Describe(id, on) };
            store.State.Changes.Add(change);
            try { store.Save(); }
            catch { store.State.Changes.Remove(change); throw; } // no backup, no change

            try { system.Turn(id, on); }
            catch
            {
                // Keep the record if part of the change went through.
                if (system.Read(id) == before) Remove(change);
                throw;
            }
            var after = system.Read(id);
            if (after == before) Remove(change);
            else { Replace(change, change with { After = after }); store.Save(); }
        }
    }

    /// <summary>Puts the setting back to how it was before the first change that hasn't been undone.</summary>
    public void Undo(SettingId id)
    {
        lock (_gate) if (Active(id).FirstOrDefault() is { } first) Revert(first.Id);
    }

    /// <summary>Restores the value from before this change. Later changes to the same setting are undone with it.</summary>
    public void Revert(Guid changeId)
    {
        lock (_gate)
        {
            var change = store.State.Changes.FirstOrDefault(c => c.Id == changeId);
            if (change is not { CanRevert: true, Setting: { } id }) return;
            system.Restore(id, change.Before);
            var now = DateTimeOffset.Now;
            foreach (var c in Active(id).Where(c => c.Time >= change.Time).ToList()) Replace(c, c with { RevertedAt = now });
            store.Save();
        }
    }

    /// <summary>Undoes every setting. Carries on past a failure and returns the messages.</summary>
    public IReadOnlyList<string> UndoAll()
    {
        var problems = new List<string>();
        foreach (var id in Enum.GetValues<SettingId>())
        {
            try { Undo(id); }
            catch (Exception e) { problems.Add($"{Name(id)}: {e.Message}"); }
        }
        return problems;
    }

    public void Record(ChangeKind kind, string summary)
    {
        lock (_gate)
        {
            store.State.Changes.Add(new() { Time = DateTimeOffset.Now, Kind = kind, Summary = summary });
            store.Save();
        }
    }

    /// <summary>Brings in backup.json from the original PCBoost.ps1 script, once. The old file is left alone.</summary>
    public void ImportLegacyBackup()
    {
        lock (_gate)
        {
            if (store.State.LegacyChecked) return;
            var file = Path.Combine(store.Folder, "backup.json");
            if (File.Exists(file))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var root = doc.RootElement;
                    var time = new DateTimeOffset(File.GetLastWriteTime(file));
                    if (Guid.TryParse(Text(root, "PowerScheme"), out var scheme))
                        Import(SettingId.PowerPlan, $"{scheme};{(Guid.TryParse(Text(root, "OverlayAC"), out var o) ? o : Guid.Empty)}", time);
                    Import(SettingId.GameMode, Text(root, "GameMode"), time);
                    Import(SettingId.GpuScheduling, Text(root, "HwSchMode"), time);
                    Import(SettingId.MemoryIntegrity, Text(root, "MemIntegrity"), time);
                }
                catch (JsonException) { /* not a usable backup */ }
            }
            store.State.LegacyChecked = true;
            store.Save();
        }

        void Import(SettingId id, string? before, DateTimeOffset time)
        {
            var now = system.Read(id);
            if (now != before)
                store.State.Changes.Add(new() { Time = time, Kind = ChangeKind.Setting, Setting = id, Before = before, After = now, Summary = $"{Name(id)} changed by the PCBoost script" });
        }

        static string? Text(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;
    }

    void Remove(Change c) { store.State.Changes.Remove(c); store.Save(); }
    void Replace(Change old, Change updated) => store.State.Changes[store.State.Changes.IndexOf(old)] = updated;

    public static string Name(SettingId id) => id switch
    {
        SettingId.PowerPlan => "Power plan",
        SettingId.GameMode => "Game Mode",
        SettingId.GpuScheduling => "GPU scheduling",
        _ => "Memory Integrity",
    };

    static string Describe(SettingId id, bool on) => id == SettingId.PowerPlan
        ? on ? "Power plan set to maximum performance" : "Power plan set to Balanced"
        : $"{Name(id)} turned {(on ? "on" : "off")}";
}
