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
        Padding = new Padding(16);
        Margin = new Padding(0, 0, 0, 12);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Ui.EffectiveBack(this));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Rounded(r, LogicalToDeviceUnits(8));
        using var fill = new SolidBrush(BackColor);
        using var pen = new Pen(Theme.Border);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);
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

/// <summary>60-sample line with a soft fill. Null samples are drawn as gaps, never as zero.</summary>
public sealed class Sparkline : Control
{
    double?[] _values = [];
    public double? Max { get; set; }            // fixed scale (e.g. 100 for %), else auto
    public Color LineColor { get; set; } = Theme.Accent;

    public Sparkline()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        Height = 36;
        TabStop = false;
    }

    public double?[] Values => _values;
    public void SetValues(double?[] values) { _values = values; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int n = 60;
        float w = Width - 1, h = Height - 2;
        using (var baseline = new Pen(Theme.Border)) g.DrawLine(baseline, 0, Height - 1, Width, Height - 1);
        if (_values.Length == 0) return;
        double max = Max ?? Math.Max(1e-9, _values.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max() * 1.15);
        if (max <= 0) max = 1;
        float step = w / (n - 1);
        int offset = n - _values.Length;
        var segment = new List<PointF>();
        using var pen = new Pen(LineColor, LogicalToDeviceUnits(2) / 1.25f) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(Theme.Dark ? 48 : 36, LineColor));
        void Flush()
        {
            if (segment.Count >= 2)
            {
                var poly = new List<PointF>(segment) { new(segment[^1].X, Height - 1), new(segment[0].X, Height - 1) };
                g.FillPolygon(fill, poly.ToArray());
                g.DrawLines(pen, segment.ToArray());
            }
            else if (segment.Count == 1)
                g.FillEllipse(new SolidBrush(LineColor), segment[0].X - 1.5f, segment[0].Y - 1.5f, 3, 3);
            segment.Clear();
        }
        for (int i = 0; i < _values.Length; i++)
        {
            if (_values[i] is not double v) { Flush(); continue; }
            float x = (i + offset) * step;
            float y = 1 + h - (float)(Math.Clamp(v / max, 0, 1) * (h - 2));
            segment.Add(new PointF(x, y));
        }
        Flush();
    }
}

/// <summary>Title, big value, caption and a sparkline.</summary>
public sealed class MetricTile : Card
{
    readonly Label _title = new() { AutoSize = true, Font = Theme.Small, ForeColor = Theme.SubtleText, Margin = Padding.Empty };
    readonly Label _value = new() { AutoSize = true, Font = Theme.Metric, ForeColor = Theme.Text, Margin = new Padding(0, 2, 0, 0), Text = "N/A" };
    readonly Label _caption = new() { AutoEllipsis = true, Dock = DockStyle.Fill, Height = Theme.Small.Height + 2, Font = Theme.Small, ForeColor = Theme.SubtleText, Margin = new Padding(0, 0, 0, 6), Text = " " };
    public Sparkline Spark { get; } = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };

    public MetricTile(string title)
    {
        Padding = new Padding(14, 10, 14, 10);
        Margin = new Padding(0, 0, 12, 12);
        _title.Text = title.ToUpperInvariant();
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t.Controls.Add(_title, 0, 0);
        t.Controls.Add(_value, 0, 1);
        t.Controls.Add(_caption, 0, 2);
        t.Controls.Add(Spark, 0, 3);
        Controls.Add(t);
        AccessibleName = title;
    }

    public void Set(string value, string caption)
    {
        if (_value.Text != value) _value.Text = value;
        caption = string.IsNullOrEmpty(caption) ? " " : caption;
        if (_caption.Text != caption) _caption.Text = caption;
        AccessibleDescription = $"{value} {caption}".Trim();
    }

    public void CopyFrom(MetricTile other)
    {
        Set(other._value.Text, other._caption.Text);
        Spark.Max = other.Spark.Max;
        Spark.SetValues(other.Spark.Values);
    }
}

