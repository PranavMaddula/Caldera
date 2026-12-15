using System.Drawing.Drawing2D;

namespace Caldera;

/// <summary>
/// A rounded card surface with a 1px border; children are laid out by the caller. They inherit its solid color:
/// transparent children would each redraw the card behind them, which makes switching tabs slow and flickery.
/// </summary>
public class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
        Padding = new Padding(18, 14, 18, 14);
        Margin = new Padding(0, 0, 0, 12);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Ui.EffectiveBack(this));
        Ui.Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(8), BackColor, Theme.Border);
    }

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>A label without the standard one's inner offset (it grows with the font), so text of every size shares one left edge.</summary>
public sealed class TextLabel : Label
{
    /// <summary>Sizes by width. Nested tables ask many times per layout, and one changed figure arranges its whole page.</summary>
    readonly Dictionary<(int Width, TextFormatFlags), Size> _measured = [];

    public TextLabel() => UseMnemonic = false;

    protected override void OnTextChanged(EventArgs e) { _measured.Clear(); base.OnTextChanged(e); }
    protected override void OnFontChanged(EventArgs e) { _measured.Clear(); base.OnFontChanged(e); }

    TextFormatFlags Flags => TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
        | (AutoEllipsis ? TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis : TextFormatFlags.WordBreak)
        | (MaximumSize.Width > 0 && !AutoEllipsis ? TextFormatFlags.TextBoxControl : 0) // also breaks long paths
        | (TextAlign is ContentAlignment.MiddleRight ? TextFormatFlags.Right | TextFormatFlags.VerticalCenter : TextFormatFlags.Left);

    public override Size GetPreferredSize(Size proposed)
    {
        int width = proposed.Width > 1 ? proposed.Width : int.MaxValue; // containers ask with 0 or 1 for "no limit"
        if (MaximumSize.Width > 0) width = Math.Min(width, MaximumSize.Width);
        var key = (width - Padding.Horizontal, Flags);
        if (!_measured.TryGetValue(key, out var s))
        {
            if (_measured.Count >= 8) _measured.Clear(); // widths met while the window was being resized
            _measured[key] = s = TextRenderer.MeasureText(Text.Length == 0 ? " " : Text, Font, new Size(key.Item1, int.MaxValue), key.Item2);
        }
        return Ui.Constrain(this, s.Width + 1 + Padding.Horizontal, s.Height + Padding.Vertical);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var r = new Rectangle(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical);
        TextRenderer.DrawText(e.Graphics, Text, Font, r, Enabled ? ForeColor : Theme.DisabledText, Flags);
    }
}

/// <summary>A figure with its caption and the last 60 samples. Missing samples are gaps, never zero.</summary>
public sealed class MetricTile : Card
{
    readonly string _title;
    string _value = "—", _caption = "";
    bool _muted = true;
    double?[] _samples = [];

    /// <summary>Fixed top of the graph (100 for percentages, the total for memory); otherwise the highest sample.</summary>
    public double? Max { get; set { if (field != value) { field = value; Invalidate(); } } }

    public MetricTile(string title)
    {
        _title = title;
        Margin = new Padding(0, 0, 12, 12);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = title;
    }

    /// <summary>Muted values say that there is no reading, so they do not compete with real figures.</summary>
    public void Set(string value, string caption, double?[] samples, bool muted = false)
    {
        if (_value == value && _caption == caption && _muted == muted && _samples.AsSpan().SequenceEqual(samples)) return;
        (_value, _caption, _samples, _muted) = (value, caption, samples, muted);
        AccessibleName = $"{_title}: {value} {caption}".Trim();
        Invalidate();
    }

