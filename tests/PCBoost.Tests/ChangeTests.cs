using PCBoost.Core;

namespace PCBoost.Tests;

public sealed class ChangeTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("pcboost-test-").FullName;
    readonly FakeRegistry _registry = new();
    readonly FakePowercfg _power;
    readonly WindowsSettings _settings;
    bool _onAc = true;
    bool? _integrityRunning;

    public ChangeTests()
    {
        _power = new(_registry);
        _settings = new(_registry, _power.Run, () => _onAc, () => _integrityRunning);
    }

    public void Dispose() => Directory.Delete(_folder, true);
    ChangeService Service() => new(new StateStore(_folder), _settings);

    [Theory]
    [InlineData(SettingId.PowerPlan, true)]
    [InlineData(SettingId.GameMode, false)]
    [InlineData(SettingId.GpuScheduling, true)]
    [InlineData(SettingId.MemoryIntegrity, true)]
    public void Undo_after_a_restart_puts_back_the_exact_original(SettingId id, bool on)
    {
        var original = _settings.Read(id);
        Service().Set(id, on);
        Assert.Equal(on, _settings.IsOn(id));
        Assert.NotEqual(original, _settings.Read(id));

        var reopened = Service();
        Assert.True(reopened.CanUndo(id));
        reopened.Undo(id);
        Assert.Equal(original, _settings.Read(id));
        Assert.False(reopened.CanUndo(id));
    }

    [Fact]
    public void Undo_goes_back_past_several_changes_to_the_first_value()
    {
        _settings.Restore(SettingId.MemoryIntegrity, "1");
        var s = Service();
        s.Set(SettingId.MemoryIntegrity, false);
        s.Set(SettingId.MemoryIntegrity, true);
        s.Set(SettingId.MemoryIntegrity, false);
        s.Undo(SettingId.MemoryIntegrity);
        Assert.Equal("1", _settings.Read(SettingId.MemoryIntegrity));
        Assert.All(s.Changes, c => Assert.False(c.CanRevert));
    }

    [Fact]
    public void Restart_is_needed_only_while_the_value_differs_from_startup()
    {
        var boot = DateTimeOffset.Now;
        Thread.Sleep(20);
        var s = Service();
        s.Set(SettingId.GpuScheduling, true);
        Assert.True(s.NeedsRestart(SettingId.GpuScheduling, boot));
        Thread.Sleep(20);
        var nextBoot = DateTimeOffset.Now;
        Assert.False(s.NeedsRestart(SettingId.GpuScheduling, nextBoot));
        Thread.Sleep(20);
        s.Undo(SettingId.GpuScheduling);
        Assert.False(s.NeedsRestart(SettingId.GpuScheduling, boot));
        Assert.True(s.NeedsRestart(SettingId.GpuScheduling, nextBoot));
    }

    [Fact]
    public void Setting_the_same_value_records_nothing()
    {
        _settings.Turn(SettingId.GpuScheduling, true);
        var s = Service();
        s.Set(SettingId.GpuScheduling, true);
        Assert.Empty(s.Changes);
    }

    [Fact]
    public void Game_Mode_on_by_default_is_not_recorded_as_a_change()
    {
        var s = Service();
        s.Set(SettingId.GameMode, true);
        Assert.Empty(s.Changes);
    }

    [Fact]
    public void Memory_Integrity_running_without_a_saved_value_can_be_turned_off_and_undone()
    {
        _integrityRunning = true;
        var s = Service();
        Assert.True(s.IsOn(SettingId.MemoryIntegrity));
        s.Set(SettingId.MemoryIntegrity, false);
        Assert.Equal("0", _settings.Read(SettingId.MemoryIntegrity));
        s.Undo(SettingId.MemoryIntegrity);
        Assert.Null(_settings.Read(SettingId.MemoryIntegrity));
    }

    [Fact]
    public void Without_a_saved_backup_nothing_changes()
    {
        var s = Service();
        Directory.CreateDirectory(Path.Combine(_folder, "history.json.tmp")); // makes saving fail
        Assert.ThrowsAny<Exception>(() => s.Set(SettingId.GpuScheduling, true));
        Assert.Null(_settings.Read(SettingId.GpuScheduling));
        Assert.Empty(s.Changes);
    }

    [Fact]
    public void Falls_back_to_best_performance_mode_and_undoes_it()
    {
        _power.AllowUltimate = false;
        var s = Service();
        s.Set(SettingId.PowerPlan, true);
        Assert.Equal(WindowsSettings.Balanced, _power.Active);
        Assert.True(_settings.IsOn(SettingId.PowerPlan));
        s.Undo(SettingId.PowerPlan);
        Assert.Equal(Guid.Empty.ToString(), _power.Overlay);
    }

    [Fact]
    public void Power_mode_is_left_alone_on_battery()
    {
        _power.AllowUltimate = false;
        _onAc = false;
        var s = Service();
        Assert.Throws<InvalidOperationException>(() => s.Set(SettingId.PowerPlan, true));
        Assert.Null(_power.Overlay);
        Assert.Empty(s.Changes);
    }

    [Fact]
    public void Undo_removes_the_plan_PCBoost_added_in_any_language()
    {
        _power.UltimateName = "Höchstleistung";
        var s = Service();
        s.Set(SettingId.PowerPlan, true);
        Assert.Equal(WindowsSettings.UltimateCopy, _power.Active);
        s.Undo(SettingId.PowerPlan);
        Assert.Equal([WindowsSettings.Balanced], _power.Plans.Keys);
    }

    [Fact]
    public void Imports_the_script_backup_once()
    {
        File.WriteAllText(Path.Combine(_folder, "backup.json"),
            $$"""{"PowerScheme":"{{WindowsSettings.Balanced}}","OverlayAC":null,"GameMode":null,"HwSchMode":1,"MemIntegrity":1}""");
        _settings.Turn(SettingId.GpuScheduling, true);
        _settings.Turn(SettingId.MemoryIntegrity, false);
        var s = Service();
        s.ImportLegacyBackup();
        s.ImportLegacyBackup();
        Assert.Equal(2, s.Changes.Count); // power plan and Game Mode already match
        Assert.Empty(s.UndoAll());
        Assert.Equal("1", _settings.Read(SettingId.GpuScheduling));
        Assert.Equal("1", _settings.Read(SettingId.MemoryIntegrity));
        Assert.True(File.Exists(Path.Combine(_folder, "backup.json")));
    }

    [Fact]
    public void Keeps_an_unreadable_history_file()
    {
        File.WriteAllText(Path.Combine(_folder, "history.json"), "{ not json");
        Assert.NotNull(new StateStore(_folder).LoadProblem);
        Assert.Single(Directory.GetFiles(_folder, "history.unreadable-*"));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void Refuses_a_tampered_backup_value(string value) =>
        Assert.Throws<InvalidOperationException>(() => _settings.Restore(SettingId.GpuScheduling, value));

    [Theory]
    [InlineData(" Discord.exe ", "Discord")]
    [InlineData("csrss", null)]
    [InlineData("Explorer.exe", null)]
    [InlineData("", null)]
    public void App_names_are_checked(string input, string? expected) => Assert.Equal(expected, CloseApps.Normalize(input, out _));

    [Fact]
    public void Gpu_reading_handles_missing_power()
    {
        Assert.Equal(new GpuReading(45, null, 210), SystemInfo.ParseGpu("45, [N/A], 210\r\n"));
        Assert.Null(SystemInfo.ParseGpu(""));
    }
}
