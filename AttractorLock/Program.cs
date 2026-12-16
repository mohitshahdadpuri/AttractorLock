using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WpfApp = System.Windows.Application;

namespace AttractorLock;

/// <summary>
/// Entry point and mode dispatcher.
///
///   (no args)          -> tray listener: sits in the system tray, waits for the hotkey
///                         (Ctrl+Break by default) or the idle timer, and launches the curtain.
///                         This is what starts with Windows.
///   --test             -> tray listener in test mode (every curtain it starts is a test curtain).
///   --curtain          -> the full-screen privacy curtain (launched by the listener).
///   --curtain --test   -> curtain in test mode (logs instead of locking).
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = CommandLineOptions.Parse(args);
        return options.Curtain ? RunCurtain(options) : RunTray(options);
    }

    // ---------- Curtain process ----------
    private static int RunCurtain(CommandLineOptions options)
    {
        if (options.Test && !string.IsNullOrWhiteSpace(options.LockLogPath))
            CurtainLog.UseDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(options.LockLogPath))!);
        // A curtain started by hand (no --session) still gets an id, so its away events group together.
        Guid sessionId = options.Session ?? Guid.NewGuid();
        CurtainLog.Write($"curtain starting ({(options.Test ? "TEST mode" : "real mode")}" +
            $", reason {options.Reason ?? "unknown"}, session {sessionId:N})");
        var journal = new AwayJournal(AwayJournal.PathFor(options.Test, options.LockLogPath), sessionId);

        ILockAction lockAction = options.Test
            ? new SimulatedLockAction(options.LockLogPath)
            : new WindowsLockAction();

        // Last line of defence: if anything blows up before the session exists, lock rather
        // than leave the desktop exposed (the tray locks too, on the abnormal exit code).
        CurtainSession? session = null;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (session is not null) session.OnFatalError(e.ExceptionObject as Exception ?? new Exception("unknown"));
            else lockAction.Lock("error during startup");
        };

        // Only one curtain at a time; a second one would fight the first for focus.
        using var mutex = new Mutex(true, @"Local\AttractorLock.Curtain", out bool fresh);
        if (!fresh) { CurtainLog.Write("another curtain is already up; exiting"); return ExitCodes.AlreadyRunning; }

        // Refuse to start, without ever showing a window, unless a password can actually
        // be verified. Otherwise the user could be put behind a curtain nothing opens.
        var store = PasswordStore.CreateDefault();
        var status = store.TryLoad(out var stored);
        if (status != PasswordStatus.Valid || stored is null)
        {
            CurtainLog.Write($"refusing to start: password store is {status} ({store.FilePath})");
            return ExitCodes.ConfigInvalid;
        }

        // Windows Hello is off unless Settings turns it on; a missing or damaged settings file means off.
        SettingsStore.CreateDefault().TryLoad(out var appSettings);
        var helloSettings = appSettings.WindowsHello ?? new WindowsHelloSettings();
        IHelloVerifier? hello = helloSettings.Enabled
            ? HelloVerifiers.Create(options.Test, Environment.GetEnvironmentVariable, () => new WindowsHelloVerifier())
            : null;
        if (hello is FakeHelloVerifier fake) CurtainLog.Write($"windows hello: TEST fake verifier ({fake.Mode})");
        CurtainLog.Write("windows hello: " + (helloSettings.Enabled ? (helloSettings.TryFirst ? "on, tried first" : "on") : "off"));

        var app = new WpfApp { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        session = new CurtainSession(app, stored, lockAction, options.Test, journal, options.Reason,
            hello, helloSettings, HelloVerifiers.Timeout(options.Test, Environment.GetEnvironmentVariable));
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            session.OnFatalError(e.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();

        // Start inside the running dispatcher, so async continuations (WebView2 setup) come back
        // to the UI thread. Starting before app.Run() left the attractor permanently black.
        app.Startup += (_, _) => session.Start();
        int code = app.Run();
        CurtainLog.Write($"curtain exited with code {code}");
        return code;
    }

    // ---------- Tray listener process ----------
    private static int RunTray(CommandLineOptions options)
    {
        // Only one listener at a time. A test tray has its own name, so tests can run next to
        // the real tray without either one quitting.
        using var mutex = new Mutex(true, options.Test ? "AttractorLock.Tray.TestInstance" : "AttractorLock.Tray.SingleInstance", out bool fresh);
        if (!fresh) return 0;

        if (options.Test && !string.IsNullOrWhiteSpace(options.LockLogPath))
            CurtainLog.UseDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(options.LockLogPath))!);

        ApplicationConfiguration.Initialize();
        var trayOptions = new TrayOptions(options.Test, options.Test ? options.LockLogPath : null, TestHooks.FromEnvironment(options.Test));
        using var ctx = new TrayContext(PasswordStore.CreateDefault(), SettingsStore.CreateDefault(), trayOptions);
        System.Windows.Forms.Application.Run(ctx);
        return 0;
    }
}