/// <summary>A titled card of label/value rows. A row appears when first reported and hides while its value is null.</summary>
public sealed class FactsCard : Card
{
    readonly TableLayoutPanel _grid = Ui.Grid(2, 0, 100);
    readonly Dictionary<string, (Label Name, Label Value)> _rows = [];
    readonly HashSet<string> _hidden = [];

    public FactsCard(string title)
    {
        Dock = DockStyle.Top;
        AutoSize = true;
        Padding = new Padding(18, 14, 18, 10);
        var head = Ui.Label(title, Theme.Section);
        head.Margin = new Padding(0, 0, 0, 6);
        _grid.Controls.Add(head, 0, 0);
        _grid.SetColumnSpan(head, 2);
        _grid.RowCount = 1;
        Controls.Add(_grid);
    }

    public void Set(string name, string? value)
    {
        if (!_rows.TryGetValue(name, out var r))
        {
            int row = _grid.RowCount++; // reserved even while hidden, so rows keep their order
            r = (Ui.FieldLabel(name), new Label { AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 4, 0, 4), UseMnemonic = false });
            r.Name.Margin = new Padding(0, 4, 12, 4);
            _grid.Controls.Add(r.Name, 0, row);
            _grid.Controls.Add(r.Value, 1, row);
            _rows[name] = r;
        }
        // Assigning Visible re-arranges the card even when nothing changes, so only do it on a change.
        if (value is null ? _hidden.Add(name) : _hidden.Remove(name)) r.Name.Visible = r.Value.Visible = value is not null;
        if (value is not null && r.Value.Text != value) r.Value.Text = value;
    }
}

public enum ButtonKind { Primary, Secondary, Danger, Icon, Nav }

/// <summary>
/// A button that paints itself, so it looks the same in light and dark mode (.NET's dark renderer ignores
/// FlatAppearance borders). Behaviour, keyboard and accessibility stay those of the standard Button.
/// </summary>
public class FlatButton : Button
{
    bool _hover, _pressed;
    ButtonKind _kind = ButtonKind.Secondary;
    public ButtonKind Kind { get => _kind; set { _kind = value; Invalidate(); } }
    public bool Selected { get; set; }   // Nav: draws the accent underline

    public FlatButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var parentBg = Ui.EffectiveBack(this);
        g.Clear(parentBg);
        Color fill = Kind switch
        {
            ButtonKind.Primary => Theme.Accent,
            ButtonKind.Danger => Theme.Danger,
            ButtonKind.Secondary => Theme.Dark ? Color.FromArgb(55, 55, 55) : Color.FromArgb(251, 251, 251),
            _ => parentBg,
        };
        if (Enabled && (_hover || _pressed))
        {
            int d = (_pressed ? 2 : 1) * (Theme.Dark ? 12 : -10);
            fill = Kind is ButtonKind.Icon or ButtonKind.Nav
                ? (Theme.Dark ? Color.FromArgb(_pressed ? 70 : 58, 58, 58) : Color.FromArgb(_pressed ? 220 : 232, 232, 232))
                : Ui.Shade(fill, Kind == ButtonKind.Primary && Theme.Dark ? -d : d);
        }
        if (!Enabled && Kind is ButtonKind.Primary or ButtonKind.Danger) fill = Theme.Dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(200, 200, 200);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Card.Rounded(r, LogicalToDeviceUnits(5)))
        {
            using var b = new SolidBrush(fill);
            g.FillPath(b, path);
            if (Kind == ButtonKind.Secondary)
            {
                using var pen = new Pen(Theme.Dark ? Color.FromArgb(75, 75, 75) : Color.FromArgb(214, 214, 214));
                g.DrawPath(pen, path);
            }
        }
        var fore = !Enabled ? (Theme.Dark ? Color.FromArgb(120, 120, 120) : Color.FromArgb(160, 160, 160))
            : Kind switch { ButtonKind.Primary => Theme.AccentText, ButtonKind.Danger => Color.White, ButtonKind.Icon => Theme.SubtleText, _ => Theme.Text };
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
        var textRect = Kind == ButtonKind.Nav ? new Rectangle(0, 0, Width, Height - LogicalToDeviceUnits(4)) : ClientRectangle;
        TextRenderer.DrawText(g, Text, Font, textRect, fore, flags);
        if (Kind == ButtonKind.Nav && Selected)
        {
            int h = LogicalToDeviceUnits(3), inset = LogicalToDeviceUnits(10);
            using var accent = new SolidBrush(Theme.Accent);
            using var bar = Card.Rounded(new Rectangle(inset, Height - h - 1, Width - inset * 2, h), 1);
            g.FillPath(accent, bar);
        }
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(Theme.Text, 1) { DashStyle = DashStyle.Dot };
            using var fp = Card.Rounded(Rectangle.Inflate(r, -2, -2), LogicalToDeviceUnits(4));
            g.DrawPath(focus, fp);
        }
    }
}