    public void CopyFrom(MetricTile other)
    {
        Max = other.Max;
        Set(other._value, other._caption, other._samples, other._muted);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int x = LogicalToDeviceUnits(16), y = LogicalToDeviceUnits(12), width = Width - x * 2;
        void Line(string text, Font font, Color color)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, font.Height), color,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            y += font.Height;
        }
        Line(_title, Theme.Small, Theme.SubtleText);
        y += LogicalToDeviceUnits(1);
        Line(_value, Theme.Metric, _muted ? Theme.DisabledText : Theme.Text);
        Line(_caption, Theme.Small, Theme.SubtleText);
        y += LogicalToDeviceUnits(8);
        DrawGraph(g, new Rectangle(x, y, width, Height - y - LogicalToDeviceUnits(14)));
    }

    void DrawGraph(Graphics g, Rectangle r)
    {
        const int Samples = 60;
        if (r.Height < 6 || r.Width < Samples) return;
        using (var baseline = new Pen(Theme.Border)) g.DrawLine(baseline, r.Left, r.Bottom, r.Right, r.Bottom);
        double max = Max ?? _samples.Max() * 1.15 ?? 0;
        if (max <= 0) max = 1;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Theme.Accent, LogicalToDeviceUnits(3) / 2f) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(Theme.Dark ? 40 : 28, Theme.Accent));
        using var solid = new SolidBrush(Theme.Accent);
        float step = (float)r.Width / (Samples - 1), dot = LogicalToDeviceUnits(5);
        var run = new List<PointF>();
        void Flush()
        {
            if (run.Count >= 2)
            {
                g.FillPolygon(fill, [.. run, new PointF(run[^1].X, r.Bottom), new PointF(run[0].X, r.Bottom)]);
                g.DrawLines(pen, run.ToArray());
            }
            run.Clear();
        }
        PointF? latest = null;
        for (int i = 0; i < _samples.Length; i++)
        {
            latest = null;
            if (_samples[i] is not double v) { Flush(); continue; }
            latest = new PointF(r.Left + (i + Samples - _samples.Length) * step, r.Bottom - (float)(Math.Clamp(v / max, 0, 1) * (r.Height - 2)));
            run.Add(latest.Value);
        }
        Flush();
        if (latest is { } p) g.FillEllipse(solid, p.X - dot / 2, p.Y - dot / 2, dot, dot); // marks "now"
    }
}

/// <summary>A titled card of label/value rows. A row keeps its place and hides while its value is null.</summary>
public sealed class FactsCard : Card
{
    readonly TableLayoutPanel _grid = Ui.Grid(2, 0, 100);
    readonly Dictionary<string, (Label Name, Label Value)> _rows = [];
    readonly HashSet<string> _hidden = [];
    readonly Label _title;

    public FactsCard(string title)
    {
        Dock = DockStyle.Fill;
        AutoSize = true;
        _title = Ui.Heading(title);
        _grid.Controls.Add(_title, 0, 0);
        _grid.SetColumnSpan(_title, 2);
        _grid.RowCount = 1;
        Controls.Add(_grid);
    }

    public string Title { set { if (_title.Text != value) _title.Text = value; } }

    /// <param name="oneLine">Shorten with an ellipsis instead of wrapping (paths have nowhere to wrap).</param>
    public Label Set(string name, string? value, bool oneLine = false)
    {
        if (!_rows.TryGetValue(name, out var r))
        {
            int row = _grid.RowCount++; // reserved even while hidden, so rows keep their order
            r = (Ui.FieldLabel(name), Ui.Label(""));
            r.Name.Margin = new Padding(0, 4, 12, 4);
            r.Name.MinimumSize = new Size(116, 0); // values line up from card to card
            r.Value.Margin = new Padding(0, 4, 0, 4);
            if (oneLine) { r.Value.AutoEllipsis = true; r.Value.AutoSize = false; r.Value.Height = 18; r.Value.Dock = DockStyle.Top; }
            _grid.Controls.Add(r.Name, 0, row);
            _grid.Controls.Add(r.Value, 1, row);
            _rows[name] = r;
        }
        // Assigning Visible re-arranges the card even when nothing changes, so only do it on a change.
        if (value is null ? _hidden.Add(name) : _hidden.Remove(name)) r.Name.Visible = r.Value.Visible = value is not null;
        if (value is not null && r.Value.Text != value)
        {
            r.Value.Text = value;
            r.Value.ForeColor = value == "N/A" ? Theme.SubtleText : Theme.Text;
        }
        return r.Value;
    }
}

