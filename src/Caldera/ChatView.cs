using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Caldera;

/// <summary>One temporary plain-text conversation with the running model, through Basalt's OpenAI-compatible API.</summary>
public sealed class ChatView : Card
{
    const int MaxChars = 400_000; // transcript bound; the oldest turns go first

    IReadOnlyList<string> _efforts = [];
    string? _defaultEffort;

    sealed record Turn(string Role, string Content, string? Reasoning = null, string? Stats = null);

    readonly List<Turn> _turns = [];
    BasaltClient? _client;
    string? _model;
    bool _ready, _loaded;
    CancellationTokenSource? _cts; // non-null while a request is in flight

    readonly OutputBox _log = new("Conversation");
    readonly EmptyState _empty = new();
    readonly TextBox _input = new() { Multiline = true, Dock = DockStyle.Fill, Height = 20, AcceptsReturn = true, PlaceholderText = "Message", AccessibleName = "Message" };
    readonly FieldBox _inputBox;
    readonly FlatButton _send = Ui.Primary("Send");
    readonly FlatButton _regen = Ui.Secondary("Regenerate"), _copy = Ui.Secondary("Copy ▾"), _save = Ui.Secondary("Save…"), _clear = Ui.Secondary("Clear");
    readonly FlatButton _count;
    const string KeyHint = "Enter sends, Shift+Enter starts a new line";
    readonly Label _info = Ui.Label(KeyHint, Theme.Small, Theme.SubtleText);
    readonly TextBox _system = new() { Multiline = true, Dock = DockStyle.Fill, Height = 54, PlaceholderText = "Optional instructions for the model", AccessibleName = "System Prompt" };
    readonly DropDown _effort = new() { Width = 150, Margin = Padding.Empty, AccessibleName = "Chat Reasoning Effort" };
    readonly TextBox _temp = new() { PlaceholderText = "default", AccessibleName = "Temperature" };
    readonly TextBox _max = new() { PlaceholderText = "default", AccessibleName = "Maximum Output Tokens" };

    readonly ToolTip _tips;

