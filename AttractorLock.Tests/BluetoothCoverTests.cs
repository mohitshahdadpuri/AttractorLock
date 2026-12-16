using Xunit;

namespace AttractorLock.Tests;

public class PresencePolicyTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly PresenceReading Near = new(PresenceState.Near);
    private static readonly PresenceReading Away = new(PresenceState.Away);
    private static readonly PresenceReading Off = new(PresenceState.RadioOff);
    private static readonly PresenceReading Unknown = PresenceReading.Unknown("test");

    /// <summary>A policy fed one reading per second from t=0, with "away" meaning 30 seconds.</summary>
    private sealed class Run
    {
        public PresencePolicy P { get; } = new(Second);
        public int T { get; private set; }
        public int? Weak { get; set; }
        public int AwaySeconds { get; set; } = 30;

        /// <summary>Feeds the reading for the given number of seconds; returns every decision that wasn't None.</summary>
        public List<(int At, PresenceDecision D)> Feed(PresenceReading r, int seconds)
        {
            var out_ = new List<(int, PresenceDecision)>();
            for (int i = 0; i < seconds; i++, T++)
            {
                var d = P.Update(r, TimeSpan.FromSeconds(T), AwaySeconds, Weak);
                if (d != PresenceDecision.None) out_.Add((T, d));
            }
            return out_;
        }

        public void Arm() { Feed(Near, PresencePolicy.ArmAfterSeconds + 1); Assert.True(P.Armed); }
    }

    [Fact]
    public void NeverSeenNear_NeverCovers()
    {
        var r = new Run();
        Assert.Empty(r.Feed(Away, 3600));
        Assert.Empty(r.Feed(Off, 60));
        Assert.False(r.P.Armed);
    }

    [Fact]
    public void ArmsOnlyAfterTenSecondsNearInARow()
    {
        var r = new Run();
        r.Feed(Near, PresencePolicy.ArmAfterSeconds);   // t = 0..9: 9 seconds have passed
        Assert.False(r.P.Armed);
        r.Feed(Away, 1);                                // a gap starts the count again
        r.Feed(Near, PresencePolicy.ArmAfterSeconds);
        Assert.False(r.P.Armed);
        r.Feed(Near, 1);
        Assert.True(r.P.Armed);
    }

    [Fact]
    public void AwayForTheChosenSeconds_CoversOnce_ThenDisarms()
    {
        var r = new Run();
        r.Arm();
        int awayFrom = r.T;
        var decisions = r.Feed(Away, 120);
        Assert.Single(decisions);
        Assert.Equal(PresenceDecision.CoverAway, decisions[0].D);
        Assert.Equal(awayFrom + 30, decisions[0].At);
        Assert.False(r.P.Armed);
    }

    [Fact]
    public void AShortBlip_DoesNotCover()
    {
        var r = new Run();
        r.Arm();
        for (int i = 0; i < 20; i++)
        {
            Assert.Empty(r.Feed(Away, 29));
            r.Feed(Near, 1);
        }
        Assert.True(r.P.Armed);
    }

    [Fact]
    public void FlappingAtTheEdge_CoversOnce_AndNotAgainUntilThePhoneHasBeenBackTenSeconds()
    {
        var r = new Run();
        r.Arm();
        Assert.Single(r.Feed(Away, 31));
        // Back for a few seconds at a time, then gone again: never armed, so never covers again.
        for (int i = 0; i < 10; i++)
        {
            r.Feed(Near, 5);
            Assert.Empty(r.Feed(Away, 60));
        }
        r.Arm();
        Assert.Single(r.Feed(Away, 31));
    }

    [Fact]
    public void BluetoothOffWhileArmed_CoversAfterThreeSeconds()
    {
        var r = new Run();
        r.Arm();
        int offFrom = r.T;
        var decisions = r.Feed(Off, 10);
        Assert.Single(decisions);
        Assert.Equal(PresenceDecision.CoverRadioOff, decisions[0].D);
        Assert.Equal(offFrom + PresencePolicy.RadioOffConfirmSeconds, decisions[0].At);
    }

    [Fact]
    public void BluetoothOffForAMoment_DoesNotCover()
    {
        var r = new Run();
        r.Arm();
        Assert.Empty(r.Feed(Off, PresencePolicy.RadioOffConfirmSeconds));
        r.Feed(Near, 1);
        Assert.Empty(r.Feed(Off, PresencePolicy.RadioOffConfirmSeconds));
        Assert.True(r.P.Armed);
    }

    [Fact]
    public void UnknownReadings_ChangeNothing()
    {
        var r = new Run();
        r.Arm();
        r.Feed(Away, 20);
        Assert.Empty(r.Feed(Unknown, 600));
        // The away count kept going through the unknown stretch: it isn't restarted by it.
        Assert.Single(r.Feed(Away, 1));
    }

    [Fact]
    public void UnknownReadings_NeverArm()
    {
        var r = new Run();
        Assert.Empty(r.Feed(Unknown, 600));
        Assert.False(r.P.Armed);
    }

    [Fact]
    public void WeakSignal_CountsAsAway_OnlyWhenAThresholdIsSet()
    {
        var weakNear = new PresenceReading(PresenceState.Near, -90);
        var r = new Run();
        r.Arm();
        Assert.Empty(r.Feed(weakNear, 120));   // no threshold: connected is near

        var w = new Run { Weak = -80 };
        w.Arm();
        var d = w.Feed(weakNear, 40);
        Assert.Single(d);
        Assert.Equal(PresenceDecision.CoverAway, d[0].D);
    }

    [Fact]
    public void MissingSignal_IsNear_EvenWithAThreshold()
    {
        var r = new Run { Weak = -80 };
        r.Arm();
        Assert.Empty(r.Feed(new PresenceReading(PresenceState.Near, null), 120));
    }

    [Theory]
    [InlineData(-60, "Near")]
    [InlineData(-80, "Near")]
    [InlineData(-81, "Away")]
    public void Classify_ComparesTheSignalWithTheThreshold(int dbm, string expected) =>
        Assert.Equal(Enum.Parse<PresenceState>(expected), PresencePolicy.Classify(new PresenceReading(PresenceState.Near, dbm), -80));

    [Fact]
    public void Restart_StartsTheCountAgain_ButStaysArmed()
    {
        var r = new Run();
        r.Arm();
        r.Feed(Away, 25);
        r.P.Restart();
        Assert.True(r.P.Armed);
        Assert.Empty(r.Feed(Away, 29));
        Assert.Single(r.Feed(Away, 2));
    }

    [Fact]
    public void Disarm_NeedsThePhoneBackBeforeItCanCover()
    {
        var r = new Run();
        r.Arm();
        r.P.Disarm();
        Assert.Empty(r.Feed(Away, 600));
    }

    [Fact]
    public void ChosenSeconds_AreHonoured()
    {
        var r = new Run { AwaySeconds = 10 };
        r.Arm();
        int from = r.T;
        Assert.Equal(from + 10, r.Feed(Away, 20).Single().At);
    }
}

