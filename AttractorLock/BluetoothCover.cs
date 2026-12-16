using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace AttractorLock;

/// <summary>What the presence source last saw of your phone.</summary>
internal enum PresenceState
{
    /// <summary>Connected to this PC.</summary>
    Near,
    /// <summary>Paired but not connected: out of range, or the phone dropped the link.</summary>
    Away,
    /// <summary>Bluetooth is off on this PC, or there's no adapter.</summary>
    RadioOff,
    /// <summary>Nothing known yet (starting, device not found, reading failed). Changes nothing.</summary>
    Unknown,
}

/// <param name="SignalDbm">Signal strength when Windows reports it; slow and noisy for idle phones.</param>
/// <param name="Note">Why, in plain words, for the log (for example "Bluetooth is off").</param>
internal sealed record PresenceReading(PresenceState State, int? SignalDbm = null, string? Note = null)
{
    public static PresenceReading Unknown(string note) => new(PresenceState.Unknown, null, note);

    public override string ToString() =>
        State.ToString().ToLowerInvariant() + (SignalDbm is { } s ? $" ({s} dBm)" : "") + (Note is { } n ? $": {n}" : "");
}

/// <summary>Where readings come from. <see cref="Read"/> must return at once: the real source reads in the background.</summary>
internal interface IPresenceSource : IDisposable
{
    PresenceReading Read();
}

/// <summary>A paired Bluetooth device, for the Settings picker.</summary>
internal sealed record BluetoothDeviceChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>What the Settings window needs to show the Bluetooth section.</summary>
internal sealed record BluetoothSettingsInfo(
    Func<Task<IReadOnlyList<BluetoothDeviceChoice>>> ListPairedDevices,
    Func<Task<bool?>> RadioOn,
    Func<string, Task<PresenceReading>> CheckDevice,
    bool DynamicLockOn);

internal enum PresenceDecision
{
    None,
    /// <summary>The phone was away for the chosen number of seconds.</summary>
    CoverAway,
    /// <summary>Bluetooth went off while armed (decision 8).</summary>
    CoverRadioOff,
}

/// <summary>
/// Decides when your phone has left. Pure logic, so every sequence can be unit-tested.
///
/// Rules:
///   - It only ever covers the screen. Nothing here can remove a curtain (decision 9).
///   - It arms only after seeing your phone near for <see cref="ArmAfterSeconds"/> in a row. A phone
///     that never connects never arms, so it never covers by mistake.
///   - Armed, away (or a weak signal, if a threshold is set) for the chosen seconds in a row: cover.
///   - Armed, Bluetooth off for <see cref="RadioOffConfirmSeconds"/>: cover (decision 8).
///   - After covering it disarms, so a phone at the edge of range can't cover again and again; it
///     arms again once the phone has been back for <see cref="ArmAfterSeconds"/>.
///   - Unknown readings change nothing. <see cref="Restart"/> (curtain closed, unlock, wake) starts
///     the count again, so a full period passes before it decides.
/// A "second" is a parameter so tests can run faster.
/// </summary>
internal sealed class PresencePolicy
{
    public const int ArmAfterSeconds = 10;
    public const int RadioOffConfirmSeconds = 3;

    private readonly TimeSpan _second;
    private TimeSpan? _nearSince;
    private TimeSpan? _awaySince;
    private TimeSpan? _offSince;

    public bool Armed { get; private set; }

    public PresencePolicy(TimeSpan second) => _second = second;

    public static PresenceState Classify(PresenceReading r, int? weakSignalDbm) =>
        r.State == PresenceState.Near && weakSignalDbm is { } weak && r.SignalDbm is { } s && s < weak
            ? PresenceState.Away
            : r.State;

    public PresenceDecision Update(PresenceReading reading, TimeSpan now, int awaySeconds, int? weakSignalDbm)
    {
        switch (Classify(reading, weakSignalDbm))
        {
            case PresenceState.Near:
                _awaySince = _offSince = null;
                _nearSince ??= now;
                if (!Armed && now - _nearSince.Value >= _second * ArmAfterSeconds) Armed = true;
                return PresenceDecision.None;

            case PresenceState.Away:
                _nearSince = _offSince = null;
                if (!Armed) return PresenceDecision.None;
                _awaySince ??= now;
                return now - _awaySince.Value >= _second * awaySeconds ? Fire(PresenceDecision.CoverAway) : PresenceDecision.None;

            case PresenceState.RadioOff:
                _nearSince = _awaySince = null;
                if (!Armed) return PresenceDecision.None;
                _offSince ??= now;
                return now - _offSince.Value >= _second * RadioOffConfirmSeconds ? Fire(PresenceDecision.CoverRadioOff) : PresenceDecision.None;

            default:
                return PresenceDecision.None;
        }
    }

    /// <summary>Starts every count again. Stays armed: your phone was here before.</summary>
    public void Restart()
    {
        _nearSince = _awaySince = _offSince = null;
    }

    /// <summary>Back to waiting for the phone (a new device was chosen, or the feature was turned off).</summary>
    public void Disarm()
    {
        Armed = false;
        Restart();
    }

    private PresenceDecision Fire(PresenceDecision d)
    {
        Disarm();
        return d;
    }
}

/// <summary>Why Bluetooth cover is holding back right now.</summary>
internal sealed record PresenceConditions(bool CurtainUp, bool SessionLocked, bool RemoteSession)
{
    public bool AnyPause => CurtainUp || SessionLocked || RemoteSession;
}

