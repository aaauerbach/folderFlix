using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class LibraryScanner
{
    public List<MediaFile> Scan(string rootFolder, IReadOnlyDictionary<string, SeriesProgressFile> progressByHome)
    {
        var root = Path.GetFullPath(rootFolder);
        var files = new List<MediaFile>();
        Walk(root, root, files);

        foreach (var file in files)
        {
            var parsed = EpisodeParser.Parse(file.FullPath, root);
            file.SeriesTitle = parsed.SeriesTitle;
            file.SeriesKey = parsed.SeriesKey;
            file.Season = parsed.Season;
            file.Episode = parsed.Episode;
            file.EpisodeEnd = parsed.EpisodeEnd;
            file.Quality = parsed.Quality;
            file.Identified = parsed.Identified;
        }

        ApplyOverrides(files, progressByHome);
        AssignHomes(files, root);
        return files;
    }

    public Dictionary<string, SeriesProgressFile> LoadExistingProgress(string rootFolder)
    {
        var result = new Dictionary<string, SeriesProgressFile>(StringComparer.OrdinalIgnoreCase);
        var root = Path.GetFullPath(rootFolder);
        foreach (var progressPath in FindProgressFiles(root).Concat(ProgressStore.EnumerateDataProgressFiles()))
        {
            var home = Path.GetDirectoryName(progressPath);
            if (home is null)
                continue;
            var loaded = ProgressStore.TryRead(progressPath);
            if (loaded is not null)
                result[progressPath] = loaded;
        }

        return result;
    }

    private static void Walk(string root, string current, List<MediaFile> files)
    {
        IEnumerable<string> directories;
        IEnumerable<string> localFiles;
        try
        {
            directories = Directory.EnumerateDirectories(current);
            localFiles = Directory.EnumerateFiles(current);
        }
        catch
        {
            return;
        }

        foreach (var file in localFiles)
        {
            var name = Path.GetFileName(file);
            if (!EpisodeParser.IsVideoFile(file) || EpisodeParser.IsIgnoredFile(name))
                continue;

            files.Add(new MediaFile
            {
                FullPath = file,
                FileName = name,
                RelativePath = Path.GetRelativePath(root, file)
            });
        }

        foreach (var directory in directories)
        {
            var name = Path.GetFileName(directory);
            if (EpisodeParser.IsIgnoredFolder(name) || name.StartsWith('.'))
                continue;
            Walk(root, directory, files);
        }
    }

    private static IEnumerable<string> FindProgressFiles(string root)
    {
        var found = new List<string>();
        void Recurse(string folder)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, ".series-progress*.json"))
                    found.Add(file);

                var cache = Path.Combine(folder, ".series-cache");
                if (Directory.Exists(cache))
                {
                    foreach (var nested in Directory.EnumerateFiles(cache, ".series-progress*.json", SearchOption.AllDirectories))
                        found.Add(nested);
                }

                foreach (var directory in Directory.EnumerateDirectories(folder))
                {
                    var name = Path.GetFileName(directory);
                    if (EpisodeParser.IsIgnoredFolder(name) || name.StartsWith('.'))
                        continue;
                    Recurse(directory);
                }
            }
            catch
            {
                // ignore inaccessible folders
            }
        }

        Recurse(root);
        return found;
    }

    private static void ApplyOverrides(List<MediaFile> files, IReadOnlyDictionary<string, SeriesProgressFile> progressByHome)
    {
        var overrides = progressByHome.Values
            .SelectMany(p => p.Overrides)
            .GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            if (!overrides.TryGetValue(file.RelativePath, out var ov) &&
                !overrides.TryGetValue(file.FileName, out ov))
                continue;

            if (!string.IsNullOrWhiteSpace(ov.SeriesTitle))
            {
                file.SeriesTitle = ov.SeriesTitle.Trim();
                file.SeriesKey = EpisodeParser.MakeSeriesKey(file.SeriesTitle);
            }

            if (ov.Season is not null)
                file.Season = ov.Season;
            if (ov.Episode is not null)
                file.Episode = ov.Episode;
            if (ov.EpisodeEnd is not null)
                file.EpisodeEnd = ov.EpisodeEnd;

            file.Identified = file.Season is not null && file.Episode is not null;
        }
    }

    private static void AssignHomes(List<MediaFile> files, string root)
    {
        foreach (var group in files.GroupBy(f => f.SeriesKey, StringComparer.OrdinalIgnoreCase))
        {
            var home = ResolveHome(group.ToList(), root);
            foreach (var file in group)
                file.SeriesHome = home;
        }
    }

    private static string ResolveHome(List<MediaFile> files, string root)
    {
        var directories = files
            .Select(f => Path.GetDirectoryName(f.FullPath)!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (directories.Count == 1)
        {
            var only = directories[0];
            if (EpisodeParser.CleanTitle(Path.GetFileName(only)).Length > 0 &&
                !string.Equals(only, root, StringComparison.OrdinalIgnoreCase) &&
                EpisodeParser.MakeSeriesKey(EpisodeParser.CleanTitle(Path.GetFileName(only))) == files[0].SeriesKey)
            {
                return only;
            }

            var parent = Directory.GetParent(only)?.FullName;
            if (parent is not null &&
                !string.Equals(only, root, StringComparison.OrdinalIgnoreCase) &&
                EpisodeParser.MakeSeriesKey(EpisodeParser.CleanTitle(Path.GetFileName(parent))) == files[0].SeriesKey)
            {
                return parent;
            }

            return only;
        }

        var common = GetCommonDirectory(directories);
        return common ?? root;
    }

    private static string? GetCommonDirectory(List<string> directories)
    {
        if (directories.Count == 0)
            return null;

        var split = directories
            .Select(d => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar).Split(Path.DirectorySeparatorChar))
            .ToList();

        var first = split[0];
        var length = first.Length;
        for (var i = 1; i < split.Count; i++)
        {
            length = Math.Min(length, split[i].Length);
            var j = 0;
            while (j < length && string.Equals(first[j], split[i][j], StringComparison.OrdinalIgnoreCase))
                j++;
            length = j;
        }

        return length == 0 ? null : string.Join(Path.DirectorySeparatorChar, first.Take(length));
    }
}
