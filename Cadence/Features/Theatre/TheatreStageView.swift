#if os(macOS)
import SwiftUI

/// Theatre Mode's stage: the song playing, across the whole window. Huge artwork (or the music
/// video) beside the song's name, and below them a single slab of glass, the dock, holding
/// everything the usual Now Playing panel has: the song's position, playback, Like, the song or
/// its video, Lyrics and Up Next (which rise beside the artwork as it steps back), the song's
/// More menu and the volume. Left alone while music plays, the dock sinks away and leaves just
/// the picture.
struct TheatreStageView: View {
    let size: CGSize
    let artworkNamespace: Namespace.ID
    /// The controls are put away while nothing's touched.
    let isQuiet: Bool

    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player
    @Environment(AppRouter.self) private var router
    @Environment(YouTubeLikes.self) private var likes
    @Environment(\.openURL) private var openURL
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    var body: some View {
        Group {
            if let track = player.currentTrack {
                stage(for: track)
                    .theatreRows(focusRows(for: track), for: .section(.stage))
                    .task(id: track.id) { await likes.load(track) }
            } else {
                nothingPlaying
                    .theatreRows([], for: .section(.stage))
            }
        }
        .frame(width: size.width, height: size.height)
    }

    // MARK: Focus

    /// Up Next's rows when it's open, above the dock as it is on screen; then the progress
    /// bar, the dock's buttons and the volume. → from the end of a dock row crosses into Up
    /// Next, and ← comes back.
    private func focusRows(for track: Track) -> [TheatreFocusRow] {
        let queue = upNextItems.indices.map { TheatreFocusID.item(row: Self.upNextRow, index: $0) }
        let firstQueued = model.stagePanel == .upNext ? (upNextButtons.first.map { .action($0.id) } ?? queue.first) : nil
        var rows: [TheatreFocusRow] = []
        if case .failed(let error) = player.status {
            // The failed song's buttons, over its artwork, first.
            rows.append(TheatreFocusRow(id: "stage.failure", items: failureButtons(error, for: track).map { .action($0.id) }))
        }
        if model.stagePanel == .upNext {
            let back = TheatreFocusID.control(.upNext)
            if !upNextButtons.isEmpty {
                rows.append(TheatreFocusRow(id: "stage.upNext.buttons", items: upNextButtons.map { .action($0.id) }, leadingExit: back))
            }
            rows += queue.map { TheatreFocusRow(id: "stage.upNext.\($0)", items: [$0], leadingExit: back) }
        }
        rows += [
            TheatreFocusRow(id: "stage.progress", items: [.progress], adjusts: true, trailingExit: firstQueued),
            TheatreFocusRow(
                id: "stage.controls",
                items: dockControls(for: track).map(TheatreFocusID.control),
                trailingExit: firstQueued,
                entry: .control(.playPause)
            ),
            TheatreFocusRow(id: "stage.volume", items: [.volume], adjusts: true, trailingExit: firstQueued),
        ]
        return rows
    }

    private static let upNextRow = "upNext"

    /// The dock's buttons, left to right: the song's, playback, then More.
    private func dockControls(for track: Track) -> [StageControl] {
        songControls(for: track) + transport + [.more]
    }

    private var transport: [StageControl] { [.shuffle, .previous, .playPause, .next, .repeatMode] }

    private func songControls(for track: Track) -> [StageControl] {
        var controls: [StageControl] = []
        if likes.canLike(track) { controls.append(.like) }
        if track.hasOtherVersions { controls.append(.version) }
        controls += [.lyrics, .upNext]
        return controls
    }

    // MARK: Layout

    private var panel: StagePanel? { model.stagePanel }

