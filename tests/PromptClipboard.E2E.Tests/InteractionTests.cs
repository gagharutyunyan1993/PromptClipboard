namespace PromptClipboard.E2E.Tests;

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

[Trait("Category", "E2E")]
public sealed class InteractionTests : IClassFixture<AppFixture>
{
    private readonly AppFixture _fixture;

    public InteractionTests(AppFixture fixture)
    {
        _fixture = fixture;

        // A failed test may leave the palette or a dialog open
        using var automation = new UIA3Automation();
        FindPaletteWindow(automation)?.AsWindow().SetForeground();
        ClosePalette(automation);
    }

    [Fact]
    public void DoubleClick_PromptCard_PastesIntoTheOtherWindow()
    {
        using var automation = new UIA3Automation();
        AddPrompt(automation, "Mouse note", "double click 42");
        using var target = new TargetWindow();
        target.Activate();
        SearchFor(automation, "mouse note");

        var card = FindPaletteWindow(automation)!.FindFirstDescendant(cf => cf.ByAutomationId("PromptList"))
            .FindFirstDescendant(cf => cf.ByName("Mouse note"));
        card.DoubleClick();
        Thread.Sleep(1500);

        AssertPasted(target, "double click 42");
        Assert.Null(FindPaletteWindow(automation));
    }

    [Fact]
    public void Enter_Template_AsksForFieldsThenPastes()
    {
        using var automation = new UIA3Automation();
        AddPrompt(automation, "Field note", "Hi {{who}}!");
        using var target = new TargetWindow();
        target.Activate();
        SearchFor(automation, "field note");

        Press(VirtualKeyShort.ENTER, 900);
        Keyboard.Type("Bob");
        Thread.Sleep(200);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ENTER);
        Thread.Sleep(1500);

