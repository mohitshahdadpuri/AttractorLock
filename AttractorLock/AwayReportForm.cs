using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace AttractorLock;

/// <summary>
/// The "Away report" window: what happened while each curtain was up, newest first, one curtain
/// at a time with Older and Newer to step through. Read-only, apart from Clear history.
/// Opens on the primary monitor.
/// </summary>
internal sealed class AwayReportForm : Form
{
    private readonly string _journalPath;
    private readonly bool _test;
    private readonly Label _headline = new() { AutoSize = true, MaximumSize = new Size(520, 0), Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
    private readonly Label _position = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left };
    private readonly ListBox _timeline = new() { Width = 520, Height = 220, IntegralHeight = false, SelectionMode = SelectionMode.None, AccessibleName = "Timeline" };
    private readonly Button _older;
    private readonly Button _newer;
    private List<AwaySession> _sessions = new();
    private int _index;

    public AwayReportForm(string journalPath, bool test, Guid? select)
    {
        _journalPath = journalPath;
        _test = test;

        Text = test ? "AttractorLock away report [TEST]" : "AttractorLock away report";
        Icon = AppIcon.Load(SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = false; MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(9);
        TopMost = true;

        _older = MakeButton("Older", (_, _) => ShowSession(_index + 1));
        _newer = MakeButton("Newer", (_, _) => ShowSession(_index - 1));
        var clear = MakeButton("Clear history", (_, _) => ClearHistory());
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel, AutoSize = true };
        CancelButton = close;

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var nav = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true };
        nav.Controls.AddRange(new Control[] { _older, _newer, _position });
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true };
        buttons.Controls.AddRange(new Control[] { clear, close });
        layout.Controls.AddRange(new Control[]
        {
            _headline, _timeline, nav,
            new Label
            {
                Text = "Only what happened is recorded, never what was typed. Failed Windows sign-ins at the lock screen " +
                       "aren't visible to AttractorLock.",
                AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = SystemColors.GrayText
            },
            buttons,
        });
        Controls.Add(layout);

        Load += (_, _) =>
        {
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        };

        Reload(select);
    }

    private void Reload(Guid? select)
    {
        _sessions = AwaySession.Group(AwayJournal.ReadAll(_journalPath));
        int i = select is { } id ? _sessions.FindIndex(s => s.Id == id.ToString("N")) : -1;
        ShowSession(Math.Max(0, i));
    }

    private void ShowSession(int index)
    {
        _timeline.Items.Clear();
        if (_sessions.Count == 0)
        {
            _index = 0;
            _headline.Text = "Nothing recorded yet. A report appears here after the curtain has been up.";
            _position.Text = "";
            _older.Enabled = _newer.Enabled = false;
            return;
        }
        _index = Math.Clamp(index, 0, _sessions.Count - 1);
        var summary = new AwaySummary(_sessions[_index]);
        _headline.Text = (_test ? "[TEST] " : "") + summary.Headline;
        foreach (var line in summary.Timeline) _timeline.Items.Add(line);
        _position.Text = $"{_index + 1} of {_sessions.Count}, newest first";
        _older.Enabled = _index < _sessions.Count - 1;
        _newer.Enabled = _index > 0;
    }

    private void ClearHistory()
    {
        if (MessageBox.Show(this, "Clear the whole away history?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        if (!AwayJournal.Clear(_journalPath))
            MessageBox.Show(this, "Couldn't clear the history right now. Try again in a moment.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        Reload(null);
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += onClick;
        return b;
    }
}