public class BluetoothMonitorTests
{
    private sealed class FakeClock : IClock
    {
        public TimeSpan Now { get; set; }
    }

    private sealed class FakeSource : IPresenceSource
    {
        private readonly Func<PresenceReading> _read;
        public FakeSource(Func<PresenceReading> read) => _read = read;
        public bool Disposed { get; private set; }
        public PresenceReading Read() => _read();
        public void Dispose() => Disposed = true;
    }

    private sealed class Harness
    {
        public FakeClock Clock { get; } = new();
        public BluetoothCoverSettings Settings { get; } = new() { Enabled = true, DeviceId = "phone-1", DeviceName = "Phone", Seconds = 10 };
        public PresenceConditions Conditions { get; set; } = new(false, false, false);
        public List<string> Covers { get; } = new();
        public List<string> Logs { get; } = new();
        public List<FakeSource> Sources { get; } = new();
        public FakeSource Source => Sources[^1];
        public PresenceReading Current { get; set; } = PresenceReading.Unknown("starting");
        public BluetoothMonitor M { get; }

        public Harness()
        {
            M = new BluetoothMonitor(Clock, TimeSpan.FromSeconds(1), () => Settings, () => Conditions,
                id => { var s = new FakeSource(() => Current); Sources.Add(s); return s; },
                Covers.Add, Logs.Add, startTimer: false);
        }

        public void Tick(PresenceReading r, int seconds)
        {
            Current = r;
            for (int i = 0; i < seconds; i++)
            {
                M.Tick();
                Clock.Now += TimeSpan.FromSeconds(1);
            }
        }
    }

    private static readonly PresenceReading Near = new(PresenceState.Near, null, "connected");
    private static readonly PresenceReading Away = new(PresenceState.Away, null, "not connected");

