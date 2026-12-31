using System.IO.Pipes;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class TelemetryService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };

    public async Task<PlaybackSnapshot> ReadAsync(string playerId, AppSettings settings, string? mpvPipe, CancellationToken ct)
    {
        try
        {
            return playerId switch
            {
                "mpv" => await ReadMpvAsync(mpvPipe, ct),
                "vlc" => await ReadVlcAsync(settings, ct),
                "mpchc" => await ReadMpcAsync(settings, ct),
                _ => new PlaybackSnapshot()
            };
        }
        catch
        {
            return new PlaybackSnapshot();
        }
    }

    public async Task<bool> TestVlcAsync(AppSettings settings, CancellationToken ct = default)
    {
        var snap = await ReadVlcAsync(settings, ct);
        return snap.Available;
    }

    public async Task<bool> TestMpcAsync(AppSettings settings, CancellationToken ct = default)
    {
        var snap = await ReadMpcAsync(settings, ct);
        return snap.Available;
    }

    private async Task<PlaybackSnapshot> ReadMpvAsync(string? pipeName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pipeName))
            return new PlaybackSnapshot();

        var name = pipeName.Replace(@"\\.\pipe\", "", StringComparison.OrdinalIgnoreCase);
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(1500);
        await pipe.ConnectAsync(timeout.Token);

        var position = await MpvGetDoubleAsync(pipe, "time-pos", timeout.Token);
        var duration = await MpvGetDoubleAsync(pipe, "duration", timeout.Token);
        if (position is null)
            return new PlaybackSnapshot();

        return new PlaybackSnapshot
        {
            Available = true,
            PositionSeconds = position.Value,
            DurationSeconds = duration ?? 0
        };
    }

    private static async Task<double?> MpvGetDoubleAsync(NamedPipeClientStream pipe, string property, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { command = new object[] { "get_property", property } }) + "\n";
        var bytes = Encoding.UTF8.GetBytes(payload);
        await pipe.WriteAsync(bytes, ct);
        await pipe.FlushAsync(ct);

        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        var line = await reader.ReadLineAsync(ct);
        if (string.IsNullOrWhiteSpace(line))
            return null;

        using var doc = JsonDocument.Parse(line);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return data.GetDouble();
    }

    private async Task<PlaybackSnapshot> ReadVlcAsync(AppSettings settings, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{settings.VlcPort}/requests/status.json");
        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + (settings.VlcPassword ?? "")));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            return new PlaybackSnapshot();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;
        var time = root.TryGetProperty("time", out var t) ? t.GetDouble() : 0;
        var length = root.TryGetProperty("length", out var l) ? l.GetDouble() : 0;
        return new PlaybackSnapshot
        {
            Available = true,
            PositionSeconds = time,
            DurationSeconds = length
        };
    }

    private async Task<PlaybackSnapshot> ReadMpcAsync(AppSettings settings, CancellationToken ct)
    {
        using var response = await _http.GetAsync($"http://127.0.0.1:{settings.MpcPort}/variables.html", ct);
        if (!response.IsSuccessStatusCode)
            return new PlaybackSnapshot();

        var html = await response.Content.ReadAsStringAsync(ct);
        var positionMs = ReadHtmlNumber(html, "position");
        var durationMs = ReadHtmlNumber(html, "duration");
        if (positionMs is null)
            return new PlaybackSnapshot();

        return new PlaybackSnapshot
        {
            Available = true,
            PositionSeconds = positionMs.Value / 1000d,
            DurationSeconds = (durationMs ?? 0) / 1000d
        };
    }

    private static double? ReadHtmlNumber(string html, string id)
    {
        var match = Regex.Match(html, $@"id\s*=\s*[""']{id}[""'][^>]*>\s*([0-9.]+)", RegexOptions.IgnoreCase);
        if (!match.Success)
            match = Regex.Match(html, $@"<{id}>([0-9.]+)</{id}>", RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;
        return double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}
