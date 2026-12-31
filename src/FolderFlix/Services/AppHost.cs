using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class AppHost
{
    private readonly SettingsStore _settingsStore = new();
    private readonly ProgressStore _progressStore = new();
    private readonly TvMazeService _tvMaze = new();
    private readonly CatalogService _catalog;
    private readonly PlayerService _players = new();
    private readonly TelemetryService _telemetry = new();
    private readonly ConfigBackupService _backups = new();
    private readonly Func<string, string?> _toUrl;
    private readonly Action<string> _mapLibrary;

    private AppSettings _settings;
    private CancellationTokenSource? _telemetryCts;
    private Process? _playerProcess;
    private PlaybackSession? _session;
    private double _lastValidPosition;
    private double _lastValidDuration;

    public AppHost(Func<string, string?> toUrl, Action<string> mapLibrary)
    {
        _toUrl = toUrl;
        _mapLibrary = mapLibrary;
        _catalog = new CatalogService(_progressStore, _tvMaze);
        _settings = _settingsStore.Load();
    }

    public AppSettings Settings => _settings;

    public async Task<object> HandleAsync(string action, JsonElement payload)
    {
        return action switch
        {
            "bootstrap" => await BootstrapAsync(),
            "pickFolder" => await PickFolderAsync(),
            "openSeries" => OpenSeries(GetString(payload, "seriesKey")),
            "refreshMetadata" => await RefreshMetadataAsync(GetString(payload, "seriesKey"), GetInt(payload, "showId")),
            "searchTvMaze" => await _tvMaze.SearchAsync(GetString(payload, "query") ?? ""),
            "applyTvMaze" => await ApplyTvMazeAsync(GetString(payload, "seriesKey"), GetInt(payload, "showId") ?? 0),
            "play" => await PlayAsync(payload),
            "choosePlayer" => ChoosePlayer(GetString(payload, "playerId")),
            "markWatched" => MarkWatched(payload, true),
            "markUnwatched" => MarkWatched(payload, false),
            "setManualTime" => SetManualTime(payload),
            "saveOverride" => SaveOverride(payload),
            "setViewMode" => SetViewMode(GetString(payload, "viewMode")),
            "getWizard" => GetWizardState(),
            "saveWizard" => SaveWizard(payload),
            "testVlc" => await TestVlcAsync(),
            "testMpc" => await TestMpcAsync(),
            "backupConfigs" => new { files = _backups.BackupKnownConfigs() },
            "restoreConfigs" => new { files = _backups.RestoreBackups() },
            "swapImage" => SwapImage(payload),
            "pickImage" => PickImage(),
            "pickPlayer" => PickPlayer(),
            _ => throw new InvalidOperationException("Ação desconhecida: " + action)
        };
    }

    public void Shutdown()
    {
        StopTelemetry(saveFinal: true);
        _settingsStore.Save(_settings);
    }

    private async Task<object> BootstrapAsync()
    {
        var players = _players.Detect(_settings.CustomPlayerPath);
        LibrarySnapshot? library = null;
        SeriesDetail? series = null;

        if (!string.IsNullOrWhiteSpace(_settings.LastFolder) && Directory.Exists(_settings.LastFolder))
        {
            _mapLibrary(_settings.LastFolder);
            library = _catalog.Scan(_settings.LastFolder, _settings.LastSeriesKey, _toUrl);
            if (!string.IsNullOrWhiteSpace(library.OpenSeriesKey))
            {
                await _catalog.EnsurePortugueseAsync(library.OpenSeriesKey);
                series = _catalog.GetSeries(library.OpenSeriesKey, _toUrl);
                _ = RefreshMetadataQuietAsync(library.OpenSeriesKey);
            }
            else
            {
                foreach (var card in library.Series)
                    _ = RefreshMetadataQuietAsync(card.Key);
            }
        }

        return new
        {
            settings = PublicSettings(),
            players,
            library,
            series,
            wizardNeeded = !_settings.WizardSeen
        };
    }

    private async Task<object> PickFolderAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Escolher pasta de séries"
        };
        if (dialog.ShowDialog() != true)
            return new { cancelled = true };

        _settings.LastFolder = dialog.FolderName;
        _settings.LastSeriesKey = null;
        _settingsStore.Save(_settings);
        _mapLibrary(dialog.FolderName);

        var library = _catalog.Scan(dialog.FolderName, null, _toUrl);
        SeriesDetail? series = null;
        if (!string.IsNullOrWhiteSpace(library.OpenSeriesKey))
        {
            series = _catalog.GetSeries(library.OpenSeriesKey, _toUrl);
            _settings.LastSeriesKey = library.OpenSeriesKey;
            _settingsStore.Save(_settings);
        }

        foreach (var card in library.Series)
            await RefreshMetadataQuietAsync(card.Key);

        if (series is not null)
            series = _catalog.GetSeries(series.Key, _toUrl);
        library = _catalog.Scan(dialog.FolderName, _settings.LastSeriesKey, _toUrl);

        return new { cancelled = false, library, series, settings = PublicSettings() };
    }

    private object OpenSeries(string? seriesKey)
    {
        if (string.IsNullOrWhiteSpace(seriesKey))
            throw new InvalidOperationException("Série não informada.");
        var series = _catalog.GetSeries(seriesKey, _toUrl) ?? throw new InvalidOperationException("Série não encontrada.");
        _settings.LastSeriesKey = seriesKey;
        _settingsStore.Save(_settings);
        _ = RefreshMetadataQuietAsync(seriesKey);
        return series;
    }

    private async Task<object> RefreshMetadataAsync(string? seriesKey, int? showId)
    {
        if (string.IsNullOrWhiteSpace(seriesKey))
            throw new InvalidOperationException("Série não informada.");
        await _catalog.RefreshMetadataAsync(seriesKey, showId);
        return _catalog.GetSeries(seriesKey, _toUrl)!;
    }

    private async Task RefreshMetadataQuietAsync(string seriesKey)
    {
        try
        {
            await _catalog.RefreshMetadataAsync(seriesKey, null);
        }
        catch
        {
            // offline or unmatched titles keep local names
        }
    }

    private async Task<object> ApplyTvMazeAsync(string? seriesKey, int showId)
    {
        if (string.IsNullOrWhiteSpace(seriesKey) || showId <= 0)
            throw new InvalidOperationException("Seleção do TVMaze inválida.");
        await _catalog.RefreshMetadataAsync(seriesKey, showId);
        return _catalog.GetSeries(seriesKey, _toUrl)!;
    }

    private async Task<object> PlayAsync(JsonElement payload)
    {
        var seriesKey = GetString(payload, "seriesKey");
        var episodeKey = GetString(payload, "episodeKey");
        var relativePath = GetString(payload, "relativePath");
        var playerId = GetString(payload, "playerId");
        var restart = GetBool(payload, "restart");

        if (string.IsNullOrWhiteSpace(seriesKey))
            throw new InvalidOperationException("Série não informada.");

        MediaFile? file = null;
        if (!string.IsNullOrWhiteSpace(relativePath))
            file = _catalog.FindFile(relativePath);
        if (file is null && !string.IsNullOrWhiteSpace(episodeKey))
            file = _catalog.FindPlayable(seriesKey, episodeKey, relativePath);
        if (file is null)
            throw new InvalidOperationException("Arquivo do episódio não encontrado.");

        var players = _players.Detect(_settings.CustomPlayerPath);

        if (string.IsNullOrWhiteSpace(playerId))
        {
            if (!_settings.DefaultPlayerConfirmed || string.IsNullOrWhiteSpace(_settings.DefaultPlayer) ||
                players.All(p => p.Id != _settings.DefaultPlayer))
            {
                return new { needPlayer = true, players, defaultPlayer = _settings.DefaultPlayer };
            }

            playerId = _settings.DefaultPlayer;
        }

        var player = players.FirstOrDefault(p => p.Id == playerId)
                     ?? throw new InvalidOperationException("Player não encontrado.");

        var progress = _catalog.GetProgress(file);
        var key = file.Identified
            ? EpisodeParser.EpisodeKey(file.Season!.Value, file.Episode!.Value, file.EpisodeEnd)
            : "file:" + file.RelativePath;

        progress.Episodes.TryGetValue(key, out var ep);
        var start = 0d;
        if (!restart && ep is not null && !ep.Watched)
            start = ep.PositionSeconds;
        if (restart)
            start = 0;

        StopTelemetry(saveFinal: true);

        if (player.Id == "vlc" && string.IsNullOrWhiteSpace(_settings.VlcPassword))
        {
            _settings.VlcPassword = "folderflix";
            _settingsStore.Save(_settings);
        }

        var pipe = player.Id == "mpv" ? $@"\\.\pipe\folderflix-mpv-{Guid.NewGuid():N}" : null;
        _playerProcess = _players.Start(player, file.FullPath, start, pipe, _settings);
        _session = new PlaybackSession(file, key, player.Id, pipe);
        _lastValidPosition = start;
        _lastValidDuration = ep?.DurationSeconds ?? 0;

        progress.LastEpisodeKey = file.Identified ? key : progress.LastEpisodeKey;
        progress.LastFileRelative = file.RelativePath;
        progress.LastPlayer = player.Id;
        progress.LastPlayedUtc = DateTimeOffset.UtcNow;
        progress.LastPositionSeconds = start;
        if (file.Identified)
        {
            progress.Episodes[key] = new EpisodeProgress
            {
                PositionSeconds = start,
                DurationSeconds = _lastValidDuration,
                Watched = false,
                LastFileRelative = file.RelativePath,
                Player = player.Id,
                UpdatedUtc = DateTimeOffset.UtcNow
            };
        }
        _catalog.SaveProgress(file, progress);

        _settings.LastSeriesKey = file.SeriesKey;
        _settingsStore.Save(_settings);

        StartTelemetry();
        string? telemetryWarning = null;
        if (player.HasTelemetry)
        {
            await Task.Delay(1500);
            var snap = await _telemetry.ReadAsync(player.Id, _settings, pipe, CancellationToken.None);
            if (!snap.Available)
            {
                telemetryWarning = player.Id == "vlc"
                    ? "O VLC abriu, mas o catálogo ainda não conseguiu ler o tempo. Deixe o VLC aberto e o catálogo aberto."
                    : "O player abriu, mas o catálogo ainda não conseguiu ler o tempo.";
            }
        }
        else
        {
            await Task.Delay(400);
        }

        return new
        {
            needPlayer = false,
            series = _catalog.GetSeries(file.SeriesKey, _toUrl),
            playing = true,
            telemetryWarning
        };
    }

    private object ChoosePlayer(string? playerId)
    {
        if (string.IsNullOrWhiteSpace(playerId))
            throw new InvalidOperationException("Player não informado.");
        _settings.DefaultPlayer = playerId;
        _settings.DefaultPlayerConfirmed = true;
        _settingsStore.Save(_settings);
        return PublicSettings();
    }

    private object MarkWatched(JsonElement payload, bool watched)
    {
        var file = RequireFile(payload);
        var progress = _catalog.GetProgress(file);
        var key = EpisodeKeyOf(file);
        progress.Episodes.TryGetValue(key, out var ep);
        ep ??= new EpisodeProgress();
        ep.Watched = watched;
        if (watched)
            ep.PositionSeconds = ep.DurationSeconds > 0 ? ep.DurationSeconds : ep.PositionSeconds;
        else if (ep.PositionSeconds > 0 && ep.DurationSeconds > 0 && ep.PositionSeconds >= ep.DurationSeconds - 1)
            ep.PositionSeconds = 0;
        ep.UpdatedUtc = DateTimeOffset.UtcNow;
        progress.Episodes[key] = ep;
        _catalog.SaveProgress(file, progress);
        return _catalog.GetSeries(file.SeriesKey, _toUrl)!;
    }

    private object SetManualTime(JsonElement payload)
    {
        var file = RequireFile(payload);
        var seconds = GetDouble(payload, "seconds") ?? 0;
        var duration = GetDouble(payload, "duration");
        var progress = _catalog.GetProgress(file);
        var key = EpisodeKeyOf(file);
        progress.Episodes.TryGetValue(key, out var ep);
        ep ??= new EpisodeProgress();
        ep.PositionSeconds = Math.Max(0, seconds);
        if (duration is > 0)
            ep.DurationSeconds = duration.Value;
        ep.Watched = ep.DurationSeconds > 0 && ep.PositionSeconds >= ep.DurationSeconds - 1;
        ep.LastFileRelative = file.RelativePath;
        ep.UpdatedUtc = DateTimeOffset.UtcNow;
        progress.Episodes[key] = ep;
        progress.LastEpisodeKey = file.Identified ? key : progress.LastEpisodeKey;
        progress.LastFileRelative = file.RelativePath;
        progress.LastPositionSeconds = ep.PositionSeconds;
        progress.LastPlayedUtc = DateTimeOffset.UtcNow;
        _catalog.SaveProgress(file, progress);
        return _catalog.GetSeries(file.SeriesKey, _toUrl)!;
    }

    private object SaveOverride(JsonElement payload)
    {
        var relativePath = GetString(payload, "relativePath") ?? throw new InvalidOperationException("Arquivo não informado.");
        var ov = new ManualOverride
        {
            SeriesTitle = GetString(payload, "seriesTitle"),
            Season = GetInt(payload, "season"),
            Episode = GetInt(payload, "episode"),
            EpisodeEnd = GetInt(payload, "episodeEnd")
        };
        _catalog.ApplyOverride(relativePath, ov);
        if (!string.IsNullOrWhiteSpace(_catalog.Root))
            _catalog.Scan(_catalog.Root, _settings.LastSeriesKey, _toUrl);
        var file = _catalog.FindFile(relativePath);
        var seriesKey = file?.SeriesKey ?? _settings.LastSeriesKey;
        return new
        {
            library = _catalog.Root is null ? null : _catalog.Scan(_catalog.Root, seriesKey, _toUrl),
            series = seriesKey is null ? null : _catalog.GetSeries(seriesKey, _toUrl)
        };
    }

    private object SetViewMode(string? viewMode)
    {
        _settings.ViewMode = viewMode == "list" ? "list" : "grid";
        _settingsStore.Save(_settings);
        return PublicSettings();
    }

    private object GetWizardState()
    {
        return new
        {
            settings = PublicSettings(),
            players = _players.Detect(_settings.CustomPlayerPath),
            backups = _backups.ListExistingBackups()
        };
    }

    private object SaveWizard(JsonElement payload)
    {
        _settings.VlcPort = GetInt(payload, "vlcPort") ?? _settings.VlcPort;
        _settings.VlcPassword = GetString(payload, "vlcPassword") ?? _settings.VlcPassword;
        _settings.MpcPort = GetInt(payload, "mpcPort") ?? _settings.MpcPort;
        if (GetInt(payload, "telemetryIntervalSeconds") is int interval)
            _settings.TelemetryIntervalSeconds = ClampTelemetryInterval(interval);
        _settings.WizardSeen = true;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("defaultPlayer", out _))
        {
            var defaultPlayer = GetString(payload, "defaultPlayer");
            if (string.IsNullOrWhiteSpace(defaultPlayer))
            {
                _settings.DefaultPlayer = null;
                _settings.DefaultPlayerConfirmed = false;
            }
            else
            {
                _settings.DefaultPlayer = defaultPlayer;
                _settings.DefaultPlayerConfirmed = true;
            }
        }
        _settingsStore.Save(_settings);
        return PublicSettings();
    }

    private async Task<object> TestVlcAsync()
    {
        var ok = await _telemetry.TestVlcAsync(_settings);
        return new { ok, message = ok ? "Interface HTTP do VLC respondeu." : "Não foi possível falar com o VLC. Ative a interface web e confira porta/senha." };
    }

    private async Task<object> TestMpcAsync()
    {
        var ok = await _telemetry.TestMpcAsync(_settings);
        return new { ok, message = ok ? "Interface web do MPC-HC respondeu." : "Não foi possível falar com o MPC-HC. Ative a interface web e confira a porta." };
    }

    private object SwapImage(JsonElement payload)
    {
        var seriesKey = GetString(payload, "seriesKey") ?? throw new InvalidOperationException("Série não informada.");
        var kind = GetString(payload, "kind") ?? "poster";
        var source = GetString(payload, "sourcePath") ?? throw new InvalidOperationException("Imagem não informada.");
        var series = _catalog.GetSeries(seriesKey, _toUrl) ?? throw new InvalidOperationException("Série não encontrada.");
        var cacheDir = ProgressStore.CacheDirectory(series.HomeFolder, series.Key);
        _tvMaze.ReplaceImage(cacheDir, kind, source);
        return _catalog.GetSeries(seriesKey, _toUrl)!;
    }

    private static object PickImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolher imagem",
            Filter = "Imagens|*.jpg;*.jpeg;*.png;*.webp;*.bmp"
        };
        if (dialog.ShowDialog() == true)
            return new { cancelled = false, path = dialog.FileName };
        return new { cancelled = true, path = "" };
    }

    private object PickPlayer()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Localizar player",
            Filter = "Players|vlc.exe;mpv.exe;mpc-hc64.exe;mpc-hc.exe;PotPlayerMini64.exe;*.exe|Todos|*.*"
        };
        if (dialog.ShowDialog() != true)
        {
            return new
            {
                cancelled = true,
                players = _players.Detect(_settings.CustomPlayerPath),
                settings = PublicSettings()
            };
        }

        _settings.CustomPlayerPath = dialog.FileName;
        _settingsStore.Save(_settings);
        return new
        {
            cancelled = false,
            players = _players.Detect(_settings.CustomPlayerPath),
            settings = PublicSettings()
        };
    }

    private void StartTelemetry()
    {
        _telemetryCts = new CancellationTokenSource();
        var token = _telemetryCts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await PollOnceAsync(token);
                    await Task.Delay(TimeSpan.FromSeconds(GetTelemetryIntervalSeconds()), token);
                    if (_playerProcess is { HasExited: true })
                    {
                        StopTelemetry(saveFinal: true);
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // keep last valid timestamp
                }
            }
        }, token);
    }

    private async Task PollOnceAsync(CancellationToken token)
    {
        if (_session is null)
            return;

        var snap = await _telemetry.ReadAsync(_session.PlayerId, _settings, _session.MpvPipe, token);
        if (!snap.Available)
            return;
        if (snap.PositionSeconds <= 0.5 && _lastValidPosition > 1)
            return;

        _lastValidPosition = snap.PositionSeconds;
        if (snap.DurationSeconds > 0)
            _lastValidDuration = snap.DurationSeconds;
        PersistSession(_lastValidPosition, _lastValidDuration, finished: false);
    }

    private void StopTelemetry(bool saveFinal)
    {
        try { _telemetryCts?.Cancel(); } catch { /* ignore */ }
        _telemetryCts = null;

        if (saveFinal && _session is not null)
        {
            if (_lastValidPosition > 0.5)
                PersistSession(_lastValidPosition, _lastValidDuration, finished: IsFinished(_lastValidPosition, _lastValidDuration));
        }

        _session = null;
        _playerProcess = null;
    }

    private void PersistSession(double position, double duration, bool finished)
    {
        if (_session is null)
            return;

        var file = _session.File;
        var progress = _catalog.GetProgress(file);
        var watched = finished || (duration > 0 && position >= duration - 1.5);
        progress.Episodes[_session.EpisodeKey] = new EpisodeProgress
        {
            PositionSeconds = watched && duration > 0 ? duration : position,
            DurationSeconds = duration,
            Watched = watched,
            LastFileRelative = file.RelativePath,
            Player = _session.PlayerId,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        progress.LastEpisodeKey = file.Identified ? _session.EpisodeKey : progress.LastEpisodeKey;
        progress.LastFileRelative = file.RelativePath;
        progress.LastPositionSeconds = position;
        progress.LastPlayer = _session.PlayerId;
        progress.LastPlayedUtc = DateTimeOffset.UtcNow;
        _catalog.SaveProgress(file, progress);
    }

    private static bool IsFinished(double position, double duration)
    {
        return duration > 0 && position >= duration - 1.5;
    }

    private MediaFile RequireFile(JsonElement payload)
    {
        var relative = GetString(payload, "relativePath");
        var seriesKey = GetString(payload, "seriesKey");
        var episodeKey = GetString(payload, "episodeKey");
        MediaFile? file = null;
        if (!string.IsNullOrWhiteSpace(relative))
            file = _catalog.FindFile(relative);
        if (file is null && !string.IsNullOrWhiteSpace(seriesKey) && !string.IsNullOrWhiteSpace(episodeKey))
            file = _catalog.FindPlayable(seriesKey, episodeKey, relative);
        return file ?? throw new InvalidOperationException("Episódio não encontrado.");
    }

    private static string EpisodeKeyOf(MediaFile file)
    {
        return file.Identified
            ? EpisodeParser.EpisodeKey(file.Season!.Value, file.Episode!.Value, file.EpisodeEnd)
            : "file:" + file.RelativePath;
    }

    private object PublicSettings() => new
    {
        lastFolder = _settings.LastFolder,
        lastSeriesKey = _settings.LastSeriesKey,
        defaultPlayer = _settings.DefaultPlayer,
        defaultPlayerConfirmed = _settings.DefaultPlayerConfirmed,
        viewMode = _settings.ViewMode,
        vlcPort = _settings.VlcPort,
        vlcPassword = _settings.VlcPassword,
        mpcPort = _settings.MpcPort,
        wizardSeen = _settings.WizardSeen,
        customPlayerPath = _settings.CustomPlayerPath,
        telemetryIntervalSeconds = GetTelemetryIntervalSeconds()
    };

    private int GetTelemetryIntervalSeconds() => ClampTelemetryInterval(_settings.TelemetryIntervalSeconds);

    private static int ClampTelemetryInterval(int seconds)
    {
        if (seconds <= 0)
            return 1;
        return Math.Clamp(seconds, 1, 60);
    }

    private static string? GetString(JsonElement payload, string name)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
            return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static int? GetInt(JsonElement payload, string name)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n))
            return n;
        return int.TryParse(value.ToString(), out var parsed) ? parsed : null;
    }

    private static double? GetDouble(JsonElement payload, string name)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n))
            return n;
        return double.TryParse(value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static bool GetBool(JsonElement payload, string name)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
            return false;
        return value.ValueKind == JsonValueKind.True;
    }

    private sealed record PlaybackSession(MediaFile File, string EpisodeKey, string PlayerId, string? MpvPipe);
}
