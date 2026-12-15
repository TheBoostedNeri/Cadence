#if os(macOS)
import SwiftUI

/// Theatre Mode: the whole window becomes a lean-back, console-style Cadence, without going
/// full screen. Everything the usual window does, redesigned for the couch: Home, Discover,
/// Playlists, Recently Played and Search as big tiles and lists, albums, artists and playlists
/// opening over them, and a stage for the song playing, over the artwork's colors drifting
/// behind everything. The arrows move a lens of liquid glass from one thing to the next,
/// Return plays or opens, ⇧Return shuffles, ⌥Return opens the More menu, Esc steps back, and
/// Space still plays and pauses.
/// The pointer works too: hovering moves the focus, clicking acts, a secondary click shows
/// the More menu.
struct TheatreView: View {
    @Environment(AppRouter.self) private var router
    @Environment(PlayerController.self) private var player
    @Environment(LibraryStore.self) private var library
    @Environment(ServiceHub.self) private var hub
    @Environment(YouTubeLikes.self) private var likes
    @State private var model = TheatreModel()
    @State private var menus: TheatreMenuContext?

    var body: some View {
        ZStack {
            Palette.playerBackground
            if let menus {
                TheatreRoot(model: model)
                    .environment(menus)
            }
        }
        .onAppear {
            menus = TheatreMenuContext(player: player, router: router, library: library, hub: hub, likes: likes, model: model)
        }
    }
}

/// Where Theatre Mode's keyboard focus is: on Theatre Mode itself, which handles the arrows,
/// or in Search's field.
enum TheatreKeyFocus: Hashable {
    case root
    case searchField
    /// The menu pane's field, for a playlist's name.
    case menuField
}

private struct TheatreRoot: View {
    @Bindable var model: TheatreModel

    @Environment(AppRouter.self) private var router
    @Environment(PlayerController.self) private var player
    @Environment(TheatreMenuContext.self) private var menus
    @Environment(HomeFeed.self) private var feed
    @Environment(DownloadStore.self) private var downloads
    @Environment(\.openURL) private var openURL
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    @FocusState private var keyFocus: TheatreKeyFocus?
    @Namespace private var artworkNamespace
    /// The glass pane crossing the window as pages change, and how deep the pages were.
    @State private var sweep = TheatreSweepRun()
    @State private var pathDepth = 0

    private var screen: TheatreScreen { router.theatreScreen }

    /// The page on screen: the stage, the page opened last, or the section itself.
    private var activeKey: TheatrePageKey {
        if screen == .stage { return .section(.stage) }
        return router.theatrePath.last.map(TheatrePageKey.page) ?? .section(screen)
    }

    /// The stage puts its controls, the top bar and the pointer away while music plays untouched.
    private var isQuiet: Bool { model.isIdle && screen == .stage && player.isPlaying && model.menu == nil }