/// <summary>
/// Runs <see cref="PresencePolicy"/> on a timer in the tray. It makes the presence source for the
/// chosen device (and a new one when the device changes), logs every change of what it sees (the
/// data the plan's measuring spike asks for), and asks the tray to cover. <see cref="Tick"/> is
/// public so tests can drive it.
/// </summary>
internal sealed class BluetoothMonitor : IDisposable
{
    private readonly IClock _clock;
    private readonly Func<BluetoothCoverSettings> _settings;
    private readonly Func<PresenceConditions> _conditions;
    private readonly Func<string, IPresenceSource> _createSource;
    private readonly Action<string> _cover;
    private readonly Action<string> _log;
    private readonly TimeSpan _second;
    private readonly PresencePolicy _policy;
    private readonly System.Windows.Forms.Timer? _timer;
    private IPresenceSource? _source;
    private string? _sourceDevice;
    private string? _lastLogged;
    private bool _lastArmed;
    private bool _wasPaused;

    public BluetoothMonitor(IClock clock, TimeSpan second, Func<BluetoothCoverSettings> settings, Func<PresenceConditions> conditions,
        Func<string, IPresenceSource> createSource, Action<string> cover, Action<string> log, bool startTimer)
    {
        _clock = clock;
        _second = second;
        _settings = settings;
        _conditions = conditions;
        _createSource = createSource;
        _cover = cover;
        _log = log;
        _policy = new PresencePolicy(second);

        if (startTimer)
        {
            _timer = new System.Windows.Forms.Timer { Interval = (int)Math.Clamp(second.TotalMilliseconds, 50, 1000) };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }
    }

    public bool Armed => _policy.Armed;

    /// <summary>The curtain closed, Windows was unlocked, or the PC woke: count from zero again.</summary>
    public void Restart() => _policy.Restart();

    public PresenceDecision Tick()
    {
        var s = _settings();
        if (!s.Enabled || string.IsNullOrWhiteSpace(s.DeviceId))
        {
            StopSource();
            return PresenceDecision.None;
        }
        if (_source is null || _sourceDevice != s.DeviceId)
        {
            StopSource();
            _policy.Disarm();
            try { _source = _createSource(s.DeviceId!); _sourceDevice = s.DeviceId; }
            catch (Exception ex) { _log($"bluetooth: couldn't watch the device: {ex.GetType().Name}: {ex.Message}"); return PresenceDecision.None; }
            _log($"bluetooth: watching {s.DeviceName ?? "the chosen device"}");
        }

        var reading = _source.Read();
        string text = reading.ToString();
        if (text != _lastLogged) { _log("bluetooth: " + text); _lastLogged = text; }

        var conditions = _conditions();
        if (conditions.AnyPause)
        {
            if (!_wasPaused) _policy.Restart();
            _wasPaused = true;
            return PresenceDecision.None;
        }
        if (_wasPaused) { _policy.Restart(); _wasPaused = false; }

        var decision = _policy.Update(reading, _clock.Now, s.Seconds, s.WeakSignalDbm);
        if (_policy.Armed != _lastArmed)
        {
            _log(_policy.Armed ? "bluetooth: armed (your phone is here)" : "bluetooth: not armed");
            _lastArmed = _policy.Armed;
        }
        switch (decision)
        {
            case PresenceDecision.CoverAway: _cover(CommandLineOptions.ReasonBluetooth); break;
            case PresenceDecision.CoverRadioOff: _cover(CommandLineOptions.ReasonBluetoothOff); break;
        }
        return decision;
    }

    private void StopSource()
    {
        if (_source is null) return;
        try { _source.Dispose(); } catch (Exception) { }
        _source = null;
        _sourceDevice = null;
        _lastLogged = null;
        _policy.Disarm();
        _lastArmed = false;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        StopSource();
    }
}

/// <summary>
/// Test mode only: reads the phone's state from a file the test writes, one word and an optional
/// signal: "near", "near -70", "away", "off". A missing or unreadable file reads as unknown.
/// </summary>
internal sealed class FilePresenceSource : IPresenceSource
{
    private readonly string _path;

    public FilePresenceSource(string path) => _path = path;

    public PresenceReading Read()
    {
        string text;
        try { text = File.ReadAllText(_path).Trim().ToLowerInvariant(); }
        catch (Exception) { return PresenceReading.Unknown("test file not readable"); }
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return PresenceReading.Unknown("test file empty");
        int? signal = parts.Length > 1 && int.TryParse(parts[1], out int dbm) ? dbm : null;
        return parts[0] switch
        {
            "near" => new PresenceReading(PresenceState.Near, signal, "test"),
            "away" => new PresenceReading(PresenceState.Away, signal, "test"),
            "off" => new PresenceReading(PresenceState.RadioOff, null, "test"),
            _ => PresenceReading.Unknown("test file says " + parts[0]),
        };
    }

    public void Dispose() { }

    /// <summary>What a test tray's Settings window lists as the paired devices.</summary>
    public static readonly BluetoothDeviceChoice TestDevice = new("test-device", "Test phone");
}

/// <summary>Whether Windows' own Dynamic lock is on, which would lock Windows soon after the curtain covers.</summary>
internal static class DynamicLock
{
    public static bool IsOn()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Winlogon");
            return key?.GetValue("EnableGoodbye") is int v && v == 1;
        }
        catch (Exception) { return false; }
    }
}
