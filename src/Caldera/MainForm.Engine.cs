using System.Globalization;

namespace Caldera;

/// <summary>Engine lifecycle, the single metrics polling loop, the dashboard, logs and tray.</summary>
public sealed partial class MainForm
{
    readonly BasaltServer _server = new();
    BasaltClient? _client;
    int _session;                       // bumped on every start/stop; stale responses are discarded
    CancellationTokenSource? _pollCts, _opCts;
    bool _lifecycleBusy, _modelBusy, _exiting, _trayHintShown;
    Task _launching = Task.CompletedTask;
    Task<bool> _stopping = Task.FromResult(true);
    int? _earlyExit;                    // Basalt ended before StartAsync was done
    string? _activeProfileId, _activeSignature, _activeName;
    EngineState _state = EngineState.Stopped;
    Snapshot? _snap;
    string? _activeModelPath;           // the running GUI profile's model
    IReadOnlyList<string> _efforts = []; // the running model's distinct reasoning levels, lowest first
    bool _effortsAsked;
    readonly double?[] _cpuHist = new double?[60], _ramHist = new double?[60];

    NotifyIcon _tray = null!;
    ToolStripMenuItem _trayStart = null!, _trayStop = null!, _trayFavorites = null!;
    readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 500 };
    int _logNext, _logShown; // position in the log buffer, and lines in the view

    // Overview controls
    Card _setup = null!;
    readonly Label _setupTitle = Ui.Label("", Theme.Section), _setupBody = Ui.Label("", null, Theme.SubtleText);
    readonly FlatButton _setupButton = Ui.Primary("");
    readonly Label _localUrl = ValueLabel(), _lanUrl = ValueLabel(), _modelId = ValueLabel(), _keyLabel = ValueLabel();
    FlatButton _consoleLink = null!, _copyModel = null!;
    bool _keyVisible;
    string? _lanIp;
    bool _lanKnown;
    readonly MetricTile _tGpu = new("GPU") { Max = 100 }, _tVram = new("VRAM"), _tCpu = new("CPU") { Max = 100 }, _tRam = new("System RAM"), _tGen = new("Generation"), _tPrefill = new("Prefill");
    readonly FactsCard _activity = new("Activity");
    readonly OutputBox _logBox = new("Engine Output") { Font = Theme.Mono };
    readonly EmptyState _tilesEmpty = new() { Dock = DockStyle.Top, Height = 220 };
    TableLayoutPanel _tiles = null!;
    bool _tilesShown, _needsSetup;
    readonly EmptyState _logEmpty = new();
    readonly Label _lastError = Ui.Label("", Theme.Body, Theme.Bad);
    readonly FlatButton _copyError = Ui.Secondary("Copy Last Error");

    static Label ValueLabel() => new TextLabel { AutoSize = true, AutoEllipsis = true, ForeColor = Theme.Text, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) };

    void InitEngine(bool startMinimized)
    {
        _server.Exited += (code, unexpected) => Post(() => OnServerExited(code, unexpected));
        BuildTray();
        _uiTimer.Tick += (_, _) => RefreshLogView();
        _logsView.VisibleChanged += (_, _) => _uiTimer.Enabled = _logsView.Visible;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => Post(() => _ = ReadLanAddressAsync());
        VisibleChanged += (_, _) => OnShownOrHidden();
        Resize += (_, _) => OnShownOrHidden();
        FormClosing += OnFormClosing;
        _startHidden = startMinimized;
    }

    /// <summary>Runs something on the UI thread, from any thread; dropped when the window is already gone.</summary>
    internal void Post(Action action)
    {
        try { if (IsHandleCreated) BeginInvoke(action); }
        catch (InvalidOperationException) { }
    }

    /// <summary>Listing the network adapters can take a while, so it happens at startup and when Windows reports a change.</summary>
    async Task ReadLanAddressAsync()
    {
        _lanIp = await Task.Run(BasaltServer.LanAddress);
        _lanKnown = true;
        UpdateConnection();
    }

    string? _installedVersion; // from basalt.exe --version, so it is known while stopped
    string? BasaltVersion => J.Str(_snap?.Raw, "engine", "version") ?? _installedVersion;

    async Task ReadInstalledVersionAsync()
    {
        var exe = _store.Settings.EnginePath;
        _installedVersion = null;
        if (!string.IsNullOrEmpty(exe) && File.Exists(exe) && Directory.Exists(EngineRoot()))
        {
            string root = EngineRoot()!;
            var extra = _store.Settings.ExtraPathDirs.ToList();
            var version = await Task.Run(() => BasaltServer.ReadVersionAsync(exe, root, extra));
            if (exe != _store.Settings.EnginePath || IsDisposed) return; // another installation was chosen meanwhile
            _installedVersion = version;
        }
        UpdateHeader();
    }

    string? EngineRoot() =>
        string.IsNullOrEmpty(_store.Settings.EnginePath) ? null
        : !string.IsNullOrWhiteSpace(_store.Settings.WorkingDirOverride) ? _store.Settings.WorkingDirOverride
        : NativeConfig.DefaultWorkingDir(_store.Settings.EnginePath);

    // ───────────────────────────── Overview ─────────────────────────────

    Control BuildOverview()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window };
        var t = Ui.Grid(1, 100);
        t.BackColor = Theme.Window;

        // First steps: the engine, then a model
        _setup = new Card { Dock = DockStyle.Top, AutoSize = true };
        var sg = Ui.Grid(2, 100);
        _setupBody.MaximumSize = new Size(640, 0);
        _setupBody.Margin = new Padding(0, 4, 0, 0);
        var text = Ui.Grid(1, 100);
        text.Controls.Add(_setupTitle, 0, 0);
        text.Controls.Add(_setupBody, 0, 1);
        sg.Controls.Add(text, 0, 0);
        _setupButton.Anchor = AnchorStyles.Right;
        _setupButton.Margin = new Padding(16, 0, 0, 0);
        _setupButton.Click += (_, _) => NextSetupStep();
        sg.Controls.Add(_setupButton, 1, 0);
        _setup.Controls.Add(sg);
        t.Controls.Add(_setup);

        var cards = Ui.Grid(2, 50, 50);
        cards.Controls.Add(BuildConnectionCard(), 0, 0);
        _activity.Margin = new Padding(0, 0, 0, 12);
        cards.Controls.Add(_activity, 1, 0);
        t.Controls.Add(cards);

        var tiles = _tiles = new TableLayoutPanel { Visible = false, Dock = DockStyle.Top, ColumnCount = 3, RowCount = 2, Height = 276, BackColor = Theme.Window, Margin = Padding.Empty };
        for (int i = 0; i < 3; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        MetricTile[] all = [_tGpu, _tVram, _tCpu, _tRam, _tGen, _tPrefill];
        for (int i = 0; i < all.Length; i++)
        {
            all[i].Dock = DockStyle.Fill;
            all[i].Margin = new Padding(0, i < 3 ? 0 : 6, i % 3 == 2 ? 0 : 12, i < 3 ? 6 : 0); // the gap is shared, so both rows are equally high
            tiles.Controls.Add(all[i], i % 3, i / 3);
        }
        t.Controls.Add(tiles);
        _tilesEmpty.Set("Basalt Is Stopped", "Start it to see live GPU, memory and speed readings here.");
        t.Controls.Add(_tilesEmpty);

        host.Controls.Add(t);
        host.Resize += (_, _) => FitTiles();
        tiles.LocationChanged += (_, _) => FitTiles();
        void FitTiles() => tiles.Height = Math.Clamp(host.ClientSize.Height - tiles.Top, LogicalToDeviceUnits(226), LogicalToDeviceUnits(440)); // use the spare height
        ClearDashboard();
        return host;
    }

    /// <summary>On a new PC, shows the one step that is missing before Start can work.</summary>
    void UpdateSetup()
    {
        bool noEngine = string.IsNullOrEmpty(_store.Settings.EnginePath);
        bool noModel = !noEngine && !_server.IsRunning && _editor.Mode == ProfileMode.Gui && string.IsNullOrEmpty(_editor.ModelPath);
        (_setupTitle.Text, _setupBody.Text, _setupButton.Text) =
            noEngine ? ("Choose Your Basalt Installation", "Select bin\\basalt.exe in an existing, working Basalt release. Caldera runs it as it is and never changes its files.", "Choose basalt.exe…")
            : _models.Count == 0 ? ("Choose Your Model Folder", "Select the folder that holds your .basalt models. Subfolders are included.", "Choose Folder…")
            : ("Choose a Model", $"The profile \"{_editor.Name}\" has no model yet. Select one from your library and use it in the profile.", "Open Models");
        if (_needsSetup == (noEngine || noModel) && _setup.IsHandleCreated) return;
        _needsSetup = _setup.Visible = noEngine || noModel;
        _tilesEmpty.Visible = !_tilesShown && !_needsSetup; // one next step at a time
    }

    void NextSetupStep()
    {
        if (!string.IsNullOrEmpty(_store.Settings.EnginePath)) { if (_models.Count == 0) ChooseLibrary(); else _nav.Select(ModelsTab); return; }
        if (SettingsForm.PickEngine(this, null) is not { } exe) return;
        _store.Settings.EnginePath = exe;
        _store.SaveSettings();
        _ = ReadInstalledVersionAsync();
        UpdateHeader();
    }

    Control BuildConnectionCard()
    {
        var card = new Card { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, 12, 12), Padding = new Padding(18, 14, 14, 16) };
        var g = Ui.Grid(3, 0, 100, 0);
        var head = Ui.Grid(2, 100);
        head.Controls.Add(Ui.Heading("Connection"), 0, 0);
        _consoleLink = Ui.Link("Open Basalt Console", () => OpenConsole("/"));
        _consoleLink.Margin = new Padding(0, 0, 4, 0);
        _tips.SetToolTip(_consoleLink, "Basalt's own web page; available while it runs");
        head.Controls.Add(_consoleLink, 1, 0);
        g.Controls.Add(head, 0, 0);
        g.SetColumnSpan(head, 3);

        int row = 1;
        FlatButton Row(string label, Label value, Func<string?> copy, string what, Control? extra = null)
        {
            g.Controls.Add(Ui.FieldLabel(label), 0, row);
            g.Controls.Add(value, 1, row);
            var b = Ui.Icon("\uE8C8", "Copy " + what, _tips);
            b.Click += (_, _) => { if (copy() is { } s) Ui.Copy(s, what, b, secret: value == _keyLabel); };
            b.Margin = Padding.Empty;
            var cell = extra is null ? (Control)b : Ui.Row(extra, b);
            cell.Anchor = AnchorStyles.Right;
            g.Controls.Add(cell, 2, row++);
            return b;
        }
        Row("Local", _localUrl, LocalBase, "local endpoint");
        Row("LAN", _lanUrl, LanBase, "LAN endpoint");
        _copyModel = Row("Model", _modelId, () => _snap?.ModelId, "model identifier");
        var eye = Ui.Icon("\uE7B3", "Show or hide the API key", _tips);
        eye.Margin = Padding.Empty;
        eye.Click += (_, _) => { _keyVisible = !_keyVisible; UpdateConnection(); };
        Row("API Key", _keyLabel, _store.GetOrCreateApiKey, "API key", eye);

        var copyAll = Ui.Secondary("Copy Connection Details");
        copyAll.Click += (_, _) => Ui.Copy(ConnectionDetails(), "connection details, including the API key", secret: true);
        _tips.SetToolTip(copyAll, "Endpoints, model and API key as text");
        var more = Ui.Secondary("Copy Example ▾");
        _tips.SetToolTip(more, "Ready-to-paste client setup; every example includes the API key");
        var menu = Ui.Menu();
        void Example(string name, Func<string> example) => menu.Items.Add(name, null, (_, _) => Ui.Copy(example(), name + " example, including the API key", secret: true));
        Example("cURL", CurlExample);
        Example("PowerShell", PowerShellExample);
        Example("OpenAI Environment Variables", () => EnvVars("OPENAI_BASE_URL", LanBase(), "OPENAI_API_KEY"));
        Example("Anthropic Environment Variables", () => EnvVars("ANTHROPIC_BASE_URL", LanRoot(), "ANTHROPIC_API_KEY"));
        more.Click += (_, _) => Ui.DropMenu(menu, more);
        var buttons = Ui.Row(copyAll, more);
        buttons.Margin = new Padding(0, 10, 0, 0);
        g.Controls.Add(buttons, 0, row);
        g.SetColumnSpan(buttons, 3);
        card.Controls.Add(g);
        return card;
    }

    int Port => _server.Active?.Port ?? _store.Settings.Port;
    string LocalBase() => $"http://127.0.0.1:{Port}/v1";
    string LanRoot() => $"http://{_lanIp ?? "127.0.0.1"}:{Port}";
    string LanBase() => LanRoot() + "/v1";
    string ModelForExamples() => _snap?.ModelId ?? (_editor.Mode == ProfileMode.Gui ? _editor.Gui.Alias ?? Path.GetFileName(_editor.ModelPath ?? "model") : "model");

    string ConnectionDetails() =>
        $"Local endpoint:      {LocalBase()}\r\nLAN endpoint:        {LanBase()}\r\nOpenAI base URL:     {LanBase()}\r\nAnthropic base URL:  {LanRoot()}\r\n" +
        $"Model:               {ModelForExamples()}\r\nAPI key:             {_store.GetOrCreateApiKey()}\r\n";

    string CurlExample() =>
        $"curl {LanBase()}/chat/completions -H \"Authorization: Bearer {_store.GetOrCreateApiKey().Replace("\"", "\\\"")}\" -H \"Content-Type: application/json\" " +
        $"-d \"{{\\\"model\\\":\\\"{ModelForExamples()}\\\",\\\"messages\\\":[{{\\\"role\\\":\\\"user\\\",\\\"content\\\":\\\"Hello\\\"}}],\\\"max_tokens\\\":64}}\"";

    string PowerShellExample() =>
        $"$headers = @{{ Authorization = 'Bearer {_store.GetOrCreateApiKey().Replace("'", "''")}' }}\r\n" +
        $"$body = @{{ model = '{ModelForExamples().Replace("'", "''")}'; messages = @(@{{ role = 'user'; content = 'Hello' }}); max_tokens = 64 }} | ConvertTo-Json -Depth 4\r\n" +
        $"(Invoke-RestMethod -Uri '{LanBase()}/chat/completions' -Method Post -Headers $headers -ContentType 'application/json' -Body $body).choices[0].message";

    string EnvVars(string urlName, string url, string keyName) =>
        $"$env:{urlName} = '{url}'\r\n$env:{keyName} = '{_store.GetOrCreateApiKey().Replace("'", "''")}'";

    /// <summary>May read the key file, so it runs on changes and not with every poll.</summary>
    void UpdateConnection()
    {
        _localUrl.Text = LocalBase();
        _lanUrl.Text = _lanIp is not null ? LanBase() : _lanKnown ? "No LAN IPv4 address found" : "";
        _modelId.Text = _snap?.ModelId ?? (_server.IsRunning ? "Waiting for Basalt…" : "Shown while Basalt runs");
        _modelId.ForeColor = _snap?.ModelId is null ? Theme.SubtleText : Theme.Text;
        _copyModel.Enabled = _snap?.ModelId is not null;
        _keyLabel.Text = _keyVisible ? _store.GetOrCreateApiKey() : new string('•', 24);
    }

    /// <summary>While running: live, last-request and cumulative figures. While stopped: what Start would launch.</summary>
    void UpdateActivity() => Ui.Batch(_activity, FillActivity);

    void FillActivity()
    {
        bool on = _server.IsRunning, gui = !on && _editor.Mode == ProfileMode.Gui;
        var s = on ? _snap : null;
        var last = s?.LastRequest;
        _activity.Title = on ? "Activity" : "Selected Profile";
        _activity.Set("Profile", on ? _activeName ?? "N/A" : _editor.Name);
        _activity.Set("Model", !gui ? null : string.IsNullOrEmpty(_editor.ModelPath) ? "None chosen yet" : Path.GetFileNameWithoutExtension(_editor.ModelPath));
        _activity.Set("Config File", on || gui ? null : string.IsNullOrEmpty(_editor.JsonPath) ? "None chosen yet" : Path.GetFileName(_editor.JsonPath));
        _activity.Set("Context", gui ? _editor.Gui.MaxContext is { } asked ? $"{asked:N0} tokens" : "Basalt's default" : s?.MaxContext is { } mc and > 0 ? $"{mc:N0} tokens" : null);
        _activity.Set("Model Loads", !gui ? null : _editor.Gui.Lazy ? "On the first request" : "At start");
        _activity.Set("Idle Unload", !gui ? null : _editor.Gui.IdleUnloadSeconds is { } idle ? $"After {idle / 60} min" : "Never");
        _activity.Set("Requests", !on ? null : s is null ? "Waiting for Basalt…"
            : $"{s.Active ?? 0:0} active · {s.Queued ?? 0:0} queued" + (s.State == EngineState.Busy && s.PromptTokens is { } pt ? $" · {pt:N0} prompt, {s.Generated ?? 0:N0} generated" : ""));
        _activity.Set("Last Request", s is null ? null : last is null ? "None yet"
            : $"{J.Num(last, "prompt_tokens") ?? 0:N0} prompt → {J.Num(last, "output_tokens") ?? 0:N0} output tokens" +
              (J.Num(last, "ttft_s") is { } ttft ? $" · first token {ttft:0.00} s" : "") +
              (J.Str(last, "finish") is { } fin and not "stop" ? $" · {fin}" : ""));
        _activity.Set("Totals", s is null ? null : s.TotalRequests is null ? "N/A"
            : $"{s.TotalRequests:N0} request{(s.TotalRequests == 1 ? "" : "s")} · {s.TotalPrompt ?? 0:N0} prompt · {s.TotalWritten ?? 0:N0} generated tokens" +
              (s.TotalsSince is { } since ? " · since " + When(DateTimeOffset.FromUnixTimeSeconds((long)since).LocalDateTime) : ""));
        static string When(DateTime d) => d.ToString(d.Date == DateTime.Today ? "t" : "d");
        Tip(_activity.Set("Engine", _store.Settings.EnginePath ?? "Not chosen yet", oneLine: true), _store.Settings.EnginePath);
    }

    // ───────────────────────────── Logs ─────────────────────────────

    Control BuildLogsView()
    {
        var card = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(18, 14, 10, 14) };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Theme.Card };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var head = Ui.Grid(2, 100);
        head.Margin = new Padding(0, 0, 0, 8);
        var title = Ui.Label("Engine Output", Theme.Section);
        title.Anchor = AnchorStyles.Left;
        head.Controls.Add(title, 0, 0);
        var copy = Ui.Secondary("Copy All");
        copy.Click += (_, _) => Ui.Copy(_server.Log.Text(), "the engine output");
        var save = Ui.Secondary("Save…");
        save.Click += (_, _) => SaveLogs();
        _copyError.Click += (_, _) => { if (_server.Log.LastError is { } e) Ui.Copy(e, "the last error"); };
        _copyError.Visible = false;
        var clear = Ui.Secondary("Clear");
        clear.Click += (_, _) => { _server.Log.Clear(); _logBox.Clear(); _logShown = 0; RefreshLogView(); };
        head.Controls.Add(Ui.Row(_copyError, copy, save, clear), 1, 0);
        _logActions = [copy, save, clear];
        t.Controls.Add(head, 0, 0);
        _lastError.Margin = new Padding(0, 0, 8, 10);
        _lastError.Dock = DockStyle.Fill; // wraps to the column instead of widening it
        _lastError.Visible = false;
        t.Controls.Add(_lastError, 0, 1);
        var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        _logEmpty.Set("No Engine Output Yet", "What Basalt prints while it starts and runs appears here.");
        body.Controls.Add(_logBox);
        body.Controls.Add(_logEmpty);
        _logEmpty.BringToFront();
        t.Controls.Add(body, 0, 2);
        card.Controls.Add(t);
        return card;
    }

    FlatButton[] _logActions = [];

    /// <summary>Adds only the new lines, so reading, scrolling and selecting are not disturbed.</summary>
    void RefreshLogView()
    {
        if (!_logsView.Visible) return;
        var err = _server.Log.LastError;
        var text = (_server.ExitCode is { } code && !_server.IsRunning ? $"Exit code {code}" : null, err) switch
        {
            (null, null) or (_, null) => "",
            (null, _) => err,
            var (exit, _) => $"{exit}: {err}",
        };
        if (_lastError.Text != text) { _lastError.Text = text; _lastError.Visible = _copyError.Visible = text.Length > 0; }

        var (lines, next) = _server.Log.Since(_logNext);
        if (_logShown + lines.Count > 4000) { _logBox.Clear(); _logShown = 0; (lines, next) = _server.Log.Since(0); } // the view keeps a little more than the buffer
        _logNext = next;
        _logShown += lines.Count;
        static Color Tint(string line) => LogBuffer.IsError(line) ? Theme.Bad : line.StartsWith("--- ") ? Theme.SubtleText : Theme.Text;
        var pieces = new List<(string, Font, Color)>();
        for (int i = 0, j; i < lines.Count; i = j)
        {
            var color = Tint(lines[i]);
            for (j = i + 1; j < lines.Count && Tint(lines[j]) == color; j++) { }
            pieces.Add((string.Join('\n', lines[i..j]) + "\n", Theme.Mono, color));
        }
        if (pieces.Count > 0) _logBox.Append(pieces);
        if (_logEmpty.Visible != (_logShown == 0)) _logEmpty.Visible = _logShown == 0;
        foreach (var b in _logActions) b.Enabled = _logShown > 0;
    }

    void SaveLogs()
    {
        using var d = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = $"basalt-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt", Title = "Save Logs" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, _server.Log.Text()); Ui.Notice?.Invoke("Saved " + Path.GetFileName(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui.Tell(this, "Logs Not Saved", e.Message); }
    }

    // ───────────────────────────── Lifecycle ─────────────────────────────

    string Signature(Profile p) => p.Id + "|" + (p.Mode == ProfileMode.Gui ? NativeConfig.Generate(p) : "json:" + p.JsonPath);

    async Task StartStopAsync()
    {
        if (_server.IsRunning || _state is EngineState.Starting or EngineState.Loading) await StopAsync();
        else await StartAsync(_editor, fromEditor: true);
    }

    async Task RestartAsync()
    {
        if (_lifecycleBusy) return;
        if (!ValidateEditor(out var err)) // before stopping what runs
        {
            _nav.Select(ProfileTab);
            Ui.Tell(this, "Fix the Profile Settings First", err!);
            return;
        }
        if (_server.IsRunning && !await StopAsync()) return;
        await StartAsync(_editor, fromEditor: true);
    }

    /// <summary>Start from the editor (visible unsaved values) or from a saved profile (tray).</summary>
    async Task StartAsync(Profile profile, bool fromEditor)
    {
        if (_exiting || _lifecycleBusy || _server.IsRunning) return;
        var s = _store.Settings;
        if (string.IsNullOrEmpty(s.EnginePath))
        {
            if (!fromEditor) { Fail("No Basalt Installation Selected", "Choose the Basalt executable in Settings."); return; }
            OpenSettings();
            s = _store.Settings;
            if (string.IsNullOrEmpty(s.EnginePath)) return;
        }
        void ProfileFail(string title, string message) { if (fromEditor) _nav.Select(ProfileTab); Fail(title, message); } // show the page that fixes it
        if (fromEditor && !ValidateEditor(out var err)) { ProfileFail("Fix the Profile Settings First", err!); return; }
        if (SavedProfile() is null && fromEditor) { SaveProfile(); }

        string configPath;
        if (profile.Mode == ProfileMode.Gui)
        {
            if (string.IsNullOrEmpty(profile.ModelPath)) { ProfileFail("No Model Selected", "Choose a model for this profile."); return; }
            if (!File.Exists(profile.ModelPath)) { ProfileFail("Model File Not Found", $"{profile.ModelPath}\n\nReselect the model for this profile."); return; }
            configPath = _store.LaunchConfigPath(profile);
            try { AppStore.WriteAtomic(configPath, NativeConfig.Generate(profile)); } // the stable per-profile launch file; only rewritten while stopped
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail("Launch File Not Written", e.Message); return; }
        }
        else
        {
            if (string.IsNullOrEmpty(profile.JsonPath) || !File.Exists(profile.JsonPath)) { ProfileFail("Config File Not Found", $"{profile.JsonPath}\n\nChoose the native JSON file again."); return; }
            configPath = profile.JsonPath!;
        }

        string key;
        try { key = _store.GetOrCreateApiKey(); }
        catch (Exception e) { Fail("API Key Unavailable", e.Message); return; }

        var launch = new NativeConfig.Launch(s.EnginePath!, EngineRoot()!, Path.GetFullPath(configPath),
            string.IsNullOrWhiteSpace(s.PythonPath) ? null : s.PythonPath, s.ExtraPathDirs, s.Port, _store.KeyPath, _mock);

        _lifecycleBusy = true;
        _earlyExit = null;
        try
        {
            await (_launching = Task.Run(() => _server.Start(launch)));
        }
        catch (Exception e)
        {
            _lifecycleBusy = false;
            _server.Log.SetLastError(e.Message);
            Fail("Basalt Did Not Start", e.Message);
            return;
        }
        _lifecycleBusy = false;

        _activeProfileId = profile.Id;
        _activeName = profile.Name;
        _activeSignature = Signature(profile);
        _activeGui = profile.Mode == ProfileMode.Gui ? profile.Gui.Clone() : null;
        _activeModelPath = profile.Mode == ProfileMode.Gui ? profile.ModelPath : null;
        _efforts = [];
        _effortsAsked = false;
        _client?.Dispose();
        _client = new BasaltClient(launch.Port, key);
        _snap = null;
        _chat.Reset();
        ClearDashboard();
        int session = ++_session;
        _pollCts = new CancellationTokenSource();
        SetState(EngineState.Starting, "Starting", profile.Name);
        UpdateHeader();
        _ = PollLoopAsync(session, _pollCts.Token);
        if (_earlyExit is { } code) OnServerExited(code, unexpected: true);
    }

    /// <summary>One stop at a time: asking again waits for the one in progress.</summary>
    Task<bool> StopAsync() => _stopping.IsCompleted ? _stopping = StopOnceAsync() : _stopping;

    async Task<bool> StopOnceAsync()
    {
        if (!_launching.IsCompleted) await Task.WhenAny(_launching); // StartAsync goes first, and reports a failure itself
        _session++;
        _pollCts?.Cancel();
        _opCts?.Cancel();
        _chat.Cancel();
        if (!_server.IsRunning && _server.Active is null) { SetState(EngineState.Stopped, "Stopped", ""); return true; }
        SetState(EngineState.Stopping, "Stopping", _activeName ?? "");
        bool ok = await _server.StopAsync();
        _snap = null;
        if (ok)
        {
            _activeProfileId = null; _activeSignature = null; _activeName = null;
            SetState(EngineState.Stopped, "Stopped", "");
        }
        else SetState(EngineState.Error, "Basalt Did Not Stop", "See Logs for what to do");
        ClearDashboard();
        UpdateHeader();
        return ok;
    }

    void OnServerExited(int code, bool unexpected)
    {
        if (!unexpected) return;
        if (_lifecycleBusy) { _earlyExit = code; return; } // StartAsync comes back to it
        if (_server.IsRunning) return; // a late report about a process that has been replaced
        _session++;
        _pollCts?.Cancel();
        _opCts?.Cancel();
        _snap = null;
        _ = _server.StopAsync(); // releases the handle; the process has already exited
        _activeProfileId = null; _activeSignature = null;
        var why = _server.Log.LastError ?? $"Basalt exited with code {code}.";
        if (_server.Log.LastError is null) _server.Log.SetLastError("Basalt stopped unexpectedly."); // Logs shows it after the exit code
        SetState(EngineState.Error, "Basalt Exited", why);
        ClearDashboard();
        UpdateHeader();
        UpdatePending();
        Notify("Basalt Stopped Unexpectedly", why, ToolTipIcon.Error);
    }

    void Fail(string title, string message)
    {
        SetState(EngineState.Error, title, message.ReplaceLineEndings(" "));
        if (Visible) Ui.Tell(this, title, message);
        else Notify(title, message, ToolTipIcon.Warning); // tray and automatic launches
    }

    async Task LoadUnloadAsync()
    {
        if (_modelBusy || _client is null || _snap?.ModelId is not { } id) return;
        bool unload = _state != EngineState.Unloaded;
        _modelBusy = true;
        _opCts = new CancellationTokenSource();
        int session = _session;
        var focused = ActiveControl;
        _loadUnload.Enabled = false;
        KeepOffPicker(focused);
        var body = System.Text.Json.JsonSerializer.Serialize(new { model = id });
        ApiResult r;
        try { r = await _client.PostAsync(unload ? "/v1/unload" : "/v1/load", body, unload ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(15), _opCts.Token); }
        catch (OperationCanceledException) { return; } // Basalt was stopped meanwhile
        finally { _modelBusy = false; }
        if (session != _session) return;
        _loadUnload.Enabled = true;
        PollNow();
        var status = J.Str(r.Body, "status");
        bool ok = r.Ok && status is "unloaded" or "loaded" or "not loaded";
        if (!ok)
            Ui.Tell(this, unload ? "Model Not Unloaded" : "Model Not Loaded", $"Basalt answered: {(r.Ok ? status : r.Message)}");
    }

    // ───────────────────────────── Polling ─────────────────────────────

    readonly SemaphoreSlim _pollNow = new(0, 1);

    /// <summary>Ends the wait between two polls. Only for the UI thread.</summary>
    void PollNow() { if (_pollNow.CurrentCount == 0) _pollNow.Release(); }

    bool _wasVisible;

    /// <summary>Current figures as soon as the window is back; as little memory as possible while it is away.</summary>
    void OnShownOrHidden()
    {
        if (MainVisible == _wasVisible) return;
        _wasVisible = !_wasVisible;
        if (_wasVisible) PollNow(); else FreeMemory();
    }

    const long Garbage = 16 << 20;
    long _collectAt = Garbage;

    /// <summary>.NET lets garbage grow to about the size of the CPU's L3 cache first, which is far more than this app holds.</summary>
    void FreeMemory()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _collectAt = GC.GetTotalMemory(false) + Garbage;
    }

    bool MainVisible => Visible && WindowState != FormWindowState.Minimized;
    bool DashboardVisible => MainVisible || _compact is not null;

    /// <summary>The one shared loop: /metrics about once a second while visible, every 5 s while hidden. Never overlaps.</summary>
    async Task PollLoopAsync(int session, CancellationToken ct)
    {
        bool wasHidden = false;
        while (!ct.IsCancellationRequested && session == _session && _server.IsRunning)
        {
            var r = await _client!.GetAsync("/metrics", TimeSpan.FromSeconds(3), ct);
            if (ct.IsCancellationRequested || session != _session) return;
            bool visible = DashboardVisible;
            if (visible && wasHidden) { Push(_cpuHist, null); Push(_ramHist, null); } // gap after resuming
            wasHidden = !visible;
            try { ApplyPoll(r, visible); }
            catch (Exception e) // one odd reply must not end the updates
            {
                _snap = null;
                SetState(EngineState.Error, "Unexpected Reply from Basalt", e.Message);
            }
            if (GC.GetTotalMemory(false) > _collectAt) FreeMemory();
            try { await _pollNow.WaitAsync(visible ? 1000 : 5000, ct); } catch (OperationCanceledException) { return; }
        }
    }

    void ApplyPoll(ApiResult r, bool visible)
    {
        var prev = _state;
        if (r.Ok && r.Body is not null)
        {
            bool first = _snap is null;
            _snap = new Snapshot { Raw = r.Body };
            if (first) UpdateHeader();
            if (!_effortsAsked && _snap is { ModelId: { } id, Efforts.Count: > 0 }) { _effortsAsked = true; _ = ReadEffortsAsync(id, _snap.Efforts, _session); }
            RememberModel(_snap);
            var st = _snap.State;
            var model = Snapshot.ShortName(_snap.ModelId);
            switch (st)
            {
                case EngineState.Loading:
                    SetState(st, _snap.LoadPercent is { } pc ? $"Loading {pc:0}%" : "Loading", model, _snap.LoadPercent ?? 0); break;
                case EngineState.Busy:
                    var phase = _snap.LiveState == "reading" ? "Reading Prompt" : _snap.Phase is { Length: > 0 } ph ? char.ToUpper(ph[0]) + ph[1..] : "Generating";
                    SetState(st, phase, _snap.LiveTokS is { } ts ? $"{ts:0.0} t/s · {model}" : model); break;
                case EngineState.Unloaded:
                    SetState(st, "Unloaded", $"{model} loads on the next request"); break;
                default:
                    SetState(st, "Ready", model); break;
            }
            if (visible) { Push(_cpuHist, _snap.Cpu); Push(_ramHist, _snap.RamUsed / (1L << 30)); }
            if (visible) UpdateDashboard();
            if (prev is EngineState.Starting or EngineState.Loading && st is EngineState.Ready or EngineState.Unloaded)
                Notify("Basalt Is Ready", $"{_activeName}: {model}", ToolTipIcon.Info);
        }
        else if (r.Status == 401)
        {
            SetState(EngineState.Error, "API Key Refused", "Check the key in Settings, then restart");
        }
        else if (_state is EngineState.Starting or EngineState.Loading)
        {
            // HTTP not up yet or still registering: keep showing startup.
        }
        else
        {
            SetState(EngineState.Error, "Not Responding", r.Message);
        }
    }

    /// <summary>Once per run: finds the model's real reasoning levels and remembers them for the Profile tab, which is used while stopped.</summary>
    async Task ReadEffortsAsync(string model, IReadOnlyList<string> reported, int session)
    {
        List<string>? levels;
        try { levels = await _client!.DistinctEffortsAsync(model, reported, _pollCts!.Token); }
        catch (OperationCanceledException) { return; }
        if (session != _session) return;
        var old = _activeModelPath is { } known ? _store.Settings.ModelEfforts.GetValueOrDefault(known) : null;
        levels ??= old ?? [.. reported.Reverse()]; // a failed check does not replace what an earlier run found
        _efforts = levels; // the chat picks them up with the next poll
        if (_mock || _activeModelPath is not { } path) return; // the mock engine does not look at the model
        if (old is not null && old.SequenceEqual(levels)) return;
        _store.Settings.ModelEfforts[path] = levels;
        _store.SaveSettings();
        if (path.Equals(_editor.ModelPath, StringComparison.OrdinalIgnoreCase)) ShowModelChoices(path);
    }

    /// <summary>Keeps the running model's KV cache types and defaults for the Profile tab. Older releases do not report them.</summary>
    void RememberModel(Snapshot s)
    {
        if (_mock || _activeModelPath is not { } path || s.KvTypes is not { Count: > 0 } kv) return;
        var old = _store.Settings.Models.GetValueOrDefault(path);
        // A level set in the profile is reported as the default too, so only a run without one shows the model's own.
        var effort = _activeGui?.ReasoningEffort is null ? s.DefaultEffort : old?.DefaultEffort;
        if (old?.Kv?.SequenceEqual(kv) == true && old.DefaultKv == s.DefaultKv && old.DefaultEffort == effort) return;
        _store.Settings.Models[path] = new ModelInfo([.. kv], s.DefaultKv, effort);
        _store.SaveSettings();
        if (path.Equals(_editor.ModelPath, StringComparison.OrdinalIgnoreCase)) ShowModelChoices(path);
    }

    static void Push(double?[] ring, double? v)
    {
        Array.Copy(ring, 1, ring, 0, ring.Length - 1);
        ring[^1] = v;
    }

    void ClearDashboard()
    {
        Array.Fill(_cpuHist, null);
        Array.Fill(_ramHist, null);
        foreach (var t in new[] { _tGpu, _tVram, _tCpu, _tRam, _tGen, _tPrefill }) t.Set("—", "", [], muted: true);
        _compact?.CopyTiles(_tGpu, _tVram, _tRam, _tGen);
        if (_tilesShown != _server.IsRunning)
        {
            _tilesShown = !_tilesShown;
            _tilesEmpty.Visible = !_tilesShown && !_needsSetup;
            _tiles.Visible = _tilesShown;
        }
        UpdateMetrics();
        UpdateActivity();
        UpdateConnection();
    }

    void UpdateDashboard()
    {
        if (_snap is not { } s) return;
        static string Gib(double bytes) => (bytes / (1L << 30)).ToString("0.0", CultureInfo.CurrentCulture);
        static void Percent(MetricTile t, double? v, string caption, double?[] samples) => t.Set(v is { } x ? $"{x:0}%" : "N/A", caption, samples, muted: v is null);
        static void Memory(MetricTile t, double? used, double? total, double?[] samples, double scale)
        {
            t.Max = total / scale;
            t.Set(used is { } u ? $"{Gib(u)} GiB" : "N/A", total is { } all ? $"of {Gib(all)} GiB" : "", samples, muted: used is null);
        }
        const string none = "No requests yet";
        static void Rate(MetricTile t, double? now, string idle, double?[] samples) => t.Set(now is { } v ? $"{v:0.0} t/s" : "Idle", now is not null && idle == none ? "First request" : idle, samples, muted: now is null);

        Percent(_tGpu, s.GpuUtil, string.Join(" · ", new[] { s.GpuTemp is { } c ? $"{c:0} °C" : null, s.GpuPower is { } p ? $"{p:0} W" : null }.Where(x => x is not null)), s.HistGpuUtil);
        Memory(_tVram, s.VramUsed, s.VramTotal, s.HistVram, 1);
        Percent(_tCpu, s.Cpu, "Whole system", (double?[])_cpuHist.Clone());
        Memory(_tRam, s.RamUsed, s.RamTotal, (double?[])_ramHist.Clone(), 1L << 30);

        var last = s.LastRequest;
        double? promptMs = J.Num(last, "prompt_ms"), prompt = J.Num(last, "prompt_tokens");
        Rate(_tGen, s.State == EngineState.Busy ? s.LiveTokS : null, J.Num(last, "decode_tok_s") is { } ld ? $"Last request {ld:0.0} t/s" : none, s.HistTokS);
        Rate(_tPrefill, s.LiveState == "reading" ? s.LivePrefill : null, promptMs is > 0 && prompt is { } lp ? $"Last request {lp / (promptMs.Value / 1000):N0} t/s" : none, s.HistPrefill);

        _compact?.CopyTiles(_tGpu, _tVram, _tRam, _tGen);
        UpdateActivity();
        UpdateMetrics();
        if (s.ModelId is not null && _modelId.Text != s.ModelId) UpdateConnection();
    }

    // ───────────────────────────── State & header ─────────────────────────────

    /// <summary>Sets a tooltip only when it changes, for callers that run with every poll.</summary>
    void Tip(Control c, string? text) { if (_tips.GetToolTip(c) != (text ?? "")) _tips.SetToolTip(c, text); }

    void SetState(EngineState state, string text, string detail, double? percent = null)
    {
        bool changed = _state != state;
        var focused = ActiveControl;
        _state = state;
        _status.Set(state, text, detail, percent);
        Tip(_status, detail); // long errors are shortened on screen
        bool running = _server.IsRunning || state is EngineState.Starting or EngineState.Loading;
        _startStop.Text = running ? "Stop" : "Start";
        _startStop.Glyph = running ? "\uEE95" : "\uF5B0";
        Ui.SetKind(_startStop, running ? ButtonKind.Secondary : ButtonKind.Primary);
        _consoleLink.Enabled = _server.IsRunning;
        _startStop.Enabled = !_lifecycleBusy && state != EngineState.Stopping;
        _restart.Visible = running; _restart.Enabled = state != EngineState.Stopping;
        bool multi = _snap is not null && J.At(_snap.Raw, "models") is System.Text.Json.Nodes.JsonArray { Count: > 1 };
        _loadUnload.Visible = state is EngineState.Ready or EngineState.Busy or EngineState.Unloaded;
        _loadUnload.Text = state == EngineState.Unloaded ? "Load Model" : "Unload Model";
        _loadUnload.Enabled = !multi && !_modelBusy;
        KeepOffPicker(focused);
        Tip(_loadUnload, multi ? "Several models are configured: use the Basalt Console" : "Native model load/unload; Stop ends the server");
        _tray.Icon = Ui.AppIcon(state);
        var tip = $"Caldera · {text}";
        if (_snap?.VramUsed is { } vu && _snap.VramTotal is { } vt) tip += $" · VRAM {vu / (1L << 30):0.0}/{vt / (1L << 30):0.0} GiB";
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;
        _trayStop.Enabled = running;
        _compact?.CopyStatus(_status);
        _chat.UpdateTarget(running ? _client : null, _snap?.ModelId, multi, state, _snap is null ? [] : _efforts, _snap?.DefaultEffort);
        DesktopIntegration.KeepAwake(_server.IsRunning && _store.Settings.PreventSleep);
        if (changed) UpdatePending();
    }

    /// <summary>When a header button that has the focus is disabled or hidden, Windows gives it to the profile picker, where an arrow key would switch profiles. The current tab takes it instead.</summary>
    void KeepOffPicker(Control? focused)
    {
        if (focused is not null && (focused == _loadUnload || focused == _restart || focused == _startStop) && (ActiveControl != focused || !focused.Enabled || !focused.Visible))
            ActiveControl = _nav.Current;
    }

    void UpdateHeader()
    {
        if (_state == EngineState.Stopped)
            SetState(EngineState.Stopped, "Stopped", string.IsNullOrEmpty(_store.Settings.EnginePath) ? "No Basalt installation chosen" : "Basalt" + (BasaltVersion is { } v ? " " + v : "") + (BasaltRelease.IsNewer(BasaltRelease.Latest, BasaltVersion) ? $"  ·  {BasaltRelease.Latest} available" : ""));
        UpdateSetup();
        UpdateActivity();
        UpdateConnection();
    }

    bool _pendingShown;

    void UpdatePending()
    {
        string? text = null;
        bool invalid = _editor.Mode == ProfileMode.Gui && !ReadEditorQuiet();
        if (_activeSignature is not null && _server.IsRunning)
            text = _editor.Id != _activeProfileId ? $"Basalt is running \"{_activeName}\". Restart to switch to \"{_editor.Name}\"."
                : invalid ? "Correct the values shown in red before restarting."
                : Signature(_editor) != _activeSignature ? "These changes apply when Basalt restarts." : null;
        else if (invalid) text = "Correct the values shown in red before starting.";
        _pending.Text = text ?? "";
        _pending.ForeColor = invalid ? Theme.Bad : Theme.Busy;
        if (_pendingShown != text is not null) _pending.Visible = _pendingShown = text is not null;
        // The editor is on its own tab, so the header button and the tab's dot say it everywhere else.
        _restart.Text = text is null ? "Restart" : "Restart to Apply";
        Ui.SetKind(_restart, text is null ? ButtonKind.Secondary : ButtonKind.Primary);
        _nav.Mark(ProfileTab, text is not null ? "changes apply on restart" : IsDirty() ? "unsaved changes" : null);
    }

    bool ReadEditorQuiet() => _loadingEditor || ReadEditor(out _);

    void OpenConsole(string path)
    {
        if (!_server.IsRunning) { Ui.Tell(this, "Basalt Is Not Running", "Start it first; Basalt serves the console itself."); return; }
        Ui.Open($"http://127.0.0.1:{Port}{path}");
    }

    void CopyLaunchCommand()
    {
        var s = _store.Settings;
        var active = _server.Active;
        string text;
        if (active is not null) text = "# Current launch\r\n" + active.ToPowerShell();
        else if (!string.IsNullOrEmpty(s.EnginePath))
        {
            var cfg = _editor.Mode == ProfileMode.Json ? _editor.JsonPath ?? "<config>" : _store.LaunchConfigPath(_editor);
            var preview = new NativeConfig.Launch(s.EnginePath, EngineRoot()!, cfg, s.PythonPath, s.ExtraPathDirs, s.Port, _store.KeyPath, _mock);
            text = "# Preview (not running). The GUI config file is written when Basalt starts.\r\n" + preview.ToPowerShell();
        }
        else { Ui.Tell(this, "No Launch Command Yet", "Choose the Basalt executable in Settings first."); return; }
        Ui.Copy(text, "the launch command");
    }

    void OpenSettings()
    {
        var oldLibrary = _store.Settings.LibraryRoot;
        using var f = new SettingsForm(_store, running: _server.IsRunning, BasaltVersion);
        if (f.ShowDialog(this) != DialogResult.OK) { UpdateHeader(); return; } // a check there may have found a release
        if (_store.Settings.LibraryRoot != oldLibrary) RefreshModels();
        _ = ReadInstalledVersionAsync();
        DesktopIntegration.KeepAwake(_server.IsRunning && _store.Settings.PreventSleep);
        UpdateHeader();
    }

    // ───────────────────────────── Tray & closing ─────────────────────────────

    void BuildTray()
    {
        var menu = Ui.Menu();
        menu.Items.Add("Open Caldera", null, (_, _) => ShowFromTray());
        menu.Items.Add("Compact Monitor", null, (_, _) => ToggleCompact());
        _trayStart = new ToolStripMenuItem("Start Last Saved Profile", null, async (_, _) => await StartLastSavedAsync());
        _trayFavorites = new ToolStripMenuItem("Favorites");
        _trayStop = new ToolStripMenuItem("Stop Basalt", null, async (_, _) => await StopAsync()) { Enabled = false };
        menu.Items.AddRange([_trayStart, _trayFavorites, _trayStop, new ToolStripSeparator()]);
        var console = menu.Items.Add("Open Basalt Console", null, (_, _) => OpenConsole("/"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Stop Basalt and Exit", null, async (_, _) => await ExitAsync());
        menu.Opening += (_, _) =>
        {
            // Settings and questions are answered for the state they were opened in, so nothing starts behind them.
            _trayStart.Enabled = _trayFavorites.Enabled = !Application.OpenForms.Cast<Form>().Any(f => f.Modal);
            _trayStart.Text = LastSaved() is { } p ? $"Start \"{MenuText(p.Name)}\"" : "Start Last Saved Profile";
            console.Enabled = _server.IsRunning;
        };
        _tray = new NotifyIcon { Icon = Ui.AppIcon(EngineState.Stopped), Text = "Caldera", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    /// <summary>A single &amp; in a menu would underline the next letter instead.</summary>
    static string MenuText(string name) => name.Replace("&", "&&");

    void RebuildTrayFavorites()
    {
        _trayFavorites.DropDownItems.Clear();
        foreach (var p in _store.Profiles.Where(p => p.Favorite).OrderBy(p => p.Name))
        {
            var id = p.Id;
            _trayFavorites.DropDownItems.Add(MenuText(p.Name), null, async (_, _) => { if (_store.Profiles.FirstOrDefault(x => x.Id == id) is { } fp) await TrayLaunch(fp); });
        }
        _trayFavorites.Visible = _trayFavorites.DropDownItems.Count > 0;
    }

    /// <summary>Tray launches use saved values only; while running they go through the normal restart path.</summary>
    async Task TrayLaunch(Profile saved)
    {
        if (_server.IsRunning && !await StopAsync()) return;
        await StartAsync(saved.Clone(), fromEditor: false);
    }

    internal void ShowFromTray()
    {
        _startHidden = false;
        Show();
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized) Native.Restore(Handle);
        Activate();
    }

    void Notify(string title, string text, ToolTipIcon icon)
    {
        if (MainVisible) return;
        _tray.ShowBalloonTip(4000, title, text, icon);
    }

    void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !_exiting)
        {
            e.Cancel = true; // the close button minimizes to the tray
            SaveWindow();
            Hide();
            if (!_trayHintShown) { _trayHintShown = true; _tray.ShowBalloonTip(3000, "Caldera Is Still Running", "Right-click its icon here and choose Stop Basalt and Exit to quit.", ToolTipIcon.Info); }
            return;
        }
        // Explicit exit, Windows shutdown or log-off: normal cleanup of the tracked process tree.
        if (_server.IsRunning) Task.Run(() => _server.StopAsync()).Wait(TimeSpan.FromSeconds(8));
        DesktopIntegration.KeepAwake(false);
        if (!_exiting) SaveWindow();
        _tray.Visible = false;
    }

    async Task ExitAsync()
    {
        if (_exiting) return;
        if (IsDirty())
        {
            ShowFromTray();
            if (!ConfirmDiscard()) return;
        }
        _exiting = true;
        SaveWindow();
        if ((_server.IsRunning || _lifecycleBusy) && !await StopAsync())
        {
            _exiting = false;
            ShowFromTray();
            Ui.Tell(this, "Basalt Did Not Stop", "See Logs, and end it manually before exiting Caldera.");
            return;
        }
        _tray.Visible = false;
        Application.Exit();
    }
}
