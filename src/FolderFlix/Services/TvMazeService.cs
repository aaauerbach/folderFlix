using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class TvMazeService
{
    private readonly HttpClient _http;
    private readonly TranslationService _translate = new();

    public TvMazeService()
    {
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FolderFlix/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public async Task<List<TvMazeSearchHit>> SearchAsync(string query, CancellationToken ct = default)
    {
        var hits = new List<TvMazeSearchHit>();
        if (string.IsNullOrWhiteSpace(query))
            return hits;

        var url = "https://api.tvmaze.com/search/shows?q=" + Uri.EscapeDataString(query.Trim());
        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
            return hits;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("show", out var show))
                continue;
            hits.Add(new TvMazeSearchHit
            {
                Id = show.GetProperty("id").GetInt32(),
                Name = show.GetProperty("name").GetString() ?? "",
                Premiered = show.TryGetProperty("premiered", out var premiered) ? premiered.GetString() : null,
                Language = show.TryGetProperty("language", out var language) ? language.GetString() : null,
                PosterUrl = ReadImage(show, "medium") ?? ReadImage(show, "original")
            });
        }

        return hits;
    }

    public async Task<SeriesMetadata?> FetchAndCacheAsync(int showId, string cacheDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(cacheDir);
        FileUtil.Unhide(cacheDir);

        using var showResponse = await _http.GetAsync($"https://api.tvmaze.com/shows/{showId}", ct);
        if (!showResponse.IsSuccessStatusCode)
            return null;

        await using var showStream = await showResponse.Content.ReadAsStreamAsync(ct);
        using var showDoc = await JsonDocument.ParseAsync(showStream, cancellationToken: ct);
        var show = showDoc.RootElement;

        var metadata = new SeriesMetadata
        {
            TvMazeId = showId,
            Title = show.GetProperty("name").GetString() ?? "",
            Synopsis = StripHtml(show.TryGetProperty("summary", out var summary) ? summary.GetString() : null),
            Language = show.TryGetProperty("language", out var language) ? language.GetString() ?? "" : ""
        };

        var posterUrl = ReadImage(show, "original") ?? ReadImage(show, "medium");
        if (!string.IsNullOrWhiteSpace(posterUrl))
        {
            metadata.PosterFile = "poster.jpg";
            await DownloadAsync(posterUrl, Path.Combine(cacheDir, metadata.PosterFile), ct);
        }

        var bannerUrl = await FindBannerAsync(showId, ct) ?? posterUrl;
        if (!string.IsNullOrWhiteSpace(bannerUrl))
        {
            metadata.BannerFile = "banner.jpg";
            await DownloadAsync(bannerUrl, Path.Combine(cacheDir, metadata.BannerFile), ct);
        }

        using var epResponse = await _http.GetAsync($"https://api.tvmaze.com/shows/{showId}/episodes?specials=1", ct);
        if (epResponse.IsSuccessStatusCode)
        {
            await using var epStream = await epResponse.Content.ReadAsStreamAsync(ct);
            using var epDoc = await JsonDocument.ParseAsync(epStream, cancellationToken: ct);
            foreach (var ep in epDoc.RootElement.EnumerateArray())
            {
                var season = ep.TryGetProperty("season", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0;
                var number = ep.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 0;
                var stillUrl = ReadImage(ep, "original") ?? ReadImage(ep, "medium");
                string? stillFile = null;
                if (!string.IsNullOrWhiteSpace(stillUrl) && number > 0)
                {
                    stillFile = $"s{season:00}e{number:00}.jpg";
                    await DownloadAsync(stillUrl, Path.Combine(cacheDir, stillFile), ct);
                }

                metadata.Episodes.Add(new CachedEpisodeMeta
                {
                    Season = season,
                    Episode = number,
                    Title = ep.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                    Synopsis = StripHtml(ep.TryGetProperty("summary", out var epSummary) ? epSummary.GetString() : null),
                    StillFile = stillFile
                });
            }
        }

        await TranslateMetadataAsync(metadata, LoadCache(cacheDir), ct);
        FileUtil.TryWriteAllText(Path.Combine(cacheDir, "metadata.json"), JsonUtil.Serialize(metadata), out _);
        return metadata;
    }

    public async Task<SeriesMetadata?> EnsurePortugueseAsync(string cacheDir, CancellationToken ct = default)
    {
        var metadata = LoadCache(cacheDir);
        if (metadata is null)
            return null;
        if (!NeedsTranslation(metadata))
            return metadata;

        await TranslateMetadataAsync(metadata, metadata, ct);
        FileUtil.TryWriteAllText(Path.Combine(cacheDir, "metadata.json"), JsonUtil.Serialize(metadata), out _);
        return metadata;
    }

    public SeriesMetadata? LoadCache(string cacheDir)
    {
        var path = Path.Combine(cacheDir, "metadata.json");
        try
        {
            if (!File.Exists(path))
                return null;
            return JsonUtil.Deserialize<SeriesMetadata>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    public void ReplaceImage(string cacheDir, string kind, string sourcePath)
    {
        Directory.CreateDirectory(cacheDir);
        var targetName = kind switch
        {
            "banner" => "banner.jpg",
            "still" => Path.GetFileName(sourcePath),
            _ => "poster.jpg"
        };
        File.Copy(sourcePath, Path.Combine(cacheDir, targetName), overwrite: true);

        var metadata = LoadCache(cacheDir) ?? new SeriesMetadata();
        if (kind == "banner")
            metadata.BannerFile = "banner.jpg";
        else if (kind != "still")
            metadata.PosterFile = "poster.jpg";
        FileUtil.TryWriteAllText(Path.Combine(cacheDir, "metadata.json"), JsonUtil.Serialize(metadata), out _);
    }

    private async Task<string?> FindBannerAsync(int showId, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync($"https://api.tvmaze.com/shows/{showId}/images", ct);
            if (!response.IsSuccessStatusCode)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            string? background = null;
            string? banner = null;
            foreach (var image in doc.RootElement.EnumerateArray())
            {
                var type = image.TryGetProperty("type", out var t) ? t.GetString() : null;
                var url = ReadNested(image, "resolutions", "original", "url") ?? ReadNested(image, "resolutions", "medium", "url");
                if (string.IsNullOrWhiteSpace(url))
                    continue;
                if (type == "background")
                    background ??= url;
                if (type == "banner")
                    banner ??= url;
            }

            return background ?? banner;
        }
        catch
        {
            return null;
        }
    }

    private async Task DownloadAsync(string url, string target, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return;
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(target);
            await input.CopyToAsync(output, ct);
            // imagens ficam visíveis para o WebView2 conseguir carregar
        }
        catch
        {
            // cache miss is acceptable
        }
    }

    private static string? ReadImage(JsonElement element, string size)
    {
        if (!element.TryGetProperty("image", out var image) || image.ValueKind != JsonValueKind.Object)
            return null;
        return image.TryGetProperty(size, out var value) ? value.GetString() : null;
    }

    private static string? ReadNested(JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var part in path)
        {
            if (!current.TryGetProperty(part, out current))
                return null;
        }

        return current.GetString();
    }

    private async Task TranslateMetadataAsync(SeriesMetadata metadata, SeriesMetadata? previous, CancellationToken ct)
    {
        metadata.Synopsis = await TranslateFieldAsync(
            metadata.Synopsis,
            previous?.SynopsisSource ?? previous?.Synopsis,
            previous?.Synopsis,
            source => metadata.SynopsisSource = source,
            ct);

        foreach (var episode in metadata.Episodes)
        {
            var old = previous?.Episodes.FirstOrDefault(e => e.Season == episode.Season && e.Episode == episode.Episode);
            episode.Title = await TranslateFieldAsync(
                episode.Title,
                old?.TitleSource ?? old?.Title,
                old?.Title,
                source => episode.TitleSource = source,
                ct);
            episode.Synopsis = await TranslateFieldAsync(
                episode.Synopsis,
                old?.SynopsisSource ?? old?.Synopsis,
                old?.Synopsis,
                source => episode.SynopsisSource = source,
                ct);
        }
    }

    private async Task<string> TranslateFieldAsync(
        string current,
        string? previousSource,
        string? previousTranslated,
        Action<string?> setSource,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            setSource(null);
            return current;
        }

        if (!_translate.LooksEnglish(current))
        {
            setSource(current);
            return current;
        }

        setSource(current);
        if (!string.IsNullOrWhiteSpace(previousTranslated) &&
            string.Equals(previousSource, current, StringComparison.Ordinal) &&
            !_translate.LooksEnglish(previousTranslated))
        {
            return previousTranslated;
        }

        return await _translate.ToPortugueseAsync(current, ct);
    }

    private bool NeedsTranslation(SeriesMetadata metadata) =>
        _translate.LooksEnglish(metadata.Synopsis) ||
        metadata.Episodes.Any(e => _translate.LooksEnglish(e.Title) || _translate.LooksEnglish(e.Synopsis));

    private static string StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";
        var text = Regex.Replace(html, "<.*?>", " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }
}
