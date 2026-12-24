namespace PromptClipboard.App.Views;

using PromptClipboard.App.Routing;
using PromptClipboard.App.ViewModels;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Serilog;

public partial class PaletteWindow : Window
{
    // Pixels per "line" of the wheel setting in Windows, which is 3 lines by default.
    // A jump without animation is shorter: by a whole card at once the eye loses its place.
    private const double AnimatedLineHeight = 32;
    private const double PlainLineHeight = 16;

    private static readonly ILogger _log = Log.Logger;

    private static readonly DependencyProperty AnimatedOffsetProperty = DependencyProperty.Register(
        "AnimatedOffset", typeof(double), typeof(PaletteWindow),
        new PropertyMetadata(0.0, (d, e) => ((PaletteWindow)d).OnAnimatedOffsetChanged((double)e.NewValue)));

    /// <summary>Off when Windows shows no animations, for example in a remote session.</summary>
    private bool _animateScroll = SystemParameters.ClientAreaAnimation;
    private DoubleAnimation? _scrollAnimation;
    private bool _suppressDeactivate;
    private bool _queryAutoSelected;
    private ScrollViewer? _listScroll;

    public PaletteViewModel ViewModel => (PaletteViewModel)DataContext;

    private ScrollViewer? ListScroll => _listScroll ??= FindDescendant<ScrollViewer>(PromptListBox);

    /// <summary>The size from the XAML, before the user resized the window.</summary>
    public Size DefaultSize { get; }

    public PaletteWindow()
    {
        InitializeComponent();
        DefaultSize = new Size(Width, Height);
        DataContextChanged += OnDataContextChanged;
        CommandManager.AddPreviewExecutedHandler(PromptListBox, OnCardTextCommand);
    }

    /// <summary>A dialog of the palette is open.</summary>
    public bool IsDialogOpen => _suppressDeactivate;

    public void SuppressDeactivate(bool suppress)
    {
        _log.Debug("SuppressDeactivate={Suppress}", suppress);
        _suppressDeactivate = suppress;
    }

    // ── Show and hide ───────────────────────────────────────────────────

