namespace Caldera;

/// <summary>Engine location and launch environment, network and key, model library and appearance.</summary>
public sealed class SettingsForm : Form
{
    readonly AppStore _store;
    readonly bool _running;
    readonly ToolTip _tips = new();
    readonly TextBox _exe = new() { Dock = DockStyle.Fill, AccessibleName = "Basalt executable" };
    readonly TextBox _workDir = new() { Dock = DockStyle.Fill, PlaceholderText = "release root (parent of bin)", AccessibleName = "Working directory override" };
    readonly TextBox _python = new() { Dock = DockStyle.Fill, PlaceholderText = "Basalt's own discovery (.venv)", AccessibleName = "Python executable override" };
    readonly TextBox _paths = new() { Dock = DockStyle.Fill, Multiline = true, Height = 64, ScrollBars = ScrollBars.Vertical, AccessibleName = "Additional PATH directories" };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Width = 100, AccessibleName = "API port" };
    readonly TextBox _key = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, AccessibleName = "API key" };
    readonly TextBox _library = new() { Dock = DockStyle.Fill, AccessibleName = "Model library folder" };
    readonly DropDown _appearance = new() { Width = 160, AccessibleName = "Appearance" };

    readonly CheckBox _withWindows = Check("Start Caldera when I sign in to Windows"), _minimized = Check("Start minimized to the notification area"),
        _autoBasalt = Check("Start Basalt when Caldera opens, using the last selected profile"), _awake = Check("Keep the PC awake while Basalt is running");

    static CheckBox Check(string text) => new() { Text = text, AutoSize = true };

    public SettingsForm(AppStore store, bool running)
    {
        _store = store;
        _running = running;
        Text = "Settings";
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Size = new Size(760, 720);
        MinimumSize = new Size(640, 560);
        Icon = Ui.AppIcon();

        var s = store.Settings;
        _exe.Text = s.EnginePath ?? "";
        _workDir.Text = s.WorkingDirOverride ?? "";
        _python.Text = s.PythonPath ?? "";
        _paths.Text = string.Join(Environment.NewLine, s.ExtraPathDirs);
        _port.Value = Math.Clamp(s.Port, 1, 65535);
        _key.Text = store.GetOrCreateApiKey();
        _library.Text = s.LibraryRoot ?? "";
        _appearance.Items.AddRange(["System", "Light", "Dark"]);
        _appearance.SelectedItem = s.Appearance is "Light" or "Dark" ? s.Appearance : "System";

        _withWindows.Checked = DesktopIntegration.StartsWithWindows;
        _minimized.Checked = s.StartMinimized;
        _autoBasalt.Checked = s.StartBasaltOnOpen;
        _awake.Checked = s.PreventSleep;

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 16, 20, 8), BackColor = Theme.Window };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Window };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        if (running)
        {
            var note = Ui.Label("Basalt is running. Engine, launch environment, port and key changes are locked until it stops.", Theme.Small, Theme.Busy);
            note.Margin = new Padding(0, 0, 0, 12);
            stack.Controls.Add(note);
        }

        stack.Controls.Add(Section("Basalt installation", g =>
        {
            Field(g, "Executable", PathRow(_exe, BrowseExe), "bin\\basalt.exe in an existing release");
            Field(g, "Working directory", PathRow(_workDir, () => BrowseFolder(_workDir)), "Only if the release layout needs it");
            Field(g, "Python", PathRow(_python, BrowsePython), "Optional: an existing python.exe, passed as --python");
            Field(g, "Additional PATH", Ui.Framed(_paths), "Optional: one folder per line, prepended to Basalt's PATH (e.g. the CUDA 13 runtime folder)");
            var links = Ui.Row(Ui.Link("Open engine folder", () => { if (EngineRoot() is { } r && Directory.Exists(r)) Ui.Open(r); }));
            Wide(g, links);
            var hint = Ui.Label("Without the CUDA 13 runtime on PATH, basalt.exe exits at once with code 0xC0000135. If that DLL folder is not on your user PATH, add it here, e.g. <release>\\.venv\\Lib\\site-packages\\nvidia\\cu13\\bin\\x86_64.", Theme.Small, Theme.SubtleText);
            hint.MaximumSize = new Size(600, 0);
            Wide(g, hint);
        }, lockedWhileRunning: true));

        stack.Controls.Add(Section("Network and API key", g =>
        {
            Field(g, "Port", Ui.Framed(_port, 100), "Basalt always listens on 0.0.0.0 (this PC and your LAN)");
            var show = Ui.Icon("", "Show or hide the key", _tips);
            show.Click += (_, _) => _key.UseSystemPasswordChar = !_key.UseSystemPasswordChar;
            var regen = Ui.Secondary("Generate new");
            regen.Margin = new Padding(6, 0, 0, 0);
            regen.Click += (_, _) => { _key.Text = "cal-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)); _key.UseSystemPasswordChar = false; };
            var keyRow = Ui.Grid(3, 100);
            keyRow.Dock = DockStyle.Fill;
            keyRow.Controls.Add(Ui.Framed(_key), 0, 0); keyRow.Controls.Add(show, 1, 0); keyRow.Controls.Add(regen, 2, 0);
            Field(g, "API key", keyRow, "Sent as --api-key-file; required by clients as a Bearer token");
            var warn = Ui.Label("Traffic is unencrypted HTTP for a trusted home network. Firewall rules are managed in Windows, not here.", Theme.Small, Theme.SubtleText);
            warn.MaximumSize = new Size(600, 0);
            Wide(g, warn);
        }, lockedWhileRunning: true));

        stack.Controls.Add(Section("Models", g =>
        {
            Field(g, "Library folder", PathRow(_library, () => BrowseFolder(_library)), "Scanned for .basalt files on startup, on change and on Refresh");
        }, lockedWhileRunning: false));

        stack.Controls.Add(Section("Startup and power", g =>
        {
            foreach (var c in new[] { _withWindows, _minimized, _autoBasalt, _awake }) Wide(g, c);
            _tips.SetToolTip(_awake, "Also applies while the model is unloaded. The display can still turn off.");
        }, lockedWhileRunning: false));

        stack.Controls.Add(Section("Appearance", g =>
        {
            Field(g, "Theme", _appearance, "Applies the next time Caldera opens");
            Wide(g, Ui.Link("Open application data folder", () => Ui.Open(_store.Root)));
        }, lockedWhileRunning: false));

        scroll.Controls.Add(stack);
        scroll.Resize += (_, _) => stack.Width = scroll.ClientSize.Width - scroll.Padding.Horizontal;

        var ok = Ui.Primary("Save");
        ok.Click += (_, _) => Save();
        var cancel = Ui.Secondary("Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(20, 10, 12, 14), BackColor = Theme.Window };
        bar.Controls.Add(cancel);
        bar.Controls.Add(ok);
        Controls.Add(scroll);
        Controls.Add(bar);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    string? EngineRoot() => File.Exists(_exe.Text) ? (string.IsNullOrWhiteSpace(_workDir.Text) ? NativeConfig.DefaultWorkingDir(_exe.Text) : _workDir.Text) : null;

    Card Section(string title, Action<TableLayoutPanel> build, bool lockedWhileRunning)
    {
        var card = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(18, 14, 18, 12) };
        var g = Ui.Grid(2, 0, 100);
        var head = Ui.Label(title, Theme.Section);
        head.Margin = new Padding(0, 0, 0, 8);
        g.Controls.Add(head, 0, 0);
        g.SetColumnSpan(head, 2);
        g.RowCount = 1;
        build(g);
        if (lockedWhileRunning && _running)
            foreach (Control c in g.Controls) if (c != head) c.Enabled = false;
        card.Controls.Add(g);
        return card;
    }

    void Field(TableLayoutPanel g, string label, Control c, string tip)
    {
        int row = g.RowCount++;
        g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var l = Ui.FieldLabel(label);
        l.MinimumSize = new Size(130, 0);
        g.Controls.Add(l, 0, row);
        c.Margin = new Padding(0, 3, 0, 3);
        g.Controls.Add(c, 1, row);
        _tips.SetToolTip(l, tip);
        _tips.SetToolTip(c, tip);
    }

    static void Wide(TableLayoutPanel g, Control c)
    {
        int row = g.RowCount++;
        g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        c.Margin = new Padding(0, 6, 0, 2);
        g.Controls.Add(c, 0, row);
        g.SetColumnSpan(c, 2);
    }

    TableLayoutPanel PathRow(TextBox box, Action browse)
    {
        var r = Ui.Grid(2, 100);
        r.Dock = DockStyle.Fill;
        r.Controls.Add(Ui.Framed(box), 0, 0);
        var b = Ui.Icon("", "Browse", _tips);
        b.Click += (_, _) => browse();
        r.Controls.Add(b, 1, 0);
        return r;
    }

    void BrowseExe()
    {
        using var d = new OpenFileDialog { Filter = "basalt.exe|basalt.exe|Executables (*.exe)|*.exe", Title = "Choose the Basalt executable (bin\\basalt.exe)" };
        if (File.Exists(_exe.Text)) d.InitialDirectory = Path.GetDirectoryName(_exe.Text);
        if (d.ShowDialog(this) == DialogResult.OK) _exe.Text = d.FileName;
    }

    void BrowsePython()
    {
        using var d = new OpenFileDialog { Filter = "python.exe|python.exe|Executables (*.exe)|*.exe", Title = "Choose an existing Python executable" };
        if (d.ShowDialog(this) == DialogResult.OK) _python.Text = d.FileName;
    }

    void BrowseFolder(TextBox box)
    {
        using var d = new FolderBrowserDialog { InitialDirectory = Directory.Exists(box.Text) ? box.Text : "" };
        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
    }

    void Save()
    {
        var s = _store.Settings;
        string exe = _exe.Text.Trim().Trim('"'), work = _workDir.Text.Trim().Trim('"'), py = _python.Text.Trim().Trim('"');
        var paths = _paths.Lines.Select(l => l.Trim().Trim('"')).Where(l => l.Length > 0).ToList();
        var problems = new List<string>();
        if (!_running)
        {
            if (exe.Length > 0 && !File.Exists(exe)) problems.Add($"The executable does not exist:\n{exe}");
            if (exe.Length > 0 && !Path.IsPathFullyQualified(exe)) problems.Add("Use an absolute path for the executable.");
            if (work.Length > 0 && !Directory.Exists(work)) problems.Add($"The working directory does not exist:\n{work}");
            if (py.Length > 0 && !File.Exists(py)) problems.Add($"The Python executable does not exist:\n{py}");
            foreach (var p in paths)
                if (!Path.IsPathFullyQualified(p) || !Directory.Exists(p)) problems.Add($"PATH entry is not an existing absolute folder:\n{p}");
            if (AppStore.ValidateKey(_key.Text) is { } keyErr) problems.Add(keyErr);
        }
        if (problems.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n\n", problems), "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!_running)
        {
            s.EnginePath = exe.Length > 0 ? exe : null;
            s.WorkingDirOverride = work.Length > 0 ? work : null;
            s.PythonPath = py.Length > 0 ? py : null;
            s.ExtraPathDirs = paths;
            s.Port = (int)_port.Value;
            if (_key.Text.Trim() != _store.GetOrCreateApiKey()) _store.SetApiKey(_key.Text);
        }
        s.LibraryRoot = _library.Text.Trim().Length > 0 ? _library.Text.Trim() : null;
        s.Appearance = _appearance.SelectedItem?.ToString() ?? "System";
        s.StartMinimized = _minimized.Checked;
        s.StartBasaltOnOpen = _autoBasalt.Checked;
        s.PreventSleep = _awake.Checked;
        _store.SaveSettings();
        try { if (_withWindows.Checked != DesktopIntegration.StartsWithWindows) DesktopIntegration.SetStartWithWindows(_withWindows.Checked); }
        catch (Exception e) { MessageBox.Show(this, $"The Startup shortcut could not be changed.\n\n{e.Message}", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        DialogResult = DialogResult.OK;
    }
}