/// <summary>Two-state segment for the GUI Builder / JSON File choice; a RadioButton that paints itself.</summary>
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
        CheckedChanged += (_, _) => Invalidate();
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.EffectiveBack(this));
        var fill = Checked ? Theme.Accent
            : _hover ? (Theme.Dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(238, 238, 238))
            : (Theme.Dark ? Color.FromArgb(45, 45, 45) : Color.FromArgb(246, 246, 246));
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Card.Rounded(r, LogicalToDeviceUnits(5)))
        using (var b = new SolidBrush(fill))
        using (var pen = new Pen(Checked ? Theme.Accent : (Theme.Dark ? Color.FromArgb(75, 75, 75) : Color.FromArgb(214, 214, 214))))
        {
            g.FillPath(b, path);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Checked ? Theme.Strong : Theme.Body, ClientRectangle, Checked ? Theme.AccentText : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(Checked ? Theme.AccentText : Theme.Text) { DashStyle = DashStyle.Dot };
            using var fp = Card.Rounded(Rectangle.Inflate(r, -3, -3), LogicalToDeviceUnits(4));
            g.DrawPath(focus, fp);
        }
    }
}

/// <summary>Flat text tabs with an accent underline; raises SelectedChanged.</summary>
public sealed class NavStrip : FlowLayoutPanel
{
    public event Action<int>? SelectedChanged;
    public int Selected { get; private set; }

    public NavStrip(params string[] items)
    {
        AutoSize = true;
        WrapContents = false;
        Margin = new Padding(0, 0, 0, 8);
        for (int i = 0; i < items.Length; i++)
        {
            int index = i;
            var b = new NavButton { Text = items[i], Selected = i == 0 };
            b.Click += (_, _) => Select(index);
            Controls.Add(b);
        }
    }

    public void Select(int index)
    {
        Selected = index;
        for (int i = 0; i < Controls.Count; i++) ((NavButton)Controls[i]).Selected = i == index;
        SelectedChanged?.Invoke(index);
    }

    /// <summary>Adds or removes a dot after the tab's name, with the reason for screen readers.</summary>
    public void Mark(int index, string? reason)
    {
        var b = Controls[index];
        var name = b.Text.TrimEnd(' ', '●');
        var text = reason is null ? name : name + " ●";
        if (b.Text != text) b.Text = text;
        b.AccessibleName = reason is null ? name : $"{name}, {reason}";
    }

    sealed class NavButton : FlatButton
    {
        public new bool Selected
        {
            get => base.Selected;
            set { base.Selected = value; Font = value ? Theme.Strong : Theme.Body; AccessibleDescription = value ? "Selected" : null; Invalidate(); }
        }

        public NavButton()
        {
            Kind = ButtonKind.Nav;
            AutoSize = true;
            Padding = new Padding(10, 6, 10, 10);
            Margin = new Padding(0, 0, 4, 0);
        }
    }
}

/// <summary>Status indicator: a colored dot plus text, so state never relies on color alone.</summary>
public sealed class StatusBadge : Control
{
    EngineState _state = EngineState.Stopped;
    string _detail = "";

    public StatusBadge()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        Font = Theme.Strong;
        TabStop = false;
        AccessibleRole = AccessibleRole.StatusBar;
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new BadgeAccessible(this);

    sealed class BadgeAccessible(StatusBadge owner) : ControlAccessibleObject(owner)
    {
        public override string? Name => owner.AccessibleName;
        public override string? Description => owner.AccessibleDescription;
        public override AccessibleRole Role => AccessibleRole.StaticText;
    }

