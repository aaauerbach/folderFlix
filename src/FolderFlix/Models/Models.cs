namespace FolderFlix.Models;

public sealed class AppSettings
{
    public string? LastFolder { get; set; }
    public string? LastSeriesKey { get; set; }
    public string? DefaultPlayer { get; set; }
    public bool DefaultPlayerConfirmed { get; set; }
    public string ViewMode { get; set; } = "grid";
    public int VlcPort { get; set; } = 8080;
    public string VlcPassword { get; set; } = "";
    public int MpcPort { get; set; } = 13579;
    public bool WizardSeen { get; set; }
    public string? CustomPlayerPath { get; set; }
    public int TelemetryIntervalSeconds { get; set; } = 1;
}

public sealed class PlayerInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ExePath { get; set; } = "";
    public bool HasTelemetry { get; set; }
}

public sealed class ParsedEpisode
{
    public string SeriesTitle { get; set; } = "";
    public string SeriesKey { get; set; } = "";
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public int? EpisodeEnd { get; set; }
    public string? Quality { get; set; }
    public bool Identified { get; set; }
}

public sealed class MediaFile
{
    public string FullPath { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string SeriesTitle { get; set; } = "";
    public string SeriesKey { get; set; } = "";
    public string SeriesHome { get; set; } = "";
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public int? EpisodeEnd { get; set; }
    public string? Quality { get; set; }
    public bool Identified { get; set; }
}

public sealed class EpisodeVersion
{
    public string RelativePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string? Quality { get; set; }
}

public sealed class EpisodeItem
{
    public string Key { get; set; } = "";
    public int Season { get; set; }
    public int Episode { get; set; }
    public int? EpisodeEnd { get; set; }
    public string Label { get; set; } = "";
    public string Title { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string? StillUrl { get; set; }
    public bool Identified { get; set; } = true;
    public bool Watched { get; set; }
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public double Progress { get; set; }
    public List<EpisodeVersion> Versions { get; set; } = [];
}

public sealed class SeasonGroup
{
    public int Season { get; set; }
    public string Label { get; set; } = "";
    public List<EpisodeItem> Episodes { get; set; } = [];
}

public sealed class SeriesCard
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string? PosterUrl { get; set; }
    public string? BannerUrl { get; set; }
    public int EpisodeCount { get; set; }
    public int WatchedCount { get; set; }
    public bool IsMovie { get; set; }
    public bool InProgress { get; set; }
    public string HomeFolder { get; set; } = "";
}

public sealed class ContinueInfo
{
    public string EpisodeKey { get; set; } = "";
    public string Label { get; set; } = "";
    public double PositionSeconds { get; set; }
    public string ButtonText { get; set; } = "";
    public bool RestartSeries { get; set; }
}

public sealed class SeriesDetail
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string? PosterUrl { get; set; }
    public string? BannerUrl { get; set; }
    public string HomeFolder { get; set; } = "";
    public int? TvMazeId { get; set; }
    public ContinueInfo? Continue { get; set; }
    public List<SeasonGroup> Seasons { get; set; } = [];
    public List<EpisodeItem> Unidentified { get; set; } = [];
}

public sealed class LibrarySnapshot
{
    public string? RootFolder { get; set; }
    public bool WriteProtected { get; set; }
    public string? WriteWarning { get; set; }
    public List<SeriesCard> Series { get; set; } = [];
    public string? OpenSeriesKey { get; set; }
}

public sealed class EpisodeProgress
{
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public bool Watched { get; set; }
    public string? LastFileRelative { get; set; }
    public string? Player { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}

public sealed class ManualOverride
{
    public string? SeriesTitle { get; set; }
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public int? EpisodeEnd { get; set; }
}

public sealed class SeriesProgressFile
{
    public string SeriesTitle { get; set; } = "";
    public string SeriesKey { get; set; } = "";
    public int? TvMazeId { get; set; }
    public string? LastEpisodeKey { get; set; }
    public string? LastFileRelative { get; set; }
    public double LastPositionSeconds { get; set; }
    public string? LastPlayer { get; set; }
    public DateTimeOffset? LastPlayedUtc { get; set; }
    public Dictionary<string, EpisodeProgress> Episodes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ManualOverride> Overrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class CachedEpisodeMeta
{
    public int Season { get; set; }
    public int Episode { get; set; }
    public string Title { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string? TitleSource { get; set; }
    public string? SynopsisSource { get; set; }
    public string? StillFile { get; set; }
}

public sealed class SeriesMetadata
{
    public int? TvMazeId { get; set; }
    public string Title { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string? SynopsisSource { get; set; }
    public string Language { get; set; } = "";
    public string? PosterFile { get; set; }
    public string? BannerFile { get; set; }
    public List<CachedEpisodeMeta> Episodes { get; set; } = [];
}

public sealed class TitleLookup
{
    public string Title { get; set; } = "";
    public string Synopsis { get; set; } = "";
    public string? PosterUrl { get; set; }
}

public sealed class TvMazeSearchHit
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Premiered { get; set; }
    public string? Language { get; set; }
    public string? PosterUrl { get; set; }
}

public sealed class PlaybackSnapshot
{
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public bool Available { get; set; }
}

public sealed class HostRequest
{
    public string Id { get; set; } = "";
    public string Action { get; set; } = "";
    public System.Text.Json.JsonElement Payload { get; set; }
}

public sealed class HostResponse
{
    public string Id { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public object? Data { get; set; }
}
