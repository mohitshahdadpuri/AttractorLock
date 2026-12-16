using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AttractorLock;

/// <summary>Monotonic time. The real one is Environment.TickCount64; tests use a fake.</summary>
internal interface IClock
{
    TimeSpan Now { get; }
}

internal sealed class SystemClock : IClock
{
    public TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);
}

/// <summary>How long since the last keyboard or mouse input in this Windows session.</summary>
internal interface IIdleSource
{
    TimeSpan IdleFor();
}

/// <summary>Says whether something on screen should hold auto-cover back, and what.</summary>
internal interface IScreenBusySource
{
    /// <summary>Null when nothing is holding auto-cover back, otherwise a short reason for the log.</summary>
    string? BusyReason();
}

/// <summary>GetLastInputInfo. It follows the session the tray runs in.</summary>
internal sealed class Win32IdleSource : IIdleSource
{
    public TimeSpan IdleFor()
    {
        var info = new Native.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<Native.LASTINPUTINFO>() };
        if (!Native.GetLastInputInfo(ref info)) return TimeSpan.Zero;   // unknown: treat as active, never cover
        return IdlePolicy.IdleSince(info.dwTime, unchecked((uint)Environment.TickCount));
    }
}

/// <summary>
/// A full-screen app, a presentation or a game (SHQueryUserNotificationState), or an app keeping
/// the display on, as video players and call apps do (the system execution state).
/// </summary>
internal sealed class Win32ScreenBusySource : IScreenBusySource
{
    public string? BusyReason()
    {
        try
        {
            if (Native.SHQueryUserNotificationState(out int state) == 0)
            {
                switch (state)
                {
                    case Native.QUNS_BUSY: return "a full-screen app is open";
                    case Native.QUNS_RUNNING_D3D_FULL_SCREEN: return "a full-screen game or video is running";
                    case Native.QUNS_PRESENTATION_MODE: return "presentation mode is on";
                }
            }
            if (Native.CallNtPowerInformation(Native.SystemExecutionState, IntPtr.Zero, 0, out uint es, sizeof(uint)) == 0
                && (es & Native.ES_DISPLAY_REQUIRED) != 0)
                return "an app is keeping the display on (video or call)";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not available: fall back to the timer alone.
        }
        return null;
    }
}

internal sealed class FixedIdleSource : IIdleSource
{
    private readonly TimeSpan _idle;
    public FixedIdleSource(TimeSpan idle) => _idle = idle;
    public TimeSpan IdleFor() => _idle;
}

internal sealed class FixedScreenBusySource : IScreenBusySource
{
    private readonly string? _reason;
    public FixedScreenBusySource(string? reason) => _reason = reason;
    public string? BusyReason() => _reason;
}

/// <summary>
/// Test hooks for the tray, read from environment variables, and only when the tray was started
/// with --test. In real mode they are ignored, so nothing in the environment can change how a
/// real tray decides to cover.
///   ATTRACTORLOCK_TEST_IDLE        = idle | active   (fake input clock)
///   ATTRACTORLOCK_TEST_SCREEN_BUSY = 1               (pretend a full-screen app is open)
///   ATTRACTORLOCK_TEST_MINUTE_MS   = 50..60000       (how long an auto-cover "minute" is)
/// </summary>
/// <param name="BluetoothFile">Test mode only: Bluetooth cover reads your "phone" from this file (see <see cref="FilePresenceSource"/>).</param>
/// <param name="Second">How long a Bluetooth cover "second" lasts; shorter in tests.</param>
internal sealed record TestHooks(IIdleSource? Idle, IScreenBusySource? Busy, TimeSpan Minute, string? BluetoothFile = null, TimeSpan? Second = null)
{
    public const string IdleVar = "ATTRACTORLOCK_TEST_IDLE";
    public const string BusyVar = "ATTRACTORLOCK_TEST_SCREEN_BUSY";
    public const string MinuteVar = "ATTRACTORLOCK_TEST_MINUTE_MS";
    public const string BluetoothFileVar = "ATTRACTORLOCK_TEST_BLUETOOTH_FILE";
    public const string SecondVar = "ATTRACTORLOCK_TEST_SECOND_MS";

    public static TestHooks None { get; } = new(null, null, TimeSpan.FromMinutes(1));

    public TimeSpan BluetoothSecond => Second ?? TimeSpan.FromSeconds(1);

    public static TestHooks FromEnvironment(bool testMode, Func<string, string?>? getEnv = null)
    {
        if (!testMode) return None;
        getEnv ??= Environment.GetEnvironmentVariable;

        IIdleSource? idle = getEnv(IdleVar)?.Trim().ToLowerInvariant() switch
        {
            "idle" => new FixedIdleSource(TimeSpan.FromDays(1)),
            "active" => new FixedIdleSource(TimeSpan.Zero),
            _ => null,
        };
        IScreenBusySource? busy = getEnv(BusyVar)?.Trim() == "1" ? new FixedScreenBusySource("test: screen busy") : null;
        TimeSpan minute = int.TryParse(getEnv(MinuteVar), out int ms) && ms is >= 50 and <= 60_000
            ? TimeSpan.FromMilliseconds(ms)
            : TimeSpan.FromMinutes(1);
        string? btFile = getEnv(BluetoothFileVar) is { Length: > 0 } f ? f : null;
        TimeSpan? second = int.TryParse(getEnv(SecondVar), out int sms) && sms is >= 20 and <= 1000
            ? TimeSpan.FromMilliseconds(sms)
            : null;
        return new TestHooks(idle, busy, minute, btFile, second);
    }
}

