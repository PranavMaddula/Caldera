using System.Runtime.InteropServices;

namespace Caldera;

/// <summary>Opt-in Windows conveniences: the per-user Startup shortcut, and keeping the PC awake while serving.</summary>
public static class DesktopIntegration
{
    static string StartupShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Caldera.lnk");

    public static bool StartsWithWindows => File.Exists(StartupShortcut);

    public static void SetStartWithWindows(bool on)
    {
        if (on) WriteShortcut(StartupShortcut, Environment.ProcessPath!);
        else File.Delete(StartupShortcut);
    }

    public static void WriteShortcut(string shortcut, string target)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(shortcut);
        link.TargetPath = target;
        link.WorkingDirectory = Path.GetDirectoryName(target);
        link.Description = "Caldera";
        link.Save();
    }

    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    static bool _awake;

    /// <summary>The request belongs to the calling thread, so always call this from the UI thread.</summary>
    public static void KeepAwake(bool on)
    {
        if (on == _awake) return;
        if (SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous) != 0) _awake = on;
    }
}