    public void ShowAndFocus()
    {
        _log.Debug("ShowAndFocus called");
        try
        {
            // The previous animation still holds the opacity at 1
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            Show();
            Activate();
            FocusInput();
            ScrollToSelection();
            _animateScroll = SystemParameters.ClientAreaAnimation;

            var opacityAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(100))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var translateAnim = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(100))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };

            var transform = new TranslateTransform();
            RenderTransform = transform;
            BeginAnimation(OpacityProperty, opacityAnim);
            transform.BeginAnimation(TranslateTransform.YProperty, translateAnim);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "ShowAndFocus failed");
        }
    }

    public void HideWindow()
    {
        _log.Debug("HideWindow called, isVisible={Visible}", IsVisible);
        try
        {
            Hide();
            ViewModel.OnPaletteHidden();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "HideWindow failed");
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        _log.Debug("Window_Deactivated, suppress={Suppress}", _suppressDeactivate);
        if (_suppressDeactivate) return;
        HideWindow();
    }

    private void FocusInput()
    {
        if (ViewModel.Mode == PaletteMode.QuickAdd)
        {
            QuickAddForm.FocusInput();
            return;
        }

        // The old query is selected, so typing replaces it
        SearchBox.Focus();
        SearchBox.SelectAll();
        _queryAutoSelected = true;
    }

    // ── View model ──────────────────────────────────────────────────────

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is PaletteViewModel oldVm)
        {
            oldVm.PropertyChanged -= OnViewModelPropertyChanged;
            oldVm.SelectionScrollRequested -= ScrollToSelection;
            oldVm.ScrollToTopRequested -= ScrollToTop;
            oldVm.SearchFocusRequested -= FocusSearchEnd;
        }
        if (e.NewValue is PaletteViewModel newVm)
        {
            newVm.PropertyChanged += OnViewModelPropertyChanged;
            newVm.SelectionScrollRequested += ScrollToSelection;
            newVm.ScrollToTopRequested += ScrollToTop;
            newVm.SearchFocusRequested += FocusSearchEnd;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Later, because the form or the list becomes visible only after this event
        if (e.PropertyName == nameof(PaletteViewModel.Mode) && IsVisible)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FocusInput);
    }

    private void ScrollToSelection()
    {
        StopScrollAnimation();
        if (ViewModel.SelectedPrompt is { } selected)
            PromptListBox.ScrollIntoView(selected);
    }

    private void ScrollToTop()
    {
        StopScrollAnimation();
        ListScroll?.ScrollToTop();
    }

    private void FocusSearchEnd()
    {
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text.Length;
    }

    // ── Keyboard ────────────────────────────────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // AltGr arrives as Ctrl+Alt, but it types a character
        if (Keyboard.IsKeyDown(Key.RightAlt) && Keyboard.IsKeyDown(Key.LeftCtrl)) return;

        var result = PaletteKeyboardRouter.Route(new KeyInput(
            e.Key == Key.System ? e.SystemKey : e.Key,
            Keyboard.Modifiers,
            ViewModel.Mode == PaletteMode.QuickAdd,
            GetFocus(),
            HasTextSelection(),
            ViewModel.SearchText.Length > 0,
            ViewModel.CanUndoDelete));
        e.Handled = result.Handled;

        switch (result.Action)
        {
            case KeyRoutingAction.MoveDown:
                ViewModel.MoveDownCommand.Execute(null);
                break;
            case KeyRoutingAction.MoveUp:
                ViewModel.MoveUpCommand.Execute(null);
                break;
            case KeyRoutingAction.PageDown:
                ViewModel.MoveBy(CardsPerPage());
                break;
            case KeyRoutingAction.PageUp:
                ViewModel.MoveBy(-CardsPerPage());
                break;
            case KeyRoutingAction.MoveToFirst:
                ViewModel.MoveBy(-ViewModel.Prompts.Count);
                break;
            case KeyRoutingAction.MoveToLast:
                ViewModel.MoveBy(ViewModel.Prompts.Count);
                break;
            case KeyRoutingAction.ScrollDown:
                ScrollBy(SystemParameters.WheelScrollLines);
                break;
            case KeyRoutingAction.ScrollUp:
                ScrollBy(-SystemParameters.WheelScrollLines);
                break;
            case KeyRoutingAction.ToggleExpanded:
                ViewModel.ToggleExpandedCommand.Execute(null);
                break;
            case KeyRoutingAction.Paste:
                ViewModel.PasteCommand.Execute(null);
                break;
            case KeyRoutingAction.PasteAsText:
                ViewModel.PasteAsTextCommand.Execute(null);
                break;
            case KeyRoutingAction.Copy:
                ViewModel.CopyPromptCommand.Execute(null);
                break;
            case KeyRoutingAction.CopyRaw:
                ViewModel.CopyRawCommand.Execute(null);
                break;
            case KeyRoutingAction.OpenEditor:
                ViewModel.OpenEditorCommand.Execute(null);
                break;
            case KeyRoutingAction.Duplicate:
                ViewModel.DuplicatePromptCommand.Execute(null);
                break;
            case KeyRoutingAction.TogglePin:
                ViewModel.TogglePinCommand.Execute(null);
                break;
            case KeyRoutingAction.Delete:
                ViewModel.DeletePromptCommand.Execute(null);
                break;
            case KeyRoutingAction.UndoDelete:
                ViewModel.UndoDeleteCommand.Execute(null);
                break;
            case KeyRoutingAction.OpenSettings:
                ViewModel.OpenSettingsCommand.Execute(null);
                break;
            case KeyRoutingAction.HandleEscape:
                ViewModel.HandleEscapeCommand.Execute(null);
                break;
            case KeyRoutingAction.FocusSearch:
                SearchBox.Focus();
                SearchBox.SelectAll();
                break;
            case KeyRoutingAction.EnterQuickAdd:
                ViewModel.EnterQuickAddCommand.Execute(null);
                break;
            case KeyRoutingAction.Create:
                ViewModel.CreateCommand.Execute(null);
                break;
            case KeyRoutingAction.CreateWithTitle:
                ViewModel.CreateWithTitleCommand.Execute(null);
                break;
            case KeyRoutingAction.QuickAddSave:
                ViewModel.QuickAdd?.SaveCommand.Execute(null);
                break;
        }
    }

    private PaletteFocus GetFocus() => Keyboard.FocusedElement switch
    {
        TextBox box when box == SearchBox => PaletteFocus.SearchBox,
        ComboBoxItem or ComboBox { IsDropDownOpen: true } => PaletteFocus.OpenComboBox,
        ComboBox => PaletteFocus.ComboBox,
        ButtonBase => PaletteFocus.Button,
        _ => PaletteFocus.Other,
    };

    /// <summary>Whether Ctrl+C should copy selected text. The query selected when the palette opened does not count.</summary>
    private bool HasTextSelection()
        => Keyboard.FocusedElement is TextBox { SelectionLength: > 0 } box
           && !(box == SearchBox && _queryAutoSelected);

    private void SearchBox_SelectionChanged(object sender, RoutedEventArgs e) => _queryAutoSelected = false;

    /// <summary>Typing goes to the search box even when a chip or a card's text has the focus.</summary>
    private void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (ViewModel.Mode != PaletteMode.List
            || GetFocus() is not (PaletteFocus.Button or PaletteFocus.Other)
            || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0]))
            return;

        SearchBox.AppendText(e.Text);
        FocusSearchEnd();
        e.Handled = true;
    }

    // ── Focus after mouse clicks ────────────────────────────────────────

    private void Window_ButtonClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Mode == PaletteMode.List && InputManager.Current.MostRecentInputDevice is MouseDevice)
            SearchBox.Focus();
    }

    private void SortBox_DropDownClosed(object? sender, EventArgs e) => SearchBox.Focus();

    // ── List: scrolling ─────────────────────────────────────────────────

    private void PromptListBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ScrollBy(-e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * SystemParameters.WheelScrollLines);
        e.Handled = true;
    }

    private void ScrollBy(double lines)
    {
        if (ListScroll is not { } scroll) return;

        // Windows says -1 when the wheel is set to scroll one screen at a time
        var step = SystemParameters.WheelScrollLines < 0 ? -scroll.ViewportHeight
            : _animateScroll ? AnimatedLineHeight : PlainLineHeight;

        // The next notch adds to where the previous one is still going
        var start = _scrollAnimation?.To ?? scroll.VerticalOffset;
        var target = Math.Clamp(start + lines * step, 0, scroll.ScrollableHeight);

        // A touchpad sends many small steps, which are smooth as they are
        if (Math.Abs(lines) < 1 || !_animateScroll)
        {
            StopScrollAnimation();
            scroll.ScrollToVerticalOffset(target);
            return;
        }

        var animation = new DoubleAnimation(scroll.VerticalOffset, target, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        animation.Completed += (_, _) =>
        {
            if (_scrollAnimation == animation) StopScrollAnimation();
        };
        _scrollAnimation = animation;
        BeginAnimation(AnimatedOffsetProperty, animation);
    }

    private void OnAnimatedOffsetChanged(double offset)
    {
        if (_scrollAnimation != null)
            ListScroll?.ScrollToVerticalOffset(offset);
    }

    /// <summary>Leaves the list where it is now.</summary>
    private void StopScrollAnimation()
    {
        if (_scrollAnimation == null) return;

        _scrollAnimation = null; // first: removing the animation resets the property
        BeginAnimation(AnimatedOffsetProperty, null);
    }

    private void PromptListBox_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // The text box of an expanded card raises this event too.
        // The offset may stay the same: a thumb held at the bottom stays there while the next page arrives.
        if (e.OriginalSource == ListScroll && e.VerticalOffset > 0
            && e.VerticalOffset + 2 * e.ViewportHeight >= e.ExtentHeight)
        {
            _ = ViewModel.LoadMoreAsync();
        }
    }

    private int CardsPerPage()
        => ListScroll is { ExtentHeight: > 0 } scroll
            ? Math.Max(1, (int)(scroll.ViewportHeight * ViewModel.Prompts.Count / scroll.ExtentHeight))
            : 1;

    // ── List: mouse ─────────────────────────────────────────────────────

    private void PromptListBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        StopScrollAnimation();
        if (FindAncestor<ListBoxItem>(e.OriginalSource)?.DataContext is not PromptItemViewModel item) return;

        ViewModel.SelectedPrompt = item;
        if (e.ChangedButton != MouseButton.Left) return;

        var isInteractive = FindAncestor<ButtonBase>(e.OriginalSource) != null
                            || FindAncestor<TextBoxBase>(e.OriginalSource) != null;
        if (PaletteClickRouter.RouteMouseDown(e.ClickCount, isInteractive) == ClickRoutingAction.SelectAndPaste)
        {
            _log.Debug("Card double-clicked: prompt={Id}", item.Prompt.Id);
            ViewModel.PasteCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void PromptListBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // The menu is about a card: none over the scroll bar or below the last card
        if (FindAncestor<ListBoxItem>(e.OriginalSource) == null)
        {
            e.Handled = true;
            return;
        }
        CopySelectionItem.Visibility = SelectedCardText == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CopySelectionItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCardText is { } box)
            ViewModel.CopyText(box.SelectedText);
    }

    /// <summary>The text box's own Copy says nothing, neither when it worked nor when the clipboard is locked.</summary>
    private void OnCardTextCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Copy || e.OriginalSource is not TextBox { SelectionLength: > 0 } box) return;

        ViewModel.CopyText(box.SelectedText);
        e.Handled = true;
    }

    /// <summary>The expanded text of a card, when the user selected a part of it.</summary>
    private TextBox? SelectedCardText
        => FocusManager.GetFocusedElement(this) is TextBox { SelectionLength: > 0 } box && box != SearchBox ? box : null;

    // ── Header ──────────────────────────────────────────────────────────

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideWindow();

    // ── Visual tree ─────────────────────────────────────────────────────

    private static T? FindAncestor<T>(object source) where T : DependencyObject
    {
        // A click on text can come from a Run, which is not in the visual tree
        var node = source as DependencyObject;
        while (node is not null and not T)
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? FindDescendant<T>(child)) is { } found)
                return found;
        }
        return null;
    }
}