    var body: some View {
        GeometryReader { proxy in
            let size = proxy.size
            ZStack(alignment: .top) {
                backdrop
                    .cascade(step: 0)
                pageContent(size: size)
                    // The focus lens flows behind the page's tiles, rows and buttons.
                    .theatreLensHost(
                        TheatrePageLensKey.self,
                        material: .glass,
                        pressSerial: model.activation?.serial ?? 0,
                        isHidden: isQuiet || !model.hasArrived,
                        fadesUnderTopBar: true
                    ) { frame in
                        model.lensFrame = frame
                    }
                if !isReduceMotionEnabled {
                    TheatreGlassSweep(run: sweep, size: size)
                }
                TheatreTopDim()
                    .frame(height: Theatre.topBlurHeight)
                    .opacity(isQuiet ? Opacity.hidden : Opacity.opaque)
                    .animation(Theatre.enter, value: isQuiet)
                TheatreTopBar(isQuiet: isQuiet)
                    .opacity(model.hasArrived && !isQuiet ? Opacity.opaque : Opacity.hidden)
                    .offset(y: model.hasArrived || isReduceMotionEnabled ? 0 : Theatre.topBarDrop)
                    .animation(Theatre.enter, value: model.hasArrived)
                    .animation(Theatre.enter, value: isQuiet)
                if model.menu != nil {
                    Palette.scrim
                        .contentShape(.rect)
                        .onTapGesture { model.dismissMenu() }
                        .transition(.opacity)
                        .zIndex(2)
                }
                if let menu = model.menu {
                    TheatreMenuOverlay(menu: menu, maxHeight: size.height * Theatre.menuHeightFraction, keyFocus: $keyFocus)
                        .frame(width: size.width, height: size.height)
                        .transition(menuTransition(in: size))
                        .zIndex(3)
                }
            }
            .frame(width: size.width, height: size.height)
            .coordinateSpace(.named(TheatreSpace.root))
            .modifier(TheatreSecondaryClicks())
            .animation(isReduceMotionEnabled ? Motion.standard : Theatre.Glass.budSpring, value: model.menu != nil)
        }
        .ignoresSafeArea()
        .environment(model)
        .environment(\.colorScheme, .dark)
        .background(TheatreWindowChrome(showsButtons: !isQuiet))
        .toolbar(removing: .title)
        // Only the bar's background goes: hiding the toolbar itself takes the title bar, and
        // the window buttons with it.
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .focusable()
        .focusEffectDisabled()
        .focused($keyFocus, equals: .root)
        .onKeyPress(keys: [.upArrow, .downArrow, .leftArrow, .rightArrow], phases: [.down, .repeat]) { press in
            guard press.modifiers.isDisjoint(with: [.command, .option, .control]), let move = TheatreMove(press.key) else {
                return .ignored
            }
            model.keyPressed()
            if model.menu != nil {
                model.moveInMenu(move)
            } else if let adjustment = model.move(move) {
                adjust(adjustment)
            }
            return .handled
        }
        .onKeyPress(.return, phases: .down) { press in
            model.keyPressed()
            if model.menu != nil {
                model.chooseMenuItem()
            } else if press.modifiers.contains(.option) {
                model.activate(.more)
            } else {
                model.activate(press.modifiers.contains(.shift) ? .alternate : .primary)
            }
            return .handled
        }
        .onKeyPress(.escape) {
            model.keyPressed()
            goBack()
            return .handled
        }
        .onKeyPress(phases: .down) { _ in
            // Any other key wakes the stage, then goes on to the menus (Space plays and pauses).
            model.keyPressed()
            return .ignored
        }
        .onContinuousHover(coordinateSpace: .global) { phase in
            switch phase {
            case .active(let location): model.pointerMoved(to: location)
            case .ended: model.pointerLeft()
            }
        }
        .onChange(of: model.activation) { _, activation in
            switch activation?.target {
            case .screen(let target): show(target)
            case .settings: router.showTheatreSettings()
            case .back: router.theatreGoBack()
            default: break
            }
        }
        .onChange(of: activeKey, initial: true) { previous, key in
            model.show(key, section: screen)
            model.noteActivity()
            sendSweep(from: previous, to: key)
        }
        .onChange(of: feed.refreshError, initial: true) { _, error in
            // Shelf problems from any section show in Theatre Mode's own alert, and are cleared
            // so the usual window doesn't show them again later.
            guard let error else { return }
            model.error = error
            feed.refreshError = nil
        }
        .onChange(of: isQuiet) { _, isQuiet in
            if isQuiet { NSCursor.setHiddenUntilMouseMoves(true) }
        }
        // Handed the model, as this view sits outside where it's put in the environment.
        .theatreOnFocusChange(of: model) { _, focus in
            // Search's field takes the typing while the focus rests on it.
            if focus == .action(TheatreActionID.searchField) {
                keyFocus = .searchField
            } else if keyFocus == .searchField {
                keyFocus = .root
            }
        }
        .onChange(of: model.menu != nil) { _, isShowing in
            if isShowing { keyFocus = model.menu?.field != nil ? .menuField : .root }
        }
        .onChange(of: keyFocus) { _, focus in
            switch focus {
            case nil:
                // Clicking a tile or a control mustn't leave the arrows with nothing to move.
                keyFocus = .root
            case .searchField:
                if model.focus != .action(TheatreActionID.searchField) {
                    model.setFocus(.action(TheatreActionID.searchField), byKeyboard: false)
                }
            case .root, .menuField:
                break
            }
        }
        // Theatre Mode does its own asking, in the menu's pane: problems, and the playlists to
        // add songs to, never the system's alerts and sheets.
        .onChange(of: model.error, initial: true) { _, error in
            guard let error else { return }
            model.error = nil
            model.present(menus.notice(error))
        }
        .onChange(of: downloads.failure, initial: true) { _, failure in
            guard let failure else { return }
            downloads.failure = nil
            model.error = failure
        }
        .onChange(of: router.pendingPlaylistAddition?.id, initial: true) { _, _ in
            guard let addition = router.pendingPlaylistAddition else { return }
            router.pendingPlaylistAddition = nil
            menus.offerPlaylists(for: addition.tracks)
        }
        .task(id: model.activity) {
            try? await Task.sleep(for: Theatre.idleDelay)
            guard !Task.isCancelled else { return }
            model.becameIdle()
        }
        .onAppear {
            menus.openURL = openURL
            keyFocus = .root
            model.hasArrived = true
        }
    }

