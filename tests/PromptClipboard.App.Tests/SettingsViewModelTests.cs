namespace PromptClipboard.App.Tests;

using PromptClipboard.App.Tests.Fakes;
using PromptClipboard.App.ViewModels;
using PromptClipboard.Application.UseCases;
using PromptClipboard.Domain.Entities;
using Serilog;
using System.IO;
using System.Windows.Input;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly FakePromptRepository _repo = new();
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"pc-test-{Guid.NewGuid():N}.json");
    private readonly SettingsViewModel _sut;
    private (uint Modifiers, uint Vk)? _registered;
    private bool _hotkeyIsFree = true;
    private bool _autoStartFails;

    public SettingsViewModelTests()
    {
        _sut = new SettingsViewModel("Ctrl+Shift+Q", startWithWindows: false, new ImportExportUseCase(_repo),
            (modifiers, vk) =>
            {
                if (_hotkeyIsFree) _registered = (modifiers, vk);
                return _hotkeyIsFree;
            },
            _ =>
            {
                if (_autoStartFails) throw new UnauthorizedAccessException();
            },
            new LoggerConfiguration().CreateLogger());
    }

    [Fact]
    public void SetHotkey_Free_RegistersAndShowsIt()
    {
        _sut.SetHotkey(ModifierKeys.Control | ModifierKeys.Alt, Key.P);

        Assert.Equal((3u, 0x50u), _registered);
        Assert.Equal("Ctrl+Alt+P", _sut.Hotkey);
        Assert.False(_sut.StatusIsError);
    }

    [Fact]
    public void SetHotkey_TakenByAnotherApp_KeepsOldOne()
    {
        _hotkeyIsFree = false;

        _sut.SetHotkey(ModifierKeys.Control | ModifierKeys.Alt, Key.P);

        Assert.Equal("Ctrl+Shift+Q", _sut.Hotkey);
        Assert.True(_sut.StatusIsError);
    }

    [Fact]
    public void SetHotkey_CommonShortcut_IsNotRegistered()
    {
        _sut.SetHotkey(ModifierKeys.Control, Key.C);

        Assert.Null(_registered);
        Assert.True(_sut.StatusIsError);
    }

    [Fact]
    public void StartWithWindows_ChangeFails_StaysAsItWas()
    {
        _autoStartFails = true;

        _sut.StartWithWindows = true;

        Assert.False(_sut.StartWithWindows);
        Assert.True(_sut.StatusIsError);
    }

    [Fact]
    public async Task ExportThenImport_RestoresOnlyMissingPrompts()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Письмо", Body = "Привет" });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "B", Body = "b" });
        await _sut.ExportAsync(_file);
        Assert.Contains("Привет", File.ReadAllText(_file));
        _repo.Prompts.RemoveAt(0);

        await _sut.ImportAsync(_file);

        Assert.Equal("Imported: 1, skipped as already present: 1", _sut.StatusText);
        Assert.Equal(["B", "Письмо"], _repo.Prompts.Select(p => p.Title));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task Import_OtherFile_SaysSo(string content)
    {
        File.WriteAllText(_file, content);

        await _sut.ImportAsync(_file);

        Assert.Equal("This file is not a Prompt Clipboard export", _sut.StatusText);
        Assert.True(_sut.StatusIsError);
    }

    public void Dispose() => File.Delete(_file);
}
