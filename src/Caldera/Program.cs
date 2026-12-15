// Windows' own DLLs come from System32 only, not from a file placed beside a portable copy.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace Caldera;

static class Program
{
    static readonly string ShowEvent = @"Local\Caldera-show-" + Environment.UserName;

    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\Caldera-" + Environment.UserName, out bool first);
        if (!first)
        {
            // Opening Caldera again brings up the window that is already there.
            Native.AllowSetForegroundWindow(-1);
            if (EventWaitHandle.TryOpenExisting(ShowEvent, out var running)) running.Set();
            return;
        }
        // Basalt inherits this: with a DLL missing it ends at once, with a code Caldera explains, and does not wait behind a Windows message box.
        Native.SetErrorMode(1); // SEM_FAILCRITICALERRORS
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);

        var store = new AppStore(Arg(args, "--data-dir"));
        string? problem = null;
        try { store.Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = e.Message; }

        Application.SetColorMode(store.Settings.Appearance switch
        {
            "Dark" => SystemColorMode.Dark,
            "Light" => SystemColorMode.Classic,
            _ => SystemColorMode.System,
        });
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.Body);
        Application.ThreadException += (_, e) => Report(store, e.Exception);
        if (problem is not null)
        {
            Ui.Tell(null, "Caldera Cannot Open Its Settings", $"{problem}\n\nNothing was changed. Close the program that uses the file, or check access to {store.Root}, then open Caldera again.");
            return;
        }

        var form = new MainForm(store, mockEngine: args.Contains("--mock-engine"), startMinimized: store.Settings.StartMinimized || args.Contains("--minimized"));
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => form.Post(form.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
        Application.Run(form);
    }

    static bool _reporting;

    /// <summary>An unexpected error in one action must not take the app, and with it Basalt, down.</summary>
    static void Report(AppStore store, Exception e)
    {
        if (_reporting) return; // one message at a time, also when the error repeats with every repaint
        _reporting = true;
        var details = Path.Combine(store.Root, "error.txt");
        try { File.WriteAllText(details, $"{DateTime.Now:u} Caldera {typeof(Program).Assembly.GetName().Version?.ToString(3)}\n{e}"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        try { Ui.Tell(Form.ActiveForm, "That Did Not Work", $"{e.Message}\n\nCaldera is still running. Details are in {details}."); }
        finally { _reporting = false; }
    }

    static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
