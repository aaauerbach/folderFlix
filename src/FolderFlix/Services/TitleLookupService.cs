using System.Text.Json;
using System.Text.RegularExpressions;
using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class TitleLookupService
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "of", "de", "da", "do", "das", "dos", "na", "no", "em", "um", "uma", "para", "por", "com"
    };

    private readonly HttpClient _http;

    public TitleLookupService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FolderFlix/1.0 (https://github.com/aaauerbach/folderFlix)");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public async Task<TitleLookup?> LookupAsync(string rawTitle, CancellationToken ct = default)
    {
        var query = EpisodeParser.CleanTitle(rawTitle);
        if (query.Length < 3)
            return null;

        var hits = await SearchAsync(query, ct);
        if (hits.Count == 0)
            return null;

        var best = hits
            .Select(hit => (hit, score: ScoreHit(query, hit)))
            .Where(item => item.score > 0)
            .OrderByDescending(item => item.score)
            .Select(item => item.hit)
            .FirstOrDefault();
        if (best is null)
            return null;

        var page = await LoadPageAsync(best.Title, ct);
        if (page is null)
            return null;

        var official = await FirstOfficialTitleAsync(query, page, ct);
        if (string.IsNullOrWhiteSpace(official) || TokenCoverage(query, official) < 0.6)
            return null;

        return new TitleLookup
        {
            Title = official,
            Synopsis = FirstParagraph(page.Extract),
            PosterUrl = page.PosterUrl
        };
    }

    public async Task DownloadPosterAsync(string url, string target, CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return;
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(target);
            await input.CopyToAsync(output, ct);
        }
        catch
        {
            // poster is optional
        }
    }

    private async Task<List<WikiSearchHit>> SearchAsync(string query, CancellationToken ct)
    {
        var hits = new List<WikiSearchHit>();
        var url = "https://pt.wikipedia.org/w/api.php?action=query&list=search&srlimit=5&format=json&srsearch="
                  + Uri.EscapeDataString(query);
        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
            return hits;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("query", out var queryNode) ||
            !queryNode.TryGetProperty("search", out var search))
            return hits;

        foreach (var item in search.EnumerateArray())
        {
            hits.Add(new WikiSearchHit
            {
                Title = item.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "",
                Snippet = StripHtml(item.TryGetProperty("snippet", out var snippet) ? snippet.GetString() : null)
            });
        }

        return hits;
    }

    private async Task<WikiPage?> LoadPageAsync(string title, CancellationToken ct)
    {
        var url = "https://pt.wikipedia.org/w/api.php?action=query&prop=extracts|pageimages|pageprops"
                  + "&exintro=1&explaintext=1&piprop=original|thumbnail&format=json&titles="
                  + Uri.EscapeDataString(title);
        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
            return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("query", out var queryNode) ||
            !queryNode.TryGetProperty("pages", out var pages))
            return null;

        foreach (var page in pages.EnumerateObject())
        {
            var value = page.Value;
            if (value.TryGetProperty("missing", out _))
                continue;

            string? poster = null;
            if (value.TryGetProperty("original", out var original) && original.TryGetProperty("source", out var originalUrl))
                poster = originalUrl.GetString();
            else if (value.TryGetProperty("thumbnail", out var thumb) && thumb.TryGetProperty("source", out var thumbUrl))
                poster = thumbUrl.GetString();

            string? wikiId = null;
            if (value.TryGetProperty("pageprops", out var props) && props.TryGetProperty("wikibase_item", out var wiki))
                wikiId = wiki.GetString();

            return new WikiPage
            {
                Title = value.TryGetProperty("title", out var pageTitle) ? pageTitle.GetString() ?? title : title,
                Extract = value.TryGetProperty("extract", out var extract) ? extract.GetString() ?? "" : "",
                PosterUrl = poster,
                WikiId = wikiId
            };
        }

        return null;
    }

    private async Task<string?> FirstOfficialTitleAsync(string query, WikiPage page, CancellationToken ct)
    {
        var candidates = new List<string>();
        var bra = Regex.Match(page.Extract, @"\(bra:\s*(?<title>[^;)]+)", RegexOptions.IgnoreCase);
        if (bra.Success)
            candidates.Add(bra.Groups["title"].Value.Trim());

        if (!string.IsNullOrWhiteSpace(page.WikiId))
        {
            var ptBr = await ReadPortugueseLabelAsync(page.WikiId, ct);
            if (!string.IsNullOrWhiteSpace(ptBr))
                candidates.Add(ptBr);
        }

        candidates.Add(page.Title);
        return candidates
            .Where(title => TokenCoverage(query, title) >= 0.6)
            .OrderByDescending(title => TokenCoverage(query, title))
            .ThenByDescending(title => title.Contains(':') ? 1 : 0)
            .FirstOrDefault();
    }

    private async Task<string?> ReadPortugueseLabelAsync(string wikiId, CancellationToken ct)
    {
        try
        {
            var url = "https://www.wikidata.org/w/api.php?action=wbgetentities&props=labels&languages=pt-br|pt&format=json&ids="
                      + Uri.EscapeDataString(wikiId);
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("entities", out var entities) ||
                !entities.TryGetProperty(wikiId, out var entity) ||
                !entity.TryGetProperty("labels", out var labels))
                return null;

            if (labels.TryGetProperty("pt-br", out var ptBr) && ptBr.TryGetProperty("value", out var ptBrValue))
                return ptBrValue.GetString();
            if (labels.TryGetProperty("pt", out var pt) && pt.TryGetProperty("value", out var ptValue))
                return ptValue.GetString();
        }
        catch
        {
            // Wikipedia extract is enough when Wikidata is unavailable
        }

        return null;
    }

    private static double ScoreHit(string query, WikiSearchHit hit)
    {
        var coverage = TokenCoverage(query, hit.Title + " " + hit.Snippet);
        if (coverage < 0.6)
            return 0;

        var score = coverage * 10;
        var blob = (hit.Title + " " + hit.Snippet).ToLowerInvariant();
        if (blob.Contains("bra:"))
            score += 5;
        if (blob.Contains("filme"))
            score += 3;
        if (blob.Contains("série") || blob.Contains("serie"))
            score += 1;
        if (hit.Title.Contains("série de", StringComparison.OrdinalIgnoreCase) ||
            hit.Title.Contains("bilheteria", StringComparison.OrdinalIgnoreCase) ||
            hit.Title.StartsWith("Lista ", StringComparison.OrdinalIgnoreCase))
            score -= 4;
        return score;
    }

    private static double TokenCoverage(string query, string candidate)
    {
        var wanted = Tokens(query);
        if (wanted.Length == 0)
            return 0;
        var have = new HashSet<string>(Tokens(candidate), StringComparer.OrdinalIgnoreCase);
        var matched = wanted.Count(token => have.Contains(token));
        return (double)matched / wanted.Length;
    }

    private static string[] Tokens(string text)
    {
        return EpisodeParser.MakeSeriesKey(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= 3 && !StopWords.Contains(token))
            .ToArray();
    }

    private static string FirstParagraph(string extract)
    {
        if (string.IsNullOrWhiteSpace(extract))
            return "";
        var paragraph = extract.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? extract;
        var bra = Regex.Match(paragraph, @"\(bra:\s*(?<title>[^;)]+)[^)]*\)\s*(?<rest>.*)", RegexOptions.IgnoreCase);
        if (bra.Success)
            paragraph = bra.Groups["title"].Value.Trim() + " " + bra.Groups["rest"].Value.Trim();
        paragraph = Regex.Replace(paragraph, @"\s*\((?:bra|prt):[^)]*\)", "", RegexOptions.IgnoreCase);
        paragraph = Regex.Replace(paragraph, @"\s+", " ").Trim();
        return paragraph.Length <= 420 ? paragraph : paragraph[..420].TrimEnd() + "…";
    }

    private static string StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";
        return Regex.Replace(html, "<.*?>", " ");
    }

    private sealed class WikiSearchHit
    {
        public string Title { get; set; } = "";
        public string Snippet { get; set; } = "";
    }

    private sealed class WikiPage
    {
        public string Title { get; set; } = "";
        public string Extract { get; set; } = "";
        public string? PosterUrl { get; set; }
        public string? WikiId { get; set; }
    }
}
