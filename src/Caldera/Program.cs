namespace Caldera;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\Caldera-" + Environment.UserName, out bool first);
        if (!first)
        {
            MessageBox.Show("Caldera is already running. Open it from the notification area.", "Caldera", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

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

        Application.Run(new MainForm(store, mockEngine: args.Contains("--mock-engine"), startMinimized: store.Settings.StartMinimized || args.Contains("--minimized")));
    }

    static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