    /// The artwork as tall as the room above the dock, less beside Lyrics or Up Next, and
    /// never wider than its share of the window. The video keeps its own 16:9 shape, never
    /// below YouTube's minimum height.
    private func coverSize(for track: Track, in area: CGSize) -> CGSize {
        let height = area.height * (panel != nil ? Theatre.stageCompactArtworkScale : 1)
        let side = max(min(height, area.width * Theatre.stageArtworkMaxWidthFraction), 0)
        guard track.showsVideo else { return CGSize(width: side, height: side) }
        let width = min(side * Layout.videoAspectRatio, area.width * Theatre.stageVideoMaxWidthFraction)
        let videoHeight = max(width / Layout.videoAspectRatio, Layout.playerMinimumSide)
        return CGSize(width: videoHeight * Layout.videoAspectRatio, height: videoHeight)
    }

    private func stage(for track: Track) -> some View {
        VStack(spacing: Theatre.dockGap) {
            GeometryReader { proxy in
                scene(for: track, in: proxy.size)
                    .frame(width: proxy.size.width, height: proxy.size.height)
            }
            dock(for: track)
                .frame(maxWidth: Theatre.dockMaxWidth)
                .opacity(isQuiet ? Opacity.hidden : Opacity.opaque)
                .offset(y: isQuiet && !isReduceMotionEnabled ? Theatre.dockBottomMargin : 0)
                .animation(Theatre.enter, value: isQuiet)
        }
        .padding(.horizontal, Theatre.edgeMargin)
        .padding(.top, Theatre.stageTopClearance)
        .padding(.bottom, Theatre.dockBottomMargin)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .animation(Theatre.screenChange, value: panel)
    }

    /// The picture, and beside it the song's name over what comes next, or over Lyrics or
    /// Up Next as the picture steps back for them.
    private func scene(for track: Track, in area: CGSize) -> some View {
        HStack(alignment: .center, spacing: Theatre.stageSpacing) {
            cover(for: track, size: coverSize(for: track, in: area))
            VStack(alignment: .leading, spacing: Spacing.xLarge) {
                titleBlock(for: track)
                switch panel {
                case .lyrics:
                    LyricsPanel(track: track)
                        .environment(\.colorScheme, .dark)
                        // Theatre Mode's own loading, empty and failed moments, and no system
                        // menus on the lines.
                        .environment(\.drawsTheatreLyricsStates, true)
                        .environment(\.showsLyricLineMenus, false)
                        .edgeFade(length: Theatre.lyricsFadeLength)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .transition(panelTransition)
                case .upNext:
                    upNextPanel
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .transition(panelTransition)
                case nil:
                    if let next = player.upcoming.first?.track ?? player.autoplayUpcoming.first?.track {
                        nextUp(next)
                    }
                }
            }
            .frame(
                maxWidth: panel == nil ? Theatre.stageColumnMaxWidth : .infinity,
                maxHeight: panel == nil ? nil : .infinity,
                alignment: .leading
            )
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    /// Lyrics and Up Next rise out of the dock below, where their buttons are, and sink back
    /// into it.
    private var panelTransition: AnyTransition {
        isReduceMotionEnabled ? .opacity : .theatreBud(anchor: .bottom)
    }

    // MARK: Cover

    /// Songs change with a push: the new artwork slides in from the side as it grows into
    /// place, and the old one leaves the other way. The video stays put between videos, as
    /// moving it would pause it.
    private func cover(for track: Track, size: CGSize) -> some View {
        ZStack {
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
                        TheatreSpinner()
                            .padding(Spacing.large)
                            .glassEffect(.regular, in: .circle)
                    }
                }
                .transition(.opacity)
            case .buffering:
                TheatreSpinner()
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
            TheatreButtonRow(buttons: failureButtons(error, for: track))
        }
        .foregroundStyle(Palette.onPlayer)
        .padding(Spacing.large)
    }

    /// What to do about a song that won't play: try again, skip it, or open it elsewhere.
    private func failureButtons(_ error: AppError, for track: Track) -> [TheatreButton] {
        var buttons: [TheatreButton] = []
        if error.isRetryable {
            buttons.append(TheatreButton(id: "stage.retry", title: "Try Again", systemImage: "arrow.clockwise", isProminent: true) { _ in
                player.resume()
            })
        }
        if player.hasNext {
            buttons.append(TheatreButton(id: "stage.skip", title: "Skip", systemImage: "forward.fill") { _ in
                player.next()
            })
        }
        buttons.append(TheatreButton(
            id: "stage.open",
            title: LocalizedStringKey(String(localized: "Open in \(track.source.appName)")),
            systemImage: "arrow.up.right.square"
        ) { _ in
            player.pause()
            openURL(track.externalURL)
        })
        return buttons
    }

