using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Caldera;

/// <summary>Bounded in-memory engine output: last 1,000 lines and a modest size cap.</summary>
public sealed class LogBuffer
{
    const int MaxLines = 1000, MaxChars = 512 * 1024;
    readonly Queue<string> _lines = new();
    int _chars, _total;
    public string? LastError { get; private set; }

    public void Add(string line, bool stderr)
    {
        lock (_lines)
        {
            _lines.Enqueue(line);
            _total++;
            _chars += line.Length + 2;
            while (_lines.Count > MaxLines || _chars > MaxChars) _chars -= _lines.Dequeue().Length + 2;
            // Keep the first error of a run: Basalt prints the specific cause before its summary line.
            if (LastError is null && IsError(line, stderr)) LastError = line.Trim();
        }
    }

    /// <summary>Marks the start of a run: logs a separator and forgets the previous run's error.</summary>
    public void BeginRun(string marker) { lock (_lines) LastError = null; Add(marker, false); }

    public static bool IsError(string line, bool stderr = false) =>
        line.Contains("error:", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("basalt crash", StringComparison.OrdinalIgnoreCase) ||
        (stderr && line.StartsWith("Traceback", StringComparison.Ordinal));

    public void Clear() { lock (_lines) { _lines.Clear(); _chars = 0; LastError = null; } }
    public void SetLastError(string message) { lock (_lines) LastError = message; }

    /// <summary>The lines after a position returned earlier (0 for all that are kept), and the position to ask from next time.</summary>
    public (List<string> Lines, int Next) Since(int position)
    {
        lock (_lines) return position == _total ? ([], _total) : (_lines.Skip(Math.Max(0, position - (_total - _lines.Count))).ToList(), _total);
    }

    public string Text() { lock (_lines) return string.Join(Environment.NewLine, _lines); }
}

/// <summary>One managed Basalt process: plain .NET process start, async output capture, process-tree kill.</summary>
public sealed class BasaltServer
{
    readonly Lock _gate = new(); // guards which process is tracked: exits are reported on worker threads
    Process? _proc;
    bool _stopping;

    public LogBuffer Log { get; } = new();
    public NativeConfig.Launch? Active { get; private set; }
    public int? ExitCode { get; private set; }
    public bool IsRunning => _proc is { HasExited: false };

    /// <summary>Raised on a worker thread when the tracked process exits; the flag is true for an unexpected exit.</summary>
    public event Action<int, bool>? Exited;