/// <summary>
/// Runs <see cref="IdlePolicy"/> on a timer in the tray. The tray supplies the settings and the
/// pause conditions; this class gathers the input clock and the busy check and acts on the decision.
/// <see cref="Tick"/> is public so tests can drive it without waiting for the timer.
/// </summary>
internal sealed class IdleMonitor : IDisposable
{
    private readonly IClock _clock;
    private readonly IIdleSource _idle;
    private readonly IScreenBusySource _busy;
    private readonly Func<AutoCoverSettings> _settings;
    private readonly Func<IdleConditions> _conditions;
    private readonly Action<TimeSpan> _warn;
    private readonly Action _cover;
    private readonly Action<string> _log;
    private readonly TimeSpan _minute;
    private readonly IdlePolicy _policy;
    private readonly System.Windows.Forms.Timer? _timer;
    private string? _lastHold;

    public IdleMonitor(IClock clock, IIdleSource idle, IScreenBusySource busy, TimeSpan minute,
        Func<AutoCoverSettings> settings, Func<IdleConditions> conditions,
        Action<TimeSpan> warn, Action cover, Action<string> log, bool startTimer)
    {
        _clock = clock;
        _idle = idle;
        _busy = busy;
        _minute = minute;
        _settings = settings;
        _conditions = conditions;
        _warn = warn;
        _cover = cover;
        _log = log;
        _policy = new IdlePolicy(clock.Now);

        if (startTimer)
        {
            _timer = new System.Windows.Forms.Timer { Interval = (int)TickInterval.TotalMilliseconds };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }
    }

    /// <summary>The warning lead, scaled with the test minute: 15 seconds normally.</summary>
    public TimeSpan WarningLead => IdlePolicy.DefaultWarningLead * (_minute / TimeSpan.FromMinutes(1));

    /// <summary>Often enough to warn on time: every 3 seconds normally, faster in scaled tests.</summary>
    public TimeSpan TickInterval
    {
        get
        {
            var t = WarningLead / 5;
            if (t < TimeSpan.FromMilliseconds(50)) t = TimeSpan.FromMilliseconds(50);
            if (t > TimeSpan.FromSeconds(5)) t = TimeSpan.FromSeconds(5);
            return t;
        }
    }

    public void Restart() => _policy.Restart(_clock.Now);

    public IdleDecision Tick()
    {
        var s = _settings();
        var conditions = _conditions();
        var config = new IdleConfig(s.Enabled, _minute * s.Minutes, s.Warn, WarningLead);

        // Only ask Windows about full-screen apps when it can matter.
        string? busy = null;
        if (s.Enabled && s.SkipWhenBusy && !conditions.AnyPause)
        {
            busy = _busy.BusyReason();
            conditions = conditions with { ScreenBusy = busy is not null };
        }
        LogHoldChanges(s.Enabled, busy);

        var decision = _policy.Evaluate(_clock.Now, _idle.IdleFor(), config, conditions);
        switch (decision)
        {
            case IdleDecision.Warn: _warn(WarningLead); break;
            case IdleDecision.Cover: _cover(); break;
        }
        return decision;
    }

    private void LogHoldChanges(bool enabled, string? busy)
    {
        string? hold = enabled ? busy : null;
        if (hold == _lastHold) return;
        _log(hold is null ? "auto-cover no longer held back" : $"auto-cover held back: {hold}");
        _lastHold = hold;
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>When Windows itself locks after inactivity, so Settings can say so.</summary>
internal static class WindowsLockTimer
{
    /// <summary>Seconds, or null when Windows doesn't lock on inactivity. Never throws.</summary>
    public static int? Read()
    {
        int? best = null;
        try
        {
            if (Native.SystemParametersInfo(Native.SPI_GETSCREENSAVEACTIVE, 0, out int active, 0) && active != 0
                && Native.SystemParametersInfo(Native.SPI_GETSCREENSAVESECURE, 0, out int secure, 0) && secure != 0
                && Native.SystemParametersInfo(Native.SPI_GETSCREENSAVETIMEOUT, 0, out int timeout, 0) && timeout > 0)
                best = timeout;

            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
            if (key?.GetValue("InactivityTimeoutSecs") is int limit && limit > 0)
                best = best is null ? limit : Math.Min(best.Value, limit);
        }
        catch (Exception)
        {
            // Advice only.
        }
        return best;
    }
}
