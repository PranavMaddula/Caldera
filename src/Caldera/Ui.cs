using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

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
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 4, 14, 4),
            Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(0, 32),
        };
        SetKind(b, kind);
        return b;
    }

    public static void SetKind(FlatButton b, ButtonKind kind)
    {
        b.Kind = kind;
        b.Font = kind is ButtonKind.Primary ? Theme.Strong : Theme.Body;
    }

    /// <summary>An icon-only button (Segoe Fluent Icons glyph) with an accessible name and tooltip.</summary>
    public static FlatButton Icon(string glyph, string name, ToolTip tips)
    {
        var b = new FlatButton
        {
            Kind = ButtonKind.Icon, Text = glyph, Font = Theme.Icons, Size = new Size(30, 30), Margin = new Padding(4, 0, 0, 0), AccessibleName = name,
        };
        tips.SetToolTip(b, name);
        return b;
    }

    /// <summary>Common height of text boxes and drop-downs (at 100% scaling), so rows of fields line up.</summary>
    public const int FieldHeight = 30, FieldRadius = 4;

    /// <summary>
    /// Every window: the app's colors, a title bar that belongs to the page below it, and display scaling from 100% sizes.
    /// Call it first and ResumeLayout once all controls are added: that is when Windows Forms scales them, and it does so only once.
    /// </summary>
    public static void Prepare(Form f)
    {
        f.SuspendLayout();
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.AutoScaleDimensions = new SizeF(96, 96);
        f.BackColor = Theme.Window;
        f.ForeColor = Theme.Text;
        f.Icon = AppIcon();
        f.HandleCreated += (_, _) => Native.SetCaptionColor(f.Handle, Theme.Window);
    }

    /// <summary>A filled, rounded rectangle with a 1px edge.</summary>
    public static void Box(Graphics g, Rectangle bounds, int radius, Color fill, Color edge)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Card.Rounded(new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1), radius);
        using var b = new SolidBrush(fill);
        using var pen = new Pen(edge);
        g.FillPath(b, path);
        g.DrawPath(pen, path);
        g.SmoothingMode = mode;
    }

    public static void FocusRing(Graphics g, Rectangle bounds, int radius)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Card.Rounded(new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3), radius);
        using var pen = new Pen(Theme.Text, 2);
        g.DrawPath(pen, path);
    }

    /// <summary>Applies a control's size limits, which layout expects a preferred size to respect.</summary>
    public static Size Constrain(Control c, int width, int height)
    {
        Size min = c.MinimumSize, max = c.MaximumSize;
        if (max.Width > 0) width = Math.Min(width, max.Width);
        if (max.Height > 0) height = Math.Min(height, max.Height);
        return new Size(Math.Max(width, min.Width), Math.Max(height, min.Height));
    }

    /// <summary>Wraps a text box in a bordered field with inner spacing. Width 0 fills the cell.</summary>
    public static FieldBox Framed(TextBox t, int width = 0) => new(t, width);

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

    public static Color Blend(Color a, Color b, double amountOfB) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * amountOfB), (int)(a.G + (b.G - a.G) * amountOfB), (int)(a.B + (b.B - a.B) * amountOfB));

    public static Label Label(string text, Font? font = null, Color? color = null) => new TextLabel
    {
        Text = text, AutoSize = true, Font = font ?? Theme.Body, ForeColor = color ?? Theme.Text,
        Margin = new Padding(0, 0, 0, 0),
    };

    /// <summary>The title of a card.</summary>
    public static Label Heading(string text)
    {
        var l = Label(text, Theme.Section);
        l.Margin = new Padding(0, 0, 0, 8);
        return l;
    }

    public static Label FieldLabel(string text) => new TextLabel
    {
        Text = text, AutoSize = true, ForeColor = Theme.SubtleText, Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 12, 6),
    };

    /// <summary>Puts a label level with the first line of the field beside it, however tall that field is.</summary>
    public static Label BesideField(Label label, int fieldMargin, int left = 0)
    {
        label.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        label.Margin = new Padding(left, fieldMargin + 6, 12, 0);
        return label;
    }

    public static FlatButton Link(string text, Action onClick)
    {
        var l = new FlatButton
        {
            Kind = ButtonKind.Link, Text = text, Font = Theme.Body, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 2, 0, 2), Margin = new Padding(0, 2, 16, 2),
        };
        l.Click += (_, _) => onClick();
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

    /// <summary>A menu in the app's own colors. Only menus with items that can be ticked keep the space for a checkmark.</summary>
    public static ContextMenuStrip Menu(bool ticks = false)
    {
        var m = new ContextMenuStrip { Renderer = new MenuRenderer(), Font = Theme.Body, BackColor = Theme.Card, ForeColor = Theme.Text, ShowImageMargin = false, ShowCheckMargin = ticks };
        m.Padding = new Padding(2, 4, 2, 4);
        m.ItemAdded += (_, e) => { if (e.Item is ToolStripMenuItem) e.Item.Padding = new Padding(0, 4, 0, 4); };
        m.HandleCreated += (_, _) => Native.RoundMenu(m.Handle, Theme.ControlBorder);
        return m;
    }

    /// <summary>Shows a message with one button.</summary>
    public static void Tell(IWin32Window? owner, string title, string text) => Ask(owner, title, text, 0, "OK");

    /// <summary>
    /// Asks with buttons that name what they do (Windows draws its own message boxes light in every theme).
    /// The first one is the main action; the last one is also Esc and the close button. Returns the index of the choice.
    /// </summary>
    public static int Ask(IWin32Window? owner, string title, string text, int focus, params string[] buttons)
    {
        var l = Label(text);
        l.MaximumSize = new Size(440, 0);
        l.MinimumSize = new Size(260, 0);
        return Dialog(owner, title, l, focus, buttons);
    }

    /// <summary>A small window around any content. With focus -1 the content gets the keyboard, not a button.</summary>
    public static int Dialog(IWin32Window? owner, string title, Control content, int focus, params string[] buttons)
    {
        using var f = new Form
        {
            Text = title, AccessibleDescription = content is Label ? content.Text : null, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = owner is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(20, 16, 20, 16),
        };
        Prepare(f);
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        content.Margin = new Padding(0, 0, 0, 18);
        t.Controls.Add(content);
        int choice = buttons.Length - 1;
        var all = buttons.Select((text, i) =>
        {
            var b = i == 0 ? Primary(text) : Secondary(text);
            b.MinimumSize = new Size(76, 32);
            if (i == buttons.Length - 1) b.Margin = Padding.Empty;
            b.Click += (_, _) => { choice = i; f.Close(); };
            return b;
        }).ToArray();
        var row = Row(all);
        row.Anchor = AnchorStyles.Right;
        t.Controls.Add(row);
        f.Controls.Add(t);
        f.AcceptButton = all[0];
        f.CancelButton = all[^1];
        f.ResumeLayout();
        if (focus >= 0) f.ActiveControl = all[focus];
        f.ShowDialog(owner);
        return choice;
    }

    /// <summary>Opens a menu below a button; icon buttons sit at the right edge, so theirs line up on the right.</summary>
    public static void DropMenu(ContextMenuStrip menu, FlatButton button) =>
        menu.Show(button, button.Kind == ButtonKind.Icon ? new Point(button.Width, button.Height + 2) : new Point(0, button.Height + 2),
            button.Kind == ButtonKind.Icon ? ToolStripDropDownDirection.BelowLeft : ToolStripDropDownDirection.BelowRight);

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Tell(Form.ActiveForm, "Could Not Open It", $"{target}\n\n{e.Message}"); }
    }

    /// <summary>Opens a config in the program for .json files. Any other file goes to Notepad, so a path from an imported profile cannot run something.</summary>
    public static void OpenConfig(string file)
    {
        if (Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase)) Open(file);
        else Process.Start("notepad.exe", [file])?.Dispose();
    }

    public static void OpenFolderSelecting(string file)
    {
        try { Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose(); } catch { }
    }

    /// <summary>Short confirmations of things that otherwise leave no trace on screen; the main window shows them.</summary>
    public static Action<string>? Notice { get; set; }

    /// <summary>Copies and confirms it, also on the icon button that was clicked. A secret stays out of the Windows clipboard history and its cloud sync.</summary>
    public static async void Copy(string text, string what, FlatButton? icon = null, bool secret = false)
    {
        var data = new DataObject();
        data.SetText(text);
        if (secret) data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream([1]));
        try { Clipboard.SetDataObject(data, copy: true); }
        catch (ExternalException) { Notice?.Invoke("Not copied: another program is using the clipboard"); return; }
        Notice?.Invoke("Copied " + what);
        if (icon is null || icon.Text == Check) return;
        var glyph = icon.Text;
        icon.Text = Check;
        await Task.Delay(1200);
        icon.Text = glyph;
    }

    const string Check = "\uE73E";

    static readonly Dictionary<EngineState, Icon> Icons = [];
    static readonly Icon Plain = DrawIcon(null);

    /// <summary>App/tray icon drawn at runtime: an ember-colored caldera on a dark tile, with a state dot.</summary>
    public static Icon AppIcon(EngineState? state = null)
    {
        if (state is not { } s) return Plain;
        if (!Icons.TryGetValue(s, out var icon)) Icons[s] = icon = DrawIcon(s);
        return icon;
    }

    static Icon DrawIcon(EngineState? state)
    {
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
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }
}