    [Fact]
    public void PhoneLeaves_CoversWithReasonBluetooth()
    {
        var h = new Harness();
        h.Tick(Near, 12);
        Assert.True(h.M.Armed);
        h.Tick(Away, 12);
        Assert.Equal(new[] { CommandLineOptions.ReasonBluetooth }, h.Covers);
    }

    [Fact]
    public void BluetoothTurnedOff_CoversWithReasonBluetoothOff()
    {
        var h = new Harness();
        h.Tick(Near, 12);
        h.Tick(new PresenceReading(PresenceState.RadioOff), 5);
        Assert.Equal(new[] { CommandLineOptions.ReasonBluetoothOff }, h.Covers);
    }

    [Fact]
    public void Off_WatchesNothing()
    {
        var h = new Harness();
        h.Settings.Enabled = false;
        h.Tick(Near, 60);
        Assert.Empty(h.Sources);
        Assert.Empty(h.Covers);
    }

    [Fact]
    public void NoDeviceChosen_WatchesNothing()
    {
        var h = new Harness();
        h.Settings.DeviceId = null;
        h.Tick(Near, 60);
        Assert.Empty(h.Sources);
    }

    [Fact]
    public void TurningItOff_StopsWatching_AndDisarms()
    {
        var h = new Harness();
        h.Tick(Near, 12);
        var first = h.Source;
        h.Settings.Enabled = false;
        h.M.Tick();
        Assert.True(first.Disposed);
        Assert.False(h.M.Armed);
    }

    [Fact]
    public void ADifferentDevice_GetsANewSource_AndMustBeSeenNearAgain()
    {
        var h = new Harness();
        h.Tick(Near, 12);
        Assert.True(h.M.Armed);
        h.Settings.DeviceId = "phone-2";
        h.Tick(Away, 60);
        Assert.Equal(2, h.Sources.Count);
        Assert.True(h.Sources[0].Disposed);
        Assert.Empty(h.Covers);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Paused_WhileCurtainUpWindowsLockedOrRemote(bool curtain, bool locked, bool remote)
    {
        var h = new Harness();
        h.Tick(Near, 12);
        h.Conditions = new PresenceConditions(curtain, locked, remote);
        h.Tick(Away, 120);
        Assert.Empty(h.Covers);
    }

    [Fact]
    public void AfterAPause_AFullPeriodPassesBeforeCovering()
    {
        var h = new Harness();
        h.Tick(Near, 12);
        h.Tick(Away, 8);
        h.Conditions = new PresenceConditions(true, false, false);   // curtain up
        h.Tick(Away, 5);
        h.Conditions = new PresenceConditions(false, false, false);
        h.Tick(Away, 9);
        Assert.Empty(h.Covers);
        h.Tick(Away, 3);
        Assert.Single(h.Covers);
    }

    [Fact]
    public void LogsEachChangeOnce()
    {
        var h = new Harness();
        h.Tick(Near, 12);
        h.Tick(Away, 3);
        Assert.Single(h.Logs, l => l == "bluetooth: near: connected");
        Assert.Single(h.Logs, l => l == "bluetooth: away: not connected");
        Assert.Contains("bluetooth: armed (your phone is here)", h.Logs);
        Assert.Contains(h.Logs, l => l.StartsWith("bluetooth: watching Phone"));
    }

    [Fact]
    public void ASourceThatFailsToStart_IsLoggedAndChangesNothing()
    {
        var logs = new List<string>();
        var covers = new List<string>();
        var settings = new BluetoothCoverSettings { Enabled = true, DeviceId = "x" };
        using var m = new BluetoothMonitor(new FakeClock(), TimeSpan.FromSeconds(1), () => settings,
            () => new PresenceConditions(false, false, false), _ => throw new InvalidOperationException("no adapter"),
            covers.Add, logs.Add, startTimer: false);
        Assert.Equal(PresenceDecision.None, m.Tick());
        Assert.Contains(logs, l => l.Contains("couldn't watch the device") && l.Contains("no adapter"));
        Assert.Empty(covers);
    }
}

public class FilePresenceSourceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "al-bt-" + Guid.NewGuid().ToString("N") + ".txt");

    public void Dispose() { try { File.Delete(_path); } catch (Exception) { } }

    private PresenceReading Read(string? text)
    {
        if (text is not null) File.WriteAllText(_path, text);
        return new FilePresenceSource(_path).Read();
    }

    [Theory]
    [InlineData("near", "Near", null)]
    [InlineData("NEAR -70\n", "Near", -70)]
    [InlineData("away", "Away", null)]
    [InlineData(" away -95 ", "Away", -95)]
    [InlineData("off", "RadioOff", null)]
    [InlineData("", "Unknown", null)]
    [InlineData("sideways", "Unknown", null)]
    [InlineData("near loud", "Near", null)]
    public void ParsesTheTestFile(string text, string state, int? dbm)
    {
        var r = Read(text);
        Assert.Equal(Enum.Parse<PresenceState>(state), r.State);
        Assert.Equal(dbm, r.SignalDbm);
    }

    [Fact]
    public void MissingFile_IsUnknown() => Assert.Equal(PresenceState.Unknown, Read(null).State);
}