    // MARK: The song

    private func titleBlock(for track: Track) -> some View {
        VStack(alignment: .leading, spacing: Spacing.small) {
            Text(eyebrow(for: track))
                .font(Typography.theatreEyebrow)
                .textCase(.uppercase)
                .tracking(Theatre.eyebrowTracking)
                .foregroundStyle(Palette.theatreAccent)
                .lineLimit(1)
            Text(track.title)
                .font(Typography.theatreStageTitle)
                .lineLimit(panel != nil ? 2 : 3)
                .minimumScaleFactor(Theatre.titleMinimumScale)
            Text(track.artist)
                .font(Typography.theatreStageArtist)
                .lineLimit(1)
                .opacity(Opacity.secondaryOnMedia)
        }
        .foregroundStyle(Palette.onPlayer)
        .shadow(color: Palette.shadow, radius: Elevation.shadowRadius)
        .id(track.id)
        .transition(isReduceMotionEnabled ? .opacity : .opacity.combined(with: .offset(y: Spacing.medium)))
        .animation(Theatre.heroChange, value: track.id)
    }

    private func eyebrow(for track: Track) -> String {
        if let album = track.albumTitle {
            return String(localized: "Now Playing · \(album)")
        }
        return String(localized: "Now Playing")
    }

    // MARK: Dock

