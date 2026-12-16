namespace Caldera;

/// <summary>Engine location and launch environment, network and key, model library and appearance.</summary>
public sealed class SettingsForm : Form
{
    readonly AppStore _store;
    readonly bool _running;
    readonly ToolTip _tips = new();
    readonly TextBox _exe = new() { Dock = DockStyle.Fill, AccessibleName = "Basalt Executable" };
    readonly TextBox _workDir = new() { Dock = DockStyle.Fill, PlaceholderText = "release root (parent of bin)", AccessibleName = "Working Directory Override" };
    readonly TextBox _python = new() { Dock = DockStyle.Fill, PlaceholderText = "Basalt's own discovery (.venv)", AccessibleName = "Python Executable Override" };
    readonly TextBox _paths = new() { Dock = DockStyle.Fill, Multiline = true, Height = 54, AccessibleName = "Additional PATH Directories" };
    readonly TextBox _port = new() { MaxLength = 5, AccessibleName = "API Port" };
    readonly TextBox _key = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, AccessibleName = "API Key" };
    readonly TextBox _library = new() { Dock = DockStyle.Fill, AccessibleName = "Model Library Folder" };
    readonly DropDown _appearance = new() { Width = 160, MinimumSize = new Size(160, 0), AccessibleName = "Appearance" };

    readonly ToggleSwitch _withWindows = Check("Start Caldera when I sign in to Windows"), _minimized = Check("Start minimized to the notification area"),
        _autoBasalt = Check("Start Basalt when Caldera opens, using the last selected profile"), _awake = Check("Keep the PC awake while Basalt is running"),
        _checkUpdates = Check("Check for a new Basalt release when Caldera opens");
    readonly Label _release = Ui.Label("");
    readonly FlatButton _checkNow = Ui.Secondary("Check Now"), _viewRelease = Ui.Link("View Release", () => Ui.Open(BasaltRelease.Page));
    readonly string? _installed;

    static ToggleSwitch Check(string text) => new(text, text);

    public SettingsForm(AppStore store, bool running, string? installedVersion)
    {
        _store = store;
        _running = running;
        _installed = installedVersion;
        Text = "Settings";
        Ui.Prepare(this);
        FormClosed += (_, _) => _tips.Dispose();
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = MaximizeBox = false;
        SizeGripStyle = SizeGripStyle.Hide;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(760, 760);
        MinimumSize = new Size(640, 480);

        var s = store.Settings;
        _exe.Text = s.EnginePath ?? "";
        _workDir.Text = s.WorkingDirOverride ?? "";
        _python.Text = s.PythonPath ?? "";
        _paths.Text = string.Join(Environment.NewLine, s.ExtraPathDirs);
        _port.Text = s.Port.ToString();
        _key.Text = store.GetOrCreateApiKey();
        _library.Text = s.LibraryRoot ?? "";
        _appearance.Items.AddRange(["System", "Light", "Dark"]);
        _appearance.SelectedItem = s.Appearance is "Light" or "Dark" ? s.Appearance : "System";

        _withWindows.Checked = DesktopIntegration.StartsWithWindows;
        _minimized.Checked = s.StartMinimized;
        _autoBasalt.Checked = s.StartBasaltOnOpen;
        _awake.Checked = s.PreventSleep;
        _checkUpdates.Checked = s.CheckBasaltUpdates;

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 16, 20, 8), BackColor = Theme.Window };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Window };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        if (running)
        {
            var note = Ui.Label("Stop Basalt to change the installation, port or API key.", Theme.Body, Theme.Busy);
            note.Margin = new Padding(0, 0, 0, 12);
            stack.Controls.Add(note);
        }

        stack.Controls.Add(Section("Basalt Installation", g =>
        {
            Field(g, "Executable", PathRow(_exe, BrowseExe), "bin\\basalt.exe in an existing release");
            Field(g, "Working Directory", PathRow(_workDir, () => BrowseFolder(_workDir)), "Only if the release layout needs it");
            Field(g, "Python", PathRow(_python, BrowsePython), "Optional: an existing python.exe, passed as --python");
            Field(g, "Additional PATH", Ui.Framed(_paths), "Optional: one folder per line, prepended to Basalt's PATH (e.g. the folder with the cuBLAS 13 DLLs)");
            var hint = Ui.Label("Basalt needs the cuBLAS 13 DLLs beside basalt.exe or on PATH; 0.7.3 and older also need cudart. If they are in another folder, add it here, e.g. <release>\\.venv\\Lib\\site-packages\\nvidia\\cu13\\bin\\x86_64.", Theme.Small, Theme.SubtleText);
            hint.MaximumSize = new Size(600, 0);
            Wide(g, hint);
        }, lockedWhileRunning: true));

        stack.Controls.Add(Section("Basalt Updates", g =>
        {
            _checkNow.Click += async (_, _) => await CheckReleaseAsync();
            _checkNow.Margin = Padding.Empty;
            _release.Margin = new Padding(0, 2, 12, 2); // level with the link
            _viewRelease.Margin = Padding.Empty;
            var row = Ui.Grid(2, 100);
            row.Dock = DockStyle.Fill;
            var text = Ui.Row(_release, _viewRelease);
            text.Anchor = AnchorStyles.Left;
            row.Controls.Add(text, 0, 0);
            row.Controls.Add(_checkNow, 1, 0);
            const string tip = "Asks GitHub for the newest Basalt release. Nothing is downloaded or installed.";
            Field(g, "Release", row, tip);
            _tips.SetToolTip(_checkNow, tip);
            Wide(g, _checkUpdates);
            ShowRelease();
        }, lockedWhileRunning: false));

        stack.Controls.Add(Section("Network and API Key", g =>
        {
            Field(g, "Port", Ui.Framed(_port, 76), "Basalt always listens on 0.0.0.0 (this PC and your LAN)");
            var show = Ui.Icon("\uE7B3", "Show or hide the key", _tips);
            show.Click += (_, _) => _key.UseSystemPasswordChar = !_key.UseSystemPasswordChar;
            var regen = Ui.Secondary("Generate New");
            regen.Margin = new Padding(6, 0, 0, 0);
            regen.Click += (_, _) => { _key.Text = "cal-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)); _key.UseSystemPasswordChar = false; };
            var keyRow = Ui.Grid(3, 100);
            keyRow.Dock = DockStyle.Fill;
            keyRow.Controls.Add(Ui.Framed(_key), 0, 0); keyRow.Controls.Add(show, 1, 0); keyRow.Controls.Add(regen, 2, 0);
            Field(g, "API Key", keyRow, "Sent as --api-key-file; required by clients as a Bearer token");
            var warn = Ui.Label("Traffic is unencrypted HTTP for a trusted home network. Firewall rules are managed in Windows, not here.", Theme.Small, Theme.SubtleText);
            warn.MaximumSize = new Size(600, 0);
            Wide(g, warn);
        }, lockedWhileRunning: true));

        stack.Controls.Add(Section("Models", g =>
        {
            Field(g, "Library Folder", PathRow(_library, () => BrowseFolder(_library)), "Scanned for .basalt files on startup, on change and on Refresh");
        }, lockedWhileRunning: false));

        stack.Controls.Add(Section("Startup and Power", g =>
        {
            foreach (var c in new[] { _withWindows, _minimized, _autoBasalt, _awake }) Wide(g, c);
            _tips.SetToolTip(_awake, "Also applies while the model is unloaded. The display can still turn off.");
        }, lockedWhileRunning: false));

        stack.Controls.Add(Section("Appearance", g =>
        {
            Field(g, "Theme", _appearance, "Applies the next time Caldera opens");
            Wide(g, Ui.Link("Open Application Data Folder", () => Ui.Open(_store.Root)));
        }, lockedWhileRunning: false));

        scroll.Controls.Add(stack);

        var ok = Ui.Primary("Save");
        ok.Click += (_, _) => Save();
        var cancel = Ui.Secondary("Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        var bar = Ui.Grid(3, 100);
        bar.Dock = DockStyle.Bottom;
        bar.Padding = new Padding(20, 10, 20, 14);
        bar.BackColor = Theme.Window;
        cancel.Margin = Padding.Empty;
        var version = Ui.Label($"Caldera {typeof(SettingsForm).Assembly.GetName().Version?.ToString(3)}", Theme.Small, Theme.SubtleText);
        version.Anchor = AnchorStyles.Left;
        bar.Controls.Add(version, 0, 0);
        bar.Controls.Add(ok, 1, 0);
        bar.Controls.Add(cancel, 2, 0);
        Controls.Add(scroll);
        Controls.Add(bar);
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout();
        Load += (_, _) => // no scrolling where the screen has room for everything
        {
            int all = stack.Height + scroll.Padding.Vertical + bar.Height + Height - ClientSize.Height;
            Height = Math.Min(all, Screen.FromControl(this).WorkingArea.Height - LogicalToDeviceUnits(40));
            CenterToParent();
        };
    }

    void ShowRelease(string? problem = null)
    {
        _release.Text = problem ?? BasaltRelease.Describe(BasaltRelease.Latest, _installed);
        _release.ForeColor = problem is null ? Theme.Text : Theme.Bad;
        _viewRelease.Visible = problem is null && BasaltRelease.Latest is not null && (_installed is null || BasaltRelease.IsNewer(BasaltRelease.Latest, _installed));
    }

    bool _checking; // the button stays enabled: disabling it would hand the keyboard to the switch below

    async Task CheckReleaseAsync()
    {
        if (_checking) return;
        _checking = true;
        _release.Text = "Checking…";
        _release.ForeColor = Theme.SubtleText;
        _viewRelease.Visible = false;
        var problem = await BasaltRelease.CheckAsync();
        if (IsDisposed) return;
        _checking = false;
        ShowRelease(problem);
    }

    Card Section(string title, Action<TableLayoutPanel> build, bool lockedWhileRunning)
    {
        var card = new Card { Dock = DockStyle.Top, AutoSize = true };
        var g = Ui.Grid(2, 0, 100);
        var head = Ui.Heading(title);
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
        Ui.BesideField(l, 3);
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
        c.Margin = c is ToggleSwitch ? Padding.Empty : new Padding(0, 6, 0, 2);
        g.Controls.Add(c, 0, row);
        g.SetColumnSpan(c, 2);
    }

    TableLayoutPanel PathRow(TextBox box, Action browse)
    {
        var r = Ui.Grid(2, 100);
        r.Dock = DockStyle.Fill;
        r.Controls.Add(Ui.Framed(box), 0, 0);
        var b = Ui.Icon("\uE838", "Browse", _tips);
        b.Click += (_, _) => browse();
        r.Controls.Add(b, 1, 0);
        return r;
    }

    void BrowseExe() => _exe.Text = PickEngine(this, _exe.Text) ?? _exe.Text;

    public static string? PickEngine(IWin32Window owner, string? current)
    {
        using var d = new OpenFileDialog { Filter = "basalt.exe|basalt.exe|Executables (*.exe)|*.exe", Title = "Choose the Basalt Executable (bin\\basalt.exe)" };
        if (File.Exists(current)) d.InitialDirectory = Path.GetDirectoryName(current);
        return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
    }

    void BrowsePython()
    {
        using var d = new OpenFileDialog { Filter = "python.exe|python.exe|Executables (*.exe)|*.exe", Title = "Choose an Existing Python Executable" };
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
            if (work.Length > 0 && !Path.IsPathFullyQualified(work)) problems.Add("Use an absolute path for the working directory.");
            if (py.Length > 0 && !Path.IsPathFullyQualified(py)) problems.Add("Use an absolute path for the Python executable.");
            if (py.Length > 0 && !File.Exists(py)) problems.Add($"The Python executable does not exist:\n{py}");
            foreach (var p in paths)
                if (!Path.IsPathFullyQualified(p) || !Directory.Exists(p)) problems.Add($"PATH entry is not an existing absolute folder:\n{p}");
            if (!int.TryParse(_port.Text, out int port) || port is < 1 or > 65535) problems.Add("The port must be a number from 1 to 65535.");
            if (AppStore.ValidateKey(_key.Text) is { } keyErr) problems.Add(keyErr);
        }
        if (problems.Count > 0)
        {
            Ui.Tell(this, "Settings Not Saved", string.Join("\n\n", problems));
            return;
        }
        if (!_running)
        {
            s.EnginePath = exe.Length > 0 ? exe : null;
            s.WorkingDirOverride = work.Length > 0 ? work : null;
            s.PythonPath = py.Length > 0 ? py : null;
            s.ExtraPathDirs = paths;
            s.Port = int.Parse(_port.Text);
            if (_key.Text.Trim() != _store.GetOrCreateApiKey()) _store.SetApiKey(_key.Text);
        }
        s.LibraryRoot = _library.Text.Trim().Length > 0 ? _library.Text.Trim() : null;
        s.Appearance = _appearance.SelectedItem?.ToString() ?? "System";
        s.StartMinimized = _minimized.Checked;
        s.StartBasaltOnOpen = _autoBasalt.Checked;
        s.PreventSleep = _awake.Checked;
        s.CheckBasaltUpdates = _checkUpdates.Checked;
        _store.SaveSettings();
        try { if (_withWindows.Checked || DesktopIntegration.StartsWithWindows) DesktopIntegration.SetStartWithWindows(_withWindows.Checked); } // also when already on: this copy may be in a new folder
        catch (Exception e) { Ui.Tell(this, "Startup Not Changed", $"The Startup shortcut could not be changed.\n\n{e.Message}"); }
        DialogResult = DialogResult.OK;
    }
}