    // MARK: Backdrop

    private var backdropURL: URL? {
        if screen == .stage {
            return player.currentTrack.flatMap { $0.largeArtworkURL ?? $0.artworkURL }
        }
        return model.ambientURL
    }

    /// The artwork's colors, drifting behind everything, crossfading as the focus or the song
    /// changes. A soft vignette keeps the white type readable over bright artwork.
    private var backdrop: some View {
        ZStack {
            Palette.playerBackground
            if let url = backdropURL {
                LivingArtworkBackdrop(url: url, isMoving: player.isPlaying)
                    .id(url)
                    .transition(.opacity)
            }
            Palette.backdropDim
            LinearGradient(
                colors: [.black.opacity(Opacity.scrim), .clear],
                startPoint: .leading,
                endPoint: .center
            )
            LinearGradient(
                colors: [.clear, .black.opacity(Opacity.scrim)],
                startPoint: .center,
                endPoint: .bottom
            )
        }
        .animation(Theatre.backdropCrossfade, value: backdropURL)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }

    // MARK: Pages

    /// Pages trade places in depth: the one leaving sinks back and blurs as the next rises from
    /// behind it. The artwork of a tile that started a song grows into the stage's.
    private func pageContent(size: CGSize) -> some View {
        let key = activeKey
        return ZStack {
            page(for: key, size: size)
                .id(key)
                .transition(key == .section(.stage) ? stageTransition : pageTransition)
        }
        .animation(Theatre.screenChange, value: key)
    }

    @ViewBuilder private func page(for key: TheatrePageKey, size: CGSize) -> some View {
        switch key {
        case .section(.home):
            TheatreHomeView(size: size, artworkNamespace: artworkNamespace)
        case .section(.discover):
            TheatreDiscoverView(size: size, artworkNamespace: artworkNamespace)
        case .section(.playlists):
            TheatrePlaylistsView(size: size, artworkNamespace: artworkNamespace)
        case .section(.recents):
            TheatreRecentsView(size: size)
        case .section(.search):
            TheatreSearchView(size: size, keyFocus: $keyFocus)
        case .section(.stage):
            TheatreStageView(size: size, artworkNamespace: artworkNamespace, isQuiet: isQuiet)
        case .page(.playlist(let playlist)):
            TheatrePlaylistPage(playlist: playlist, size: size)
        case .page(.genre(let genre)):
            TheatreGenrePage(genre: genre, size: size)
        case .page(.chart):
            TheatreChartPage(size: size)
        case .page(.recentlyAdded):
            TheatreRecentlyAddedPage(size: size)
        case .page(.settings):
            TheatreSettingsPage(size: size)
        case .page(.artistSongs(let artist, let track)):
            TheatreArtistSongsPage(artist: artist, openedFrom: track, size: size)
        case .page(.catalog(.album(let track))):
            TheatreAlbumPage(track: track, size: size)
        case .page(.catalog(.catalogAlbum(let id, let track))):
            TheatreAlbumPage(track: track, albumID: id, size: size)
        case .page(.catalog(.artist(let track))):
            TheatreArtistPage(track: track, size: size, artworkNamespace: artworkNamespace)
        }
    }

    private var pageTransition: AnyTransition {
        isReduceMotionEnabled ? .opacity : .modifier(
            active: TheatrePageDepth(phase: .insertion),
            identity: TheatrePageDepth(phase: .identity)
        )
    }

    /// The menu grows out of the item it's for, where the lens was resting.
    private func menuTransition(in size: CGSize) -> AnyTransition {
        isReduceMotionEnabled ? .opacity : .theatreBud(from: model.menuOrigin, paneWidth: Theatre.menuWidth, in: size)
    }

