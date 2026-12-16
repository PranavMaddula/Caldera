using System.Text.Json;
using System.Text.Json.Serialization;

namespace Caldera;

public enum ProfileMode { Gui, Json }

/// <summary>Native settings exposed by the GUI builder. Null means "omit and use the upstream default".</summary>
public sealed class GuiSettings
{
    // Common
    public int? MaxContext { get; set; }
    public string? Kv { get; set; }
    public int? RamReserveMib { get; set; }
    public int? VramReserveMib { get; set; }
    public int? Spec { get; set; }
    public bool Lazy { get; set; }
    public int? IdleUnloadSeconds { get; set; } = 900;
    public string? Alias { get; set; }
    public bool PersistTotals { get; set; }

    // Advanced
    public int? MaxRunning { get; set; }
    public int? Gpu { get; set; }
    public string? PleIo { get; set; }
    public string? Drafter { get; set; }
    public string? ExpertCache { get; set; }
    public int? ConversationCacheMib { get; set; }
    public double? ResidentBudgetGib { get; set; }
    public int? PoolWorkers { get; set; }
    public string? Vision { get; set; }
    public string? ReasoningEffort { get; set; }
    public bool FitMaxTokens { get; set; }
    public int? MinFreeVramMib { get; set; }
    public bool Debug { get; set; }
    public bool RequestLines { get; set; }

    public GuiSettings Clone() => (GuiSettings)MemberwiseClone();

    /// <summary>Upstream defaults: every override removed, including the convenience idle timeout.</summary>
    public static GuiSettings UpstreamDefaults() => new() { IdleUnloadSeconds = null };
}

public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "New Profile";
    public bool Favorite { get; set; }
    public string? Notes { get; set; }
    public ProfileMode Mode { get; set; } = ProfileMode.Gui;
    public string? ModelPath { get; set; }
    public string? JsonPath { get; set; }
    public GuiSettings Gui { get; set; } = new();

    public Profile Clone()
    {
        var p = (Profile)MemberwiseClone();
        p.Gui = Gui.Clone();
        return p;
    }
}

/// <summary>What Basalt 0.8.0 and newer report about a model, remembered for the Profile tab.</summary>
public sealed record ModelInfo(List<string> Kv, string? DefaultKv, string? DefaultEffort);

public sealed class Settings
{
    public string? EnginePath { get; set; }
    public string? WorkingDirOverride { get; set; }
    public string? PythonPath { get; set; }
    public List<string> ExtraPathDirs { get; set; } = [];
    public int Port { get; set; } = 8080;
    public string? LibraryRoot { get; set; }
    public string? LastProfileId { get; set; }
    public string Appearance { get; set; } = "System"; // System | Light | Dark
    public int[]? WindowBounds { get; set; }           // x, y, w, h
    public bool WindowMaximized { get; set; }
    public int[]? CompactPosition { get; set; }        // x, y
    public Dictionary<string, List<string>> ModelEfforts { get; set; } = []; // model path -> reasoning levels Basalt reported when it last ran
    public Dictionary<string, ModelInfo> Models { get; set; } = []; // the same, for KV cache types and defaults

    // Opt-in desktop behavior, all off by default. "Start with Windows" is the Startup shortcut itself, not a setting.
    public bool StartBasaltOnOpen { get; set; }
    public bool StartMinimized { get; set; }
    public bool PreventSleep { get; set; }
    public bool CheckBasaltUpdates { get; set; }
}

/// <summary>Exported preferences. Never holds the API key, the engine selection or the launch environment.</summary>
public sealed class Backup
{
    public int CalderaBackup { get; set; }
    public Settings? Settings { get; set; }
    public List<Profile>? Profiles { get; set; }
}

