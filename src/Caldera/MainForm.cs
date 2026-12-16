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
    readonly StatusHeader _status = new();
    readonly FlatButton _startStop = Ui.Primary("Start");
    readonly FlatButton _restart = Ui.Secondary("Restart");
    readonly FlatButton _loadUnload = Ui.Secondary("Unload Model");
    readonly Label _notice = Ui.Label("", Theme.Body, Theme.SubtleText);
    readonly System.Windows.Forms.Timer _noticeTimer = new() { Interval = 3000 };

    // Profile editor
    readonly DropDown _profileBox = new() { FormattingEnabled = true, Width = 240, ItemHeight = 36 - DropDown.Frame, Anchor = AnchorStyles.Right, Margin = new Padding(16, 0, 8, 0), AccessibleName = "Launch Profile" };
    readonly FlatButton _saveProfile = Ui.Secondary("Save"), _discard = Ui.Secondary("Discard");
    readonly SegmentButton _modeGui = new() { Text = "GUI Builder", AccessibleName = "Profile mode: GUI Builder" }, _modeJson = new() { Text = "JSON File", AccessibleName = "Profile mode: JSON File" };
    readonly Panel _guiPanel = new() { AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty };
    readonly Panel _jsonPanel = new() { AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty, Visible = false };
    readonly Panel _advancedPanel = new() { AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty, Visible = false };
    readonly Label _pending = Ui.Label("", Theme.Body, Theme.Busy);
    readonly Label _profileTitle = Ui.Label("", Theme.Section);
    readonly Label _unsaved = Ui.Label("", Theme.Small, Theme.SubtleText);
    readonly Label _advancedNote = Ui.Label("", null, Theme.SubtleText);

    readonly DropDown _model = new() { FormattingEnabled = true, Dock = DockStyle.Fill, AccessibleName = "Model" };
    readonly TextBox _context = Num("8192 (default)", "Context Size");
    static readonly string[] AllKv = ["fp16", "int8", "nvfp4", "k8v4", "k8v5", "fp8", "f32"]; // until Basalt has reported the model's own
    readonly DropDown _kv = Choice("KV Cache Type", AllKv);
    readonly ToggleSwitch _idleOn = new("Idle Unload", "After", "Never") { Margin = Padding.Empty };
    readonly TextBox _idleMinutes = new() { MaxLength = 4, AccessibleName = "Idle Unload Minutes" };
    readonly ToggleSwitch _lazy = new("Lazy Load", "Model loads on the first request", "Model loads at start");
    readonly TextBox _spec = Num("model default", "Speculative Window");
    readonly TextBox _ramReserve = Num("2048 (default)", "RAM Reserve MiB");
    readonly TextBox _vramReserve = Num("model default", "VRAM Reserve MiB");
    readonly TextBox _alias = new() { PlaceholderText = "name stored in the model", Dock = DockStyle.Fill, AccessibleName = "API Model Alias" };
    readonly ToggleSwitch _totals = new("Usage Totals", "Kept across restarts", "Start at zero on every launch");

    readonly TextBox _maxRunning = Num("1 (default)", "Parallel Requests");
    readonly TextBox _gpu = Num("0 (default)", "GPU Index");
    readonly DropDown _pleIo = Choice("N-Gram Table");
    readonly DropDown _drafter = Choice("Drafter", "dmtp", "dflash2", "mtp");
    readonly TextBox _expertCache = new() { PlaceholderText = "auto (default)", Dock = DockStyle.Fill, AccessibleName = "Expert Cache" };
    readonly TextBox _convCache = Num("0 (off)", "Conversation Cache MiB");
    readonly TextBox _residentBudget = new() { PlaceholderText = "auto", Dock = DockStyle.Fill, AccessibleName = "Resident Expert Budget GiB" };
    readonly TextBox _poolWorkers = Num("auto", "CPU Workers");
    readonly DropDown _vision = Choice("Vision", "off", "dynamic", "cpu", "0");
    readonly DropDown _effort = Choice("Reasoning Effort");
    readonly Label _effortNote = Ui.Label("Start this model once to see its other levels.", Theme.Small, Theme.SubtleText);
    readonly TextBox _minFreeVram = Num("off", "Minimum Free VRAM MiB");
    readonly ToggleSwitch _fitMax = Flag("Limit max_tokens to the remaining context"), _debug = Flag("Verbose logging"), _requestLines = Flag("Log a line per request");
    FlatButton _advancedToggle = null!;

    readonly TextBox _jsonPath = new() { ReadOnly = true, PlaceholderText = "No file chosen", Dock = DockStyle.Fill, AccessibleName = "Native Config File" };

    const int ChatTab = 2, ProfileTab = 3, ModelsTab = 4;
    NavStrip _nav = null!;
    readonly Panel _content = new() { Dock = DockStyle.Fill };
    Control _overview = null!, _profileView = null!, _metricsView = null!, _modelsView = null!, _logsView = null!;
    Control[] _views = [];
    ChatView _chat = null!;
    bool _startHidden, _handleSeen;

    public MainForm(AppStore store, bool mockEngine, bool startMinimized)
    {
        _store = store;
        _mock = mockEngine;
        Text = mockEngine ? "Caldera — Mock Engine" : "Caldera";
        Ui.Prepare(this);
        MinimumSize = new Size(1000, 640);
        Size = new Size(1240, 820);
        StartPosition = FormStartPosition.CenterScreen;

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
        _ = ReadLanAddressAsync();
        if (_store.Settings.CheckBasaltUpdates) _ = CheckReleaseAsync();
    }

    /// <summary>Opt-in. Only a newer release shows, beside the installed version; a failed check is not worth a message.</summary>
    async Task CheckReleaseAsync()
    {
        await BasaltRelease.CheckAsync();
        if (!IsDisposed) UpdateHeader();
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
        ActiveControl = _startStop;
        foreach (var err in _store.LoadErrors)
            Ui.Tell(this, "Caldera", err);
    }

    /// <summary>Ctrl+S on the Profile page does what its Save button does; Esc on the Chat page stops the answer.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (keys == Keys.Escape && _nav.Selected == ChatTab && _chat.StopByKey()) return true;
        if (keys != (Keys.Control | Keys.S) || _nav.Selected != ProfileTab) return base.ProcessCmdKey(ref msg, keys);
        if (_saveProfile.Enabled) SaveProfile();
        return true;
    }

    static ToggleSwitch Flag(string text) => new(text, text) { Margin = new Padding(0, 0, 28, 0) };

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
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(20, 16, 20, 16), BackColor = Theme.Window };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildNavRow(), 0, 1);
        _content.Margin = Padding.Empty;
        root.Controls.Add(_content, 0, 2);

        _chat = new ChatView(_tips);
        _metricsView = BuildMetricsView();
        _overview = BuildOverview();
        _profileView = BuildProfileView();
        _modelsView = BuildModelsView();
        _logsView = BuildLogsView();
        UpdateMetrics(showing: true); // creates its rows now, so they are scaled with the window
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
        if (view == _metricsView) UpdateMetrics(showing: true); // filled in before it appears
        view.BringToFront();
        Ui.Batch(view, () => view.Visible = true);
        if (_views.Any(v => v != view && v.ContainsFocus)) ActiveControl = _nav.Current; // or a button on the hidden page still takes Space and Enter
        foreach (var other in _views) if (other != view) other.Visible = false; // after the new one shows, so no empty page in between
        if (view == _logsView) RefreshLogView();
    }

    /// <summary>What Basalt is doing on the left, what to run and the buttons that act on it on the right.</summary>
    Control BuildHeader()
    {
        var t = Ui.Grid(5, 100);
        t.Margin = new Padding(0, 0, 0, 8);
        t.Controls.Add(_status, 0, 0);
        _profileBox.Format += (_, e) => { if (e.ListItem is Profile p) e.Value = (p.Favorite ? "★ " : "") + p.Name; };
        _profileBox.SelectedIndexChanged += (_, _) => OnProfileSelected();
        t.Controls.Add(_profileBox, 1, 0);
        _loadUnload.Visible = false;
        _loadUnload.Click += async (_, _) => await LoadUnloadAsync();
        _restart.Click += async (_, _) => await RestartAsync();
        _tips.SetToolTip(_restart, "Stop and start again with the profile as it is in the editor");
        _startStop.Click += async (_, _) => await StartStopAsync();
        int column = 2;
        foreach (var b in new[] { _loadUnload, _restart, _startStop })
        {
            b.Anchor = AnchorStyles.Right;
            b.MinimumSize = new Size(b == _startStop ? 104 : 0, 36);
            t.Controls.Add(b, column++, 0);
        }
        _startStop.Margin = Padding.Empty;
        return t;
    }

    /// <summary>Pages on the left; short confirmations, Settings and the menu on the right.</summary>
    Control BuildNavRow()
    {
        var t = Ui.Grid(3, 0, 100);
        t.Margin = new Padding(0, 0, 0, 12);
        _nav = new NavStrip("Overview", "Metrics", "Chat", "Profile", "Models", "Logs");
        t.Controls.Add(_nav, 0, 0);

        _notice.AutoSize = false;
        _notice.AutoEllipsis = true;
        _notice.TextAlign = ContentAlignment.MiddleRight;
        _notice.Dock = DockStyle.Fill;
        _notice.Margin = new Padding(12, 0, 8, 0);
        t.Controls.Add(_notice, 1, 0);
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); _notice.Text = ""; };
        Ui.Notice = text => { _notice.Text = text; _noticeTimer.Stop(); _noticeTimer.Start(); };

        var settings = Ui.Icon("\uE713", "Settings", _tips);
        settings.Click += (_, _) => OpenSettings();
        var more = Ui.Icon("\uE712", "More Actions", _tips);
        var menu = Ui.Menu(ticks: true);
        var console = menu.Items.Add("Open Basalt Console", null, (_, _) => OpenConsole("/"));
        var monitor = menu.Items.Add("Open Native Request Monitor", null, (_, _) => OpenConsole("/api-monitor"));
        menu.Items.Add("Basalt Documentation", null, (_, _) => Ui.Open($"https://github.com/jesdga95/basalt/tree/{(BasaltVersion is { } v ? "v" + v : "main")}/docs"));
        menu.Items.Add(new ToolStripSeparator());
        _compactItem = new ToolStripMenuItem("Compact Monitor", null, (_, _) => ToggleCompact());
        menu.Items.Add(_compactItem);
        menu.Items.Add("Copy Launch Command", null, (_, _) => CopyLaunchCommand());
        menu.Items.Add(new ToolStripSeparator());
        var engineFolder = menu.Items.Add("Open Engine Folder", null, (_, _) => { if (EngineRoot() is { } r) Ui.Open(r); });
        menu.Items.Add("Open Application Data Folder", null, (_, _) => Ui.Open(_store.Root));
        menu.Items.Add("Export Preferences…", null, (_, _) => ExportPreferences());
        menu.Items.Add("Import Preferences…", null, (_, _) => ImportPreferences());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Stop Basalt and Exit", null, async (_, _) => await ExitAsync());
        menu.Opening += (_, _) => { console.Enabled = monitor.Enabled = _server.IsRunning; engineFolder.Enabled = EngineRoot() is not null; };
        more.Click += (_, _) => Ui.DropMenu(menu, more);
        settings.Size = more.Size = new Size(34, 34);
        t.Controls.Add(Ui.Row(settings, more), 2, 0);
        return t;
    }

    Control BuildProfileView()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window };
        var stack = Ui.Grid(1, 100);
        stack.BackColor = Theme.Window;

        var card = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(18, 11, 14, 11) };
        var g = Ui.Grid(4, 0, 0, 100);
        _profileTitle.AutoEllipsis = true;
        _profileTitle.MaximumSize = new Size(320, 0);
        _profileTitle.Margin = new Padding(0, 0, 16, 0);
        _profileTitle.Anchor = AnchorStyles.Left;
        g.Controls.Add(_profileTitle, 0, 0);
        _modeGui.CheckedChanged += (_, _) => { if (_modeGui.Checked) OnModeChanged(); };
        _modeJson.CheckedChanged += (_, _) => { if (_modeJson.Checked) OnModeChanged(); };
        g.Controls.Add(new SegmentTrack(_modeGui, _modeJson) { Margin = Padding.Empty, Anchor = AnchorStyles.Left }, 1, 0);

        _unsaved.Margin = new Padding(0, 8, 12, 0);
        _saveProfile.Click += (_, _) => SaveProfile();
        _tips.SetToolTip(_saveProfile, "Save the values below to this profile (Ctrl+S)");
        _discard.Click += (_, _) => { if (SavedProfile() is { } saved) { _editor = saved.Clone(); LoadEditor(); Ui.Notice?.Invoke("Went back to the saved profile"); } };
        _tips.SetToolTip(_discard, "Go back to the saved values");
        var more = Ui.Icon("\uE712", "Profile Actions", _tips);
        more.Size = new Size(32, 32);
        more.Margin = Padding.Empty;
        var pm = Ui.Menu(ticks: true);
        pm.Items.Add("New Profile…", null, (_, _) => NewProfile());
        pm.Items.Add("Save As…", null, (_, _) => SaveProfileAs());
        pm.Items.Add("Duplicate", null, (_, _) => DuplicateProfile());
        pm.Items.Add("Rename…", null, (_, _) => RenameProfile());
        var favorite = new ToolStripMenuItem("Favorite", null, (_, _) => ToggleFavorite());
        pm.Items.Add(favorite);
        pm.Items.Add("Notes…", null, (_, _) => EditNotes());
        pm.Items.Add(new ToolStripSeparator());
        var view = pm.Items.Add("View Generated JSON", null, (_, _) => ViewJson());
        var export = pm.Items.Add("Export as JSON…", null, (_, _) => ExportJson());
        var reset = pm.Items.Add("Reset to Basalt's Defaults…", null, (_, _) => ResetGui());
        pm.Items.Add(new ToolStripSeparator());
        pm.Items.Add("Delete Profile…", null, (_, _) => DeleteProfile());
        pm.Opening += (_, _) => { favorite.Checked = SavedProfile()?.Favorite == true; view.Enabled = export.Enabled = reset.Enabled = _editor.Mode == ProfileMode.Gui; };
        more.Click += (_, _) => Ui.DropMenu(pm, more);
        var actions = Ui.Row(_unsaved, _discard, _saveProfile, more);
        actions.Anchor = AnchorStyles.Right;
        g.Controls.Add(actions, 3, 0);

        _pending.Margin = new Padding(0, 10, 0, 2);
        _pending.Visible = false;
        g.Controls.Add(_pending, 0, 1);
        g.SetColumnSpan(_pending, 4);
        card.Controls.Add(g);
        stack.Controls.Add(card);

        BuildGuiPanel();
        BuildJsonPanel();
        stack.Controls.Add(_guiPanel);
        stack.Controls.Add(_jsonPanel);
        host.Controls.Add(stack);
        return host;
    }

    /// <summary>Adds a labelled field; text boxes get their frame here. Returns the next row.</summary>
    int AddField(TableLayoutPanel g, int column, int row, string label, Control c, string? tip = null)
    {
        var l = Ui.FieldLabel(label);
        Ui.BesideField(l, 4, left: column > 0 ? 24 : 0);
        if (column == 0) l.MinimumSize = new Size(118, 0);
        g.Controls.Add(l, column, row);
        if (tip is not null) { _tips.SetToolTip(l, tip); _tips.SetToolTip(c, tip); }
        if (c is TextBox t) c = Ui.Framed(t);
        c.Margin = new Padding(0, 4, 0, 4);
        g.Controls.Add(c, column + 1, row);
        return row + 1;
    }

    static Card FieldCard(string title, int gapRight, out TableLayoutPanel grid)
    {
        var card = new Card { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, gapRight, 12) };
        grid = Ui.Grid(2, 0, 100);
        var head = Ui.Heading(title);
        grid.Controls.Add(head, 0, 0);
        grid.SetColumnSpan(head, 2);
        card.Controls.Add(grid);
        return card;
    }

    void BuildGuiPanel()
    {
        var page = Ui.Grid(2, 50, 50);

        page.SuspendLayout(); // each grid is arranged once, when it is complete
        page.Controls.Add(FieldCard("Model", 12, out var m), 0, 0);
        m.SuspendLayout();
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
            ShowModelChoices(path);
        };
        modelRow.Controls.Add(_model, 0, 0);
        var browse = Ui.Icon("\uE838", "Browse for a model file", _tips);
        browse.Click += (_, _) => BrowseModel();
        modelRow.Controls.Add(browse, 1, 0);
        int row = AddField(m, 0, 1, "Model", modelRow);
        row = AddField(m, 0, row, "API Model Name", _alias, "alias: the model name the API reports");
        row = AddField(m, 0, row, "Context Size", _context, "max-context: longest context in tokens (KV cache grows with it)");
        row = AddField(m, 0, row, "KV Cache", _kv, "kv: KV storage type. Each model takes only some of them; the list shows those once Basalt 0.8.0 or newer has run the model. int8 is recommended for Qwen4-35B-A3B");
        AddField(m, 0, row, "Speculative", _spec, "spec: verify windows of at most N tokens; 0 or 1 turns drafting off");

        page.Controls.Add(FieldCard("Loading and Memory", 0, out var r), 1, 0);
        r.SuspendLayout();
        row = AddField(r, 0, 1, "Lazy Load", _lazy, "lazy: start the API unloaded and load on the first request");
        var minutes = Ui.Label("minutes idle");
        minutes.Margin = new Padding(8, 6, 0, 0);
        var minutesBox = Ui.Framed(_idleMinutes, 52);
        _idleOn.CheckedChanged += (_, _) => minutesBox.Visible = minutes.Visible = _idleOn.Checked;
        row = AddField(r, 0, row, "Idle Unload", Ui.Row(_idleOn, minutesBox, minutes), "idle-unload: unload the model after this long without requests; the next request loads it again");
        row = AddField(r, 0, row, "RAM Reserve (MiB)", _ramReserve, "ram-reserve-mib: RAM left free for the rest of the system");
        row = AddField(r, 0, row, "VRAM Reserve (MiB)", _vramReserve, "vram-reserve-mib: VRAM kept free on the main card");
        AddField(r, 0, row, "Usage Totals", _totals, "Off writes \"totals-file\": \"off\". On lets Basalt keep a totals file next to this profile's launch config.");

        var advanced = new Card { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        var ag = Ui.Grid(2, 100);
        _advancedNote.Margin = new Padding(12, 3, 0, 0);
        ag.Controls.Add(Ui.Row(Ui.Label("Advanced", Theme.Section), _advancedNote), 0, 0);
        _advancedToggle = Ui.Link("Show Advanced Settings", ToggleAdvanced);
        _advancedToggle.Margin = Padding.Empty;
        ag.Controls.Add(_advancedToggle, 1, 0);
        var a = Ui.Grid(4, 0, 50, 0, 50);
        a.SuspendLayout();
        a.Padding = new Padding(0, 10, 0, 0);
        row = AddField(a, 0, 0, "Parallel Requests", _maxRunning, "max-running: requests that run at once (1–64)");
        row = AddField(a, 0, row, "GPU Index", _gpu, "gpu: a single card number as nvidia-smi numbers it. Multi-GPU modes: use JSON File mode");
        row = AddField(a, 0, row, "N-Gram Table", _pleIo, "ple-io: where the n-gram (PLE) table stays. From RAM it reads faster but locks the whole table there, about 11 GiB for Qwen4-35B-A3B.\nBasalt skips the setting for models without this table, such as Gemma 4.");
        row = AddField(a, 0, row, "Drafter", _drafter, "drafter: which drafter a model file with several uses (Qwen4-35B-A3B)");
        row = AddField(a, 0, row, "Vision", _vision, "vision: image input mode");
        var effort = Ui.Grid(1, 100);
        effort.Dock = DockStyle.Fill;
        _effort.Margin = Padding.Empty;
        _effortNote.Margin = new Padding(0, 4, 0, 0);
        effort.Controls.Add(_effort, 0, 0);
        effort.Controls.Add(_effortNote, 0, 1);
        AddField(a, 0, row, "Reasoning Effort", effort);
        _tips.SetToolTip(_effort, "reasoning-effort: used for requests that do not name one. The levels are what Basalt reported for this model.");
        row = AddField(a, 2, 0, "Expert Cache", _expertCache, "expert-cache: auto or an exact count of expert blobs in VRAM");
        row = AddField(a, 2, row, "Resident Budget (GiB)", _residentBudget, "resident-budget-gib: at most N GiB of experts in RAM");
        row = AddField(a, 2, row, "Conversation Cache (MiB)", _convCache, "conversation-cache-mib: RAM budget for parked conversations");
        row = AddField(a, 2, row, "CPU Workers", _poolWorkers, "pool-workers: CPU expert worker threads");
        row = AddField(a, 2, row, "Min. Free VRAM (MiB)", _minFreeVram, "min-free-vram-mib: load an unloaded model only when this much VRAM is free");
        var checks = Ui.Row(_fitMax, _debug, _requestLines);
        checks.WrapContents = true;
        checks.Margin = new Padding(0, 8, 0, 2);
        a.Controls.Add(checks, 0, 6);
        a.SetColumnSpan(checks, 4);
        _advancedPanel.Controls.Add(a);
        ag.Controls.Add(_advancedPanel, 0, 1);
        ag.SetColumnSpan(_advancedPanel, 2);
        advanced.Controls.Add(ag);
        page.Controls.Add(advanced, 0, 1);
        page.SetColumnSpan(advanced, 2);
        foreach (var grid in new[] { m, r, a, page }) grid.ResumeLayout();
        _guiPanel.Controls.Add(page);

        foreach (var c in new Control[] { _context, _idleMinutes, _spec, _ramReserve, _vramReserve, _alias, _maxRunning, _gpu, _expertCache, _convCache, _residentBudget, _poolWorkers, _minFreeVram })
            c.TextChanged += (_, _) => OnEditorChanged();
        foreach (var c in new[] { _kv, _pleIo, _drafter, _vision, _effort, _model })
            c.SelectedIndexChanged += (_, _) => OnEditorChanged();
        _tips.SetToolTip(_fitMax, "fit-max-tokens: shorten a request's max_tokens instead of refusing it when the context is nearly full");
        _tips.SetToolTip(_debug, "debug: Basalt's detailed log output, shown in Logs");
        foreach (var c in new[] { _idleOn, _lazy, _totals, _fitMax, _debug, _requestLines })
            c.CheckedChanged += (_, _) => OnEditorChanged();
    }

    void BuildJsonPanel()
    {
        var card = new Card { Dock = DockStyle.Top, AutoSize = true };
        var g = Ui.Grid(1, 100);
        g.Controls.Add(Ui.Heading("Native Config File"), 0, 0);
        var row = Ui.Grid(2, 100);
        row.Dock = DockStyle.Fill;
        row.Controls.Add(Ui.Framed(_jsonPath), 0, 0);
        var browse = Ui.Icon("\uE838", "Choose a native JSON config", _tips);
        browse.Click += (_, _) => BrowseJson();
        row.Controls.Add(browse, 1, 0);
        g.Controls.Add(row, 0, 1);
        var links = Ui.Row(Ui.Link("Open in Editor", () => Ui.OpenConfig(_editor.JsonPath!)), Ui.Link("Show in Folder", () => Ui.OpenFolderSelecting(_editor.JsonPath!)));
        links.Enabled = false;
        _jsonPath.TextChanged += (_, _) => links.Enabled = File.Exists(_jsonPath.Text);
        links.Margin = new Padding(0, 6, 0, 10);
        g.Controls.Add(links, 0, 2);
        var note = Ui.Label("Caldera passes this file to Basalt unchanged and never writes it. Edits take effect on the next start.\n\n" +
                   "Always set on the command line, overriding the file: --host 0.0.0.0, --port and --api-key-file (Settings). " +
                   "Everything else, including usage totals, comes from the file.", null, Theme.SubtleText);
        note.MaximumSize = new Size(760, 0);
        g.Controls.Add(note, 0, 3);
        card.Controls.Add(g);
        _jsonPanel.Controls.Add(card);
    }

    void ToggleAdvanced()
    {
        _advancedPanel.Visible = !_advancedPanel.Visible;
        _advancedToggle.Text = _advancedPanel.Visible ? "Hide Advanced Settings" : "Show Advanced Settings";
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
        FillModelList(); // it names the profiles that use each model
    }

    /// <summary>Whether the editor differs from the saved profile; a rejected value counts as a change too.</summary>
    bool IsDirty() => SavedProfile() is { } saved &&
        (_editor.Mode == ProfileMode.Gui && !ReadEditorQuiet() || JsonSerializer.Serialize(saved) != JsonSerializer.Serialize(_editor));

    /// <summary>Asks before discarding unsaved edits. Returns false to cancel the pending action.</summary>
    bool ConfirmDiscard()
    {
        if (!IsDirty()) return true;
        int choice = Ui.Ask(this, "Unsaved Changes", $"Save the changes to \"{_editor.Name}\"?", 0, "Save", "Don't Save", "Cancel");
        return choice == 1 || choice == 0 && SaveProfile();
    }

    void OnProfileSelected()
    {
        if (_loadingEditor || _switching || _profileBox.SelectedItem is not Profile p) return;
        if (p.Id == _editor.Id) return;
        _switching = true; // the list can report one choice twice; ask about it once
        try { if (ConfirmDiscard()) OpenProfile(p); else ShowPicked(); }
        finally { _switching = false; }
    }

    bool _switching;

    void OpenProfile(Profile p)
    {
        _editor = p.Clone();
        ShowPicked(); // saving the previous profile's edits first had put the picker back on it
        LoadEditor();
        if (_store.Settings.LastProfileId == p.Id) return;
        _store.Settings.LastProfileId = p.Id;
        _store.SaveSettings();
    }

    /// <summary>Makes the picker show the profile that is in the editor.</summary>
    void ShowPicked()
    {
        _loadingEditor = true;
        _profileBox.SelectedItem = _profileBox.Items.Cast<Profile>().FirstOrDefault(x => x.Id == _editor.Id);
        _loadingEditor = false;
    }

    bool SaveProfile()
    {
        if (!ValidateEditor(out var err)) { Ui.Tell(this, "Profile Not Saved", err!); return false; }
        int i = _store.Profiles.FindIndex(p => p.Id == _editor.Id);
        if (i < 0) _store.Profiles.Add(_editor.Clone()); else _store.Profiles[i] = _editor.Clone();
        _store.SaveProfiles();
        ReloadProfiles(_editor.Id);
        UpdateEditorStatus();
        Ui.Notice?.Invoke($"Saved \"{_editor.Name}\"");
        return true;
    }

    void NewProfile()
    {
        if (!ConfirmDiscard()) return;
        var name = Prompt("New Profile", "Profile Name:", UniqueName("New Profile"));
        if (name is null) return;
        AddProfile(new Profile { Name = name, ModelPath = _editor.ModelPath });
    }

    /// <summary>Saved immediately, so it has a stable ID before its first launch, and opened in the editor.</summary>
    void AddProfile(Profile p)
    {
        _store.Profiles.Add(p);
        _store.SaveProfiles();
        _editor = p.Clone();
        ReloadProfiles(p.Id);
        OpenProfile(p);
    }

    void SaveProfileAs()
    {
        if (!ValidateEditor(out var err)) { Ui.Tell(this, "Profile Not Saved", err!); return; }
        var name = Prompt("Save As", "New Profile Name:", UniqueName(_editor.Name + " Copy"));
        if (name is null) return;
        var copy = _editor.Clone();
        copy.Id = new Profile().Id;
        copy.Name = name;
        AddProfile(copy);
    }

    void DuplicateProfile()
    {
        if (SavedProfile() is not { } saved) return;
        var copy = saved.Clone();
        copy.Id = new Profile().Id; // new ID, so new launch file and separate totals
        copy.Name = UniqueName(saved.Name + " Copy");
        _store.Profiles.Add(copy);
        _store.SaveProfiles();
        ReloadProfiles(_editor.Id);
        Ui.Notice?.Invoke($"Created \"{copy.Name}\"");
    }

    void RenameProfile()
    {
        if (SavedProfile() is not { } saved) return;
        var name = Prompt("Rename Profile", "Profile Name:", saved.Name);
        if (name is null || name == saved.Name) return;
        saved.Name = name; // ID kept: launch file and native totals stay with it
        _editor.Name = name;
        if (_activeProfileId == saved.Id) _activeName = name;
        _store.SaveProfiles();
        ReloadProfiles(saved.Id);
        UpdateEditorStatus();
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
        var notes = Prompt("Profile Notes", "Notes:", saved.Notes ?? "", multiline: true);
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
            Ui.Tell(this, "Profile in Use", "This profile is running. Stop Basalt before deleting it.");
            return;
        }
        if (_store.Profiles.Count == 1)
        {
            Ui.Tell(this, "Last Profile", "Caldera needs at least one profile.");
            return;
        }
        if (Ui.Ask(this, "Delete Profile", $"Delete the profile \"{saved.Name}\"?\n\nModel files and any native totals file are not deleted.", 1, "Delete", "Cancel") != 0) return;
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
        var text = value;
        var box = new TextBox { Text = value, Multiline = multiline, Height = multiline ? 120 : 28, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, AcceptsReturn = multiline, AccessibleName = label };
        box.TextChanged += (_, _) => text = box.Text;
        var content = Ui.Grid(1);
        content.Dock = DockStyle.None;
        var caption = Ui.Label(label);
        caption.Margin = new Padding(0, 0, 0, 6);
        content.Controls.Add(caption);
        var field = Ui.Framed(box, 380);
        field.Margin = Padding.Empty;
        content.Controls.Add(field);
        if (Ui.Dialog(this, title, content, -1, multiline ? "Save" : "OK", "Cancel") != 0) return null;
        text = text.Trim();
        return multiline || text.Length > 0 ? text : null;
    }

    // ───────────────────────────── Editor binding ─────────────────────────────

    void LoadEditor() => Ui.Batch(_profileView, FillEditor);

    void FillEditor()
    {
        _loadingEditor = true;
        var g = _editor.Gui;
        (_editor.Mode == ProfileMode.Json ? _modeJson : _modeGui).Checked = true;
        ShowMode();
        SelectModel(_editor.ModelPath);
        _context.Text = g.MaxContext?.ToString() ?? "";
        _idleOn.Checked = g.IdleUnloadSeconds is not null;
        _idleMinutes.Text = Math.Max(1, (g.IdleUnloadSeconds ?? 900) / 60).ToString();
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

    /// <summary>
    /// Offers the reasoning levels and KV cache types Basalt reported when the model last ran; before that, only Off and every type.
    /// A saved value that is not among them stays selected and is marked.
    /// </summary>
    void ShowModelChoices(string? modelPath)
    {
        bool loading = _loadingEditor;
        _loadingEditor = true; // filling the list is not an edit
        bool known = _store.Settings.ModelEfforts.TryGetValue(modelPath ?? "", out var levels);
        var info = _store.Settings.Models.GetValueOrDefault(modelPath ?? "");
        _effort.SetOptions(Snapshot.EffortOptions(levels ?? ["none"], info?.DefaultEffort));
        _effort.Select(_editor.Gui.ReasoningEffort, known ? " (not a separate level for this model)" : "");
        _effortNote.Visible = !known && modelPath is not null;
        _kv.SetOptions((info?.Kv ?? [.. AllKv]).Select(v => new Option(v, v)).Prepend(new Option(info?.DefaultKv is { } kv ? $"Default ({kv})" : "Default", null)));
        _kv.Select(_editor.Gui.Kv, info is null ? " (removed in Basalt 0.8.0)" : " (not supported by this model)"); // the first is q4_0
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
        ShowModelChoices(path); // also when the selected item did not change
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
        _guiPanel.Visible = _editor.Mode == ProfileMode.Gui;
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
            if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)) { t.ForeColor = Theme.Text; return v; }
            t.ForeColor = Theme.Bad; errors.Add($"{t.AccessibleName}: enter a number or leave it blank.");
            return null;
        }
        var g = _editor.Gui;
        _editor.ModelPath = (_model.SelectedItem as ModelFile)?.FullPath ?? _editor.ModelPath;
        g.MaxContext = Int(_context);
        g.Kv = _kv.Value;
        int? minutes = _idleOn.Checked ? Int(_idleMinutes) : null;
        if (_idleOn.Checked && minutes is null or < 1) { _idleMinutes.ForeColor = Theme.Bad; errors.Add("Idle unload: enter the number of minutes, at least 1."); minutes = null; }
        if (minutes is not null || !_idleOn.Checked) g.IdleUnloadSeconds = minutes * 60;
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
        bool dirty = IsDirty();
        _unsaved.Text = dirty ? "Unsaved Changes" : "";
        _discard.Visible = _saveProfile.Enabled = dirty;
        var g = _editor.Gui;
        int changed = new object?[] { g.MaxRunning, g.Gpu, g.PleIo, g.Drafter, g.ExpertCache, g.ConversationCacheMib, g.ResidentBudgetGib, g.PoolWorkers, g.Vision, g.ReasoningEffort, g.MinFreeVramMib }
            .Count(v => v is not null) + new[] { g.FitMaxTokens, g.Debug, g.RequestLines }.Count(on => on);
        _advancedNote.Text = changed == 0 ? "Optional. Blank fields use Basalt's own defaults." : changed == 1 ? "1 setting in use" : $"{changed} settings in use";
        UpdatePending();
        UpdateActivity();
        UpdateSetup();
    }

    void BrowseModel()
    {
        using var d = new OpenFileDialog { Filter = "Basalt models (*.basalt)|*.basalt", Title = "Choose a Model", InitialDirectory = _store.Settings.LibraryRoot ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _editor.ModelPath = d.FileName;
        _loadingEditor = true;
        SelectModel(d.FileName);
        _loadingEditor = false;
        OnEditorChanged();
    }

    void BrowseJson()
    {
        using var d = new OpenFileDialog { Filter = "Native Basalt config (*.json)|*.json|All files (*.*)|*.*", Title = "Use a Native JSON Config" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _editor.JsonPath = d.FileName;
        _jsonPath.Text = d.FileName;
        UpdateEditorStatus();
    }

    void ViewJson()
    {
        if (!ReadEditor(out var err)) { Ui.Tell(this, "Fix the Profile Settings First", err!); return; }
        using var f = new Form
        {
            Text = $"Generated Config — {_editor.Name}", Size = new Size(620, 520), StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false, SizeGripStyle = SizeGripStyle.Hide, Padding = new Padding(16),
        };
        Ui.Prepare(f);
        var box = new OutputBox("Generated Config") { WordWrap = false, BackColor = Theme.Window };
        box.Append((NativeConfig.Generate(_editor), Theme.Mono, Theme.Text));
        var note = Ui.Label("Plus on the command line: --host 0.0.0.0 --port " + _store.Settings.Port + " --api-key-file <app data>\\api-key.txt", Theme.Small, Theme.SubtleText);
        note.Dock = DockStyle.Bottom; note.Padding = new Padding(0, 8, 0, 0);
        f.Controls.Add(box);
        f.Controls.Add(note);
        f.ResumeLayout();
        f.ShowDialog(this);
    }

    void ExportJson()
    {
        if (!ReadEditor(out var err)) { Ui.Tell(this, "Fix the Profile Settings First", err!); return; }
        using var d = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = MakeSafe(_editor.Name) + ".json", Title = "Export Native JSON" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { AppStore.WriteAtomic(d.FileName, NativeConfig.Generate(_editor)); Ui.Notice?.Invoke("Exported " + Path.GetFileName(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui.Tell(this, "JSON Not Exported", e.Message); }
    }

    static string MakeSafe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    void ResetGui()
    {
        if (Ui.Ask(this, "Reset to Basalt's Defaults", "Remove every tuning override (including the idle unload timeout) so Basalt uses its own defaults?\n\nThe model and profile stay the same.", 0, "Reset", "Cancel") != 0) return;
        _editor.Gui = GuiSettings.UpstreamDefaults();
        LoadEditor();
    }

    // ───────────────────────────── Models view ─────────────────────────────

    readonly ListGrid _modelList = new("Models", selectable: true, ("Model", 46), ("Size", 12), ("Modified", 18), ("Profiles", 24));
    readonly Label _libraryLabel = Ui.Label("", Theme.Small, Theme.SubtleText);
    int _sortColumn; bool _sortDesc;

    readonly FlatButton _newFromModel = Ui.Secondary("New Profile"), _useModel = Ui.Secondary("Use in Profile"), _showModel = Ui.Secondary("Show in Folder"), _changeFolder = Ui.Secondary("Change Folder…");

    Control BuildModelsView()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, BackColor = Theme.Card };
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var head = Ui.Grid(2, 100);
        head.Margin = new Padding(0, 0, 0, 10);
        var title = Ui.Grid(1, 100);
        title.Controls.Add(Ui.Label("Model Library", Theme.Section), 0, 0);
        _libraryLabel.AutoSize = false;
        _libraryLabel.AutoEllipsis = true;
        _libraryLabel.Height = 18;
        _libraryLabel.Dock = DockStyle.Top;
        _libraryLabel.Margin = new Padding(0, 2, 0, 0);
        title.Controls.Add(_libraryLabel, 0, 1);
        head.Controls.Add(title, 0, 0);
        _newFromModel.Click += (_, _) => NewProfileFromModel();
        _tips.SetToolTip(_newFromModel, "Create a profile with default settings for the selected model, named after it");
        _useModel.Click += (_, _) => UseSelectedModel();
        _tips.SetToolTip(_useModel, "Put the selected model in the profile chosen at the top (or double-click it)");
        _showModel.Click += (_, _) => { if (_modelList.SelectedTag is ModelFile m) Ui.OpenFolderSelecting(m.FullPath); };
        var refresh = Ui.Secondary("Refresh");
        refresh.Click += (_, _) => RefreshModels(announce: true);
        _tips.SetToolTip(refresh, "Scan the folder again");
        _changeFolder.Click += (_, _) => ChooseLibrary();
        _changeFolder.Margin = Padding.Empty;
        head.Controls.Add(Ui.Row(_newFromModel, _useModel, _showModel, refresh, _changeFolder), 1, 0);
        t.Controls.Add(head, 0, 0);

        _modelList.SelectionChanged += (_, _) => _newFromModel.Enabled = _useModel.Enabled = _showModel.Enabled = _modelList.SelectedTag is not null;
        _modelList.ColumnHeaderMouseClick += (_, e) => { _sortDesc = e.ColumnIndex == _sortColumn && !_sortDesc; _sortColumn = e.ColumnIndex; FillModelList(); };
        _modelList.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) UseSelectedModel(); };
        t.Controls.Add(_modelList, 0, 1);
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

    async void RefreshModels(bool announce = false)
    {
        var root = _store.Settings.LibraryRoot;
        _libraryLabel.Text = string.IsNullOrEmpty(root) ? "No folder chosen yet" : $"{root}  ·  scanning…";
        _changeFolder.Text = string.IsNullOrEmpty(root) ? "Choose Folder…" : "Change Folder…";
        // Off the UI thread: the drive may have to wake up first.
        var (found, exists) = string.IsNullOrEmpty(root) ? ([], false) : await Task.Run(() => (ModelLibrary.Scan(root), Directory.Exists(root)));
        if (root != _store.Settings.LibraryRoot) return; // another folder was chosen meanwhile
        _models = found;
        _libraryLabel.Text = string.IsNullOrEmpty(root) ? "No folder chosen yet"
            : !exists ? $"{root}  ·  folder not found"
            : $"{root}  ·  {_models.Count} model{(_models.Count == 1 ? "" : "s")}";
        _modelList.EmptyText = string.IsNullOrEmpty(root) ? "Choose the folder that holds your .basalt models." : "No .basalt files in this folder.";
        FillModelList();
        _loadingEditor = true;
        SelectModel(_editor.ModelPath);
        _loadingEditor = false;
        UpdateSetup();
        if (announce) Ui.Notice?.Invoke($"Found {_models.Count} model{(_models.Count == 1 ? "" : "s")}");
    }

    void FillModelList()
    {
        IEnumerable<ModelFile> rows = _sortColumn switch
        {
            1 => _models.OrderBy(m => m.Size),
            2 => _models.OrderBy(m => m.Modified),
            3 => _models.OrderBy(UsedBy, StringComparer.CurrentCultureIgnoreCase),
            _ => _models.OrderBy(m => m.RelativePath, StringComparer.CurrentCultureIgnoreCase),
        };
        if (_sortDesc) rows = rows.Reverse();
        string[] titles = ["Model", "Size", "Modified", "Profiles"];
        string UsedBy(ModelFile m) => string.Join(", ", _store.Profiles.Where(p => p.Mode == ProfileMode.Gui && m.FullPath.Equals(p.ModelPath, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name));
        var selected = (_modelList.SelectedTag as ModelFile)?.FullPath;
        for (int i = 0; i < titles.Length; i++) _modelList.Columns[i].HeaderText = titles[i] + (i != _sortColumn ? "" : _sortDesc ? "  ↓" : "  ↑");
        _modelList.Rows.Clear();
        foreach (var m in rows) _modelList.AddRow(m, m.RelativePath, ModelLibrary.FormatSize(m.Size), m.Modified.ToString("g"), UsedBy(m));
        foreach (DataGridViewRow r in _modelList.Rows) if ((r.Tag as ModelFile)?.FullPath == selected) r.Selected = true;
        _newFromModel.Enabled = _useModel.Enabled = _showModel.Enabled = _modelList.SelectedTag is not null;
    }

    void NewProfileFromModel()
    {
        if (_modelList.SelectedTag is not ModelFile chosen || !ConfirmDiscard()) return;
        AddProfile(new Profile { Name = UniqueName(Path.GetFileNameWithoutExtension(chosen.FullPath)), ModelPath = chosen.FullPath });
        _nav.Select(ProfileTab);
        Ui.Notice?.Invoke($"Created \"{_editor.Name}\"");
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
        Ui.Notice?.Invoke($"{Path.GetFileNameWithoutExtension(chosen.FullPath)} is now this profile's model");
    }

    // ───────────────────────────── Window state ─────────────────────────────

    void RestoreWindow()
    {
        var area = Screen.PrimaryScreen!.WorkingArea.Size; // high scaling on a small display
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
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
        try { _store.SaveSettings(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // must not keep Caldera from closing
    }
}