/// <summary>Says why a page has nothing to show and what to do about it.</summary>
public sealed class EmptyState : Control
{
    string _detail = "";

    public EmptyState()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
    }

    public void Set(string title, string detail)
    {
        if (Text == title && _detail == detail) return;
        (Text, _detail) = (title, detail);
        AccessibleName = $"{title}. {detail}";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        int width = Math.Min(Width - LogicalToDeviceUnits(40), LogicalToDeviceUnits(460)), x = (Width - width) / 2, gap = LogicalToDeviceUnits(6);
        int detail = TextRenderer.MeasureText(_detail, Theme.Body, new Size(width, 0), flags).Height;
        int y = Math.Max(0, (Height - Theme.Section.Height - gap - detail) * 2 / 5); // slightly above the middle looks centered
        TextRenderer.DrawText(e.Graphics, Text, Theme.Section, new Rectangle(x, y, width, Theme.Section.Height), Theme.Text, flags);
        TextRenderer.DrawText(e.Graphics, _detail, Theme.Body, new Rectangle(x, y + Theme.Section.Height + gap, width, detail), Theme.SubtleText, flags);
    }
}

public enum ButtonKind { Primary, Secondary, Icon, Nav, Link }

/// <summary>
/// A button that paints itself, so it looks the same in light and dark mode (.NET's dark renderer ignores
/// FlatAppearance borders). Behaviour, keyboard and accessibility stay those of the standard Button.
/// </summary>
public class FlatButton : Button
{
    bool _hover, _pressed;

    public ButtonKind Kind { get; set { if (field != value) { field = value; Invalidate(); } } } = ButtonKind.Secondary;

    /// <summary>Optional icon before the text.</summary>
    public string Glyph { get; set { if (field != value) { field = value; Invalidate(); } } } = "";

    /// <summary>Nav: the page that is showing.</summary>
    public bool Selected { get; set { if (field != value) { field = value; Invalidate(); } } }

    /// <summary>Nav: a dot beside the name, for a page that needs attention.</summary>
    public bool Marked { get; set { if (field != value) { field = value; Invalidate(); } } }

    public FlatButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    int GlyphWidth => Glyph.Length > 0 ? LogicalToDeviceUnits(22) : 0;

