namespace PromptClipboard.Domain.Interfaces;

public interface IClipboardSnapshot : IDisposable
{
    bool IsEmpty { get; }
}

public interface IClipboardService
{
    IClipboardSnapshot Save();

    /// <summary>
    /// Puts text on the clipboard. Another application may hold the clipboard open for a moment,
    /// so this retries without blocking the caller. Call it on the UI thread.
    /// Throws <see cref="InvalidOperationException"/> if the clipboard stays locked.
    /// </summary>
    Task SetTextWithMarkerAsync(string text, Guid operationId, CancellationToken ct = default);

    /// <summary>The text on the clipboard, or null if there is none or it cannot be read.</summary>
    string? GetText();

    bool HasMarker(Guid operationId);
    void Restore(IClipboardSnapshot snapshot);
}
