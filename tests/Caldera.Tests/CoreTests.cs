using System.Text.Json.Nodes;
using Caldera;
using Xunit;

public class NativeConfigTests
{
    static JsonNode Gen(Profile p) => JsonNode.Parse(NativeConfig.Generate(p))!;

    [Fact]
    public void Defaults_write_model_idle_unload_and_totals_off_only()
    {
        var j = Gen(new Profile { ModelPath = @"D:\Models\a.basalt" });
        Assert.Equal(2, (int)j["version"]!);
        var model = j["models"]![0]!.AsObject();
        Assert.Equal(@"D:\Models\a.basalt", (string)model["model"]!);
        Assert.Equal(900, (int)model["idle-unload"]!);
        Assert.Equal(2, model.Count);
        Assert.Null(j["engine"]);
        Assert.Equal("off", (string)j["server"]!["totals-file"]!);
    }

    [Fact]
    public void Persist_totals_omits_totals_file_and_reset_removes_idle_timeout()
    {
        var p = new Profile { ModelPath = "m.basalt", Gui = GuiSettings.UpstreamDefaults() };
        p.Gui.PersistTotals = true;
        var j = Gen(p);
        Assert.Null(j["server"]);
        Assert.Null(j["models"]![0]!["idle-unload"]);
    }

    [Fact]
    public void Settings_go_to_their_native_blocks_with_native_types()
    {
        var p = new Profile { ModelPath = "m.basalt" };
        p.Gui.MaxContext = 32768; p.Gui.Kv = "int8"; p.Gui.Spec = 0; p.Gui.ExpertCache = "120"; p.Gui.ResidentBudgetGib = 12.5;
        p.Gui.Gpu = 0; p.Gui.Alias = " local "; p.Gui.Lazy = true; p.Gui.FitMaxTokens = true; p.Gui.ReasoningEffort = "low";
        var j = Gen(p);
        var e = j["engine"]!;
        Assert.Equal(32768, (int)e["max-context"]!);
        Assert.Equal("int8", (string)e["kv"]!);
        Assert.Equal(0, (int)e["spec"]!);                  // explicit zero is preserved
        Assert.Equal(120, (int)e["expert-cache"]!);         // counts as numbers
        Assert.Equal(12.5, (double)e["resident-budget-gib"]!);
        var m = j["models"]![0]!;
        Assert.Equal("0", (string)m["gpu"]!);
        Assert.Equal("local", (string)m["alias"]!);
        Assert.True((bool)m["fit-max-tokens"]!);
        Assert.Equal("low", (string)m["reasoning-effort"]!);
        Assert.True((bool)j["server"]!["lazy"]!);
    }

    [Fact]
    public void Launch_arguments_use_cli_overrides_and_key_file_never_the_key()
    {
        var l = new NativeConfig.Launch(@"C:\b\bin\basalt.exe", @"C:\b", @"C:\cfg dir\p.json", null, [@"C:\cuda"], 8181, @"C:\data\api-key.txt", false);
        Assert.Equal(["serve", "--config", @"C:\cfg dir\p.json", "--host", "0.0.0.0", "--port", "8181", "--api-key-file", @"C:\data\api-key.txt"], l.Arguments);
        var psi = l.ToStartInfo();
        Assert.StartsWith(@"C:\cuda;", psi.Environment["PATH"]);
        Assert.False(psi.UseShellExecute);
        Assert.Contains("'C:\\cfg dir\\p.json'", l.ToPowerShell());
    }

    [Fact]
    public void Python_override_follows_config_and_working_dir_is_release_root()
    {
        var l = new NativeConfig.Launch("x.exe", "w", "c.json", @"C:\py\python.exe", [], 1, "k", true);
        Assert.Equal(["serve", "--config", "c.json", "--python", @"C:\py\python.exe", "--mock-engine"], l.Arguments.Take(6));
        Assert.Equal(@"C:\apps\basalt", NativeConfig.DefaultWorkingDir(@"C:\apps\basalt\bin\basalt.exe"));
    }
}

