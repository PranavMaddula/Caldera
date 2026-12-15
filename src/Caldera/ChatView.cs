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

    sealed record Turn(string Role, string Content, string? Reasoning = null, string? Stats = null);

    readonly List<Turn> _turns = [];
    BasaltClient? _client;
    string? _model, _hint;
    bool _ready, _loaded;
    CancellationTokenSource? _cts; // non-null while a request is in flight

    readonly RichTextBox _log = new() { ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, DetectUrls = false, AccessibleName = "Conversation" };
    readonly TextBox _input = new() { Multiline = true, Dock = DockStyle.Fill, Height = 64, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, PlaceholderText = "Message", AccessibleName = "Message" };
    readonly FlatButton _send = Ui.Primary("&Send");
    readonly FlatButton _regen = Ui.Secondary("Regenerate"), _copy = Ui.Secondary("Copy ▾"), _save = Ui.Secondary("Save…"), _clear = Ui.Secondary("Clear");
    readonly LinkLabel _count;
    readonly Label _info = Ui.Label("", Theme.Small, Theme.SubtleText);
    readonly TextBox _system = new() { Multiline = true, Dock = DockStyle.Fill, Height = 48, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Optional instructions for the model", AccessibleName = "System prompt" };
    readonly DropDown _effort = new() { Width = 100, Margin = Padding.Empty, AccessibleName = "Chat reasoning effort" };
    readonly TextBox _temp = new() { Width = 72, PlaceholderText = "default", AccessibleName = "Temperature" };
    readonly TextBox _max = new() { Width = 72, PlaceholderText = "default", AccessibleName = "Maximum output tokens" };

    readonly ToolTip _tips;

    public ChatView(ToolTip tips)
    {
        _tips = tips;
        Dock = DockStyle.Fill;
        Padding = new Padding(16, 14, 16, 14);
        Margin = Padding.Empty;

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Theme.Card };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) t.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        var head = Ui.Grid(2, 100);
        head.Controls.Add(Ui.Label("Chat", Theme.Section), 0, 0);
        head.Controls.Add(Ui.Row(_regen, _copy, _save, _clear), 1, 0);
        t.Controls.Add(head, 0, 0);

        var options = Ui.Grid(2, 0, 100);
        options.Visible = false;
        options.Controls.Add(Ui.FieldLabel("System prompt"), 0, 0);
        options.Controls.Add(Ui.Framed(_system), 1, 0);
        _effort.SetOptions(Snapshot.EffortOptions([])); // the model's own levels are added once Basalt reports them
        _effort.SelectedIndex = 0;
        _effort.Enabled = false;
        var effortLabel = Ui.FieldLabel("Reasoning effort");
        effortLabel.Margin = new Padding(0, 14, 12, 6);
        options.Controls.Add(effortLabel, 0, 1);
        var tuning = Ui.Row(_effort, Ui.Row(Spaced("Temperature"), Ui.Framed(_temp, 80)), Ui.Row(Spaced("Max output tokens"), Ui.Framed(_max, 80)));
        tuning.Margin = new Padding(0, 8, 0, 0);
        options.Controls.Add(tuning, 1, 1);
        LinkLabel toggle = null!;
        toggle = Ui.Link("Show options", () => { options.Visible = !options.Visible; toggle.Text = options.Visible ? "Hide options" : "Show options"; });
        var optionArea = Ui.Grid(1, 100);
        optionArea.Margin = new Padding(0, 0, 0, 8);
        optionArea.Controls.Add(toggle, 0, 0);
        optionArea.Controls.Add(options, 0, 1);
        t.Controls.Add(optionArea, 0, 1);
        t.Controls.Add(_log, 0, 2);

        var entry = Ui.Grid(2, 100);
        entry.Margin = new Padding(0, 10, 0, 4);
        entry.Controls.Add(Ui.Framed(_input), 0, 0);
        _send.Margin = new Padding(8, 0, 0, 0);
        _send.MinimumSize = new Size(88, 36);
        entry.Controls.Add(_send, 1, 0);
        t.Controls.Add(entry, 0, 3);
        _count = Ui.Link("Count tokens", async () => await CountTokensAsync());
        tips.SetToolTip(_count, "Counts the message with Basalt's tokenizer, as plain text without the chat template");
        _info.Margin = new Padding(0, 5, 0, 0);
        t.Controls.Add(Ui.Row(_count, _info), 0, 4);
        Controls.Add(t);

        _send.Click += async (_, _) => { if (_cts is not null) _cts.Cancel(); else await SendAsync(); };
        _regen.Click += async (_, _) => await RegenerateAsync();
        _clear.Click += (_, _) => Reset();
        _save.Click += (_, _) => Save();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Copy last response", null, (_, _) => { if (_turns.LastOrDefault(x => x.Role == "assistant") is { Content.Length: > 0 } a) Ui.Copy(a.Content); });
        menu.Items.Add("Copy conversation", null, (_, _) => Ui.Copy(Transcript()));
        _copy.Click += (_, _) => menu.Show(_copy, new Point(0, _copy.Height));
        _input.TextChanged += (_, _) => UpdateButtons();
        UpdateButtons();

        static Label Spaced(string text) { var l = Ui.FieldLabel(text); l.Margin = new Padding(16, 6, 8, 6); return l; }
    }

    /// <summary>Follows the running server. Only one registered model is supported; several are left to the console.</summary>
    public void UpdateTarget(BasaltClient? client, string? model, bool severalModels, EngineState state, IReadOnlyList<string> efforts)
    {
        ShowEfforts(efforts);
        _client = client;
        _model = severalModels ? null : model;
        _loaded = state is EngineState.Ready or EngineState.Busy;
        _ready = client is not null && _model is not null && (_loaded || state == EngineState.Unloaded);
        ShowHint(severalModels ? "Several models are configured. Use the Basalt Console to choose one and chat."
            : !_ready ? "Start Basalt to chat with the model."
            : state == EngineState.Unloaded ? $"{_model} is unloaded. Sending a message loads it first."
            : $"Ready to chat with {_model}. The conversation is temporary unless you save it.");
        UpdateButtons();
    }

    /// <summary>Offers exactly what the running model supports; the selection stays if the model still has it.</summary>
    void ShowEfforts(IReadOnlyList<string> efforts)
    {
        _effort.Enabled = efforts.Count > 0;
        if (efforts.Count == 0 || efforts.SequenceEqual(_efforts)) return;
        _efforts = efforts;
        var selected = _effort.Value;
        _effort.SetOptions(Snapshot.EffortOptions(efforts));
        _effort.Select(selected is not null && efforts.Contains(selected) ? selected : null);
        _tips.SetToolTip(_effort, efforts is ["none"] ? "This model has no effort levels; reasoning can only be turned off." : "The levels this model supports, as reported by Basalt.");
    }

    /// <summary>Cancels any request and empties the conversation (Clear, or a new launch).</summary>
    public void Reset()
    {
        _cts?.Cancel();
        _cts = null; // the running request sees it was replaced and discards its result
        _turns.Clear();
        _hint = null;
        _log.Clear();
        _info.Text = "";
        UpdateButtons();
    }

    public void Cancel() => _cts?.Cancel();

    void ShowHint(string text)
    {
        if (_cts is not null || _turns.Count > 0 || _hint == text) return;
        _log.Clear();
        Append(text, Theme.Body, Theme.SubtleText);
        _hint = text;
    }

    void UpdateButtons()
    {
        bool busy = _cts is not null;
        var label = busy ? "Stop" : "&Send";
        if (_send.Text != label)
        {
            _send.Text = label;
            Ui.SetKind(_send, busy ? ButtonKind.Danger : ButtonKind.Primary);
        }
        _send.Enabled = busy || (_ready && _input.Text.Trim().Length > 0);
        _regen.Enabled = !busy && _ready && _turns.Count > 0;
        _copy.Enabled = _save.Enabled = _turns.Count > 0;
        _clear.Enabled = _turns.Count > 0 || busy;
    }

    void Info(string text, bool bad = false) { _info.ForeColor = bad ? Theme.Bad : Theme.SubtleText; _info.Text = text; }

    async Task SendAsync()
    {
        var text = _input.Text.Trim();
        if (!_ready || text.Length == 0 || !ReadOptions(out var temperature, out var maxTokens)) return;
        _turns.Add(new Turn("user", text));
        _input.Clear();
        await RequestAsync(temperature, maxTokens);
    }

    async Task RegenerateAsync()
    {
        if (!_ready || _cts is not null || !ReadOptions(out var temperature, out var maxTokens)) return;
        if (_turns[^1].Role == "assistant") _turns.RemoveAt(_turns.Count - 1);
        await RequestAsync(temperature, maxTokens);
    }

    bool ReadOptions(out double? temperature, out int? maxTokens)
    {
        temperature = null; maxTokens = null;
        string ts = _temp.Text.Trim(), ms = _max.Text.Trim();
        if (ts.Length > 0)
        {
            if (!double.TryParse(ts, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { Info("Temperature must be a number, such as 0.7.", bad: true); return false; }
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
        while (_turns.Count > 2 && _turns.Sum(x => x.Content.Length + (x.Reasoning?.Length ?? 0)) > MaxChars) _turns.RemoveAt(0);
        Render();

        var messages = new JsonArray();
        if (_system.Text.Trim() is { Length: > 0 } sys) messages.Add(new JsonObject { ["role"] = "system", ["content"] = sys });
        foreach (var x in _turns) messages.Add(new JsonObject { ["role"] = x.Role, ["content"] = x.Content });
        var body = new JsonObject { ["model"] = _model, ["messages"] = messages, ["stream"] = true, ["stream_options"] = new JsonObject { ["include_usage"] = true } };
        if (temperature is { } tv) body["temperature"] = tv;
        if (maxTokens is { } mv) body["max_tokens"] = mv;
        if (_effort.Value is { } effort) body["reasoning_effort"] = effort;

        var cts = _cts = new CancellationTokenSource();
        Info(_loaded ? "Waiting for the first token…" : "Loading the model…");
        UpdateButtons();
        AppendHeading("assistant");

        StringBuilder content = new(), reasoning = new(), pending = new();
        JsonNode? usage = null, timings = null;
        string? finish = null, error = null;
        bool? inReasoning = null; // null until the first piece arrives
        var sinceFlush = Stopwatch.StartNew();

        void Flush()
        {
            if (pending.Length == 0) return;
            Append(pending.ToString(), Theme.Body, inReasoning == true ? Theme.SubtleText : Theme.Text);
            pending.Clear();
            sinceFlush.Restart();
            _log.ScrollToCaret();
        }
        void Add(string piece, bool isReasoning)
        {
            if (isReasoning != inReasoning)
            {
                Flush();
                if (inReasoning is null) Info("Responding…");
                if (isReasoning || inReasoning is not null)
                    Append((inReasoning is null ? "" : "\n\n") + (isReasoning ? "Reasoning\n" : "Answer\n"), Theme.Small, Theme.SubtleText);
                inReasoning = isReasoning;
            }
            (isReasoning ? reasoning : content).Append(piece);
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

        if (cts != _cts || IsDisposed) return; // cleared or relaunched meanwhile
        _cts = null;
        if (content.Length > 0 || reasoning.Length > 0)
            _turns.Add(new Turn("assistant", content.ToString(), reasoning.Length > 0 ? reasoning.ToString() : null, Stats(usage, timings, finish)));
        Render();
        if (error is not null) Info("Request failed: " + error, bad: true);
        else Info(finish == "cancelled" ? "Stopped. Basalt may take a moment to end the request." : "");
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
        _hint = null;
        _log.Clear();
        foreach (var x in _turns)
        {
            AppendHeading(x.Role);
            if (x.Reasoning is not null)
            {
                Append("Reasoning\n", Theme.Small, Theme.SubtleText);
                Append(x.Reasoning.Trim() + "\n\n", Theme.Body, Theme.SubtleText);
                if (x.Content.Length > 0) Append("Answer\n", Theme.Small, Theme.SubtleText);
            }
            if (x.Content.Length > 0) Append(x.Content.Trim() + "\n", Theme.Body, Theme.Text);
            if (!string.IsNullOrEmpty(x.Stats)) Append(x.Stats + "\n", Theme.Small, Theme.SubtleText);
        }
        _log.ScrollToCaret();
    }

    void AppendHeading(string role) =>
        Append((_log.TextLength > 0 ? "\n" : "") + (role == "user" ? "You" : _model ?? "Model") + "\n", Theme.Strong, role == "user" ? Theme.Accent : Theme.Text);

    void Append(string text, Font font, Color color)
    {
        _log.SelectionStart = _log.TextLength;
        _log.SelectionLength = 0;
        _log.SelectionFont = font;
        _log.SelectionColor = color;
        _log.SelectedText = text;
    }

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
        using var d = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = $"chat-{DateTime.Now:yyyyMMdd-HHmmss}.txt", Title = "Save conversation" };
        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, Transcript()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Info("Not saved: " + e.Message, bad: true); }
    }
}