    /// Sends the glass pane across for a page change: forward for a page opening or a later
    /// section, back for the other way. The stage has its own entrance.
    private func sendSweep(from previous: TheatrePageKey, to key: TheatrePageKey) {
        defer { pathDepth = router.theatrePath.count }
        guard previous != key, previous != .section(.stage), key != .section(.stage) else { return }
        let isForward: Bool
        if case .section(let from) = previous, case .section(let to) = key {
            let order = TheatreScreen.allCases
            isForward = (order.firstIndex(of: to) ?? 0) > (order.firstIndex(of: from) ?? 0)
        } else {
            isForward = router.theatrePath.count > pathDepth
        }
        sweep = TheatreSweepRun(serial: sweep.serial + 1, isForward: isForward)
    }

    private var stageTransition: AnyTransition {
        isReduceMotionEnabled ? .opacity : .opacity.combined(with: .scale(scale: Theatre.arriveScale))
    }

    // MARK: Acting

    /// ← and → on the progress bar move through the song; on the volume they turn it.
    private func adjust(_ adjustment: TheatreAdjustment) {
        switch adjustment.target {
        case .progress:
            let step = adjustment.isForward ? Theatre.seekStep : -Theatre.seekStep
            player.seek(to: min(max(player.currentTime + step, 0), max(player.duration, 0)))
        case .volume:
            let step = adjustment.isForward ? Theatre.volumeStep : -Theatre.volumeStep
            player.setVolume(min(max(player.volume + step, 0), PlaybackPolicy.fullVolume))
        default:
            break
        }
    }

    /// Picking the section on screen again goes back to its top, as a tab does. The stage has
    /// no top: the pages under it are where Esc returns to, so they stay.
    private func show(_ target: TheatreScreen) {
        if target == screen {
            if target != .stage { router.theatrePath = [] }
        } else {
            router.theatreScreen = target
        }
    }

    /// Esc: closes the More menu, then steps back a page at a time, then Home, then out.
    private func goBack() {
        if model.menu != nil {
            model.dismissMenu()
        } else {
            router.theatreGoBack()
        }
    }
}

/// A page sinking back as it leaves, or rising from behind as it arrives.
private struct TheatrePageDepth: ViewModifier {
    enum Phase {
        case insertion
        case identity
    }

    let phase: Phase

    func body(content: Content) -> some View {
        content
            .scaleEffect(phase == .identity ? 1 : Theatre.pageDepthScale)
            .blur(radius: phase == .identity ? 0 : Theatre.pageDepthBlur)
            .opacity(phase == .identity ? Opacity.opaque : Opacity.hidden)
    }
}

/// Theatre Mode's top bar: Back and the wordmark, its sections and Now Playing, then the song
/// playing, the time and Settings. A section shows its name once it's picked, and just its
/// symbol otherwise, even while focused.
private struct TheatreTopBar: View {
    let isQuiet: Bool

    @Environment(AppRouter.self) private var router
    @Environment(PlayerController.self) private var player
    @Environment(TheatreModel.self) private var model

    private var screen: TheatreScreen { router.theatreScreen }

    /// The section tab showing the focus, read from the tabs' own flags so a focus move
    /// elsewhere doesn't redraw the bar.
    private var focusedTab: TheatreScreen? {
        TheatreScreen.allCases.first { model.shows(.screen($0)) }
    }

    var body: some View {
        TheatreTopBarLayout(spacing: Spacing.large) {
            HStack(spacing: Spacing.large) {
                backButton
                Text("Cadence")
                    .font(Typography.theatreWordmark)
                    .foregroundStyle(Palette.onPlayer)
            }
            .fixedSize()
            sectionPicker
                .fixedSize()
            trailingItems
        }
        .animation(Motion.standard, value: screen)
        // A focused tab widens the bar's glass, and the bar settles around it, all on the
        // tab's own spring rather than snapping while the tab grows.
        .animation(Theatre.focusSpring, value: focusedTab)
        // The picked section and the focus are drops of one liquid flowing along the bar, from
        // section to section and over to Settings, in front of the glass so it can't blur them.
        .theatreTopBarDroplets(pressSerial: model.activation?.serial ?? 0)
        .padding(.horizontal, Theatre.edgeMargin)
        .padding(.top, Theatre.topBarInset)
        .background(alignment: .top) {
            // The bar's empty space drags the window, as its title bar did.
            Color.clear
                .frame(height: Theatre.stageTopClearance)
                .contentShape(.rect)
                .gesture(WindowDragGesture())
        }
    }

