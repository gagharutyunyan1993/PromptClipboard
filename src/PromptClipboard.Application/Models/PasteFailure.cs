namespace PromptClipboard.Application.Models;

/// <summary>
/// Why a paste did not happen. When <see cref="TextOnClipboard"/> is true the prompt was copied,
/// so the user can still paste it with Ctrl+V.
/// </summary>
public sealed record PasteFailure(string Reason, bool TextOnClipboard);
