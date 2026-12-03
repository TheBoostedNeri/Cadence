import SwiftUI

/// Remote artwork cropped to fill its frame, with a symbol placeholder while loading or on failure.
struct ArtworkView: View {
    let url: URL?
    /// Square side length; `nil` fills the proposed space.
    var size: CGFloat?
    var cornerRadius: CGFloat = Radius.small
    var placeholderSymbol = "music.note"

    var body: some View {
        Rectangle()
            .fill(Palette.artworkPlaceholder)
            .overlay {
                AsyncImage(url: url, transaction: Transaction(animation: Motion.quick)) { phase in
                    if let image = phase.image {
                        image
                            .resizable()
                            .scaledToFill()
                    } else {
                        Image(systemName: placeholderSymbol)
                            .font(.system(size: (size ?? ArtworkSize.header) * Layout.placeholderSymbolScale))
                            .foregroundStyle(Palette.textSecondary)
                    }
                }
            }
            .frame(width: size, height: size)
            .clipShape(.rect(cornerRadius: cornerRadius))
            // Clipping hides the image's overflow but still lets it take clicks and taps. A cover
            // filling a tall, narrow frame spills far past its sides, and Now Playing's backdrop
            // spilled over the middle of the app, so nothing there could be clicked.
            .contentShape(.rect(cornerRadius: cornerRadius))
            .accessibilityHidden(true)
    }
}

/// Artwork blurred into a wash of its colors and dimmed, so white text reads on top.
struct BlurredArtwork: View {
    let url: URL?
    let radius: CGFloat