    /// The song playing, the time and Settings. In a narrow window the song's title
    /// shortens to fit beside the sections; everything else keeps its size.
    private var trailingItems: some View {
        HStack(spacing: Spacing.large) {
            // Only the chip's glass is in a container, for it to condense; Settings and Back
            // stay apart, never melting into it or each other.
            GlassEffectContainer(spacing: Theatre.Glass.mergeSpacing) {
                if screen != .stage, let track = player.currentTrack {
                    // Its glass condenses as a song starts, and evaporates on the stage.
                    nowPlayingChip(track)
                        .glassEffectTransition(.materialize)
                        .transition(.scale(scale: Theatre.Glass.condenseScale, anchor: .trailing).combined(with: .opacity))
                }
            }
            TimelineView(.everyMinute) { context in
                Text(context.date, format: .dateTime.hour().minute())
                    .font(Typography.theatreTopBar)
                    .monospacedDigit()
                    .foregroundStyle(Palette.onPlayer)
            }
            .fixedSize()
            settingsButton
                .fixedSize()
        }
    }

    private var sectionPicker: some View {
        HStack(spacing: Theatre.topBarItemSpacing) {
            ForEach(TheatreScreen.allCases, id: \.self) { screen in
                pill(screen)
            }
        }
        .padding(Theatre.topBarItemSpacing)
        .glassEffect(.regular, in: .capsule)
    }

    private func pill(_ screen: TheatreScreen) -> some View {
        let isSelected = self.screen == screen
        let isFocused = model.shows(.screen(screen))
        return HStack(spacing: Spacing.small) {
            Image(systemName: screen.theatreSymbol)
            if isSelected {
                Text(screen.theatreTitle)
                    .lineLimit(1)
                    .transition(.opacity.combined(with: .scale(scale: Theatre.trackChangeScale, anchor: .leading)))
            }
        }
        .font(Typography.theatreTopBar)
        .foregroundStyle(Palette.onPlayer)
        .padding(.horizontal, Spacing.large)
        .frame(minHeight: Theatre.topBarPillHeight)
        // The picked section's fill is one drop of the bar's liquid, the focus another.
        // While Settings is open, the picked drop sits on the gear instead.
        .theatreTopBarLens(.screen(screen), shape: .pill, isSelected: isSelected && !router.isTheatreSettingsShowing)
        .modifier(TheatreRoomyGrowth(isFocused: isFocused))
        .animation(Theatre.focusSpring, value: isFocused)
        .animation(Theatre.focusSpring, value: isSelected)
        .contentShape(.capsule)
        .onHover { isInside in
            if isInside { model.pointerEntered(.screen(screen)) } else { model.pointerExited(.screen(screen)) }
        }
        .onTapGesture { model.activate(.screen(screen)) }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(screen.theatreTitle))
        .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
    }

    /// Settings, on glass of its own as tall as the section picker and apart from it: a pill
    /// like the sections', the bar's focus drop flowing over it, and while Settings is open the
    /// picked drop moves onto the gear and its name shows, as a tab's does.
    private var settingsButton: some View {
        barPill(
            .settings,
            symbol: "gearshape.fill",
            title: "Settings",
            isSelected: router.isTheatreSettingsShowing,
            growsInPlace: false
        )
        .padding(Theatre.topBarItemSpacing)
        .glassEffect(.regular, in: .capsule)
        .modifier(TheatreGlassGrowth(isFocused: model.shows(.settings)))
    }

    /// Back, at the bar's start, built like Settings: it steps back as Esc does, or leaves
    /// Theatre Mode from Home.
    private var backButton: some View {
        let isExit = screen == .home && router.theatrePath.isEmpty
        return barPill(
            .back,
            symbol: isExit ? "xmark" : "chevron.backward",
            title: isExit ? "Exit Theatre Mode" : "Back",
            isSelected: false,
            growsInPlace: false
        )
        .padding(Theatre.topBarItemSpacing)
        .glassEffect(.regular, in: .capsule)
        .modifier(TheatreGlassGrowth(isFocused: model.shows(.back)))
    }

    /// A button as tall as a section's pill, for Settings or Back: round around its symbol, and
    /// a pill once it's picked and shows its name too.
    /// `growsInPlace` grows a focused pill inside the glass it shares with others; a button with
    /// glass of its own grows the glass too, with `TheatreGlassGrowth`, so it never spills out.
    private func barPill(_ id: TheatreFocusID, symbol: String, title: LocalizedStringKey, isSelected: Bool, growsInPlace: Bool = true) -> some View {
        let isFocused = model.shows(id) && growsInPlace
        return HStack(spacing: Spacing.small) {
            Image(systemName: symbol)
                .contentTransition(.symbolEffect(.replace))
            if isSelected {
                Text(title)
                    .lineLimit(1)
                    .transition(.opacity.combined(with: .scale(scale: Theatre.trackChangeScale, anchor: .leading)))
            }
        }
        .font(Typography.theatreTopBar)
        .foregroundStyle(Palette.onPlayer)
        .padding(.horizontal, isSelected ? Spacing.large : 0)
        .frame(minWidth: Theatre.topBarPillHeight, minHeight: Theatre.topBarPillHeight)
        .theatreTopBarLens(id, shape: .pill, isSelected: isSelected)
        .modifier(TheatreRoomyGrowth(isFocused: isFocused))
        .animation(Theatre.focusSpring, value: isFocused)
        .animation(Theatre.focusSpring, value: isSelected)
        .contentShape(.capsule)
        .onHover { isInside in
            if isInside { model.pointerEntered(id) } else { model.pointerExited(id) }
        }
        .onTapGesture { model.activate(id) }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(title))
        .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
    }

    /// The song playing, on glass as tall as Settings and Back: its round artwork and title,
    /// which show Now Playing, then Play or Pause and Next.
    private func nowPlayingChip(_ track: Track) -> some View {
        HStack(spacing: Spacing.small) {
            HStack(spacing: Spacing.small) {
                ArtworkView(
                    url: track.artworkURL ?? track.largeArtworkURL,
                    size: Theatre.topBarPillHeight,
                    cornerRadius: Theatre.topBarPillHeight / 2
                )
                Text(track.title)
                    .font(Typography.theatreTileSubtitle)
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .frame(maxWidth: Theatre.chipTitleMaxWidth, alignment: .leading)
                    .layoutPriority(-1)
            }
            .contentShape(.rect)
            .onTapGesture { model.activate(.screen(.stage)) }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.isButton)
            .accessibilityHint("Shows the song playing")
            TheatreChipControl(
                symbol: player.isPlaying ? "pause.fill" : "play.fill",
                label: player.isPlaying ? "Pause" : "Play"
            ) {
                player.togglePlayPause()
            }
            TheatreChipControl(symbol: "forward.fill", label: "Next", isEnabled: player.hasNext) {
                if player.hasNext { player.next() }
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .frame(minHeight: Theatre.topBarPillHeight)
        .padding(Theatre.topBarItemSpacing)
        .glassEffect(.regular, in: .capsule)
        .accessibilityElement(children: .contain)
    }
}

