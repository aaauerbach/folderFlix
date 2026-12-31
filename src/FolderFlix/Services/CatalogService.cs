using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class CatalogService
{
    private readonly LibraryScanner _scanner = new();
    private readonly ProgressStore _progress;
    private readonly TvMazeService _tvMaze;
    private readonly TitleLookupService _titles = new();
    private List<MediaFile> _files = [];
    private string? _root;

    public CatalogService(ProgressStore progress, TvMazeService tvMaze)
    {
        _progress = progress;
        _tvMaze = tvMaze;
    }

    public string? Root => _root;
    public IReadOnlyList<MediaFile> Files => _files;

    public LibrarySnapshot Scan(string rootFolder, string? lastSeriesKey, Func<string, string?> toUrl)
    {
        _root = Path.GetFullPath(rootFolder);
        var existing = _scanner.LoadExistingProgress(_root);
        _files = _scanner.Scan(_root, existing);

        var cards = _files
            .GroupBy(f => f.SeriesKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => BuildCard(g.ToList(), toUrl))
            .OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var openKey = lastSeriesKey;
        if (string.IsNullOrWhiteSpace(openKey) || cards.All(c => !string.Equals(c.Key, openKey, StringComparison.OrdinalIgnoreCase)))
            openKey = cards.Count == 1 ? cards[0].Key : null;

        return new LibrarySnapshot
        {
            RootFolder = _root,
            WriteProtected = _progress.WriteProtected,
            WriteWarning = _progress.WriteWarning,
            Series = cards,
            OpenSeriesKey = openKey
        };
    }

    public SeriesDetail? GetSeries(string seriesKey, Func<string, string?> toUrl)
    {
        var files = _files.Where(f => string.Equals(f.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0)
            return null;

        var home = files[0].SeriesHome;
        var progress = _progress.GetOrCreate(home, files[0].SeriesKey, files[0].SeriesTitle);
        var cacheDir = ProgressStore.CacheDirectory(home, files[0].SeriesKey);
        FileUtil.RevealCacheImages(cacheDir);
        var meta = _tvMaze.LoadCache(cacheDir);
        var detail = new SeriesDetail
        {
            Key = files[0].SeriesKey,
            Title = meta?.Title is { Length: > 0 } ? meta.Title : files[0].SeriesTitle,
            Synopsis = meta?.Synopsis ?? "",
            PosterUrl = ToCachedUrl(cacheDir, meta?.PosterFile, toUrl),
            BannerUrl = ToCachedUrl(cacheDir, meta?.BannerFile ?? meta?.PosterFile, toUrl),
            HomeFolder = home,
            TvMazeId = progress.TvMazeId ?? meta?.TvMazeId
        };

        var identified = files.Where(f => f.Identified).ToList();
        var unidentified = files.Where(f => !f.Identified).ToList();

        foreach (var seasonGroup in identified.GroupBy(f => f.Season!.Value).OrderBy(g => g.Key == 0 ? int.MaxValue : g.Key))
        {
            var season = new SeasonGroup
            {
                Season = seasonGroup.Key,
                Label = EpisodeParser.SeasonLabel(seasonGroup.Key)
            };

            foreach (var episodeGroup in seasonGroup
                         .GroupBy(f => EpisodeParser.EpisodeKey(f.Season!.Value, f.Episode!.Value, f.EpisodeEnd))
                         .OrderBy(g => g.First().Episode)
                         .ThenBy(g => g.First().EpisodeEnd ?? g.First().Episode))
            {
                season.Episodes.Add(BuildEpisode(episodeGroup.ToList(), progress, meta, cacheDir, toUrl));
            }

            detail.Seasons.Add(season);
        }

        var singleMovie = unidentified.Count == 1 && identified.Count == 0;
        foreach (var file in unidentified.OrderBy(f => f.FileName, StringComparer.CurrentCultureIgnoreCase))
        {
            var thumb = ThumbnailService.Ensure(file.FullPath, cacheDir, "file-" + file.FileName);
            var cleanName = EpisodeParser.CleanTitle(Path.GetFileNameWithoutExtension(file.FileName));
            var displayTitle = singleMovie && !string.IsNullOrWhiteSpace(meta?.Title)
                ? meta!.Title
                : (string.IsNullOrWhiteSpace(cleanName) ? file.FileName : cleanName);
            detail.Unidentified.Add(new EpisodeItem
            {
                Key = "file:" + file.RelativePath,
                Label = singleMovie ? "Filme" : displayTitle,
                Title = displayTitle,
                StillUrl = thumb is null ? null : toUrl(thumb),
                Identified = false,
                Versions =
                [
                    new EpisodeVersion
                    {
                        RelativePath = file.RelativePath,
                        FileName = file.FileName,
                        Quality = file.Quality
                    }
                ]
            });
        }

        detail.Continue = BuildContinue(detail, progress);
        return detail;
    }

    public MediaFile? FindFile(string relativePath)
    {
        return _files.FirstOrDefault(f => string.Equals(f.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
    }

    public MediaFile? FindPlayable(string seriesKey, string episodeKey, string? preferredRelative)
    {
        var matches = _files.Where(f =>
            string.Equals(f.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase) &&
            f.Identified &&
            EpisodeParser.EpisodeKey(f.Season!.Value, f.Episode!.Value, f.EpisodeEnd) == episodeKey).ToList();

        if (!string.IsNullOrWhiteSpace(preferredRelative))
        {
            var preferred = matches.FirstOrDefault(f => string.Equals(f.RelativePath, preferredRelative, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
                return preferred;
        }

        return matches
            .OrderByDescending(f => QualityRank(f.Quality))
            .FirstOrDefault();
    }

    public SeriesProgressFile GetProgress(MediaFile file)
    {
        return _progress.GetOrCreate(file.SeriesHome, file.SeriesKey, file.SeriesTitle);
    }

    public void SaveProgress(MediaFile file, SeriesProgressFile progress)
    {
        _progress.Save(file.SeriesHome, progress);
    }

    public void ApplyOverride(string relativePath, ManualOverride ov)
    {
        var file = FindFile(relativePath);
        if (file is null)
            return;
        var progress = GetProgress(file);
        progress.Overrides[relativePath] = ov;
        SaveProgress(file, progress);
    }

    public async Task<SeriesMetadata?> RefreshMetadataAsync(string seriesKey, int? showId, CancellationToken ct = default)
    {
        var files = _files.Where(f => string.Equals(f.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0)
            return null;

        var home = files[0].SeriesHome;
        var cacheDir = ProgressStore.CacheDirectory(home, files[0].SeriesKey);
        var progress = _progress.GetOrCreate(home, files[0].SeriesKey, files[0].SeriesTitle);

        var looksLikeSeries = files.Any(f => f.Identified);
        var id = showId ?? progress.TvMazeId;
        if (id is null && looksLikeSeries)
        {
            var hits = await _tvMaze.SearchAsync(files[0].SeriesTitle, ct);
            id = hits.FirstOrDefault()?.Id;
        }

        if (id is not null)
        {
            await _tvMaze.EnsurePortugueseAsync(cacheDir, ct);
            var meta = await _tvMaze.FetchAndCacheAsync(id.Value, cacheDir, ct);
            if (meta is not null)
            {
                progress.TvMazeId = id;
                _progress.Save(home, progress);
                return meta;
            }
        }

        var cached = _tvMaze.LoadCache(cacheDir);
        if (cached is not null &&
            !string.IsNullOrWhiteSpace(cached.Title) &&
            cached.TvMazeId is null &&
            cached.Synopsis?.Contains("(bra:", StringComparison.OrdinalIgnoreCase) != true &&
            cached.Synopsis?.Contains("(prt:", StringComparison.OrdinalIgnoreCase) != true)
            return cached;

        return await LookupOfficialTitleAsync(files[0].SeriesTitle, cacheDir, ct)
               ?? await _tvMaze.EnsurePortugueseAsync(cacheDir, ct)
               ?? cached;
    }

    private async Task<SeriesMetadata?> LookupOfficialTitleAsync(string localTitle, string cacheDir, CancellationToken ct)
    {
        try
        {
            var lookup = await _titles.LookupAsync(localTitle, ct);
            if (lookup is null || string.IsNullOrWhiteSpace(lookup.Title))
                return null;

            Directory.CreateDirectory(cacheDir);
            FileUtil.Unhide(cacheDir);
            var metadata = new SeriesMetadata
            {
                Title = lookup.Title,
                Synopsis = lookup.Synopsis,
                Language = "pt-BR"
            };

            if (!string.IsNullOrWhiteSpace(lookup.PosterUrl))
            {
                metadata.PosterFile = "poster.jpg";
                metadata.BannerFile = "poster.jpg";
                await _titles.DownloadPosterAsync(lookup.PosterUrl, Path.Combine(cacheDir, metadata.PosterFile), ct);
            }

            FileUtil.TryWriteAllText(Path.Combine(cacheDir, "metadata.json"), JsonUtil.Serialize(metadata), out _);
            return metadata;
        }
        catch
        {
            return null;
        }
    }

    public async Task EnsurePortugueseAsync(string seriesKey, CancellationToken ct = default)
    {
        var files = _files.Where(f => string.Equals(f.SeriesKey, seriesKey, StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0)
            return;

        var cacheDir = ProgressStore.CacheDirectory(files[0].SeriesHome, files[0].SeriesKey);
        await _tvMaze.EnsurePortugueseAsync(cacheDir, ct);
    }

    private SeriesCard BuildCard(List<MediaFile> files, Func<string, string?> toUrl)
    {
        var home = files[0].SeriesHome;
        var progress = _progress.GetOrCreate(home, files[0].SeriesKey, files[0].SeriesTitle);
        var cacheDir = ProgressStore.CacheDirectory(home, files[0].SeriesKey);
        var meta = _tvMaze.LoadCache(cacheDir);
        var episodeKeys = files.Where(f => f.Identified)
            .Select(f => EpisodeParser.EpisodeKey(f.Season!.Value, f.Episode!.Value, f.EpisodeEnd))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var isMovie = episodeKeys.Count == 0;
        if (isMovie)
        {
            var movieKeys = files.Select(f => "file:" + f.RelativePath).ToList();
            var watchedMovies = movieKeys.Count(key => progress.Episodes.TryGetValue(key, out var ep) && ep.Watched);
            var inProgress = movieKeys.Any(key =>
                progress.Episodes.TryGetValue(key, out var ep) && !ep.Watched && ep.PositionSeconds > 1);
            return new SeriesCard
            {
                Key = files[0].SeriesKey,
                Title = meta?.Title is { Length: > 0 } ? meta.Title : files[0].SeriesTitle,
                Synopsis = meta?.Synopsis ?? "",
                PosterUrl = ToCachedUrl(cacheDir, meta?.PosterFile, toUrl),
                BannerUrl = ToCachedUrl(cacheDir, meta?.BannerFile ?? meta?.PosterFile, toUrl),
                EpisodeCount = movieKeys.Count,
                WatchedCount = watchedMovies,
                IsMovie = true,
                InProgress = inProgress,
                HomeFolder = home
            };
        }

        var watched = episodeKeys.Count(key => progress.Episodes.TryGetValue(key, out var ep) && ep.Watched);

        return new SeriesCard
        {
            Key = files[0].SeriesKey,
            Title = meta?.Title is { Length: > 0 } ? meta.Title : files[0].SeriesTitle,
            Synopsis = meta?.Synopsis ?? "",
            PosterUrl = ToCachedUrl(cacheDir, meta?.PosterFile, toUrl),
            BannerUrl = ToCachedUrl(cacheDir, meta?.BannerFile ?? meta?.PosterFile, toUrl),
            EpisodeCount = episodeKeys.Count,
            WatchedCount = watched,
            HomeFolder = home
        };
    }

    private static EpisodeItem BuildEpisode(
        List<MediaFile> versions,
        SeriesProgressFile progress,
        SeriesMetadata? meta,
        string cacheDir,
        Func<string, string?> toUrl)
    {
        var first = versions[0];
        var key = EpisodeParser.EpisodeKey(first.Season!.Value, first.Episode!.Value, first.EpisodeEnd);
        progress.Episodes.TryGetValue(key, out var epProgress);
        var cached = meta?.Episodes.FirstOrDefault(e => e.Season == first.Season && e.Episode == first.Episode);
        var duration = epProgress?.DurationSeconds ?? 0;
        var position = epProgress?.PositionSeconds ?? 0;
        var watched = epProgress?.Watched ?? false;
        var ratio = watched ? 1 : duration > 0 ? Math.Clamp(position / duration, 0, 1) : 0;
        var stillUrl = ToCachedUrl(cacheDir, cached?.StillFile, toUrl);
        if (stillUrl is null)
        {
            var thumb = ThumbnailService.Ensure(first.FullPath, cacheDir, key);
            stillUrl = thumb is null ? null : toUrl(thumb);
        }

        return new EpisodeItem
        {
            Key = key,
            Season = first.Season!.Value,
            Episode = first.Episode!.Value,
            EpisodeEnd = first.EpisodeEnd,
            Label = EpisodeParser.EpisodeLabel(first.Season.Value, first.Episode.Value, first.EpisodeEnd),
            Title = string.IsNullOrWhiteSpace(cached?.Title) ? first.FileName : cached!.Title,
            Synopsis = cached?.Synopsis ?? "",
            StillUrl = stillUrl,
            Watched = watched,
            PositionSeconds = position,
            DurationSeconds = duration,
            Progress = ratio,
            Versions = versions
                .OrderByDescending(v => QualityRank(v.Quality))
                .Select(v => new EpisodeVersion
                {
                    RelativePath = v.RelativePath,
                    FileName = v.FileName,
                    Quality = v.Quality
                })
                .ToList()
        };
    }

    private static ContinueInfo? BuildContinue(SeriesDetail detail, SeriesProgressFile progress)
    {
        var episodes = detail.Seasons.SelectMany(s => s.Episodes).ToList();
        if (episodes.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(progress.LastEpisodeKey))
        {
            var last = episodes.FirstOrDefault(e => e.Key == progress.LastEpisodeKey);
            if (last is not null)
            {
                if (!last.Watched)
                {
                    return new ContinueInfo
                    {
                        EpisodeKey = last.Key,
                        Label = last.Label,
                        PositionSeconds = last.PositionSeconds,
                        ButtonText = last.PositionSeconds > 1
                            ? $"Continuar de {FormatTime(last.PositionSeconds)}"
                            : $"Assistir {last.Label}"
                    };
                }

                var next = NextEpisode(episodes, last);
                if (next is not null)
                {
                    return new ContinueInfo
                    {
                        EpisodeKey = next.Key,
                        Label = next.Label,
                        PositionSeconds = next.Watched ? 0 : next.PositionSeconds,
                        ButtonText = next.PositionSeconds > 1 && !next.Watched
                            ? $"Continuar de {FormatTime(next.PositionSeconds)}"
                            : $"Assistir {next.Label}"
                    };
                }

                var first = episodes[0];
                return new ContinueInfo
                {
                    EpisodeKey = first.Key,
                    Label = first.Label,
                    PositionSeconds = 0,
                    RestartSeries = true,
                    ButtonText = "Assistir de novo"
                };
            }
        }

        var resume = episodes.FirstOrDefault(e => !e.Watched) ?? episodes[0];
        return new ContinueInfo
        {
            EpisodeKey = resume.Key,
            Label = resume.Label,
            PositionSeconds = resume.Watched ? 0 : resume.PositionSeconds,
            RestartSeries = resume.Watched && episodes.All(e => e.Watched),
            ButtonText = resume.PositionSeconds > 1 && !resume.Watched
                ? $"Continuar de {FormatTime(resume.PositionSeconds)}"
                : episodes.All(e => e.Watched) ? "Assistir de novo" : $"Assistir {resume.Label}"
        };
    }

    private static EpisodeItem? NextEpisode(List<EpisodeItem> episodes, EpisodeItem current)
    {
        var index = episodes.FindIndex(e => e.Key == current.Key);
        return index >= 0 && index < episodes.Count - 1 ? episodes[index + 1] : null;
    }

    private static string? ToCachedUrl(string cacheDir, string? fileName, Func<string, string?> toUrl)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;
        var path = Path.Combine(cacheDir, fileName);
        return File.Exists(path) ? toUrl(path) : null;
    }

    private static int QualityRank(string? quality) => quality switch
    {
        "2160p" or "4k" => 4,
        "1080p" => 3,
        "720p" => 2,
        "480p" => 1,
        _ => 0
    };

    public static string FormatTime(double seconds)
    {
        var total = Math.Max(0, (int)Math.Floor(seconds));
        var ts = TimeSpan.FromSeconds(total);
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");
    }
}
