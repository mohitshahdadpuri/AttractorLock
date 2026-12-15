using Xunit;

namespace AttractorLock.Tests;

public class IdlePolicyTests
{
    private static readonly TimeSpan Threshold = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Lead = TimeSpan.FromSeconds(15);
    private static readonly IdleConfig On = new(true, Threshold, true, Lead);
    private static readonly IdleConfig OnNoWarn = new(true, Threshold, false, Lead);
    private static readonly IdleConditions Clear = new();

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>A policy started at t=0 where the user stopped typing at t=0.</summary>
    private sealed class Run
    {
        public IdlePolicy P { get; } = new(TimeSpan.Zero);
        public TimeSpan LastInput { get; set; } = TimeSpan.Zero;
        public IdleDecision At(double seconds, IdleConfig? config = null, IdleConditions? c = null)
        {
            var now = S(seconds);
            return P.Evaluate(now, now - LastInput, config ?? On, c ?? Clear);
        }
    }

    [Fact]
    public void Disabled_NeverDoesAnything()
    {
        var r = new Run();
        var off = On with { Enabled = false };
        foreach (double t in new[] { 0, 284, 285, 300, 3600, 86400 })
            Assert.Equal(IdleDecision.None, r.At(t, off));
    }

    [Fact]
    public void Warns15SecondsBefore_ThenCoversAtTheThreshold()
    {
        var r = new Run();
        Assert.Equal(IdleDecision.None, r.At(60));
        Assert.Equal(IdleDecision.None, r.At(284.9));
        Assert.Equal(IdleDecision.Warn, r.At(285));
        Assert.Equal(IdleDecision.None, r.At(290));   // warned once only
        Assert.Equal(IdleDecision.None, r.At(299.9));
        Assert.Equal(IdleDecision.Cover, r.At(300));
    }

    [Fact]
    public void WithoutWarning_CoversAtTheThreshold()
    {
        var r = new Run();
        Assert.Equal(IdleDecision.None, r.At(299.9, OnNoWarn));
        Assert.Equal(IdleDecision.Cover, r.At(300, OnNoWarn));
    }

    [Fact]
    public void InputDuringTheWarning_CancelsIt()
    {
        var r = new Run();
        Assert.Equal(IdleDecision.Warn, r.At(286));
        r.LastInput = S(290);                          // mouse moved
        Assert.Equal(IdleDecision.None, r.At(295));
        Assert.Equal(IdleDecision.None, r.At(300));
        Assert.False(r.P.Warned);
        Assert.Equal(IdleDecision.Warn, r.At(575));    // 290 + 285
        Assert.Equal(IdleDecision.Cover, r.At(590));
    }

    [Fact]
    public void LateTick_StillGivesTheFullWarning()
    {
        // The PC was busy and the first tick past the warning point came after the threshold.
        var r = new Run();
        Assert.Equal(IdleDecision.Warn, r.At(310));
        Assert.Equal(IdleDecision.None, r.At(320));    // only 10 s of warning so far
        Assert.Equal(IdleDecision.Cover, r.At(325));
    }

    [Fact]
    public void AfterCovering_ItStartsCountingAgain()
    {
        var r = new Run();
        r.At(285); Assert.Equal(IdleDecision.Cover, r.At(300));
        // Still no input (e.g. the curtain was refused): no immediate second cover.
        Assert.Equal(IdleDecision.None, r.At(305));
        Assert.Equal(IdleDecision.Warn, r.At(585));
        Assert.Equal(IdleDecision.Cover, r.At(600));
    }

    private static readonly Dictionary<string, IdleConditions> Pauses = new()
    {
        ["curtain up"] = new IdleConditions(CurtainUp: true),
        ["session locked"] = new IdleConditions(SessionLocked: true),
        ["remote session"] = new IdleConditions(RemoteSession: true),
        ["dialog open"] = new IdleConditions(DialogOpen: true),
        ["user paused"] = new IdleConditions(UserPaused: true),
        ["screen busy"] = new IdleConditions(ScreenBusy: true),
    };

    [Theory]
    [InlineData("curtain up")]
    [InlineData("session locked")]
    [InlineData("remote session")]
    [InlineData("dialog open")]
    [InlineData("user paused")]
    [InlineData("screen busy")]
    public void EveryPause_HoldsItBack_AndRestartsTheCount(string name)
    {
        var pause = Pauses[name];
        var r = new Run();
        Assert.Equal(IdleDecision.None, r.At(285, c: pause));
        Assert.Equal(IdleDecision.None, r.At(3600, c: pause));
        // When the pause ends, a full idle period (with its warning) is needed again, even though
        // Windows says there was no input for an hour. A video ending never covers at once.
        Assert.Equal(IdleDecision.None, r.At(3601));
        Assert.Equal(IdleDecision.None, r.At(3600 + 284));
        Assert.Equal(IdleDecision.Warn, r.At(3600 + 285));
        Assert.Equal(IdleDecision.Cover, r.At(3600 + 300));
    }