/// A playback button in the top bar's Now Playing chip: a symbol in a circle as tall as the
/// bar's pills, holding the menu's sheen under the pointer and dipping as it's pressed.
/// A top bar pill growing as it takes the focus inside the glass it shares, and making room
/// for it across, so the bar's glass widens with it rather than the pill spilling past its edge.
private struct TheatreRoomyGrowth: ViewModifier {
    let isFocused: Bool
    @State private var width: CGFloat = 0

    func body(content: Content) -> some View {
        content
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .padding(.horizontal, isFocused ? width * (Theatre.focusedControlScale - 1) / 2 : 0)
    }
}

/// A top bar button with glass of its own growing as it takes the focus, glass and all.
private struct TheatreGlassGrowth: ViewModifier {
    let isFocused: Bool

    func body(content: Content) -> some View {
        content
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .animation(Theatre.focusSpring, value: isFocused)
    }
}

private struct TheatreChipControl: View {
    let symbol: String
    let label: LocalizedStringKey
    var isEnabled = true
    let action: () -> Void

    @State private var isHovered = false
    @State private var presses = 0
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    var body: some View {
        Image(systemName: symbol)
            .font(Typography.theatreTopBar)
            .contentTransition(.symbolEffect(.replace))
            .frame(width: Theatre.topBarPillHeight, height: Theatre.topBarPillHeight)
            .background {
                Circle()
                    .fill(.white.opacity(Theatre.Glass.sheenOpacity))
                    .opacity(isHovered && isEnabled ? Opacity.opaque : Opacity.hidden)
            }
            .keyframeAnimator(initialValue: CGFloat(1), trigger: isReduceMotionEnabled ? 0 : presses) { view, scale in
                view.scaleEffect(scale)
            } keyframes: { _ in
                CubicKeyframe(Theatre.Glass.pressDip, duration: Theatre.Glass.pressDipDuration)
                SpringKeyframe(1, duration: Theatre.Glass.pressSettle, spring: .bouncy)
            }
            .theatreRipple(trigger: presses, in: Circle())
            .opacity(isEnabled ? Opacity.opaque : Opacity.inactive)
            .animation(Theatre.focusSpring, value: isHovered)
            .contentShape(.circle)
            .onHover { isHovered = $0 }
            .onTapGesture {
                presses += 1
                action()
            }
            .accessibilityElement()
            .accessibilityLabel(label)
            .accessibilityAddTraits(.isButton)
    }
}

