using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Extensions.DependencyInjection;
using PromptClipboard.App.ViewModels;
using PromptClipboard.Application.Models;
using PromptClipboard.App.Views;
using PromptClipboard.Application.Services;
using PromptClipboard.Application.UseCases;
using PromptClipboard.Domain.Entities;
using PromptClipboard.Domain.Interfaces;
using PromptClipboard.Infrastructure.Platform;

namespace PromptClipboard.App;

public partial class App
{
    /// <summary>
    /// Returns resolved text, or null if the user cancelled the template dialog.
    /// </summary>
    private string? ResolveTemplate(Prompt prompt)
    {
        if (_services == null || _paletteWindow == null) return null;

        var templateEngine = _services.GetRequiredService<TemplateEngine>();
        if (!templateEngine.HasVariables(prompt.Body))
            return prompt.Body;

        var clipboardText = templateEngine.UsesClipboard(prompt.Body)
            ? _services.GetRequiredService<IClipboardService>().GetText()
            : null;
        var hasClipboardText = !string.IsNullOrEmpty(clipboardText);
        var values = new Dictionary<string, string>();

        var variables = templateEngine.ExtractUserVariables(prompt.Body, hasClipboardText);
        if (variables.Count > 0)
        {
            var dialogVm = new TemplateDialogViewModel();
            dialogVm.LoadVariables(variables);

            var dialog = new TemplateDialog();
            dialog.Initialize(dialogVm);

            _paletteWindow.SuppressDeactivate(true);
            try
            {
                dialog.Owner = _paletteWindow;
                if (dialog.ShowDialog() != true)
                {
                    _log?.Debug("Template dialog cancelled");
                    return null;
                }
            }
            finally
            {
                _paletteWindow.SuppressDeactivate(false);
            }
            values = dialogVm.GetValues();
        }

        if (hasClipboardText)
            values["clipboard"] = clipboardText!;
        return templateEngine.Resolve(prompt.Body, values);
    }

    private async void OnPasteRequested(Prompt prompt)
    {
        _log?.Information("OnPasteRequested: prompt={Id} '{Title}'", prompt.Id, prompt.Title);
        if (_services == null || _paletteWindow == null) return;

        var vm = _paletteWindow.ViewModel;
        if (vm.IsPasting) return;
        vm.IsPasting = true;
        try
        {
            var resolvedText = ResolveTemplate(prompt);
            if (resolvedText == null) return;

            if (!vm.HasTarget)
            {
                // Opened from the tray: there is no window to paste into
                if (await TryCopyAsync(resolvedText))
                {
                    vm.ShowCopied(prompt.Id);
                    await MarkUsedAsync(prompt);
                }
                return;
            }

            _paletteWindow.HideWindow();

            var pasteUseCase = _services.GetRequiredService<PastePromptUseCase>();
            var settings = _services.GetRequiredService<ISettingsService>().Load();
            pasteUseCase.PrePasteDelayMs = settings.PasteDelayMs;
            pasteUseCase.PostPasteDelayMs = settings.RestoreDelayMs;

            var ilChecker = _services.GetRequiredService<IntegrityLevelChecker>();
            var currentIL = ilChecker.GetCurrentProcessIntegrityLevel();

            var focusTracker = _services.GetRequiredService<IFocusTracker>();
            pasteUseCase.PasteFailed += OnPasteFailed;
            try
            {
                await pasteUseCase.ExecuteAsync(
                    prompt.Id,
                    resolvedText,
                    () => { },
                    () => focusTracker.GetCurrentForegroundWindow(),
                    hwnd => focusTracker.IsWindowValid(hwnd),
                    hwnd => ilChecker.GetProcessIntegrityLevel(hwnd),
                    currentIL);
            }
            finally
            {
                pasteUseCase.PasteFailed -= OnPasteFailed;
            }
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "OnPasteRequested failed for prompt {Id}", prompt.Id);
            _trayIcon?.ShowBalloonTip("Prompt Clipboard", "Pasting failed. The log has the details.", BalloonIcon.Error);
        }
        finally
        {
            vm.IsPasting = false;
        }
    }

    /// <summary>Ctrl+Enter: copies and closes the palette.</summary>
    private async void OnPasteAsTextRequested(Prompt prompt)
    {
        _log?.Information("OnPasteAsTextRequested: prompt={Id} '{Title}'", prompt.Id, prompt.Title);
        if (_paletteWindow == null) return;

        try
        {
            var resolvedText = ResolveTemplate(prompt);
            if (resolvedText == null || !await TryCopyAsync(resolvedText)) return;

            _paletteWindow.HideWindow();
            _trayIcon?.ShowBalloonTip("Prompt Clipboard", "Text copied to clipboard", BalloonIcon.Info);
            await MarkUsedAsync(prompt);
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "OnPasteAsTextRequested failed for prompt {Id}", prompt.Id);
            _paletteWindow.ViewModel.ShowToast("Couldn't copy the prompt", isError: true);
        }
    }

    private async void OnCopyRequested(Prompt prompt)
        => await CopyAsync(() => ResolveTemplate(prompt), "Copied to clipboard", prompt.Id);

    private async void OnCopyRawRequested(Prompt prompt)
        => await CopyAsync(() => prompt.Body, "Copied without filling in the fields", prompt.Id);

    private async void OnCopyTextRequested(string text)
        => await CopyAsync(() => text, "Selected text copied");

    private async Task CopyAsync(Func<string?> getText, string confirmation, long? promptId = null)
    {
        _log?.Debug("CopyAsync: prompt={Id}", promptId);
        if (_paletteWindow == null) return;

        try
        {
            if (getText() is { } text && await TryCopyAsync(text))
                _paletteWindow.ViewModel.ShowCopied(promptId, confirmation);
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "Copying prompt {Id} failed", promptId);
            _paletteWindow.ViewModel.ShowToast("Couldn't copy the prompt", isError: true);
        }
    }

    /// <summary>Puts text on the clipboard. If another application holds it, says so in the palette and returns false.</summary>
    private async Task<bool> TryCopyAsync(string text)
    {
        try
        {
            await _services!.GetRequiredService<IClipboardService>().SetTextWithMarkerAsync(text, Guid.NewGuid());
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _log?.Warning(ex, "Clipboard is locked");
            _paletteWindow!.ViewModel.ShowToast("Clipboard is in use by another app. Nothing was copied, try again.", isError: true);
            return false;
        }
    }

    /// <summary>A failure here only affects the order of the list: the text has already been copied.</summary>
    private async Task MarkUsedAsync(Prompt prompt)
    {
        try
        {
            await _services!.GetRequiredService<IPromptRepository>().MarkUsedAsync(prompt.Id, DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _log?.Warning(ex, "Marking prompt {Id} as used failed", prompt.Id);
        }
    }

    private void OnPasteFailed(PasteFailure failure)
    {
        var text = failure.TextOnClipboard
            ? $"{failure.Reason}. The text is on the clipboard: press Ctrl+V to paste it."
            : $"{failure.Reason}. Nothing was copied, try again.";
        Dispatcher.Invoke(() => _trayIcon?.ShowBalloonTip("Prompt Clipboard", text, BalloonIcon.Warning));
    }
}
