#if os(macOS)
import SwiftUI

/// Theatre Mode's stage: the song playing, across the whole window. Huge artwork (or the music
/// video) beside the song and big round controls; Lyrics slides the synced lyrics in from the
/// side as the artwork steps back. Left alone while music plays, the controls drift away and
/// leave just the picture.
struct TheatreStageView: View {
    let size: CGSize
    let artworkNamespace: Namespace.ID
    /// The controls are put away while nothing's touched.
    let isQuiet: Bool

    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(\.openURL) private var openURL
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    var body: some View {
        Group {
            if let track = player.currentTrack {
                stage(for: track)
            } else {
                nothingPlaying
            }
        }
        .frame(width: size.width, height: size.height)
        .onChange(of: model.activation) { _, activation in
            guard let activation else { return }
            switch activation.target {
            case .control(let control): perform(control)
            case .progress: player.togglePlayPause()
            default: break
            }
        }
    }

    // MARK: Layout

    private var showsLyrics: Bool { model.showsLyrics }

    /// The artwork's side: large alone, smaller beside the lyrics.
    private var artworkSide: CGFloat {
        let fraction = showsLyrics ? Theatre.stageCompactArtworkFraction : Theatre.stageArtworkFraction
        return min(size.height * fraction, size.width * Theatre.stageArtworkMaxWidthFraction)
    }

    /// The video at its own 16:9 shape, as wide as the artwork would be tall and a bit more,
    /// never below YouTube's minimum height.
    private func coverSize(for track: Track) -> CGSize {
        guard track.showsVideo else { return CGSize(width: artworkSide, height: artworkSide) }
        let width = min(artworkSide * Layout.videoAspectRatio, size.width * Theatre.stageVideoMaxWidthFraction)
        let height = max(width / Layout.videoAspectRatio, Layout.playerMinimumSide)
        return CGSize(width: height * Layout.videoAspectRatio, height: height)
    }

    private func stage(for track: Track) -> some View {
        HStack(alignment: .center, spacing: Theatre.stageSpacing) {
            cover(for: track)
            column(for: track)
                .frame(minWidth: Theatre.stageColumnMinWidth, maxWidth: Theatre.stageColumnMaxWidth, alignment: .leading)
            if showsLyrics {
                LyricsPanel(track: track)
                    .environment(\.colorScheme, .dark)
                    .frame(maxWidth: .infinity, maxHeight: size.height * Theatre.stageLyricsHeightFraction)
                    .edgeFade(length: Theatre.lyricsFadeLength)
                    .transition(
                        isReduceMotionEnabled
                            ? .opacity
                            : .move(edge: .trailing).combined(with: .opacity)
                    )
            }
        }
        .padding(.horizontal, Theatre.edgeMargin)
        .padding(.top, Theatre.stageTopClearance)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .animation(Theatre.screenChange, value: showsLyrics)
    }

    // MARK: Cover

    /// Songs change with a push: the new artwork slides in from the side as it grows into
    /// place, and the old one leaves the other way. The video stays put between videos, as
    /// moving it would pause it.
    private func cover(for track: Track) -> some View {
        let size = coverSize(for: track)
        return ZStack {
            coverContent(for: track)
                .id(track.showsVideo ? "video" : track.id)
                .transition(trackChange)
        }
        .frame(width: size.width, height: size.height)
        .clipShape(.rect(cornerRadius: Theatre.stageCornerRadius, style: .continuous))
        .matchedGeometryEffect(id: model.launchTile ?? .screen(.stage), in: artworkNamespace)
        .shadow(color: Palette.shadow, radius: Theatre.focusShadowRadius, y: Theatre.focusShadowOffsetY)
        // Artwork eases back while paused, like Apple Music; the video stays put.
        .scaleEffect(track.showsVideo || player.isPlaying || player.status == .loading ? 1 : Layout.pausedArtworkScale)
        .animation(Theatre.screenChange, value: track.id)
        .animation(Motion.standard, value: player.status)
    }

    private var trackChange: AnyTransition {
        guard !isReduceMotionEnabled else { return .opacity }
        return .asymmetric(
            insertion: .offset(x: Theatre.trackChangeOffset)
                .combined(with: .scale(scale: Theatre.trackChangeScale))
                .combined(with: .opacity),
            removal: .offset(x: -Theatre.trackChangeOffset)
                .combined(with: .scale(scale: Theatre.trackChangeScale))
                .combined(with: .opacity)
        )
    }

