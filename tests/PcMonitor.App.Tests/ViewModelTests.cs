using PcMonitor.Core.Control;
using PcMonitor.App.ViewModels;
using PcMonitor.Core.Calibration;

namespace PcMonitor.App.Tests;

public class ViewModelTests
{
    [Fact]
    public void Boost_state_joins_the_finding_line_and_toggles_save()
    {
        var svc = new FakeServices { BoostText = "Boost \u00b7 Cyberpunk 2077 \u00b7 GPU +100/+500 MHz, 212 W" };
        Assert.EndsWith("|  " + svc.BoostText, new DashboardViewModel(svc).FindingText.Replace("  |  ", "|  "));
        var vm = new SettingsViewModel(svc) { Boost = false, BoostGpuOverclock = false };
        vm.SaveNow();
        Assert.False(svc.Saved!.Boost);
        Assert.False(svc.Saved.BoostGpuOverclock);
    }

    [Fact]
    public async Task Fan_test_disables_other_tests_and_shows_status()
    {
        var svc = new FakeServices { TestGate = new() };
        var vm = new SettingsViewModel(svc);
        var run = vm.TestAsync("cpu");
        Assert.True(vm.Testing);
        Assert.False(vm.TestFan.CanExecute("sys1"));
        Assert.Equal("Testing CPU_FAN\u2026", vm.TestStatus);
        svc.TestGate.SetResult("CPU_FAN test finished.");
        await run;
        Assert.False(vm.Testing);
        Assert.True(vm.TestFan.CanExecute("sys1"));
        Assert.Equal("CPU_FAN test finished.", vm.TestStatus);
        Assert.Equal(["cpu"], svc.Tested);
    }

    [Fact]
    public async Task Failed_run_shows_error_and_cannot_apply()
    {
        var svc = new FakeServices { Result = new(false, null, [], [], "Ollama not reachable.") };
        var vm = new AutoConfigViewModel(svc);
        await vm.RunAsync();
        Assert.Equal("Ollama not reachable.", vm.Error);
        Assert.False(vm.CanApply);
        Assert.False(vm.HasResult);
        Assert.Null(svc.Applied);
    }

    [Fact]
    public async Task Ok_with_no_entries_disables_apply_and_keeps_notes()
    {
        var empty = new AutoConfigResult(true, new(DateTime.UtcNow, "m", []), [], ["SYS_FAN3 runs at a fixed speed."], null);
        var vm = new AutoConfigViewModel(new FakeServices { Result = empty });
        await vm.RunAsync();
        Assert.False(vm.CanApply);
        Assert.True(vm.ShowEmptyText);
        Assert.Single(vm.Notes);
    }

    [Fact]
    public async Task Apply_saves_profile_and_discard_changes_nothing()
    {
        var svc = new FakeServices { Result = FakeServices.SampleResult(), RunningDryRun = false };
        var vm = new AutoConfigViewModel(svc);
        await vm.RunAsync();
        Assert.Equal(2, vm.Fans.Count);
        Assert.Single(vm.Fans[0].Fixes);      // validator fix goes under its fan
        Assert.Single(vm.Notes);              // the rest stays general
        vm.Discard.Execute(null);
        Assert.Null(svc.Applied);
        await vm.RunAsync();
        vm.Apply.Execute(null);
        Assert.Same(svc.Result.Proposed, svc.Applied);
        Assert.False(vm.HasResult);
    }

    [Fact]
    public async Task Exception_from_run_is_shown_as_error()
    {
        var vm = new AutoConfigViewModel(new FakeServices { RunThrows = new InvalidOperationException("boom") });
        await vm.RunAsync();
        Assert.Equal("boom", vm.Error);
        Assert.False(vm.Running);
    }