    public ChatView(ToolTip tips)
    {
        _tips = tips;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Theme.Card };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) t.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        var options = Ui.Grid(2, 0, 100);
        options.Visible = false;
        options.Margin = new Padding(0, 0, 0, 10);
        var toggle = Ui.Secondary("Options ▾");
        toggle.Margin = Padding.Empty;
        toggle.Click += (_, _) => { options.Visible = !options.Visible; toggle.Text = options.Visible ? "Options ▴" : "Options ▾"; };

        var head = Ui.Grid(2, 100);
        head.Margin = new Padding(0, 0, 0, 10);
        var title = Ui.Label("Chat", Theme.Section);
        title.Anchor = AnchorStyles.Left;
        head.Controls.Add(title, 0, 0);
        head.Controls.Add(Ui.Row(_regen, _copy, _save, _clear, toggle), 1, 0);
        t.Controls.Add(head, 0, 0);

        options.Controls.Add(Ui.BesideField(Ui.FieldLabel("System Prompt"), 0), 0, 0);
        options.Controls.Add(Ui.Framed(_system), 1, 0);
        _effort.SetOptions(Snapshot.EffortOptions([])); // the model's own levels are added once Basalt reports them
        _effort.SelectedIndex = 0;
        _effort.Enabled = false;
        options.Controls.Add(Ui.BesideField(Ui.FieldLabel("Reasoning Effort"), 8), 0, 1);
        var tuning = Ui.Row(_effort, Spaced("Temperature"), Ui.Framed(_temp, 80), Spaced("Max Output Tokens"), Ui.Framed(_max, 80));
        tuning.Margin = new Padding(0, 8, 0, 0);
        options.Controls.Add(tuning, 1, 1);
        t.Controls.Add(options, 0, 1);

        var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        body.Controls.Add(_log);
        body.Controls.Add(_empty);
        _empty.BringToFront();
        t.Controls.Add(body, 0, 2);

        var entry = Ui.Grid(2, 100);
        entry.Margin = new Padding(0, 10, 0, 6);
        _inputBox = Ui.Framed(_input);
        _inputBox.Padding = new Padding(10, 9, 4, 7);
        _inputBox.Height = 36;
        entry.Controls.Add(_inputBox, 0, 0);
        _send.Margin = new Padding(8, 0, 0, 0);
        _send.MinimumSize = new Size(88, 36);
        _send.Anchor = AnchorStyles.Bottom;
        entry.Controls.Add(_send, 1, 0);
        t.Controls.Add(entry, 0, 3);
        _count = Ui.Link("Count Tokens", async () => await CountTokensAsync());
        _count.Margin = new Padding(0, 0, 16, 0);
        tips.SetToolTip(_count, "Counts the message with Basalt's tokenizer, as plain text without the chat template");
        _info.Margin = new Padding(0, 3, 0, 0);
        t.Controls.Add(Ui.Row(_count, _info), 0, 4);
        Controls.Add(t);

        // These buttons turn off or disappear when used, so the keyboard goes back to the message box.
        _send.Click += async (_, _) => { _input.Focus(); if (_cts is not null) _cts.Cancel(); else await SendAsync(); };
        _regen.Click += async (_, _) => { _input.Focus(); await RegenerateAsync(); };
        _clear.Click += (_, _) => { _input.Focus(); Reset(); };
        _save.Click += (_, _) => Save();
        var menu = Ui.Menu();
        menu.Items.Add("Last Response", null, (_, _) => { if (_turns.LastOrDefault(x => x.Role == "assistant") is { Content.Length: > 0 } a) Ui.Copy(a.Content, "the last response"); });
        menu.Items.Add("Whole Conversation", null, (_, _) => Ui.Copy(Transcript(), "the conversation"));
        _copy.Click += (_, _) => Ui.DropMenu(menu, _copy);
        _input.TextChanged += (_, _) => { FitInput(); UpdateButtons(); };
        _input.SizeChanged += (_, _) => FitInput();
        _input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || e.Shift) return;
            e.SuppressKeyPress = true;
            if (_cts is null && _send.Enabled) await SendAsync();
        };
        VisibleChanged += (_, _) => { if (Visible && _ready) _input.Focus(); };
        UpdateButtons();

        static Label Spaced(string text) { var l = Ui.FieldLabel(text); l.Margin = new Padding(20, 6, 8, 6); l.Anchor = AnchorStyles.Top; return l; }
    }

    /// <summary>The message box grows with its text up to eight lines, then scrolls.</summary>
    void FitInput()
    {
        int line = Theme.Body.Height, lines = _input.TextLength == 0 ? 1 : _input.GetLineFromCharIndex(_input.TextLength) + 1;
        int height = Math.Clamp(lines, 1, 8) * line + _inputBox.Padding.Vertical + 2;
        if (_inputBox.MinimumSize.Height != height) { _inputBox.MinimumSize = new Size(0, height); _inputBox.Height = height; }
        var bars = lines > 8 ? ScrollBars.Vertical : ScrollBars.None;
        if (_input.ScrollBars != bars) _input.ScrollBars = bars;
    }

    /// <summary>Follows the running server. Only one registered model is supported; several are left to the console.</summary>
    public void UpdateTarget(BasaltClient? client, string? model, bool severalModels, EngineState state, IReadOnlyList<string> efforts, string? defaultEffort)
    {
        ShowEfforts(efforts, defaultEffort);
        _client = client;
        _model = severalModels ? null : model;
        _loaded = state is EngineState.Ready or EngineState.Busy;
        _ready = client is not null && _model is not null && (_loaded || state == EngineState.Unloaded);
        var (title, detail) = severalModels ? ("Several Models Are Configured", "Use the Basalt Console to choose one and chat.")
            : client is null ? ("Basalt Is Not Running", "Start it to chat with the model.")
            : !_ready ? ("Getting Ready", "You can chat as soon as the model has loaded.")
            : state == EngineState.Unloaded ? ("The Model Is Unloaded", "Sending a message loads it first.")
            : ($"Chat With {Snapshot.ShortName(_model)}", "Conversations are temporary unless you save them.");
        _empty.Set(title, detail);
        UpdateButtons();
    }

    /// <summary>Offers exactly what the running model supports; the selection stays if the model still has it.</summary>
    void ShowEfforts(IReadOnlyList<string> efforts, string? normal)
    {
        _effort.Enabled = efforts.Count > 0;
        if (efforts.Count == 0 || efforts.SequenceEqual(_efforts) && normal == _defaultEffort) return;
        _efforts = efforts;
        _defaultEffort = normal;
        var selected = _effort.Value;
        _effort.SetOptions(Snapshot.EffortOptions(efforts, normal));
        _effort.Select(selected is not null && efforts.Contains(selected) ? selected : null);
        _tips.SetToolTip(_effort, efforts is ["none"] ? "This model has no effort levels; reasoning can only be turned off." : "The levels this model supports, as reported by Basalt.");
    }

    /// <summary>Cancels any request and empties the conversation (Clear, or a new launch).</summary>
    public void Reset()
    {
        _cts?.Cancel();
        _cts = null; // the running request sees it was replaced and discards its result
        _turns.Clear();
        _log.Clear();
        Info(KeyHint);
        UpdateButtons();
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>Stops a running answer. False when there is none, or when the key is for the open list of levels.</summary>
    public bool StopByKey()
    {
        if (_cts is null || _effort.DroppedDown) return false;
        _cts.Cancel();
        return true;
    }

    bool? _anyShown;

    void UpdateButtons()
    {
        bool busy = _cts is not null;
        _send.Text = busy ? "Stop" : "Send";
        Ui.SetKind(_send, busy ? ButtonKind.Secondary : ButtonKind.Primary);
        _send.Enabled = busy || (_ready && _input.Text.Trim().Length > 0);
        _regen.Enabled = !busy && _ready && _turns.Count > 0;
        _input.Enabled = _ready || busy;
        _count.Enabled = _ready && _loaded && _input.TextLength > 0;
        // Buttons that act on a conversation appear with it.
        bool any = _turns.Count > 0 || busy;
        if (any == _anyShown) return;
        _anyShown = any;
        _empty.Visible = !any;
        foreach (var b in new[] { _regen, _copy, _save, _clear }) b.Visible = any;
    }

    void Info(string text, bool bad = false) { _info.ForeColor = bad ? Theme.Bad : Theme.SubtleText; _info.Text = text; }

    async Task SendAsync()
    {
        var text = _input.Text.Trim();
        if (!_ready || text.Length == 0 || !ReadOptions(out var temperature, out var maxTokens)) return;
        _turns.Add(new Turn("user", text));
        _input.Clear();
        if (Trim()) Render();
        else { AppendTurn(_turns[^1]); _log.ScrollToEnd(); } // follow the new answer, wherever the reader was
        await RequestAsync(temperature, maxTokens);
    }

    async Task RegenerateAsync()
    {
        if (!_ready || _cts is not null || !ReadOptions(out var temperature, out var maxTokens)) return;
        if (_turns[^1].Role == "assistant") _turns.RemoveAt(_turns.Count - 1);
        Render();
        await RequestAsync(temperature, maxTokens);
    }

    /// <summary>Drops the oldest turns of a very long conversation. What is left starts with the user, as chat templates expect.</summary>
    bool Trim()
    {
        int before = _turns.Count, size = _turns.Sum(Size), drop = 0;
        while (size > MaxChars && drop < before - 1) size -= Size(_turns[drop++]);
        while (drop > 0 && drop < before - 1 && _turns[drop].Role != "user") drop++;
        _turns.RemoveRange(0, drop);
        return drop > 0;

        static int Size(Turn x) => x.Content.Length + (x.Reasoning?.Length ?? 0);
    }

    bool ReadOptions(out double? temperature, out int? maxTokens)
    {
        temperature = null; maxTokens = null;
        string ts = _temp.Text.Trim(), ms = _max.Text.Trim();
        if (ts.Length > 0)
        {
            if (!double.TryParse(ts, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d)) { Info("Temperature must be a number, such as 0.7.", bad: true); return false; }
            temperature = d;
        }
        if (ms.Length > 0)
        {
            if (!int.TryParse(ms, out var i)) { Info("Max output tokens must be a whole number.", bad: true); return false; }
            maxTokens = i;
        }
        return true;
    }

    async Task RequestAsync(double? temperature, int? maxTokens)
    {
        var messages = new JsonArray();
        if (_system.Text.Trim() is { Length: > 0 } sys) messages.Add(new JsonObject { ["role"] = "system", ["content"] = sys });
        foreach (var x in _turns) messages.Add(new JsonObject { ["role"] = x.Role, ["content"] = x.Content });
        var body = new JsonObject { ["model"] = _model, ["messages"] = messages, ["stream"] = true, ["stream_options"] = new JsonObject { ["include_usage"] = true } };
        if (temperature is { } tv) body["temperature"] = tv;
        if (maxTokens is { } mv) body["max_tokens"] = mv;
        if (_effort.Enabled && _effort.Value is { } effort) // off: this model has no levels, or they are not known yet
            body["reasoning_effort"] = effort;

        var cts = _cts = new CancellationTokenSource();
        Info(_loaded ? "Waiting for the first token…" : "Loading the model…");
        UpdateButtons();
        AppendHeading("assistant");

        StringBuilder content = new(), reasoning = new(), pending = new();
        JsonNode? usage = null, timings = null;
        string? finish = null, error = null;
        bool? inReasoning = null; // null until the first piece arrives
        bool current;
        var sinceFlush = Stopwatch.StartNew();

        void Flush()
        {
            if (pending.Length == 0) return;
            _log.Append((pending.ToString(), Theme.Body, inReasoning == true ? Theme.SubtleText : Theme.Text));
            pending.Clear();
            sinceFlush.Restart();
        }
        void Add(string piece, bool isReasoning)
        {
            if (isReasoning != inReasoning)
            {
                Flush();
                if (inReasoning is null) Info("Responding…");
                if (isReasoning || inReasoning is not null)
                    _log.Append(((inReasoning is null ? "" : "\n\n") + (isReasoning ? "Reasoning\n" : "Answer\n"), Theme.Small, Theme.SubtleText));
                inReasoning = isReasoning;
            }
            var text = isReasoning ? reasoning : content;
            if (text.Length == 0) piece = piece.TrimStart(); // models often open with blank lines
            text.Append(piece);
            pending.Append(piece);
            if (sinceFlush.ElapsedMilliseconds > 50) Flush(); // bounds repainting at high token rates
        }

        try
        {
            error = await _client!.StreamAsync("/v1/chat/completions", body.ToJsonString(), chunk =>
            {
                if (cts != _cts) return;
                if (J.Str(chunk, "choices", 0, "delta", "reasoning_content") is { Length: > 0 } r) Add(r, true);
                if (J.Str(chunk, "choices", 0, "delta", "content") is { Length: > 0 } c) Add(c, false);
                finish = J.Str(chunk, "choices", 0, "finish_reason") ?? finish;
                usage = J.At(chunk, "usage") ?? usage;
                timings = J.At(chunk, "timings") ?? timings;
            }, cts.Token);
        }
        catch (OperationCanceledException) { finish = "cancelled"; }
        finally
        {
            current = cts == _cts;
            if (current) _cts = null;
            cts.Dispose();
        }

        if (!current || IsDisposed) return; // cleared or relaunched meanwhile
        if (content.Length > 0 || reasoning.Length > 0)
        {
            Flush();
            var turn = new Turn("assistant", content.ToString(), reasoning.Length > 0 ? reasoning.ToString() : null, Stats(usage, timings, finish));
            _turns.Add(turn);
            _log.Append(("\n" + turn.Stats + "\n", Theme.Small, Theme.SubtleText));
        }
        else Render(); // nothing arrived: remove the empty heading
        if (error is not null) Info("Request failed: " + error, bad: true);
        else Info(finish == "cancelled" ? "Stopped. Basalt may take a moment to end the request." : KeyHint);
        UpdateButtons();
    }

    /// <summary>Only figures Basalt reported; nothing is timed here.</summary>
    static string Stats(JsonNode? usage, JsonNode? timings, string? finish)
    {
        var parts = new List<string>();
        if (J.Num(usage, "prompt_tokens") is { } p) parts.Add($"{p:N0} prompt tokens");
        if (J.Num(usage, "completion_tokens") is { } c) parts.Add($"{c:N0} output tokens");
        if (J.Num(timings, "predicted_per_second") is { } g) parts.Add($"{g:0.0} t/s");
        if (J.Num(timings, "prompt_ms") is { } ms) parts.Add($"prompt read in {ms / 1000:0.00} s");
        if (finish == "length") parts.Add("ended at the token limit");
        else if (finish == "cancelled") parts.Add("stopped");
        return string.Join(" · ", parts);
    }

    async Task CountTokensAsync()
    {
        if (_cts is not null) return;
        if (_client is not { } client || !_ready || !_loaded) { Info("Counting needs a loaded model."); return; }
        if (_input.Text.Length == 0) { Info("Type a message to count."); return; }
        var r = await client.PostAsync("/tokenize", new JsonObject { ["content"] = _input.Text, ["parse_special"] = false }.ToJsonString(), TimeSpan.FromSeconds(15));
        if (client != _client) return;
        if (!r.Ok) Info("Token count failed: " + r.Message, bad: true);
        else Info(J.At(r.Body, "tokens") is JsonArray a ? $"{a.Count:N0} token{(a.Count == 1 ? "" : "s")} as plain text" : "Basalt returned no token list.");
    }

    void Render()
    {
        _log.Clear();
        foreach (var x in _turns) AppendTurn(x);
        _log.ScrollToEnd();
    }

    void AppendTurn(Turn x)
    {
        AppendHeading(x.Role);
        if (x.Reasoning is not null)
        {
            _log.Append(("Reasoning\n", Theme.Small, Theme.SubtleText), (x.Reasoning.Trim() + "\n\n", Theme.Body, Theme.SubtleText));
            if (x.Content.Length > 0) _log.Append(("Answer\n", Theme.Small, Theme.SubtleText));
        }
        if (x.Content.Length > 0) _log.Append((x.Content.Trim() + "\n", Theme.Body, Theme.Text));
        if (!string.IsNullOrEmpty(x.Stats)) _log.Append((x.Stats + "\n", Theme.Small, Theme.SubtleText));
    }

    void AppendHeading(string role) =>
        _log.Append(((_log.TextLength > 0 ? "\n" : "") + (role == "user" ? "You" : Snapshot.ShortName(_model)) + "\n", Theme.Strong, role == "user" ? Theme.Accent : Theme.Text));

    string Transcript()
    {
        var sb = new StringBuilder();
        if (_system.Text.Trim() is { Length: > 0 } s) sb.Append("System:\r\n").Append(s).Append("\r\n\r\n");
        foreach (var x in _turns)
            sb.Append(x.Role == "user" ? "You" : "Assistant").Append(":\r\n").Append(x.Content.Trim().ReplaceLineEndings("\r\n")).Append("\r\n\r\n");
        return sb.ToString();
    }

    void Save()
    {
        using var d = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = $"chat-{DateTime.Now:yyyyMMdd-HHmmss}.txt", Title = "Save Conversation" };
        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, Transcript()); Ui.Notice?.Invoke("Saved " + Path.GetFileName(d.FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Info("Not saved: " + e.Message, bad: true); }
    }
}
