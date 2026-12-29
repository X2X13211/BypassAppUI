using System.Diagnostics;
using AntigravityBypassUI.Core.Abstractions;

namespace AntigravityBypassUI.Core.Services;

public static class AntigravityLocator
{
    private const string FolderPreferenceKey = "AntigravityFolderPath";

    public static string? DetectFolder(ISettingsStore settings)
    {
        var saved = settings.Get(FolderPreferenceKey, string.Empty);
        if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(saved))
            return saved;

        var candidates = new List<string>();
        try
        {
            foreach (var proc in Process.GetProcessesByName("Antigravity"))
            {
                try
                {
                    var dir = Path.GetDirectoryName(proc.MainModule?.FileName);
                    if (!string.IsNullOrWhiteSpace(dir))
                        candidates.Add(dir!);
                }
                catch
                {
                    // Process may be inaccessible.
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore enumeration errors.
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        candidates.Add(Path.Combine(localAppData, "Programs", "Antigravity"));
        candidates.Add(Path.Combine(localAppData, "Antigravity"));
        candidates.Add(Path.Combine(programFiles, "Antigravity"));
        candidates.Add(Path.Combine(programFilesX86, "Antigravity"));

        foreach (var dir in candidates)
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                settings.Set(FolderPreferenceKey, dir);
                return dir;
            }
        }

        return null;
    }

    public static void SaveFolder(ISettingsStore settings, string folderPath) =>
        settings.Set(FolderPreferenceKey, folderPath);

    public static bool IsValidFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return false;

        if (File.Exists(Path.Combine(folderPath, "Antigravity.exe"))
            || File.Exists(Path.Combine(folderPath, "antigravity.cmd"))
            || Directory.Exists(Path.Combine(folderPath, "resources"))
            || Directory.Exists(Path.Combine(folderPath, "bin")))
        {
            return true;
        }

        try
        {
            return Directory.GetFiles(folderPath, "*antigravity*", SearchOption.TopDirectoryOnly).Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
