using Cadence.Core.Theatre;
using Cadence.Helpers;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Cadence.Theatre;

/// <summary>
/// Full-screen overlay menu for Theatre Mode with budding reveal, gliding spring Sheen lens,
/// staggered item entries, and keyboard/mouse navigation.
/// </summary>
public sealed partial class TheatreMenuOverlay : UserControl
{
    private readonly TheatreLensOverlay _sheen = new(TheatreLensMaterial.Sheen);
    private readonly List<Border> _rowBorders = [];
    private TheatreSession? _session;
    private TheatreMenuState? _renderedMenu;
    private TheatreMenuState.TextPrompt? _activePrompt;
    private TheatreRect? _lastOrigin;
    private int _menuSerial;
    private bool _isLensHeld;
    private TheatreScrollEdgeFade? _edgeFade;

    public TheatreMenuOverlay()
    {
        InitializeComponent();
        TheatreGlassEffects.AttachFrostedGlass(MenuGlassBackdrop, 24, blurSigma: 16f, saturation: 1.42f);
        TheatreGlassEffects.AttachBandProgressiveBlur(MenuEdgeBlurOverlay, ItemsScroller, TheatreTokens.MenuScrollEdgeReach, TheatreTokens.MenuScrollEdgeReach, 6.5f);
        ItemsHost.Children.Insert(0, _sheen);
        Unloaded += (_, _) =>
        {
            if (_session is not null) _session.MenuChanged -= Render;
        };
    }

    internal void Bind(TheatreSession session)
    {
        if (_session is not null) _session.MenuChanged -= Render;
        _session = session;
        session.MenuChanged += Render;
        Render();
    }

    private (double Scale, float OffsetX, float OffsetY) ComputeBudOrigin()
    {
        var origin = _session?.MenuOrigin ?? _lastOrigin;
        if (origin is null) return (TheatreTokens.BudMinScale, 0f, 0f);
        var rootW = ActualWidth > 0 ? ActualWidth : 1280;
        var rootH = ActualHeight > 0 ? ActualHeight : 800;
        var menuW = MenuCard.ActualWidth > 0 ? MenuCard.ActualWidth : 440;
        var scale = Math.Clamp(origin.Value.Width / menuW, TheatreTokens.BudMinScale, 1.0);
        var offsetX = (float)(origin.Value.CenterX - rootW * 0.5);
        var offsetY = (float)(origin.Value.CenterY - rootH * 0.5);
        return (scale, offsetX, offsetY);
    }

    private async void Render()
    {
        var menu = _session?.Menu;
        if (menu is null)
        {
            if (Visibility == Visibility.Collapsed) return;
            var closeSerial = ++_menuSerial;
            _renderedMenu = null;
            _activePrompt = null;
            _sheen.SetTarget(null);
            IsHitTestVisible = false;

            var (endScale, endX, endY) = ComputeBudOrigin();
            TheatreAnimations.AnimateOpacity(BackdropScrim, 0f, 260);
            TheatreAnimations.AnimateBudOut(MenuCard, anchorX: 0.5, anchorY: 0.5, endScale: (float)endScale, offsetX: endX, offsetY: endY);

            await Task.Delay(340);
            if (_menuSerial == closeSerial && _session?.Menu is null)
            {
                Visibility = Visibility.Collapsed;
                ItemsPanel.Children.Clear();
                _rowBorders.Clear();
                _edgeFade = null;
                _lastOrigin = null;
            }
            return;
        }

        var serial = ++_menuSerial;
        var isNewMenu = !ReferenceEquals(_renderedMenu, menu);
        _renderedMenu = menu;
        if (_session?.MenuOrigin is { } currentOrigin) _lastOrigin = currentOrigin;

        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        if (isNewMenu)
        {
            TheatreAnimations.AnimateOpacity(BackdropScrim, 1.0f, 220, fromOpacity: 0f);
            var (startScale, offsetX, offsetY) = ComputeBudOrigin();
            TheatreAnimations.AnimateBudIn(MenuCard, anchorX: 0.5, anchorY: 0.5, startScale: (float)startScale, offsetX: offsetX, offsetY: offsetY);
            _ = HoldLensDuringMenuTurnAsync(serial);
        }

        TitleText.Text = menu.Title;
        SubtitleText.Text = menu.Subtitle ?? "";
        SubtitleText.Visibility = string.IsNullOrWhiteSpace(menu.Subtitle) ? Visibility.Collapsed : Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(menu.ArtworkUrl))
        {
            ArtBorder.Visibility = Visibility.Visible;
            ArtImage.Source = Images.Thumbnail(menu.ArtworkUrl);
        }
        else
        {
            ArtBorder.Visibility = Visibility.Collapsed;
            ArtImage.Source = null;
        }

