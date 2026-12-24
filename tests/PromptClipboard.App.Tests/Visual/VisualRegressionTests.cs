namespace PromptClipboard.App.Tests.Visual;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PromptClipboard.App.ViewModels;
using PromptClipboard.Domain.Entities;
using VerifyXunit;

[Trait("Category", "Visual")]
[Collection("WpfVisual")]
public sealed class VisualRegressionTests
{
    [Fact]
    public async Task PaletteCard_DefaultState_MatchesBaseline()
    {
        await StaHelper.RunOnStaThreadAsync(async () =>
        {
            var vm = CreateViewModel("Test Prompt", "Short body text", isPinned: false, tags: []);
            var card = BuildProductionCard(vm);
            var png = WpfRenderHelper.RenderToPng(card, 400, 80);
            await Verifier.Verify(png, "png");
        });
    }

    [Fact]
    public async Task PaletteCard_ExpandedState_MatchesBaseline()
    {
        await StaHelper.RunOnStaThreadAsync(async () =>
        {
            var vm = CreateViewModel("Long Prompt", "Line1\nLine2\nLine3\nLine4\nLine5\nLine6", isPinned: false, tags: []);
            vm.IsExpanded = true;
            var card = BuildProductionCard(vm);
            var png = WpfRenderHelper.RenderToPng(card, 400, 160);
            await Verifier.Verify(png, "png");
        });
    }

    [Fact]
    public async Task PaletteCard_PinnedWithTags_MatchesBaseline()
    {
        await StaHelper.RunOnStaThreadAsync(async () =>
        {
            var vm = CreateViewModel("Pinned Card", "Body content", isPinned: true, tags: ["tag1", "tag2"]);
            var card = BuildProductionCard(vm);
            var png = WpfRenderHelper.RenderToPng(card, 400, 100);
            await Verifier.Verify(png, "png");
        });
    }

    private static PromptItemViewModel CreateViewModel(string title, string body, bool isPinned, string[] tags)
    {
        var prompt = new Prompt
        {
            Id = 1,
            Title = title,
            Body = body,
            IsPinned = isPinned
        };
        prompt.SetTags(tags);
        return new PromptItemViewModel(prompt);
    }

    /// <summary>Renders the resources that PaletteWindow uses, so a change of the card in XAML shows up here.</summary>
    private static Border BuildProductionCard(PromptItemViewModel vm)
    {
        var resources = (ResourceDictionary)System.Windows.Application.LoadComponent(
            new Uri("/PromptClipboard.App;component/Themes/PromptCard.xaml", UriKind.Relative));
        var list = new ListBox
        {
            Resources = resources,
            ItemContainerStyle = (Style)resources["PromptCardContainer"],
            ItemTemplate = (DataTemplate)resources["PromptCardTemplate"],
            Background = (Brush)resources["BgBrush"],
            BorderThickness = new Thickness(0),
            ItemsSource = new[] { vm }
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

        // A control without a parent gets no default template
        var root = new Border { Child = list };
        root.Measure(new Size(400, 200));
        root.Arrange(new Rect(0, 0, 400, 200));
        // Bindings with a RelativeSource resolve in the dispatcher queue
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        return root;
    }
}