    public void Set(EngineState state, string text, string detail)
    {
        _state = state; Text = text; _detail = detail;
        AccessibleName = $"Basalt status: {text}";
        AccessibleDescription = detail;
        var size = Measure();
        if (Size != size) Size = size; else Invalidate();
    }

    Size Measure()
    {
        var t = TextRenderer.MeasureText(Text, Theme.Strong);
        var d = string.IsNullOrEmpty(_detail) ? Size.Empty : TextRenderer.MeasureText(_detail, Theme.Small);
        int dot = LogicalToDeviceUnits(10), gap = LogicalToDeviceUnits(8), pad = LogicalToDeviceUnits(12);
        int text = Math.Min(Math.Max(t.Width, d.Width), LogicalToDeviceUnits(360)); // long native errors are ellipsized; Logs has them in full
        return new Size(pad + dot + gap + text + pad, Math.Max(LogicalToDeviceUnits(40), t.Height + d.Height + LogicalToDeviceUnits(8)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int dot = LogicalToDeviceUnits(10), gap = LogicalToDeviceUnits(8), pad = LogicalToDeviceUnits(12);
        var color = Theme.StateColor(_state);
        using (var bg = new SolidBrush(Color.FromArgb(Theme.Dark ? 40 : 28, color)))
        using (var path = Card.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(8)))
            g.FillPath(bg, path);
        var t = TextRenderer.MeasureText(Text, Theme.Strong);
        var d = string.IsNullOrEmpty(_detail) ? Size.Empty : TextRenderer.MeasureText(_detail, Theme.Small);
        int top = (Height - t.Height - d.Height) / 2;
        using (var b = new SolidBrush(color)) g.FillEllipse(b, pad, top + (t.Height - dot) / 2, dot, dot);
        TextRenderer.DrawText(g, Text, Theme.Strong, new Point(pad + dot + gap, top), Theme.Text, TextFormatFlags.NoPadding);
        if (d.Height > 0)
            TextRenderer.DrawText(g, _detail, Theme.Small, new Rectangle(pad + dot + gap, top + t.Height, Width - pad * 2 - dot - gap, d.Height),
                Theme.SubtleText, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}

/// <summary>On/off switch; a CheckBox that paints itself, with text that says what the current position means.</summary>
public sealed class ToggleSwitch : CheckBox
{
    public string OnText { get; init; } = "On";
    public string OffText { get; init; } = "Off";

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; // Standard is rendered natively in dark mode and skips OnPaint
        AutoSize = true;
        Cursor = Cursors.Hand;
        CheckedChanged += (_, _) => Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        int text = Math.Max(TextRenderer.MeasureText(OnText, Theme.Body).Width, TextRenderer.MeasureText(OffText, Theme.Body).Width);
        return new Size(LogicalToDeviceUnits(40 + 10 + 4) + text, LogicalToDeviceUnits(30));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Ui.EffectiveBack(this));
        int w = LogicalToDeviceUnits(40), h = LogicalToDeviceUnits(20), knob = LogicalToDeviceUnits(12), gap = (h - knob) / 2;
        var track = new Rectangle(1, (Height - h) / 2, w, h);
        using (var path = Card.Rounded(track, h / 2))
        {
            using var fill = new SolidBrush(Checked ? Theme.Accent : Theme.Field);
            using var edge = new Pen(Checked ? Theme.Accent : Theme.Idle);
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
        using (var dot = new SolidBrush(Checked ? Theme.AccentText : Theme.SubtleText))
            g.FillEllipse(dot, Checked ? track.Right - gap - knob : track.X + gap, track.Y + gap, knob, knob);
        var text = new Rectangle(track.Right + LogicalToDeviceUnits(10), 0, Width - track.Right - LogicalToDeviceUnits(10), Height);
        TextRenderer.DrawText(g, Checked ? OnText : OffText, Theme.Body, text, Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(Theme.Text) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(focus, text.X - 3, track.Y - 1, text.Width - 1 + 2, track.Height + 1);
        }
    }
}

/// <summary>A drop-down choice: what is shown and the native value it stands for (null: leave the setting out).</summary>
public sealed record Option(string Label, string? Value) { public override string ToString() => Label; }

/// <summary>A drop-down list with the same height, border and text inset as the text fields.</summary>
public sealed class DropDown : ComboBox
{
    const int WM_PAINT = 0x000F;

    public DropDown()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        ItemHeight = Ui.FieldHeight - 6; // the control adds its own border
        BackColor = Theme.Field;
        ForeColor = Theme.Text;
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
            Enabled ? Theme.Text : Theme.SubtleText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    /// <summary>Replaces the flat style's arrow block with a border and a chevron.</summary>
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WM_PAINT) return;
        using var g = Graphics.FromHwnd(Handle);
        int button = SystemInformation.VerticalScrollBarWidth + 2;
        using (var b = new SolidBrush(Theme.Field)) g.FillRectangle(b, Width - button, 1, button - 1, Height - 2);
        using (var pen = new Pen(Focused ? Theme.Accent : Theme.FieldBorder)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = LogicalToDeviceUnits(4), x = Width - button / 2f - 2, y = Height / 2f;
        using var chevron = new Pen(Theme.SubtleText, 1.4f);
        g.DrawLines(chevron, [new PointF(x - s, y - s / 2), new PointF(x, y + s / 2), new PointF(x + s, y - s / 2)]);
    }
}

/// <summary>A text or number box with inner spacing and a thin border that turns to the accent color while it has focus.</summary>
public sealed class FieldBox : Panel
{
    readonly Control _box;

