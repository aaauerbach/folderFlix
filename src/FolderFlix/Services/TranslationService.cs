using System.Text;
using System.Text.Json;

namespace FolderFlix.Services;

public sealed class TranslationService
{
    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _memory = new(StringComparer.Ordinal);

    public TranslationService()
    {
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FolderFlix/1.0");
    }

    public bool LooksEnglish(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var padded = " " + text.ToLowerInvariant() + " ";
        var english = CountHits(padded, " the ", " and ", " of ", " to ", " with ", " will ", " that ", " this ", " from ", " for ", " his ", " her ");
        var portuguese = CountHits(padded, " de ", " da ", " do ", " que ", " para ", " uma ", " não ", " com ", "ção", "ões", " em ", " os ", " as ");
        return english >= 2 && english > portuguese;
    }

    public async Task<string> ToPortugueseAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text) || !LooksEnglish(text))
            return text;

        if (_memory.TryGetValue(text, out var cached))
            return cached;

        var translated = await TranslateGoogleAsync(text, ct) ?? await TranslateMyMemoryAsync(text, ct);
        if (string.IsNullOrWhiteSpace(translated) || string.Equals(translated, text, StringComparison.Ordinal))
            return text;

        _memory[text] = translated;
        return translated;
    }

    private async Task<string?> TranslateGoogleAsync(string text, CancellationToken ct)
    {
        try
        {
            var chunks = SplitChunks(text, 800);
            var builder = new StringBuilder();
            foreach (var chunk in chunks)
            {
                var url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=pt&dt=t&q="
                          + Uri.EscapeDataString(chunk);
                using var response = await _http.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode)
                    return null;

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                    return null;

                foreach (var part in doc.RootElement[0].EnumerateArray())
                {
                    if (part.ValueKind == JsonValueKind.Array && part.GetArrayLength() > 0)
                        builder.Append(part[0].GetString());
                }
            }

            var result = builder.ToString().Trim();
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> TranslateMyMemoryAsync(string text, CancellationToken ct)
    {
        try
        {
            var chunks = SplitChunks(text, 450);
            var builder = new StringBuilder();
            foreach (var chunk in chunks)
            {
                var url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(chunk) + "&langpair=en|pt-BR";
                using var response = await _http.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode)
                    return null;

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("responseData", out var data) ||
                    !data.TryGetProperty("translatedText", out var translated))
                    return null;

                var piece = translated.GetString();
                if (string.IsNullOrWhiteSpace(piece))
                    return null;
                if (builder.Length > 0)
                    builder.Append(' ');
                builder.Append(piece.Trim());
            }

            var result = builder.ToString().Trim();
            return string.IsNullOrWhiteSpace(result) ? null : result;
        }
        catch
        {
            return null;
        }
    }

    private static List<string> SplitChunks(string text, int maxLength)
    {
        if (text.Length <= maxLength)
            return [text];

        var chunks = new List<string>();
        var remaining = text.Trim();
        while (remaining.Length > maxLength)
        {
            var split = remaining.LastIndexOfAny(['.', '!', '?', ';'], maxLength - 1);
            if (split < maxLength / 3)
                split = remaining.LastIndexOf(' ', maxLength - 1);
            if (split < maxLength / 3)
                split = maxLength;
            else
                split += 1;

            chunks.Add(remaining[..split].Trim());
            remaining = remaining[split..].Trim();
        }

        if (remaining.Length > 0)
            chunks.Add(remaining);
        return chunks;
    }

    private static int CountHits(string text, params string[] needles) =>
        needles.Count(needle => text.Contains(needle, StringComparison.Ordinal));
}