    @ViewBuilder private func coverContent(for track: Track) -> some View {
        let artwork = ArtworkView(url: track.largeArtworkURL ?? track.artworkURL, cornerRadius: Radius.none)
        ZStack {
            if track.showsVideo {
                // Clicks go nowhere, so YouTube's own overlay never appears.
                YouTubePlayerView(webView: player.webView, onAttach: { player.webViewDidMove() })
                    .allowsHitTesting(false)
                    .onAppear { player.videoViewDidAppear() }
                    .onDisappear { player.videoViewDidDisappear() }
            } else {
                artwork
            }
            // Artwork stands in for the video whenever nothing is playing, and the video is
            // never covered mid-song.
            switch player.status {
            case .idle, .loading, .paused, .ended:
                ZStack {
                    if track.showsVideo { artwork }
                    if player.status == .loading {
                        ProgressView()
                            .controlSize(.large)
                            .tint(Palette.onPlayer)
                            .padding(Spacing.large)
                            .glassEffect(.regular, in: .circle)
                            .accessibilityLabel("Loading")
                    }
                }
                .transition(.opacity)
            case .buffering:
                ProgressView()
                    .controlSize(.large)
                    .tint(Palette.onPlayer)
                    .accessibilityLabel("Buffering")
            case .failed(let error):
                ZStack {
                    artwork
                    Palette.scrim
                    failure(error, for: track)
                }
                .transition(.opacity)
            case .playing:
                EmptyView()
            }
        }
    }

    private func failure(_ error: AppError, for track: Track) -> some View {
        VStack(spacing: Spacing.medium) {
            Label(error.title, systemImage: error.systemImage)
                .font(Typography.headline)
            Text(error.message)
                .font(Typography.footnote)
                .multilineTextAlignment(.center)
                .opacity(Opacity.secondaryOnMedia)
            HStack(spacing: Spacing.small) {
                if error.isRetryable {
                    Button("Try Again") { player.resume() }
                        .buttonStyle(.glassProminent)
                }
                if player.hasNext {
                    Button("Skip") { player.next() }
                        .buttonStyle(.glass)
                }
                Button("Open in \(track.source.appName)") {
                    player.pause()
                    openURL(track.externalURL)
                }
                .buttonStyle(.glass)
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .padding(Spacing.large)
    }

    // MARK: Song and controls

    private func column(for track: Track) -> some View {
        VStack(alignment: .leading, spacing: Spacing.xLarge) {
            VStack(alignment: .leading, spacing: Spacing.small) {
                Text(eyebrow(for: track))
                    .font(Typography.theatreEyebrow)
                    .textCase(.uppercase)
                    .tracking(Theatre.eyebrowTracking)
                    .foregroundStyle(Palette.brand)
                Text(track.title)
                    .font(Typography.theatreStageTitle)
                    .lineLimit(showsLyrics ? 2 : 3)
                    .minimumScaleFactor(Theatre.titleMinimumScale)
                Text(track.artist)
                    .font(Typography.theatreStageArtist)
                    .lineLimit(1)
                    .opacity(Opacity.secondaryOnMedia)
            }
            .id(track.id)
            .transition(isReduceMotionEnabled ? .opacity : .opacity.combined(with: .offset(y: Spacing.medium)))
            .animation(Theatre.heroChange, value: track.id)

            Group {
                TheatreProgressBar()
                controls
                if let next = player.upcoming.first?.track ?? player.autoplayUpcoming.first?.track {
                    nextUp(next)
                }
            }
            .opacity(isQuiet ? Opacity.hidden : Opacity.opaque)
            .offset(y: isQuiet && !isReduceMotionEnabled ? Spacing.large : 0)
            .animation(Theatre.enter, value: isQuiet)
        }
        .foregroundStyle(Palette.onPlayer)
        .shadow(color: Palette.shadow, radius: Elevation.shadowRadius)
    }

    private func eyebrow(for track: Track) -> String {
        if let album = track.albumTitle {
            return String(localized: "Now Playing · \(album)")
        }
        return String(localized: "Now Playing")
    }

    private var controls: some View {
        HStack(spacing: Theatre.stageControlSpacing) {
            TheatreControlButton(control: .previous, symbol: "backward.fill", label: "Previous", isEnabled: player.hasPrevious)
            TheatreControlButton(
                control: .playPause,
                symbol: player.isPlaying ? "pause.fill" : "play.fill",
                label: player.isPlaying ? "Pause" : "Play",
                isPrimary: true
            )
            TheatreControlButton(control: .next, symbol: "forward.fill", label: "Next", isEnabled: player.hasNext)
            TheatreControlButton(
                control: .shuffle,
                symbol: "shuffle",
                label: "Shuffle",
                isOn: player.isShuffled,
                isEnabled: player.supportsShuffleAndRepeat
            )
            TheatreControlButton(
                control: .repeatMode,
                symbol: player.repeatMode == .one ? "repeat.1" : "repeat",
                label: "Repeat",
                isOn: player.repeatMode != .off,
                isEnabled: player.supportsShuffleAndRepeat
            )
            TheatreControlButton(control: .lyrics, symbol: "quote.bubble", label: "Lyrics", isOn: showsLyrics)
        }
    }

    private func nextUp(_ track: Track) -> some View {
        HStack(spacing: Spacing.medium) {
            ArtworkView(url: track.artworkURL ?? track.largeArtworkURL, size: Theatre.nextUpArtwork, cornerRadius: Radius.small)
            VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                Text("Next Up")
                    .font(Typography.theatreEyebrow)
                    .textCase(.uppercase)
                    .opacity(Opacity.secondaryOnMedia)
                Text(track.title)
                    .font(Typography.theatreTileTitle)
                    .lineLimit(1)
                Text(track.artist)
                    .font(Typography.theatreTileSubtitle)
                    .lineLimit(1)
                    .opacity(Opacity.secondaryOnMedia)
            }
        }
        .padding(Spacing.medium)
        .padding(.trailing, Spacing.small)
        .glassEffect(.regular, in: .rect(cornerRadius: Radius.large))
        .id(track.id)
        .transition(.opacity.combined(with: .move(edge: .bottom)))
        .animation(Motion.standard, value: track.id)
    }

    private var nothingPlaying: some View {
        VStack(spacing: Spacing.large) {
            Image(systemName: "music.note.tv")
                .font(Typography.theatreTileSymbol)
            Text("Nothing Playing")
                .font(Typography.theatreStageTitle)
            TheatreKeyHint(key: "esc", label: "Pick something from Home")
        }
        .foregroundStyle(Palette.onPlayer)
    }

    private func perform(_ control: StageControl) {
        switch control {
        case .previous: if player.hasPrevious { player.previous() }
        case .playPause: player.togglePlayPause()
        case .next: if player.hasNext { player.next() }
        case .shuffle: if player.supportsShuffleAndRepeat { player.toggleShuffle() }
        case .repeatMode: if player.supportsShuffleAndRepeat { player.cycleRepeatMode() }
        case .lyrics: model.showsLyrics.toggle()
        }
    }
}

/// A thick progress bar with the times beneath. Focused, it grows and turns the app color,
/// and ← and → move through the song; clicking it jumps there.
private struct TheatreProgressBar: View {
    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player

