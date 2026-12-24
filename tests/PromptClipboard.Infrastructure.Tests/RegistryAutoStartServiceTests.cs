namespace PromptClipboard.Infrastructure.Tests;

using Microsoft.Win32;
using PromptClipboard.Infrastructure.Platform;

public sealed class RegistryAutoStartServiceTests : IDisposable
{
    // Not the real Run key: the test must not change what starts with Windows
    private readonly string _keyPath = $@"Software\PromptClipboard.Tests.{Guid.NewGuid():N}";

    [Fact]
    public void SetEnabled_OnAndOff_WritesAndRemovesQuotedPath()
    {
        var sut = new RegistryAutoStartService(@"C:\Program Files\App\app.exe", _keyPath);
        Assert.False(sut.IsEnabled);

        sut.SetEnabled(true);
        Assert.True(sut.IsEnabled);
        using (var key = Registry.CurrentUser.OpenSubKey(_keyPath)!)
            Assert.Equal("\"C:\\Program Files\\App\\app.exe\"", key.GetValue(key.GetValueNames().Single()));

        sut.SetEnabled(false);
        sut.SetEnabled(false);
        Assert.False(sut.IsEnabled);
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false);
}
