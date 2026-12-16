using System;

namespace AttractorLock;

internal enum CurtainState
{
    /// <summary>Curtain is up and guarding.</summary>
    Active,
    /// <summary>A lock was requested; waiting for Windows to report the session as locked.</summary>
    LockPending,
    /// <summary>Exit was requested; nothing else will happen.</summary>
    Exited,
}

/// <summary>
/// The curtain's rules, with no UI and no Win32 so every path can be unit-tested.
///
/// Safety contract:
///   - Correct password                 -> exit (clean), never locks.
///   - Wrong password / close attempt   -> lock Windows.
///   - Foreground lost (debounced)      -> lock Windows.
///   - Windows reports SessionLock      -> exit (clean). The Windows lock screen guards the
///                                         desktop now, so once you unlock Windows the
///                                         curtain is already gone. Nothing here depends
///                                         on the unlock notification arriving.
///   - SessionUnlock / logoff           -> exit (clean), as a backup.
///   - Lock refused (policy)            -> stay up; the password still works.
///   - Fatal error / hang               -> lock, then exit with an error code.
///   - Windows Hello (opt-in)           -> verified exits like the right password; too many
///                                         failed tries or no answer in time lock like a wrong
///                                         code; cancelled or unavailable changes nothing.
///                                         While a check is under way (and only then, for at
///                                         most <see cref="HelloTimeout"/>), the Windows Hello
///                                         prompt counts as ours for the focus guard.
/// Every decision is also written to the away journal (what happened, never what was typed),
/// so the tray can tell you about it when you're back.
/// Thread-safe: SystemEvents and the watchdog call in from other threads.
/// The exit callback is always invoked outside the internal lock.
/// </summary>
internal sealed class CurtainController
{
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan FocusLossConfirm = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan LockRetryInterval = TimeSpan.FromSeconds(5);
    /// <summary>Grace while the PC goes to sleep.</summary>
    public static readonly TimeSpan SuspendGrace = TimeSpan.FromSeconds(10);
    /// <summary>Grace after waking up (monitors reconnect, focus settles).</summary>
    public static readonly TimeSpan ResumeGrace = TimeSpan.FromSeconds(3);
    /// <summary>How long the Windows Hello prompt may stay up before Windows locks.</summary>
    public static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly ILockAction _lock;
    private readonly Action<int> _onExit;
    private readonly IAwayJournal _journal;
    private readonly TimeSpan _helloTimeout;

    private DateTime _graceUntil;
    private DateTime? _firstForeignSample;
    private DateTime? _lastLockAttempt;
    private DateTime? _helloUntil;

    public CurtainState State { get; private set; } = CurtainState.Active;
    public int? ExitCode { get; private set; }
    public string? LastLockReason { get; private set; }

    public CurtainController(ILockAction lockAction, Action<int> onExit, DateTime now, IAwayJournal? journal = null,
        TimeSpan? helloTimeout = null)
    {
        _lock = lockAction;
        _onExit = onExit;
        _journal = journal ?? NullAwayJournal.Instance;
        _helloTimeout = helloTimeout ?? HelloTimeout;
        _graceUntil = now + StartupGrace;
    }

    /// <summary>True while a Windows Hello check is under way.</summary>
    public bool HelloPending
    {
        get { lock (_gate) return _helloUntil is not null && State != CurtainState.Exited; }
    }

    public bool InGrace(DateTime now)
    {
        lock (_gate) return now < _graceUntil;
    }

    /// <summary>Gives the windows time to settle (e.g. after a monitor was plugged in).</summary>
    public void ExtendGrace(DateTime now, TimeSpan span)
    {
        lock (_gate)
        {
            var until = now + span;
            if (until > _graceUntil) _graceUntil = until;
            _firstForeignSample = null;
        }
    }

    public void PasswordSubmitted(bool correct, DateTime now)
    {
        if (correct)
        {
            lock (_gate) { if (State != CurtainState.Exited) _journal.Write(AwayKinds.UnlockedWithSecret); }
            Exit(ExitCodes.Clean);
            return;
        }
        lock (_gate)
        {
            if (State == CurtainState.Exited) return;
            bool? locked = RequestLockLocked("wrong password", now, force: true);
            _journal.Write(AwayKinds.WrongCode, Outcome(locked));
        }
    }

    /// <summary>Someone clicked Access. Only recorded; nothing changes.</summary>
    public void AccessOpened()
    {
        lock (_gate) { if (State != CurtainState.Exited) _journal.Write(AwayKinds.AccessOpened); }
    }

    /// <summary>The password dialog was cancelled. Recorded, and otherwise deliberately does nothing.</summary>
    public void Cancelled()
    {
        lock (_gate) { if (State != CurtainState.Exited) _journal.Write(AwayKinds.AccessCancelled); }
    }

    /// <summary>
    /// The Windows Hello prompt is about to open. Returns false, and nothing changes, when the
    /// curtain is exiting or a lock is under way: then no prompt may be shown.
    /// </summary>
    public bool HelloStarted(DateTime now)
    {
        lock (_gate)
        {
            if (State != CurtainState.Active) return false;
            _helloUntil = now + _helloTimeout;
            _firstForeignSample = null;
            return true;
        }
    }