/// <summary>
/// WinForms dialog to choose how the curtain unlocks: a fixed password (typed twice), or a
/// grid code (anchor + path + shift), with a practice grid showing what you'd type.
/// </summary>
internal sealed class PasswordSetupForm : Form
{
    private readonly RadioButton _fixedMode = new() { Text = "Fixed password", AutoSize = true, Checked = true };
    private readonly RadioButton _gridMode = new() { Text = "Grid code (different every time)", AutoSize = true };
    private readonly TextBox _p1 = new() { UseSystemPasswordChar = true, Width = 240 };
    private readonly TextBox _p2 = new() { UseSystemPasswordChar = true, Width = 240 };
    private readonly TextBox _anchor = new() { Width = 40, MaxLength = 1, CharacterCasing = CharacterCasing.Upper };
    private readonly TextBox _path = new() { Width = 160, CharacterCasing = CharacterCasing.Upper };
    private readonly CheckBox _shift = new() { Text = "Shift by one (type the next character: A→B, Z→A, 9→0)", AutoSize = true, Checked = true };
    private readonly Label _sample = new() { AutoSize = true, Font = new Font(FontFamily.GenericMonospace, 14f), Margin = new Padding(3, 6, 3, 6) };
    private readonly Label _answer = new() { AutoSize = true };
    private readonly FlowLayoutPanel _fixedPanel;
    private readonly FlowLayoutPanel _gridPanel;
    private GridChallenge? _sampleGrid;

    public string? Password { get; private set; }
    public GridSecret? Grid { get; private set; }

    public PasswordSetupForm()
    {
        Text = "Set access password";
        Icon = AppIcon.Load(SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false; MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(9);
        TopMost = true;

        _fixedPanel = Column(
            new Label { Text = "New password:", AutoSize = true },
            _p1,
            new Label { Text = "Confirm password:", AutoSize = true, Margin = new Padding(3, 10, 3, 0) },
            _p2);

        _gridPanel = Column(
            new Label
            {
                Text = "Each time you click Access, a new grid appears with your anchor in it once.\n" +
                       "Start at the anchor, follow your path (it wraps around the edges) and type\n" +
                       "the character you land on after each move.",
                AutoSize = true
            },
            Row(new Label { Text = "Anchor:", AutoSize = true, Anchor = AnchorStyles.Left }, _anchor,
                new Label { Text = "Path:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 3, 3, 3) }, _path),
            new Label { Text = $"Path moves: U D L R (or arrows), {GridSecret.MinPathLength}–{GridSecret.MaxPathLength} of them, e.g. R D D L", AutoSize = true, ForeColor = SystemColors.GrayText },
            _shift,
            new Label { Text = "Practice grid:", AutoSize = true, Margin = new Padding(3, 10, 3, 0) },
            _sample,
            Row(_answer, NewButton("New sample", (_, _) => { _sampleGrid = null; UpdatePreview(); })));
        _gridPanel.Visible = false;

        var save = NewButton("Save", (_, _) => Save());
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };

        var root = Column(
            Row(_fixedMode, _gridMode),
            _fixedPanel,
            _gridPanel,
            Row(save, cancel));
        Controls.Add(root);
        AcceptButton = save; CancelButton = cancel;

        _fixedMode.CheckedChanged += (_, _) => UpdateMode();
        _anchor.TextChanged += (_, _) => { _sampleGrid = null; UpdatePreview(); };
        _path.TextChanged += (_, _) => UpdatePreview();
        _shift.CheckedChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    private void UpdateMode()
    {
        _fixedPanel.Visible = _fixedMode.Checked;
        _gridPanel.Visible = _gridMode.Checked;
        (_fixedMode.Checked ? _p1 : _anchor).Focus();
    }

    private void UpdatePreview()
    {
        string? error = GridSecret.Validate(_anchor.Text, _path.Text);
        if (error is not null)
        {
            _sample.Text = string.Join("\n", Enumerable.Repeat(string.Join("  ", Enumerable.Repeat("·", GridChallenge.Size)), GridChallenge.Size));
            _answer.Text = _anchor.Text.Length == 0 && _path.Text.Length == 0 ? "Pick an anchor and a path." : error;
            return;
        }
        var secret = new GridSecret(_anchor.Text.Trim()[0], _path.Text, _shift.Checked);
        if (_sampleGrid is null || _sampleGrid.Cells.IndexOf(secret.Anchor) < 0)
            _sampleGrid = GridChallenge.Create(secret.Anchor);
        _sample.Text = _sampleGrid.ToString();
        _answer.Text = "You would type: " + secret.ExpectedAnswer(_sampleGrid);
    }

    private void Save()
    {
        if (_gridMode.Checked)
        {
            string? error = GridSecret.Validate(_anchor.Text, _path.Text);
            if (error is not null)
            {
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Grid = new GridSecret(_anchor.Text.Trim()[0], _path.Text, _shift.Checked);
        }
        else
        {
            string? error = PasswordPolicy.Validate(_p1.Text, _p2.Text);
            if (error is not null)
            {
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Password = _p1.Text;
        }
        DialogResult = DialogResult.OK;
    }

    private static Button NewButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += onClick;
        return b;
    }

    private static FlowLayoutPanel Column(params Control[] children) => Panel(FlowDirection.TopDown, children);
    private static FlowLayoutPanel Row(params Control[] children) => Panel(FlowDirection.LeftToRight, children);

    private static FlowLayoutPanel Panel(FlowDirection direction, Control[] children)
    {
        var p = new FlowLayoutPanel
        {
            FlowDirection = direction,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 3, 0, 3)
        };
        p.Controls.AddRange(children);
        return p;
    }
}