    Size TextSize() => TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.HidePrefix | TextFormatFlags.SingleLine);

    public override Size GetPreferredSize(Size proposed)
    {
        var t = TextSize();
        return Ui.Constrain(this, t.Width + 1 + GlyphWidth + Padding.Horizontal, t.Height + Padding.Vertical);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Ui.EffectiveBack(this);
        g.Clear(back);
        bool hot = Enabled && (_hover || _pressed);
        var fill = Kind switch
        {
            ButtonKind.Primary when Enabled => !hot ? Theme.Accent : Ui.Blend(Theme.Accent, back, _pressed ? 0.25 : 0.12),
            ButtonKind.Primary or ButtonKind.Secondary => !hot ? Theme.Control : _pressed ? Theme.ControlPressed : Theme.ControlHover,
            ButtonKind.Link => back,
            _ => !hot ? back : _pressed ? Theme.ControlPressed : Theme.ControlHover,
        };
        bool edged = Kind == ButtonKind.Secondary || (Kind == ButtonKind.Primary && !Enabled);
        if (fill != back || edged) Ui.Box(g, ClientRectangle, LogicalToDeviceUnits(5), fill, edged ? Theme.ControlBorder : fill);

        var fore = !Enabled ? Theme.DisabledText : Kind switch
        {
            ButtonKind.Primary => Theme.AccentText,
            ButtonKind.Link => Theme.Accent,
            ButtonKind.Icon => Theme.SubtleText,
            ButtonKind.Nav when !Selected && !hot => Theme.SubtleText,
            _ => Theme.Text,
        };
        // Nav buttons are sized for the bold text, so the tabs do not move when another one is selected.
        using var underlined = Kind == ButtonKind.Link && (hot || (Focused && ShowFocusCues)) ? new Font(Font, FontStyle.Underline) : null;
        var font = Kind == ButtonKind.Nav && !Selected ? Theme.Body : underlined ?? Font;
        int width = TextSize().Width, x = Kind == ButtonKind.Link ? 0 : Math.Max(Padding.Left, (Width - width - GlyphWidth) / 2);
        if (Kind == ButtonKind.Icon)
            TextRenderer.DrawText(g, Text, font, ClientRectangle, fore, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        else
        {
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
            if (Glyph.Length > 0) TextRenderer.DrawText(g, Glyph, Theme.Icons, new Rectangle(x, 1, GlyphWidth, Height), fore, TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, Text, font, new Rectangle(x + GlyphWidth, 0, Width - x - GlyphWidth, Height), fore, flags);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Kind == ButtonKind.Nav && (Selected || Marked))
        {
            using var accent = new SolidBrush(Theme.Accent);
            int h = LogicalToDeviceUnits(3), dot = LogicalToDeviceUnits(6);
            if (Selected) using (var bar = Card.Rounded(new Rectangle(x, Height - h, width, h - 1), 1)) g.FillPath(accent, bar);
            if (Marked) g.FillEllipse(accent, x + width + LogicalToDeviceUnits(3), Height / 2 - LogicalToDeviceUnits(8), dot, dot);
        }
        if (Focused && ShowFocusCues && Kind != ButtonKind.Link) Ui.FocusRing(g, ClientRectangle, LogicalToDeviceUnits(5));
    }
}

/// <summary>One half of the GUI Builder / JSON File switch; a RadioButton that paints itself inside a SegmentTrack.</summary>
public sealed class SegmentButton : RadioButton
{
    bool _hover;
    public SegmentButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Appearance = Appearance.Button;
        FlatStyle = FlatStyle.Flat; // Standard is rendered natively in dark mode and skips OnPaint
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        CheckedChanged += (_, _) => Invalidate();
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.EffectiveBack(this));
        if (Checked) Ui.Box(g, ClientRectangle, LogicalToDeviceUnits(4), Theme.Segment, Theme.ControlBorder);
        TextRenderer.DrawText(g, Text, Checked ? Theme.Strong : Theme.Body, ClientRectangle, Checked || _hover ? Theme.Text : Theme.SubtleText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues) Ui.FocusRing(g, ClientRectangle, LogicalToDeviceUnits(4));
    }
}

/// <summary>The recessed strip that holds two segments.</summary>
public sealed class SegmentTrack : TableLayoutPanel
{
    public SegmentTrack(Control left, Control right)
    {
        DoubleBuffered = true;
        BackColor = Theme.Field;
        ColumnCount = 2;
        RowCount = 1;
        Size = new Size(228, 32);
        Padding = new Padding(3);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(left, 0, 0);
        Controls.Add(right, 1, 0);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Ui.EffectiveBack(this));
        Ui.Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(6), BackColor, Theme.ControlBorder);
    }
}

/// <summary>Flat text tabs with an accent underline; raises SelectedChanged.</summary>
public sealed class NavStrip : FlowLayoutPanel
{
    public event Action<int>? SelectedChanged;
    public int Selected { get; private set; }
    public int Count => Controls.Count;
    public FlatButton Current => (FlatButton)Controls[Selected];

