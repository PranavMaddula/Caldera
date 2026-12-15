using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Caldera;

/// <summary>Small factory helpers so every screen uses the same spacing, fonts and button styles.</summary>
public static class Ui
{
    public static FlatButton Primary(string text) => Styled(text, ButtonKind.Primary);
    public static FlatButton Secondary(string text) => Styled(text, ButtonKind.Secondary);

    static FlatButton Styled(string text, ButtonKind kind)
    {
        var b = new FlatButton
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 4, 12, 4),
            Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(0, 32),
        };
        SetKind(b, kind);
        return b;
    }

    public static void SetKind(FlatButton b, ButtonKind kind)
    {
        b.Kind = kind;
        b.Font = kind is ButtonKind.Primary or ButtonKind.Danger ? Theme.Strong : Theme.Body;
    }

    /// <summary>An icon-only button (Segoe Fluent Icons glyph) with an accessible name and tooltip.</summary>
    public static FlatButton Icon(string glyph, string name, ToolTip tips)
    {
        var b = new FlatButton
        {
            Kind = ButtonKind.Icon, Text = glyph, Font = Theme.Icons, Size = new Size(30, 28), Margin = new Padding(4, 0, 0, 0), AccessibleName = name,
        };
        tips.SetToolTip(b, name);
        return b;
    }

    /// <summary>Common height of text boxes and drop-downs, so rows of fields line up.</summary>
    public static int FieldHeight => Theme.Body.Height + 12;

    /// <summary>Wraps a text or number box in a bordered field with inner spacing. Width 0 fills the cell.</summary>
    public static FieldBox Framed(Control t, int width = 0) => new(t, width);

    /// <summary>The first opaque background up the parent chain (the window, or the card a control sits on).</summary>
    public static Color EffectiveBack(Control c)
    {
        for (var p = c.Parent; p is not null; p = p.Parent)
            if (p.BackColor.A == 255) return p.BackColor;
        return Theme.Window;
    }

    /// <summary>Runs an update with layout held back in every container under root, so each is arranged once at the end.</summary>
    public static void Batch(Control root, Action update)
    {
        var all = new List<Control>();
        void Collect(Control c) { all.Add(c); foreach (Control child in c.Controls) if (child.HasChildren) Collect(child); }
        Collect(root);
        foreach (var c in all) c.SuspendLayout();
        try { update(); }
        finally { for (int i = all.Count - 1; i >= 0; i--) all[i].ResumeLayout(); } // innermost first
    }

    public static Color Shade(Color c, int delta) =>
        Color.FromArgb(c.A, Math.Clamp(c.R + delta, 0, 255), Math.Clamp(c.G + delta, 0, 255), Math.Clamp(c.B + delta, 0, 255));

    public static Label Label(string text, Font? font = null, Color? color = null) => new()
    {
        Text = text, AutoSize = true, Font = font ?? Theme.Body, ForeColor = color ?? Theme.Text,
        Margin = new Padding(0, 0, 0, 0),
    };

    public static Label FieldLabel(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Theme.SubtleText, Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 12, 6),
    };

    public static LinkLabel Link(string text, Action onClick)
    {
        var l = new LinkLabel
        {
            Text = text, AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, VisitedLinkColor = Theme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline, Margin = new Padding(0, 4, 16, 4),
        };
        l.LinkClicked += (_, _) => onClick();
        return l;
    }

    public static TableLayoutPanel Grid(int columns, params float[] percentOrAuto)
    {
        var t = new TableLayoutPanel { ColumnCount = columns, AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty, Padding = Padding.Empty };
        for (int i = 0; i < columns; i++)
            t.ColumnStyles.Add(i < percentOrAuto.Length && percentOrAuto[i] > 0 ? new ColumnStyle(SizeType.Percent, percentOrAuto[i]) : new ColumnStyle(SizeType.AutoSize));
        return t;
    }

    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
        f.Controls.AddRange(controls);
        return f;
    }

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { MessageBox.Show($"Could not open {target}\n\n{e.Message}", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    public static void OpenFolderSelecting(string file)
    {
        try { Process.Start("explorer.exe", $"/select,\"{file}\""); } catch { }
    }

    public static void Copy(string text, Control? feedbackTarget = null, ToolTip? tips = null)
    {
        try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.ExternalException) { return; }
        if (feedbackTarget is not null && tips is not null)
            tips.Show("Copied", feedbackTarget, feedbackTarget.Width / 2, -feedbackTarget.Height, 1200);
    }

    static readonly Dictionary<EngineState, Icon> Icons = [];

    /// <summary>App/tray icon drawn at runtime: an ember-colored caldera on a dark tile, with a state dot.</summary>
    public static Icon AppIcon(EngineState? state = null)
    {
        var key = state ?? EngineState.Stopped;
        if (state is not null && Icons.TryGetValue(key, out var cached)) return cached;
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var tile = Card.Rounded(new Rectangle(1, 1, 29, 29), 7))
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(52, 46, 44), Color.FromArgb(24, 22, 22), 90f))
                g.FillPath(bg, tile);
            using (var ember = new LinearGradientBrush(new Rectangle(0, 8, 32, 20), Color.FromArgb(255, 170, 60), Color.FromArgb(226, 72, 30), 90f))
            {
                var pts = new[] { new PointF(4, 25), new PointF(11, 10), new PointF(14, 14), new PointF(18, 14), new PointF(21, 10), new PointF(28, 25) };
                g.FillPolygon(ember, pts);
            }
            using (var glow = new SolidBrush(Color.FromArgb(255, 226, 150))) g.FillEllipse(glow, 13, 12, 6, 4);
            if (state is not null)
            {
                var c = state switch
                {
                    EngineState.Ready or EngineState.Busy => Color.FromArgb(108, 203, 95),
                    EngineState.Starting or EngineState.Loading or EngineState.Stopping => Color.FromArgb(252, 200, 0),
                    EngineState.Unloaded => Color.FromArgb(120, 170, 255),
                    EngineState.Error => Color.FromArgb(240, 80, 70),
                    _ => Color.Empty,
                };
                if (c != Color.Empty)
                {
                    using var ring = new SolidBrush(Color.FromArgb(24, 22, 22));
                    using var dot = new SolidBrush(c);
                    g.FillEllipse(ring, 19, 19, 13, 13);
                    g.FillEllipse(dot, 21, 21, 9, 9);
                }
            }
        }
        var icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
        if (state is not null) Icons[key] = icon;
        return icon;
    }
}