        AssertPasted(target, "Hi Bob!");
    }

    [Fact]
    public void Escape_ClearsSearchThenCloses()
    {
        Assert.NotNull(_fixture.AppProcess);
        Assert.False(_fixture.AppProcess!.HasExited);

        using var automation = new UIA3Automation();
        var window = OpenPalette(automation);
        if (window == null) { Assert.Fail("Palette window not found"); return; }

        var searchBox = window.FindFirstDescendant(cf => cf.ByAutomationId("SearchBox"));
        Assert.NotNull(searchBox);

        // Type something in search
        searchBox!.AsTextBox().Enter("test");
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(300));

        // First Escape: clears search text
        Press(VirtualKeyShort.ESCAPE, 300);

        var textAfterFirst = searchBox.AsTextBox().Text;
        Assert.True(string.IsNullOrEmpty(textAfterFirst), "First Escape should clear search text");

        // Second Escape: closes window
        Press(VirtualKeyShort.ESCAPE, 500);

        var windowAfter = FindPaletteWindow(automation);
        Assert.True(windowAfter == null || !windowAfter.IsAvailable,
            "Second Escape should close the palette");
    }

    [Fact]
    public void CtrlN_OpensQuickAddMode()
    {
        Assert.NotNull(_fixture.AppProcess);
        Assert.False(_fixture.AppProcess!.HasExited);

        using var automation = new UIA3Automation();
        var window = OpenPalette(automation);
        if (window == null) { Assert.Fail("Palette window not found"); return; }

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
        Wait.UntilInputIsProcessed(TimeSpan.FromMilliseconds(500));

        // QuickAdd mode should show — look for a save button or QuickAdd panel
        var windowStill = FindPaletteWindow(automation);
        Assert.NotNull(windowStill);
        Assert.True(windowStill!.IsAvailable, "Palette should stay open in QuickAdd mode");

        // Escape back to list mode
        Press(VirtualKeyShort.ESCAPE, 200);
    }

    // ── The way from a prompt to another application ──────────────────

    [Fact]
    public void QuickAdd_ThenEnter_PastesIntoTheOtherWindow()
    {
        const string text = "Привет, E2E 12345";
        using var automation = new UIA3Automation();
        AddPrompt(automation, "Zebra note", text);
        using var target = new TargetWindow();
        target.Activate();
        SearchFor(automation, "zebr");
        Press(VirtualKeyShort.ENTER, 1500);

        AssertPasted(target, text);
        Assert.Null(FindPaletteWindow(automation));
    }

    [Fact]
    public void CtrlEnter_CopiesWithoutPasting()
    {
        using var automation = new UIA3Automation();
        AddPrompt(automation, "Copied note", "copied text 777");
        using var target = new TargetWindow();
        target.Activate();
        SearchFor(automation, "copied");
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ENTER);
        Thread.Sleep(800);

        Assert.Equal(string.Empty, target.Text);
        target.Activate();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V);
        Thread.Sleep(400);
        Assert.Equal("copied text 777", target.Text);
    }

    [Fact]
    public void Delete_ThenCtrlZ_RestoresPrompt()
    {
        using var automation = new UIA3Automation();
        AddPrompt(automation, "Undo note", "undo text");

        // The new prompt is selected
        Press(VirtualKeyShort.DELETE, 700);
        Press(VirtualKeyShort.ENTER, 900); // "Delete" in the confirmation
        Assert.False(HasCard(automation, "Undo note"));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Thread.Sleep(700);

        Assert.True(HasCard(automation, "Undo note"));
        Press(VirtualKeyShort.ESCAPE, 300);
    }

    [Fact]
    public void Hotkey_PressedTwice_ShowsAndHides()
    {
        using var automation = new UIA3Automation();

        Assert.NotNull(OpenPalette(automation));
        PressHotkey();

        Assert.Null(FindPaletteWindow(automation));
    }

    [Fact]
    public void SecondLaunch_OpensPaletteOfTheRunningInstance()
    {
        using var automation = new UIA3Automation();
        Assert.Null(FindPaletteWindow(automation));

        using var second = _fixture.StartApp()!;

        Assert.True(second.WaitForExit(10_000));
        Assert.NotNull(RetryFind(() => FindPaletteWindow(automation), maxRetries: 6, delayMs: 300));
        Assert.False(_fixture.AppProcess!.HasExited);
        Press(VirtualKeyShort.ESCAPE, 400);
        Assert.Null(FindPaletteWindow(automation));
    }

    [Fact]
    public void Settings_NewHotkey_WorksAndIsSaved()
    {
        using var automation = new UIA3Automation();
        Assert.NotNull(OpenPalette(automation));

        try
        {
            ChangeHotkey(automation, VirtualKeyShort.F8);
            ClosePalette(automation);
            Assert.Contains("Ctrl+Alt+Shift+F8", System.Text.RegularExpressions.Regex.Unescape(_fixture.SettingsText));
            PressHotkey(VirtualKeyShort.F9);
            Assert.Null(FindPaletteWindow(automation));
            PressHotkey(VirtualKeyShort.F8);
            Assert.NotNull(FindPaletteWindow(automation));
        }
        finally
        {
            if (FindPaletteWindow(automation) == null) PressHotkey(VirtualKeyShort.F8);
            ChangeHotkey(automation, VirtualKeyShort.F9);
            ClosePalette(automation);
        }
    }

    [Fact]
    public void Editor_EscWithUnsavedText_AsksFirst()
    {
        using var automation = new UIA3Automation();
        Assert.NotNull(OpenPalette(automation));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_N);
        Thread.Sleep(900);
        Keyboard.Type("unsaved");
        Thread.Sleep(300);

        Press(VirtualKeyShort.ESCAPE, 600); // asks
        Press(VirtualKeyShort.ESCAPE, 600); // no, keep editing
        var title = FindInApp(automation, "Title");
        Assert.NotNull(title);
        Assert.Equal("unsaved", title.AsTextBox().Text);

        Press(VirtualKeyShort.ESCAPE, 600);
        Press(VirtualKeyShort.ENTER, 600); // discard
        AssertWithScreenshot(WaitUntil(() => FindInApp(automation, "Title") == null), "The editor is still open");
        Press(VirtualKeyShort.ESCAPE, 300);
    }

    #region Helpers

    private static void Press(VirtualKeyShort key, int waitMs)
    {
        Keyboard.Press(key);
        Keyboard.Release(key);
        Thread.Sleep(waitMs);
    }

    /// <summary>Esc closes a dialog, then clears the search of the previous test, then closes the palette.</summary>
    private void ClosePalette(UIA3Automation automation)
    {
        for (var i = 0; i < 5 && FindPaletteWindow(automation) != null; i++)
            Press(VirtualKeyShort.ESCAPE, 400);
        Assert.Null(FindPaletteWindow(automation));
    }

    private void AssertPasted(TargetWindow target, string expected)
        => AssertWithScreenshot(WaitUntil(() => target.Text == expected), $"Expected '{expected}', the other window has '{target.Text}'");

    private void AssertWithScreenshot(bool condition, string message)
    {
        if (condition) return;

        var shot = Path.Combine(Path.GetTempPath(), "pc-e2e-failure.png");
        FlaUI.Core.Capturing.Capture.Screen().ToFile(shot);
        Assert.Fail($"{message}, see {shot}. Log:\n{_fixture.LogText}");
    }

    private static bool WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 20; i++)
        {
            if (condition()) return true;
            Thread.Sleep(150);
        }
        return false;
    }

    private static void PressHotkey(VirtualKeyShort key = VirtualKeyShort.F9)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT, key);
        Thread.Sleep(900);
    }

    /// <summary>Creates a prompt through quick add and leaves the palette open with it selected.</summary>
    private void AddPrompt(UIA3Automation automation, string title, string body)
    {
        Assert.NotNull(OpenPalette(automation));
        ClearSearch();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
        Thread.Sleep(500);
        Keyboard.Type(title);
        Press(VirtualKeyShort.TAB, 100);
        Keyboard.Type(body);
        Thread.Sleep(200);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ENTER);
        Thread.Sleep(900);
        AssertWithScreenshot(WaitUntil(() => HasCard(automation, title)), $"The new prompt '{title}' is not in the list");
    }

    private void SearchFor(UIA3Automation automation, string text)
    {
        Assert.NotNull(OpenPalette(automation));
        ClearSearch();
        Keyboard.Type(text);
        Thread.Sleep(600);
    }

    private static void ClearSearch()
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_F);
        Press(VirtualKeyShort.BACK, 400);
    }

    private bool HasCard(UIA3Automation automation, string title)
        => FindPaletteWindow(automation)?.FindFirstDescendant(cf => cf.ByAutomationId("PromptList"))?
            .FindFirstDescendant(cf => cf.ByName(title)) != null;

    private void ChangeHotkey(UIA3Automation automation, VirtualKeyShort key)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_COMMA);
        Thread.Sleep(900);
        var box = FindInApp(automation, "Hotkey");
        Assert.NotNull(box);
        box.Click();
        Thread.Sleep(200);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT, key);
        Thread.Sleep(500);
        Assert.Contains(key.ToString(), box.AsTextBox().Text);
    }

    /// <summary>A control in any window of the app; dialogs are children of the palette for UI Automation.</summary>
    private AutomationElement? FindInApp(UIA3Automation automation, string name)
        => automation.GetDesktop()
            .FindAllChildren(cf => cf.ByProcessId(_fixture.AppProcess!.Id))
            .Select(w => w.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.Edit))))
            .FirstOrDefault(e => e != null);

    private AutomationElement? OpenPalette(UIA3Automation automation)
    {
        // Left open by the previous test: the hotkey would close it
        if (FindPaletteWindow(automation) is { } open) return open;
        PressHotkey();

        return RetryFind(() => FindPaletteWindow(automation), maxRetries: 5, delayMs: 500);
    }

    private AutomationElement? FindPaletteWindow(UIA3Automation automation)
    {
        var desktop = automation.GetDesktop();
        return desktop.FindFirstChild(cf => cf.ByProcessId(_fixture.AppProcess!.Id).And(cf.ByName("Prompt Clipboard")).And(cf.ByControlType(ControlType.Window)));
    }

    private static T? RetryFind<T>(Func<T?> action, int maxRetries, int delayMs) where T : class
    {
        for (int i = 0; i < maxRetries; i++)
        {
            var result = action();
            if (result != null) return result;
            Thread.Sleep(delayMs);
        }
        return action();
    }

    #endregion
}
