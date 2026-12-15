namespace Caldera;

/// <summary>
/// A handful of Windows 11-like colors and fonts on top of the native WinForms color mode. Not a styling system.
/// The mode is read once, on first use: asking Windows for it on every paint is slow, and a window cannot change it halfway.
/// </summary>
public static class Theme
{
    static Theme() { } // makes "first use" exact, so it is never before Program sets the color mode

    public static readonly bool Dark = Application.IsDarkModeEnabled;

    public static readonly Color Window = Dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
    public static readonly Color Card = Dark ? Color.FromArgb(43, 43, 43) : Color.White;
    public static readonly Color Border = Dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(229, 229, 229);
    public static readonly Color Field = Dark ? Color.FromArgb(36, 36, 36) : Color.FromArgb(250, 250, 250);
    public static readonly Color FieldBorder = Dark ? Color.FromArgb(90, 90, 90) : Color.FromArgb(190, 190, 190);
    public static readonly Color Control = Dark ? Color.FromArgb(55, 55, 55) : Color.FromArgb(251, 251, 251);
    public static readonly Color ControlHover = Dark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(236, 236, 236);
    public static readonly Color ControlPressed = Dark ? Color.FromArgb(50, 50, 50) : Color.FromArgb(224, 224, 224);
    public static readonly Color ControlBorder = Dark ? Color.FromArgb(75, 75, 75) : Color.FromArgb(214, 214, 214);
    public static readonly Color Segment = Dark ? Color.FromArgb(62, 62, 62) : Color.White;
    public static readonly Color Selection = Dark ? Color.FromArgb(38, 66, 84) : Color.FromArgb(214, 232, 248);
    public static readonly Color Text = Dark ? Color.FromArgb(240, 240, 240) : Color.FromArgb(27, 27, 27);
    public static readonly Color SubtleText = Dark ? Color.FromArgb(170, 170, 170) : Color.FromArgb(96, 96, 96);
    public static readonly Color DisabledText = Dark ? Color.FromArgb(118, 118, 118) : Color.FromArgb(150, 150, 150);
    public static readonly Color Accent = Dark ? Color.FromArgb(76, 194, 255) : Color.FromArgb(0, 103, 192);
    public static readonly Color AccentText = Dark ? Color.Black : Color.White;
    public static readonly Color Good = Dark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(15, 123, 15);
    public static readonly Color Busy = Dark ? Color.FromArgb(255, 205, 96) : Color.FromArgb(157, 93, 0);
    public static readonly Color Bad = Dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
    public static readonly Color Idle = Dark ? Color.FromArgb(140, 140, 140) : Color.FromArgb(138, 138, 138);

    static readonly string Family = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    static readonly string DisplayFamily = FontExists("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";

    public static readonly Font Body = new(Family, 9.75f);
    public static readonly Font Small = new(Family, 8.75f);
    public static readonly Font Strong = new(Family, 9.75f, FontStyle.Bold);
    public static readonly Font Section = new(DisplayFamily, 11.5f, FontStyle.Bold);
    public static readonly Font Status = new(DisplayFamily, 13f, FontStyle.Bold);
    public static readonly Font Metric = new(DisplayFamily, 17f, FontStyle.Bold);
    public static readonly Font Mono = new(FontExists("Cascadia Mono") ? "Cascadia Mono" : "Consolas", 9f);
    public static readonly Font Icons = new(FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets", 10f);

    static bool FontExists(string name)
    {
        using var f = new Font(name, 10f);
        return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    public static Color StateColor(EngineState s) => s switch
    {
        EngineState.Ready => Good,
        EngineState.Starting or EngineState.Loading or EngineState.Busy or EngineState.Stopping => Busy,
        EngineState.Error => Bad,
        _ => Idle,
    };
}
