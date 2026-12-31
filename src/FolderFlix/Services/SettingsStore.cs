using FolderFlix.Models;

namespace FolderFlix.Services;

public sealed class SettingsStore
{
    private readonly string _path = Path.Combine(FileUtil.AppDirectory, "folderflix.settings.json");
    private readonly string _legacyPath = Path.Combine(FileUtil.AppDirectory, "jacksparrow.settings.json");

    public AppSettings Load()
    {
        try
        {
            var source = File.Exists(_path) ? _path : File.Exists(_legacyPath) ? _legacyPath : null;
            if (source is not null)
            {
                var loaded = JsonUtil.Deserialize<AppSettings>(File.ReadAllText(source));
                if (loaded is not null)
                {
                    if (!string.Equals(source, _path, StringComparison.OrdinalIgnoreCase))
                        Save(loaded);
                    return loaded;
                }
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