    /// <summary>Starts Basalt or throws InvalidOperationException with a user-facing reason.</summary>
    public void Start(NativeConfig.Launch launch)
    {
        if (IsRunning) throw new InvalidOperationException("Basalt is already running.");
        if (!File.Exists(launch.Exe)) throw new InvalidOperationException($"The Basalt executable was not found:\n{launch.Exe}");
        if (!Directory.Exists(launch.WorkingDir)) throw new InvalidOperationException($"The working directory was not found:\n{launch.WorkingDir}");
        if (!string.IsNullOrWhiteSpace(launch.Python) && !File.Exists(launch.Python))
            throw new InvalidOperationException($"The Python override does not exist:\n{launch.Python}");
        if (!File.Exists(launch.ConfigPath)) throw new InvalidOperationException($"The config file was not found:\n{launch.ConfigPath}");
        if (PortInUse(launch.Port)) throw new InvalidOperationException($"Port {launch.Port} is already in use by another program. Stop it or choose another port in Settings.");

        ExitCode = null;
        _stopping = false;
        Log.BeginRun($"--- Starting Basalt {DateTime.Now:yyyy-MM-dd HH:mm:ss} ---");
        var p = new Process { StartInfo = launch.ToStartInfo(), EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) Log.Add(e.Data, false); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) Log.Add(e.Data, true); };
        p.Exited += (_, _) => OnExited(p);
        lock (_gate) // a process that ends at once reports its exit only after it is tracked
        {
            try { p.Start(); }
            catch (Exception e) { p.Dispose(); throw new InvalidOperationException($"Basalt could not be started: {e.Message}"); }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _proc = p;
            Active = launch;
        }
    }

    void OnExited(Process p)
    {
        lock (_gate) if (!ReferenceEquals(p, _proc)) return;
        bool unexpected = !_stopping;
        int code = -1;
        try
        {
            code = p.ExitCode;
            p.WaitForExitAsync().Wait(2000); // the last output; a surviving child process can hold the pipe open, so not forever
        }
        catch (Exception e) when (e is InvalidOperationException or AggregateException) { } // StopAsync was done first
        lock (_gate)
        {
            if (_proc is not null && !ReferenceEquals(p, _proc)) return; // a newer process started while the last output was read
            ExitCode = code;
        }
        Log.Add($"--- Basalt exited with code {code}{(unexpected ? "" : " (stopped)")} ---", false);
        if (unexpected && Explain(code) is { } why) Log.SetLastError(why);
        Exited?.Invoke(code, unexpected);
    }

    /// <summary>Kill the tracked process tree with a short bounded wait. No other processes are touched.</summary>
    public async Task<bool> StopAsync()
    {
        var p = _proc;
        if (p is null) return true;
        _stopping = true;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { } // already exited
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or AggregateException) { Log.SetLastError($"Stop failed: {e.Message}"); }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(p, _proc)) Log.SetLastError("Basalt did not exit after Stop. End it manually in Task Manager (basalt.exe and its python.exe children) before starting again.");
            return false;
        }
        catch (InvalidOperationException) { } // another stop was done first
        lock (_gate) if (ReferenceEquals(p, _proc)) { _proc = null; Active = null; } // never a newer process
        p.Dispose();
        return true;
    }

    /// <summary>Asks the installed release for its version ("basalt.exe --version" prints e.g. v0.7.3). Null when it cannot say.</summary>
    public static async Task<string?> ReadVersionAsync(string exe, string workingDir, IReadOnlyList<string> extraPath)
    {
        try
        {
            using var p = Process.Start(NativeConfig.EngineStartInfo(exe, workingDir, extraPath, ["--version"]))!;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                var output = await p.StandardOutput.ReadToEndAsync(cts.Token);
                await p.WaitForExitAsync(cts.Token);
                return p.ExitCode == 0 ? ParseVersion(output) : null;
            }
            catch (OperationCanceledException) { p.Kill(entireProcessTree: true); return null; }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }

    /// <summary>The bare number from a one-line version reply, or null if it is something else.</summary>
    public static string? ParseVersion(string output)
    {
        var m = System.Text.RegularExpressions.Regex.Match(output.Trim(), @"^(?:basalt\s+)?v?(\d+(?:\.\d+)+\S*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool PortInUse(int port)
    {
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port)) return true;
        try
        {
            var l = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
            l.Start();
            l.Stop();
            return false;
        }
        catch (SocketException) { return true; }
    }

    /// <summary>Plain words for exit codes Basalt itself cannot explain.</summary>
    public static string? Explain(int code) => code switch
    {
        -1073741515 => "Basalt exited at once with 0xC0000135 (a required DLL was not found). Basalt 0.7.3 and older need the CUDA 13 runtime (cudart, cuBLAS) on PATH: add its folder under Settings → Additional PATH.",
        -1073741819 => "Basalt crashed with an access violation (0xC0000005). See the log above.",
        _ => null,
    };

    /// <summary>LAN IPv4 to show clients: an up, non-loopback interface with a default gateway first.</summary>
    public static string? LanAddress()
    {
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); } catch (NetworkInformationException) { return null; }
        var candidates = all
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => (props: n.GetIPProperties(), n))
            .SelectMany(x => x.props.UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                .Select(a => (addr: a.Address.ToString(),
                    gateway: x.props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))))
            .Where(x => !x.addr.StartsWith("169.254."))
            .OrderByDescending(x => x.gateway)
            .ToList();
        return candidates.FirstOrDefault().addr;
    }
}
