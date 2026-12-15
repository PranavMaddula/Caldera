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
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);

        var store = new AppStore(Arg(args, "--data-dir"));
        store.Load();

        Application.SetColorMode(store.Settings.Appearance switch
        {
            "Dark" => SystemColorMode.Dark,
            "Light" => SystemColorMode.Classic,
            _ => SystemColorMode.System,
        });
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.Body);

        var form = new MainForm(store, mockEngine: args.Contains("--mock-engine"), startMinimized: store.Settings.StartMinimized || args.Contains("--minimized"));
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => { if (form.IsHandleCreated) form.BeginInvoke(form.ShowFromTray); }, null, Timeout.Infinite, executeOnlyOnce: false);
        Application.Run(form);
    }

    static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