/// <summary>Plain JSON files under %LOCALAPPDATA%\Caldera. Saved on explicit changes only.</summary>
public sealed class AppStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Root { get; }
    public string SettingsPath => Path.Combine(Root, "settings.json");
    public string ProfilesPath => Path.Combine(Root, "profiles.json");
    public string KeyPath => Path.Combine(Root, "api-key.txt");
    public string LaunchDir => Path.Combine(Root, "launch");

    public Settings Settings { get; private set; } = new();
    public List<Profile> Profiles { get; private set; } = [];

    /// <summary>Damaged files met while loading, shown to the user once; the defaults are used instead.</summary>
    public List<string> LoadErrors { get; } = [];

    public AppStore(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Caldera");
    }

    /// <summary>Throws an IOException or UnauthorizedAccessException when a file is there but cannot be opened: starting with defaults would replace it.</summary>
    public void Load()
    {
        Directory.CreateDirectory(Root);
        Settings = Read<Settings>(SettingsPath) ?? new Settings();
        Settings.ExtraPathDirs ??= [];
        Settings.ModelEfforts ??= [];
        Settings.Models ??= [];
        Profiles = Read<List<Profile>>(ProfilesPath) ?? [];
        Repair(Profiles);
    }

    /// <summary>Fills what an edited or imported file may lack. The ID names the launch file, so only plain, unique ones are kept.</summary>
    static void Repair(List<Profile> profiles)
    {
        profiles.RemoveAll(p => p is null);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in profiles)
        {
            p.Gui ??= new GuiSettings();
            if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Profile";
            if (string.IsNullOrEmpty(p.Id) || !p.Id.All(char.IsAsciiLetterOrDigit) || !seen.Add(p.Id)) p.Id = new Profile().Id;
        }
    }

    T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        try { return JsonSerializer.Deserialize<T>(text, Json); }
        catch (JsonException e)
        {
            var kept = path + ".damaged";
            File.Copy(path, kept, overwrite: true);
            LoadErrors.Add($"{Path.GetFileName(path)} is damaged, so defaults are in use. The old file was kept as {Path.GetFileName(kept)}.\n\n{e.Message}");
            return null;
        }
    }

    public void SaveSettings() => WriteAtomic(SettingsPath, JsonSerializer.Serialize(Settings, Json));
    public void SaveProfiles() => WriteAtomic(ProfilesPath, JsonSerializer.Serialize(Profiles, Json));

    public static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var f = File.Create(tmp))
        {
            f.Write(System.Text.Encoding.UTF8.GetBytes(text)); // no BOM: Basalt rejects one in config files
            f.Flush(flushToDisk: true); // before the rename, so a power cut cannot leave an empty file
        }
        File.Move(tmp, path, overwrite: true);
    }

    public string LaunchConfigPath(Profile p) => Path.Combine(LaunchDir, p.Id + ".json");

    // ---- Export and import ----

    public string ExportBackup()
    {
        var s = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(Settings, Json), Json)!;
        s.EnginePath = s.WorkingDirOverride = s.PythonPath = null;
        s.ExtraPathDirs = [];
        s.WindowBounds = s.CompactPosition = null;
        s.ModelEfforts = [];
        s.Models = [];
        return JsonSerializer.Serialize(new Backup { CalderaBackup = 1, Settings = s, Profiles = Profiles }, Json);
    }

    /// <summary>Replaces preferences and profiles; keeps this PC's API key, engine selection, launch environment and window placement.</summary>
    public void ImportBackup(string json)
    {
        var b = JsonSerializer.Deserialize<Backup>(json, Json);
        if (b is not { CalderaBackup: 1, Settings: { } s, Profiles: { } profiles }) throw new JsonException("This is not a Caldera preferences file.");
        Repair(profiles);
        if (profiles.Count == 0) throw new JsonException("The file has no profiles.");
        if (s.Port is < 1 or > 65535) throw new JsonException($"The port {s.Port} is not valid.");
        s.EnginePath = Settings.EnginePath;
        s.WorkingDirOverride = Settings.WorkingDirOverride;
        s.PythonPath = Settings.PythonPath;
        s.ExtraPathDirs = Settings.ExtraPathDirs;
        s.WindowBounds = Settings.WindowBounds;
        s.WindowMaximized = Settings.WindowMaximized;
        s.CompactPosition = Settings.CompactPosition;
        s.ModelEfforts = Settings.ModelEfforts;
        s.Models = Settings.Models;
        Settings = s;
        Profiles = profiles;
        SaveSettings();
        SaveProfiles();
    }

    // ---- API key ----

    /// <summary>Returns the persistent key (the file's first line, as Basalt reads it), generating one on first use.</summary>
    public string GetOrCreateApiKey()
    {
        if (File.Exists(KeyPath) && File.ReadLines(KeyPath).FirstOrDefault()?.Trim() is { Length: > 0 } existing) return existing;
        var key = "cal-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        WriteAtomic(KeyPath, key + "\n");
        return key;
    }

    public void SetApiKey(string key)
    {
        var err = ValidateKey(key);
        if (err is not null) throw new ArgumentException(err);
        WriteAtomic(KeyPath, key.Trim() + "\n");
    }

    /// <summary>Null when acceptable; otherwise the reason.</summary>
    public static string? ValidateKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "The API key cannot be blank.";
        if (key.Trim().Contains('\n') || key.Trim().Contains('\r')) return "The API key must be a single line.";
        return null;
    }
}
