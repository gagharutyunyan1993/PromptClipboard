namespace PromptClipboard.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using PromptClipboard.App.Helpers;
using PromptClipboard.Application.UseCases;
using Serilog;
using System.IO;
using System.Text.Json;
using System.Windows.Input;

/// <summary>Every change applies at once; there is nothing to save or cancel.</summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ImportExportUseCase _importExport;
    private readonly Func<uint, uint, bool> _changeHotkey;
    private readonly Action<bool> _setAutoStart;
    private readonly ILogger _log;
    private bool _startWithWindows;

    [ObservableProperty]
    private string _hotkey;

    [ObservableProperty]
    private string? _statusText;

    [ObservableProperty]
    private bool _statusIsError;

    /// <param name="hotkey">The hotkey that works now.</param>
    /// <param name="changeHotkey">Registers and saves a hotkey; false if another app has it.</param>
    /// <param name="setAutoStart">Changes and saves autostart; throws if that fails.</param>
    public SettingsViewModel(string hotkey, bool startWithWindows, ImportExportUseCase importExport,
        Func<uint, uint, bool> changeHotkey, Action<bool> setAutoStart, ILogger log)
    {
        _hotkey = hotkey;
        _startWithWindows = startWithWindows;
        _importExport = importExport;
        _changeHotkey = changeHotkey;
        _setAutoStart = setAutoStart;
        _log = log;
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            try
            {
                _setAutoStart(value);
                _startWithWindows = value;
                ShowStatus(value ? "The app starts with Windows" : "The app no longer starts with Windows");
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Changing autostart to {Enabled} failed", value);
                ShowStatus("Couldn't change the startup setting", isError: true);
            }
            OnPropertyChanged();
        }
    }

    public void SetHotkey(ModifierKeys modifiers, Key key)
    {
        if (!HotkeyText.IsAllowed(modifiers, key))
        {
            ShowStatus("Use two of Ctrl, Alt, Shift and Win with a key, or Ctrl, Alt or Win with a function key", isError: true);
            return;
        }

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        var text = HotkeyText.Format((uint)modifiers, vk);
        if (!_changeHotkey((uint)modifiers, vk))
        {
            ShowStatus($"{text} is used by another app. {Hotkey} still works.", isError: true);
            return;
        }
        Hotkey = text;
        ShowStatus($"{text} now opens the palette");
    }

    public async Task ExportAsync(string path)
    {
        try
        {
            await File.WriteAllTextAsync(path, await _importExport.ExportAsync());
            ShowStatus($"Exported to {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Export failed");
            ShowStatus("Couldn't write the file", isError: true);
        }
    }

    public async Task ImportAsync(string path)
    {
        try
        {
            var result = await _importExport.ImportAsync(await File.ReadAllTextAsync(path));
            ShowStatus(result.Skipped == 0
                ? $"Imported: {result.Imported}"
                : $"Imported: {result.Imported}, skipped as already present: {result.Skipped}");
        }
        catch (JsonException ex)
        {
            _log.Warning(ex, "Import: not an export file");
            ShowStatus("This file is not a Prompt Clipboard export", isError: true);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Import failed");
            ShowStatus("The import stopped with an error. Prompts read before it were added.", isError: true);
        }
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusIsError = isError;
        StatusText = text;
    }
}
