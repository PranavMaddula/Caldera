using System.Globalization;

namespace Caldera;

/// <summary>Engine lifecycle, the single metrics polling loop, the dashboard, logs and tray.</summary>
public sealed partial class MainForm
{
    readonly BasaltServer _server = new();
    BasaltClient? _client;
    int _session;                       // bumped on every start/stop; stale responses are discarded
    CancellationTokenSource? _pollCts, _opCts;
    bool _lifecycleBusy, _exiting, _trayHintShown;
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
    int _logVersionShown = -1;

    // Dashboard controls
    Card _onboarding = null!;
    readonly Label _enginePath = ValueLabel(), _actProfile = ValueLabel();
    readonly Label _localUrl = ValueLabel(), _lanUrl = ValueLabel(), _modelId = ValueLabel(), _keyLabel = ValueLabel();
    bool _keyVisible;
    readonly MetricTile _tGpu = new("GPU"), _tVram = new("VRAM"), _tCpu = new("CPU"), _tRam = new("System RAM"), _tGen = new("Generation"), _tPrefill = new("Prefill");
    readonly Label _actRequests = ValueLabel(), _actLast = ValueLabel(), _actTotals = ValueLabel();
    readonly TextBox _logBox = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = Theme.Mono, BorderStyle = BorderStyle.None, AccessibleName = "Engine output" };
    readonly Label _lastError = Ui.Label("", Theme.Small, Theme.SubtleText);

    static Label ValueLabel() => new() { AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 6, 8, 6), UseMnemonic = false };

    void InitEngine(bool startMinimized)
    {
        _server.Exited += (code, unexpected) => BeginInvoke(() => OnServerExited(code, unexpected));
        BuildTray();
        _uiTimer.Tick += (_, _) => { RefreshLogView(); };
        _uiTimer.Start();
        FormClosing += OnFormClosing;
        _startHidden = startMinimized;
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
        var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Window, Padding = new Padding(0, 0, 4, 0) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // First run: choose the engine
        _onboarding = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(20, 16, 20, 16) };
        var ob = Ui.Grid(2, 100);
        var obText = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        obText.Controls.Add(Ui.Label("Select your Basalt installation", Theme.Section));
        var obBody = Ui.Label("Choose bin\\basalt.exe in an existing, working Basalt release. Caldera runs it as is and never changes its files.", null, Theme.SubtleText);
        obBody.MaximumSize = new Size(560, 0);
        obBody.Margin = new Padding(0, 4, 0, 0);
        obText.Controls.Add(obBody);
        ob.Controls.Add(obText, 0, 0);
        var choose = Ui.Primary("Choose basalt.exe…");
        choose.Anchor = AnchorStyles.Right;
        choose.Click += (_, _) => OpenSettings();
        ob.Controls.Add(choose, 1, 0);
        _onboarding.Controls.Add(ob);
        t.Controls.Add(_onboarding);

        var tiles = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, RowCount = 2, Height = 276, BackColor = Theme.Window, Margin = new Padding(0, 0, 0, 0) };
        for (int i = 0; i < 3; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        MetricTile[] all = [_tGpu, _tVram, _tCpu, _tRam, _tGen, _tPrefill];
        for (int i = 0; i < all.Length; i++)
        {
            all[i].Dock = DockStyle.Fill;
            all[i].Margin = new Padding(0, 0, i % 3 == 2 ? 0 : 12, 12);
            tiles.Controls.Add(all[i], i % 3, i / 3);
        }
        _tGpu.Spark.Max = 100; _tCpu.Spark.Max = 100;
        var act = new Card { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(18, 14, 18, 10) };
        var ag = Ui.Grid(2, 0, 100);
        ag.Controls.Add(Ui.Label("Activity", Theme.Section), 0, 0);
        ag.SetColumnSpan(ag.GetControlFromPosition(0, 0)!, 2);
        ag.Controls.Add(Ui.FieldLabel("Profile"), 0, 1); ag.Controls.Add(_actProfile, 1, 1);
        ag.Controls.Add(Ui.FieldLabel("Live"), 0, 2); ag.Controls.Add(_actRequests, 1, 2);
        ag.Controls.Add(Ui.FieldLabel("Last request"), 0, 3); ag.Controls.Add(_actLast, 1, 3);
        ag.Controls.Add(Ui.FieldLabel("Native totals"), 0, 4); ag.Controls.Add(_actTotals, 1, 4);
        act.Controls.Add(ag);
        var cards = Ui.Grid(2, 50, 50);
        cards.Controls.Add(BuildConnectionCard(), 0, 0);
        cards.Controls.Add(act, 1, 0);
        t.Controls.Add(cards);
        t.Controls.Add(tiles);

        host.Controls.Add(t);
        host.Resize += (_, _) => { t.Width = host.ClientSize.Width; FitTiles(); };
        tiles.LocationChanged += (_, _) => FitTiles();
        void FitTiles() => tiles.Height = Math.Clamp(host.ClientSize.Height - tiles.Top - 4, LogicalToDeviceUnits(252), LogicalToDeviceUnits(420)); // use the spare height
        ClearDashboard();
        return host;
    }

    Control BuildConnectionCard()
    {
        var card = new Card { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(18, 14, 12, 12), Margin = new Padding(0, 0, 12, 12) };
        var g = Ui.Grid(3, 0, 100, 0);
        var head = Ui.Grid(2, 100);
        head.Controls.Add(Ui.Label("Connection", Theme.Section), 0, 0);
        var console = Ui.Link("Open Basalt Console", () => OpenConsole("/"));
        console.Margin = new Padding(0, 4, 4, 0);
        head.Controls.Add(console, 1, 0);
        g.Controls.Add(head, 0, 0);
        g.SetColumnSpan(head, 3);

        int row = 1;
        void Row(string label, Label value, Func<string?> copy, string what, Control? extra = null)
        {
            g.Controls.Add(Ui.FieldLabel(label), 0, row);
            value.AutoEllipsis = true;
            g.Controls.Add(value, 1, row);
            var b = Ui.Icon("", "Copy " + what, _tips);
            b.Click += (_, _) => { if (copy() is { } s) Ui.Copy(s, b, _tips); };
            var cell = extra is null ? (Control)b : Ui.Row(extra, b);
            cell.Anchor = AnchorStyles.Right;
            g.Controls.Add(cell, 2, row++);
        }
        Row("Local", _localUrl, () => LocalBase(), "local endpoint");
        Row("LAN", _lanUrl, () => LanBase(), "LAN endpoint");
        Row("Model", _modelId, () => _snap?.ModelId, "model identifier");
        var eye = Ui.Icon("", "Show or hide the API key", _tips);
        eye.Click += (_, _) => { _keyVisible = !_keyVisible; UpdateConnection(); };
        Row("API key", _keyLabel, () => _store.GetOrCreateApiKey(), "API key", eye);
        _enginePath.AutoSize = false; // one line, shortened when the card is narrow
        _enginePath.Dock = DockStyle.Fill;
        _enginePath.Height = Theme.Body.Height + 2;
        Row("Basalt", _enginePath, () => _store.Settings.EnginePath, "installation path");

        var copyAll = Ui.Secondary("Copy connection details");
        copyAll.Click += (_, _) => Ui.Copy(ConnectionDetails(), copyAll, _tips);
        _tips.SetToolTip(copyAll, "Endpoints, model and API key as text (includes the key)");
        var more = Ui.Secondary("Client examples ▾");
        var menu = new ContextMenuStrip();
        menu.Items.Add("cURL example (includes key)", null, (_, _) => Ui.Copy(CurlExample()));
        menu.Items.Add("PowerShell example (includes key)", null, (_, _) => Ui.Copy(PowerShellExample()));
        menu.Items.Add("OpenAI environment variables (includes key)", null, (_, _) => Ui.Copy(EnvVars("OPENAI_BASE_URL", LanBase(), "OPENAI_API_KEY")));
        menu.Items.Add("Anthropic environment variables (includes key)", null, (_, _) => Ui.Copy(EnvVars("ANTHROPIC_BASE_URL", LanRoot(), "ANTHROPIC_API_KEY")));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Launch command", null, (_, _) => CopyLaunchCommand());
        more.Click += (_, _) => menu.Show(more, new Point(0, more.Height));
        var buttons = Ui.Row(copyAll, more);
        buttons.Margin = new Padding(0, 10, 0, 0);
        g.Controls.Add(buttons, 0, row);
        g.SetColumnSpan(buttons, 3);
        card.Controls.Add(g);
        return card;
    }

    int Port => _server.Active?.Port ?? _store.Settings.Port;
    string LocalBase() => $"http://127.0.0.1:{Port}/v1";
    string? LanIp() => BasaltServer.LanAddress();
    string LanRoot() => $"http://{LanIp() ?? "127.0.0.1"}:{Port}";
    string LanBase() => LanRoot() + "/v1";
    string ModelForExamples() => _snap?.ModelId ?? (_editor.Mode == ProfileMode.Gui ? _editor.Gui.Alias ?? Path.GetFileName(_editor.ModelPath ?? "model") : "model");

    string ConnectionDetails() =>
        $"Local endpoint:      {LocalBase()}\r\nLAN endpoint:        {LanBase()}\r\nOpenAI base URL:     {LanBase()}\r\nAnthropic base URL:  {LanRoot()}\r\n" +
        $"Model:               {ModelForExamples()}\r\nAPI key:             {_store.GetOrCreateApiKey()}\r\n";

    string CurlExample() =>
        $"curl {LanBase()}/chat/completions -H \"Authorization: Bearer {_store.GetOrCreateApiKey()}\" -H \"Content-Type: application/json\" " +
        $"-d \"{{\\\"model\\\":\\\"{ModelForExamples()}\\\",\\\"messages\\\":[{{\\\"role\\\":\\\"user\\\",\\\"content\\\":\\\"Hello\\\"}}],\\\"max_tokens\\\":64}}\"";

    string PowerShellExample() =>
        $"$headers = @{{ Authorization = 'Bearer {_store.GetOrCreateApiKey()}' }}\r\n" +
        $"$body = @{{ model = '{ModelForExamples()}'; messages = @(@{{ role = 'user'; content = 'Hello' }}); max_tokens = 64 }} | ConvertTo-Json -Depth 4\r\n" +
        $"(Invoke-RestMethod -Uri '{LanBase()}/chat/completions' -Method Post -Headers $headers -ContentType 'application/json' -Body $body).choices[0].message";

    string EnvVars(string urlName, string url, string keyName) =>
        $"$env:{urlName} = '{url}'\r\n$env:{keyName} = '{_store.GetOrCreateApiKey()}'";

    void UpdateConnection()
    {
        _enginePath.Text = _store.Settings.EnginePath ?? "Not selected";
        _actProfile.Text = _server.IsRunning ? _activeName ?? "—" : "—";
        _localUrl.Text = LocalBase();
        _lanUrl.Text = LanIp() is { } ip ? $"http://{ip}:{Port}/v1" : "No LAN IPv4 address found";
        _modelId.Text = _snap?.ModelId ?? (_server.IsRunning ? "Waiting for Basalt…" : "Reported by Basalt when running");
        _modelId.ForeColor = _snap?.ModelId is null ? Theme.SubtleText : Theme.Text;
        var key = _store.GetOrCreateApiKey();
        _keyLabel.Text = _keyVisible ? key : new string('•', 24);
    }

    // ───────────────────────────── Logs ─────────────────────────────

    Control BuildLogsView()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 14), Margin = Padding.Empty };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Theme.Card };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var head = Ui.Grid(2, 100);
        head.Controls.Add(Ui.Label("Engine output", Theme.Section), 0, 0);
        var copy = Ui.Secondary("Copy");
        copy.Click += (_, _) => Ui.Copy(_server.Log.Text(), copy, _tips);
        var save = Ui.Secondary("Save…");
        save.Click += (_, _) => SaveLogs();
        var copyErr = Ui.Secondary("Copy last error");
        copyErr.Click += (_, _) => { if (_server.Log.LastError is { } e) Ui.Copy(e, copyErr, _tips); };
        var clear = Ui.Secondary("Clear");
        clear.Click += (_, _) => { _server.Log.Clear(); RefreshLogView(force: true); };
        head.Controls.Add(Ui.Row(copyErr, copy, save, clear), 1, 0);
        t.Controls.Add(head, 0, 0);
        _lastError.Margin = new Padding(0, 2, 0, 10);
        _lastError.Dock = DockStyle.Fill; // wraps to the column instead of widening it
        t.Controls.Add(_lastError, 0, 1);
        _logBox.BackColor = Theme.Card;
        _logBox.ForeColor = Theme.Text;
        t.Controls.Add(_logBox, 0, 2);
        card.Controls.Add(t);
        return card;
    }

    void RefreshLogView(bool force = false)
    {
        var err = _server.Log.LastError;
        var code = _server.ExitCode;
        _lastError.Text = (code is { } c ? $"Exit code {c}" : _server.IsRunning ? "Running" : "Not started") + (err is null ? "" : $"  ·  Last error: {err}");
        _lastError.ForeColor = err is null ? Theme.SubtleText : Theme.Bad;
        if (!_logsView.Visible || (!force && _logVersionShown == _server.Log.Version)) return;
        _logVersionShown = _server.Log.Version;
        _logBox.Text = _server.Log.Text();
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.ScrollToCaret();
    }

    void SaveLogs()
    {
        using var d = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = $"basalt-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt", Title = "Save logs" };
        if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllText(d.FileName, _server.Log.Text());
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
        if (_server.IsRunning && !await StopAsync()) return;
        await StartAsync(_editor, fromEditor: true);
    }

    /// <summary>Start from the editor (visible unsaved values) or from a saved profile (tray).</summary>
    async Task StartAsync(Profile profile, bool fromEditor)
    {
        if (_lifecycleBusy || _server.IsRunning) return;
        var s = _store.Settings;
        if (string.IsNullOrEmpty(s.EnginePath))
        {
            if (!fromEditor) { Fail("No Basalt installation selected", "Choose the Basalt executable in Settings."); return; }
            OpenSettings();
            s = _store.Settings;
            if (string.IsNullOrEmpty(s.EnginePath)) return;
        }
        void ProfileFail(string title, string message) { if (fromEditor) _nav.Select(ProfileTab); Fail(title, message); } // show the page that fixes it
        if (fromEditor && !ValidateEditor(out var err)) { ProfileFail("Fix the profile settings first", err!); return; }
        if (SavedProfile() is null && fromEditor) { SaveProfile(); }

        string configPath;
        if (profile.Mode == ProfileMode.Gui)
        {
            if (string.IsNullOrEmpty(profile.ModelPath)) { ProfileFail("No model selected", "Choose a model for this profile."); return; }
            if (!File.Exists(profile.ModelPath)) { ProfileFail("Model file not found", $"{profile.ModelPath}\n\nReselect the model for this profile."); return; }
            configPath = _store.LaunchConfigPath(profile);
            AppStore.WriteAtomic(configPath, NativeConfig.Generate(profile)); // the stable per-profile launch file; only rewritten while stopped
        }
        else
        {
            if (string.IsNullOrEmpty(profile.JsonPath) || !File.Exists(profile.JsonPath)) { ProfileFail("Config file not found", $"{profile.JsonPath}\n\nChoose the native JSON file again."); return; }
            configPath = profile.JsonPath!;
        }

        string key;
        try { key = _store.GetOrCreateApiKey(); }
        catch (Exception e) { Fail("API key unavailable", e.Message); return; }

        var launch = new NativeConfig.Launch(s.EnginePath!, EngineRoot()!, Path.GetFullPath(configPath),
            string.IsNullOrWhiteSpace(s.PythonPath) ? null : s.PythonPath, s.ExtraPathDirs, s.Port, _store.KeyPath, _mock);

        _lifecycleBusy = true;
        try
        {
            await Task.Run(() => _server.Start(launch));
        }
        catch (InvalidOperationException e)
        {
            _lifecycleBusy = false;
            _server.Log.SetLastError(e.Message);
            Fail("Basalt did not start", e.Message);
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
        SetState(EngineState.Starting, "Starting", $"{profile.Name} · starting server");
        UpdateHeader();
        _ = PollLoopAsync(session, _pollCts.Token);
    }

    async Task<bool> StopAsync()
    {
        _session++;
        _pollCts?.Cancel();
        _opCts?.Cancel();
        _chat.Cancel();
        if (!_server.IsRunning && _server.Active is null) { SetState(EngineState.Stopped, "Stopped", ""); return true; }
        SetState(EngineState.Stopping, "Stopping", "Ending the Basalt process tree");
        bool ok = await _server.StopAsync();
        _snap = null;
        if (ok)
        {
            _activeProfileId = null; _activeSignature = null; _activeName = null;
            SetState(EngineState.Stopped, "Stopped", "");
        }
        else SetState(EngineState.Error, "Stop failed", "See Logs");
        ClearDashboard();
        UpdateHeader();
        return ok;
    }

    void OnServerExited(int code, bool unexpected)
    {
        if (!unexpected) return;
        _session++;
        _pollCts?.Cancel();
        _opCts?.Cancel();
        _snap = null;
        _ = _server.StopAsync(); // releases the handle; the process has already exited
        _activeProfileId = null; _activeSignature = null;
        var why = _server.Log.LastError ?? $"Basalt exited with code {code}.";
        SetState(EngineState.Error, "Basalt exited", Short(why));
        ClearDashboard();
        UpdateHeader();
        Notify("Basalt stopped unexpectedly", why, ToolTipIcon.Error);
    }

    static string Short(string s) => s.Length > 90 ? s[..87] + "…" : s;

    void Fail(string title, string message)
    {
        SetState(EngineState.Error, title, Short(message.Replace('\n', ' ')));
        if (Visible) MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else Notify(title, message, ToolTipIcon.Warning); // tray and automatic launches
    }

    async Task LoadUnloadAsync()
    {
        if (_client is null || _snap?.ModelId is not { } id) return;
        bool unload = _state != EngineState.Unloaded;
        _opCts?.Cancel();
        _opCts = new CancellationTokenSource();
        int session = _session;
        _loadUnload.Enabled = false;
        var body = System.Text.Json.JsonSerializer.Serialize(new { model = id });
        var r = await _client.PostAsync(unload ? "/v1/unload" : "/v1/load", body, unload ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(15), _opCts.Token);
        if (session != _session) return;
        _loadUnload.Enabled = true;
        var status = J.Str(r.Body, "status");
        bool ok = r.Ok && status is "unloaded" or "loaded" or "not loaded";
        if (!ok)
            MessageBox.Show(this, $"Basalt refused to {(unload ? "unload" : "load")} the model: {(r.Ok ? status : r.Message)}", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ───────────────────────────── Polling ─────────────────────────────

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
            ApplyPoll(r, visible);
            try { await Task.Delay(visible ? 1000 : 5000, ct); } catch (OperationCanceledException) { return; }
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
            var st = _snap.State;
            var model = _snap.ModelId ?? "model";
            switch (st)
            {
                case EngineState.Loading:
                    SetState(st, _snap.LoadPercent is { } pc ? $"Loading {pc:0}%" : "Loading", model); break;
                case EngineState.Busy:
                    var phase = _snap.LiveState == "reading" ? "Reading prompt" : _snap.Phase ?? "Generating";
                    SetState(st, "Ready · busy", $"{phase}{(_snap.LiveTokS is { } ts ? $" · {ts:0.0} t/s" : "")}"); break;
                case EngineState.Unloaded:
                    SetState(st, "Unloaded", "Loads on the next request"); break;
                default:
                    SetState(st, "Ready", model); break;
            }
            if (visible) { Push(_cpuHist, _snap.Cpu); Push(_ramHist, _snap.RamUsed / (1L << 30)); }
            if (visible) UpdateDashboard();
            if (prev is EngineState.Starting or EngineState.Loading && st is EngineState.Ready or EngineState.Unloaded)
                Notify("Basalt is ready", $"{_activeName}: {model}", ToolTipIcon.Info);
        }
        else if (r.Status == 401)
        {
            SetState(EngineState.Error, "API key refused", "Basalt rejected the key; check Settings and restart");
        }
        else if (_state is EngineState.Starting or EngineState.Loading)
        {
            // HTTP not up yet or still registering: keep showing startup.
        }
        else
        {
            SetState(EngineState.Error, "Not responding", r.Message);
        }
    }

    /// <summary>Once per run: finds the model's real reasoning levels and remembers them for the Profile tab, which is used while stopped.</summary>
    async Task ReadEffortsAsync(string model, IReadOnlyList<string> reported, int session)
    {
        List<string> levels;
        try { levels = await _client!.DistinctEffortsAsync(model, reported, _pollCts!.Token); }
        catch (OperationCanceledException) { return; }
        if (session != _session) return;
        _efforts = levels; // the chat picks them up with the next poll
        if (_mock || _activeModelPath is not { } path) return; // the mock engine does not look at the model
        if (_store.Settings.ModelEfforts.TryGetValue(path, out var old) && old.SequenceEqual(levels)) return;
        _store.Settings.ModelEfforts[path] = levels;
        _store.SaveSettings();
        if (path.Equals(_editor.ModelPath, StringComparison.OrdinalIgnoreCase)) ShowProfileEfforts(path);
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
        foreach (var t in new[] { _tGpu, _tVram, _tCpu, _tRam, _tGen, _tPrefill }) { t.Set("N/A", ""); t.Spark.SetValues([]); }
        string idle = _server.IsRunning ? "Waiting for Basalt…" : "Basalt is not running";
        _actRequests.Text = idle; _actLast.Text = "—"; _actTotals.Text = "—";
        _compact?.CopyTiles(_tGpu, _tVram, _tRam, _tGen);
        UpdateMetrics();
        UpdateConnection();
    }

    void UpdateDashboard()
    {
        var s = _snap;
        if (s is null) return;
        static string Pct(double? v) => v is { } x ? $"{x:0}%" : "N/A";
        static string Gib(double? bytes) => bytes is { } b ? (b / (1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) : "N/A";
        static string Rate(double? v) => v is { } x ? $"{x:0.0} t/s" : "—";

        _tGpu.Set(Pct(s.GpuUtil), string.Join(" · ", new[] { s.GpuTemp is { } t ? $"{t:0} °C" : null, s.GpuPower is { } p ? $"{p:0} W" : null }.Where(x => x is not null)));
        _tGpu.Spark.SetValues(s.HistGpuUtil);
        _tVram.Set(s.VramUsed is null ? "N/A" : $"{Gib(s.VramUsed)} GiB", s.VramTotal is { } vt ? $"of {Gib(vt)} GiB" : "");
        _tVram.Spark.Max = s.VramTotal;
        _tVram.Spark.SetValues(s.HistVram);
        _tCpu.Set(Pct(s.Cpu), "System");
        _tCpu.Spark.SetValues((double?[])_cpuHist.Clone());
        _tRam.Set(s.RamUsed is null ? "N/A" : $"{Gib(s.RamUsed)} GiB", s.RamTotal is { } rt ? $"of {Gib(rt)} GiB" : "");
        _tRam.Spark.Max = s.RamTotal / (1L << 30);
        _tRam.Spark.SetValues((double?[])_ramHist.Clone());

        var last = s.LastRequest;
        double? lastDecode = J.Num(last, "decode_tok_s");
        double? lastPromptMs = J.Num(last, "prompt_ms"), lastPrompt = J.Num(last, "prompt_tokens");
        double? lastPrefill = lastPromptMs is > 0 && lastPrompt is { } lp ? lp / (lastPromptMs.Value / 1000) : null;
        _tGen.Set(s.State == EngineState.Busy && s.LiveTokS is not null ? Rate(s.LiveTokS) : "Idle", lastDecode is { } ld ? $"Last request {ld:0.0} t/s" : "No request yet");
        _tGen.Spark.SetValues(s.HistTokS);
        _tPrefill.Set(s.LiveState == "reading" && s.LivePrefill is not null ? Rate(s.LivePrefill) : "Idle", lastPrefill is { } lpf ? $"Last request {lpf:0} t/s" : "No request yet");
        _tPrefill.Spark.SetValues(s.HistPrefill);

        _actRequests.Text = $"{s.Active ?? 0:0} active · {s.Queued ?? 0:0} queued" +
                            (s.MaxContext is { } mc and > 0 ? $" · context {mc:N0} tokens" : "") +
                            (s.State == EngineState.Busy && s.PromptTokens is { } pt ? $" · prompt {pt:N0}, generated {s.Generated ?? 0:N0}" : "");
        _actLast.Text = last is null ? "No requests yet"
            : $"{J.Num(last, "prompt_tokens") ?? 0:N0} prompt → {J.Num(last, "output_tokens") ?? 0:N0} output tokens" +
              (J.Num(last, "ttft_s") is { } ttft ? $" · TTFT {ttft:0.00} s" : "") +
              (J.Str(last, "finish") is { } fin ? $" · {fin}" : "");
        _actTotals.Text = s.TotalRequests is null ? "N/A"
            : $"{s.TotalRequests:N0} request{(s.TotalRequests == 1 ? "" : "s")} · {s.TotalPrompt ?? 0:N0} prompt · {s.TotalWritten ?? 0:N0} generated tokens" +
              (s.TotalsSince is { } since ? $" · since {DateTimeOffset.FromUnixTimeSeconds((long)since).LocalDateTime:g}" : "");
        _compact?.CopyTiles(_tGpu, _tVram, _tRam, _tGen);
        UpdateMetrics();
        UpdateConnection();
    }

    // ───────────────────────────── State & header ─────────────────────────────

    void SetState(EngineState state, string text, string detail)
    {
        _state = state;
        _status.Set(state, text, detail);
        bool running = _server.IsRunning || state is EngineState.Starting or EngineState.Loading;
        _startStop.Text = running ? "Stop" : "Start";
        Ui.SetKind(_startStop, running ? ButtonKind.Danger : ButtonKind.Primary);
        _startStop.Enabled = !_lifecycleBusy && state != EngineState.Stopping;
        _restart.Visible = running; _restart.Enabled = state != EngineState.Stopping;
        bool multi = _snap is not null && J.At(_snap.Raw, "models") is System.Text.Json.Nodes.JsonArray { Count: > 1 };
        _loadUnload.Visible = state is EngineState.Ready or EngineState.Busy or EngineState.Unloaded;
        _loadUnload.Text = state == EngineState.Unloaded ? "Load model" : "Unload model";
        _loadUnload.Enabled = !multi;
        _tips.SetToolTip(_loadUnload, multi ? "Several models are configured: use the Basalt Console" : "Native model load/unload; Stop ends the server");
        _tray.Icon = Ui.AppIcon(state);
        var tip = $"Caldera · {text}";
        if (_snap?.VramUsed is { } vu && _snap.VramTotal is { } vt) tip += $" · VRAM {vu / (1L << 30):0.0}/{vt / (1L << 30):0.0} GiB";
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;
        _trayStop.Enabled = running;
        _compact?.SetStatus(state, text, detail);
        _chat.UpdateTarget(running ? _client : null, _snap?.ModelId, multi, state, _snap is null ? [] : _efforts);
        DesktopIntegration.KeepAwake(_server.IsRunning && _store.Settings.PreventSleep);
        UpdatePending();
    }

    void UpdateHeader()
    {
        var s = _store.Settings;
        _onboarding.Visible = string.IsNullOrEmpty(s.EnginePath);
        _engineLine.Text = string.IsNullOrEmpty(s.EnginePath) ? "No Basalt installation selected"
            : "Basalt" + (BasaltVersion is { } v ? " " + v : "") + (_mock ? " · mock engine" : "");
        _tips.SetToolTip(_engineLine, s.EnginePath);
        if (_state == EngineState.Stopped) SetState(EngineState.Stopped, "Stopped", _activeName ?? "");
        UpdateConnection();
    }

    void UpdatePending()
    {
        string? text = null;
        if (_activeSignature is not null && _server.IsRunning)
            text = _editor.Id != _activeProfileId ? $"⟳ Running \"{_activeName}\". Restart to launch \"{_editor.Name}\"."
                : _editor.Mode == ProfileMode.Gui && !ReadEditorQuiet() ? "Fix the highlighted fields before restarting."
                : Signature(_editor) != _activeSignature ? "⟳ Changes apply on restart." : null;
        _pending.Text = text ?? "";
        _pending.Visible = text is not null;
        // The editor is on its own tab, so the header button and the tab's dot say it everywhere else.
        _restart.Text = text is null ? "Restart" : "Restart to apply";
        Ui.SetKind(_restart, text is null ? ButtonKind.Secondary : ButtonKind.Primary);
        _nav.Mark(ProfileTab, text is not null ? "changes apply on restart" : IsDirty() ? "unsaved changes" : null);
    }

    bool ReadEditorQuiet() => _loadingEditor || ReadEditor(out _);

    void OpenConsole(string path)
    {
        if (!_server.IsRunning) { MessageBox.Show(this, "Start Basalt first; the console is served by Basalt itself.", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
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
        else { MessageBox.Show(this, "Select the Basalt executable in Settings first.", "Caldera"); return; }
        Ui.Copy(text);
    }

    void OpenSettings()
    {
        var oldLibrary = _store.Settings.LibraryRoot;
        using var f = new SettingsForm(_store, running: _server.IsRunning);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        if (_store.Settings.LibraryRoot != oldLibrary) RefreshModels();
        _ = ReadInstalledVersionAsync();
        DesktopIntegration.KeepAwake(_server.IsRunning && _store.Settings.PreventSleep);
        UpdateHeader();
    }

    // ───────────────────────────── Tray & closing ─────────────────────────────

    void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Caldera", null, (_, _) => ShowFromTray());
        menu.Items.Add("Compact Monitor", null, (_, _) => ToggleCompact());
        _trayStart = new ToolStripMenuItem("Start last saved profile", null, async (_, _) => await StartLastSavedAsync());
        _trayFavorites = new ToolStripMenuItem("Favorites");
        _trayStop = new ToolStripMenuItem("Stop Basalt", null, async (_, _) => await StopAsync()) { Enabled = false };
        menu.Items.AddRange([_trayStart, _trayFavorites, _trayStop, new ToolStripSeparator()]);
        menu.Items.Add("Open Basalt Console", null, (_, _) => OpenConsole("/"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Stop and Exit", null, async (_, _) => await ExitAsync());
        _tray = new NotifyIcon { Icon = Ui.AppIcon(EngineState.Stopped), Text = "Caldera", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    void RebuildTrayFavorites()
    {
        _trayFavorites.DropDownItems.Clear();
        foreach (var p in _store.Profiles.Where(p => p.Favorite).OrderBy(p => p.Name))
        {
            var id = p.Id;
            _trayFavorites.DropDownItems.Add(p.Name, null, async (_, _) => { if (_store.Profiles.FirstOrDefault(x => x.Id == id) is { } fp) await TrayLaunch(fp); });
        }
        _trayFavorites.Visible = _trayFavorites.DropDownItems.Count > 0;
    }

    /// <summary>Tray launches use saved values only; while running they go through the normal restart path.</summary>
    async Task TrayLaunch(Profile saved)
    {
        if (_server.IsRunning && !await StopAsync()) return;
        await StartAsync(saved.Clone(), fromEditor: false);
    }

    void ShowFromTray()
    {
        _startHidden = false;
        Show();
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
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
            if (!_trayHintShown) { _trayHintShown = true; _tray.ShowBalloonTip(3000, "Caldera is still running", "Use Stop and Exit in the tray menu to quit.", ToolTipIcon.Info); }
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
        _exiting = true;
        SaveWindow();
        if (_server.IsRunning && !await StopAsync())
        {
            _exiting = false;
            ShowFromTray();
            MessageBox.Show(this, "Basalt did not exit. See Logs; end it manually before exiting.", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _tray.Visible = false;
        Application.Exit();
    }
}