    [Fact]
    public async Task Cancel_keeps_old_profile()
    {
        var vm = new AutoConfigViewModel(new FakeServices { RunThrows = new OperationCanceledException() });
        await vm.RunAsync();
        Assert.Contains("unchanged", vm.Message);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task Dry_run_result_cannot_be_applied_and_says_why()
    {
        var svc = new FakeServices { Result = FakeServices.SampleResult(), RunningDryRun = true };
        var vm = new AutoConfigViewModel(svc);
        await vm.RunAsync();
        Assert.False(vm.CanApply);
        Assert.True(vm.ShowDryRunText);
        Assert.False(vm.ShowEmptyText);
        vm.Apply.Execute(null);
        Assert.Null(svc.Applied);
    }

    [Fact]
    public async Task Apply_save_failure_shows_error_and_keeps_result()
    {
        var svc = new FakeServices { Result = FakeServices.SampleResult(), ApplyThrows = new IOException("disk full"), RunningDryRun = false };
        var vm = new AutoConfigViewModel(svc);
        await vm.RunAsync();
        vm.Apply.Execute(null);
        Assert.Contains("disk full", vm.Error);
        Assert.Null(svc.Applied);
    }

    [Theory]
    [InlineData("60", "57", "m", "http://localhost:11434", true)]
    [InlineData("30", "27", "m", "http://localhost:11434", false)]
    [InlineData("60", "60", "m", "http://localhost:11434", false)]
    [InlineData("60", "45", "m", "http://localhost:11434", false)]
    [InlineData("60", "57", " ", "http://localhost:11434", false)]
    [InlineData("60", "57", "m", "localhost", false)]
    [InlineData("abc", "57", "m", "http://x", false)]
    public void Settings_validation(string t, string r, string model, string url, bool ok) =>
        Assert.Equal(ok, SettingsViewModel.Validate(t, r, model, url, out _, out _) is null);

    [Fact]
    public void Settings_save_writes_overrides_and_rejects_bad_values()
    {
        var svc = new FakeServices();
        var vm = new SettingsViewModel(svc);
        vm.Sources[0].Selected = SettingsViewModel.Choices[2];
        vm.Sources[0].Name = " Front 1 ";
        vm.TriggerText = "65"; vm.ReleaseText = "62";
        vm.SaveNow();
        Assert.Equal(65, svc.Saved!.TriggerC);
        Assert.Equal(PcMonitor.Core.Control.FanSource.Gpu, svc.Saved.SourceOverrides!["cpu"]);
        Assert.Equal("Front 1", svc.Saved.FanNames!["cpu"]);
        vm.TriggerText = "10"; svc.Saved = null;
        vm.SaveNow();
        Assert.Null(svc.Saved);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public void Autostart_read_failure_shows_unknown_and_write_error_inline()
    {
        var svc = new FakeServices { AutostartReadThrows = new InvalidOperationException("schtasks timeout") };
        var vm = new SettingsViewModel(svc);
        Assert.Equal("Unknown", vm.AutostartText);
        Assert.True(vm.HasAutostartError);
        Assert.False(vm.ToggleAutostart.CanExecute(null));

        svc = new FakeServices { AutostartWriteThrows = new InvalidOperationException("access denied") };
        vm = new SettingsViewModel(svc);
        vm.ToggleAutostart.Execute(null);
        Assert.Contains("access denied", vm.AutostartError);
    }

    [Fact]
    public void Dashboard_shows_a_renamed_fan_without_restart()
    {
        var svc = new FakeServices();
        var vm = new DashboardViewModel(svc);
        svc.Fans = svc.Fans.Select((f, i) => i == 0 ? f with { Name = "Front 1" } : f).ToArray();
        vm.Refresh();
        Assert.Equal("Front 1", vm.Fans[0].Name);
    }

    [Fact]
    public void Dashboard_follows_a_new_fan_order()
    {
        var svc = new FakeServices();
        var vm = new DashboardViewModel(svc);
        svc.Fans = svc.Fans.Reverse().ToArray();
        vm.Refresh();
        Assert.Equal(svc.Fans.Select(f => f.Id), vm.Fans.Select(r => r.Id));
        Assert.Equal(svc.Fans.Select(f => f.Name), vm.Fans.Select(r => r.Name));
    }

    [Fact]
    public void Hidden_fans_leave_the_dashboard_until_shown_again()
    {
        var svc = new FakeServices();
        var settings = new SettingsViewModel(svc);
        var row = settings.Shown[0];
        row.Shown = false;
        Assert.Equal([row.Id], svc.Saved!.HiddenFans!);
        var vm = new DashboardViewModel(svc);
        Assert.True(vm.Fans.First(f => f.Id == row.Id).IsHidden);
        row.Shown = true;
        Assert.Null(svc.Saved!.HiddenFans);
    }

    [Fact]
    public void Each_fan_takes_its_own_mode_until_a_global_mode_is_picked()
    {
        var svc = new FakeServices();
        var vm = new DashboardViewModel(svc);
        var row = vm.Fans.First(f => f.Controllable);
        row.SetMode.Execute("Full");
        Assert.Equal(FanMode.Full, svc.FanOverrides[row.Id]);
        Assert.True(row.IsIII);
        Assert.True(vm.Fans.Where(f => f.Controllable && f != row).All(f => f.IsII));
        vm.SetMode.Execute("Silent");
        Assert.Empty(svc.FanOverrides);
        Assert.True(row.IsI);
    }

    [Fact]
    public void Dragging_a_fan_saves_the_new_order()
    {
        var svc = new FakeServices();
        var vm = new SettingsViewModel(svc);
        var first = vm.Sources[0];
        vm.MoveFan(first, vm.Sources[^1]);
        vm.SaveOrder();
        Assert.Equal(first.FanId, svc.Saved!.FanOrder![^1]);
        Assert.Equal(vm.Sources.Count, svc.Saved.FanOrder.Count);
    }

    [Fact]
    public void Christmas_is_december_only_until_chosen_then_saved_at_once_and_kept()
    {
        Assert.True(Xmas.IsOn(null, new DateTime(2026, 12, 1)));
        Assert.False(Xmas.IsOn(null, new DateTime(2027, 1, 1)));
        Assert.False(Xmas.IsOn(false, new DateTime(2026, 12, 25)));
        var svc = new FakeServices();
        var vm = new SettingsViewModel(svc);
        vm.Christmas = true;
        Assert.True(svc.Saved!.Christmas);
        vm.SaveNow();
        Assert.True(svc.Saved!.Christmas);
        vm.Christmas = false;
        Assert.False(vm.Christmas);
        Assert.False(svc.Saved!.Christmas);
    }
}
