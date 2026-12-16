using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AttractorLock;

/// <summary>
/// Wires the curtain together: one <see cref="CurtainWindow"/> per monitor, the keyboard
/// hook, the foreground guard, the hang watchdog, and Windows session events. All of them
/// feed the <see cref="CurtainController"/>, which decides what happens.
/// </summary>
internal sealed class CurtainSession
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan SimulatedLockDelay = TimeSpan.FromMilliseconds(1500);

    private readonly Application _app;
    private readonly StoredSecret _secret;
    private readonly bool _testMode;
    private readonly CurtainController _controller;
    private readonly IAwayJournal _journal;
    private readonly string? _reason;
    private readonly List<CurtainWindow> _windows = new();
    private readonly DispatcherTimer _sampler;
    private IReadOnlyList<MonitorInfo> _layout = Array.Empty<MonitorInfo>();
    private Task<CoreWebView2Environment>? _webEnv;
    private KeyboardBlocker? _blocker;
    private HangWatchdog? _watchdog;
    private readonly IHelloVerifier? _hello;
    private readonly WindowsHelloSettings _helloSettings;
    private CancellationTokenSource? _helloCancel;
    private bool _helloUnavailableRecorded;
    private string? _lastForeignDuringHello;
    private bool _dialogOpen;
    private bool _shutDown;

    /// <param name="hello">Windows Hello, used only when <paramref name="helloSettings"/> turns it on.</param>
    public CurtainSession(Application app, StoredSecret secret, ILockAction lockAction, bool testMode,
        IAwayJournal? journal = null, string? reason = null,
        IHelloVerifier? hello = null, WindowsHelloSettings? helloSettings = null, TimeSpan? helloTimeout = null)
    {
        _app = app;
        _secret = secret;
        _testMode = testMode;
        _journal = journal ?? NullAwayJournal.Instance;
        _reason = reason;
        _hello = hello;
        _helloSettings = helloSettings ?? new WindowsHelloSettings();
        _controller = new CurtainController(lockAction, OnControllerExit, DateTime.UtcNow, _journal, helloTimeout);
        _sampler = new DispatcherTimer(DispatcherPriority.Normal, app.Dispatcher) { Interval = SampleInterval };
        _sampler.Tick += OnSample;

        if (lockAction is SimulatedLockAction sim)
            sim.Locked += reason => app.Dispatcher.BeginInvoke(() => SimulateWindowsLock(reason));
    }

    public CurtainController Controller => _controller;

    public void Start()
    {
        _journal.Write(AwayKinds.Covered, _reason);
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _app.SessionEnding += OnSessionEnding;

        // Keys reach the Windows Hello prompt only while a Hello check is under way (for its PIN).
        _blocker = new KeyboardBlocker(() => KeyFilter.ForegroundAllowed(
            Native.ForegroundIsCurrentProcess(), _controller.HelloPending, _controller.HelloPending && Native.ForegroundIsHelloPrompt()));
        if (!_blocker.Installed) CurtainLog.Write("keyboard hook could NOT be installed");

        BuildWindows();
        if (_testMode && !_blocker.Installed)
            SetBanner("TEST MODE — WARNING: keyboard hook could not be installed");

        _watchdog = new HangWatchdog(() => _controller.Hung());
        _sampler.Start();
    }

    // ---------- Windows ----------

    private static IReadOnlyList<MonitorInfo> CurrentMonitors()
    {
        var monitors = Forms.Screen.AllScreens.Select(s =>
            new MonitorInfo(new ScreenRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height), s.Primary));
        var v = Forms.SystemInformation.VirtualScreen;
        return ScreenLayout.Compute(monitors, new ScreenRect(v.X, v.Y, v.Width, v.Height));
    }

    private void BuildWindows()
    {
        _layout = CurrentMonitors();
        CurtainLog.Write("monitors: " + string.Join(", ", _layout.Select(m =>
            $"{m.Bounds.Width}x{m.Bounds.Height}@{m.Bounds.X},{m.Bounds.Y}{(m.IsPrimary ? " primary" : "")}")));
        var old = _windows.ToList();
        _windows.Clear();

        int i = 0;
        foreach (var m in _layout)
        {
            var w = new CurtainWindow(m.Bounds, i++, _testMode);
            w.AccessRequested += (s, _) => OnAccessRequested((CurtainWindow)s!);
            w.CloseAttempted += OnCloseAttempted;
            _windows.Add(w);
            w.Show();
            _ = w.InitWebAsync(_webEnv ??= CreateWebEnvironment());
        }

        // New windows are up before old ones go, so the screen is never uncovered.
        foreach (var w in old) w.CloseForExit();

        ActivatePrimary();
    }

    private static Task<CoreWebView2Environment> CreateWebEnvironment()
    {
        // Keep the browser profile in LocalAppData. The default (next to the exe) fails
        // when the exe lives somewhere read-only like Program Files.
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AttractorLock", "WebView2");
        var task = CoreWebView2Environment.CreateAsync(null, dir);
        task.ContinueWith(t => CurtainLog.Write(t.IsFaulted
            ? $"WebView2 environment failed: {t.Exception?.GetBaseException().GetType().Name}: {t.Exception?.GetBaseException().Message}"
            : $"WebView2 environment created ({dir})"), TaskScheduler.Default);
        return task;
    }

    private void ActivatePrimary()
    {
        if (_windows.Count == 0) return;
        _windows[0].Activate();
        Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(_windows[0]).Handle);
        _windows[0].Focus();
    }

    private void SetBanner(string text)
    {
        foreach (var w in _windows) w.SetBanner(text);
    }

    // ---------- Inputs -> controller ----------

    private void OnSample(object? sender, EventArgs e)
    {
        _watchdog?.Beat();
        var now = DateTime.UtcNow;
        bool ours = Native.ForegroundIsCurrentProcess();
        bool helloPending = _controller.HelloPending;
        bool helloPrompt = !ours && helloPending && Native.ForegroundIsHelloPrompt();
        if (!ours && helloPending && !helloPrompt) LogForeignDuringHello();
        if (!ours && !helloPending && _controller.InGrace(now)) ActivatePrimary();   // still coming up: keep trying
        _controller.ForegroundSample(ours, now, Native.ForegroundProcessName, helloPrompt);
        // The check ended without an answer (deadline): close the prompt if it's still up.
        if (_helloCancel is not null && !_controller.HelloPending) _helloCancel.Cancel();
    }

    /// <summary>
    /// What took the foreground during a Hello check, if it wasn't the Hello prompt. Logged once per
    /// app, so a real-testing round shows which process the prompt really runs in.
    /// </summary>
    private void LogForeignDuringHello()
    {
        string path = Native.ForegroundProcessPath() ?? "(unknown)";
        if (path == _lastForeignDuringHello) return;
        _lastForeignDuringHello = path;
        CurtainLog.Write("windows hello: foreground is " + path + " (not the Hello prompt)");
    }

    private async void OnAccessRequested(CurtainWindow owner)
    {
        if (_dialogOpen || _controller.State == CurtainState.Exited) return;
        _dialogOpen = true;
        _controller.AccessOpened();
        try
        {
            bool helloReady = await HelloReadyAsync();
            if (helloReady && _helloSettings.TryFirst)
            {
                // Decision 6: straight to Hello; Cancel falls back to the password box.
                if (!await RunHelloAsync(owner)) return;
            }

            while (_controller.State != CurtainState.Exited)
            {
                // Grid mode: a new grid for every attempt, so an answer seen once is useless later.
                var grid = _secret is GridSecret g ? GridChallenge.Create(g.Anchor) : null;
                var dlg = grid is null
                    ? new InputDialog("Enter password to unlock:", owner, offerHello: helloReady)
                    : new InputDialog("Enter the code for this grid:", owner, grid, offerHello: helloReady);
                bool? ok = dlg.ShowDialog();
                if (dlg.HelloRequested)
                {
                    if (!await RunHelloAsync(owner)) return;
                    continue;
                }
                if (ok != true) { _controller.Cancelled(); return; }

                string typed = dlg.Result ?? "";
                // PBKDF2 off the UI thread so the curtain stays responsive.
                bool correct = await Task.Run(() => _secret switch
                {
                    StoredPassword p => p.Verify(typed),
                    GridSecret gs => gs.Verify(grid!, typed),
                    _ => false,
                });
                _controller.PasswordSubmitted(correct, DateTime.UtcNow);
                return;
            }
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    // ---------- Windows Hello ----------

    /// <summary>True when Windows Hello is turned on in Settings and Windows says it can be used now.</summary>
    private async Task<bool> HelloReadyAsync()
    {
        if (!_helloSettings.Enabled || _hello is null) return false;
        HelloAvailability availability;
        try
        {
            var check = _hello.CheckAvailabilityAsync();
            availability = await Task.WhenAny(check, Task.Delay(TimeSpan.FromSeconds(3))) == check
                ? await check
                : HelloAvailability.Unknown;
        }
        catch (Exception) { availability = HelloAvailability.Unknown; }
        if (availability == HelloAvailability.Available) return true;

        CurtainLog.Write($"windows hello: not available ({availability}); using the password box");
        if (!_helloUnavailableRecorded)
        {
            _helloUnavailableRecorded = true;
            _controller.HelloUnavailable(availability);
        }
        return false;
    }

    /// <summary>
    /// Shows the Windows Hello prompt over <paramref name="owner"/>. Returns true when the password
    /// box should open next (cancelled or unavailable), false when nothing more should happen
    /// (unlocked, locked, or the check was given up).
    /// </summary>
    private async Task<bool> RunHelloAsync(CurtainWindow owner)
    {
        if (_hello is null || !_controller.HelloStarted(DateTime.UtcNow)) return false;
        using var cancel = new CancellationTokenSource();
        _helloCancel = cancel;
        _lastForeignDuringHello = null;
        CurtainLog.Write("windows hello: prompt opened");
        HelloOutcome outcome;
        try
        {
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(owner).Handle;
            outcome = await _hello.VerifyAsync(hwnd, "Unlock the AttractorLock curtain", cancel.Token);
        }
        catch (OperationCanceledException) { outcome = HelloOutcome.Canceled; }
        catch (Exception ex)
        {
            CurtainLog.Write($"windows hello: {ex.GetType().Name}: {ex.Message}");
            outcome = HelloOutcome.Unavailable;
        }
        finally
        {
            _helloCancel = null;
        }

        // Timed out, given up for sleep, or the curtain is closing: that already decided everything.
        if (!_controller.HelloPending)
        {
            CurtainLog.Write("windows hello: answer ignored, the check had already ended");
            return false;
        }
        CurtainLog.Write("windows hello: " + outcome);
        _controller.HelloFinished(outcome, DateTime.UtcNow);
        if ((outcome is HelloOutcome.Canceled or HelloOutcome.Unavailable) && _controller.State == CurtainState.Active)
        {
            ActivatePrimary();
            return true;
        }
        return false;
    }

    private void OnCloseAttempted(object? sender, CancelEventArgs e)
    {
        e.Cancel = _controller.CloseRequested(DateTime.UtcNow);
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        CurtainLog.Write("session switch: " + e.Reason);
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                _controller.SessionLocked();
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.SessionLogoff:
                _controller.SessionUnlocked();
                break;
        }
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e) => _controller.SessionEnding();

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _app.Dispatcher.BeginInvoke(() => RefreshLayout(TimeSpan.FromSeconds(1)));

    /// <summary>Rebuilds the curtains if the monitors changed, then takes the foreground.</summary>
    private void RefreshLayout(TimeSpan grace)
    {
        if (_shutDown) return;
        _controller.ExtendGrace(DateTime.UtcNow, grace);
        if (!ScreenLayout.SameLayout(_layout, CurrentMonitors()))
        {
            CurtainLog.Write("display layout changed: rebuilding curtains");
            BuildWindows();
        }
        else
        {
            ActivatePrimary();
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        CurtainLog.Write("power: " + e.Mode);
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                _journal.Write(AwayKinds.Slept);
                // A Hello prompt left open would otherwise time out (and lock) while asleep.
                if (_controller.HelloPending)
                {
                    _controller.HelloAbandoned();
                    _app.Dispatcher.BeginInvoke(() => _helloCancel?.Cancel());
                }
                // Nothing is decided while the machine goes to sleep. If Windows asks for a
                // password on wake it locks now, and SessionLock closes the curtain.
                _controller.ExtendGrace(DateTime.UtcNow, CurtainController.SuspendGrace);
                break;
            case PowerModes.Resume:
                _journal.Write(AwayKinds.Woke);
                // No password on wake: the curtain is still up. Monitors reconnect and focus
                // bounces around for a moment, so take it back instead of locking for nothing.
                _app.Dispatcher.BeginInvoke(() => RefreshLayout(CurtainController.ResumeGrace));
                break;
        }
    }

    /// <summary>Test mode: show what would have happened, then behave as if Windows had locked.</summary>
    private void SimulateWindowsLock(string reason)
    {
        if (_shutDown) return;
        SetBanner($"TEST MODE — would LOCK Windows now ({reason}). Closing as a real lock would.");
        var t = new DispatcherTimer(DispatcherPriority.Normal, _app.Dispatcher) { Interval = SimulatedLockDelay };
        t.Tick += (_, _) => { t.Stop(); _controller.SessionLocked(); };
        t.Start();
    }

    /// <summary>Unhandled exception: lock first, then quit.</summary>
    public void OnFatalError(Exception ex)
    {
        CurtainLog.Write($"FATAL: {ex}");
        _controller.FatalError(ex.GetType().Name);
    }

    // ---------- Exit ----------

    private void OnControllerExit(int code)
    {
        CurtainLog.Write($"exit requested: code {code}" +
                         (_controller.LastLockReason is { } r ? $" (last lock reason: {r})" : ""));
        switch (code)
        {
            case ExitCodes.Hung:
                // UI thread is stuck, so an orderly shutdown can't run. The lock was already
                // requested; terminate. The tray sees a non-clean exit and locks too.
                Process.GetCurrentProcess().Kill();
                return;
            case ExitCodes.Crashed:
                Environment.Exit(code);
                return;
            default:
                _app.Dispatcher.BeginInvoke(() => Shutdown(code));
                return;
        }
    }

    private void Shutdown(int code)
    {
        if (_shutDown) return;
        _shutDown = true;
        _sampler.Stop();
        _helloCancel?.Cancel();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _watchdog?.Dispose();
        _blocker?.Dispose();
        foreach (var w in _windows) w.CloseForExit();
        _windows.Clear();
        _app.Shutdown(code);
    }
}