/// <summary>Flat menu items with a rounded highlight, matching the buttons.</summary>
sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.Card);
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { } // Windows draws it, see Native.RoundMenu
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item.Selected && e.Item.Enabled)
            Ui.Box(e.Graphics, new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height), e.ToolStrip!.LogicalToDeviceUnits(4), Theme.ControlHover, Theme.ControlHover);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Text : Theme.DisabledText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
        TextRenderer.DrawText(e.Graphics, "\uE73E", Theme.Icons, new Rectangle(0, 0, e.ImageRectangle.Right + e.ImageRectangle.X, e.Item.Height), Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.SubtleText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, 0, e.Item.Height / 2, e.Item.Width, e.Item.Height / 2);
    }
}

/// <summary>The few Win32 calls WinForms has no wrapper for.</summary>
static class Native
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, ref Point l);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);
    [DllImport("kernel32.dll")] public static extern uint SetErrorMode(uint mode);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Back from the taskbar to the size it had, maximized or not.</summary>
    public static void Restore(IntPtr window) => ShowWindow(window, 9);

    /// <summary>Windows 11 title bar color; other versions ignore the call.</summary>
    public static void SetCaptionColor(IntPtr window, Color c)
    {
        int value = ColorTranslator.ToWin32(c);
        DwmSetWindowAttribute(window, 35, ref value, sizeof(int));
    }

    /// <summary>The small rounded corners and thin edge of Windows 11 menus.</summary>
    public static void RoundMenu(IntPtr window, Color edge)
    {
        int corners = 3, value = ColorTranslator.ToWin32(edge);
        DwmSetWindowAttribute(window, 33, ref corners, sizeof(int));
        DwmSetWindowAttribute(window, 34, ref value, sizeof(int));
    }
}