    public FieldBox(Control box, int width)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        _box = box;
        bool multiline = box is TextBox { Multiline: true };
        if (box is TextBox t) t.BorderStyle = BorderStyle.None;
        else if (box is NumericUpDown n) n.BorderStyle = BorderStyle.None;
        box.BackColor = BackColor = Theme.Field;
        box.ForeColor = Theme.Text;
        Padding = multiline ? new Padding(8, 6, 2, 6) : box is NumericUpDown ? new Padding(8, 5, 2, 3) : new Padding(8, 6, 8, 4);
        Height = multiline ? box.Height + 12 : Ui.FieldHeight;
        Margin = Padding.Empty;
        box.Dock = DockStyle.Fill;
        if (width > 0) Width = width; else Dock = DockStyle.Fill;
        Controls.Add(box);
        Cursor = Cursors.IBeam;
        Click += (_, _) => box.Focus();
        box.Enter += (_, _) => Invalidate();
        box.Leave += (_, _) => Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var pen = new Pen(_box.ContainsFocus ? Theme.Accent : Theme.FieldBorder);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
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
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = AllowUserToResizeColumns = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = RowTemplate.Height = RowHeight;
        foreach (var (title, weight) in columns)
            Columns.Add(new DataGridViewTextBoxColumn { HeaderText = title, FillWeight = weight, MinimumWidth = 40, SortMode = DataGridViewColumnSortMode.NotSortable });
    }

    public static int RowHeight => Theme.Body.Height + 12;

    public object? SelectedTag => SelectedRows.Count > 0 ? SelectedRows[0].Tag : null;

    public void AddRow(object? tag, params string[] cells) => Rows[Rows.Add(cells)].Tag = tag;

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        bool header = e.RowIndex < 0;
        bool selected = _selectable && !header && (e.State & DataGridViewElementStates.Selected) != 0;
        var back = header ? Theme.Field : selected ? Theme.Selection : Theme.Card;
        var r = e.CellBounds;
        using (var b = new SolidBrush(back)) e.Graphics!.FillRectangle(b, r);
        if (!selected)
            using (var line = new Pen(Theme.Border)) e.Graphics.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        int pad = LogicalToDeviceUnits(10);
        TextRenderer.DrawText(e.Graphics, e.FormattedValue?.ToString(), Theme.Body, new Rectangle(r.X + pad, r.Y, r.Width - pad, r.Height - 1),
            header ? Theme.SubtleText : Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Rows.Count == 0)
            TextRenderer.DrawText(e.Graphics, EmptyText, Theme.Body, new Rectangle(LogicalToDeviceUnits(10), ColumnHeadersHeight, Width, RowHeight), Theme.SubtleText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
