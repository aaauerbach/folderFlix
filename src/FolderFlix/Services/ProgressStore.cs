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
            WriteWarning = "Não foi possível gravar o progresso nesta pasta. O andamento desta sessão fica só na memória. " + error;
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
        var dedicated = Path.Combine(homeFolder, ".series-progress.json");
        var existing = TryRead(dedicated);
        if (existing is null || string.Equals(existing.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(existing.SeriesKey))
            return dedicated;

        var slug = string.Join("-", seriesKey.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(slug))
            slug = "serie";
        var cacheDir = Path.Combine(homeFolder, ".series-cache", slug);
        Directory.CreateDirectory(cacheDir);
        FileUtil.Unhide(Path.Combine(homeFolder, ".series-cache"));
        FileUtil.Unhide(cacheDir);
        return Path.Combine(cacheDir, ".series-progress.json");
    }

    public static string CacheDirectory(string homeFolder, string seriesKey)
    {
        var progressPath = ResolvePath(homeFolder, seriesKey);
        var dir = Path.GetDirectoryName(progressPath)!;
        if (string.Equals(Path.GetFileName(dir), ".series-cache", StringComparison.OrdinalIgnoreCase) ||
            dir.Contains($"{Path.DirectorySeparatorChar}.series-cache{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
        {
            return dir;
        }

        var cache = Path.Combine(homeFolder, ".series-cache");
        Directory.CreateDirectory(cache);
        FileUtil.RevealCacheImages(cache);
        return cache;
    }
}