    /// <summary>
    /// Windows Hello answered. An answer after the check was given up (deadline, sleep, exit) is
    /// ignored: by then the curtain has already locked or moved on.
    /// </summary>
    public void HelloFinished(HelloOutcome outcome, DateTime now)
    {
        lock (_gate)
        {
            if (State == CurtainState.Exited || _helloUntil is null) return;
            _helloUntil = null;
            _firstForeignSample = null;
            switch (outcome)
            {
                case HelloOutcome.Verified:
                    _journal.Write(AwayKinds.UnlockedWithSecret, AwayKinds.ByWindowsHello);
                    break;
                case HelloOutcome.Failed:
                    _journal.Write(AwayKinds.HelloFailed, Outcome(RequestLockLocked("windows hello failed", now, force: true)));
                    return;
                case HelloOutcome.Canceled:
                    _journal.Write(AwayKinds.HelloCancelled);
                    return;
                default:
                    return;   // unavailable: the password box opens; the session records why
            }
        }
        Exit(ExitCodes.Clean);
    }

    /// <summary>The check was given up without an answer (the PC went to sleep). Nothing is recorded.</summary>
    public void HelloAbandoned()
    {
        lock (_gate)
        {
            _helloUntil = null;
            _firstForeignSample = null;
        }
    }

    /// <summary>Windows Hello couldn't be offered. Only recorded.</summary>
    public void HelloUnavailable(HelloAvailability why)
    {
        lock (_gate) { if (State != CurtainState.Exited) _journal.Write(AwayKinds.HelloUnavailable, why.ToString()); }
    }

    /// <summary>Returns true if the close must be cancelled.</summary>
    public bool CloseRequested(DateTime now)
    {
        lock (_gate)
        {
            if (State == CurtainState.Exited) return false;
            bool? locked = RequestLockLocked("close attempted", now, force: false);
            if (locked is not null) _journal.Write(AwayKinds.CloseAttempt, Outcome(locked));
            return true;
        }
    }

    /// <param name="foregroundApp">Asked only when focus loss locks: the foreground process name, for the away report.</param>
    /// <param name="foregroundIsHelloPrompt">The foreground is the Windows Hello prompt. Counts as ours only during a Hello check.</param>
    public void ForegroundSample(bool foregroundIsOurs, DateTime now, Func<string?>? foregroundApp = null,
        bool foregroundIsHelloPrompt = false)
    {
        lock (_gate)
        {
            if (State == CurtainState.Exited) return;
            ExpirePendingLocked(now);

            if (_helloUntil is { } until && now >= until)
            {
                // Nobody answered the Hello prompt in time: the same as a hang.
                _helloUntil = null;
                _journal.Write(AwayKinds.HelloTimedOut, Outcome(RequestLockLocked("windows hello timed out", now, force: true)));
                return;
            }
            foregroundIsOurs = KeyFilter.ForegroundAllowed(foregroundIsOurs, _helloUntil is not null, foregroundIsHelloPrompt);

            if (foregroundIsOurs) { _firstForeignSample = null; return; }

            _firstForeignSample ??= now;
            if (now < _graceUntil) return;                                   // still settling
            if (now - _firstForeignSample.Value < FocusLossConfirm) return;  // debounce blips
            bool? locked = RequestLockLocked("focus lost", now, force: false);
            if (locked is null) return;
            string? app = null;
            try { app = foregroundApp?.Invoke(); } catch (Exception) { }
            _journal.Write(AwayKinds.FocusLost, Outcome(locked), app);
        }
    }

    public void SessionLocked()
    {
        lock (_gate) { if (State != CurtainState.Exited) _journal.Write(AwayKinds.WindowsLocked); }
        Exit(ExitCodes.Clean);
    }

    public void SessionUnlocked() => Exit(ExitCodes.Clean);
    public void SessionEnding() => Exit(ExitCodes.Clean);

    public void FatalError(string what) => LockThenExit("error: " + what, ExitCodes.Crashed, AwayKinds.Crashed);
    public void Hung() => LockThenExit("not responding", ExitCodes.Hung, AwayKinds.Hung);

    private void LockThenExit(string reason, int code, string awayKind)
    {
        lock (_gate)
        {
            if (State == CurtainState.Exited) return;
            LastLockReason = reason;
            try { _lock.Lock(reason); } catch (Exception) { /* exiting anyway; the tray locks too */ }
            // Written here because a hung curtain is then terminated, and the tray can't tell that from a kill.
            _journal.Write(awayKind);
        }
        Exit(code);
    }

    private void Exit(int code)
    {
        lock (_gate)
        {
            if (State == CurtainState.Exited) return;
            State = CurtainState.Exited;
            ExitCode = code;
        }
        _onExit(code);
    }

    private void ExpirePendingLocked(DateTime now)
    {
        // LockWorkStation said yes but Windows never reported the lock: re-arm.
        if (State == CurtainState.LockPending && _lastLockAttempt is { } t && now - t >= LockRetryInterval)
            State = CurtainState.Active;
    }

    private static string Outcome(bool? locked) => locked == true ? AwayKinds.Locked : AwayKinds.LockRefused;

    /// <summary>True if Windows accepted the lock, false if it refused, null if throttled (nothing tried).</summary>
    private bool? RequestLockLocked(string reason, DateTime now, bool force)
    {
        ExpirePendingLocked(now);
        // Throttle repeats (e.g. focus samples every 100 ms while a lock is under way, or
        // locking disabled by policy). A wrong password always gets a fresh attempt.
        if (!force && _lastLockAttempt is { } last && now - last < LockRetryInterval) return null;

        _lastLockAttempt = now;
        LastLockReason = reason;
        bool ok;
        try { ok = _lock.Lock(reason); }
        catch (Exception) { ok = false; }
        State = ok ? CurtainState.LockPending : CurtainState.Active;
        return ok;
    }
}
