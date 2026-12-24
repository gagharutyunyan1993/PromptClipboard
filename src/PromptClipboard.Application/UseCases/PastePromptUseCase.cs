namespace PromptClipboard.Application.UseCases;

using PromptClipboard.Application.Models;
using PromptClipboard.Domain.Interfaces;
using Serilog;

public sealed class PastePromptUseCase
{
    private const string ClipboardInUse = "Clipboard is in use by another app";

    private readonly IPromptRepository _repository;
    private readonly IClipboardService _clipboardService;
    private readonly IInputSimulator _inputSimulator;
    private readonly IFocusTracker _focusTracker;
    private readonly IFocusRestoreService _focusRestoreService;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _pasteGate = new(1, 1);

    public event Action<PasteFailure>? PasteFailed;
    public event Action? PasteSucceeded;

    // Configurable delays
    public int PrePasteDelayMs { get; set; } = 50;
    public int PostPasteDelayMs { get; set; } = 150;
    public int FocusSettleDelayMs { get; set; } = 150;

    public PastePromptUseCase(
        IPromptRepository repository,
        IClipboardService clipboardService,
        IInputSimulator inputSimulator,
        IFocusTracker focusTracker,
        IFocusRestoreService focusRestoreService,
        ILogger log)
    {
        _repository = repository;
        _clipboardService = clipboardService;
        _inputSimulator = inputSimulator;
        _focusTracker = focusTracker;
        _focusRestoreService = focusRestoreService;
        _log = log;
    }

    public async Task ExecuteAsync(long promptId, string resolvedText, Action hidePalette, Func<IntPtr> getForegroundWindow, Func<IntPtr, bool> isWindow, Func<IntPtr, int?> getIntegrityLevel, int currentProcessIL)
    {
        await _pasteGate.WaitAsync();
        try
        {
            var savedHwnd = _focusTracker.SavedHwnd;
            hidePalette();

            if (savedHwnd == IntPtr.Zero)
            {
                await AbortPasteAsync(resolvedText, "No target window");
                return;
            }
            if (!isWindow(savedHwnd))
            {
                await AbortPasteAsync(resolvedText, "Target window closed");
                return;
            }

            var targetIL = getIntegrityLevel(savedHwnd);
            if (targetIL == null)
            {
                await AbortPasteAsync(resolvedText, "Failed to check target window privileges");
                return;
            }
            if (targetIL > currentProcessIL)
            {
                await AbortPasteAsync(resolvedText, "Target window runs with elevated privileges");
                return;
            }

            if (!_focusRestoreService.RestoreFocus(savedHwnd))
            {
                await AbortPasteAsync(resolvedText, "Failed to restore focus");
                return;
            }

            // Give the target window time to settle after receiving focus
            await Task.Delay(FocusSettleDelayMs);

            // Simple flow like Windows clipboard (Win+V): set the text, send Ctrl+V, no save/restore.
            // Only now, close to Ctrl+V: about 200 ms after a change the clipboard history of Windows
            // opens the clipboard, and a window that pastes at that moment gets nothing.
            if (!await TrySetClipboardAsync(resolvedText))
            {
                RaisePasteFailed(ClipboardInUse, textOnClipboard: false);
                return;
            }

            await Task.Delay(PrePasteDelayMs);

            if (getForegroundWindow() != savedHwnd)
            {
                RaisePasteFailed("Focus lost before paste", textOnClipboard: true);
                return;
            }

            var sent = _inputSimulator.SimulateCtrlV();
            if (sent != 4)
            {
                RaisePasteFailed($"SendInput sent {sent}/4 events", textOnClipboard: true);
                return;
            }

            await Task.Delay(PostPasteDelayMs);

            await _repository.MarkUsedAsync(promptId, DateTime.UtcNow);
            PasteSucceeded?.Invoke();
            _log.Information("Prompt {PromptId} pasted successfully", promptId);
        }
        finally
        {
            _pasteGate.Release();
        }
    }

    /// <summary>Leaves the text on the clipboard, so that the user can still paste it by hand.</summary>
    private async Task AbortPasteAsync(string text, string reason)
        => RaisePasteFailed(reason, await TrySetClipboardAsync(text));

    private async Task<bool> TrySetClipboardAsync(string text)
    {
        try
        {
            await _clipboardService.SetTextWithMarkerAsync(text, Guid.NewGuid());
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _log.Warning(ex, "Clipboard is locked");
            return false;
        }
    }

    private void RaisePasteFailed(string reason, bool textOnClipboard)
    {
        _log.Warning("Paste aborted: {Reason}", reason);
        PasteFailed?.Invoke(new PasteFailure(reason, textOnClipboard));
    }
}
