using System.Text.Json;

namespace Caldera;

/// <summary>Main window: layout and the profile editor. Engine lifecycle, polling and dashboard are in MainForm.Engine.cs.</summary>
public sealed partial class MainForm : Form
{
    readonly AppStore _store;
    readonly bool _mock;
    readonly ToolTip _tips = new() { AutoPopDelay = 8000, InitialDelay = 400 };

    Profile _editor = new();          // what the editor shows (may be unsaved)
    List<ModelFile> _models = [];
    bool _loadingEditor;

    // Header
    readonly Label _engineLine = Ui.Label("", Theme.Small, Theme.SubtleText);
    readonly StatusBadge _status = new() { Margin = new Padding(0, 0, 12, 0), Anchor = AnchorStyles.Right };
    readonly FlatButton _startStop = Ui.Primary("Start");
    readonly FlatButton _restart = Ui.Secondary("Restart");
    readonly FlatButton _loadUnload = Ui.Secondary("Unload model");
    FlatButton _menuButton = null!;

    // Profile editor
    readonly DropDown _profileBox = new() { FormattingEnabled = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, MaximumSize = new Size(320, 0), Margin = new Padding(28, 0, 16, 0), AccessibleName = "Launch profile" };
    readonly Button _saveProfile = Ui.Secondary("Save");
    Button _profileMenuButton = null!;
    readonly RadioButton _modeGui = ModeButton("GUI Builder");
    readonly RadioButton _modeJson = ModeButton("JSON File");
    readonly Panel _guiPanel = new() { AutoSize = true, Dock = DockStyle.Top };
    readonly Panel _jsonPanel = new() { AutoSize = true, Dock = DockStyle.Top, Visible = false };
    readonly Panel _advancedPanel = new() { AutoSize = true, Dock = DockStyle.Top, Visible = false };
    readonly Label _pending = Ui.Label("", Theme.Small, Theme.Busy);
    readonly Label _profileTitle = Ui.Label("", Theme.Section);
    readonly Label _unsaved = Ui.Label("", Theme.Small, Theme.SubtleText);

    readonly DropDown _model = new() { FormattingEnabled = true, Dock = DockStyle.Fill, AccessibleName = "Model" };
    readonly TextBox _context = Num("8192 (default)", "Context size");
    readonly DropDown _kv = Choice("KV cache type", "fp16", "int8", "nvfp4", "q4_0", "k8v4", "k8v5", "fp8");
    readonly CheckBox _idleOn = new() { Text = "Unload after", AutoSize = true, Margin = new Padding(0, 5, 6, 0) };
    readonly NumericUpDown _idleMinutes = new() { Minimum = 1, Maximum = 1440, Value = 15, AccessibleName = "Idle unload minutes" };
    readonly ToggleSwitch _lazy = new() { OnText = "Model loads on the first request", OffText = "Model loads at start", AccessibleName = "Lazy load" };
    readonly TextBox _spec = Num("model default", "Speculative window");
    readonly TextBox _ramReserve = Num("2048 (default)", "RAM reserve MiB");
    readonly TextBox _vramReserve = Num("model default", "VRAM reserve MiB");
    readonly TextBox _alias = new() { PlaceholderText = "name stored in the model", Dock = DockStyle.Fill, AccessibleName = "API model alias" };
    readonly CheckBox _totals = new() { Text = "Persist usage totals across restarts", AutoSize = true, Margin = new Padding(0, 4, 0, 4) };

    readonly TextBox _maxRunning = Num("1 (default)", "Parallel requests");
    readonly TextBox _gpu = Num("0 (default)", "GPU index");
    readonly DropDown _pleIo = Choice("N-gram table");
    readonly DropDown _drafter = Choice("Drafter", "dflash2", "mtp");
    readonly TextBox _expertCache = new() { PlaceholderText = "auto (default)", Dock = DockStyle.Fill, AccessibleName = "Expert cache" };
    readonly TextBox _convCache = Num("0 (off)", "Conversation cache MiB");
    readonly TextBox _residentBudget = new() { PlaceholderText = "auto", Dock = DockStyle.Fill, AccessibleName = "Resident expert budget GiB" };
    readonly TextBox _poolWorkers = Num("auto", "CPU workers");
    readonly DropDown _vision = Choice("Vision", "off", "dynamic", "cpu", "0");
    readonly DropDown _effort = Choice("Reasoning effort");
    readonly Label _effortNote = Ui.Label("Start this model once to see its other levels.", Theme.Small, Theme.SubtleText);
    readonly TextBox _minFreeVram = Num("off", "Minimum free VRAM MiB");
    readonly CheckBox _fitMax = new() { Text = "Clamp max_tokens to remaining context", AutoSize = true, Margin = new Padding(0, 4, 0, 2) };
    readonly CheckBox _debug = new() { Text = "Verbose logging (debug)", AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
    readonly CheckBox _requestLines = new() { Text = "Request summaries on stdout", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
    LinkLabel _advancedToggle = null!;
    Control _guiLinks = null!;

    readonly TextBox _jsonPath = new() { ReadOnly = true, PlaceholderText = "No file chosen", Dock = DockStyle.Fill, AccessibleName = "Native config file" };

    const int ProfileTab = 3;
    readonly NavStrip _nav = new("Overview", "Metrics", "Chat", "Profile", "Models", "Logs");
    readonly Panel _content = new() { Dock = DockStyle.Fill };
    Control _overview = null!, _profileView = null!, _metricsView = null!, _modelsView = null!, _logsView = null!;
    Control[] _views = [];
    ChatView _chat = null!;
    bool _startHidden, _handleSeen;

    public MainForm(AppStore store, bool mockEngine, bool startMinimized)
    {
        _store = store;
        _mock = mockEngine;
        Text = mockEngine ? "Caldera — mock engine" : "Caldera";
        Icon = Ui.AppIcon();
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        MinimumSize = new Size(1080, 680);
        Size = new Size(1240, 820);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        BuildLayout();
        RestoreWindow();
        InitEngine(startMinimized);

        if (_store.Profiles.Count == 0)
        {
            _store.Profiles.Add(new Profile { Name = "Default" });
            _store.SaveProfiles();
        }
        ReloadProfiles(_store.Settings.LastProfileId);
        RefreshModels();
        UpdateHeader();
        _ = ReadInstalledVersionAsync();
    }

    /// <summary>Started minimized: create the window but keep it in the tray until it is opened.</summary>
    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden && value)
        {
            if (!IsHandleCreated) CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_handleSeen) return;
        _handleSeen = true;
        if (_store.Settings.StartBasaltOnOpen) BeginInvoke(async () => await StartLastSavedAsync());
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        foreach (var err in _store.LoadErrors)
            MessageBox.Show(this, err, "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    static RadioButton ModeButton(string text) =>
        new SegmentButton { Text = text, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0), Height = 32, AccessibleName = "Profile mode: " + text };

    static TextBox Num(string placeholder, string name) => new() { PlaceholderText = placeholder, Dock = DockStyle.Fill, AccessibleName = name };

    static DropDown Choice(string name, params string[] values)
    {
        var c = new DropDown { Dock = DockStyle.Fill, AccessibleName = name };
        c.SetOptions(values.Select(v => new Option(v, v)).Prepend(new Option("Default", null)));
        c.SelectedIndex = 0;
        return c;
    }

    // ───────────────────────────── Layout ─────────────────────────────

    void BuildLayout()
    {
        SuspendLayout();
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(20, 16, 20, 16), BackColor = Theme.Window };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(_nav, 0, 1);
        _content.Margin = Padding.Empty;
        root.Controls.Add(_content, 0, 2);

        _chat = new ChatView(_tips);
        _metricsView = BuildMetricsView();
        _overview = BuildOverview();
        _profileView = BuildProfileView();
        _modelsView = BuildModelsView();
        _logsView = BuildLogsView();
        _views = [_overview, _metricsView, _chat, _profileView, _modelsView, _logsView]; // same order as the tabs
        _content.Controls.AddRange(_views);
        _nav.SelectedChanged += ShowView;
        ShowView(0);

        Controls.Add(root);
        ResumeLayout();
    }