    private var isFocused: Bool { model.focus == .progress }

    private var fraction: Double {
        guard player.duration > 0 else { return 0 }
        return min(max(player.currentTime / player.duration, 0), 1)
    }

    var body: some View {
        VStack(spacing: Spacing.small) {
            GeometryReader { proxy in
                let height = isFocused ? Theatre.focusedProgressHeight : Theatre.progressHeight
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(.white.opacity(Opacity.tint))
                    Capsule()
                        .fill(isFocused ? Palette.brand : Palette.onPlayer)
                        .frame(width: proxy.size.width * fraction)
                }
                .frame(height: height)
                .shadow(color: Palette.brand.opacity(isFocused ? Theatre.glowOpacity : 0), radius: Theatre.focusGlowRadius / 2)
                .frame(maxHeight: .infinity)
                .contentShape(.rect)
                .onTapGesture { location in
                    guard player.duration > 0, proxy.size.width > 0 else { return }
                    player.seek(to: player.duration * min(max(location.x / proxy.size.width, 0), 1))
                }
            }
            .frame(height: Theatre.focusedProgressHeight)
            HStack {
                Text(Duration.seconds(player.currentTime).formatted(.time(pattern: .minuteSecond)))
                Spacer()
                Text("-" + Duration.seconds(max(player.duration - player.currentTime, 0)).formatted(.time(pattern: .minuteSecond)))
            }
            .font(Typography.theatreTime)
            .opacity(Opacity.secondaryOnMedia)
        }
        .animation(Theatre.focusSpring, value: isFocused)
        .onContinuousHover { phase in
            if case .active = phase, model.isPointing {
                model.setFocus(.progress, byKeyboard: false)
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Song Position")
        .accessibilityValue(Duration.seconds(player.currentTime).formatted(.time(pattern: .minuteSecond)))
    }
}

#endif