    /// One slab of glass along the bottom: the song's position across the top; below it the
    /// song's own buttons, playback in the middle, and More and the volume. Its focus is a
    /// sheen on the glass, and a new song sends a ripple along the playback buttons.
    private func dock(for track: Track) -> some View {
        VStack(spacing: Theatre.dockRowSpacing) {
            TheatreProgressBar()
            HStack(spacing: Theatre.dockGroupSpacing) {
                HStack(spacing: Theatre.stageControlSpacing) {
                    songButtons(for: track)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                HStack(spacing: Theatre.stageControlSpacing) {
                    transportButtons(wave: AnyHashable(track.id))
                }
                HStack(spacing: Theatre.dockGroupSpacing) {
                    TheatreControlButton(control: .more, symbol: "ellipsis", label: "More", menu: .track(track)) {
                        model.activate(.control(.more), .more)
                    }
                    TheatreVolumeBar()
                        .frame(width: Theatre.dockVolumeWidth)
                }
                .frame(maxWidth: .infinity, alignment: .trailing)
            }
        }
        .padding(.horizontal, Theatre.dockHorizontalPadding)
        .padding(.vertical, Theatre.dockVerticalPadding)
        .theatreLensHost(TheatreDockLensKey.self, material: .sheen, pressSerial: model.activation?.serial ?? 0, isHidden: isQuiet)
        .foregroundStyle(Palette.onPlayer)
        .glassEffect(.regular, in: .rect(cornerRadius: Theatre.dockCornerRadius, style: .continuous))
    }

    @ViewBuilder private func transportButtons(wave: AnyHashable) -> some View {
        TheatreControlButton(
            control: .shuffle,
            symbol: "shuffle",
            label: "Shuffle",
            isOn: player.isShuffled,
            isEnabled: player.supportsShuffleAndRepeat,
            wave: wave,
            waveIndex: 0
        ) {
            if player.supportsShuffleAndRepeat { player.toggleShuffle() }
        }
        TheatreControlButton(
            control: .previous,
            symbol: "backward.fill",
            label: "Previous",
            isEnabled: player.hasPrevious,
            wave: wave,
            waveIndex: 1
        ) {
            if player.hasPrevious { player.previous() }
        }
        TheatreControlButton(
            control: .playPause,
            symbol: player.isPlaying ? "pause.fill" : "play.fill",
            label: player.isPlaying ? "Pause" : "Play",
            isPrimary: true,
            wave: wave,
            waveIndex: 2
        ) {
            player.togglePlayPause()
        }
        TheatreControlButton(
            control: .next,
            symbol: "forward.fill",
            label: "Next",
            isEnabled: player.hasNext,
            wave: wave,
            waveIndex: 3
        ) {
            if player.hasNext { player.next() }
        }
        TheatreControlButton(
            control: .repeatMode,
            symbol: player.repeatMode == .one ? "repeat.1" : "repeat",
            label: "Repeat",
            isOn: player.repeatMode != .off,
            isEnabled: player.supportsShuffleAndRepeat,
            wave: wave,
            waveIndex: 4
        ) {
            if player.supportsShuffleAndRepeat { player.cycleRepeatMode() }
        }
    }

    /// Like, the song or its video, Lyrics and Up Next.
    @ViewBuilder private func songButtons(for track: Track) -> some View {
        if likes.canLike(track) {
            let isLiked = likes.isLiked(track)
            TheatreControlButton(
                control: .like,
                symbol: isLiked ? "star.fill" : "star",
                label: isLiked ? "Remove Like" : "Like on YouTube",
                isOn: isLiked
            ) {
                toggleLike(track)
            }
        }
        if track.hasOtherVersions {
            TheatreControlButton(
                control: .version,
                symbol: track.isMusicVideo ? "play.rectangle.fill" : "play.rectangle",
                label: track.isMusicVideo ? "Switch to Song" : "Switch to Video",
                isOn: track.isMusicVideo,
                isEnabled: !player.isSwitchingVersion
            ) {
                switchVersion(toVideo: !track.isMusicVideo)
            }
        }
        TheatreControlButton(control: .lyrics, symbol: "quote.bubble", label: "Lyrics", isOn: panel == .lyrics) {
            toggle(.lyrics)
        }
        TheatreControlButton(control: .upNext, symbol: "list.bullet", label: "Up Next", isOn: panel == .upNext) {
            toggle(.upNext)
        }
    }

    private func toggle(_ panel: StagePanel) {
        model.stagePanel = model.stagePanel == panel ? nil : panel
    }

    private func toggleLike(_ track: Track) {
        Task {
            do {
                try await likes.toggle(track)
            } catch where !error.isCancellation {
                model.error = AppError(error)
            } catch {}
        }
    }

    private func switchVersion(toVideo wantsVideo: Bool) {
        Task {
            do {
                try await player.switchVersion(toVideo: wantsVideo)
            } catch where !error.isCancellation {
                model.error = AppError(error)
            } catch {}
        }
    }

    // MARK: Up Next

    private struct UpNextItem {
        let item: QueueItem
        let isAutoplay: Bool
    }

    private var upNextItems: [UpNextItem] {
        player.upcoming.map { UpNextItem(item: $0, isAutoplay: false) }
            + player.autoplayUpcoming.map { UpNextItem(item: $0, isAutoplay: true) }
    }

    private var upNextButtons: [TheatreButton] {
        var buttons: [TheatreButton] = []
        if player.canEditQueue && !player.upcoming.isEmpty {
            buttons.append(TheatreButton(id: "upNext.clear", title: "Clear", systemImage: "xmark") { _ in
                player.clearUpNext()
            })
        }
        if player.canEditQueue {
            buttons.append(TheatreButton(
                id: "upNext.autoplay",
                title: player.isAutoplayEnabled ? "Autoplay On" : "Autoplay Off",
                systemImage: "infinity",
                isProminent: player.isAutoplayEnabled
            ) { _ in
                player.toggleAutoplay()
            })
        }
        return buttons
    }

    /// The songs to come, then Autoplay's, as big rows: Return plays one now, ⌥Return moves
    /// it up or takes it out.
    private var upNextPanel: some View {
        let items = upNextItems
        let firstAutoplay = items.firstIndex { $0.isAutoplay }
        return VStack(alignment: .leading, spacing: Spacing.large) {
            HStack {
                Text("Up Next")
                    .font(Typography.theatreShelfTitle)
                Spacer()
                TheatreButtonRow(buttons: upNextButtons)
            }
            .padding(.leading, Theatre.rowFocusRoom)
            .padding(.trailing, Spacing.large)
            if items.isEmpty {
                Text("Nothing's queued after this song.")
                    .font(Typography.theatreTileTitle)
                    .opacity(Opacity.secondaryOnMedia)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollViewReader { proxy in
                    ScrollView(.vertical) {
                        LazyVStack(alignment: .leading, spacing: Spacing.xSmall) {
                            ForEach(Array(items.enumerated()), id: \.element.item.id) { index, entry in
                                if index == firstAutoplay {
                                    Label("Autoplay", systemImage: "infinity")
                                        .font(Typography.theatreEyebrow)
                                        .textCase(.uppercase)
                                        .opacity(Opacity.secondaryOnMedia)
                                        .padding(.top, Spacing.medium)
                                }
                                TheatreSongRow(
                                    song: TheatreSong(
                                        id: entry.item.id,
                                        track: entry.item.track,
                                        detail: entry.item.track.duration.map(TimeFormatting.string(from:)),
                                        menu: .queue(entry.item, isAutoplay: entry.isAutoplay)
                                    ) { _ in
                                        player.jump(to: entry.item.index)
                                    },
                                    focusID: .item(row: Self.upNextRow, index: index)
                                )
                                .opacity(entry.isAutoplay ? Opacity.secondaryOnMedia : Opacity.opaque)
                                .theatreTrail(isAnchor: model.focus == .item(row: Self.upNextRow, index: index))
                                .id(index)
                            }
                        }
                        // The More menu's flat sheen, bouncing from song to song.
                        .theatreLensHost(TheatreSheenLensKey.self, material: .sheen, pressSerial: model.activation?.serial ?? 0)
                        // Room for a focused row to grow into, as the scroll view clips.
                        .padding(.leading, Theatre.rowFocusRoom)
                        .padding(.trailing, Spacing.large)
                        .padding(.vertical, Spacing.small)
                    }
                    .scrollIndicators(.hidden)
                    .theatreScrollTrailSource(.vertical)
                    .edgeFade(length: Theatre.lyricsFadeLength)
                    .onChange(of: model.focus) { previous, focus in
                        guard model.focusMovedByKeyboard, case .item(Self.upNextRow, let index) = focus else { return }
                        let from: Int? = if case .item(Self.upNextRow, let index) = previous { index } else { nil }
                        withAnimation(Theatre.focusSpring) {
                            proxy.theatreReveal(index, from: from, count: items.count)
                        }
                    }
                }
            }
        }
        .foregroundStyle(Palette.onPlayer)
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
        .foregroundStyle(Palette.onPlayer)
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
}

/// The Lyrics panel's moments without lyrics, as Theatre Mode's status and buttons.
struct TheatreLyricsState: View {
    let state: LyricsPanelState

    var body: some View {
        switch state {
        case .loading:
            TheatreStatusView(status: .loading("Finding lyrics…"))
        case .failed(let error, let retry):
            VStack(spacing: Spacing.large) {
                TheatreStatusView(status: .failed(error))
                if let retry {
                    TheatreButtonRow(buttons: [
                        TheatreButton(id: "lyrics.retry", title: "Try Again", systemImage: "arrow.clockwise", isProminent: true) { _ in
                            retry()
                        },
                    ])
                }
            }
        case .unavailable(let title, let systemImage, let message):
            TheatreStatusView(status: .empty(title: title, systemImage: systemImage, message: message))
        }
    }
}

/// A thick progress bar between the times, across the top of the dock. Focused, it grows in a
/// slim pool of the dock's sheen, and ← and → move through the song; clicking it jumps there.
private struct TheatreProgressBar: View {
    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player

    private var isFocused: Bool { model.shows(.progress) }

    private var fraction: Double {
        guard player.duration > 0 else { return 0 }
        return min(max(player.currentTime / player.duration, 0), 1)
    }

    var body: some View {
        HStack(spacing: Spacing.medium) {
            Text(Duration.seconds(player.currentTime).formatted(.time(pattern: .minuteSecond)))
                .frame(width: Theatre.dockTimeWidth, alignment: .leading)
            GeometryReader { proxy in
                let height = isFocused ? Theatre.focusedProgressHeight : Theatre.progressHeight
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(.white.opacity(Opacity.tint))
                    Capsule()
                        .fill(isFocused ? Palette.theatreAccent : Palette.onPlayer)
                        .frame(width: proxy.size.width * fraction)
                }
                .frame(height: height)
                // A slim pool of glass around the bar itself, not its times.
                .theatreDockLens(.progress, shape: .control)
                .frame(maxHeight: .infinity)
                .contentShape(.rect)
                .onTapGesture { location in
                    guard player.duration > 0, proxy.size.width > 0 else { return }
                    player.seek(to: player.duration * min(max(location.x / proxy.size.width, 0), 1))
                }
            }
            .frame(height: Theatre.focusedProgressHeight)
            Text("-" + Duration.seconds(max(player.duration - player.currentTime, 0)).formatted(.time(pattern: .minuteSecond)))
                .frame(width: Theatre.dockTimeWidth, alignment: .trailing)
        }
        .font(Typography.theatreTime)
        .foregroundStyle(Palette.onPlayer.opacity(Opacity.secondaryOnMedia))
        .animation(Theatre.focusSpring, value: isFocused)
        // Return plays and pauses; clicking the bar itself jumps there.
        .theatreFocusable(.progress, lens: nil) { _ in player.togglePlayPause() }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Song Position")
        .accessibilityValue(Duration.seconds(player.currentTime).formatted(.time(pattern: .minuteSecond)))
    }
}

/// The volume, a bar like the progress bar's, between the speaker symbols. Focused, ← and →
/// turn it down and up; clicking it sets it there.
private struct TheatreVolumeBar: View {
    @Environment(TheatreModel.self) private var model
    @Environment(PlayerController.self) private var player