    void ShowView(int index)
    {
        var view = _views[index];
        if (view == _metricsView) Ui.Batch(view, () => UpdateMetrics(showing: true)); // filled in before it appears
        view.BringToFront();
        Ui.Batch(view, () => view.Visible = true);
        foreach (var other in _views) if (other != view) other.Visible = false; // after the new one shows, so no empty page in between
        if (_views[index] == _logsView) RefreshLogView(force: true);
    }

    Control BuildHeader()
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 7, Margin = new Padding(0, 0, 0, 12), BackColor = Theme.Window };
        for (int i = 0; i < 7; i++) t.ColumnStyles.Add(i == 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));

        var titleRow = Ui.Row(new PictureBox { Image = Ui.AppIcon().ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(30, 30), Margin = new Padding(0, 2, 10, 0) },
                              Ui.Label("Caldera", Theme.Title));
        var titleStack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        titleStack.Controls.Add(titleRow);
        _engineLine.Margin = new Padding(42, 0, 0, 0);
        titleStack.Controls.Add(_engineLine);
        t.Controls.Add(titleStack, 0, 0);
        _profileBox.Format += (_, e) => { if (e.ListItem is Profile p) e.Value = (p.Favorite ? "★ " : "") + p.Name; };
        _profileBox.SelectedIndexChanged += (_, _) => OnProfileSelected();
        t.Controls.Add(_profileBox, 1, 0);

        t.Controls.Add(_status, 2, 0);
        _loadUnload.Anchor = AnchorStyles.Right;
        _loadUnload.Visible = false;
        _loadUnload.Click += async (_, _) => await LoadUnloadAsync();
        t.Controls.Add(_loadUnload, 3, 0);
        _restart.Anchor = AnchorStyles.Right;
        _restart.Click += async (_, _) => await RestartAsync();
        _tips.SetToolTip(_restart, "Stop and start again with the editor's current settings");
        t.Controls.Add(_restart, 4, 0);
        _startStop.Anchor = AnchorStyles.Right;
        _startStop.MinimumSize = new Size(110, 36);
        _startStop.Click += async (_, _) => await StartStopAsync();
        t.Controls.Add(_startStop, 5, 0);

        _menuButton = Ui.Icon("", "More actions", _tips);
        _menuButton.Size = new Size(36, 36);
        _menuButton.Anchor = AnchorStyles.Right;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Basalt Console", null, (_, _) => OpenConsole("/"));
        menu.Items.Add("Open Native Request Monitor", null, (_, _) => OpenConsole("/api-monitor"));
        menu.Items.Add("Basalt Documentation", null, (_, _) => Ui.Open($"https://github.com/jesdga95/basalt/tree/{(BasaltVersion is { } v ? "v" + v : "main")}/docs"));
        menu.Items.Add(new ToolStripSeparator());
        _compactItem = new ToolStripMenuItem("Compact Monitor", null, (_, _) => ToggleCompact());
        menu.Items.Add(_compactItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Copy Launch Command", null, (_, _) => CopyLaunchCommand());
        menu.Items.Add("Open Engine Folder", null, (_, _) => { if (EngineRoot() is { } r) Ui.Open(r); });
        menu.Items.Add("Open Application Data Folder", null, (_, _) => Ui.Open(_store.Root));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Export Preferences…", null, (_, _) => ExportPreferences());
        menu.Items.Add("Import Preferences…", null, (_, _) => ImportPreferences());
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add("Exit (stop Basalt)", null, async (_, _) => await ExitAsync());
        _menuButton.Click += (_, _) => menu.Show(_menuButton, new Point(_menuButton.Width - menu.Width, _menuButton.Height));
        t.Controls.Add(_menuButton, 6, 0);
        return t;
    }

    Control BuildProfileView()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Window, Padding = new Padding(0, 0, 4, 0) };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var card = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(18, 14, 14, 14) };
        var g = Ui.Grid(2, 100);
        _unsaved.Margin = new Padding(12, 4, 0, 0);
        g.Controls.Add(Ui.Row(_profileTitle, _unsaved), 0, 0);
        _saveProfile.Click += (_, _) => SaveProfile();
        _tips.SetToolTip(_saveProfile, "Save the values below to this profile");
        _profileMenuButton = Ui.Icon("\uE712", "Profile actions", _tips);
        _profileMenuButton.Size = new Size(34, 34);
        var pm = new ContextMenuStrip();
        pm.Items.Add("New Profile", null, (_, _) => NewProfile());
        pm.Items.Add("Save As…", null, (_, _) => SaveProfileAs());
        pm.Items.Add("Duplicate", null, (_, _) => DuplicateProfile());
        pm.Items.Add("Rename…", null, (_, _) => RenameProfile());
        pm.Items.Add("Favorite", null, (_, _) => ToggleFavorite());
        pm.Items.Add("Notes…", null, (_, _) => EditNotes());
        pm.Items.Add(new ToolStripSeparator());
        pm.Items.Add("Delete Profile…", null, (_, _) => DeleteProfile());
        pm.Opening += (_, _) => ((ToolStripMenuItem)pm.Items[4]).Checked = SavedProfile()?.Favorite == true;
        _profileMenuButton.Click += (_, _) => pm.Show(_profileMenuButton, new Point(_profileMenuButton.Width - pm.Width, _profileMenuButton.Height));
        var actions = Ui.Row(_saveProfile, _profileMenuButton);
        actions.Anchor = AnchorStyles.Right;
        g.Controls.Add(actions, 1, 0);

        var modes = new TableLayoutPanel { ColumnCount = 2, Width = 300, Height = 34, Margin = new Padding(0, 8, 0, 0) };
        modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        modes.Controls.Add(_modeGui, 0, 0);
        modes.Controls.Add(_modeJson, 1, 0);
        _modeGui.CheckedChanged += (_, _) => { if (_modeGui.Checked) OnModeChanged(); };
        _modeJson.CheckedChanged += (_, _) => { if (_modeJson.Checked) OnModeChanged(); };
        g.Controls.Add(modes, 0, 1);
        _guiLinks = Ui.Row(Ui.Link("View JSON", ViewJson), Ui.Link("Export…", ExportJson), Ui.Link("Reset to upstream defaults", ResetGui));
        _guiLinks.Anchor = AnchorStyles.Right;
        _guiLinks.Margin = new Padding(0, 8, 0, 0);
        g.Controls.Add(_guiLinks, 1, 1);
        _pending.Margin = new Padding(0, 10, 0, 0);
        _pending.Visible = false;
        g.Controls.Add(_pending, 0, 2);
        g.SetColumnSpan(_pending, 2);
        card.Controls.Add(g);
        stack.Controls.Add(card);

        BuildGuiPanel();
        BuildJsonPanel();
        _guiPanel.Margin = _jsonPanel.Margin = Padding.Empty;
        stack.Controls.Add(_guiPanel);
        stack.Controls.Add(_jsonPanel);
        host.Controls.Add(stack);
        return host;
    }

    /// <summary>Adds a labelled field; text boxes get their frame here. Returns the next row.</summary>
    int AddField(TableLayoutPanel g, int column, int row, string label, Control c, string? tip = null)
    {
        var l = Ui.FieldLabel(label);
        if (column > 0) l.Margin = new Padding(24, 6, 12, 6);
        g.Controls.Add(l, column, row);
        if (tip is not null) { _tips.SetToolTip(l, tip); _tips.SetToolTip(c, tip); }
        if (c is TextBox t) c = Ui.Framed(t);
        c.Margin = new Padding(0, 4, 0, 4);
        g.Controls.Add(c, column + 1, row);
        return row + 1;
    }

    static Card FieldCard(string title, int gapRight, out TableLayoutPanel grid)
    {
        var card = new Card { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(18, 14, 18, 12), Margin = new Padding(0, 0, gapRight, 12) };
        grid = Ui.Grid(2, 0, 100);
        var head = Ui.Label(title, Theme.Section);
        head.Margin = new Padding(0, 0, 0, 8);
        grid.Controls.Add(head, 0, 0);
        grid.SetColumnSpan(head, 2);
        card.Controls.Add(grid);
        return card;
    }

    void BuildGuiPanel()
    {
        var page = Ui.Grid(2, 50, 50);

        page.Controls.Add(FieldCard("Model", 12, out var m), 0, 0);
        var modelRow = Ui.Grid(2, 100);
        modelRow.Dock = DockStyle.Fill;
        _model.Margin = Padding.Empty;
        _model.Format += (_, e) => { if (e.ListItem is ModelFile f) e.Value = f.Size > 0 ? $"{Path.GetFileNameWithoutExtension(f.RelativePath)}  ·  {ModelLibrary.FormatSize(f.Size)}" : f.RelativePath; };
        _pleIo.SetOptions([new("Default (SSD)", null), new("SSD (direct)", "direct"), new("RAM (ram)", "ram")]);
        _pleIo.SelectedIndex = 0;
        _model.SelectedIndexChanged += (_, _) =>
        {
            var path = (_model.SelectedItem as ModelFile)?.FullPath;
            _tips.SetToolTip(_model, path);
            ShowProfileEfforts(path);
        };
        modelRow.Controls.Add(_model, 0, 0);
        var browse = Ui.Icon("\uE8E5", "Browse for a model file", _tips);
        browse.Click += (_, _) => BrowseModel();
        modelRow.Controls.Add(browse, 1, 0);
        int row = AddField(m, 0, 1, "Model", modelRow);
        row = AddField(m, 0, row, "API model name", _alias, "alias: the model name the API reports");
        row = AddField(m, 0, row, "Context size", _context, "max-context: longest context in tokens (KV cache grows with it)");
        row = AddField(m, 0, row, "KV cache", _kv, "kv: KV storage type. int8 is recommended for Qwen4-35B-A3B");
        AddField(m, 0, row, "Speculative", _spec, "spec: verify windows of at most N tokens; 0 or 1 turns drafting off");

        page.Controls.Add(FieldCard("Loading and memory", 0, out var r), 1, 0);
        row = AddField(r, 0, 1, "Lazy load", _lazy, "lazy: start the API unloaded and load on the first request");
        var minutes = Ui.Label("minutes idle", null, Theme.SubtleText);
        minutes.Margin = new Padding(8, 6, 0, 0);
        row = AddField(r, 0, row, "Idle unload", Ui.Row(_idleOn, Ui.Framed(_idleMinutes, 76), minutes), "idle-unload: unload the model after this long without requests; the next request loads it again");
        row = AddField(r, 0, row, "RAM reserve (MiB)", _ramReserve, "ram-reserve-mib: RAM left free for the rest of the system");
        row = AddField(r, 0, row, "VRAM reserve (MiB)", _vramReserve, "vram-reserve-mib: VRAM kept free on the main card");
        r.Controls.Add(_totals, 0, row);
        r.SetColumnSpan(_totals, 2);
        _totals.Margin = new Padding(0, 9, 0, 4);
        _tips.SetToolTip(_totals, "Off writes \"totals-file\": \"off\". On lets Basalt keep a totals file next to this profile's launch config.");

        var advanced = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(18, 14, 18, 12) };
        var ag = Ui.Grid(2, 100);
        var note = Ui.Label("Optional. Blank fields use Basalt's own defaults.", null, Theme.SubtleText);
        note.Margin = new Padding(12, 3, 0, 0);
        ag.Controls.Add(Ui.Row(Ui.Label("Advanced", Theme.Section), note), 0, 0);
        _advancedToggle = Ui.Link("Show advanced settings", ToggleAdvanced);
        _advancedToggle.Margin = new Padding(0, 3, 0, 0);
        ag.Controls.Add(_advancedToggle, 1, 0);
        var a = Ui.Grid(4, 0, 50, 0, 50);
        a.Padding = new Padding(0, 10, 0, 0);
        row = AddField(a, 0, 0, "Parallel requests", _maxRunning, "max-running: requests that run at once (1–64)");
        row = AddField(a, 0, row, "GPU index", _gpu, "gpu: a single card number as nvidia-smi numbers it. Multi-GPU modes: use JSON File mode");
        row = AddField(a, 0, row, "N-gram table", _pleIo, "ple-io: where the n-gram (PLE) table stays. From RAM it reads faster but locks the whole table there, about 11 GiB for Qwen4-35B-A3B.\nBasalt skips the setting for models without this table, such as Gemma 4.");
        row = AddField(a, 0, row, "Drafter", _drafter, "drafter: which drafter a pack with both uses");
        row = AddField(a, 0, row, "Vision", _vision, "vision: image input mode");
        var effort = Ui.Grid(1, 100);
        effort.Dock = DockStyle.Fill;
        _effort.Margin = Padding.Empty;
        _effortNote.Margin = new Padding(0, 4, 0, 0);
        effort.Controls.Add(_effort, 0, 0);
        effort.Controls.Add(_effortNote, 0, 1);
        AddField(a, 0, row, "Reasoning effort", effort);
        _tips.SetToolTip(_effort, "reasoning-effort: used for requests that do not name one. The levels are what Basalt reported for this model.");
        row = AddField(a, 2, 0, "Expert cache", _expertCache, "expert-cache: auto or an exact count of expert blobs in VRAM");
        row = AddField(a, 2, row, "Resident budget (GiB)", _residentBudget, "resident-budget-gib: at most N GiB of experts in RAM");
        row = AddField(a, 2, row, "Conversation cache (MiB)", _convCache, "conversation-cache-mib: RAM budget for parked conversations");
        row = AddField(a, 2, row, "CPU workers", _poolWorkers, "pool-workers: CPU expert worker threads");
        row = AddField(a, 2, row, "Min. free VRAM (MiB)", _minFreeVram, "min-free-vram-mib: load an unloaded model only when this much VRAM is free");
        var checks = Ui.Row(_fitMax, _debug, _requestLines);
        foreach (Control c in checks.Controls) c.Margin = new Padding(0, 0, 24, 0);
        checks.WrapContents = true;
        checks.Margin = new Padding(0, 8, 0, 2);
        a.Controls.Add(checks, 0, 6);
        a.SetColumnSpan(checks, 4);
        _advancedPanel.Margin = Padding.Empty;
        _advancedPanel.Controls.Add(a);
        ag.Controls.Add(_advancedPanel, 0, 1);
        ag.SetColumnSpan(_advancedPanel, 2);
        advanced.Controls.Add(ag);
        page.Controls.Add(advanced, 0, 1);
        page.SetColumnSpan(advanced, 2);
        _guiPanel.Controls.Add(page);

        foreach (var c in new Control[] { _context, _spec, _ramReserve, _vramReserve, _alias, _maxRunning, _gpu, _expertCache, _convCache, _residentBudget, _poolWorkers, _minFreeVram })
            c.TextChanged += (_, _) => OnEditorChanged();
        foreach (var c in new[] { _kv, _pleIo, _drafter, _vision, _effort, _model })
            c.SelectedIndexChanged += (_, _) => OnEditorChanged();
        foreach (var c in new[] { _idleOn, _lazy, _totals, _fitMax, _debug, _requestLines })
            c.CheckedChanged += (_, _) => OnEditorChanged();
        _idleMinutes.ValueChanged += (_, _) => OnEditorChanged();
        _idleOn.CheckedChanged += (_, _) => _idleMinutes.Enabled = _idleOn.Checked;
    }

    void BuildJsonPanel()
    {
        var card = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(18, 14, 18, 14) };
        var g = Ui.Grid(1, 100);
        var head = Ui.Label("Native config file", Theme.Section);
        head.Margin = new Padding(0, 0, 0, 10);
        g.Controls.Add(head, 0, 0);
        var row = Ui.Grid(2, 100);
        row.Dock = DockStyle.Fill;
        row.Controls.Add(Ui.Framed(_jsonPath), 0, 0);
        var browse = Ui.Icon("", "Choose a native JSON config", _tips);
        browse.Click += (_, _) => BrowseJson();
        row.Controls.Add(browse, 1, 0);
        g.Controls.Add(row, 0, 1);
        var links = Ui.Row(Ui.Link("Open in editor", () => { if (File.Exists(_editor.JsonPath)) Ui.Open(_editor.JsonPath!); }),
                           Ui.Link("Show in folder", () => { if (File.Exists(_editor.JsonPath)) Ui.OpenFolderSelecting(_editor.JsonPath!); }));
        links.Margin = new Padding(0, 6, 0, 10);
        g.Controls.Add(links, 0, 2);
        var note = new Label
        {
            AutoSize = true, MaximumSize = new Size(760, 0), ForeColor = Theme.SubtleText, Margin = new Padding(0, 0, 0, 0),
            Text = "Caldera passes this file to Basalt unchanged and never writes it. Edits take effect on the next start.\n\n" +
                   "Always set on the command line, overriding the file: --host 0.0.0.0, --port and --api-key-file (Settings). " +
                   "Everything else, including usage totals, comes from the file.",
        };
        g.Controls.Add(note, 0, 3);
        card.Controls.Add(g);
        _jsonPanel.Controls.Add(card);
    }

    void ToggleAdvanced()
    {
        _advancedPanel.Visible = !_advancedPanel.Visible;
        _advancedToggle.Text = _advancedPanel.Visible ? "Hide advanced settings" : "Show advanced settings";
    }

    // ───────────────────────────── Profiles ─────────────────────────────

    Profile? SavedProfile() => _store.Profiles.FirstOrDefault(p => p.Id == _editor.Id);

    void ReloadProfiles(string? selectId)
    {
        var ordered = _store.Profiles.OrderByDescending(p => p.Favorite).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _loadingEditor = true;
        _profileBox.BeginUpdate();
        _profileBox.Items.Clear();
        foreach (var p in ordered) _profileBox.Items.Add(p);
        _profileBox.EndUpdate();
        _loadingEditor = false;
        var target = ordered.FirstOrDefault(p => p.Id == selectId) ?? ordered.FirstOrDefault();
        if (target is not null) _profileBox.SelectedItem = target;
        RebuildTrayFavorites();
    }

    bool IsDirty() => SavedProfile() is { } saved && JsonSerializer.Serialize(saved) != JsonSerializer.Serialize(_editor);

    /// <summary>Asks before discarding unsaved edits. Returns false to cancel the pending action.</summary>
    bool ConfirmDiscard()
    {
        if (!IsDirty()) return true;
        var r = MessageBox.Show(this, $"Save changes to \"{_editor.Name}\"?", "Unsaved changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) SaveProfile();
        return true;
    }

    void OnProfileSelected()
    {
        if (_loadingEditor || _profileBox.SelectedItem is not Profile p) return;
        if (p.Id == _editor.Id) return;
        if (!ConfirmDiscard())
        {
            _loadingEditor = true;
            _profileBox.SelectedItem = _profileBox.Items.Cast<Profile>().FirstOrDefault(x => x.Id == _editor.Id);
            _loadingEditor = false;
            return;
        }
        _editor = p.Clone();
        _store.Settings.LastProfileId = p.Id;
        _store.SaveSettings();
        LoadEditor();
    }

    void SaveProfile()
    {
        if (!ValidateEditor(out var err)) { MessageBox.Show(this, err, "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        int i = _store.Profiles.FindIndex(p => p.Id == _editor.Id);
        if (i < 0) _store.Profiles.Add(_editor.Clone()); else _store.Profiles[i] = _editor.Clone();
        _store.SaveProfiles();
        ReloadProfiles(_editor.Id);
        UpdateEditorStatus();
    }

    void NewProfile()
    {
        if (!ConfirmDiscard()) return;
        var name = Prompt("New profile", "Profile name:", UniqueName("New profile"));
        if (name is null) return;
        var p = new Profile { Name = name, ModelPath = _editor.ModelPath };
        _store.Profiles.Add(p);
        _store.SaveProfiles(); // saved immediately so it has a stable ID before its first launch
        _editor = p.Clone();
        ReloadProfiles(p.Id);
        LoadEditor();
    }

    void SaveProfileAs()
    {
        var name = Prompt("Save as", "New profile name:", UniqueName(_editor.Name + " copy"));
        if (name is null) return;
        var copy = _editor.Clone();
        copy.Id = new Profile().Id;
        copy.Name = name;
        _store.Profiles.Add(copy);
        _store.SaveProfiles();
        _editor = copy.Clone();
        ReloadProfiles(copy.Id);
        LoadEditor();
    }

    void DuplicateProfile()
    {
        if (SavedProfile() is not { } saved) return;
        var copy = saved.Clone();
        copy.Id = new Profile().Id; // new ID, so new launch file and separate totals
        copy.Name = UniqueName(saved.Name + " copy");
        _store.Profiles.Add(copy);
        _store.SaveProfiles();
        ReloadProfiles(_editor.Id);
    }

    void RenameProfile()
    {
        if (SavedProfile() is not { } saved) return;
        var name = Prompt("Rename profile", "Profile name:", saved.Name);
        if (name is null || name == saved.Name) return;
        saved.Name = name; // ID kept: launch file and native totals stay with it
        _editor.Name = name;
        _store.SaveProfiles();
        ReloadProfiles(saved.Id);
    }

    void ToggleFavorite()
    {
        if (SavedProfile() is not { } saved) return;
        saved.Favorite = !saved.Favorite;
        _editor.Favorite = saved.Favorite;
        _store.SaveProfiles();
        ReloadProfiles(saved.Id);
    }

    void EditNotes()
    {
        if (SavedProfile() is not { } saved) return;
        var notes = Prompt("Profile notes", "Notes:", saved.Notes ?? "", multiline: true);
        if (notes is null) return;
        saved.Notes = notes.Length == 0 ? null : notes;
        _editor.Notes = saved.Notes;
        _store.SaveProfiles();
        _tips.SetToolTip(_profileBox, saved.Notes);
    }

    void DeleteProfile()
    {
        if (SavedProfile() is not { } saved) return;
        if (_activeProfileId == saved.Id && _server.IsRunning)
        {
            MessageBox.Show(this, "This profile is running. Stop Basalt before deleting it.", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_store.Profiles.Count == 1)
        {
            MessageBox.Show(this, "Keep at least one profile.", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, $"Delete the profile \"{saved.Name}\"?\n\nModel files and any native totals file are not deleted.", "Delete profile",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _store.Profiles.Remove(saved);
        _store.SaveProfiles();
        _editor = new Profile { Id = "" };
        ReloadProfiles(null);
    }

    string UniqueName(string baseName)
    {
        var name = baseName;
        for (int i = 2; _store.Profiles.Any(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)); i++) name = $"{baseName} {i}";
        return name;
    }

    string? Prompt(string title, string label, string value, bool multiline = false)
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            AutoScaleMode = AutoScaleMode.Dpi, ShowInTaskbar = false, BackColor = Theme.Window, ForeColor = Theme.Text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16),
        };
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        t.Controls.Add(Ui.Label(label));
        var box = new TextBox { Text = value, Width = 380, Multiline = multiline, Height = multiline ? 120 : 28, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, AcceptsReturn = multiline };
        var field = Ui.Framed(box, 380);
        field.Margin = new Padding(0, 6, 0, 12);
        t.Controls.Add(field);
        var ok = Ui.Primary("OK"); ok.DialogResult = DialogResult.OK;
        var cancel = Ui.Secondary("Cancel"); cancel.DialogResult = DialogResult.Cancel;
        var buttons = Ui.Row(ok, cancel); buttons.Anchor = AnchorStyles.Right;
        t.Controls.Add(buttons);
        f.Controls.Add(t);
        f.AcceptButton = multiline ? null : ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK) return null;
        var text = box.Text.Trim();
        return multiline || text.Length > 0 ? text : null;
    }

    // ───────────────────────────── Editor binding ─────────────────────────────

    void LoadEditor()
    {
        _loadingEditor = true;
        var g = _editor.Gui;
        (_editor.Mode == ProfileMode.Json ? _modeJson : _modeGui).Checked = true;
        ShowMode();
        SelectModel(_editor.ModelPath);
        _context.Text = g.MaxContext?.ToString() ?? "";
        _kv.Select(g.Kv);
        _idleOn.Checked = g.IdleUnloadSeconds is not null;
        _idleMinutes.Enabled = _idleOn.Checked;
        _idleMinutes.Value = Math.Clamp((g.IdleUnloadSeconds ?? 900) / 60, 1, 1440);
        _lazy.Checked = g.Lazy;
        _spec.Text = g.Spec?.ToString() ?? "";
        _ramReserve.Text = g.RamReserveMib?.ToString() ?? "";
        _vramReserve.Text = g.VramReserveMib?.ToString() ?? "";
        _alias.Text = g.Alias ?? "";
        _totals.Checked = g.PersistTotals;
        _maxRunning.Text = g.MaxRunning?.ToString() ?? "";
        _gpu.Text = g.Gpu?.ToString() ?? "";
        _pleIo.Select(g.PleIo);
        _drafter.Select(g.Drafter);
        _expertCache.Text = g.ExpertCache ?? "";
        _convCache.Text = g.ConversationCacheMib?.ToString() ?? "";
        _residentBudget.Text = g.ResidentBudgetGib?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _poolWorkers.Text = g.PoolWorkers?.ToString() ?? "";
        _vision.Select(g.Vision);
        _minFreeVram.Text = g.MinFreeVramMib?.ToString() ?? "";
        _fitMax.Checked = g.FitMaxTokens;
        _debug.Checked = g.Debug;
        _requestLines.Checked = g.RequestLines;
        _jsonPath.Text = _editor.JsonPath ?? "";
        _tips.SetToolTip(_profileBox, _editor.Notes);
        _loadingEditor = false;
        UpdateEditorStatus();
    }

    /// <summary>Lists the reasoning levels known for a model. Every model can turn reasoning off; the rest is known after its first run.</summary>
    void ShowProfileEfforts(string? modelPath)
    {
        bool loading = _loadingEditor;
        _loadingEditor = true; // filling the list is not an edit
        bool known = _store.Settings.ModelEfforts.TryGetValue(modelPath ?? "", out var levels);
        _effort.SetOptions(Snapshot.EffortOptions(levels ?? ["none"]));
        _effort.Select(_editor.Gui.ReasoningEffort, known ? " (not a separate level for this model)" : "");
        _effortNote.Visible = !known && modelPath is not null;
        _loadingEditor = loading;
    }

    void SelectModel(string? path)
    {
        _model.BeginUpdate();
        _model.Items.Clear();
        foreach (var m in _models) _model.Items.Add(m);
        ModelFile? match = path is null ? null : _models.FirstOrDefault(m => m.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (match is null && path is not null)
        {
            // A saved path outside the library (or missing) stays selectable.
            var exists = File.Exists(path);
            var fi = exists ? new FileInfo(path) : null;
            match = new ModelFile(path, exists ? Path.GetFileName(path) + " (outside library)" : Path.GetFileName(path) + " (missing)", fi?.Length ?? 0, fi?.LastWriteTime ?? default);
            _model.Items.Insert(0, match);
        }
        _model.SelectedItem = match;
        _model.EndUpdate();
        ShowProfileEfforts(path); // also when the selected item did not change
    }

    void OnModeChanged()
    {
        if (_loadingEditor) return;
        _editor.Mode = _modeJson.Checked ? ProfileMode.Json : ProfileMode.Gui;
        ShowMode();
        UpdateEditorStatus();
    }

    void ShowMode()
    {
        _guiPanel.Visible = _guiLinks.Visible = _editor.Mode == ProfileMode.Gui;
        _jsonPanel.Visible = _editor.Mode == ProfileMode.Json;
    }

    void OnEditorChanged()
    {
        if (_loadingEditor) return;
        ReadEditor(out _);
        UpdateEditorStatus();
    }

    /// <summary>Reads controls into _editor. Type errors are reported, not guessed; Basalt validates values.</summary>
    bool ReadEditor(out string? error)
    {
        var errors = new List<string>();
        int? Int(TextBox t)
        {
            var s = t.Text.Trim();
            if (s.Length == 0) { t.ForeColor = Theme.Text; return null; }
            if (int.TryParse(s, out var v)) { t.ForeColor = Theme.Text; return v; }
            t.ForeColor = Theme.Bad; errors.Add($"{t.AccessibleName}: enter a whole number or leave it blank.");
            return null;
        }
        double? Dbl(TextBox t)
        {
            var s = t.Text.Trim();
            if (s.Length == 0) { t.ForeColor = Theme.Text; return null; }
            if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) { t.ForeColor = Theme.Text; return v; }
            t.ForeColor = Theme.Bad; errors.Add($"{t.AccessibleName}: enter a number or leave it blank.");
            return null;
        }
        var g = _editor.Gui;
        _editor.ModelPath = (_model.SelectedItem as ModelFile)?.FullPath ?? _editor.ModelPath;
        g.MaxContext = Int(_context);
        g.Kv = _kv.Value;
        g.IdleUnloadSeconds = _idleOn.Checked ? (int)_idleMinutes.Value * 60 : null;
        g.Lazy = _lazy.Checked;
        g.Spec = Int(_spec);
        g.RamReserveMib = Int(_ramReserve);
        g.VramReserveMib = Int(_vramReserve);
        g.Alias = string.IsNullOrWhiteSpace(_alias.Text) ? null : _alias.Text.Trim();
        g.PersistTotals = _totals.Checked;
        g.MaxRunning = Int(_maxRunning);
        g.Gpu = Int(_gpu);
        g.PleIo = _pleIo.Value;
        g.Drafter = _drafter.Value;
        g.ExpertCache = string.IsNullOrWhiteSpace(_expertCache.Text) ? null : _expertCache.Text.Trim();
        g.ConversationCacheMib = Int(_convCache);
        g.ResidentBudgetGib = Dbl(_residentBudget);
        g.PoolWorkers = Int(_poolWorkers);
        g.Vision = _vision.Value;
        g.ReasoningEffort = _effort.Value;
        g.MinFreeVramMib = Int(_minFreeVram);
        g.FitMaxTokens = _fitMax.Checked;
        g.Debug = _debug.Checked;
        g.RequestLines = _requestLines.Checked;
        error = errors.Count > 0 ? string.Join("\n", errors) : null;
        return errors.Count == 0;
    }

    bool ValidateEditor(out string? error)
    {
        if (_editor.Mode == ProfileMode.Gui) return ReadEditor(out error);
        error = null;
        return true;
    }

    void UpdateEditorStatus()
    {
        _profileTitle.Text = _editor.Name;
        _unsaved.Text = IsDirty() ? "● Unsaved changes" : "";
        _unsaved.Visible = _unsaved.Text.Length > 0;
        _saveProfile.Enabled = IsDirty();
        UpdatePending();
    }

    void BrowseModel()
    {
        using var d = new OpenFileDialog { Filter = "Basalt models (*.basalt)|*.basalt", Title = "Choose a model", InitialDirectory = _store.Settings.LibraryRoot ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _editor.ModelPath = d.FileName;
        _loadingEditor = true;
        SelectModel(d.FileName);
        _loadingEditor = false;
        OnEditorChanged();
    }

    void BrowseJson()
    {
        using var d = new OpenFileDialog { Filter = "Native Basalt config (*.json)|*.json|All files (*.*)|*.*", Title = "Use a native JSON config" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _editor.JsonPath = d.FileName;
        _jsonPath.Text = d.FileName;
        UpdateEditorStatus();
    }

    void ViewJson()
    {
        if (!ReadEditor(out var err)) { MessageBox.Show(this, err, "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        using var f = new Form
        {
            Text = $"Generated config — {_editor.Name}", Size = new Size(620, 520), StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Window,
            ShowInTaskbar = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.Dpi, Padding = new Padding(12),
        };
        var box = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = Theme.Mono, ScrollBars = ScrollBars.Both, WordWrap = false, Text = NativeConfig.Generate(_editor).ReplaceLineEndings() };
        var note = Ui.Label("Plus on the command line: --host 0.0.0.0 --port " + _store.Settings.Port + " --api-key-file <app data>\\api-key.txt", Theme.Small, Theme.SubtleText);
        note.Dock = DockStyle.Bottom; note.Padding = new Padding(0, 8, 0, 0);
        f.Controls.Add(box);
        f.Controls.Add(note);
        f.ShowDialog(this);
    }

    void ExportJson()
    {
        if (!ReadEditor(out var err)) { MessageBox.Show(this, err, "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        using var d = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = MakeSafe(_editor.Name) + ".json", Title = "Export native JSON" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        AppStore.WriteAtomic(d.FileName, NativeConfig.Generate(_editor));
    }

    static string MakeSafe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    void ResetGui()
    {
        if (MessageBox.Show(this, "Remove every tuning override (including the idle unload timeout) so Basalt uses its own defaults?\n\nThe model and profile stay the same.",
                "Reset to upstream defaults", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        _editor.Gui = GuiSettings.UpstreamDefaults();
        LoadEditor();
    }

    // ───────────────────────────── Models view ─────────────────────────────

    readonly ListGrid _modelList = new("Models", selectable: true, ("Model", 62), ("Size", 14), ("Modified", 24));
    readonly Label _libraryLabel = Ui.Label("", Theme.Small, Theme.SubtleText);
    int _sortColumn; bool _sortDesc;

    Control BuildModelsView()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 14), Margin = Padding.Empty };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Theme.Card };
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var head = Ui.Grid(2, 100);
        head.Controls.Add(Ui.Label("Model library", Theme.Section), 0, 0);
        var use = Ui.Primary("Use in profile");
        use.Click += (_, _) => UseSelectedModel();
        var refresh = Ui.Secondary("Refresh");
        refresh.Click += (_, _) => RefreshModels();
        var change = Ui.Secondary("Change folder…");
        change.Click += (_, _) => ChooseLibrary();
        var openC = Ui.Secondary("Show in folder");
        openC.Click += (_, _) => { if (_modelList.SelectedTag is ModelFile m) Ui.OpenFolderSelecting(m.FullPath); };
        head.Controls.Add(Ui.Row(use, openC, refresh, change), 1, 0);
        t.Controls.Add(head, 0, 0);
        var libRow = Ui.Row(_libraryLabel, Ui.Link("Open", () => { if (Directory.Exists(_store.Settings.LibraryRoot)) Ui.Open(_store.Settings.LibraryRoot!); }));
        libRow.Margin = new Padding(0, 2, 0, 10);
        _libraryLabel.Margin = new Padding(0, 4, 8, 4);
        t.Controls.Add(libRow, 0, 1);

        _modelList.ColumnHeaderMouseClick += (_, e) => { _sortDesc = e.ColumnIndex == _sortColumn && !_sortDesc; _sortColumn = e.ColumnIndex; FillModelList(); };
        _modelList.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) UseSelectedModel(); };
        t.Controls.Add(_modelList, 0, 2);
        card.Controls.Add(t);
        return card;
    }

    void ChooseLibrary()
    {
        using var d = new FolderBrowserDialog { Description = "Choose the folder that holds your .basalt models", UseDescriptionForTitle = true, InitialDirectory = _store.Settings.LibraryRoot ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _store.Settings.LibraryRoot = d.SelectedPath;
        _store.SaveSettings();
        RefreshModels();
    }

    async void RefreshModels()
    {
        var root = _store.Settings.LibraryRoot;
        _libraryLabel.Text = string.IsNullOrEmpty(root) ? "No library folder chosen yet." : $"{root}  ·  scanning…";
        _models = string.IsNullOrEmpty(root) ? [] : await Task.Run(() => ModelLibrary.Scan(root));
        _libraryLabel.Text = string.IsNullOrEmpty(root) ? "No library folder chosen yet. Choose one to list your .basalt models."
            : !Directory.Exists(root) ? $"{root}  ·  folder not found"
            : $"{root}  ·  {_models.Count} model{(_models.Count == 1 ? "" : "s")}";
        FillModelList();
        _loadingEditor = true;
        SelectModel(_editor.ModelPath);
        _loadingEditor = false;
    }

    void FillModelList()
    {
        IEnumerable<ModelFile> rows = _sortColumn switch
        {
            1 => _models.OrderBy(m => m.Size),
            2 => _models.OrderBy(m => m.Modified),
            _ => _models.OrderBy(m => m.RelativePath, StringComparer.CurrentCultureIgnoreCase),
        };
        if (_sortDesc) rows = rows.Reverse();
        string[] titles = ["Model", "Size", "Modified"];
        for (int i = 0; i < titles.Length; i++) _modelList.Columns[i].HeaderText = titles[i] + (i != _sortColumn ? "" : _sortDesc ? "  ↓" : "  ↑");
        _modelList.Rows.Clear();
        foreach (var m in rows) _modelList.AddRow(m, m.RelativePath, ModelLibrary.FormatSize(m.Size), m.Modified.ToString("g"));
    }

    void UseSelectedModel()
    {
        if (_modelList.SelectedTag is not ModelFile chosen) return;
        if (_editor.Mode != ProfileMode.Gui) _modeGui.Checked = true;
        _editor.ModelPath = chosen.FullPath;
        _loadingEditor = true;
        SelectModel(_editor.ModelPath);
        _loadingEditor = false;
        OnEditorChanged();
        _nav.Select(ProfileTab); // show where the model went
    }

    // ───────────────────────────── Window state ─────────────────────────────

    void RestoreWindow()
    {
        var b = _store.Settings.WindowBounds;
        if (b is { Length: 4 })
        {
            var r = new Rectangle(b[0], b[1], Math.Max(b[2], MinimumSize.Width), Math.Max(b[3], MinimumSize.Height));
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r) && Rectangle.Intersect(s.WorkingArea, r).Width > 200))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
        }
        if (_store.Settings.WindowMaximized) WindowState = FormWindowState.Maximized;
    }

    void SaveWindow()
    {
        var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _store.Settings.WindowBounds = [r.X, r.Y, r.Width, r.Height];
        _store.Settings.WindowMaximized = WindowState == FormWindowState.Maximized;
        _store.SaveSettings();
    }
}
