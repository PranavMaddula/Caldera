using System.Text.Json.Nodes;

namespace Caldera;

/// <summary>Asks GitHub which Basalt release is the newest, on request or when the user opted in. Nothing is downloaded or installed.</summary>
public static class BasaltRelease
{
    public const string Page = "https://github.com/jesdga95/basalt/releases/latest";
    const string Api = "https://api.github.com/repos/jesdga95/basalt/releases/latest"; // leaves out drafts and prereleases

    /// <summary>The newest release, without the "v"; null until a check succeeded.</summary>
    public static string? Latest { get; private set; }

    /// <summary>Returns null when Latest is up to date, else why the check failed.</summary>
    public static async Task<string?> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var req = new HttpRequestMessage(HttpMethod.Get, Api);
            req.Headers.UserAgent.ParseAdd("release-check"); // GitHub refuses requests without one
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return $"GitHub answered HTTP {(int)resp.StatusCode}.";
            var tag = J.Str(JsonNode.Parse(await resp.Content.ReadAsStringAsync()), "tag_name");
            if (Parse(tag) is null) return "GitHub's answer names no version.";
            Latest = tag!.TrimStart('v');
            return null;
        }
        catch (OperationCanceledException) { return "GitHub did not answer in time."; }
        catch (HttpRequestException) { return "GitHub could not be reached."; }
        catch (System.Text.Json.JsonException) { return "GitHub's answer could not be read."; }
    }

    public static bool IsNewer(string? latest, string? installed) => Parse(latest) is { } l && Parse(installed) is { } i && l > i;

    public static string Describe(string? latest, string? installed) =>
        latest is null ? installed is null ? "Installed version unknown" : $"{installed} installed"
        : Parse(installed) is null ? $"The latest release is {latest}"
        : IsNewer(latest, installed) ? $"{latest} is available, {installed} installed"
        : $"{installed} is up to date";

    static Version? Parse(string? text) =>
        Version.TryParse(new string((text ?? "").Trim().TrimStart('v').TakeWhile(c => char.IsAsciiDigit(c) || c == '.').ToArray()), out var v) ? v : null;
}