    [Fact]
    public void PauseDuringTheWarning_CancelsIt()
    {
        var r = new Run();
        Assert.Equal(IdleDecision.Warn, r.At(286));
        Assert.Equal(IdleDecision.None, r.At(290, c: new IdleConditions(ScreenBusy: true)));
        Assert.False(r.P.Warned);
        Assert.Equal(IdleDecision.None, r.At(300));
    }

    [Fact]
    public void Restart_CountsFromThen_EvenIfWindowsSaysIdleForLonger()
    {
        // After the curtain closes, resume from sleep or a Windows unlock, the input clock can lag.
        var r = new Run();
        r.P.Restart(S(1000));
        Assert.Equal(IdleDecision.None, r.At(1001));
        Assert.Equal(IdleDecision.Warn, r.At(1285));
        Assert.Equal(IdleDecision.Cover, r.At(1300));
    }

    [Fact]
    public void AtStart_ItWaitsAFullPeriod()
    {
        var p = new IdlePolicy(S(50));
        Assert.Equal(IdleDecision.None, p.Evaluate(S(51), TimeSpan.FromDays(3), On, Clear));
        Assert.Equal(IdleDecision.Warn, p.Evaluate(S(335), TimeSpan.FromDays(3), On, Clear));
    }

    [Fact]
    public void OneMinuteThreshold_WarnsAt45Seconds()
    {
        var r = new Run();
        var oneMinute = On with { Threshold = TimeSpan.FromMinutes(1) };
        Assert.Equal(IdleDecision.None, r.At(44, oneMinute));
        Assert.Equal(IdleDecision.Warn, r.At(45, oneMinute));
        Assert.Equal(IdleDecision.Cover, r.At(60, oneMinute));
    }

    [Fact]
    public void LeadLongerThanThreshold_IsCapped()
    {
        var r = new Run();
        var odd = new IdleConfig(true, S(10), true, S(30));
        Assert.Equal(IdleDecision.Warn, r.At(0.1, odd));
        Assert.Equal(IdleDecision.None, r.At(10, odd));      // the whole (capped) 10 s warning first
        Assert.Equal(IdleDecision.Cover, r.At(10.1, odd));
    }

    [Theory]
    [InlineData(1000u, 5000u, 4000.0)]
    [InlineData(0xFFFFFF00u, 0x00000100u, 512.0)]   // across the 49.7-day wrap
    [InlineData(0xFFFFFFFFu, 0x00000000u, 1.0)]
    [InlineData(42u, 42u, 0.0)]
    public void IdleSince_HandlesTheTickCountWrap(uint last, uint now, double expectedMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), IdlePolicy.IdleSince(last, now));

    [Fact]
    public void WrapNeverLooksLikeAHugeIdleTime()
    {
        // Just after the wrap, with input a moment ago, idle must be tiny, not 49 days.
        Assert.True(IdlePolicy.IdleSince(0xFFFFFFF0u, 0x10u) < TimeSpan.FromSeconds(1));
    }
}

public class IdleAdviceTests
{
    [Theory]
    [InlineData(null, 5)]
    [InlineData(0, 5)]
    [InlineData(600, 5)]       // Windows locks at 10 min, curtain at 5: fine
    [InlineData(600, 9)]
    public void NoAdvice_WhenTheCurtainComesFirst(int? windowsSeconds, int minutes) =>
        Assert.Null(IdleAdvice.WindowsLocksFirst(windowsSeconds, minutes));

    [Theory]
    [InlineData(600, 10, "after 10 minutes")]
    [InlineData(600, 30, "after 10 minutes")]
    [InlineData(60, 5, "after 1 minute ")]
    [InlineData(90, 5, "after 90 seconds")]
    public void Advice_WhenWindowsLocksFirst(int windowsSeconds, int minutes, string fragment)
    {
        string? advice = IdleAdvice.WindowsLocksFirst(windowsSeconds, minutes);
        Assert.NotNull(advice);
        Assert.Contains(fragment, advice);
        Assert.Contains("set this shorter", advice);
    }
}

public class TestHooksTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Key == name).Value;

    private static readonly Func<string, string?> AllSet = Env(
        (TestHooks.IdleVar, "idle"), (TestHooks.BusyVar, "1"), (TestHooks.MinuteVar, "2000"));

    [Fact]
    public void RealMode_IgnoresEveryHook()
    {
        // Nothing in the environment may change how a real tray decides to cover.
        var hooks = TestHooks.FromEnvironment(testMode: false, AllSet);
        Assert.Null(hooks.Idle);
        Assert.Null(hooks.Busy);
        Assert.Equal(TimeSpan.FromMinutes(1), hooks.Minute);
    }

    [Fact]
    public void TestMode_ReadsTheHooks()
    {
        var hooks = TestHooks.FromEnvironment(testMode: true, AllSet);
        Assert.Equal(TimeSpan.FromDays(1), hooks.Idle!.IdleFor());
        Assert.NotNull(hooks.Busy!.BusyReason());
        Assert.Equal(TimeSpan.FromSeconds(2), hooks.Minute);
    }

    [Fact]
    public void TestMode_Active_And_Defaults()
    {
        var hooks = TestHooks.FromEnvironment(testMode: true, Env((TestHooks.IdleVar, " ACTIVE ")));
        Assert.Equal(TimeSpan.Zero, hooks.Idle!.IdleFor());
        Assert.Null(hooks.Busy);
        Assert.Equal(TimeSpan.FromMinutes(1), hooks.Minute);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("49")]
    [InlineData("60001")]
    [InlineData("soon")]
    public void TestMode_BadMinuteIsIgnored(string value) =>
        Assert.Equal(TimeSpan.FromMinutes(1), TestHooks.FromEnvironment(true, Env((TestHooks.MinuteVar, value))).Minute);
}

