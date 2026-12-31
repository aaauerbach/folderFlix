using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FolderFlix.Models;

namespace FolderFlix.Services;

public static class EpisodeParser
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".avi", ".webm"
    };

    private static readonly HashSet<string> IgnoredFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "subs", "sub", "subtitles", "legendas", "sample", "samples", "extras", "extra",
        "featurettes", "featurette", "trailers", "trailer", ".series-cache"
    };

    private static readonly string[] ReleaseTags =
    [
        "web-dl", "webdl", "webrip", "web-rip", "web", "bluray", "blu-ray", "brrip", "bdrip",
        "hdrip", "hdtv", "dvdrip", "hdcam", "camrip", "full hd", "fullhd", "hd",
        "2160p", "1080p", "720p", "480p", "4k", "uhd", "hdr", "hdr10", "dv",
        "x264", "x265", "h264", "h265", "h.264", "h.265", "hevc", "avc", "xvid", "divx",
        "aac", "ac3", "eac3", "dts", "truehd", "atmos", "flac",
        "nacional", "dual", "dublado", "legendado",
        "5.1", "7.1", "2.0",
        "proper", "repack", "internal", "limited", "extended",
        "amzn", "nf", "dsnp", "hmax", "max", "atvp", "hulu", "pcok",
        "10bit", "8bit", "remux"
    ];

    private static readonly Regex SeasonEpisodeRegex = new(
        @"[Ss](?<s>\d{1,2})[\s._-]*[Ee](?<e>\d{1,3})(?:[\s._-]*[Ee](?<e2>\d{1,3}))?",
        RegexOptions.Compiled);

    private static readonly Regex NxRegex = new(
        @"(?<!\d)(?<s>\d{1,2})x(?<e>\d{1,3})(?!\d)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SeasonWordRegex = new(
        @"(?:season|temporada|temp)[\s._-]*(?<s>\d{1,2})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex FolderSeasonRegex = new(
        @"(?:^|[\s._-])(?:S|T)(?<s>\d{1,2})(?:$|[\s._-])|(?:season|temporada|temp)[\s._-]*(?<s2>\d{1,2})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SpecialsRegex = new(
        @"(?:^|[\s._-])(?:S00|specials?|especiais|especial)(?:$|[\s._-])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex EpisodeWordRegex = new(
        @"(?:episode|episodio|episódio|ep)[\s._-]*(?<e>\d{1,3})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex BareNumberRegex = new(
        @"^(?<e>\d{1,3})$",
        RegexOptions.Compiled);

    private static readonly Regex TrailingEpisodeRegex = new(
        @"^(?<title>.+?)[\s._-]+(?<e>\d{1,3})$",
        RegexOptions.Compiled);

    private static readonly Regex QualityRegex = new(
        @"\b(?<q>2160p|1080p|720p|480p|4k)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex YearRegex = new(
        @"\b(?:19|20)\d{2}\b",
        RegexOptions.Compiled);

    private static readonly Regex ReleaseCutRegex = new(
        @"(?:^|[\s._-])(?:2160p|1080p|720p|480p|4k|uhd|web-?dl|webrip|bluray|blu-ray|bdrip|brrip|hdtv|hdrip|dvdrip|hdcam|x264|x265|h\.?264|h\.?265|hevc|full[\s._-]*hd|dual|dublado|legendado|nacional|repack|proper|remux|10bit|8bit|amzn|dsnp|hmax)(?=$|[\s._-])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool IsVideoFile(string path)
    {
        var ext = Path.GetExtension(path);
        return VideoExtensions.Contains(ext);
    }

    public static bool IsIgnoredFolder(string folderName)
    {
        return IgnoredFolderNames.Contains(folderName);
    }

    public static bool IsIgnoredFile(string fileName)
    {
        if (fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            return true;

        var name = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(name))
            return true;

        var lower = name.ToLowerInvariant();
        if (lower.Contains("sample") || lower.Contains("trailer") || lower == "rarbg")
            return true;

        return false;
    }

    public static ParsedEpisode Parse(string filePath, string libraryRoot)
    {
        var fileName = Path.GetFileNameWithoutExtension(filePath);
        var quality = MatchQuality(fileName) ?? MatchQuality(Path.GetFileName(Path.GetDirectoryName(filePath) ?? ""));
        var folders = GetRelativeFolders(filePath, libraryRoot);

        int? season = null;
        int? episode = null;
        int? episodeEnd = null;
        string? titleFromFile = null;

        var se = SeasonEpisodeRegex.Match(fileName);
        if (se.Success)
        {
            season = int.Parse(se.Groups["s"].Value, CultureInfo.InvariantCulture);
            episode = int.Parse(se.Groups["e"].Value, CultureInfo.InvariantCulture);
            if (se.Groups["e2"].Success)
                episodeEnd = int.Parse(se.Groups["e2"].Value, CultureInfo.InvariantCulture);
            titleFromFile = CleanTitle(fileName[..se.Index]);
        }
        else
        {
            var nx = NxRegex.Match(fileName);
            if (nx.Success)
            {
                season = int.Parse(nx.Groups["s"].Value, CultureInfo.InvariantCulture);
                episode = int.Parse(nx.Groups["e"].Value, CultureInfo.InvariantCulture);
                titleFromFile = CleanTitle(fileName[..nx.Index]);
            }
        }

        if (season is null)
        {
            var seasonWord = SeasonWordRegex.Match(fileName);
            if (seasonWord.Success)
                season = int.Parse(seasonWord.Groups["s"].Value, CultureInfo.InvariantCulture);
        }

        if (episode is null)
        {
            var epWord = EpisodeWordRegex.Match(fileName);
            if (epWord.Success)
                episode = int.Parse(epWord.Groups["e"].Value, CultureInfo.InvariantCulture);
        }

        if (episode is null)
        {
            var normalized = NormalizeBareName(fileName);
            var bare = BareNumberRegex.Match(normalized);
            if (bare.Success)
            {
                episode = int.Parse(bare.Groups["e"].Value, CultureInfo.InvariantCulture);
            }
            else
            {
                var trailing = TrailingEpisodeRegex.Match(normalized);
                if (trailing.Success)
                {
                    episode = int.Parse(trailing.Groups["e"].Value, CultureInfo.InvariantCulture);
                    titleFromFile ??= CleanTitle(normalized[..trailing.Index]);
                }
            }
        }

        if (season is null)
            season = FindSeasonInFolders(folders);

        if (season is null && folders.Any(IsSpecialsFolder))
            season = 0;

        if (season == 0 && SpecialsRegex.IsMatch(fileName))
            season = 0;

        var seriesTitle = FirstNonEmpty(
            titleFromFile,
            CleanTitle(Path.GetFileName(Path.GetDirectoryName(filePath) ?? "")),
            folders.Select(CleanTitle).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)),
            CleanTitle(Path.GetFileName(libraryRoot)),
            "Série");

        if (LooksLikeSeasonFolder(seriesTitle) || string.IsNullOrWhiteSpace(seriesTitle))
        {
            seriesTitle = FirstNonEmpty(
                folders.Select(CleanTitle).LastOrDefault(t => !string.IsNullOrWhiteSpace(t) && !LooksLikeSeasonFolder(t)),
                CleanTitle(Path.GetFileName(libraryRoot)),
                "Série");
        }

        var identified = season is not null && episode is not null;
        return new ParsedEpisode
        {
            SeriesTitle = seriesTitle,
            SeriesKey = MakeSeriesKey(seriesTitle),
            Season = season,
            Episode = episode,
            EpisodeEnd = episodeEnd,
            Quality = quality,
            Identified = identified
        };
    }

    public static string MakeSeriesKey(string title)
    {
        var normalized = title.Trim().ToLowerInvariant();
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized.Normalize(NormalizationForm.FormD))
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(ch) || ch == '&')
                sb.Append(ch);
            else if (char.IsWhiteSpace(ch) || ch is '.' or '_' or '-' or '+')
                sb.Append(' ');
        }

        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public static string EpisodeKey(int season, int episode, int? episodeEnd = null)
    {
        return episodeEnd is int end && end != episode
            ? $"S{season:00}E{episode:00}E{end:00}"
            : $"S{season:00}E{episode:00}";
    }

    public static string EpisodeLabel(int season, int episode, int? episodeEnd = null)
    {
        if (episodeEnd is int end && end != episode)
            return $"E{episode:00}–E{end:00}";
        return $"E{episode:00}";
    }

    public static string SeasonLabel(int season) => season == 0 ? "Especial" : $"Temporada {season}";

    public static string CleanTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var text = raw;
        var cut = ReleaseCutRegex.Match(text);
        if (cut.Success && cut.Index > 0)
            text = text[..cut.Index];

        text = SeasonEpisodeRegex.Replace(text, " ");
        text = NxRegex.Replace(text, " ");
        text = SeasonWordRegex.Replace(text, " ");
        text = FolderSeasonRegex.Replace(text, " ");
        text = SpecialsRegex.Replace(text, " ");
        text = YearRegex.Replace(text, " ");
        text = QualityRegex.Replace(text, " ");
        text = StripReleaseTags(text);
        text = text.Replace('.', ' ').Replace('_', ' ').Replace('-', ' ');
        text = StripReleaseTags(text);
        text = Regex.Replace(text, @"\s+", " ").Trim(' ', '-', '.', '_');
        return text;
    }

    private static string StripReleaseTags(string text)
    {
        foreach (var tag in ReleaseTags)
        {
            var pattern = $@"(?<![A-Za-z0-9]){Regex.Escape(tag)}(?![A-Za-z0-9])";
            text = Regex.Replace(text, pattern, " ", RegexOptions.IgnoreCase);
        }

        return text;
    }

    private static string? MatchQuality(string text)
    {
        var match = QualityRegex.Match(text);
        return match.Success ? match.Groups["q"].Value.ToLowerInvariant() : null;
    }

    private static List<string> GetRelativeFolders(string filePath, string libraryRoot)
    {
        var folders = new List<string>();
        var dir = Path.GetDirectoryName(filePath);
        var root = Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        while (!string.IsNullOrEmpty(dir))
        {
            var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            {
                folders.Add(Path.GetFileName(full));
                break;
            }

            folders.Add(Path.GetFileName(full));
            dir = Path.GetDirectoryName(full);
        }

        folders.Reverse();
        return folders;
    }

    private static int? FindSeasonInFolders(IEnumerable<string> folders)
    {
        foreach (var folder in folders.Reverse())
        {
            if (IsSpecialsFolder(folder))
                return 0;

            var match = FolderSeasonRegex.Match(folder);
            if (!match.Success)
                continue;

            var value = match.Groups["s"].Success ? match.Groups["s"].Value : match.Groups["s2"].Value;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var season))
                return season;
        }

        return null;
    }

    private static bool IsSpecialsFolder(string name) => SpecialsRegex.IsMatch(name);

    private static bool LooksLikeSeasonFolder(string name)
    {
        var cleaned = name.Trim();
        return FolderSeasonRegex.IsMatch(cleaned) && string.IsNullOrWhiteSpace(CleanTitle(cleaned));
    }

    private static string NormalizeBareName(string fileName)
    {
        var text = QualityRegex.Replace(fileName, " ");
        text = StripReleaseTags(text);
        text = text.Replace('.', ' ').Replace('_', ' ').Replace('-', ' ').Trim();
        text = StripReleaseTags(text);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return "";
    }
}
