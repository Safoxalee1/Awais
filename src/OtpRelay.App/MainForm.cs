using System.Drawing;
using System.Windows.Forms;
using OtpRelay.Core;

namespace OtpRelay.App;

internal sealed class MainForm : Form
{
    private readonly NumericUpDown _seconds = new() { Minimum = 5, Maximum = 600, Width = 100 };
    private readonly TextBox _group = Box(), _bot = Box();
    private readonly TextBox _names = Box(3), _first = Box(2), _code = Box(2), _codeOnly = Box(2), _failed = Box(2);
    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly Button _start = new() { Text = "Start", Dock = DockStyle.Fill, Height = 40 };
    private readonly TableLayoutPanel _fields = new() { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new Padding(10) };
    private CancellationTokenSource? _running;

    public MainForm()
    {
        Text = $"OTP Helper v{typeof(MainForm).Assembly.GetName().Version!.ToString(2)}";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 720);
        StartPosition = FormStartPosition.CenterScreen;

        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Add("Check WhatsApp every ... seconds (5 or more)", _seconds);
        Add("WhatsApp group name", _group);
        Add("Bot name in the group (the name people @tag)", _bot);
        Add("Who may ask for codes (one saved name per line)", _names);
        Add("First reply, as soon as a request arrives (empty = off)", _first);
        Add("Code reply ({sender} {platform} {email} {code} {next})", _code);
        Add("Code reply when the next code cannot be read", _codeOnly);
        Add("Reply when the code cannot be read", _failed);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        layout.Controls.Add(_fields);
        layout.Controls.Add(_start);
        layout.Controls.Add(_log);
        Controls.Add(layout);

        Show(Settings.Load());
        _start.Click += (_, _) => Toggle();
        FormClosing += (_, _) => _running?.Cancel();
    }

    private static TextBox Box(int lines = 1) => new()
    {
        Multiline = lines > 1, Height = 22 * lines + 8, Dock = DockStyle.Top,
        ScrollBars = lines > 1 ? ScrollBars.Vertical : ScrollBars.None
    };

    private void Add(string label, Control input)
    {
        _fields.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 10, 3, 2) });
        _fields.Controls.Add(input);
    }

    private void Show(Settings s)
    {
        _seconds.Value = Math.Clamp(s.Seconds, 5, 600);
        _group.Text = s.Group;
        _bot.Text = s.BotName;
        _names.Text = string.Join(Environment.NewLine, s.Authorized);
        _first.Text = s.Replies.First;
        _code.Text = s.Replies.Code;
        _codeOnly.Text = s.Replies.CodeOnly;
        _failed.Text = s.Replies.Failed;
    }

    private Settings Read() => new()
    {
        Seconds = (int)_seconds.Value,
        Group = _group.Text.Trim(),
        BotName = _bot.Text.Trim(),
        Authorized = _names.Lines.Select(n => n.Trim()).Where(n => n.Length > 0).ToArray(),
        Replies = new Replies { First = _first.Text, Code = _code.Text, CodeOnly = _codeOnly.Text, Failed = _failed.Text }
    };

    private void Toggle()
    {
        if (_running is not null)
        {
            _running.Cancel();
            _start.Enabled = false;
            return;
        }

        var settings = Read();
        if (settings.Group.Length == 0 || settings.BotName.Length == 0 || settings.Authorized.Length == 0)
        {
            MessageBox.Show(this, "Fill in the group name, the bot name and at least one person.", Text);
            return;
        }
        if (!AllowPort()) return;
        try { settings.Save(); }
        catch (Exception e) { Log("Settings were not saved: " + e.Message); }
        WebViewSetting.Apply(Worker.Argument, Log);

        _running = new CancellationTokenSource();
        var stop = _running.Token;
        _fields.Enabled = false;
        _start.Text = "Stop";
        Task.Run(() => Worker.Run(settings, Log, stop)).ContinueWith(task =>
        {
            if (task.Exception is not null) Log(task.Exception.GetBaseException().Message);
            _running = null;
            _fields.Enabled = true;
            _start.Enabled = true;
            _start.Text = "Start";
            Log("Stopped.");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private bool AllowPort()
    {
        if (Environment.GetEnvironmentVariable(Worker.Variable, EnvironmentVariableTarget.User) == Worker.Argument)
            return true;

        var answer = MessageBox.Show(this,
            "To read WhatsApp, its debugging port must be on. While it is on, other programs on this PC " +
            "can read WhatsApp too.\n\nTurn it on?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes) return false;

        Environment.SetEnvironmentVariable(Worker.Variable, Worker.Argument, EnvironmentVariableTarget.User);
        Log("Now quit WhatsApp completely (also from the tray) and open it again.");
        return true;
    }

    private void Log(string message)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) { BeginInvoke(() => Log(message)); return; }
        _log.AppendText($"{DateTime.Now:T}  {message}{Environment.NewLine}");
    }
}