public class IdleMonitorTests
{
    private sealed class FakeClock : IClock
    {
        public TimeSpan Now { get; set; }
    }

    private sealed class MutableIdle : IIdleSource
    {
        public TimeSpan Value { get; set; }
        public TimeSpan IdleFor() => Value;
    }

    private sealed class CountingBusy : IScreenBusySource
    {
        public string? Reason { get; set; }
        public int Calls { get; private set; }
        public string? BusyReason() { Calls++; return Reason; }
    }

    private sealed class Harness
    {
        public FakeClock Clock { get; } = new();
        public MutableIdle Idle { get; } = new();
        public CountingBusy Busy { get; } = new();
        public AutoCoverSettings Settings { get; } = new() { Enabled = true, Minutes = 1 };
        public IdleConditions Conditions { get; set; }
        public List<TimeSpan> Warnings { get; } = new();
        public int Covers { get; private set; }
        public List<string> Log { get; } = new();
        public IdleMonitor M { get; }

        public Harness()
        {
            M = new IdleMonitor(Clock, Idle, Busy, TimeSpan.FromMinutes(1), () => Settings, () => Conditions,
                Warnings.Add, () => Covers++, Log.Add, startTimer: false);
        }

        /// <summary>Advances time with no input and ticks.</summary>
        public IdleDecision Advance(double seconds)
        {
            Clock.Now += TimeSpan.FromSeconds(seconds);
            Idle.Value += TimeSpan.FromSeconds(seconds);
            return M.Tick();
        }
    }

    [Fact]
    public void WarnsThenCovers_UsingTheSettings()
    {
        var h = new Harness();
        Assert.Equal(IdleDecision.None, h.Advance(44));
        Assert.Equal(IdleDecision.Warn, h.Advance(1));
        Assert.Equal(new[] { TimeSpan.FromSeconds(15) }, h.Warnings);
        Assert.Equal(IdleDecision.Cover, h.Advance(15));
        Assert.Equal(1, h.Covers);
    }

    [Fact]
    public void ScreenBusy_HoldsItBack_AndIsLoggedOnceEachWay()
    {
        var h = new Harness();
        h.Busy.Reason = "presentation mode is on";
        for (int i = 0; i < 40; i++) Assert.Equal(IdleDecision.None, h.Advance(3));
        Assert.Equal(new[] { "auto-cover held back: presentation mode is on" }, h.Log);
        h.Busy.Reason = null;
        h.Advance(3);
        Assert.Equal("auto-cover no longer held back", h.Log[^1]);
        Assert.Equal(0, h.Covers);
    }

    [Fact]
    public void SkipWhenBusyOff_IgnoresTheBusyCheck()
    {
        var h = new Harness();
        h.Settings.SkipWhenBusy = false;
        h.Busy.Reason = "a full-screen app is open";
        h.Advance(45); h.Advance(15);
        Assert.Equal(1, h.Covers);
        Assert.Equal(0, h.Busy.Calls);
    }

    [Fact]
    public void Disabled_DoesNotAskWindowsAnything()
    {
        var h = new Harness();
        h.Settings.Enabled = false;
        for (int i = 0; i < 100; i++) h.Advance(60);
        Assert.Equal(0, h.Busy.Calls);
        Assert.Equal(0, h.Covers);
        Assert.Empty(h.Warnings);
    }

    [Fact]
    public void CurtainUp_HoldsItBack()
    {
        var h = new Harness { Conditions = new IdleConditions(CurtainUp: true) };
        for (int i = 0; i < 100; i++) h.Advance(60);
        Assert.Equal(0, h.Covers);
        Assert.Equal(0, h.Busy.Calls);
    }

    [Fact]
    public void TestMinute_ScalesTheWarningAndTheTick()
    {
        var m = new IdleMonitor(new FakeClock(), new MutableIdle(), new CountingBusy(), TimeSpan.FromSeconds(2),
            () => new AutoCoverSettings(), () => default, _ => { }, () => { }, _ => { }, startTimer: false);
        Assert.Equal(TimeSpan.FromMilliseconds(500), m.WarningLead);
        Assert.Equal(TimeSpan.FromMilliseconds(100), m.TickInterval);

        var real = new IdleMonitor(new FakeClock(), new MutableIdle(), new CountingBusy(), TimeSpan.FromMinutes(1),
            () => new AutoCoverSettings(), () => default, _ => { }, () => { }, _ => { }, startTimer: false);
        Assert.Equal(TimeSpan.FromSeconds(15), real.WarningLead);
        Assert.Equal(TimeSpan.FromSeconds(3), real.TickInterval);
    }
}
