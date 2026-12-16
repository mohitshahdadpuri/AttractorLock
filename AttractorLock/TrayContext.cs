using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AttractorLock;

/// <summary>How the tray was started.</summary>
/// <param name="ForcedTest">Started with --test: Test mode is on and can't be turned off, every
/// curtain gets --test, and the tray never calls LockWorkStation itself.</param>
/// <param name="LockLogPath">Test mode only: where simulated locks are written (passed on to curtains).</param>
internal sealed record TrayOptions(bool ForcedTest, string? LockLogPath, TestHooks Hooks)
{
    public static TrayOptions Real { get; } = new(false, null, TestHooks.None);
}

/// <summary>A curtain whose away report waits for the Windows unlock that follows it.</summary>
internal sealed record PendingAwayReport(Guid Session, string JournalPath, bool Test);

/// <summary>
/// Owns the tray icon and menu, the hidden message window, the cover hotkey, the idle monitor,
/// the away reports and the settings. Every way it starts a curtain only covers the screen; what removes the curtain is
/// decided inside the curtain process, unchanged.
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private static readonly TimeSpan PauseLength = TimeSpan.FromHours(1);

    private readonly PasswordStore _store;
    private readonly SettingsStore _settingsStore;
    private readonly TrayOptions _options;
    private readonly NotifyIcon _tray;
    private readonly HotkeyWindow _msgWindow;
    private readonly HotkeyBinding _hotkey;
    private readonly IdleMonitor _idle;
    private readonly BluetoothMonitor _bluetooth;
    private readonly IClock _clock = new SystemClock();
    private readonly SynchronizationContext _ui;
    private readonly ToolStripMenuItem _launchItem;
    private readonly ToolStripMenuItem _pauseItem;
    private AppSettings _settings;
    private Process? _curtain;
    private bool _testMode;
    private int _modalDepth;
    private bool _settingsOpen;
    private bool _sessionLocked;
    private TimeSpan? _pausedUntil;
    private bool _noPasswordNoticeShown;
    private PendingAwayReport? _pendingReport;
    private PendingAwayReport? _balloonReport;   // the balloon now showing is an away report
    private bool _reportOpen;
    private bool _disposed;

    public TrayContext(PasswordStore store, SettingsStore settingsStore, TrayOptions options)
    {
        _store = store;
        _settingsStore = settingsStore;
        _options = options;
        _testMode = options.ForcedTest;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        var settingsStatus = settingsStore.TryLoad(out _settings);
        Log($"tray starting ({(options.ForcedTest ? "TEST mode" : "real mode")}), settings {settingsStatus}");

        _msgWindow = new HotkeyWindow();
        _msgWindow.HotkeyPressed += (_, id) =>
        {
            if (HotkeyBinding.IsOurs(id)) LaunchCurtain(CommandLineOptions.ReasonHotkey);
        };
        _hotkey = new HotkeyBinding(new Win32HotkeyRegistrar(_msgWindow), _settings.Hotkey);
        Log(_hotkey.Registered ? $"hotkey {_hotkey.Current} registered" : $"hotkey {_hotkey.Current} is in use by another app");

        var menu = new ContextMenuStrip();
        _launchItem = new ToolStripMenuItem("", null, (_, _) => LaunchCurtain(CommandLineOptions.ReasonMenu));
        menu.Items.Add(_launchItem);
        _pauseItem = new ToolStripMenuItem("", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Away report…", null, (_, _) => OpenAwayReport(null));
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add("Set password…", null, (_, _) => { using (Modal()) SetPassword(); });
        var testItem = new ToolStripMenuItem("Test mode") { CheckOnClick = !options.ForcedTest, Checked = options.ForcedTest };
        if (options.ForcedTest) testItem.Text = "Test mode (started with --test)";
        else testItem.CheckedChanged += (_, _) => _testMode = testItem.Checked;
        menu.Items.Add(testItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => UpdateMenu();

        _tray = new NotifyIcon
        {
            Icon = AppIcon.Load(SystemInformation.SmallIconSize),
            Visible = true,
            ContextMenuStrip = menu
        };
        _tray.DoubleClick += (_, _) => LaunchCurtain(CommandLineOptions.ReasonTrayDoubleClick);
        _tray.BalloonTipClicked += (_, _) => { if (_balloonReport is { } r) OpenAwayReport(r); };
        UpdateMenu();
        AwayJournal.Trim(CurrentJournalPath, _settings.AwayReport!.KeepDays, DateTimeOffset.Now);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        var hooks = options.Hooks;
        _idle = new IdleMonitor(_clock,
            hooks.Idle ?? new Win32IdleSource(),
            hooks.Busy ?? new Win32ScreenBusySource(),
            hooks.Minute,
            () => _settings.AutoCover!,
            CurrentIdleConditions,
            lead => Notify($"Covering the screen in {Math.Max(1, (int)Math.Round(lead.TotalSeconds))} seconds. Move the mouse to cancel.", ToolTipIcon.Info),
            () => TryAutoLaunch(CommandLineOptions.ReasonIdle),
            Log,
            startTimer: true);
        _bluetooth = new BluetoothMonitor(_clock, hooks.BluetoothSecond,
            () => _settings.Bluetooth!,
            () => new PresenceConditions(CurtainUp, _sessionLocked, SystemInformation.TerminalServerSession),
            CreatePresenceSource,
            TryAutoLaunch,
            Log,
            startTimer: true);

        // One notice at a time: a balloon replaces the one before it.
        if (!_hotkey.Registered)
            Notify($"{_hotkey.Current} is used by another app, so it can't cover the screen. Pick another hotkey in Settings, or use this menu.", ToolTipIcon.Warning);
        else if (settingsStatus == SettingsStatus.Damaged)
            Notify("Your settings file was damaged, so the defaults are in use. Saving in Settings replaces it.", ToolTipIcon.Warning);
        else if (settingsStatus == SettingsStatus.Unreadable)
            Notify("Couldn't read your settings right now, so the defaults are in use until AttractorLock restarts.", ToolTipIcon.Warning);
        else if (!_settings.Notices!.AutoCoverIntroShown && !options.ForcedTest && _store.Status == PasswordStatus.Valid)
            ShowAutoCoverIntro();

        if (_store.Status != PasswordStatus.Valid)
        {
            using (Modal())
                EnsurePassword();   // first run (or damaged file): make the user pick a password
        }
    }

    // ---------- Curtain launches ----------

    private bool CurtainUp => _curtain is { HasExited: false };

    /// <summary>A launch the user asked for (hotkey, menu, double-click): may open the password dialog.</summary>
    private void LaunchCurtain(string reason)
    {
        if (CurtainUp) return;   // already up
        bool ok;
        using (Modal()) ok = EnsurePassword();
        if (!ok) return;
        StartCurtain(reason);
    }

    /// <summary>
    /// An automatic launch (idle now, Bluetooth later). Never opens a dialog, and does nothing while
    /// Windows is locked or disconnected: a curtain on a desktop nobody can see would only fight for focus.
    /// </summary>
    private void TryAutoLaunch(string reason)
    {
        if (CurtainUp || _sessionLocked) return;
        if (_store.Status != PasswordStatus.Valid)
        {
            if (!_noPasswordNoticeShown)
                Notify("Auto-cover skipped: no valid password is saved. Use \"Set password…\".", ToolTipIcon.Warning);
            _noPasswordNoticeShown = true;
            Log($"auto launch ({reason}) skipped: no valid password");
            return;
        }
        StartCurtain(reason);
    }

    private void StartCurtain(string reason)
    {
        // (Assembly.Location is empty in a single-file exe, so it can't be the fallback.)
        string exe = Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "AttractorLock.exe");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        psi.ArgumentList.Add("--curtain");
        bool test = _testMode;
        if (test)
        {
            psi.ArgumentList.Add("--test");
            if (_options.LockLogPath is { } log)
            {
                psi.ArgumentList.Add("--lock-log");
                psi.ArgumentList.Add(log);
            }
        }
        var session = Guid.NewGuid();
        psi.ArgumentList.Add("--reason");
        psi.ArgumentList.Add(reason);
        psi.ArgumentList.Add("--session");
        psi.ArgumentList.Add(session.ToString("N"));

        // After the hotkey we are allowed to hand foreground rights on; without this the curtain can
        // appear without keyboard focus. After an automatic launch it may be refused, and then the
        // curtain's own focus handling takes over (and locks Windows if it can't get the foreground).
        Native.AllowSetForegroundWindow(Native.ASFW_ANY);

        Process? p;
        try { p = Process.Start(psi); }
        catch (Exception ex) { Notify("Couldn't start the curtain: " + ex.Message, ToolTipIcon.Error); return; }
        if (p is null) { Notify("Couldn't start the curtain.", ToolTipIcon.Error); return; }

        Log($"curtain launched (reason {reason}, session {session:N}{(test ? ", TEST" : "")})");
        var report = new PendingAwayReport(session, JournalPathFor(test), test);
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => OnCurtainExited(p, report);
        _curtain = p;
    }

    /// <summary>Runs on a thread-pool thread. Locks immediately if the curtain died without a clean exit.</summary>
    private void OnCurtainExited(Process p, PendingAwayReport report)
    {
        bool test = report.Test;
        int code;
        try { code = p.ExitCode; } catch (Exception) { code = -1; }

        TrayAction action = CurtainExitPolicy.Decide(code);
        if (action == TrayAction.LockWorkstation)
        {
            if (!test) Native.LockWorkStation();   // don't wait for the UI thread
            else if (_options.LockLogPath is { } log)
                new SimulatedLockAction(log).Lock($"tray: curtain exited abnormally (code {code})");
            RecordAbnormalExit(report, code);
        }

        _ui.Post(_ =>
        {
            if (ReferenceEquals(_curtain, p)) _curtain = null;
            p.Dispose();
            if (_disposed) return;
            _idle.Restart();   // a full idle period before auto-cover may cover again
            _bluetooth.Restart();
            switch (action)
            {
                case TrayAction.NotifyConfigInvalid:
                    Notify("The curtain didn't start: no valid password is saved. Use \"Set password…\".", ToolTipIcon.Warning);
                    return;
                case TrayAction.None when code == ExitCodes.AlreadyRunning:
                    return;
            }
            AfterCurtain(report, lockedWindows: action == TrayAction.LockWorkstation);
        }, null);
    }

    // ---------- Away report ----------

    private string CurrentJournalPath => JournalPathFor(_testMode);

    private string JournalPathFor(bool test) => AwayJournal.PathFor(test, test ? _options.LockLogPath : null);

    /// <summary>
    /// The curtain can't record its own kill, so the tray does. A crash or hang the curtain already
    /// recorded itself (a hung curtain is terminated, which looks like a kill from here).
    /// </summary>
    private static void RecordAbnormalExit(PendingAwayReport report, int code)
    {
        var mine = AwaySession.Find(AwayJournal.ReadAll(report.JournalPath), report.Session);
        if (mine?.Events[^1].Kind is AwayKinds.Crashed or AwayKinds.Hung) return;
        string kind = code switch { ExitCodes.Crashed => AwayKinds.Crashed, ExitCodes.Hung => AwayKinds.Hung, _ => AwayKinds.Killed };
        new AwayJournal(report.JournalPath, report.Session).Write(kind);
    }

    /// <summary>
    /// Decides when the report for a finished curtain appears. If Windows locked (or the tray just
    /// locked it), it waits for you to sign back in to Windows; otherwise it shows straight away.
    /// A test curtain never really locks, so its report shows straight away too.
    /// </summary>
    private void AfterCurtain(PendingAwayReport report, bool lockedWindows)
    {
        var mine = AwaySession.Find(AwayJournal.ReadAll(report.JournalPath), report.Session);
        if (mine is null) return;
        bool windowsLocked = lockedWindows || mine.Events.Any(e => e.Kind == AwayKinds.WindowsLocked);
        if (windowsLocked && !report.Test)
        {
            _pendingReport = report;
            Log("away report waits for the Windows unlock");
            return;
        }
        ShowAwayReport(report);
    }

    private void ShowAwayReport(PendingAwayReport report)
    {
        _pendingReport = null;
        var away = _settings.AwayReport!;
        AwayJournal.Trim(report.JournalPath, away.KeepDays, DateTimeOffset.Now);
        var mine = AwaySession.Find(AwayJournal.ReadAll(report.JournalPath), report.Session);
        if (mine is null) return;
        var summary = new AwaySummary(mine);
        if (!summary.SomethingHappened && !away.ShowAlways)
        {
            Log("away report: nothing to report");
            return;
        }
        string text = (report.Test ? "[TEST] " : "") + summary.Headline + " Click for details.";
        Log("away report: " + summary.Headline);
        Notify(text, summary.SomethingHappened ? ToolTipIcon.Warning : ToolTipIcon.Info);
        _balloonReport = report;
    }

    private void OpenAwayReport(PendingAwayReport? report)
    {
        if (_reportOpen) return;
        _reportOpen = true;
        try
        {
            string path = report?.JournalPath ?? CurrentJournalPath;
            bool test = report?.Test ?? _testMode;
            using (Modal())
            using (var f = new AwayReportForm(path, test, report?.Session))
                f.ShowDialog();
        }
        finally { _reportOpen = false; }
    }

    /// <summary>Empties the journal of the current mode. Returns false if it couldn't.</summary>
    private bool ClearHistory()
    {
        bool ok = AwayJournal.Clear(CurrentJournalPath);
        Log(ok ? "away history cleared" : "away history could not be cleared");
        return ok;
    }

    // ---------- Auto-cover ----------

    private IdleConditions CurrentIdleConditions()
    {
        if (_pausedUntil is { } until && _clock.Now >= until)
        {
            _pausedUntil = null;
            UpdateMenu();
        }
        return new IdleConditions(
            CurtainUp: CurtainUp,
            SessionLocked: _sessionLocked,
            RemoteSession: SystemInformation.TerminalServerSession,   // decision 2: paused in Remote Desktop
            DialogOpen: _modalDepth > 0,
            UserPaused: _pausedUntil is not null);
    }

    // ---------- Bluetooth cover ----------

    /// <summary>A test tray reads its "phone" from the test file; a real tray watches the paired device.</summary>
    private IPresenceSource CreatePresenceSource(string deviceId) =>
        _options.ForcedTest && _options.Hooks.BluetoothFile is { } file
            ? new FilePresenceSource(file)
            : new BluetoothPresenceSource(deviceId, Log);

    private BluetoothSettingsInfo BluetoothInfo() =>
        _options.ForcedTest && _options.Hooks.BluetoothFile is not null
            ? new BluetoothSettingsInfo(
                () => System.Threading.Tasks.Task.FromResult<IReadOnlyList<BluetoothDeviceChoice>>(new[] { FilePresenceSource.TestDevice }),
                () => System.Threading.Tasks.Task.FromResult<bool?>(true),
                _ => System.Threading.Tasks.Task.FromResult(new FilePresenceSource(_options.Hooks.BluetoothFile!).Read()),
                DynamicLockOn: false)
            : new BluetoothSettingsInfo(BluetoothPresenceSource.ListPairedAsync, BluetoothPresenceSource.RadioOnAsync,
                BluetoothPresenceSource.CheckOnceAsync, DynamicLock.IsOn());

    private void TogglePause()
    {
        _pausedUntil = _pausedUntil is null ? _clock.Now + PauseLength : null;
        Log(_pausedUntil is null ? "auto-cover resumed" : "auto-cover paused for 1 hour");
        UpdateMenu();
    }

    private void ShowAutoCoverIntro()
    {
        Notify("New: AttractorLock can cover the screen by itself after a few minutes of inactivity. It's off; turn it on in Settings.", ToolTipIcon.Info);
        _settings.Notices!.AutoCoverIntroShown = true;
        TrySaveSettings(_settings, quiet: true);
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) =>
        _ui.Post(_ =>
        {
            if (_disposed) return;
            switch (e.Reason)
            {
                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.ConsoleDisconnect:
                case SessionSwitchReason.RemoteDisconnect:
                case SessionSwitchReason.SessionLogoff:
                    _sessionLocked = true;
                    break;
                case SessionSwitchReason.SessionUnlock:
                case SessionSwitchReason.ConsoleConnect:
                case SessionSwitchReason.RemoteConnect:
                case SessionSwitchReason.SessionLogon:
                    _sessionLocked = false;
                    _idle.Restart();
                    _bluetooth.Restart();
                    if (_pendingReport is { } pending) ShowAwayReport(pending);
                    break;
            }
        }, null);

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        _ui.Post(_ => { if (!_disposed) { _idle.Restart(); _bluetooth.Restart(); } }, null);   // on wake the timers start fresh
    }

    // ---------- Settings ----------

    private void OpenSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        try
        {
            using (Modal())
            using (var f = new SettingsForm(_settings.Clone(), _hotkey.Current, _hotkey.Registered, WindowsLockTimer.Read(),
                       SystemInformation.TerminalServerSession, TryApplyHotkey, _hotkey.Suspend, _hotkey.Resume, ClearHistory,
                       HelloVerifiers.Create(_options.ForcedTest, Environment.GetEnvironmentVariable, () => new WindowsHelloVerifier()).CheckAvailabilityAsync,
                       BluetoothInfo()))
            {
                if (f.ShowDialog() != DialogResult.OK) return;
                var next = f.Result;
                next.HotkeyText = _hotkey.Current.ToString();   // whatever TryApplyHotkey left registered
                if (TrySaveSettings(next, quiet: false))
                    Log($"settings saved (hotkey {_hotkey.Current}, auto-cover {(next.AutoCover!.Enabled ? next.AutoCover.Minutes + " min" : "off")})");
                _settings = next;
                _idle.Restart();
                _bluetooth.Restart();
                UpdateMenu();
            }
        }
        finally
        {
            _hotkey.Resume();
            _settingsOpen = false;
        }
    }

    /// <summary>Null when the hotkey is now registered, otherwise a message for the Settings window.</summary>
    private string? TryApplyHotkey(Hotkey next)
    {
        if (Hotkey.Validate(next) is { } error) return error;
        Hotkey before = _hotkey.Current;
        if (_hotkey.TryChange(next))
        {
            if (before != next) Log($"hotkey changed from {before} to {next}");
            return null;
        }
        Log($"hotkey {next} refused: in use by another app");
        return $"{SettingsForm.Display(next)} is already used by another app. Your hotkey is still {SettingsForm.Display(_hotkey.Current)}.";
    }

    private bool TrySaveSettings(AppSettings settings, bool quiet)
    {
        try
        {
            _settingsStore.Save(settings);
            return true;
        }
        catch (Exception ex)
        {
            Log("settings save failed: " + ex.Message);
            if (!quiet)
                MessageBox.Show("Couldn't save your settings: " + ex.Message + "\nThey apply until AttractorLock restarts.",
                    "AttractorLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private void UpdateMenu()
    {
        string hk = SettingsForm.Display(_hotkey.Current);
        _launchItem.Text = _hotkey.Registered ? $"Launch now ({hk})" : "Launch now";

        var auto = _settings.AutoCover!;
        _pauseItem.Visible = auto.Enabled;
        _pauseItem.Text = _pausedUntil is null
            ? "Pause auto-cover for 1 hour"
            : "Resume auto-cover";

        string text = _hotkey.Registered
            ? $"AttractorLock: {hk} covers the screen"
            : $"AttractorLock: {hk} IS IN USE, use the menu";
        if (auto.Enabled)
            text += _pausedUntil is null ? $"\nCovers after {auto.Minutes} min idle" : "\nAuto-cover paused";
        if (_settings.Bluetooth is { Enabled: true, DeviceId: not null })
            text += "\nCovers when your phone leaves";
        if (_testMode) text += "\nTest mode";
        _tray.Text = text.Length <= 127 ? text : text[..127];
    }

    // ---------- Password ----------

    /// <summary>Returns true once a verifiable password is stored.</summary>
    private bool EnsurePassword()
    {
        switch (_store.Status)
        {
            case PasswordStatus.Valid:
                return true;
            case PasswordStatus.Unreadable:
                Notify("Couldn't read the saved password file right now (in use by another program?). Try again in a moment.", ToolTipIcon.Warning);
                return false;
            case PasswordStatus.Corrupt:
                MessageBox.Show("The saved password file is damaged, so it could never unlock the curtain. Please set a new password.",
                    "AttractorLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                break;
        }
        SetPassword();
        return _store.Status == PasswordStatus.Valid;
    }

    private void SetPassword()
    {
        using var f = new PasswordSetupForm();
        if (f.ShowDialog() != DialogResult.OK) return;
        try
        {
            if (f.Grid is not null)
            {
                _store.SetGrid(f.Grid);
                Notify("Grid code saved.", ToolTipIcon.Info);
            }
            else if (!string.IsNullOrEmpty(f.Password))
            {
                _store.Set(f.Password);
                Notify("Password saved.", ToolTipIcon.Info);
            }
            _noPasswordNoticeShown = false;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't save the password: " + ex.Message + "\nYour previous password (if any) is unchanged.",
                "AttractorLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---------- Helpers ----------

    /// <summary>Marks a tray dialog as open, which holds auto-cover back until it closes.</summary>
    private ModalScope Modal() => new(this);

    private readonly struct ModalScope : IDisposable
    {
        private readonly TrayContext _owner;
        public ModalScope(TrayContext owner) { _owner = owner; owner._modalDepth++; }
        public void Dispose()
        {
            _owner._modalDepth--;
            if (_owner._modalDepth == 0 && !_owner._disposed) _owner._idle?.Restart();
        }
    }

    private void Notify(string text, ToolTipIcon icon)
    {
        _balloonReport = null;   // a new balloon replaces the one before it
        _tray.ShowBalloonTip(5000, _testMode ? "AttractorLock [TEST]" : "AttractorLock", text, icon);
    }

    private static void Log(string message) => CurtainLog.Write("[tray] " + message);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _idle.Dispose();
            _bluetooth.Dispose();
            _hotkey.UnregisterAll();
            _tray.Visible = false;
            _tray.Dispose();
            _msgWindow.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>RegisterHotKey on the tray's hidden message window.</summary>
internal sealed class Win32HotkeyRegistrar : IHotkeyRegistrar
{
    private readonly HotkeyWindow _window;
    public Win32HotkeyRegistrar(HotkeyWindow window) => _window = window;

    public bool Register(int id, Hotkey hotkey) =>
        Native.RegisterHotKey(_window.Handle, id, (uint)hotkey.Modifiers | Native.MOD_NOREPEAT, hotkey.Key);

    public void Unregister(int id) => Native.UnregisterHotKey(_window.Handle, id);
}

/// <summary>Invisible window that receives WM_HOTKEY.</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public event EventHandler<int>? HotkeyPressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
            HotkeyPressed?.Invoke(this, (int)m.WParam);
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
