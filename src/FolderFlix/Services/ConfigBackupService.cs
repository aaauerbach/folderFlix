namespace FolderFlix.Services;

public sealed class ConfigBackupService
{
    public List<string> BackupKnownConfigs()
    {
        var backed = new List<string>();
        foreach (var file in EnumerateKnownConfigs())
        {
            try
            {
                if (!File.Exists(file))
                    continue;
                var bak = file + ".bak";
                File.Copy(file, bak, overwrite: true);
                backed.Add(bak);
            }
            catch
            {
                // skip locked files
            }
        }

        return backed;
    }

    public List<string> RestoreBackups()
    {
        var restored = new List<string>();
        foreach (var file in EnumerateKnownConfigs())
        {
            try
            {
                var bak = file + ".bak";
                if (!File.Exists(bak))
                    continue;
                File.Copy(bak, file, overwrite: true);
                restored.Add(file);
            }
            catch
            {
                // skip locked files
            }
        }

        return restored;
    }

    public List<string> ListExistingBackups()
    {
        return EnumerateKnownConfigs()
            .Select(f => f + ".bak")
            .Where(File.Exists)
            .ToList();
    }

    private static IEnumerable<string> EnumerateKnownConfigs()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        yield return Path.Combine(appData, "vlc", "vlcrc");
        yield return Path.Combine(appData, "mpv", "mpv.conf");
        yield return Path.Combine(appData, "mpv", "input.conf");
        yield return Path.Combine(appData, "MPC-HC", "mpc-hc64.ini");
        yield return Path.Combine(appData, "MPC-HC", "mpc-hc.ini");
        yield return Path.Combine(pf, "MPC-HC", "mpc-hc64.ini");
        yield return Path.Combine(appData, "PotPlayerMini64", "PotPlayerMini64.ini");
        yield return Path.Combine(appData, "PotPlayerMini", "PotPlayerMini.ini");
        yield return Path.Combine(local, "PotPlayerMini64", "PotPlayerMini64.ini");
        yield return Path.Combine(pf, "DAUM", "PotPlayer", "PotPlayerMini64.ini");
        yield return Path.Combine(pf86, "DAUM", "PotPlayer", "PotPlayerMini.ini");
    }
}