    var body: some View {
        ZStack {
            Palette.playerBackground
            ArtworkView(url: url, cornerRadius: Radius.none)
                .blur(radius: radius, opaque: true)
                .saturation(ColorAdjustment.backdropSaturation)
            Palette.backdropDim
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

extension View {
    /// A hero header's artwork behind this view, as on Home and an artist's page: edge to edge,
    /// fading into a blurred, saturated copy of itself. The artwork runs under the side safe
    /// areas, such as a folding display's vertical bar, while this view's content stays inside
    /// them; on the Mac it fills the page beside the sidebar and is mirrored under it. Pulling down stretches the artwork. With a `parallaxRate`, scrolling down holds the
    /// artwork back by that fraction of the distance, so the sheet slides up over it.
    ///
    /// Put it on a view `height` tall at the top of a scroll view that ignores the top safe
    /// area, with the rest of the page below it in a `heroSheet()`. Keep its content
    /// `Layout.heroSheetOverlap` clear of the bottom, which the sheet covers.
    func heroArtwork(
        url: URL?,
        height: CGFloat,
        placeholderSymbol: String = "music.note",
        parallaxRate: CGFloat = 0
    ) -> some View {
        background(alignment: .top) {
            HeroArtwork(url: url, height: height, placeholderSymbol: placeholderSymbol)
                // Only while scrolling down; a pull keeps the stretch's own movement.
                .visualEffect { content, proxy in
                    let scrolled = max(0, -proxy.frame(in: .scrollView).minY)
                    return content.offset(y: scrolled * parallaxRate)
                }
                .allowsHitTesting(false)
                #if os(macOS)
                // Fills the page beside the sidebar, so it's centered there; under the sidebar
                // the system extends it as a mirrored, blurred copy.
                .backgroundExtensionEffect()
                #else
                .ignoresSafeArea(.container, edges: .horizontal)
                #endif
        }
    }

    /// The page below a hero, on a sheet with rounded top corners that rises over the hero's
    /// bottom edge, so the artwork ends cleanly instead of fading through gray into the page.
    /// The sheet runs under the side and bottom safe areas; its content stays inside them.
    func heroSheet() -> some View {
        frame(maxWidth: .infinity, alignment: .leading)
            .background {
                UnevenRoundedRectangle(
                    topLeadingRadius: Radius.xLarge,
                    topTrailingRadius: Radius.xLarge,
                    style: .continuous
                )
                .fill(Palette.surface)
                .shadow(color: Palette.shadow, radius: Elevation.shadowRadius, y: -Elevation.shadowOffsetY / 2)
                .ignoresSafeArea(.container, edges: [.horizontal, .bottom])
            }
            .padding(.top, -Layout.heroSheetOverlap)
    }
}

private struct HeroArtwork: View {
    let url: URL?
    let height: CGFloat
    let placeholderSymbol: String

    var body: some View {
        ZStack(alignment: .top) {
            backdrop
            sharpArtwork
        }
    }

    /// The artwork itself, sharp at the top and blurring progressively toward the bottom, where
    /// the hero's text sits: one copy of the artwork through the `variableBlur` Metal shader
    /// (VariableBlur.metal), as SwiftUI's own blur takes a single radius. With the darkening
    /// on top, so the text reads on any artwork.
    private var sharpArtwork: some View {
        let blur = ProgressiveBlur(
            start: Layout.heroSharpFadeStart,
            end: Layout.heroSharpFadeEnd,
            radius: BlurRadius.backdrop,
            saturationBoost: ColorAdjustment.backdropSaturation - 1
        )
        return ZStack {
            artwork
                .visualEffect { content, proxy in
                    content.progressiveBlur(blur, size: proxy.size)
                }
            // Darkest behind the hero's text, then easing off toward the sheet's edge.
            LinearGradient(
                stops: [
                    .init(color: .clear, location: Layout.heroSharpFadeStart),
                    .init(color: Palette.scrim, location: Layout.heroScrimPeak),
                    .init(color: Palette.backdropDim, location: 1),
                ],
                startPoint: .top,
                endPoint: .bottom
            )
        }
        .frame(height: height)
        .clipped()
        .visualEffect { content, proxy in
            let pull = max(0, proxy.frame(in: .scrollView).minY)
            return content.scaleEffect(1 + pull / max(proxy.size.height, 1), anchor: .bottom)
        }
        .accessibilityHidden(true)
    }

    private var artwork: some View {
        ArtworkView(url: url, cornerRadius: Radius.none, placeholderSymbol: placeholderSymbol)
            .frame(height: height)
            .clipped()
    }

    /// The blurred artwork behind the hero. It reaches far above it, further than any pull,
    /// so a hard pull (held down during a refresh) never uncovers the top of the screen, where
    /// the system's refresh spinner would flicker through. It stops at the hero's bottom,
    /// where the page's sheet covers it.
    private var backdrop: some View {
        let above = max(height, Layout.heroPullCoverHeight)
        let total = above + height
        /// A point down the hero, as a fraction of the backdrop's height.
        func inHero(_ fraction: CGFloat) -> CGFloat { (above + height * fraction) / total }
        return ZStack {
            BlurredArtwork(url: url, radius: BlurRadius.backdrop)
            // Darkest behind the hero's text, then easing off toward the sheet's edge.
            LinearGradient(
                stops: [
                    .init(color: .clear, location: inHero(Layout.heroSharpFadeStart)),
                    .init(color: Palette.scrim, location: inHero(Layout.heroScrimPeak)),
                    .init(color: Palette.backdropDim, location: inHero(1)),
                ],
                startPoint: .top,
                endPoint: .bottom
            )
        }
        .frame(height: total)
        .offset(y: -above)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// How a progressive blur runs: none above `start`, rising to `radius` at `end` (fractions of
/// the height), with colors deepened by up to `saturationBoost` as it grows. Values rather than
/// tokens, so `visualEffect` can use it while it renders, off the main actor.
private nonisolated struct ProgressiveBlur: Sendable {
    let start: CGFloat
    let end: CGFloat
    let radius: CGFloat
    let saturationBoost: CGFloat
}

private extension VisualEffect {
    /// A progressive blur in two passes, across then down, of the `variableBlur` shader in
    /// VariableBlur.metal. Only the second pass deepens the colors, so it happens once.
    nonisolated func progressiveBlur(_ blur: ProgressiveBlur, size: CGSize) -> some VisualEffect {
        func pass(direction: CGPoint, saturationBoost: CGFloat) -> Shader {
            ShaderLibrary.variableBlur(
                .float2(size),
                .float(blur.start),
                .float(blur.end),
                .float(blur.radius),
                .float2(direction),
                .float(saturationBoost)
            )
        }
        let reach = CGSize(width: blur.radius, height: blur.radius)
        return layerEffect(pass(direction: CGPoint(x: 1, y: 0), saturationBoost: 0), maxSampleOffset: reach)
            .layerEffect(pass(direction: CGPoint(x: 0, y: 1), saturationBoost: blur.saturationBoost), maxSampleOffset: reach)
    }
}
