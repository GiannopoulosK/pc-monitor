using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Tests;

public class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcm-" + Guid.NewGuid());
    private ProfileStore Store => new(_dir);
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Profile_round_trips()
    {
        var p = new Profile(new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc), "gemma",
            new[] { new FanProfileEntry("f1", FanCurve.SafeDefault(25), FanSource.MaxCpuGpu, 25, "why") });
        Store.Save(p);
        var l = Store.Load()!;
        Assert.Equal(p.CreatedAt, l.CreatedAt);
        Assert.Equal(FanSource.MaxCpuGpu, l.Fans[0].Source);
        Assert.Equal(p.Fans[0].Curve.Points, l.Fans[0].Curve.Points);
        Assert.Contains("MaxCpuGpu", File.ReadAllText(Path.Combine(_dir, "profile.json")));
    }

    [Fact]
    public void Missing_files_give_null_and_default_settings()
    {
        Assert.Null(Store.Load());
        Assert.Equal(new Settings().TriggerC, Store.LoadSettings().TriggerC);
        Assert.True(Store.LoadSettings().DryRun);
    }

    [Fact]
    public void Corrupt_files_do_not_throw()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "profile.json"), "{ nope");
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{ nope");
        Assert.Null(Store.Load());
        Assert.Equal(60, Store.LoadSettings().TriggerC);
    }

    [Fact]
    public void Settings_round_trip()
    {
        Store.SaveSettings(new Settings(TriggerC: 70, ReleaseC: 65, Model: "x", DryRun: false,
            SourceOverrides: new Dictionary<string, FanSource> { ["a"] = FanSource.Gpu },
            FanNames: new Dictionary<string, string> { ["a"] = "Front 1" }));
        var s = Store.LoadSettings();
        Assert.Equal(70, s.TriggerC); Assert.Equal("x", s.Model); Assert.False(s.DryRun);
        Assert.Equal(FanSource.Gpu, s.SourceOverrides!["a"]);
        Assert.Equal("Front 1", s.FanNames!["a"]);
    }

    [Theory]
    [InlineData(10, 5, 40, 30)]
    [InlineData(120, 119, 95, 94)]
    [InlineData(60, 60, 60, 59)]
    [InlineData(60, 40, 60, 50)]
    public void Settings_are_clamped_on_load(double trig, double rel, double expTrig, double expRel)
    {
        Store.SaveSettings(new Settings(TriggerC: trig, ReleaseC: rel));
        var s = Store.LoadSettings();
        Assert.Equal(expTrig, s.TriggerC); Assert.Equal(expRel, s.ReleaseC);
    }

    [Fact]
    public void Loaded_profile_is_revalidated_against_stall_and_trigger()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "profile.json"), """
            {"CreatedAt":"2026-12-17T00:00:00Z","Model":"m","Fans":[{"FanId":"f","Source":"Cpu","StallDutyPct":25,"Reason":"",
             "Curve":{"Points":[{"TempC":30,"DutyPct":0},{"TempC":50,"DutyPct":50}]}}]}
            """);
        var pts = Store.Load(60)!.Fans[0].Curve.Points;
        Assert.Equal(25, pts[0].DutyPct);
        Assert.Contains(pts, p => p.TempC <= 60 && p.DutyPct == 100);
    }

    [Fact]
    public void Null_points_give_null_profile_and_log()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "profile.json"),
            """{"CreatedAt":"2026-12-17T00:00:00Z","Model":"m","Fans":[{"FanId":"f","Source":"Cpu","StallDutyPct":25,"Reason":"","Curve":{"Points":null}}]}""");
        var logged = new List<string>();
        Assert.Null(new ProfileStore(_dir, logged.Add).Load(60));
        Assert.Single(logged);
    }
}
