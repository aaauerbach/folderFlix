using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class Launcher
{
    [STAThread]
    private static void Main()
    {
        string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string exe = FindExe(root);

        if (exe == null)
        {
            MessageBox.Show(
                "O FolderFlix ainda nao foi publicado. A publicacao vai comecar agora.",
                "FolderFlix",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            if (!Publish(root))
            {
                MessageBox.Show(
                    "Nao foi possivel publicar o FolderFlix. Instale o .NET SDK e tente de novo.",
                    "FolderFlix",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            exe = Path.Combine(root, "src", "dist", "FolderFlix", "FolderFlix.exe");
        }

        if (!File.Exists(exe))
        {
            MessageBox.Show(
                "O executavel do FolderFlix nao foi encontrado.",
                "FolderFlix",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe),
            UseShellExecute = true
        });
    }

    private static string FindExe(string root)
    {
        string[] candidates =
        {
            Path.Combine(root, "src", "dist", "FolderFlix", "FolderFlix.exe"),
            Path.Combine(root, "src", "FolderFlix", "bin", "Release", "net10.0-windows", "win-x64", "FolderFlix.exe"),
            Path.Combine(root, "src", "FolderFlix", "bin", "Debug", "net10.0-windows", "FolderFlix.exe")
        };

        for (int i = 0; i < candidates.Length; i++)
        {
            if (File.Exists(candidates[i]))
                return candidates[i];
        }

        return null;
    }

    private static bool Publish(string root)
    {
        string project = Path.Combine(root, "src", "FolderFlix", "FolderFlix.csproj");
        string output = Path.Combine(root, "src", "dist", "FolderFlix");
        if (!File.Exists(project))
            return false;

        try
        {
            ProcessStartInfo start = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = "publish \"" + project + "\" -c Release -r win-x64 --self-contained true -o \"" + output + "\"",
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (Process process = Process.Start(start))
            {
                if (process == null)
                    return false;
                process.WaitForExit();
                return process.ExitCode == 0 && File.Exists(Path.Combine(output, "FolderFlix.exe"));
            }
        }
        catch
        {
            return false;
        }
    }
}
