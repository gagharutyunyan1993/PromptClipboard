namespace PromptClipboard.E2E.Tests;

using System.Diagnostics;

public sealed class AppFixture : IDisposable
{
    public Process? AppProcess { get; private set; }

    /// <summary>The app's data folder: a temporary one, so the user's prompts and a running installed copy stay untouched.</summary>
    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), $"pc-e2e-{Guid.NewGuid():N}");

    public string LogText
    {
        get
        {
            var file = Directory.Exists(Path.Combine(DataDir, "logs"))
                ? Directory.EnumerateFiles(Path.Combine(DataDir, "logs")).FirstOrDefault()
                : null;
            if (file == null) return string.Empty;
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }
    }

    public string SettingsText => File.ReadAllText(Path.Combine(DataDir, "settings.json"));

    public AppFixture()
    {
        // Not the default hotkey: an installed copy may be running and have it
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(Path.Combine(DataDir, "settings.json"),
            """{ "hotkey": "Ctrl+Alt+Shift+F9", "hotkeyModifiers": 7, "hotkeyVk": 120 }""");

        AppProcess = StartApp();
        for (var i = 0; i < 60 && !LogText.Contains("started successfully"); i++)
            Thread.Sleep(250);
    }

    /// <summary>Starts the app on the temporary data folder; null if it is not built.</summary>
    public Process? StartApp()
    {
        if (FindAppExe() is not { } exePath) return null;

        var info = new ProcessStartInfo { FileName = exePath, UseShellExecute = false };
        info.Environment["PROMPTCLIPBOARD_DATA_DIR"] = DataDir;
        return Process.Start(info);
    }

    private static string? FindAppExe()
    {
        // Look for the published exe relative to test output
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "src", "PromptClipboard.App", "bin", "Debug", "net8.0-windows", "PromptClipboard.App.exe"),
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "src", "PromptClipboard.App", "bin", "Release", "net8.0-windows", "PromptClipboard.App.exe"),
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "artifacts", "publish", "PromptClipboard.App.exe")
        };

        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }

    public void Dispose()
    {
        if (AppProcess is { HasExited: false })
        {
            AppProcess.Kill();
            AppProcess.WaitForExit(5000);
        }
        AppProcess?.Dispose();
        try { Directory.Delete(DataDir, recursive: true); } catch (IOException) { /* a leftover in the temp folder does no harm */ }
    }
}