    public NavStrip(params string[] items)
    {
        AutoSize = true;
        WrapContents = false;
        Margin = Padding.Empty;
        for (int i = 0; i < items.Length; i++)
        {
            int index = i;
            var b = new FlatButton
            {
                Kind = ButtonKind.Nav, Text = items[i], AccessibleName = items[i], Font = Theme.Strong, Selected = i == 0,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 8, 12, 9), Margin = new Padding(0, 0, 2, 0),
            };
            b.Click += (_, _) => Select(index);
            Controls.Add(b);
        }
    }

    public void Select(int index)
    {
        Selected = index;
        for (int i = 0; i < Controls.Count; i++)
        {
            var b = (FlatButton)Controls[i];
            b.Selected = i == index;
            b.AccessibleDescription = b.Selected ? "Selected" : null;
        }
        SelectedChanged?.Invoke(index);
    }

    /// <summary>Adds or removes the dot beside a tab's name, with the reason for screen readers.</summary>
    public void Mark(int index, string? reason)
    {
        var b = (FlatButton)Controls[index];
        b.Marked = reason is not null;
        b.AccessibleName = reason is null ? b.Text : $"{b.Text}, {reason}";
    }
}

/// <summary>Engine state as a colored dot, words and a detail line, so it never relies on color alone; shows loading progress.</summary>
public sealed class StatusHeader : Control
{
    EngineState _state = EngineState.Stopped;
    string _detail = "";
    double? _percent;

    public StatusHeader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Anchor = AnchorStyles.Left | AnchorStyles.Right;
        Height = 52;
        Margin = Padding.Empty;
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
    }

    public void Set(EngineState state, string text, string detail, double? percent)
    {
        if (_state == state && Text == text && _detail == detail && _percent == percent) return;
        (_state, Text, _detail, _percent) = (state, text, detail, percent);
        AccessibleName = $"Basalt status: {text}. {detail}";
        Invalidate();
    }

    public void CopyFrom(StatusHeader other) => Set(other._state, other.Text, other._detail, other._percent);

    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = LogicalToDeviceUnits(14), dot = LogicalToDeviceUnits(10), x = pad + dot + LogicalToDeviceUnits(10), title = Theme.Status.Height;
        int text = Math.Max(Measure(Text, Theme.Status), Measure(_detail, Theme.Small)), step = LogicalToDeviceUnits(24);
        int box = Math.Min(Width, Math.Max((x + text + pad + step - 1) / step * step, LogicalToDeviceUnits(192))); // steps and a minimum keep it steady while the text changes
        var color = Theme.StateColor(_state);
        using (var path = Card.Rounded(new Rectangle(0, 0, box - 1, Height - 1), LogicalToDeviceUnits(8)))
        {
            using var tint = new SolidBrush(Color.FromArgb(Theme.Dark ? 36 : 26, color));
            using var edge = new Pen(Color.FromArgb(Theme.Dark ? 80 : 70, color));
            g.FillPath(tint, path);
            g.DrawPath(edge, path);
            if (_percent is { } percent) // a line along the bottom edge while a model loads
            {
                int line = LogicalToDeviceUnits(3);
                using var done = new SolidBrush(color);
                g.SetClip(new Rectangle(0, Height - line, (int)(box * Math.Clamp(percent / 100, 0, 1)), line));
                g.FillPath(done, path);
                g.ResetClip();
            }
        }
        int y = (Height - title - (_detail.Length > 0 ? Theme.Small.Height : 0)) / 2, width = box - x - pad / 2;
        using (var b = new SolidBrush(color)) g.FillEllipse(b, pad, y + (title - dot) / 2 + 1, dot, dot);
        TextRenderer.DrawText(g, Text, Theme.Status, new Rectangle(x, y, width, title), Theme.Text, flags);
        TextRenderer.DrawText(g, _detail, Theme.Small, new Rectangle(x, y + title, width, Theme.Small.Height), _state == EngineState.Error ? Theme.Bad : Theme.SubtleText, flags);

        int Measure(string s, Font font) => TextRenderer.MeasureText(g, s, font, Size.Empty, flags & ~TextFormatFlags.EndEllipsis).Width;
    }
}

