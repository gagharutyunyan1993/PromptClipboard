namespace PromptClipboard.Domain.Interfaces;

public interface IAutoStartService
{
    bool IsEnabled { get; }

    /// <summary>Adds the app to Windows startup or removes it. Throws if the change cannot be saved.</summary>
    void SetEnabled(bool enabled);
}
