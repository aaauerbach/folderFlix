using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class SettingsStore
{
    private readonly string _path = Path.Combine(FileUtil.AppDirectory, "folderflix.settings.json");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonUtil.Deserialize<AppSettings>(File.ReadAllText(_path));
                if (loaded is not null)
                    return loaded;
            }
        }
        catch
        {
            // fall back to defaults
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        File.WriteAllText(_path, JsonUtil.Serialize(settings));
    }
}