/// <summary>On/off switch; a CheckBox that paints itself, with text that says what the current position means.</summary>
public sealed class ToggleSwitch : CheckBox
{
    readonly string _on, _off;

    public ToggleSwitch(string name, string on, string? off = null)
    {
        (_on, _off) = (on, off ?? on);
        AccessibleName = name;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; // Standard is rendered natively in dark mode and skips OnPaint
        AutoSize = true;
        Cursor = Cursors.Hand;
        CheckedChanged += (_, _) => Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        int text = Math.Max(TextRenderer.MeasureText(_on, Theme.Body).Width, TextRenderer.MeasureText(_off, Theme.Body).Width);
        return new Size(LogicalToDeviceUnits(40 + 10 + 4) + text, LogicalToDeviceUnits(Ui.FieldHeight));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.EffectiveBack(this));
        int w = LogicalToDeviceUnits(40), h = LogicalToDeviceUnits(20), knob = LogicalToDeviceUnits(12), gap = (h - knob) / 2;
        var track = new Rectangle(0, (Height - h) / 2, w, h);
        bool on = Checked && Enabled;
        Ui.Box(g, track, h / 2 - 1, on ? Theme.Accent : Theme.Field, on ? Theme.Accent : Enabled ? Theme.Idle : Theme.DisabledText);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(on ? Theme.AccentText : Enabled ? Theme.SubtleText : Theme.DisabledText))
            g.FillEllipse(dot, Checked ? track.Right - gap - knob : track.X + gap, track.Y + gap, knob - 1, knob - 1);
        var text = new Rectangle(track.Right + LogicalToDeviceUnits(10), 0, Width - track.Right - LogicalToDeviceUnits(10), Height);
        TextRenderer.DrawText(g, Checked ? _on : _off, Theme.Body, text, Enabled ? Theme.Text : Theme.DisabledText, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues) Ui.FocusRing(g, track, h / 2 - 1);
    }
}

/// <summary>A drop-down choice: what is shown and the native value it stands for (null: leave the setting out).</summary>
public sealed record Option(string Label, string? Value) { public override string ToString() => Label; }

/// <summary>A drop-down list with the same height, border and text inset as the text fields.</summary>
public sealed class DropDown : ComboBox
{
    const int WM_PAINT = 0x000F, WM_MOUSEWHEEL = 0x020A;
    public const int Frame = 6; // what the control adds to ItemHeight

