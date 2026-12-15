using System.Globalization;
using System.Text.Json.Nodes;

namespace Caldera;

/// <summary>Metrics view (secondary telemetry from the same snapshot), compact monitor, and preference export/import.</summary>
public sealed partial class MainForm
{
    readonly ListGrid _recent = new("Recent requests", selectable: false, ("Time", 13), ("Endpoint", 12), ("Prompt", 10), ("Cached", 10), ("Output", 10), ("TTFT", 10), ("Speed", 12), ("Drafts kept", 12), ("Finish", 11)) { Dock = DockStyle.Top };
    readonly FactsCard _fPerf = new("Performance"), _fHw = new("Hardware"), _fEngine = new("Active engine settings"), _fRequested = new("Requested configuration");
    string? _recentKey;
    CompactForm? _compact;
    ToolStripMenuItem _compactItem = null!;
    GuiSettings? _activeGui; // what the running launch asked for (GUI profiles only)

    Control BuildMetricsView()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window };
        var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Theme.Window, Padding = new Padding(0, 0, 4, 0) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var req = new Card { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(18, 14, 18, 10) };
        var rg = Ui.Grid(1, 100);
        var head = Ui.Label("Recent requests", Theme.Section);
        head.Margin = new Padding(0, 0, 0, 8);
        rg.Controls.Add(head, 0, 0);
        rg.Controls.Add(_recent, 0, 1);
        req.Controls.Add(rg);
        t.Controls.Add(req, 0, 0);
        t.SetColumnSpan(req, 2);

        static Control Column(int right, params Control[] cards)
        {
            var c = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Window, Margin = new Padding(0, 0, right, 0) };
            c.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            c.Controls.AddRange(cards);
            return c;
        }
        t.Controls.Add(Column(12, _fPerf, _fRequested), 0, 1);
        t.Controls.Add(Column(0, _fHw, _fEngine), 1, 1);
        host.Controls.Add(t);
        return host;
    }

    static string? Fmt(double? v, string format, double scale = 1) => v is { } x ? string.Format(CultureInfo.CurrentCulture, format, x / scale) : null;
    static string FmtOrNA(double? v, string format, double scale = 1) => Fmt(v, format, scale) ?? "N/A";

    static string? DraftsKept(JsonNode? r) =>
        J.Num(r, "drafts_offered") is { } o and > 0 && J.Num(r, "drafts_accepted") is { } a ? $"{a / o * 100:0}%" : null;

    /// <summary>Shows only what the snapshot reports; a missing figure is N/A or its row is left out.</summary>
    void UpdateMetrics(bool showing = false)
    {
        if (!showing && _metricsView is not { Visible: true }) return;
        var raw = _snap?.Raw;
        const double GiB = 1L << 30;
        UpdateRecentRequests(raw);

        var last = _snap?.LastRequest;
        double? experts = J.Num(raw, "engine", "expert_total"), held = J.Num(raw, "engine", "expert_slots");
        bool moe = experts is > 0;
        _fPerf.Set("Best generation", FmtOrNA(J.Num(raw, "best", "decode", "tok_s"), "{0:0.0} t/s"));
        _fPerf.Set("Best prefill", FmtOrNA(J.Num(raw, "best", "prefill", "tok_s"), "{0:N0} t/s"));
        _fPerf.Set("Last: drafts kept", DraftsKept(last) ?? "N/A");
        _fPerf.Set("Last: draft window", FmtOrNA(J.Num(last, "draft_len"), "{0:0.0} tokens"));
        _fPerf.Set("Last: prompt reused", J.Num(last, "prompt_tokens") is { } pt and > 0 && J.Num(last, "reused") is { } ru ? $"{ru / pt * 100:0}%" : "N/A");
        _fPerf.Set("Last: experts hit", moe ? FmtOrNA(J.Num(last, "hit_rate"), "{0:0.0}% of lookups in VRAM", 0.01) : null);
        _fPerf.Set("Experts in VRAM", moe && held is { } h ? $"{h:N0} of {experts:N0}" : null);
        _fPerf.Set("SSD spill", raw is null ? null : J.At(raw, "engine", "spill") is JsonObject sp ? $"⚠ {Fmt(J.Num(sp, "bytes"), "{0:0.0} GiB", GiB) ?? "Some weights"} on the SSD (slower)" : "None");
        _fPerf.Set("Conversation cache", J.Num(raw, "conversation", "parked") is { } parked ? $"{parked:N0} parked · {FmtOrNA(J.Num(raw, "conversation", "bytes"), "{0:0.0} GiB", GiB)}" : null);
        _fPerf.Set("Loading", J.Num(raw, "live", "load", "percent") is { } lp ? $"{lp:0}%{Fmt(J.Num(raw, "live", "load", "gib"), " · {0:0.0} GiB placed")}" : null);

        var g = J.At(raw, "hardware", "gpus", 0);
        _fHw.Set("GPU", _snap?.GpuName ?? "N/A");
        _fHw.Set("Driver", _snap?.Driver is { } dv ? dv + (J.Str(raw, "hardware_static", "cuda") is { } cu ? $" · CUDA {cu}" : "") : "N/A");
        _fHw.Set("GPU power", Fmt(J.Num(g, "power"), "{0:0} W") is { } pw ? pw + Fmt(J.Num(g, "power_limit"), " of {0:0} W") : "N/A");
        _fHw.Set("Clocks", Fmt(J.Num(g, "sm_clock"), "{0:N0} MHz core") is { } ck ? ck + Fmt(J.Num(g, "mem_clock"), " · {0:N0} MHz memory") : "N/A");
        _fHw.Set("Throttling", J.Str(g, "throttle") is { } th ? th.Length > 0 ? th : "None" : "N/A");
        _fHw.Set("PCIe link", J.Num(g, "pcie_gen") is { } pg ? $"Gen {pg:0}{Fmt(J.Num(g, "pcie_gen_max"), " (max {0:0})")}{Fmt(J.Num(g, "pcie_width"), " · x{0:0}")}" : "N/A");
        _fHw.Set("PCIe traffic", J.Num(g, "pcie_rx_mb") is { } rx ? $"{rx:N0} MB/s in · {FmtOrNA(J.Num(g, "pcie_tx_mb"), "{0:N0} MB/s")} out" : "N/A");
        _fHw.Set("Available VRAM", _snap is { VramTotal: { } vt, VramUsed: { } vu } ? $"{(vt - vu) / GiB:0.0} GiB" : "N/A");
        _fHw.Set("Available RAM", _snap is { RamTotal: { } rt, RamUsed: { } rused } ? $"{(rt - rused) / GiB:0.0} GiB" : "N/A");
        _fHw.Set("Disk reads", FmtOrNA(J.Num(raw, "hardware", "disk_read_mb"), "{0:0.0} MB/s"));

        // What the engine says it uses, kept apart from what the launch asked for
        var e = J.At(raw, "engine");
        _fEngine.Set("Version", BasaltVersion is { } ver ? ver + (J.Str(e, "commit") is { } commit ? $" ({commit})" : "") : "N/A");
        _fEngine.Set("Context", Fmt(_snap?.MaxContext is > 0 ? _snap.MaxContext : null, "{0:N0} tokens") ?? "N/A");
        _fEngine.Set("KV cache", J.Str(e, "kv") ?? "N/A");
        _fEngine.Set("Weights", J.Str(e, "quant") is { } q ? q + Fmt(J.Num(e, "gpu_weight_bytes"), " · {0:0.0} GiB in VRAM", GiB) : "N/A");
        _fEngine.Set("Speculative", FmtOrNA(J.Num(e, "spec"), "{0:0}"));
        _fEngine.Set("Parallel requests", FmtOrNA(J.Num(raw, "live", "slots", "total"), "{0:0}"));
        _fEngine.Set("Input", J.At(raw, "models", 0, "architecture", "input_modalities") is JsonArray mods ? string.Join(", ", mods.Select(m => m?.ToString())) : "N/A");
        _fEngine.Set("Reasoning", _snap is null || _efforts.Count == 0 ? null : _efforts is ["none"] ? "On or off" : string.Join(", ", _efforts.Select(Snapshot.EffortLabel)));

        var a = _server.IsRunning ? _server.Active : null;
        var gui = a is null ? null : _activeGui;
        static string D(object? v) => v?.ToString() ?? "Default";
        _fRequested.Set("Profile", a is null ? "Not running" : _activeName);
        _fRequested.Set("Config file", a is not null && gui is null ? Path.GetFileName(a.ConfigPath) : null);
        _fRequested.Set("Context", gui is null ? null : D(gui.MaxContext));
        _fRequested.Set("KV cache", gui is null ? null : D(gui.Kv));
        _fRequested.Set("Speculative", gui is null ? null : D(gui.Spec));
        _fRequested.Set("RAM reserve", gui is null ? null : gui.RamReserveMib is { } rr ? $"{rr:N0} MiB" : "Default");
        _fRequested.Set("VRAM reserve", gui is null ? null : gui.VramReserveMib is { } vr ? $"{vr:N0} MiB" : "Default");
        _fRequested.Set("Idle unload", gui is null ? null : gui.IdleUnloadSeconds is { } iu ? $"After {iu / 60} min" : "Off");
        _fRequested.Set("Model load", gui is null ? null : gui.Lazy ? "On first request" : "At start");
        _fRequested.Set("Usage totals", gui is null ? null : gui.PersistTotals ? "Kept across restarts" : "This run only");
    }

    void UpdateRecentRequests(JsonNode? raw)
    {
        var rows = (J.At(raw, "requests") as JsonArray)?.OrderByDescending(r => J.Num(r, "time") ?? 0).Take(10).ToList() ?? [];
        var key = _server.IsRunning + string.Join(",", rows.Select(r => J.Str(r, "id")));
        if (key == _recentKey) return;
        _recentKey = key;
        _recent.Rows.Clear();
        foreach (var r in rows)
            _recent.AddRow(null,
                J.Num(r, "time") is { } at ? DateTimeOffset.FromUnixTimeMilliseconds((long)(at * 1000)).LocalDateTime.ToString("T") : "N/A",
                (J.Str(r, "path") ?? "N/A").Replace("/v1/", "").Replace("chat/completions", "chat"),
                FmtOrNA(J.Num(r, "prompt_tokens"), "{0:N0}"), FmtOrNA(J.Num(r, "reused"), "{0:N0}"), FmtOrNA(J.Num(r, "output_tokens"), "{0:N0}"),
                FmtOrNA(J.Num(r, "ttft_s"), "{0:0.00} s"), FmtOrNA(J.Num(r, "decode_tok_s"), "{0:0.0} t/s"),
                DraftsKept(r) ?? "N/A", J.Str(r, "finish") ?? "N/A");
        _recent.EmptyText = _server.IsRunning ? "No requests yet" : "Basalt is not running";
        _recent.Height = ListGrid.RowHeight * (Math.Max(rows.Count, 1) + 1); // all rows fit; the page scrolls
        _recent.Invalidate();
    }

    // ───────────────────────────── Compact monitor ─────────────────────────────

    void ToggleCompact()
    {
        if (_compact is not null) { _compact.Close(); return; }
        _compact = new CompactForm(_store);
        _compact.FormClosed += (_, _) => { _compact = null; _compactItem.Checked = false; };
        _compactItem.Checked = true;
        _compact.SetStatus(_state, _status.Text, _status.AccessibleDescription ?? "");
        _compact.CopyTiles(_tGpu, _tVram, _tRam, _tGen);
        _compact.Show();
    }

    // ───────────────────────────── Preferences ─────────────────────────────

    void ExportPreferences()
    {
        using var d = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "caldera-preferences.json", Title = "Export preferences and profiles" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { AppStore.WriteAtomic(d.FileName, _store.ExportBackup()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, e.Message, "Export preferences", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void ImportPreferences()
    {
        if (_server.IsRunning) { MessageBox.Show(this, "Stop Basalt before importing preferences.", "Import preferences", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        using var d = new OpenFileDialog { Filter = "JSON (*.json)|*.json", Title = "Import preferences and profiles" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show(this, "Replace all current profiles and preferences with this file?\n\nThe API key and the Basalt installation settings on this PC stay as they are.", "Import preferences",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        try { _store.ImportBackup(File.ReadAllText(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, $"Nothing was imported.\n\n{e.Message}", "Import preferences", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _editor = new Profile { Id = "" };
        ReloadProfiles(_store.Settings.LastProfileId);
        RefreshModels();
        UpdateHeader();
    }

    /// <summary>Tray command and "Start Basalt when Caldera opens": the last selected profile, with its saved values.</summary>
    async Task StartLastSavedAsync()
    {
        if ((_store.Profiles.FirstOrDefault(x => x.Id == _store.Settings.LastProfileId) ?? _store.Profiles.FirstOrDefault()) is { } p) await TrayLaunch(p);
    }
}
