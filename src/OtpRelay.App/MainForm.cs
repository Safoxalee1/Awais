using System.Drawing;
using System.Windows.Forms;
using OtpRelay.Core;

namespace OtpRelay.App;

internal sealed class MainForm : Form
{
    private readonly NumericUpDown _seconds = new() { Minimum = 5, Maximum = 600, Width = 100 };
    private readonly TextBox _group = Box(), _bot = Box();
    private readonly TextBox _first = Box(2), _code = Box(2), _codeOnly = Box(2), _failed = Box(2), _denied = Box(3);
    private readonly DataGridView _people = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, EditMode = DataGridViewEditMode.EditOnEnter
    };
    private readonly ListBox _temporary = new() { Dock = DockStyle.Fill };
    private readonly Grants _grants = Settings.LoadGrants();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private static readonly string[] RoleNames = { "User", "Admin", "Super Admin" };
    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly Button _start = new() { Text = "Start", Dock = DockStyle.Fill, Height = 40 };
    private readonly TableLayoutPanel _fields = new() { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new Padding(10) };
    private CancellationTokenSource? _running;

    public MainForm()
    {
        Text = $"OTP Helper v{typeof(MainForm).Assembly.GetName().Version!.ToString(2)}";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 720);
        StartPosition = FormStartPosition.CenterScreen;

        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Add("Check WhatsApp every ... seconds (5 or more)", _seconds);
        Add("WhatsApp group name", _group);
        Add("Bot name in the group (the name people @tag)", _bot);
        Add("First reply, as soon as a request arrives (empty = off)", _first);
        Add("Code reply ({sender} {platform} {email} {code} {next})", _code);
        Add("Code reply when the next code cannot be read", _codeOnly);
        Add("Reply when the code cannot be read", _failed);
        Add("Reply to people who are not allowed (empty = stay silent)", _denied);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        _tabs.TabPages.Add(AccessPage());
        _tabs.TabPages.Add(TemporaryPage());
        var settingsPage = new TabPage("Settings");
        settingsPage.Controls.Add(_fields);
        _tabs.TabPages.Add(settingsPage);
        _tabs.SelectedIndexChanged += (_, _) => ShowTemporary();
        layout.Controls.Add(_tabs);
        layout.Controls.Add(_start);
        layout.Controls.Add(_log);
        Controls.Add(layout);

        Show(Settings.Load());
        _start.Click += (_, _) => Toggle();
        FormClosing += (_, _) => _running?.Cancel();
    }

    private TabPage AccessPage()
    {
        _people.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name on WhatsApp", FillWeight = 25 });
        var role = new DataGridViewComboBoxColumn { HeaderText = "Role", FillWeight = 17 };
        role.Items.AddRange(RoleNames);
        _people.Columns.Add(role);
        _people.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Platform", FillWeight = 14 });
        _people.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Emails (for Users, comma separated)", FillWeight = 44 });
        _people.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _people.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;

        var add = new Button { Text = "+ Add More", AutoSize = true };
        add.Click += (_, _) => _people.CurrentCell = _people.Rows[_people.Rows.Add("", RoleNames[0], "Zoho", "")].Cells[0];
        var remove = new Button { Text = "Remove", AutoSize = true };
        remove.Click += (_, _) =>
        {
            _people.EndEdit();
            if (_people.CurrentRow is { } row) _people.Rows.Remove(row);
        };

        return Page("Access", _people, add, remove);
    }

    private TabPage TemporaryPage()
    {
        var revoke = new Button { Text = "Remove access", AutoSize = true };
        revoke.Click += (_, _) =>
        {
            if (_temporary.SelectedItem is Temporary item) _grants.Remove(item.Name);
            ShowTemporary();
        };
        var refresh = new Button { Text = "Refresh", AutoSize = true };
        refresh.Click += (_, _) => ShowTemporary();
        return Page("48-hour access", _temporary, revoke, refresh);
    }

    private static TabPage Page(string title, Control content, params Button[] buttons)
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        bar.Controls.AddRange(buttons);
        var page = new TabPage(title);
        page.Controls.Add(content);
        page.Controls.Add(bar);
        return page;
    }

    private void ShowTemporary()
    {
        _temporary.Items.Clear();
        foreach (var grant in _grants.Active())
            _temporary.Items.Add(new Temporary(grant.Name, grant.Email, grant.Until));
    }

    private sealed record Temporary(string Name, string Email, DateTimeOffset Until)
    {
        public override string ToString() => $"{Name}  -  {Email}  -  until {Until.ToLocalTime():dd/MM/yyyy h:mm tt}";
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
        _people.Rows.Clear();
        foreach (var p in s.People)
            _people.Rows.Add(p.Name, RoleNames[(int)p.Role], p.Platform, string.Join(", ", p.Emails));
        _first.Text = s.Replies.First;
        _code.Text = s.Replies.Code;
        _codeOnly.Text = s.Replies.CodeOnly;
        _failed.Text = s.Replies.Failed;
        _denied.Text = s.Replies.Denied;
    }

    private Settings Read() => new()
    {
        Seconds = (int)_seconds.Value,
        Group = _group.Text.Trim(),
        BotName = _bot.Text.Trim(),
        People = _people.Rows.Cast<DataGridViewRow>().Select(row => new Person
        {
            Name = Cell(row, 0),
            Role = (Role)Math.Max(0, Array.IndexOf(RoleNames, Cell(row, 1))),
            Platform = Cell(row, 2),
            Emails = Cell(row, 3).Split(new[] { ',', ';', ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
        }).Where(p => p.Name.Length > 0).ToArray(),
        Replies = new Replies { First = _first.Text, Code = _code.Text, CodeOnly = _codeOnly.Text, Failed = _failed.Text, Denied = _denied.Text }
    };

    private static string Cell(DataGridViewRow row, int column) =>
        (row.Cells[column].Value as string ?? "").Trim();

    private void Toggle()
    {
        if (_running is not null)
        {
            _running.Cancel();
            _start.Enabled = false;
            return;
        }

        _people.EndEdit();
        var settings = Read();
        if (settings.Group.Length == 0 || settings.BotName.Length == 0 || settings.People.Length == 0)
        {
            MessageBox.Show(this, "Fill in the group name, the bot name and at least one person on the Access tab.", Text);
            return;
        }
        if (!AllowPort()) return;
        try { settings.Save(); }
        catch (Exception e) { Log("Settings were not saved: " + e.Message); }

        _running = new CancellationTokenSource();
        var stop = _running.Token;
        _fields.Enabled = false;
        _people.Enabled = false;
        _start.Text = "Stop";
        Task.Run(() => Worker.Run(settings, _grants, Log, stop)).ContinueWith(task =>
        {
            if (task.Exception is not null) Log(task.Exception.GetBaseException().Message);
            _running = null;
            _fields.Enabled = true;
            _people.Enabled = true;
            _start.Enabled = true;
            _start.Text = "Start";
            Log("Stopped.");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private bool AllowPort()
    {
        if (WebViewSetting.IsOn) return true;

        var answer = MessageBox.Show(this,
            "To read WhatsApp, its debugging port must be on. While it is on, other programs on this PC " +
            "can read WhatsApp too.\n\nTurn it on for WhatsApp only? Windows will ask for administrator approval.",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes || !WebViewSetting.TurnOn(Log)) return false;

        Log("Setting saved. Restart the PC once, then open WhatsApp and press Start again.");
        return false;
    }

    private void Log(string message)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) { BeginInvoke(() => Log(message)); return; }
        _log.AppendText($"{DateTime.Now:T}  {message}{Environment.NewLine}");
    }
}