        switch (menu)
        {
            case TheatreMenuState.ActionList list:
                PromptPanel.Visibility = Visibility.Collapsed;
                _activePrompt = null;
                LoadingRing.Visibility = list.IsLoading ? Visibility.Visible : Visibility.Collapsed;
                LoadingRing.IsActive = list.IsLoading;
                ItemsScroller.Visibility = list.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                BuildActionRows(list, isNewMenu);
                break;

            case TheatreMenuState.TextPrompt prompt:
                LoadingRing.Visibility = Visibility.Collapsed;
                LoadingRing.IsActive = false;
                ItemsScroller.Visibility = Visibility.Collapsed;
                _sheen.SetTarget(null);
                PromptPanel.Visibility = Visibility.Visible;
                _activePrompt = prompt;
                PromptBox.PlaceholderText = prompt.Placeholder;
                PromptBox.MaxLength = prompt.MaxLength;
                PromptBox.Text = prompt.InitialText;
                PromptConfirmButton.Content = prompt.ConfirmLabel;
                PromptConfirmButton.IsEnabled = !string.IsNullOrWhiteSpace(prompt.InitialText);
                DispatcherQueue.TryEnqueue(() =>
                {
                    PromptBox.Focus(FocusState.Programmatic);
                    PromptBox.SelectAll();
                });
                break;
        }
    }

    private void BuildActionRows(TheatreMenuState.ActionList list, bool animateItems)
    {
        var focusIdx = _session?.MenuFocusIndex ?? 0;

        if (animateItems || _rowBorders.Count != list.Items.Count)
        {
            ItemsPanel.Children.Clear();
            _rowBorders.Clear();
            _edgeFade?.Detach();
            _edgeFade = TheatreScrollEdgeFade.ForBand(
                ItemsScroller,
                reach: TheatreTokens.MenuScrollEdgeReach,
                topInset: TheatreTokens.MenuScrollClearInset,
                bottomInset: TheatreTokens.MenuScrollClearInset);

            for (var i = 0; i < list.Items.Count; i++)
            {
                var index = i;
                var item = list.Items[i];
                var fg = ForegroundBrush(item);

                var icon = new FontIcon { FontSize = 16, Glyph = item.Glyph, Foreground = fg };
                var text = new TextBlock
                {
                    Text = item.Label,
                    FontSize = 16,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = fg,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var row = new Grid { ColumnSpacing = 12, Children = { icon, text } };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(text, 1);

                var border = new Border
                {
                    Padding = new Thickness(14, 11, 14, 11),
                    CornerRadius = new CornerRadius(12),
                    Background = item.IsProminent ? TheatreTokens.GlassSurfaceBrush(0.14) : new SolidColorBrush(Colors.Transparent),
                    Opacity = item.Enabled ? 1.0 : 0.45,
                    Child = row,
                };

                border.PointerEntered += (_, _) =>
                {
                    if (_session is not null && _session.MenuFocusIndex != index)
                    {
                        _session.MenuFocusIndex = index;
                    }
                };
                border.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    if (item.Enabled)
                    {
                        TheatreAnimations.AnimatePressBounce(border, 1.0f);
                        item.Action();
                    }
                };

                if (animateItems)
                {
                    TheatreAnimations.AnimateFeatherIn(border, i, isForward: true, waitMs: 120);
                }
                _edgeFade?.RegisterItem(border);

                _rowBorders.Add(border);
                ItemsPanel.Children.Add(border);
            }
        }

        if (focusIdx >= 0 && focusIdx < _rowBorders.Count)
        {
            RevealMenuRow(focusIdx);
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => UpdateSheenTarget(focusIdx));
        }
        else
        {
            _sheen.SetTarget(null);
        }
    }

    private void RevealMenuRow(int focusIdx)
    {
        if (focusIdx < 0 || focusIdx >= _rowBorders.Count || ItemsScroller.XamlRoot is null) return;
        var row = _rowBorders[focusIdx];
        if (row.XamlRoot is null || row.ActualHeight <= 0) return;
        var viewH = ItemsScroller.ViewportHeight > 0 ? ItemsScroller.ViewportHeight : ItemsScroller.ActualHeight;
        if (viewH <= 0) return;
        try
        {
            var top = row.TransformToVisual(ItemsScroller).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            var next = Core.Theatre.TheatreScrollMath.ComputeLookaheadOffset(
                top,
                top + row.ActualHeight,
                top,
                top + row.ActualHeight,
                ItemsScroller.VerticalOffset,
                0,
                viewH,
                0);
            if (next is { } offset) ItemsScroller.ChangeView(null, offset, null, disableAnimation: false);
        }
        catch { }
    }

    private async Task HoldLensDuringMenuTurnAsync(int serial)
    {
        _isLensHeld = true;
        _sheen.SetTarget(null);
        var focusStep = Math.Clamp((_session?.MenuFocusIndex ?? 0) + 1, 1, TheatreTokens.FeatherInMaxSteps);
        await Task.Delay(120 + focusStep * TheatreTokens.FeatherInStepMs + TheatreTokens.FeatherLiveAfterMs);
        if (_menuSerial != serial) return;
        _isLensHeld = false;
        _edgeFade?.Update();
        UpdateSheenTarget(_session?.MenuFocusIndex ?? 0);
    }

    private void UpdateSheenTarget(int focusIdx)
    {
        if (_isLensHeld || focusIdx < 0 || focusIdx >= _rowBorders.Count)
        {
            _sheen.SetTarget(null);
            return;
        }
        var row = _rowBorders[focusIdx];
        if (row.ActualWidth <= 0 || row.XamlRoot is null || _sheen.XamlRoot is null) return;
        // Use layout offset & size so feather rotation doesn't foreshorten the Sheen pill width.
        var offset = row.ActualOffset;
        _sheen.SetTarget(new TheatreLensTarget(focusIdx, new TheatreRect(offset.X, offset.Y, row.ActualWidth, row.ActualHeight), 12));
    }

    private static Brush ForegroundBrush(TheatreMenuItem item)
    {
        if (item.IsDestructive) return new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 105, 97));
        return new SolidColorBrush(Colors.White);
    }

    private void BackdropScrim_Tapped(object sender, TappedRoutedEventArgs e) => _session?.DismissMenu();

    private void MenuCard_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    private void PromptBox_TextChanged(object sender, TextChangedEventArgs e) =>
        PromptConfirmButton.IsEnabled = !string.IsNullOrWhiteSpace(PromptBox.Text);

    private void PromptBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && !string.IsNullOrWhiteSpace(PromptBox.Text))
        {
            e.Handled = true;
            SubmitPrompt();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            _activePrompt?.OnCancel();
        }
    }

    private void PromptConfirm_Click(object sender, RoutedEventArgs e) => SubmitPrompt();

    private void PromptCancel_Click(object sender, RoutedEventArgs e) => _activePrompt?.OnCancel();

    private void SubmitPrompt()
    {
        var text = PromptBox.Text.Trim();
        if (text.Length > 0) _activePrompt?.OnConfirm(text);
    }
}