public class StoreTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("a\nb", false)]
    [InlineData("good-key", true)]
    public void Key_validation(string key, bool ok) => Assert.Equal(ok, AppStore.ValidateKey(key) is null);

    [Fact]
    public void Round_trip_and_key_persistence()
    {
        var dir = Path.Combine(Path.GetTempPath(), "caldera-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new AppStore(dir);
            s.Load();
            s.Settings.Port = 9090;
            s.Profiles.Add(new Profile { Name = "A", Mode = ProfileMode.Json, JsonPath = @"C:\x.json" });
            s.SaveSettings(); s.SaveProfiles();
            var key = s.GetOrCreateApiKey();

            var t = new AppStore(dir);
            t.Load();
            Assert.Equal(9090, t.Settings.Port);
            Assert.Equal(ProfileMode.Json, Assert.Single(t.Profiles).Mode);
            Assert.Equal(key, t.GetOrCreateApiKey());
            Assert.False(File.ReadAllBytes(s.SettingsPath).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF })); // no BOM
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Unreadable_file_reports_error_and_uses_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "caldera-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{ not json");
            var s = new AppStore(dir);
            s.Load();
            Assert.Equal(8080, s.Settings.Port);
            Assert.Single(s.LoadErrors);
            s.SaveSettings();
            Assert.Equal("{ not json", File.ReadAllText(s.SettingsPath + ".damaged")); // the original survives the next save
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_locked_file_stops_loading_instead_of_being_replaced()
    {
        var dir = Path.Combine(Path.GetTempPath(), "caldera-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using (new FileStream(Path.Combine(dir, "profiles.json"), FileMode.Create, FileAccess.Write, FileShare.None))
                Assert.ThrowsAny<IOException>(new AppStore(dir).Load);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Incomplete_files_are_repaired_and_the_key_is_the_first_line()
    {
        var dir = Path.Combine(Path.GetTempPath(), "caldera-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), """{"ExtraPathDirs":null,"ModelEfforts":null,"Models":null}""");
            File.WriteAllText(Path.Combine(dir, "profiles.json"), """[null,{"Id":"..\\x","Name":"","Gui":null},{"Id":"ok1","Name":"B"}]""");
            File.WriteAllText(Path.Combine(dir, "api-key.txt"), "my-key\nold-key\n");
            var s = new AppStore(dir);
            s.Load();
            Assert.Empty(s.Settings.ExtraPathDirs);
            Assert.Empty(s.Settings.ModelEfforts);
            Assert.Empty(s.Settings.Models);
            Assert.Equal(2, s.Profiles.Count);
            Assert.All(s.Profiles, p => Assert.True(p.Gui is not null && p.Name.Length > 0 && p.Id.All(char.IsAsciiLetterOrDigit)));
            Assert.Equal("ok1", s.Profiles[1].Id);
            Assert.Equal("my-key", s.GetOrCreateApiKey());
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ModelLibraryTests
{
    [Fact]
    public void Finds_basalt_files_recursively_and_ignores_others()
    {
        var dir = Path.Combine(Path.GetTempPath(), "caldera-lib-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.basalt"), "x");
            File.WriteAllText(Path.Combine(dir, "sub", "B.BASALT"), "yy");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "z");
            var found = ModelLibrary.Scan(dir);
            Assert.Equal(["a.basalt", Path.Combine("sub", "B.BASALT")], found.Select(f => f.RelativePath));
            Assert.Empty(ModelLibrary.Scan(Path.Combine(dir, "missing")));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class LogBufferTests
{
    [Fact]
    public void Keeps_first_error_of_each_run()
    {
        var log = new LogBuffer();
        log.BeginRun("-- run 1 --");
        log.Add("[server] ready", false);
        log.Add("[server] error: model 'x': bad kv", false);
        log.Add("[server] error: no model passed its checks", false);
        Assert.Equal("[server] error: model 'x': bad kv", log.LastError);
        log.BeginRun("-- run 2 --");
        Assert.Null(log.LastError);
    }

    [Fact]
    public void Hands_out_only_new_lines_also_after_old_ones_were_dropped()
    {
        var log = new LogBuffer();
        log.Add("a", false);
        var (first, next) = log.Since(0);
        Assert.Equal(["a"], first);
        Assert.Empty(log.Since(next).Lines);
        log.Add("b", false);
        Assert.Equal(["b"], log.Since(next).Lines);
        for (int i = 0; i < 1500; i++) log.Add($"{i}", false);
        Assert.Equal(1000, log.Since(next).Lines.Count); // what the buffer still holds
        (_, next) = log.Since(next);
        log.Clear();
        log.Add("c", false);
        Assert.Equal(["c"], log.Since(next).Lines);
    }
}

public class SnapshotTests
{
    [Fact]
    public void Missing_fields_are_null_and_state_maps_from_live_state()
    {
        var s = new Snapshot { Raw = JsonNode.Parse("""{"live":{"state":"unloaded"},"hardware":{"gpus":[]},"models":[{"id":"Gemma 4 12B"}]}""")! };
        Assert.Equal(EngineState.Unloaded, s.State);
        Assert.Null(s.GpuUtil);
        Assert.Null(s.LastRequest);
        Assert.Equal("Gemma 4 12B", s.ModelId);
        Assert.Empty(s.HistTokS);
        var loading = new Snapshot { Raw = JsonNode.Parse("""{"live":{"state":"loading","load":{"percent":52}},"history":{"tok_s":[1.5,null]}}""")! };
        Assert.Equal(EngineState.Loading, loading.State);
        Assert.Equal(52, loading.LoadPercent);
        Assert.Equal([1.5, null], loading.HistTokS);
    }
}

public class BackupTests
{
    static AppStore TempStore(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "caldera-test-" + Guid.NewGuid().ToString("N"));
        var s = new AppStore(dir);
        s.Load();
        return s;
    }

    [Fact]
    public void Export_leaves_out_key_and_engine_and_import_keeps_the_local_ones()
    {
        var a = TempStore(out var da);
        var b = TempStore(out var db);
        try
        {
            a.Settings.EnginePath = @"C:\other\basalt.exe"; a.Settings.ExtraPathDirs = [@"C:\other\cuda"]; a.Settings.Port = 9123;
            a.Profiles.Add(new Profile { Id = "keepme1", Name = "A", Favorite = true });
            a.Profiles.Add(new Profile { Id = @"..\..\evil", Name = "B" });
            var text = a.ExportBackup();
            Assert.DoesNotContain(a.GetOrCreateApiKey(), text);
            Assert.DoesNotContain("other", text);

            b.Settings.EnginePath = @"C:\mine\basalt.exe";
            var key = b.GetOrCreateApiKey();
            b.ImportBackup(text);
            Assert.Equal(@"C:\mine\basalt.exe", b.Settings.EnginePath);
            Assert.Equal(9123, b.Settings.Port);
            Assert.Equal(key, b.GetOrCreateApiKey());
            Assert.Equal("keepme1", b.Profiles[0].Id);
            Assert.True(b.Profiles[1].Id.All(char.IsAsciiLetterOrDigit)); // an ID becomes a file name
        }
        finally { Directory.Delete(da, true); Directory.Delete(db, true); }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"CalderaBackup\":1,\"Settings\":{},\"Profiles\":[]}")]
    [InlineData("{\"CalderaBackup\":1,\"Settings\":{},\"Profiles\":[null]}")]
    [InlineData("nonsense")]
    public void Import_rejects_other_files_without_changing_anything(string text)
    {
        var s = TempStore(out var dir);
        try
        {
            s.Settings.Port = 9001;
            Assert.ThrowsAny<System.Text.Json.JsonException>(() => s.ImportBackup(text));
            Assert.Equal(9001, s.Settings.Port);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Shortcut_is_written()
    {
        var path = Path.Combine(Path.GetTempPath(), "caldera-" + Guid.NewGuid().ToString("N") + ".lnk");
        try { DesktopIntegration.WriteShortcut(path, Environment.ProcessPath!); Assert.True(File.Exists(path)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("v0.7.3\r\n", "0.7.3")]
    [InlineData("basalt 0.8.0-rc1", "0.8.0-rc1")]
    [InlineData("", null)]
    [InlineData("error: unknown option --version", null)]
    public void Version_reply_is_parsed(string output, string? expected) => Assert.Equal(expected, BasaltServer.ParseVersion(output));

    [Fact]
    public void Only_efforts_that_change_the_prompt_are_offered()
    {
        // What Basalt 0.7.3 renders for Qwen4-35B-A3B: medium is an alias of high, and xhigh of max
        (string, string)[] qwen = [("max", "xhigh"), ("xhigh", "xhigh"), ("high", "high"), ("medium", "high"), ("low", "low"), ("none", "off")];
        Assert.Equal(["none", "low", "high", "max"], BasaltClient.Distinct(qwen));
        // Basalt 0.8.0 reports no aliases, so nothing is dropped
        Assert.Equal(["none", "low", "high", "max"], BasaltClient.Distinct([("max", "xhigh"), ("high", "high"), ("low", "low"), ("none", "off")]));
    }

    [Fact]
    public void Efforts_are_read_from_the_snapshot()
    {
        static IReadOnlyList<string> Read(string json) => new Snapshot { Raw = System.Text.Json.Nodes.JsonNode.Parse(json)! }.Efforts;
        Assert.Equal(["none"], Read("""{"models":[{"reasoning":{"supported_efforts":["none"]}}]}"""));
        Assert.Empty(Read("""{"models":[{}]}"""));
    }

    [Fact]
    public void Kv_types_and_defaults_are_read_when_reported()
    {
        static Snapshot Read(string json) => new() { Raw = System.Text.Json.Nodes.JsonNode.Parse(json)! };
        var s = Read("""{"models":[{"kv":{"supported":["fp16","fp8"],"default":"fp16","experimental":[]},"reasoning":{"supported_efforts":["high","none"],"default_effort":"high"}}]}""");
        Assert.Equal(["fp16", "fp8"], s.KvTypes);
        Assert.Equal("fp16", s.DefaultKv);
        Assert.Equal("Default (High)", Snapshot.EffortOptions(["none", "high"], s.DefaultEffort).First().Label);
        var old = Read("""{"models":[{"reasoning":{"supported_efforts":["none"],"default_effort":null}}]}"""); // 0.7.3, and models without levels
        Assert.Empty(old.KvTypes);
        Assert.Null(old.DefaultKv);
        Assert.Equal("Default", Snapshot.EffortOptions(["none"], old.DefaultEffort).First().Label);
    }

    [Fact]
    public void Model_facts_are_saved_but_not_exported()
    {
        var dir = Path.Combine(Path.GetTempPath(), "caldera-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new AppStore(dir);
            s.Load();
            s.Settings.Models["m"] = new ModelInfo(["fp16", "fp8"], "fp16", "high");
            s.SaveSettings();
            Assert.DoesNotContain("fp8", s.ExportBackup());
            var again = new AppStore(dir);
            again.Load();
            Assert.Equal(["fp16", "fp8"], again.Settings.Models["m"].Kv);
            Assert.Equal("high", again.Settings.Models["m"].DefaultEffort);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ServerTests
{
    /// <summary>A missing DLL ends basalt.exe within milliseconds; that exit must never be missed.</summary>
    [Fact]
    public async Task Exit_of_a_process_that_ends_at_once_is_reported()
    {
        var config = Path.GetTempFileName();
        try
        {
            for (int i = 0; i < 20; i++)
            {
                var server = new BasaltServer();
                var exited = new TaskCompletionSource<bool>();
                server.Exited += (_, unexpected) => exited.TrySetResult(unexpected);
                // where.exe knows none of these arguments, says so and ends.
                server.Start(new NativeConfig.Launch(Path.Combine(Environment.SystemDirectory, "where.exe"), Path.GetTempPath(), config, null, [], FreePort(), "k", false));
                Assert.True(await exited.Task.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.NotEqual(0, server.ExitCode);
                Assert.True(await server.StopAsync());
                Assert.True(await server.StopAsync());
                Assert.Null(server.Active);
            }
        }
        finally { File.Delete(config); }
    }

    static int FreePort()
    {
        using var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        return ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
    }

    /// <summary>A child that outlives a crashed process holds its output open, so the exit is reported late.</summary>
    [Fact]
    public async Task Late_exit_of_a_replaced_process_is_not_reported_for_the_new_one()
    {
        var dir = Directory.CreateTempSubdirectory("caldera-").FullName;
        var exe = Path.Combine(dir, "engine.cmd");
        string crash = Path.Combine(dir, "crash.json"), stay = Path.Combine(dir, "stay.json");
        File.WriteAllText(exe, "@if \"%~n3\"==\"crash\" (start /b ping -n 5 127.0.0.1 & exit 3)\r\n@ping -n 30 127.0.0.1\r\n");
        File.WriteAllText(crash, "{}");
        File.WriteAllText(stay, "{}");
        NativeConfig.Launch Launch(string config) => new(exe, dir, config, null, [], FreePort(), "k", false);
        var server = new BasaltServer();
        int unexpected = 0;
        server.Exited += (_, u) => { if (u && server.Active?.ConfigPath == stay) Interlocked.Increment(ref unexpected); }; // a report before the restart is correct
        try
        {
            server.Start(Launch(crash));
            while (server.IsRunning) Thread.Sleep(5); // not Task.Delay: on a busy machine it can resume after the 2 s in which the exit is held back
            server.Start(Launch(stay));
            await Task.Delay(3000);
            Assert.Equal(0, unexpected);
            Assert.Null(server.ExitCode);
            Assert.True(server.IsRunning);
            Assert.Equal(stay, server.Active!.ConfigPath);
        }
        finally
        {
            await server.StopAsync();
            await Task.Delay(2000); // the first run's ping ends by itself
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Efforts_are_unknown_when_basalt_does_not_answer()
    {
        using var client = new BasaltClient(FreePort(), "k");
        Assert.Null(await client.DistinctEffortsAsync("m", ["high", "low"], CancellationToken.None));
    }

    [Fact]
    public void Log_returns_only_what_is_new()
    {
        var log = new LogBuffer();
        for (int i = 0; i < 1005; i++) log.Add("line " + i, false);
        var (lines, next) = log.Since(0);
        Assert.Equal(1000, lines.Count);
        Assert.Equal("line 5", lines[0]);
        Assert.Empty(log.Since(next).Lines);
        log.Add("new", false);
        Assert.Equal(["new"], log.Since(next).Lines);
        log.Clear();
        Assert.Empty(log.Since(0).Lines);
    }
}

public class ReleaseTests
{
    [Theory]
    [InlineData(null, "0.7.3", "0.7.3 installed")]
    [InlineData("0.7.3", "0.7.3", "0.7.3 is up to date")]
    [InlineData("0.10.0", "0.9.1", "0.10.0 is available, 0.9.1 installed")] // numbers, not text
    [InlineData("0.7.3", "0.8.0-dev", "0.8.0-dev is up to date")]
    [InlineData("0.7.4", null, "The latest release is 0.7.4")]
    public void A_release_is_compared_by_number(string? latest, string? installed, string text) =>
        Assert.Equal(text, BasaltRelease.Describe(latest, installed));
}
