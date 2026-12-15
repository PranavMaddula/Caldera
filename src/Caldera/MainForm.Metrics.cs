using System.Globalization;
using System.Text.Json.Nodes;

namespace Caldera;

/// <summary>Metrics view (secondary telemetry from the same snapshot), compact monitor, and preference export/import.</summary>
public sealed partial class MainForm
{
    readonly ListGrid _recent = new("Recent Requests", selectable: false, ("Time", 13), ("Endpoint", 12), ("Prompt", 10), ("Cached", 10), ("Output", 10), ("TTFT", 10), ("Speed", 12), ("Drafts Kept", 12), ("Finish", 11)) { Dock = DockStyle.Top };
    readonly FactsCard _fPerf = new("Performance"), _fHw = new("Hardware"), _fRequested = new("Requested Settings"), _fEngine = new("Active Engine Settings");
    readonly EmptyState _metricsEmpty = new();
    Control _metricsPage = null!;
    bool _metricsShown;
    string? _recentKey;
    CompactForm? _compact;
    ToolStripMenuItem _compactItem = null!;
    GuiSettings? _activeGui; // what the running launch asked for (GUI profiles only)

    Control BuildMetricsView()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window };
        var t = Ui.Grid(2, 50, 50);
        t.BackColor = Theme.Window;
        var req = new Card { Dock = DockStyle.Top, AutoSize = true };
        var rg = Ui.Grid(1, 100);
        rg.Controls.Add(Ui.Heading("Recent Requests"), 0, 0);
        rg.Controls.Add(_recent, 0, 1);
        req.Controls.Add(rg);
        t.Controls.Add(req, 0, 0);
        t.SetColumnSpan(req, 2);
        _fPerf.Margin = new Padding(0, 0, 12, 12);
        _fHw.Margin = new Padding(0, 0, 0, 12);
        _fRequested.Margin = new Padding(0, 0, 12, 0);
        _fEngine.Margin = Padding.Empty;
        t.Controls.Add(_fPerf, 0, 1);
        t.Controls.Add(_fHw, 1, 1);
        t.Controls.Add(_fRequested, 0, 2); // side by side and in the same order, to compare
        t.Controls.Add(_fEngine, 1, 2);
        _metricsPage = t;
        t.Visible = false;
        _metricsEmpty.Set("No Metrics Yet", "Start Basalt to see its requests, performance, hardware and active settings.");
        host.Controls.Add(t);
        host.Controls.Add(_metricsEmpty);
        return host;
    }

    static string? Fmt(double? v, string format, double scale = 1) => v is { } x ? string.Format(CultureInfo.CurrentCulture, format, x / scale) : null;
    static string FmtOrNA(double? v, string format, double scale = 1) => Fmt(v, format, scale) ?? "N/A";

    static string? DraftsKept(JsonNode? r) =>
        J.Num(r, "drafts_offered") is { } o and > 0 && J.Num(r, "drafts_accepted") is { } a ? $"{a / o * 100:0}%" : null;

    void UpdateMetrics(bool showing = false)
    {
        if (showing || (_views.Length > 0 && _metricsView.Visible)) Ui.Batch(_metricsView, FillMetrics);
    }

    /// <summary>Shows only what the snapshot reports; a missing figure is N/A or its row is left out.</summary>
    void FillMetrics()
    {
        if (_metricsShown != _server.IsRunning)
        {
            _metricsShown = !_metricsShown;
            _metricsEmpty.Visible = !_metricsShown;
            _metricsPage.Visible = _metricsShown;
        }
        var raw = _snap?.Raw;
        const double GiB = 1L << 30;
        UpdateRecentRequests(raw);

        var last = _snap?.LastRequest;
        double? experts = J.Num(raw, "engine", "expert_total"), held = J.Num(raw, "engine", "expert_slots");
        bool moe = experts is > 0;
        _fPerf.Set("Best Generation", FmtOrNA(J.Num(raw, "best", "decode", "tok_s"), "{0:0.0} t/s"));
        _fPerf.Set("Best Prefill", FmtOrNA(J.Num(raw, "best", "prefill", "tok_s"), "{0:N0} t/s"));
        _fPerf.Set("Last: Drafts Kept", last is null ? null : DraftsKept(last) ?? "N/A");
        _fPerf.Set("Last: Draft Window", last is null ? null : FmtOrNA(J.Num(last, "draft_len"), "{0:0.0} tokens"));
        _fPerf.Set("Last: Prompt Reused", last is null ? null : J.Num(last, "prompt_tokens") is { } pt and > 0 && J.Num(last, "reused") is { } ru ? $"{ru / pt * 100:0}%" : "N/A");
        _fPerf.Set("Last: Experts Hit", moe && last is not null ? FmtOrNA(J.Num(last, "hit_rate"), "{0:0.0}% of lookups in VRAM", 0.01) : null);
        _fPerf.Set("Experts in VRAM", moe && held is { } h ? $"{h:N0} of {experts:N0}" : null);
        _fPerf.Set("SSD Spill", raw is null ? null : J.At(raw, "engine", "spill") is JsonObject sp ? $"⚠ {Fmt(J.Num(sp, "bytes"), "{0:0.0} GiB", GiB) ?? "Some weights"} on the SSD (slower)" : "None");
        _fPerf.Set("Conversation Cache", J.Num(raw, "conversation", "parked") is { } parked ? $"{parked:N0} parked · {FmtOrNA(J.Num(raw, "conversation", "bytes"), "{0:0.0} GiB", GiB)}" : null);
        _fPerf.Set("Loading", J.Num(raw, "live", "load", "percent") is { } lp ? $"{lp:0}%{Fmt(J.Num(raw, "live", "load", "gib"), " · {0:0.0} GiB placed")}" : null);

        var g = J.At(raw, "hardware", "gpus", 0);
        _fHw.Set("GPU", _snap?.GpuName ?? "N/A");
        _fHw.Set("Driver", _snap?.Driver is { } dv ? dv + (J.Str(raw, "hardware_static", "cuda") is { } cu ? $" · CUDA {cu}" : "") : "N/A");
        _fHw.Set("GPU Power", Fmt(J.Num(g, "power"), "{0:0} W") is { } pw ? pw + Fmt(J.Num(g, "power_limit"), " of {0:0} W") : "N/A");
        _fHw.Set("Clocks", Fmt(J.Num(g, "sm_clock"), "{0:N0} MHz core") is { } ck ? ck + Fmt(J.Num(g, "mem_clock"), " · {0:N0} MHz memory") : "N/A");
        _fHw.Set("Throttling", J.Str(g, "throttle") is { } th ? th.Length > 0 ? th : "None" : "N/A");
        _fHw.Set("PCIe Link", J.Num(g, "pcie_gen") is { } pg ? $"Gen {pg:0}{Fmt(J.Num(g, "pcie_gen_max"), " (max {0:0})")}{Fmt(J.Num(g, "pcie_width"), " · x{0:0}")}" : "N/A");
        _fHw.Set("PCIe Traffic", J.Num(g, "pcie_rx_mb") is { } rx ? $"{rx:N0} MB/s in · {FmtOrNA(J.Num(g, "pcie_tx_mb"), "{0:N0} MB/s")} out" : "N/A");
        _fHw.Set("Available VRAM", _snap is { VramTotal: { } vt, VramUsed: { } vu } ? $"{(vt - vu) / GiB:0.0} GiB" : "N/A");
        _fHw.Set("Available RAM", _snap is { RamTotal: { } rt, RamUsed: { } rused } ? $"{(rt - rused) / GiB:0.0} GiB" : "N/A");
        _fHw.Set("Disk Reads", FmtOrNA(J.Num(raw, "hardware", "disk_read_mb"), "{0:0.0} MB/s"));

        // What the engine says it uses, kept apart from what the launch asked for
        var e = J.At(raw, "engine");
        _fEngine.Set("Context", Fmt(_snap?.MaxContext is > 0 ? _snap.MaxContext : null, "{0:N0} tokens") ?? "N/A");
        _fEngine.Set("KV Cache", J.Str(e, "kv") ?? "N/A");
        _fEngine.Set("Speculative", FmtOrNA(J.Num(e, "spec"), "{0:0}"));
        _fEngine.Set("Parallel Requests", FmtOrNA(J.Num(raw, "live", "slots", "total"), "{0:0}"));
        _fEngine.Set("Weights", J.Str(e, "quant") is { } q ? q + Fmt(J.Num(e, "gpu_weight_bytes"), " · {0:0.0} GiB in VRAM", GiB) : "N/A");
        _fEngine.Set("Input", J.At(raw, "models", 0, "architecture", "input_modalities") is JsonArray mods ? string.Join(", ", mods.Select(m => m?.ToString())) : "N/A");
        _fEngine.Set("Reasoning", _snap is null || _efforts.Count == 0 ? null : _efforts is ["none"] ? "On or off" : string.Join(", ", _efforts.Select(Snapshot.EffortLabel)));
        _fEngine.Set("Version", BasaltVersion is { } ver ? ver + (J.Str(e, "commit") is { } commit ? $" ({commit})" : "") : "N/A");

        var a = _server.IsRunning ? _server.Active : null;
        var gui = a is null ? null : _activeGui;
        void Asked(string name, Func<GuiSettings, string?> value) => _fRequested.Set(name, gui is null ? null : value(gui) ?? "Default");
        _fRequested.Set("Config File", a is not null && gui is null ? Path.GetFileName(a.ConfigPath) : null);
        Asked("Context", g => Fmt(g.MaxContext, "{0:N0} tokens"));
        Asked("KV Cache", g => g.Kv);
        Asked("Speculative", g => g.Spec?.ToString());
        Asked("Parallel Requests", g => g.MaxRunning?.ToString());
        Asked("Idle Unload", g => g.IdleUnloadSeconds is { } iu ? $"After {iu / 60} min" : "Never");
        Asked("Model Loads", g => g.Lazy ? "On the first request" : "At start");
        Asked("RAM Reserve", g => Fmt(g.RamReserveMib, "{0:N0} MiB"));
        Asked("VRAM Reserve", g => Fmt(g.VramReserveMib, "{0:N0} MiB"));
        Asked("Usage Totals", g => g.PersistTotals ? "Kept across restarts" : "This run only");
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
        _recent.EmptyText = "None yet";
        _recent.Height = _recent.RowHeight * (Math.Max(rows.Count, 1) + 1); // all rows fit; the page scrolls
        _recent.Invalidate();
    }

    // ───────────────────────────── Compact monitor ─────────────────────────────

    void ToggleCompact()
    {
        if (_compact is not null) { _compact.Close(); return; }
        _compact = new CompactForm(_store);
        _compact.FormClosed += (_, _) => { _compact = null; _compactItem.Checked = false; };
        _compactItem.Checked = true;
        _compact.CopyStatus(_status);
        _compact.CopyTiles(_tGpu, _tVram, _tRam, _tGen);
        _compact.Show();
        PollNow();
    }

    // ───────────────────────────── Preferences ─────────────────────────────

    void ExportPreferences()
    {
        using var d = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "caldera-preferences.json", Title = "Export Preferences and Profiles" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { AppStore.WriteAtomic(d.FileName, _store.ExportBackup()); Ui.Notice?.Invoke("Exported " + Path.GetFileName(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui.Tell(this, "Preferences Not Exported", e.Message); }
    }

    void ImportPreferences()
    {
        if (_server.IsRunning) { Ui.Tell(this, "Import Preferences", "Stop Basalt before importing preferences."); return; }
        using var d = new OpenFileDialog { Filter = "JSON (*.json)|*.json", Title = "Import Preferences and Profiles" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (Ui.Ask(this, "Import Preferences", "Replace all current profiles and preferences with this file?\n\nThe API key and the Basalt installation settings on this PC stay as they are.", 1, "Replace", "Cancel") != 0) return;
        try { _store.ImportBackup(File.ReadAllText(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Ui.Tell(this, "Nothing Was Imported", e.Message);
            return;
        }
        _editor = new Profile { Id = "" };
        ReloadProfiles(_store.Settings.LastProfileId);
        RefreshModels();
        UpdateHeader();
        Ui.Notice?.Invoke("Imported profiles and preferences");
    }

    /// <summary>Tray command and "Start Basalt when Caldera opens": the last selected profile, with its saved values.</summary>
    async Task StartLastSavedAsync()
    {
        if (LastSaved() is { } p) await TrayLaunch(p);
    }

    Profile? LastSaved() => _store.Profiles.FirstOrDefault(x => x.Id == _store.Settings.LastProfileId) ?? _store.Profiles.FirstOrDefault();
}
