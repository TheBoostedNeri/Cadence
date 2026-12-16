using Cadence.Core.Models;
using Cadence.Core.Theatre;
using Cadence.Helpers;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Cadence.Theatre;

internal sealed record TheatreButtonSpec(
    TheatreFocusId Id,
    string Label,
    Action<TheatreActionKind> OnActivate,
    string? Glyph = null,
    bool IsProminent = false,
    bool IsDestructive = false);

internal sealed record TheatreHeroContent(
    string Eyebrow,
    string Title,
    string? Subtitle,
    IReadOnlyList<TheatreButtonSpec> Buttons,
    string? ArtworkUrl = null);

internal sealed record TheatreTileSpec(
    TheatreFocusId Id,
    string Title,
    Action<TheatreActionKind> OnActivate,
    string? Subtitle = null,
    string? ArtworkUrl = null,
    string? SymbolGlyph = null,
    string? Badge = null,
    bool IsCurrent = false,
    bool HasMenu = true,
    string? HintsText = null);

internal sealed record TheatreShelfSpec(
    string Id,
    string Title,
    IReadOnlyList<TheatreTileSpec> Tiles,
    bool IsLoading = false,
    AppError? Error = null,
    Action? OnRetry = null,
    Action? SeeAll = null,
    string? SeeAllSubtitle = null);

internal sealed record TheatreSongRowSpec(
    TheatreFocusId Id,
    string Title,
    Action<TheatreActionKind> OnActivate,
    string? Artist = null,
    string? ArtworkUrl = null,
    int? LeadingNumber = null,
    string? Detail = null,
    bool IsCurrent = false,
    bool Dimmed = false);

