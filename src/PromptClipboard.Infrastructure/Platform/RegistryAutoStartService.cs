namespace PromptClipboard.Infrastructure.Platform;

using Microsoft.Win32;
using PromptClipboard.Domain.Interfaces;

/// <summary>Starts the app with Windows through the Run key of the current user.</summary>
public sealed class RegistryAutoStartService : IAutoStartService
{
    private const string ValueName = "PromptClipboard";
    private readonly string _command;
    private readonly string _runKeyPath;

    public RegistryAutoStartService(string executablePath, string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
    {
        _command = $"\"{executablePath}\"";
        _runKeyPath = runKeyPath;
    }

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath);
            return key?.GetValue(ValueName) is string;
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_runKeyPath);
        if (enabled)
            key.SetValue(ValueName, _command);
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
