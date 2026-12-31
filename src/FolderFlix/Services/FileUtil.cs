namespace FolderFlix.Services;

public static class FileUtil
{
    public static void RevealCacheImages(string cacheDir)
    {
        try
        {
            if (!Directory.Exists(cacheDir))
                return;
            Unhide(cacheDir);
            foreach (var file in Directory.EnumerateFiles(cacheDir))
            {
                var ext = Path.GetExtension(file);
                if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".webp", StringComparison.OrdinalIgnoreCase))
                {
                    Unhide(file);
                }
            }
        }
        catch
        {
            // revealing cache images is best-effort
        }
    }

    public static void Unhide(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                File.SetAttributes(path, attrs & ~FileAttributes.Hidden);
            }
        }
        catch
        {
            // unhiding is best-effort
        }
    }

    public static void Hide(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                File.SetAttributes(path, attrs | FileAttributes.Hidden);
            }
        }
        catch
        {
            // hiding is best-effort
        }
    }

    public static bool TryWriteAllText(string path, string contents, out string? error)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            File.WriteAllText(temp, contents);
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);

            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !IsUnderDataRoot(path))
                Hide(path);

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string AppDirectory => AppContext.BaseDirectory;

    public static string AppRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (dir.Name.Equals("FolderFlix", StringComparison.OrdinalIgnoreCase) &&
                dir.Parent?.Name.Equals("dist", StringComparison.OrdinalIgnoreCase) == true &&
                dir.Parent.Parent?.Name.Equals("src", StringComparison.OrdinalIgnoreCase) == true &&
                dir.Parent.Parent.Parent is not null &&
                File.Exists(Path.Combine(dir.Parent.Parent.Parent.FullName, "FolderFlix.exe")))
            {
                return dir.Parent.Parent.Parent.FullName;
            }

            return dir.FullName;
        }
    }

    public static string DataRoot => Path.Combine(AppRoot, "dados");

    public static bool IsUnderDataRoot(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(DataRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