/// <summary>
/// Shared animated UI builders for Theatre Mode: spring-scaled action buttons, tiles, song rows,
/// pulsing placeholders, parallax hero previews, feather turnstiles, and gliding lens overlays.
/// </summary>
internal static class TheatreComponents
{
    public static StackPanel CreateButtonRow(TheatreSession session, IReadOnlyList<TheatreButtonSpec> buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var spec in buttons) row.Children.Add(CreateActionButton(session, spec));
        return row;
    }

    public static Border CreateActionButton(TheatreSession session, TheatreButtonSpec spec)
    {
        var border = new Border
        {
            Padding = new Thickness(18, 10, 18, 10),
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(1.5),
        };

        var fgColor = spec.IsDestructive
            ? Windows.UI.Color.FromArgb(255, 255, 105, 97)
            : spec.IsProminent
                ? Colors.Black
                : Colors.White;
        var fg = new SolidColorBrush(fgColor);

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (spec.Glyph is not null)
        {
            content.Children.Add(new FontIcon { FontSize = 15, Glyph = spec.Glyph, Foreground = fg });
        }
        content.Children.Add(new TextBlock
        {
            Text = spec.Label,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center,
        });
        border.Child = content;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(border, spec.Label);

        void ApplyVisual(bool focused)
        {
            if (spec.IsProminent)
            {
                border.Background = TheatreTokens.ProminentFillBrush;
                border.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(Colors.Transparent);
            }
            else
            {
                border.Background = focused ? TheatreTokens.GlassSurfaceBrush(0.28) : TheatreTokens.GlassSurfaceBrush(0.14);
                border.BorderBrush = focused ? TheatreTokens.FocusRingBrush : TheatreTokens.GlassRimBrush(0.55, 0.16);
            }
            TheatreAnimations.AnimateSpringScale(border, focused ? 1.08f : 1.0f, 0.5, 0.5, 0.72f, 0.24);
        }

        ApplyVisual(false);
        TheatreItemWiring.Attach(
            border,
            session,
            spec.Id,
            kind =>
            {
                TheatreAnimations.AnimatePressBounce(border, session.Focus.IsFocused(spec.Id) ? 1.08f : 1.0f);
                spec.OnActivate(kind);
            },
            ApplyVisual,
            cornerRadius: 20,
            outset: 4);
        return border;
    }

    public static Border CreateTile(TheatreSession session, TheatreTileSpec spec, double side)
    {
        var root = new StackPanel
        {
            Width = side,
            Spacing = 10,
        };

        var cardInner = new Grid();
        FontIcon? fallbackIcon = null;
        if (spec.SymbolGlyph is not null)
        {
            fallbackIcon = new FontIcon
            {
                FontSize = Math.Round(side * 0.28),
                Glyph = spec.SymbolGlyph,
                Foreground = new SolidColorBrush(TheatreTokens.White(220)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            cardInner.Children.Add(fallbackIcon);
        }
        if (!string.IsNullOrWhiteSpace(spec.ArtworkUrl))
        {
            var img = new Image
            {
                Source = Images.Medium(spec.ArtworkUrl),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.UniformToFill,
            };
            if (fallbackIcon is { } icon) img.ImageOpened += (_, _) => icon.Visibility = Visibility.Collapsed;
            cardInner.Children.Add(img);
        }
        if (spec.Badge is not null)
        {
            cardInner.Children.Add(new Border
            {
                Margin = new Thickness(10),
                Padding = new Thickness(8, 3, 8, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(TheatreTokens.Black(175)),
                Child = new TextBlock
                {
                    Text = spec.Badge,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.White),
                },
            });
        }
        if (spec.IsCurrent)
        {
            var bars = TheatreAnimations.CreateNowPlayingBars();
            bars.Margin = new Thickness(10);
            bars.HorizontalAlignment = HorizontalAlignment.Right;
            bars.VerticalAlignment = VerticalAlignment.Bottom;
            cardInner.Children.Add(bars);
        }

        var card = new Border
        {
            Width = side,
            Height = side,
            CornerRadius = new CornerRadius(TheatreTokens.TileCornerRadius),
            Background = TheatreTokens.TileFillBrush,
            BorderThickness = new Thickness(2.0),
            BorderBrush = new SolidColorBrush(TheatreTokens.White(35)),
            Child = cardInner,
        };
        root.Children.Add(card);

        var labels = new StackPanel { Spacing = 2 };
        labels.Children.Add(new TextBlock
        {
            Text = spec.Title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
        });
        if (!string.IsNullOrWhiteSpace(spec.Subtitle))
        {
            labels.Children.Add(new TextBlock
            {
                Text = spec.Subtitle,
                FontSize = 13,
                Foreground = TheatreTokens.SecondaryTextBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
            });
        }
        root.Children.Add(labels);

        var wrapper = new Border
        {
            Padding = new Thickness(4),
            Background = new SolidColorBrush(Colors.Transparent),
            Child = root,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(wrapper, spec.Title);

        void ApplyVisual(bool focused)
        {
            card.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(TheatreTokens.White(35));
            TheatreAnimations.AnimateSpringScale(card, focused ? 1.09f : 1.0f, 0.5, 1.0, 0.78f, 0.28);
            TheatreAnimations.AnimateOpacity(labels, focused ? 1.0f : 0.72f, 200);
        }

        ApplyVisual(false);
        // Register card bounds (excluding labels) with a subtle outset for the gliding page lens.
        wrapper.Loaded += (_, _) => session.RegisterLensElement(spec.Id, card, TheatreTokens.TileCornerRadius + 6, outset: 6);
        wrapper.Unloaded += (_, _) => session.UnregisterLensElement(spec.Id, card);
        TheatreItemWiring.Attach(
            wrapper,
            session,
            spec.Id,
            kind =>
            {
                TheatreAnimations.AnimatePressBounce(card, session.Focus.IsFocused(spec.Id) ? 1.09f : 1.0f);
                spec.OnActivate(kind);
            },
            ApplyVisual,
            spec.ArtworkUrl,
            registersLens: false,
            autoBringIntoView: false);
        return wrapper;
    }

    public static Border CreateSeeAllTile(TheatreSession session, string shelfId, double side, string? subtitle, Action onOpen)
    {
        var id = new TheatreFocusId.Action($"seeall-{shelfId}");
        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 6,
            Children =
            {
                new FontIcon { FontSize = 26, Glyph = "\uE72A", Foreground = new SolidColorBrush(Colors.White) },
                new TextBlock { Text = "See All", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center },
            },
        };
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 13,
                Foreground = TheatreTokens.SecondaryTextBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        var card = new Border
        {
            Width = side,
            Height = side,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4),
            CornerRadius = new CornerRadius(TheatreTokens.TileCornerRadius),
            Background = TheatreTokens.GlassSurfaceBrush(0.16),
            BorderThickness = new Thickness(2.0),
            Child = stack,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, "See All");

        void ApplyVisual(bool focused)
        {
            card.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(TheatreTokens.White(50));
            card.Background = focused ? TheatreTokens.GlassSurfaceBrush(0.28) : TheatreTokens.GlassSurfaceBrush(0.16);
            TheatreAnimations.AnimateSpringScale(card, focused ? 1.09f : 1.0f, 0.5, 1.0, 0.78f, 0.28);
        }

        ApplyVisual(false);
        TheatreItemWiring.Attach(
            card,
            session,
            id,
            _ =>
            {
                TheatreAnimations.AnimatePressBounce(card, session.Focus.IsFocused(id) ? 1.09f : 1.0f);
                onOpen();
            },
            ApplyVisual,
            cornerRadius: TheatreTokens.TileCornerRadius,
            outset: 6,
            autoBringIntoView: false);
        return card;
    }

    public static Border CreatePlaceholderTile(double side)
    {
        var card = new Border
        {
            Width = side,
            Height = side,
            CornerRadius = new CornerRadius(TheatreTokens.TileCornerRadius),
            Background = new SolidColorBrush(Colors.White),
            Opacity = 0.14,
        };
        var line = new Border
        {
            Width = side * 0.72,
            Height = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Colors.White),
            Opacity = 0.14,
        };
        var panel = new StackPanel { Width = side, Spacing = 10, Children = { card, line } };

        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        foreach (var target in new UIElement[] { card, line })
        {
            var anim = new DoubleAnimation { From = 0.12, To = 0.26, Duration = TimeSpan.FromMilliseconds(900) };
            Storyboard.SetTarget(anim, target);
            Storyboard.SetTargetProperty(anim, "Opacity");
            sb.Children.Add(anim);
        }
        panel.Loaded += (_, _) => sb.Begin();
        panel.Unloaded += (_, _) => sb.Stop();
        return new Border { Padding = new Thickness(4), Child = panel };
    }

    public static Border CreateSongRow(TheatreSession session, TheatreSongRowSpec spec)
    {
        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (spec.LeadingNumber is { } number)
        {
            grid.Children.Add(new TextBlock
            {
                Width = 34,
                Text = number.ToString(),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = spec.IsCurrent ? new SolidColorBrush(Colors.White) : TheatreTokens.SecondaryTextBrush,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else if (!string.IsNullOrWhiteSpace(spec.ArtworkUrl))
        {
            grid.Children.Add(new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(8),
                Background = TheatreTokens.TileFillBrush,
                Child = new Image
                {
                    Source = Images.Thumbnail(spec.ArtworkUrl),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Stretch = Stretch.UniformToFill,
                },
            });
        }
        else
        {
            grid.Children.Add(new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(8),
                Background = TheatreTokens.TileFillBrush,
                Child = new FontIcon { FontSize = 16, Glyph = "\uEC4F", Foreground = TheatreTokens.SecondaryTextBrush },
            });
        }

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        titleStack.Children.Add(new TextBlock
        {
            Text = spec.Title,
            FontSize = 16,
            FontWeight = spec.IsCurrent ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
        });
        if (!string.IsNullOrWhiteSpace(spec.Artist))
        {
            titleStack.Children.Add(new TextBlock
            {
                Text = spec.Artist,
                FontSize = 13,
                Foreground = TheatreTokens.SecondaryTextBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
            });
        }
        Grid.SetColumn(titleStack, 1);
        grid.Children.Add(titleStack);

        if (spec.IsCurrent)
        {
            var bars = TheatreAnimations.CreateNowPlayingBars();
            bars.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(bars, 2);
            grid.Children.Add(bars);
        }

        if (!string.IsNullOrWhiteSpace(spec.Detail))
        {
            var detail = new TextBlock
            {
                Text = spec.Detail,
                FontSize = 13,
                Foreground = TheatreTokens.MutedTextBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(detail, 3);
            grid.Children.Add(detail);
        }

        var row = new Border
        {
            Padding = new Thickness(16, 10, 16, 10),
            CornerRadius = new CornerRadius(TheatreTokens.RowCornerRadius),
            BorderThickness = new Thickness(1.5),
            Opacity = spec.Dimmed ? 0.72 : 1.0,
            Child = grid,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, spec.Title);

        void ApplyVisual(bool focused)
        {
            row.Background = focused
                ? TheatreTokens.FocusedRowFillBrush
                : spec.IsCurrent
                    ? TheatreTokens.SubtleRowFillBrush
                    : new SolidColorBrush(Colors.Transparent);
            row.BorderBrush = focused ? TheatreTokens.FocusRingBrush : new SolidColorBrush(Colors.Transparent);
            TheatreAnimations.AnimateSpringScale(row, focused ? 1.02f : 1.0f, 0.5, 0.5, 0.76f, 0.24);
        }

        ApplyVisual(false);
        TheatreItemWiring.Attach(
            row,
            session,
            spec.Id,
            kind =>
            {
                TheatreAnimations.AnimatePressBounce(row, session.Focus.IsFocused(spec.Id) ? 1.02f : 1.0f);
                spec.OnActivate(kind);
            },
            ApplyVisual,
            spec.ArtworkUrl,
            cornerRadius: TheatreTokens.RowCornerRadius,
            autoBringIntoView: false);
        return row;
    }

    public static UIElement BuildShelvesPage(
        TheatreSession session,
        TheatrePageKey pageKey,
        TheatreHeroContent hero,
        IReadOnlyList<TheatreShelfSpec> shelves,
        double viewportWidth,
        double viewportHeight,
        bool wrapsShelves = false,
        TheatreTurnContext? turn = null)
    {
        var t = turn ?? new TheatreTurnContext(false, false, true, 0);
        var feather = new TheatreFeatherScope(t.AnimateTurn, t.IsForward, t.ArrivalDelayMs);

        session.ClearPageActivators();
        var tileSide = Math.Clamp(viewportHeight * TheatreTokens.TileHeightFraction, TheatreTokens.TileMinSide, TheatreTokens.TileMaxSide);
        var colsPerRow = wrapsShelves
            ? Math.Max(1, (int)Math.Floor((Math.Max(600, viewportWidth) - TheatreTokens.EdgeMargin * 2 + TheatreTokens.TileSpacing) / (tileSide + TheatreTokens.TileSpacing)))
            : int.MaxValue;

        var focusRows = new List<TheatreFocusRow>();
        if (hero.Buttons.Count > 0)
        {
            focusRows.Add(new TheatreFocusRow("hero", hero.Buttons.Select(b => b.Id).ToList()));
        }

        // Gliding page-level glass lens overlay inside scroll content so it stays frame-locked at 120fps
        var pageContainer = new Grid();
        TheatreFeatherScope.Attach(pageContainer, feather);
        var lensOverlay = new TheatreLensOverlay(TheatreLensMaterial.Glass)
        {
            FadesUnderTopBar = true,
            TopBarReferenceRoot = pageContainer,
        };

        var heroHeight = Math.Clamp(viewportHeight * 0.42 - TheatreTokens.TopBarHeight, 160, 260);
        var bottomRoom = Math.Max(64.0, viewportHeight - TheatreTokens.TopBarHeight - tileSide * 2.0);
        var pageStack = new StackPanel
        {
            Padding = new Thickness(TheatreTokens.EdgeMargin, TheatreTokens.TopBarHeight + 24, TheatreTokens.EdgeMargin, bottomRoom),
            Spacing = 36,
        };
        var pageHost = new Grid { Children = { lensOverlay, pageStack } };

        var vScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = pageHost,
        };
        var edgeFade = TheatreScrollEdgeFade.ForTopBar(vScroll, feather);
        var vLookahead = new TheatreScrollLookahead(vScroll, session, isHorizontal: false, TheatreTokens.TopBarHeight + 16, 36);

        // Hero (two-way cross-slide between default hero and focused tile preview)
        var heroHost = new Grid { MaxWidth = 760, MinHeight = 175, HorizontalAlignment = HorizontalAlignment.Left };
        FrameworkElement? currentHeroStack = null;
        void RenderHeroContent(TheatreShelfSpec? shelf, TheatreTileSpec? tile, bool animate)
        {
            var stack = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
            var eyebrow = tile is not null && shelf is not null && !string.IsNullOrWhiteSpace(shelf.Title) ? shelf.Title : hero.Eyebrow;
            var title = tile?.Title ?? hero.Title;
            var subtitle = tile is not null ? tile.Subtitle : hero.Subtitle;

            var eyebrowBlock = new TextBlock
            {
                Text = eyebrow.ToUpperInvariant(),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                CharacterSpacing = 120,
                Foreground = TheatreTokens.SecondaryTextBrush,
                MaxLines = 1,
            };
            var titleBlock = new TextBlock
            {
                Text = title,
                FontSize = viewportHeight >= 900 ? 56 : 46,
                FontWeight = FontWeights.ExtraBold,
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            stack.Children.Add(eyebrowBlock);
            stack.Children.Add(titleBlock);
            if (!animate)
            {
                feather.Register(eyebrowBlock);
                feather.Register(titleBlock);
            }

            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var subtitleBlock = new TextBlock
                {
                    Text = subtitle,
                    FontSize = 20,
                    FontWeight = FontWeights.Medium,
                    Foreground = TheatreTokens.SecondaryTextBrush,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLines = 2,
                };
                stack.Children.Add(subtitleBlock);
                if (!animate) feather.Register(subtitleBlock);
            }
            if (tile is null && hero.Buttons.Count > 0)
            {
                var row = CreateButtonRow(session, hero.Buttons);
                row.Margin = new Thickness(0, 8, 0, 0);
                stack.Children.Add(row);
                if (!animate) feather.Register(row);
            }
            else if (tile is not null)
            {
                var hintsText = tile.HintsText ?? (tile.HasMenu ? "Enter Play  ·  Shift+Enter Shuffle  ·  Alt+Enter More" : "Enter Open");
                stack.Children.Add(new TextBlock
                {
                    Margin = new Thickness(0, 8, 0, 0),
                    Text = hintsText,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TheatreTokens.MutedTextBrush,
                });
            }

            var outgoing = currentHeroStack;
            currentHeroStack = stack;
            if (animate && outgoing is not null)
            {
                outgoing.IsHitTestVisible = false;
                TheatreAnimations.AnimateHeroExit(outgoing, toY: -8f);
                var removeTarget = outgoing;
                heroHost.DispatcherQueue.TryEnqueue(async () =>
                {
                    await Task.Delay(240);
                    heroHost.Children.Remove(removeTarget);
                });
                heroHost.Children.Add(stack);
                TheatreAnimations.AnimateHeroPreview(stack, fromY: 16f);
            }
            else
            {
                heroHost.Children.Clear();
                heroHost.Children.Add(stack);
                if (animate) TheatreAnimations.AnimateHeroPreview(stack, fromY: 16f);
            }
        }

        RenderHeroContent(null, null, animate: false);
        if (t.AnimateCascade) TheatreAnimations.AnimateCascade(heroHost, 1);
        pageStack.Children.Add(heroHost);

        var heroVisual = ElementCompositionPreview.GetElementVisual(heroHost);
        TheatreTileSpec? lastPreviewTile = null;
        void UpdateOverlayTarget()
        {
            var focusId = session.Focus.Focus;
            var isHeroBtn = focusId is not null && hero.Buttons.Any(b => Equals(b.Id, focusId));
            var (heroAlpha, _) = TheatreScrollMath.ComputeHeroScrollState(
                vScroll.VerticalOffset,
                heroHeight,
                TheatreTokens.HeroFadeDistanceFraction,
                TheatreTokens.HeroFadeSteps,
                TheatreTokens.HeroScrollDrift);
            var heroFadedOut = isHeroBtn && heroAlpha < 0.25;
            if (feather.IsTurning || session.Focus.IsFocusHidden || focusId is null || focusId.IsInTopBar || heroFadedOut)
            {
                lensOverlay.SetTarget(null);
            }
            else
            {
                var target = session.ResolveLensTarget(lensOverlay, focusId);
                lensOverlay.SetTarget(target);
            }

            (TheatreShelfSpec Shelf, TheatreTileSpec Tile)? match = null;
            if (!session.Focus.IsFocusHidden && focusId is not null)
            {
                foreach (var shelf in shelves)
                {
                    var found = shelf.Tiles.FirstOrDefault(t => Equals(t.Id, focusId));
                    if (found is not null) { match = (shelf, found); break; }
                }
            }
            if (!ReferenceEquals(match?.Tile, lastPreviewTile))
            {
                lastPreviewTile = match?.Tile;
                RenderHeroContent(match?.Shelf, match?.Tile, animate: true);
            }
        }

        // Shelves
        var stepCounter = 1;
        foreach (var shelf in shelves)
        {
            var shelfStack = new StackPanel { Spacing = 14 };
            if (!string.IsNullOrWhiteSpace(shelf.Title))
            {
                var shelfTitle = new TextBlock
                {
                    Text = shelf.Title,
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.White),
                };
                feather.Register(shelfTitle);
                edgeFade.RegisterItem(shelfTitle);
                shelfStack.Children.Add(shelfTitle);
            }

            if (shelf.Error is { } error)
            {
                var retryId = new TheatreFocusId.Action($"retry-{shelf.Id}");
                focusRows.Add(new TheatreFocusRow(shelf.Id, [retryId]));
                var retryBox = new Border
                {
                    Padding = new Thickness(20),
                    CornerRadius = new CornerRadius(16),
                    Background = TheatreTokens.GlassSurfaceBrush(0.14),
                    Child = new StackPanel
                    {
                        Spacing = 10,
                        Children =
                        {
                            new TextBlock { Text = error.Title, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White) },
                            new TextBlock { Text = error.Message, FontSize = 14, Foreground = TheatreTokens.SecondaryTextBrush, TextWrapping = TextWrapping.Wrap },
                            CreateActionButton(session, new TheatreButtonSpec(retryId, "Try Again", _ => shelf.OnRetry?.Invoke(), "\uE72C")),
                        },
                    },
                };
                feather.Register(retryBox);
                vLookahead.RegisterItem(retryId, retryBox);
                shelfStack.Children.Add(retryBox);
                edgeFade.RegisterItem(retryBox);
            }
            else if (shelf.Tiles.Count > 0)
            {
                var itemIds = shelf.Tiles.Select(ti => ti.Id).ToList();
                if (shelf.SeeAll is not null) itemIds.Add(new TheatreFocusId.Action($"seeall-{shelf.Id}"));

                if (wrapsShelves)
                {
                    for (var offset = 0; offset < itemIds.Count; offset += colsPerRow)
                    {
                        focusRows.Add(new TheatreFocusRow($"{shelf.Id}-{offset}", itemIds.Skip(offset).Take(colsPerRow).ToList()));
                    }
                    var gridPanel = new StackPanel { Spacing = 24 };
                    for (var offset = 0; offset < shelf.Tiles.Count; offset += colsPerRow)
                    {
                        var rowPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = TheatreTokens.TileSpacing - 8 };
                        foreach (var tile in shelf.Tiles.Skip(offset).Take(colsPerRow))
                        {
                            var el = CreateTile(session, tile, tileSide);
                            feather.Register(el);
                            vLookahead.RegisterItem(tile.Id, el);
                            rowPanel.Children.Add(el);
                        }
                        gridPanel.Children.Add(rowPanel);
                    }
                    shelfStack.Children.Add(gridPanel);
                    edgeFade.RegisterItem(gridPanel);
                }
                else
                {
                    focusRows.Add(new TheatreFocusRow(shelf.Id, itemIds));
                    var strip = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = TheatreTokens.TileSpacing - 8,
                        Padding = new Thickness(4, 12, TheatreTokens.EdgeMargin + 16, 12),
                        Background = new SolidColorBrush(Colors.Transparent),
                    };
                    var hScroll = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                        HorizontalScrollMode = ScrollMode.Enabled,
                        VerticalScrollMode = ScrollMode.Disabled,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        IsVerticalRailEnabled = false,
                        IsVerticalScrollChainingEnabled = true,
                        IsHorizontalRailEnabled = true,
                        Margin = new Thickness(-4, -12, -TheatreTokens.EdgeMargin, -12),
                        Content = strip,
                    };
                    TheatreAnimations.EnableImplicitOffsetAndScale(hScroll);
                    TheatreShelfWheelBridge.Attach(strip, hScroll, vScroll);
                    var hLookahead = new TheatreScrollLookahead(hScroll, session, isHorizontal: true, TheatreTokens.EdgeMargin, TheatreTokens.EdgeMargin);
                    foreach (var tile in shelf.Tiles)
                    {
                        var el = CreateTile(session, tile, tileSide);
                        feather.Register(el);
                        vLookahead.RegisterItem(tile.Id, shelfStack);
                        hLookahead.RegisterItem(tile.Id, el);
                        strip.Children.Add(el);
                    }
                    if (shelf.SeeAll is { } seeAll)
                    {
                        var seeAllId = new TheatreFocusId.Action($"seeall-{shelf.Id}");
                        var seeAllTile = CreateSeeAllTile(session, shelf.Id, tileSide, shelf.SeeAllSubtitle, seeAll);
                        feather.Register(seeAllTile);
                        vLookahead.RegisterItem(seeAllId, shelfStack);
                        hLookahead.RegisterItem(seeAllId, seeAllTile);
                        strip.Children.Add(seeAllTile);
                    }

                    hScroll.ViewChanged += (_, _) =>
                    {
                        session.Focus.NoteScroll();
                        UpdateOverlayTarget();
                    };
                    shelfStack.Children.Add(hScroll);
                    edgeFade.RegisterItem(hScroll);
                }
            }
            else if (shelf.IsLoading)
            {
                var placeholders = new StackPanel { Orientation = Orientation.Horizontal, Spacing = TheatreTokens.TileSpacing - 8 };
                for (var i = 0; i < 6; i++) placeholders.Children.Add(CreatePlaceholderTile(tileSide));
                shelfStack.Children.Add(placeholders);
                edgeFade.RegisterItem(placeholders);
            }

            if (t.AnimateCascade) TheatreAnimations.AnimateCascade(shelfStack, Math.Min(stepCounter + 1, 5));
            stepCounter++;
            pageStack.Children.Add(shelfStack);
        }

        session.Focus.SetPageRows(pageKey, focusRows, hero.ArtworkUrl);
        TheatreAnimations.AttachHeroParallax(vScroll, heroHost, heroHeight);

        vScroll.ViewChanged += (_, _) =>
        {
            session.Focus.NoteScroll();
            t.OnScrollOffsetChanged?.Invoke(vScroll.VerticalOffset);
            UpdateOverlayTarget();
        };

        void OnFocusChanged()
        {
            if (session.Focus.FocusMovedByKeyboard && session.Focus.Focus is { } focusedId && hero.Buttons.Any(b => Equals(b.Id, focusedId)))
            {
                vScroll.ChangeView(null, 0, null, disableAnimation: false);
            }
            UpdateOverlayTarget();
        }
        void OnPress(int serial)
        {
            if (session.Focus.Focus is { IsInTopBar: false }) lensOverlay.TriggerPress(serial);
        }

        feather.TurningEnded += UpdateOverlayTarget;
        heroHost.SizeChanged += (_, e) =>
        {
            // The hero swaps to the focused tile's details, which can be taller or shorter. Only
            // let it grow, so the shelves under it don't jump as focus moves between tiles, and
            // put the lens back on its tile once the shelves have moved.
            if (e.NewSize.Height > heroHost.MinHeight) heroHost.MinHeight = e.NewSize.Height;
            UpdateOverlayTarget();
        };
        pageContainer.Loaded += (_, _) =>
        {
            session.Focus.Changed += OnFocusChanged;
            session.PressTriggered += OnPress;
            if (t.InitialScrollOffset > 0)
            {
                vScroll.ChangeView(null, t.InitialScrollOffset, null, disableAnimation: true);
            }
            pageContainer.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                feather.FlushArrival(pageContainer);
                UpdateOverlayTarget();
            });
        };
        pageContainer.Unloaded += (_, _) =>
        {
            feather.TurningEnded -= UpdateOverlayTarget;
            session.Focus.Changed -= OnFocusChanged;
            session.PressTriggered -= OnPress;
        };

        pageContainer.Children.Add(vScroll);
        return pageContainer;
    }

    public static UIElement BuildListPage(
        TheatreSession session,
        TheatrePageKey pageKey,
        string eyebrow,
        string title,
        string? subtitle,
        string? artworkUrl,
        string? symbolGlyph,
        IReadOnlyList<TheatreButtonSpec> buttons,
        IReadOnlyList<TheatreSongRowSpec> songs,
        double viewportWidth,
        double viewportHeight,
        bool isLoading = false,
        AppError? error = null,
        Action? onRetry = null,
        string? emptyTitle = null,
        string? emptyMessage = null,
        FrameworkElement? accessory = null,
        TheatreFocusId? accessoryFocusId = null,
        TheatreTurnContext? turn = null)
    {
        var t = turn ?? new TheatreTurnContext(false, false, true, 0);
        var feather = new TheatreFeatherScope(t.AnimateTurn, t.IsForward, t.ArrivalDelayMs);

        session.ClearPageActivators();
        var headerW = Math.Clamp(viewportWidth * TheatreTokens.ListHeaderWidthFraction, TheatreTokens.ListHeaderMinWidth, TheatreTokens.ListHeaderMaxWidth);
        var artSide = Math.Min(headerW, Math.Max(180, viewportHeight * 0.34));

        var focusRows = new List<TheatreFocusRow>();
        if (accessoryFocusId is not null) focusRows.Add(new TheatreFocusRow("accessory", [accessoryFocusId]));
        if (buttons.Count > 0) focusRows.Add(new TheatreFocusRow("list-actions", buttons.Select(b => b.Id).ToList()));
        if (error is not null && onRetry is not null)
        {
            focusRows.Add(new TheatreFocusRow("list-retry", [new TheatreFocusId.Action("list-retry")]));
        }
        for (var i = 0; i < songs.Count; i++)
        {
            focusRows.Add(new TheatreFocusRow($"row-{i}", [songs[i].Id]));
        }

        var root = new Grid
        {
            Padding = new Thickness(TheatreTokens.EdgeMargin, 0, TheatreTokens.EdgeMargin, 0),
            ColumnSpacing = TheatreTokens.ListColumnSpacing - 16,
        };
        TheatreFeatherScope.Attach(root, feather);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(headerW) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left sticky header
        var leftStack = new StackPanel
        {
            Padding = new Thickness(0, TheatreTokens.TopBarHeight + 16, 0, 32),
            Spacing = 14,
            VerticalAlignment = VerticalAlignment.Top,
        };
        if (!string.IsNullOrWhiteSpace(artworkUrl) || symbolGlyph is not null)
        {
            var artInner = new Grid();
            FontIcon? artFallback = null;
            if (symbolGlyph is not null)
            {
                artFallback = new FontIcon
                {
                    FontSize = Math.Round(artSide * 0.28),
                    Glyph = symbolGlyph,
                    Foreground = new SolidColorBrush(TheatreTokens.White(220)),
                };
                artInner.Children.Add(artFallback);
            }
            if (!string.IsNullOrWhiteSpace(artworkUrl))
            {
                var img = new Image
                {
                    Source = Images.Medium(artworkUrl),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Stretch = Stretch.UniformToFill,
                };
                if (artFallback is { } icon) img.ImageOpened += (_, _) => icon.Visibility = Visibility.Collapsed;
                artInner.Children.Add(img);
            }
            var artBox = new Border
            {
                Width = artSide,
                Height = artSide,
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(TheatreTokens.StageCornerRadius),
                Background = TheatreTokens.TileFillBrush,
                Child = artInner,
            };
            feather.Register(artBox);
            leftStack.Children.Add(artBox);
        }

        var titleGroup = new StackPanel { Spacing = 8 };
        titleGroup.Children.Add(new TextBlock
        {
            Text = eyebrow.ToUpperInvariant(),
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            CharacterSpacing = 120,
            Foreground = TheatreTokens.SecondaryTextBrush,
        });
        titleGroup.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 38,
            FontWeight = FontWeights.ExtraBold,
            Foreground = new SolidColorBrush(Colors.White),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 3,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            titleGroup.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 18,
                Foreground = TheatreTokens.SecondaryTextBrush,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        feather.Register(titleGroup);
        leftStack.Children.Add(titleGroup);

        if (accessory is not null)
        {
            if (accessory is FrameworkElement accFe) feather.Register(accFe);
            leftStack.Children.Add(accessory);
        }
        if (buttons.Count > 0)
        {
            var buttonRow = CreateButtonRow(session, buttons);
            feather.Register(buttonRow);
            leftStack.Children.Add(buttonRow);
        }

        if (t.AnimateCascade) TheatreAnimations.AnimateCascade(leftStack, 1);
        root.Children.Add(leftStack);

        // Right column with gliding Sheen lens fading cleanly under the top bar
        var sheenOverlay = new TheatreLensOverlay(TheatreLensMaterial.Sheen)
        {
            FadesUnderTopBar = true,
            TopBarReferenceRoot = root,
        };
        ScrollViewer? listScroller = null;
        UIElement rightContent;
        if (error is not null)
        {
            var retryStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 12,
                MaxWidth = 420,
                Children =
                {
                    new FontIcon { FontSize = 40, Glyph = "\uE783", Foreground = TheatreTokens.SecondaryTextBrush },
                    new TextBlock { Text = error.Title, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = error.Message, FontSize = 15, Foreground = TheatreTokens.SecondaryTextBrush, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                },
            };
            if (onRetry is not null)
            {
                retryStack.Children.Add(new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { CreateActionButton(session, new TheatreButtonSpec(new TheatreFocusId.Action("list-retry"), "Try Again", _ => onRetry(), "\uE72C", IsProminent: true)) },
                });
            }
            feather.Register(retryStack);
            rightContent = retryStack;
        }
        else if (isLoading && songs.Count == 0)
        {
            rightContent = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 12,
                Children =
                {
                    new ProgressRing { IsActive = true, Width = 36, Height = 36, Foreground = new SolidColorBrush(Colors.White) },
                    new TextBlock { Text = "Loading…", FontSize = 16, Foreground = TheatreTokens.SecondaryTextBrush },
                },
            };
        }
        else if (songs.Count == 0 && emptyTitle is not null)
        {
            rightContent = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 8,
                MaxWidth = 420,
                Children =
                {
                    new TextBlock { Text = emptyTitle, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = emptyMessage ?? "", FontSize = 15, Foreground = TheatreTokens.SecondaryTextBrush, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                },
            };
        }
        else
        {
            var rowsPanel = new StackPanel
            {
                Padding = new Thickness(8, TheatreTokens.TopBarHeight + 16, 8, 64),
                Spacing = 4,
            };
            var listHost = new Grid { Children = { sheenOverlay, rowsPanel } };
            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Content = listHost,
            };
            listScroller = scroller;
            var edgeFade = TheatreScrollEdgeFade.ForTopBar(scroller, feather);
            var listLookahead = new TheatreScrollLookahead(scroller, session, isHorizontal: false, TheatreTokens.TopBarHeight + 16, 36);

            for (var i = 0; i < songs.Count; i++)
            {
                var row = CreateSongRow(session, songs[i]);
                feather.Register(row);
                edgeFade.RegisterItem(row, songs[i].Dimmed ? 0.72 : 1.0);
                listLookahead.RegisterItem(songs[i].Id, row);
                rowsPanel.Children.Add(row);
            }
            scroller.ViewChanged += (_, _) =>
            {
                session.Focus.NoteScroll();
                t.OnScrollOffsetChanged?.Invoke(scroller.VerticalOffset);
                UpdateSheen();
            };
            if (t.AnimateCascade) TheatreAnimations.AnimateCascade(listHost, 2);
            rightContent = scroller;
        }

        if (rightContent is FrameworkElement fe) Grid.SetColumn(fe, 1);
        root.Children.Add(rightContent);

        void UpdateSheen()
        {
            var id = session.Focus.Focus;
            if (feather.IsTurning || session.Focus.IsFocusHidden || id is null || id.IsInTopBar || sheenOverlay.XamlRoot is null)
            {
                sheenOverlay.SetTarget(null);
                return;
            }
            sheenOverlay.SetTarget(session.ResolveLensTarget(sheenOverlay, id));
        }
        void OnPress(int serial)
        {
            if (session.Focus.Focus is { IsInTopBar: false }) sheenOverlay.TriggerPress(serial);
        }

        feather.TurningEnded += UpdateSheen;
        root.Loaded += (_, _) =>
        {
            session.Focus.Changed += UpdateSheen;
            session.PressTriggered += OnPress;
            if (listScroller is not null && t.InitialScrollOffset > 0)
            {
                listScroller.ChangeView(null, t.InitialScrollOffset, null, disableAnimation: true);
            }
            root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                feather.FlushArrival(root);
                UpdateSheen();
            });
        };
        root.Unloaded += (_, _) =>
        {
            feather.TurningEnded -= UpdateSheen;
            session.Focus.Changed -= UpdateSheen;
            session.PressTriggered -= OnPress;
        };

        session.Focus.SetPageRows(pageKey, focusRows, artworkUrl);
        return root;
    }
}
