namespace Caldera;

public sealed record ModelFile(string FullPath, string RelativePath, long Size, DateTime Modified)
{
    public string Name => Path.GetFileName(FullPath);
}

/// <summary>Recursive .basalt discovery under one library root. Read-only; skips inaccessible folders and reparse points.</summary>
public static class ModelLibrary
{
    public static List<ModelFile> Scan(string root)
    {
        var result = new List<ModelFile>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return result;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        try
        {
            foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*.basalt", options)) // sizes and dates come with the listing
                result.Add(new ModelFile(fi.FullName, Path.GetRelativePath(root, fi.FullName), fi.Length, fi.LastWriteTime));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the drive went away: keep what was found
        result.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GiB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MiB",
        _ => $"{bytes / 1024.0:0} KiB",
    };
}