    public DropDown()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        ItemHeight = Ui.FieldHeight - Frame;
        BackColor = Theme.Field;
        ForeColor = Theme.Text;
    }

    /// <summary>The height follows from ItemHeight, which Windows Forms does not scale by itself.</summary>
    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
        if (factor.Height != 1) ItemHeight = (int)Math.Round((ItemHeight + Frame) * factor.Height) - Frame;
    }

    /// <summary>The native value of the selected Option.</summary>
    public string? Value => (SelectedItem as Option)?.Value;

    /// <summary>Selects a native value. One that is not listed is added, so a saved setting is never dropped silently.</summary>
    public void Select(string? value, string unlistedNote = "")
    {
        int i = Items.Cast<Option>().ToList().FindIndex(o => o.Value == value);
        SelectedIndex = i >= 0 ? i : Items.Add(new Option(value + unlistedNote, value));
    }

    public void SetOptions(IEnumerable<Option> options)
    {
        Items.Clear();
        Items.AddRange(options.ToArray<object>());
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0, hot = !edit && (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(hot ? Theme.Selection : Theme.Field)) e.Graphics.FillRectangle(b, e.Bounds);
        if (e.Index < 0) return;
        int pad = LogicalToDeviceUnits(edit ? 5 : 8);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, new Rectangle(e.Bounds.X + pad, e.Bounds.Y, e.Bounds.Width - pad, e.Bounds.Height),
            Enabled ? Theme.Text : Theme.DisabledText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void WndProc(ref Message m)
    {
        // Scrolling the page with the pointer over a closed list must not change the setting.
        if (m.Msg == WM_MOUSEWHEEL && !DroppedDown) { if (Parent is { } p) Native.SendMessage(p.Handle, m.Msg, m.WParam, m.LParam); return; }
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT) PaintFrame();
    }

    /// <summary>Replaces the flat style's square border and arrow block with the fields' rounded border and a chevron.</summary>
    void PaintFrame()
    {
        using var g = Graphics.FromHwnd(Handle);
        int button = SystemInformation.VerticalScrollBarWidth + 2;
        if (!Enabled)
        {
            // Windows paints disabled lists its own way, with a gray block and inner lines, so cover all of it.
            using var face = new SolidBrush(Theme.Field);
            g.FillRectangle(face, 1, 1, Width - 2, Height - 2);
            int pad = LogicalToDeviceUnits(8);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(pad, 0, Width - button - pad, Height), Theme.DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        using (var area = BufferedGraphicsManager.Current.Allocate(g, new Rectangle(Width - button, 1, button - 1, Height - 2))) // in one step, so the arrow never blinks
        {
            float s = LogicalToDeviceUnits(4), x = Width - SystemInformation.VerticalScrollBarWidth / 2f - 3, y = Height / 2f;
            using var chevron = new Pen(Enabled ? Theme.SubtleText : Theme.DisabledText, LogicalToDeviceUnits(3) / 2f);
            area.Graphics.Clear(Theme.Field);
            area.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            area.Graphics.DrawLines(chevron, [new PointF(x - s, y - s / 2), new PointF(x, y + s / 2), new PointF(x + s, y - s / 2)]);
            area.Render();
        }
        using var path = Card.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(Ui.FieldRadius));
        using (var corners = new GraphicsPath())
        using (var back = new SolidBrush(Ui.EffectiveBack(this)))
        {
            corners.AddRectangle(new Rectangle(-1, -1, Width + 2, Height + 2));
            corners.AddPath(path, false);
            g.FillPath(back, corners);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Focused ? Theme.Accent : Theme.FieldBorder);
        g.DrawPath(pen, path);
    }
}

/// <summary>A text box with inner spacing and a thin border that turns to the accent color while it has focus.</summary>
public sealed class FieldBox : Panel
{
    readonly TextBox _box;

    public FieldBox(TextBox box, int width)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        _box = box;
        bool multiline = box.Multiline;
        box.BorderStyle = BorderStyle.None;
        box.BackColor = BackColor = Theme.Field;
        box.ForeColor = Theme.Text;
        Padding = multiline ? new Padding(9, 6, 3, 6) : new Padding(9, 6, 8, 4);
        Height = multiline ? box.Height + 12 : Ui.FieldHeight;
        Margin = Padding.Empty;
        box.Dock = DockStyle.Fill;
        if (width > 0) MinimumSize = new Size(Width = width, 0); else Dock = DockStyle.Fill; // a grid may shrink it before the window is scaled
        Controls.Add(box);
        Cursor = Cursors.IBeam;
        Click += (_, _) => box.Focus();
        box.Enter += (_, _) => Invalidate();
        box.Leave += (_, _) => Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Ui.EffectiveBack(this));
        Ui.Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(Ui.FieldRadius), BackColor, _box.ContainsFocus ? Theme.Accent : Theme.FieldBorder);
    }
}

/// <summary>Growing read-only text. It follows new text only while its end is in view, and never disturbs a selection.</summary>
public sealed class OutputBox : RichTextBox
{
    const int WM_SETREDRAW = 0x000B, WM_VSCROLL = 0x0115, SB_BOTTOM = 7, EM_GETSCROLLPOS = 0x04DD, EM_SETSCROLLPOS = 0x04DE;

    public OutputBox(string name)
    {
        ReadOnly = true;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BorderStyle = BorderStyle.None;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        DetectUrls = false;
        AccessibleName = name;
    }

