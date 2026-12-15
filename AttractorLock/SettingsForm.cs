using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AttractorLock;

/// <summary>
/// The tray's Settings window: one section per feature. Nothing secret is shown or edited here;
/// the password stays in "Set password…". Later features add their own sections.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Func<Hotkey, string?> _tryApplyHotkey;
    private readonly Action _suspendHotkey;
    private readonly Action _resumeHotkey;
    private readonly int? _windowsLockSeconds;
    private readonly AppSettings _settings;

    private readonly HotkeyCaptureBox _hotkeyBox = new() { Width = 220 };
    private readonly Label _hotkeyStatus = new() { AutoSize = true, MaximumSize = new Size(460, 0) };
    private readonly CheckBox _autoEnabled = new() { Text = "Cover the screen after inactivity", AutoSize = true };
    private readonly NumericUpDown _autoMinutes = new()
    {
        Minimum = AutoCoverSettings.MinMinutes, Maximum = AutoCoverSettings.MaxMinutes, Width = 60
    };
    private readonly CheckBox _autoWarn = new() { Text = "Warn 15 seconds before", AutoSize = true };
    private readonly CheckBox _autoSkipBusy = new() { Text = "Not while a video, call or presentation is on screen", AutoSize = true };
    private readonly Label _autoNote = new() { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText };
    private readonly RadioButton _awayWhenSomething = new() { Text = "Only when something happened", AutoSize = true };
    private readonly RadioButton _awayAlways = new() { Text = "Every time", AutoSize = true };
    private readonly NumericUpDown _awayKeepDays = new()
    {
        Minimum = AwayReportSettings.MinKeepDays, Maximum = AwayReportSettings.MaxKeepDays, Width = 60
    };
    private readonly Label _awayStatus = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly CheckBox _helloEnabled = new() { Text = "Unlock with Windows Hello (face, fingerprint or Windows Hello PIN)", AutoSize = true };
    private readonly CheckBox _helloFirst = new() { Text = "Go straight to Windows Hello when I click Access", AutoSize = true };
    private readonly Label _helloStatus = new() { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText };
    private readonly Func<Task<HelloAvailability>>? _checkHello;
    private readonly CheckBox _btEnabled = new() { Text = "Cover the screen when my phone goes out of range", AutoSize = true };
    private readonly ComboBox _btDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, AccessibleName = "Phone" };
    private readonly NumericUpDown _btSeconds = new()
    {
        Minimum = BluetoothCoverSettings.MinSeconds, Maximum = BluetoothCoverSettings.MaxSeconds, Width = 60
    };
    private readonly Label _btStatus = new() { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText };
    private readonly BluetoothSettingsInfo? _bluetooth;
    private int _btCheck;   // only the newest device check may write the status
    private Hotkey _hotkey;
    private bool _capturing;

    /// <summary>The settings to save, valid after the window closes with OK.</summary>
    public AppSettings Result => _settings;

    /// <param name="tryApplyHotkey">Registers a hotkey right away. Returns null on success, otherwise why not.</param>
    /// <param name="suspendHotkey">Called while the capture box has focus, so pressing the current hotkey there doesn't cover the screen.</param>
    /// <param name="checkHello">Asks whether Windows Hello can be used on this PC, to show it in plain words.</param>
    public SettingsForm(AppSettings settings, Hotkey current, bool currentRegistered, int? windowsLockSeconds, bool remoteSession,
        Func<Hotkey, string?> tryApplyHotkey, Action suspendHotkey, Action resumeHotkey, Func<bool>? clearAwayHistory = null,
        Func<Task<HelloAvailability>>? checkHello = null, BluetoothSettingsInfo? bluetooth = null)
    {
        _checkHello = checkHello;
        _bluetooth = bluetooth;
        _settings = settings;
        _hotkey = current;
        _windowsLockSeconds = windowsLockSeconds;
        _tryApplyHotkey = tryApplyHotkey;
        _suspendHotkey = suspendHotkey;
        _resumeHotkey = resumeHotkey;

        Text = "AttractorLock settings";
        Icon = AppIcon.Load(SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false; MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(9);
        TopMost = true;

        // ---- Hotkey ----
        _hotkeyBox.Text = Display(current);
        _hotkeyBox.Captured += OnHotkeyCaptured;
        _hotkeyBox.Partial += (_, text) => _hotkeyBox.Text = text;
        _hotkeyBox.Enter += (_, _) => UpdateCapture();
        _hotkeyBox.Leave += (_, _) => { UpdateCapture(); _hotkeyBox.Text = Display(_hotkey); };
        Activated += (_, _) => UpdateCapture();
        Deactivate += (_, _) => UpdateCapture();
        SetHotkeyStatus(currentRegistered
            ? "Click the box and press the keys you want, for example Ctrl+Alt+End."
            : $"{Display(current)} is used by another app right now. Pick another one.", !currentRegistered);

        var hotkeyGroup = Group("Hotkey",
            new Label { Text = "Press this to cover the screen:", AutoSize = true },
            Row(_hotkeyBox, NewButton($"Reset to {Display(Hotkey.Default)}", (_, _) => SetHotkey(Hotkey.Default))),
            _hotkeyStatus);

        // ---- Auto-cover ----
        var auto = settings.AutoCover!;
        _autoEnabled.Checked = auto.Enabled;
        _autoMinutes.Value = Math.Clamp(auto.Minutes, AutoCoverSettings.MinMinutes, AutoCoverSettings.MaxMinutes);
        _autoWarn.Checked = auto.Warn;
        _autoSkipBusy.Checked = auto.SkipWhenBusy;
        _autoEnabled.CheckedChanged += (_, _) => UpdateAutoCover();
        _autoMinutes.ValueChanged += (_, _) => UpdateAutoCover();

        var autoGroup = Group("Auto-cover",
            _autoEnabled,
            Row(new Label { Text = "After", AutoSize = true, Anchor = AnchorStyles.Left }, _autoMinutes,
                new Label { Text = "minutes with no keyboard or mouse input", AutoSize = true, Anchor = AnchorStyles.Left }),
            _autoWarn,
            _autoSkipBusy,
            new Label
            {
                Text = "Auto-cover only ever covers the screen. Getting back in still needs your password or code." +
                       (remoteSession ? "\nIt's paused while you use this PC through Remote Desktop." : ""),
                AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText
            },
            _autoNote);
        UpdateAutoCover();

        // ---- Away report ----
        var away = settings.AwayReport!;
        _awayAlways.Checked = away.ShowAlways;
        _awayWhenSomething.Checked = !away.ShowAlways;
        _awayKeepDays.Value = Math.Clamp(away.KeepDays, AwayReportSettings.MinKeepDays, AwayReportSettings.MaxKeepDays);
        var clear = NewButton("Clear history", (_, _) =>
        {
            bool ok = clearAwayHistory?.Invoke() ?? false;
            _awayStatus.Text = ok ? "History cleared." : "Couldn't clear the history right now.";
        });
        clear.Enabled = clearAwayHistory is not null;

        var awayGroup = Group("Away report",
            new Label { Text = "Show a report when I come back:", AutoSize = true },
            Row(_awayWhenSomething, _awayAlways),
            Row(new Label { Text = "Keep the history for", AutoSize = true, Anchor = AnchorStyles.Left }, _awayKeepDays,
                new Label { Text = "days", AutoSize = true, Anchor = AnchorStyles.Left }),
            Row(clear, _awayStatus),
            new Label
            {
                Text = "The report lists what happened while the curtain was up, such as a wrong code or another app " +
                       "taking over the screen. It never records what was typed.",
                AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText
            });

        // ---- Windows Hello ----
        var hello = settings.WindowsHello!;
        _helloEnabled.Checked = hello.Enabled;
        _helloFirst.Checked = hello.TryFirst;
        _helloEnabled.CheckedChanged += (_, _) => _helloFirst.Enabled = _helloEnabled.Checked;
        _helloFirst.Enabled = _helloEnabled.Checked;
        _helloStatus.Text = checkHello is null ? "" : "Checking Windows Hello on this PC…";
        Shown += async (_, _) => await ShowHelloAvailabilityAsync();

        var helloGroup = Group("Windows Hello",
            _helloEnabled,
            _helloFirst,
            _helloStatus,
            new Label
            {
                Text = "This is a check on this PC only. It doesn't sign in to Windows and doesn't count as your " +
                       "company's sign-in check (MFA). If your PC uses endpoint MFA, leave it off. Your password or " +
                       "code always works too, and if Windows Hello fails too many times, Windows locks.",
                AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText
            });

        // ---- Bluetooth cover ----
        var bt = settings.Bluetooth!;
        _btEnabled.Checked = bt.Enabled;
        _btSeconds.Value = Math.Clamp(bt.Seconds, BluetoothCoverSettings.MinSeconds, BluetoothCoverSettings.MaxSeconds);
        if (bt.DeviceId is not null)
        {
            _btDevice.Items.Add(new BluetoothDeviceChoice(bt.DeviceId, bt.DeviceName ?? "Your saved device"));
            _btDevice.SelectedIndex = 0;
        }
        _btEnabled.CheckedChanged += (_, _) => UpdateBluetoothEnabled();
        _btDevice.SelectedIndexChanged += async (_, _) => await ShowDeviceStatusAsync();
        UpdateBluetoothEnabled();
        var refresh = NewButton("Refresh", async (_, _) => await LoadDevicesAsync());
        refresh.Enabled = bluetooth is not null;
        Shown += async (_, _) => await LoadDevicesAsync();

        var btGroup = Group("Bluetooth",
            _btEnabled,
            Row(new Label { Text = "Phone:", AutoSize = true, Anchor = AnchorStyles.Left }, _btDevice, refresh),
            Row(new Label { Text = "After", AutoSize = true, Anchor = AnchorStyles.Left }, _btSeconds,
                new Label { Text = "seconds out of range", AutoSize = true, Anchor = AnchorStyles.Left }),
            _btStatus,
            new Label
            {
                Text = "This only covers the screen. Your phone being near never unlocks it: you still need your " +
                       "password or code. It covers too if Bluetooth is turned off while your phone was here. It works " +
                       "best when your phone keeps a live link to this PC, for example with Phone Link.",
                AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText
            });

        var save = NewButton("Save", (_, _) => Save());
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        Controls.Add(Column(Row(Column(hotkeyGroup, autoGroup, btGroup), Column(awayGroup, helloGroup)), Row(save, cancel)));
        AcceptButton = save;
        CancelButton = cancel;
    }

    private async Task ShowHelloAvailabilityAsync()
    {
        if (_checkHello is null) return;
        HelloAvailability a;
        try { a = await _checkHello(); }
        catch (Exception) { a = HelloAvailability.Unknown; }
        if (IsDisposed) return;
        _helloStatus.Text = a == HelloAvailability.Available
            ? "Windows Hello on this PC: ready to use."
            : $"Windows Hello on this PC: {HelloText.Availability(a)}. Until it's ready, the curtain asks for your password or code.";
    }

    private void UpdateBluetoothEnabled() => _btDevice.Enabled = _btSeconds.Enabled = _btEnabled.Checked;

    private async Task LoadDevicesAsync()
    {
        if (_bluetooth is null) { _btStatus.Text = "Bluetooth isn't available here."; return; }
        _btStatus.Text = "Looking for paired devices…";
        bool? radio;
        System.Collections.Generic.IReadOnlyList<BluetoothDeviceChoice> devices;
        try
        {
            radio = await _bluetooth.RadioOn();
            devices = await _bluetooth.ListPairedDevices();
        }
        catch (Exception) { radio = null; devices = Array.Empty<BluetoothDeviceChoice>(); }
        if (IsDisposed) return;

        string? keep = (_btDevice.SelectedItem as BluetoothDeviceChoice)?.Id;
        var saved = _btDevice.SelectedItem as BluetoothDeviceChoice;
        _btDevice.BeginUpdate();
        _btDevice.Items.Clear();
        foreach (var d in devices) _btDevice.Items.Add(d);
        if (saved is not null && !devices.Any(d => d.Id == saved.Id))
            _btDevice.Items.Add(new BluetoothDeviceChoice(saved.Id, saved.Name + " (not paired now)"));
        for (int i = 0; i < _btDevice.Items.Count; i++)
            if (((BluetoothDeviceChoice)_btDevice.Items[i]!).Id == keep) _btDevice.SelectedIndex = i;
        _btDevice.EndUpdate();

        if (radio == false)
            _btStatus.Text = "Bluetooth is off on this PC, or it has no Bluetooth. Turn it on to use this.";
        else if (_btDevice.Items.Count == 0)
            _btStatus.Text = "No paired devices. Pair your phone in Windows Settings, Bluetooth & devices, then click Refresh.";
        else
            await ShowDeviceStatusAsync();
    }

    private async Task ShowDeviceStatusAsync()
    {
        if (_bluetooth is null || _btDevice.SelectedItem is not BluetoothDeviceChoice choice) return;
        int mine = ++_btCheck;
        _btStatus.Text = "Checking your phone…";
        PresenceReading r;
        try { r = await _bluetooth.CheckDevice(choice.Id); }
        catch (Exception) { r = PresenceReading.Unknown("check failed"); }
        if (IsDisposed || mine != _btCheck) return;
        string text = r.State switch
        {
            PresenceState.Near => "Your phone is connected now.",
            PresenceState.Away => "Your phone isn't connected right now. This only works while it keeps a live link to this PC " +
                                  "(for example Phone Link). Until it has been connected for 10 seconds, it never covers.",
            PresenceState.RadioOff => "Bluetooth is off on this PC. Turn it on to use this.",
            _ => "Couldn't check your phone right now.",
        };
        if (_bluetooth.DynamicLockOn)
            text += " Windows' own Dynamic lock is on too, so Windows also locks itself about a minute after your phone leaves.";
        _btStatus.Text = text;
    }

    /// <summary>The hotkey as people read it, with Windows' names for punctuation keys.</summary>
    public static string Display(Hotkey h) => h.ToDisplayString(Native.KeyName);

    private void UpdateCapture()
    {
        bool capture = _hotkeyBox.Focused && ActiveForm == this;
        if (capture == _capturing) return;
        _capturing = capture;
        if (capture) _suspendHotkey(); else _resumeHotkey();
    }

    private void OnHotkeyCaptured(object? sender, Hotkey h) => SetHotkey(h);

    private void SetHotkey(Hotkey h)
    {
        string? error = Hotkey.Validate(h);
        if (error is not null)
        {
            _hotkeyBox.Text = Display(_hotkey);
            SetHotkeyStatus($"{Display(h)}: {error}", isError: true);
            return;
        }
        _hotkey = h;
        _hotkeyBox.Text = Display(h);
        SetHotkeyStatus(h.IsDefault ? "Ctrl+Break is the default." : $"{Display(h)} will cover the screen once you click Save.", isError: false);
    }

    private void SetHotkeyStatus(string text, bool isError)
    {
        _hotkeyStatus.Text = text;
        _hotkeyStatus.ForeColor = isError ? Color.Firebrick : SystemColors.GrayText;
    }

    private void UpdateAutoCover()
    {
        bool on = _autoEnabled.Checked;
        _autoMinutes.Enabled = _autoWarn.Enabled = _autoSkipBusy.Enabled = on;
        string? advice = on ? IdleAdvice.WindowsLocksFirst(_windowsLockSeconds, (int)_autoMinutes.Value) : null;
        _autoNote.Text = advice ?? "";
        _autoNote.Visible = advice is not null;
    }

    private void Save()
    {
        string? error = _tryApplyHotkey(_hotkey);
        if (error is not null)
        {
            SetHotkeyStatus(error, isError: true);
            MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _settings.HotkeyText = _hotkey.ToString();
        var auto = _settings.AutoCover!;
        auto.Enabled = _autoEnabled.Checked;
        auto.Minutes = (int)_autoMinutes.Value;
        auto.Warn = _autoWarn.Checked;
        auto.SkipWhenBusy = _autoSkipBusy.Checked;
        var away = _settings.AwayReport!;
        away.ShowAlways = _awayAlways.Checked;
        away.KeepDays = (int)_awayKeepDays.Value;
        var hello = _settings.WindowsHello!;
        hello.Enabled = _helloEnabled.Checked;
        hello.TryFirst = _helloFirst.Checked;

        var bt = _settings.Bluetooth!;
        var device = _btDevice.SelectedItem as BluetoothDeviceChoice;
        if (_btEnabled.Checked && device is null)
        {
            const string pick = "Pick your phone in the Bluetooth section, or turn that option off.";
            _btStatus.Text = pick;
            MessageBox.Show(this, pick, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bt.Enabled = _btEnabled.Checked;
        bt.Seconds = (int)_btSeconds.Value;
        if (device is not null)
        {
            bt.DeviceId = device.Id;
            bt.DeviceName = device.Name.EndsWith(" (not paired now)", StringComparison.Ordinal)
                ? device.Name[..^" (not paired now)".Length]
                : device.Name;
        }
        DialogResult = DialogResult.OK;
    }

    // ---------- Layout helpers ----------

    private static Button NewButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += onClick;
        return b;
    }

    private static GroupBox Group(string title, params Control[] children)
    {
        var g = new GroupBox
        {
            Text = title,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(9, 6, 9, 6),
            Margin = new Padding(0, 3, 0, 9),
        };
        var inner = Column(children);
        inner.Dock = DockStyle.Fill;
        g.Controls.Add(inner);
        return g;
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

/// <summary>
/// A read-only box that records the next key combination pressed in it, including ones the
/// form would normally act on (Alt+letter, Esc, F10). Plain Tab still moves focus.
/// </summary>
internal sealed class HotkeyCaptureBox : TextBox
{
    public event EventHandler<Hotkey>? Captured;
    /// <summary>Raised while only modifiers are held, with text like "Ctrl+Alt+…".</summary>
    public event EventHandler<string>? Partial;

    public HotkeyCaptureBox()
    {
        ReadOnly = true;
        ShortcutsEnabled = false;
        BackColor = SystemColors.Window;
        Cursor = Cursors.Hand;
        AccessibleName = "Hotkey";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
        if (msg.Msg is not (WM_KEYDOWN or WM_SYSKEYDOWN)) return base.ProcessCmdKey(ref msg, keyData);

        Keys code = keyData & Keys.KeyCode;
        var mods = HotkeyModifiers.None;
        if ((keyData & Keys.Control) != 0) mods |= HotkeyModifiers.Ctrl;
        if ((keyData & Keys.Alt) != 0) mods |= HotkeyModifiers.Alt;
        if ((keyData & Keys.Shift) != 0) mods |= HotkeyModifiers.Shift;
        if (Native.WinKeyDown()) mods |= HotkeyModifiers.Win;

        // Plain Tab and Shift+Tab move between controls as usual.
        if (code == Keys.Tab && (mods & ~HotkeyModifiers.Shift) == 0) return base.ProcessCmdKey(ref msg, keyData);

        if (code is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin
            or Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu)
        {
            if (mods != HotkeyModifiers.None)
            {
                string partial = new Hotkey(mods, 0).ToString();   // e.g. "Ctrl+Alt+0x00"
                Partial?.Invoke(this, partial[..partial.LastIndexOf('+')] + "+…");
            }
            return true;
        }

        Captured?.Invoke(this, new Hotkey(mods, (uint)code));
        return true;
    }
}
