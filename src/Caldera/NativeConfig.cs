using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Caldera;

/// <summary>Native Basalt v2 config generation and the launch command. Unset values are omitted (upstream defaults).</summary>
public static class NativeConfig
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Generate(Profile p)
    {
        var g = p.Gui;
        var model = new JsonObject { ["model"] = p.ModelPath ?? "" };
        Put(model, "alias", string.IsNullOrWhiteSpace(g.Alias) ? null : g.Alias.Trim());
        Put(model, "idle-unload", g.IdleUnloadSeconds);
        Put(model, "min-free-vram-mib", g.MinFreeVramMib);
        Put(model, "max-running", g.MaxRunning);
        Put(model, "gpu", g.Gpu?.ToString());
        Put(model, "vision", g.Vision);
        Put(model, "reasoning-effort", g.ReasoningEffort);
        if (g.FitMaxTokens) model["fit-max-tokens"] = true;

        var engine = new JsonObject();
        Put(engine, "max-context", g.MaxContext);
        Put(engine, "kv", g.Kv);
        Put(engine, "ram-reserve-mib", g.RamReserveMib);
        Put(engine, "vram-reserve-mib", g.VramReserveMib);
        Put(engine, "spec", g.Spec);
        Put(engine, "drafter", g.Drafter);
        Put(engine, "expert-cache", ExpertCacheValue(g.ExpertCache));
        Put(engine, "ple-io", g.PleIo);
        Put(engine, "resident-budget-gib", g.ResidentBudgetGib);
        Put(engine, "conversation-cache-mib", g.ConversationCacheMib);
        Put(engine, "pool-workers", g.PoolWorkers);

        var server = new JsonObject();
        if (g.Lazy) server["lazy"] = true;
        if (g.Debug) server["debug"] = true;
        if (g.RequestLines) server["request-lines"] = true;
        if (!g.PersistTotals) server["totals-file"] = "off"; // on: omit and let Basalt keep <config>.totals.json

        var root = new JsonObject { ["version"] = 2, ["models"] = new JsonArray(model) };
        if (engine.Count > 0) root["engine"] = engine;
        if (server.Count > 0) root["server"] = server;
        return root.ToJsonString(Indented);
    }

    static void Put(JsonObject o, string key, object? value)
    {
        switch (value)
        {
            case null: return;
            case string s when string.IsNullOrWhiteSpace(s): return;
            case string s: o[key] = s.Trim(); break;
            case int i: o[key] = i; break;
            case double d: o[key] = d; break;
            default: o[key] = JsonValue.Create(value); break;
        }
    }

    /// <summary>expert-cache is "auto" or a count: send counts as numbers.</summary>
    static object? ExpertCacheValue(string? v) =>
        string.IsNullOrWhiteSpace(v) ? null : int.TryParse(v.Trim(), out var n) ? n : v.Trim();

    // ---- Launch ----

    /// <summary>How every basalt.exe call is started: no window, captured output, optional PATH additions for the child only.</summary>
    public static ProcessStartInfo EngineStartInfo(string exe, string workingDir, IReadOnlyList<string> extraPath, IEnumerable<string> arguments)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var arg in arguments) psi.ArgumentList.Add(arg);
        if (extraPath.Count > 0)
            psi.Environment["PATH"] = string.Join(';', extraPath) + ";" + Environment.GetEnvironmentVariable("PATH");
        return psi;
    }

    public sealed record Launch(
        string Exe, string WorkingDir, string ConfigPath, string? Python, IReadOnlyList<string> ExtraPath,
        int Port, string KeyPath, bool Mock)
    {
        public IReadOnlyList<string> Arguments
        {
            get
            {
                var a = new List<string> { "serve", "--config", ConfigPath };
                if (!string.IsNullOrWhiteSpace(Python)) { a.Add("--python"); a.Add(Python); }
                if (Mock) a.Add("--mock-engine");
                a.AddRange(["--host", "0.0.0.0", "--port", Port.ToString(), "--api-key-file", KeyPath]);
                return a;
            }
        }

        public ProcessStartInfo ToStartInfo()
        {
            return EngineStartInfo(Exe, WorkingDir, ExtraPath, Arguments);
        }

        /// <summary>A copyable PowerShell rendering. It references the key file, never the key.</summary>
        public string ToPowerShell()
        {
            static string Q(string s) => "'" + s.Replace("'", "''") + "'";
            var lines = new List<string> { $"Set-Location {Q(WorkingDir)}" };
            if (ExtraPath.Count > 0) lines.Add($"$env:PATH = {Q(string.Join(';', ExtraPath) + ";")} + $env:PATH");
            lines.Add("& " + Q(Exe) + " " + string.Join(' ', Arguments.Select(a => a.StartsWith("--") || a == "serve" ? a : Q(a))));
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>Default working directory: the release root, the parent of bin\.</summary>
    public static string DefaultWorkingDir(string exe)
    {
        var dir = Path.GetDirectoryName(exe)!;
        return string.Equals(Path.GetFileName(dir), "bin", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(dir)! : dir;
    }
}