public class BluetoothSettingsTests
{
    [Fact]
    public void OffByDefault_WithThirtySeconds()
    {
        var s = new AppSettings().Normalize().Bluetooth!;
        Assert.False(s.Enabled);
        Assert.Null(s.DeviceId);
        Assert.Equal(30, s.Seconds);
        Assert.Null(s.WeakSignalDbm);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(9, 10)]
    [InlineData(45, 45)]
    [InlineData(301, 300)]
    public void Seconds_AreClamped(int given, int expected)
    {
        var s = new AppSettings { Bluetooth = new BluetoothCoverSettings { Seconds = given } }.Normalize();
        Assert.Equal(expected, s.Bluetooth!.Seconds);
    }

    [Theory]
    [InlineData(-200, -100)]
    [InlineData(-75, -75)]
    [InlineData(0, -30)]
    public void WeakSignal_IsClamped(int given, int expected)
    {
        var s = new AppSettings { Bluetooth = new BluetoothCoverSettings { WeakSignalDbm = given } }.Normalize();
        Assert.Equal(expected, s.Bluetooth!.WeakSignalDbm);
    }

    [Fact]
    public void ABlankDevice_ClearsTheName()
    {
        var s = new AppSettings { Bluetooth = new BluetoothCoverSettings { DeviceId = "  ", DeviceName = "Old phone" } }.Normalize();
        Assert.Null(s.Bluetooth!.DeviceId);
        Assert.Null(s.Bluetooth.DeviceName);
    }

    [Fact]
    public void MissingSection_IsFilledIn()
    {
        var s = SettingsStore.Parse("{\"Version\":1}"u8.ToArray())!;
        Assert.NotNull(s.Bluetooth);
        Assert.False(s.Bluetooth!.Enabled);
    }

    [Fact]
    public void RoundTrips_AndKeepsUnknownFields()
    {
        var json = "{\"Bluetooth\":{\"Enabled\":true,\"DeviceId\":\"BluetoothLE#abc\",\"DeviceName\":\"Pixel\",\"Seconds\":45,\"Future\":1}}";
        var s = SettingsStore.Parse(System.Text.Encoding.UTF8.GetBytes(json))!;
        var back = SettingsStore.Parse(SettingsStore.Serialize(s))!;
        Assert.True(back.Bluetooth!.Enabled);
        Assert.Equal("BluetoothLE#abc", back.Bluetooth.DeviceId);
        Assert.Equal("Pixel", back.Bluetooth.DeviceName);
        Assert.Equal(45, back.Bluetooth.Seconds);
        Assert.Contains("Future", System.Text.Encoding.UTF8.GetString(SettingsStore.Serialize(back)));
    }

    [Fact]
    public void BluetoothOffReason_IsAccepted()
    {
        var o = CommandLineOptions.Parse(new[] { "--curtain", "--reason", "bluetooth-off" });
        Assert.Equal(CommandLineOptions.ReasonBluetoothOff, o.Reason);
    }
}

public class BluetoothAwaySummaryTests
{
    [Theory]
    [InlineData("bluetooth", "Screen covered when your phone went out of range")]
    [InlineData("bluetooth-off", "Screen covered when Bluetooth was turned off")]
    public void Timeline_SaysWhyTheScreenWasCovered(string reason, string expected)
    {
        var session = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.Now;
        var events = new List<AwayEvent>
        {
            new(now, session, AwayKinds.Covered, reason, null),
            new(now.AddMinutes(5), session, AwayKinds.UnlockedWithSecret, null, null),
        };
        var summary = new AwaySummary(AwaySession.Find(events, Guid.Parse(session))!);
        Assert.Contains(summary.Timeline, l => l.Contains(expected));
    }
}
