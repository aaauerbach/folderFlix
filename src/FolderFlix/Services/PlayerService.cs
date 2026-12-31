using System.Diagnostics;
using Microsoft.Win32;
using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class PlayerService
{
    public List<PlayerInfo> Detect(string? customPlayerPath = null)
    {
        var players = new List<PlayerInfo>();
        TryAdd(players, "vlc", "VLC", true, FindVlc());
        TryAdd(players, "mpv", "mpv", true, FindMpv());
        TryAdd(players, "mpchc", "MPC-HC", true, FindMpcHc());
        TryAdd(players, "potplayer", "PotPlayer", false, FindPotPlayer());
        AddCustomPlayer(players, customPlayerPath);
        players.Add(new PlayerInfo
        {
            Id = "windows",
            Name = "Player padrão do Windows",
            ExePath = "",
            HasTelemetry = false
        });
        return players;
    }

    public Process Start(PlayerInfo player, string filePath, double startSeconds, string? mpvPipeName, AppSettings settings)
    {
        var start = Math.Max(0, startSeconds);
        var args = player.Id switch
        {
            "mpv" => BuildMpvArgs(filePath, start, mpvPipeName),
            "vlc" => BuildVlcArgs(filePath, start, settings),
            "mpchc" => BuildMpcArgs(filePath, start),
            "potplayer" => BuildPotArgs(filePath, start),
            _ => Quote(filePath)
        };

        if (player.Id == "windows")
        {
            var shell = new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            };
            return Process.Start(shell) ?? throw new InvalidOperationException("O Windows não conseguiu abrir este vídeo.");
        }

        var info = new ProcessStartInfo
        {
            FileName = player.ExePath,
            Arguments = args,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(player.ExePath) ?? ""
        };
        return Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar o player.");
    }

    private static string BuildMpvArgs(string filePath, double start, string? pipe)
    {
        var parts = new List<string>
        {
            "--force-window=yes",
            "--keep-open=no"
        };
        if (!string.IsNullOrWhiteSpace(pipe))
            parts.Add($"--input-ipc-server={pipe}");
        if (start > 0)
            parts.Add($"--start={start.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        parts.Add(Quote(filePath));
        return string.Join(" ", parts);
    }

    private static string BuildVlcArgs(string filePath, double start, AppSettings settings)
    {
        var password = string.IsNullOrWhiteSpace(settings.VlcPassword) ? "folderflix" : settings.VlcPassword;
        var parts = new List<string>
        {
            "--play-and-exit",
            "--no-one-instance",
            "--extraintf=http",
            "--http-host=127.0.0.1",
            $"--http-port={settings.VlcPort}",
            $"--http-password={password}"
        };
        if (start > 0)
            parts.Add($"--start-time={start.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        parts.Add(Quote(filePath));
        return string.Join(" ", parts);
    }

    private static string BuildMpcArgs(string filePath, double start)
    {
        var parts = new List<string> { Quote(filePath), "/play" };
        if (start > 0)
            parts.Add($"/start {(int)Math.Round(start * 1000)}");
        return string.Join(" ", parts);
    }

    private static string BuildPotArgs(string filePath, double start)
    {
        var parts = new List<string> { Quote(filePath) };
        if (start > 0)
            parts.Add($"/seek={(int)Math.Round(start)}");
        return string.Join(" ", parts);
    }

    private static void TryAdd(List<PlayerInfo> list, string id, string name, bool telemetry, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        list.Add(new PlayerInfo
        {
            Id = id,
            Name = name,
            ExePath = path,
            HasTelemetry = telemetry
        });
    }

    private static void AddCustomPlayer(List<PlayerInfo> players, string? customPlayerPath)
    {
        if (string.IsNullOrWhiteSpace(customPlayerPath) || !File.Exists(customPlayerPath))
            return;
        if (players.Any(p => string.Equals(p.ExePath, customPlayerPath, StringComparison.OrdinalIgnoreCase)))
            return;

        var fileName = Path.GetFileName(customPlayerPath);
        if (fileName.Equals("vlc.exe", StringComparison.OrdinalIgnoreCase))
            TryAdd(players, "vlc", "VLC", true, customPlayerPath);
        else if (fileName.Equals("mpv.exe", StringComparison.OrdinalIgnoreCase))
            TryAdd(players, "mpv", "mpv", true, customPlayerPath);
        else if (fileName.Equals("mpc-hc64.exe", StringComparison.OrdinalIgnoreCase) || fileName.Equals("mpc-hc.exe", StringComparison.OrdinalIgnoreCase))
            TryAdd(players, "mpchc", "MPC-HC", true, customPlayerPath);
        else if (fileName.Contains("PotPlayer", StringComparison.OrdinalIgnoreCase))
            TryAdd(players, "potplayer", "PotPlayer", false, customPlayerPath);
        else
            TryAdd(players, "custom", "Player escolhido", false, customPlayerPath);
    }

    private static string? FindVlc()
    {
        return FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC", "vlc.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VideoLAN", "VLC", "vlc.exe"),
            ReadVideoLanInstallDir(),
            ReadAppPath("vlc.exe"),
            FindOnPath("vlc.exe"));
    }

    private static string? ReadVideoLanInstallDir()
    {
        try
        {
            foreach (var path in new[]
                     {
                         @"SOFTWARE\VideoLAN\VLC",
                         @"SOFTWARE\WOW6432Node\VideoLAN\VLC"
                     })
            {
                using var key = Registry.LocalMachine.OpenSubKey(path) ?? Registry.CurrentUser.OpenSubKey(path);
                var dir = key?.GetValue("InstallDir") as string;
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    var exe = Path.Combine(dir, "vlc.exe");
                    if (File.Exists(exe))
                        return exe;
                }
            }
        }
        catch
        {
            // registry lookup is best-effort
        }

        return null;
    }

    private static string? FindMpv()
    {
        return FirstExisting(
            FindOnPath("mpv.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "mpv", "mpv.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mpv", "mpv.exe"),
            ReadAppPath("mpv.exe"));
    }

    private static string? FindMpcHc()
    {
        return FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MPC-HC", "mpc-hc64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MPC-HC", "mpc-hc.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MPC-HC", "mpc-hc.exe"),
            ReadAppPath("mpc-hc64.exe"),
            ReadAppPath("mpc-hc.exe"),
            FindOnPath("mpc-hc64.exe"),
            FindOnPath("mpc-hc.exe"));
    }

    private static string? FindPotPlayer()
    {
        return FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DAUM", "PotPlayer", "PotPlayerMini64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "DAUM", "PotPlayer", "PotPlayerMini.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DAUM", "PotPlayer", "PotPlayer64.exe"),
            ReadAppPath("PotPlayerMini64.exe"),
            FindOnPath("PotPlayerMini64.exe"));
    }

    private static string? ReadAppPath(string exeName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}")
                           ?? Registry.LocalMachine.OpenSubKey($@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\{exeName}")
                           ?? Registry.CurrentUser.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
            return key?.GetValue(null) as string;
        }
        catch
        {
            return null;
        }
    }

    private static string? FindOnPath(string exeName)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(folder.Trim('"'), exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // ignore bad PATH entries
            }
        }

        return null;
    }

    private static string? FirstExisting(params string?[] paths)
    {
        foreach (var path in paths)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return path;
        }

        return null;
    }

    private static string Quote(string value) => $"\"{value}\"";
}