    private var isFocused: Bool { model.shows(.volume) }

    var body: some View {
        HStack(spacing: Spacing.medium) {
            Image(systemName: "speaker.fill")
                .onTapGesture { player.setVolume(0) }
            GeometryReader { proxy in
                let height = isFocused ? Theatre.focusedProgressHeight : Theatre.progressHeight
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(.white.opacity(Opacity.tint))
                    Capsule()
                        .fill(isFocused ? Palette.theatreAccent : Palette.onPlayer)
                        .frame(width: proxy.size.width * min(max(player.volume, 0), 1))
                }
                .frame(height: height)
                .theatreDockLens(.volume, shape: .control)
                .frame(maxHeight: .infinity)
                .contentShape(.rect)
                .onTapGesture { location in
                    guard proxy.size.width > 0 else { return }
                    player.setVolume(min(max(location.x / proxy.size.width, 0), 1))
                }
            }
            .frame(height: Theatre.focusedProgressHeight)
            Image(systemName: "speaker.wave.3.fill")
                .onTapGesture { player.setVolume(PlaybackPolicy.fullVolume) }
        }
        .font(Typography.theatreKeycap)
        .foregroundStyle(Palette.onPlayer)
        .opacity(isFocused ? Opacity.opaque : Opacity.secondaryOnMedia)
        .animation(Theatre.focusSpring, value: isFocused)
        .theatreFocusable(.volume, lens: nil) { _ in
            player.setVolume(player.volume > 0 ? 0 : PlaybackPolicy.fullVolume)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Volume")
        .accessibilityValue(Text(player.volume, format: .percent.precision(.fractionLength(0))))
        .accessibilityAdjustableAction { direction in
            let step = direction == .increment ? Theatre.volumeStep : -Theatre.volumeStep
            player.setVolume(min(max(player.volume + step, 0), 1))
        }
    }
}

#endif
