using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class ProgressStore
{
    private readonly Dictionary<string, SeriesProgressFile> _memory = new(StringComparer.OrdinalIgnoreCase);
    public bool WriteProtected { get; private set; }
    public string? WriteWarning { get; private set; }

    public SeriesProgressFile GetOrCreate(string homeFolder, string seriesKey, string seriesTitle)
    {
        var path = ResolvePath(homeFolder, seriesKey);
        if (_memory.TryGetValue(path, out var cached))
            return cached;

        MigrateLegacy(homeFolder, seriesKey, seriesTitle);

        var loaded = TryRead(path) ?? new SeriesProgressFile
        {
            SeriesKey = seriesKey,
            SeriesTitle = seriesTitle
        };
        loaded.SeriesKey = seriesKey;
        if (string.IsNullOrWhiteSpace(loaded.SeriesTitle))
            loaded.SeriesTitle = seriesTitle;
        _memory[path] = loaded;
        return loaded;
    }

    public void Save(string homeFolder, SeriesProgressFile progress)
    {
        var path = ResolvePath(homeFolder, progress.SeriesKey);
        _memory[path] = progress;
        if (!FileUtil.TryWriteAllText(path, JsonUtil.Serialize(progress), out var error))
        {
            WriteProtected = true;
            WriteWarning = "Não foi possível gravar o progresso na pasta do FolderFlix. O andamento desta sessão fica só na memória. " + error;
        }
    }

    public static SeriesProgressFile? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            return JsonUtil.Deserialize<SeriesProgressFile>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    public static string ResolvePath(string homeFolder, string seriesKey)
    {
        var dir = SeriesDirectory(seriesKey);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "progress.json");
    }

    public static string CacheDirectory(string homeFolder, string seriesKey)
    {
        var dir = SeriesDirectory(seriesKey);
        Directory.CreateDirectory(dir);
        FileUtil.RevealCacheImages(dir);
        return dir;
    }

    public static string SeriesDirectory(string seriesKey)
    {
        var slug = string.Join("-", seriesKey.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(slug))
            slug = "serie";
        foreach (var invalid in Path.GetInvalidFileNameChars())
            slug = slug.Replace(invalid, '-');
        return Path.Combine(FileUtil.DataRoot, slug);
    }

    public static IEnumerable<string> EnumerateDataProgressFiles()
    {
        if (!Directory.Exists(FileUtil.DataRoot))
            yield break;

        foreach (var dir in Directory.EnumerateDirectories(FileUtil.DataRoot))
        {
            var path = Path.Combine(dir, "progress.json");
            if (File.Exists(path))
                yield return path;
        }
    }

    private static void MigrateLegacy(string homeFolder, string seriesKey, string seriesTitle)
    {
        try
        {
            var targetDir = SeriesDirectory(seriesKey);
            Directory.CreateDirectory(targetDir);
            var targetProgress = Path.Combine(targetDir, "progress.json");

            if (!File.Exists(targetProgress))
            {
                var legacyProgress = LegacyProgressPath(homeFolder, seriesKey);
                var loaded = TryRead(legacyProgress);
                if (loaded is not null &&
                    (string.IsNullOrWhiteSpace(loaded.SeriesKey) ||
                     string.Equals(loaded.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase)))
                {
                    loaded.SeriesKey = seriesKey;
                    if (string.IsNullOrWhiteSpace(loaded.SeriesTitle))
                        loaded.SeriesTitle = seriesTitle;
                    FileUtil.TryWriteAllText(targetProgress, JsonUtil.Serialize(loaded), out _);
                }
            }

            var legacyCache = LegacyCacheDirectory(homeFolder, seriesKey);
            if (Directory.Exists(legacyCache))
            {
                var legacyMeta = Path.Combine(legacyCache, "metadata.json");
                var targetMeta = Path.Combine(targetDir, "metadata.json");
                var meta = File.Exists(legacyMeta) ? TvMazeServicePeek(legacyMeta) : null;
                var metaMatches = meta is null ||
                    string.IsNullOrWhiteSpace(meta) ||
                    string.Equals(EpisodeParser.MakeSeriesKey(meta), seriesKey, StringComparison.OrdinalIgnoreCase) ||
                    meta.Contains(seriesTitle, StringComparison.OrdinalIgnoreCase);

                if (metaMatches)
                {
                    foreach (var file in Directory.EnumerateFiles(legacyCache))
                    {
                        var name = Path.GetFileName(file);
                        if (name.StartsWith(".series-progress", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var dest = Path.Combine(targetDir, name);
                        if (!File.Exists(dest))
                            File.Copy(file, dest);
                    }
                }
            }
        }
        catch
        {
            // migration is best-effort; new files are created on save
        }
    }

    private static string? TvMazeServicePeek(string metadataPath)
    {
        try
        {
            var meta = JsonUtil.Deserialize<SeriesMetadata>(File.ReadAllText(metadataPath));
            return meta?.Title;
        }
        catch
        {
            return null;
        }
    }

    private static string LegacyProgressPath(string homeFolder, string seriesKey)
    {
        var dedicated = Path.Combine(homeFolder, ".series-progress.json");
        var existing = TryRead(dedicated);
        if (existing is null || string.Equals(existing.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(existing.SeriesKey))
            return dedicated;

        var slug = string.Join("-", seriesKey.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(slug))
            slug = "serie";
        return Path.Combine(homeFolder, ".series-cache", slug, ".series-progress.json");
    }

    private static string LegacyCacheDirectory(string homeFolder, string seriesKey)
    {
        var progressPath = LegacyProgressPath(homeFolder, seriesKey);
        var dir = Path.GetDirectoryName(progressPath)!;
        if (string.Equals(Path.GetFileName(dir), ".series-cache", StringComparison.OrdinalIgnoreCase) ||
            dir.Contains($"{Path.DirectorySeparatorChar}.series-cache{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
        {
            return dir;
        }

        return Path.Combine(homeFolder, ".series-cache");
    }
}