    bool EndInView => TextLength == 0 || GetPositionFromCharIndex(TextLength).Y <= ClientSize.Height;

    public void Append(params IEnumerable<(string Text, Font Font, Color Color)> pieces)
    {
        int start = SelectionStart, length = SelectionLength;
        bool follow = length == 0 && EndInView;
        Native.SendMessage(Handle, WM_SETREDRAW, 0, 0);
        var scroll = Point.Empty;
        Native.SendMessage(Handle, EM_GETSCROLLPOS, 0, ref scroll);
        foreach (var (text, font, color) in pieces)
        {
            Select(TextLength, 0);
            SelectionFont = font;
            SelectionColor = color;
            SelectedText = text;
        }
        if (follow) ScrollToEnd();
        else { Select(start, length); Native.SendMessage(Handle, EM_SETSCROLLPOS, 0, ref scroll); }
        Native.SendMessage(Handle, WM_SETREDRAW, 1, 0);
        Invalidate();
    }

    /// <summary>Rewrapping or a taller message box must not push the end out of view.</summary>
    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        bool follow = IsHandleCreated && (width != Width || height != Height) && SelectionLength == 0 && EndInView;
        base.SetBoundsCore(x, y, width, height, specified);
        if (follow) ScrollToEnd();
    }

    public void ScrollToEnd()
    {
        Select(TextLength, 0);
        Native.SendMessage(Handle, WM_VSCROLL, SB_BOTTOM, 0);
    }
}

/// <summary>Read-only table. Header and cells are painted by the same code, so every column lines up.</summary>
public sealed class ListGrid : DataGridView
{
    readonly bool _selectable;
    public string EmptyText { get; set; } = "";

    public ListGrid(string name, bool selectable, params (string Title, int Weight)[] columns)
    {
        _selectable = selectable;
        AccessibleName = name;
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BorderStyle = BorderStyle.None;
        BackgroundColor = Theme.Card;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        EnableHeadersVisualStyles = false;
        RowHeadersVisible = false;
        ReadOnly = true;
        MultiSelect = false;
        StandardTab = true;
        TabStop = selectable;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = AllowUserToResizeColumns = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = RowTemplate.Height = RowHeight;
        foreach (var (title, weight) in columns)
            Columns.Add(new DataGridViewTextBoxColumn { HeaderText = title, FillWeight = weight, MinimumWidth = 40, SortMode = DataGridViewColumnSortMode.NotSortable });
    }

    public int RowHeight => Theme.Body.Height + LogicalToDeviceUnits(14);

    public object? SelectedTag => SelectedRows.Count > 0 ? SelectedRows[0].Tag : null;

    public void AddRow(object? tag, params string[] cells) => Rows[Rows.Add(cells)].Tag = tag;

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        bool header = e.RowIndex < 0;
        bool selected = _selectable && !header && (e.State & DataGridViewElementStates.Selected) != 0;
        var r = e.CellBounds;
        using (var b = new SolidBrush(selected ? Theme.Selection : Theme.Card)) e.Graphics!.FillRectangle(b, r);
        using (var line = new Pen(header ? Theme.ControlBorder : Theme.Border)) e.Graphics.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        int pad = _selectable || e.ColumnIndex > 0 ? LogicalToDeviceUnits(10) : 0; // a plain table lines up with its card's heading
        var text = e.FormattedValue?.ToString();
        TextRenderer.DrawText(e.Graphics, text, header ? Theme.Small : Theme.Body, new Rectangle(r.X + pad, r.Y, r.Width - pad, r.Height - 1),
            header || text == "N/A" ? Theme.SubtleText : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Rows.Count == 0)
            TextRenderer.DrawText(e.Graphics, EmptyText, Theme.Body, new Rectangle(_selectable ? LogicalToDeviceUnits(10) : 0, ColumnHeadersHeight, Width, RowHeight), Theme.SubtleText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