/// The top bar's three parts: the leading one at the start, the trailing one at the end, and
/// the middle one centered in the window, or as near the center as it fits between them. The
/// trailing part gets the room the others leave, so it can choose what to show in it.
private struct TheatreTopBarLayout: SwiftUI.Layout {
    let spacing: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let sizes = measure(width: proposal.width, subviews: subviews)
        let height = sizes.map(\.height).max() ?? 0
        let width = proposal.width ?? sizes.map(\.width).reduce(spacing * 2, +)
        return CGSize(width: width, height: height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        guard subviews.count == 3 else { return }
        let sizes = measure(width: bounds.width, subviews: subviews)
        let (leading, middle, trailing) = (sizes[0], sizes[1], sizes[2])
        subviews[0].place(at: CGPoint(x: bounds.minX, y: bounds.midY), anchor: .leading, proposal: ProposedViewSize(leading))
        subviews[2].place(at: CGPoint(x: bounds.maxX, y: bounds.midY), anchor: .trailing, proposal: ProposedViewSize(trailing))
        let lowest = bounds.minX + leading.width + spacing
        let highest = bounds.maxX - trailing.width - spacing - middle.width
        let centered = bounds.midX - middle.width / 2
        let x = highest >= lowest ? min(max(centered, lowest), highest) : lowest
        subviews[1].place(at: CGPoint(x: x, y: bounds.midY), anchor: .leading, proposal: ProposedViewSize(middle))
    }

    private func measure(width: CGFloat?, subviews: Subviews) -> [CGSize] {
        guard subviews.count == 3 else { return subviews.map { $0.sizeThatFits(.unspecified) } }
        let leading = subviews[0].sizeThatFits(.unspecified)
        let middle = subviews[1].sizeThatFits(.unspecified)
        guard let width else {
            return [leading, middle, subviews[2].sizeThatFits(.unspecified)]
        }
        let room = max(width - leading.width - middle.width - spacing * 2, 0)
        let trailing = subviews[2].sizeThatFits(ProposedViewSize(width: room, height: nil))
        return [leading, middle, trailing]
    }
}

extension TheatreScreen {
    var theatreTitle: LocalizedStringKey {
        switch self {
        case .home: "Home"
        case .discover: "Discover"
        case .playlists: "Playlists"
        case .recents: "Recently Played"
        case .search: "Search"
        case .stage: "Now Playing"
        }
    }

    var theatreSymbol: String {
        switch self {
        case .home: "house.fill"
        case .discover: "square.grid.2x2.fill"
        case .playlists: "music.note.list"
        case .recents: "clock.fill"
        case .search: "magnifyingglass"
        case .stage: "play.circle.fill"
        }
    }
}

/// The app's usual window stepping back as Theatre Mode arrives, and coming forward as it leaves.
struct TheatreRecede: Transition {
    func body(content: Content, phase: TransitionPhase) -> some View {
        content
            .scaleEffect(phase.isIdentity ? 1 : Theatre.recedeScale)
            .blur(radius: phase.isIdentity ? 0 : Theatre.recedeBlur)
            .opacity(phase.isIdentity ? Opacity.opaque : Opacity.hidden)
    }
}

/// Theatre Mode settling into the window from just in front of it, and lifting away as it leaves.
struct TheatreArrival: Transition {
    func body(content: Content, phase: TransitionPhase) -> some View {
        content
            .scaleEffect(phase.isIdentity ? 1 : Theatre.arriveScale)
            .opacity(phase.isIdentity ? Opacity.opaque : Opacity.hidden)
    }
}
#endif
