namespace PromptClipboard.Application.Tests.Fakes;

using PromptClipboard.Domain.Interfaces;

internal sealed class FakeClipboardService : IClipboardService
{
    public string? LastText { get; private set; }
    public Guid? LastMarkerId { get; private set; }
    public bool HasMarkerResult { get; set; } = true;

    public IClipboardSnapshot Save() => new FakeSnapshot();

    /// <summary>When set, writing fails the way a clipboard locked by another app does.</summary>
    public bool ThrowOnSet { get; set; }

    public Task SetTextWithMarkerAsync(string text, Guid operationId, CancellationToken ct = default)
    {
        if (ThrowOnSet) throw new InvalidOperationException("Clipboard is locked");
        LastText = text;
        LastMarkerId = operationId;
        return Task.CompletedTask;
    }

    public string? GetText() => LastText;

    public bool HasMarker(Guid operationId) => HasMarkerResult;

    public void Restore(IClipboardSnapshot snapshot) { }

    private sealed class FakeSnapshot : IClipboardSnapshot
    {
        public bool IsEmpty => true;
        public void Dispose() { }
    }
}
