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
    /// Each page's runs of items flying in and out.
    @State private var turn = TheatrePageTurn()
    /// Holds the focus lens back while a page changes, until the new page's items are in.
    @State private var isTurning = false
    /// The page on screen before the one now, and how deep the path was then, for which way
    /// the items fly.
    @State private var shownKey: TheatrePageKey = .section(.home)
    @State private var pathDepth = 0
    /// The artwork the backdrop shows: the one it should, once its image has loaded, so the
    /// crossfade never passes through an empty, dark backdrop while it loads.
    @State private var shownBackdropURL: URL?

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
                        isHidden: isQuiet || !model.hasArrived || isTurning,
                        fadesUnderTopBar: true
                    ) { frame in
                        model.lensFrame = frame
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
            shownKey = key
            pathDepth = router.theatrePath.count
            holdLens(for: key)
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
            if let url = shownBackdropURL {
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
        .animation(Theatre.backdropCrossfade, value: shownBackdropURL)
        .task(id: backdropURL) {
            // With nothing to show for a moment, as Home's feature changes, it keeps what it
            // shows rather than going dark.
            guard let url = backdropURL else { return }
            // Fetched into the shared cache the artwork loads from; on failure it crossfades
            // anyway, to the placeholder, as before.
            if shownBackdropURL != nil {
                _ = try? await URLSession.shared.data(from: url)
            }
            guard !Task.isCancelled else { return }
            withAnimation(Theatre.backdropCrossfade) { shownBackdropURL = url }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }

    // MARK: Pages

    /// Pages change as on Windows Phone, item by item: the page leaving's items fly off one
    /// after the other, then the next page's fly in. The artwork of a tile that started a song
    /// grows into the stage's.
    private func pageContent(size: CGSize) -> some View {
        let key = activeKey
        // The runs are set up as the change is drawn, as that's when the page leaving reads
        // its own; each page has its own, so a quick second change can't swap them under it.
        if key != shownKey, turn.key != key {
            turn.begin(from: shownKey, to: key, isForward: isForward(from: shownKey, to: key))
        }
        return ZStack {
            page(for: key, size: size)
                .id(key)
                .transition(key == .section(.stage) ? stageTransition : pageTransition(for: key))
                .environment(\.theatreFeatherArrival, turn.arrivals[key])
        }
        .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { frame in
            turn.pageFrame = frame
        }
        .animation(Theatre.screenChange, value: key)
    }

    @ViewBuilder private func page(for key: TheatrePageKey, size: CGSize) -> some View {
        switch key {
        case .section(.home):
            TheatreHomeView(size: size)
        case .section(.discover):
            TheatreDiscoverView(size: size)
        case .section(.playlists):
            TheatrePlaylistsView(size: size)
        case .section(.recents):
            TheatreRecentsView(size: size)
        case .section(.search):
            TheatreSearchView(size: size, keyFocus: $keyFocus)
        case .section(.stage):
            TheatreStageView(size: size, isQuiet: isQuiet)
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
            TheatreArtistPage(track: track, size: size)
        }
    }

    /// Around the items flying in and out, a page just fades: in once the page before it has
    /// gone, and out at the end of its items' leaving, which it waits for.
    private func pageTransition(for key: TheatrePageKey) -> AnyTransition {
        isReduceMotionEnabled ? .opacity : .asymmetric(
            // As soon as its items start arriving.
            insertion: .opacity.animation(.easeOut(duration: Theatre.featherOutTotal / 2).delay(turn.arrivalDelay)),
            removal: .modifier(
                active: TheatrePageLeave(turn: turn, key: key, isLeaving: true),
                identity: TheatrePageLeave(turn: turn, key: key, isLeaving: false)
            )
            .animation(.linear(duration: Theatre.featherOutTotal))
        )
    }

    /// Keeps the focus lens away while a page's items fly, so it doesn't rest on a spot
    /// whose item hasn't arrived; it flows back in once they're in.
    private func holdLens(for key: TheatrePageKey) {
        guard !isReduceMotionEnabled, turn.arrivals[key] != nil else { return }
        isTurning = true
        let hold = turn.arrivalDelay + Theatre.featherLensHold
        Task { @MainActor in
            try? await Task.sleep(for: .seconds(hold))
            if activeKey == key { isTurning = false }
        }
    }

    /// The menu grows out of the item it's for, where the lens was resting.
    private func menuTransition(in size: CGSize) -> AnyTransition {
        isReduceMotionEnabled ? .opacity : .theatreBud(from: model.menuOrigin, paneWidth: Theatre.menuWidth, in: size)
    }

    /// Forward for a page opening or a later section, back for the other way.
    private func isForward(from previous: TheatrePageKey, to key: TheatrePageKey) -> Bool {
        if case .section(let from) = previous, case .section(let to) = key {
            let order = TheatreScreen.allCases
            return (order.firstIndex(of: to) ?? 0) > (order.firstIndex(of: from) ?? 0)
        }
        return router.theatrePath.count >= pathDepth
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

/// The latest page change's runs, in a box the pages' transitions share, so the page leaving
/// leaves in the run of the change that sends it off.
@MainActor
final class TheatrePageTurn {
    /// The page the latest runs were set up for.
    private(set) var key: TheatrePageKey?
    /// Each page's run of items flying in, and of flying off as it leaves.
    private(set) var arrivals: [TheatrePageKey: TheatreFeatherRun] = [:]
    private(set) var leavings: [TheatrePageKey: TheatreFeatherRun] = [:]
    /// How long the latest page waits for the one before it to go.
    private(set) var arrivalDelay: Double = 0
    /// Where the pages are, in the window's space: their hinge, and what's in view.
    var pageFrame: CGRect?

    func begin(from previous: TheatrePageKey, to key: TheatrePageKey, isForward: Bool) {
        // Only runs still going are kept.
        let stale = Date.now.addingTimeInterval(-Theatre.featherRunLifetime)
        arrivals = arrivals.filter { $0.value.start > stale }
        leavings = leavings.filter { $0.value.start > stale }
        // The stage leaves on its own, at once, and arrives with its own entrance; any other
        // page's items fly off first, then the next one's fly in.
        let isFromStage = previous == .section(.stage)
        arrivalDelay = isFromStage ? 0 : Theatre.featherOutTotal
        leavings[previous] = isFromStage ? nil : TheatreFeatherRun(.leaving, isForward: isForward, bounds: pageFrame)
        arrivals[key] = key == .section(.stage) ? nil : TheatreFeatherRun(
            .arriving,
            isForward: isForward,
            after: arrivalDelay,
            bounds: pageFrame
        )
        self.key = key
    }
}

/// A page leaving: its items fly off, one after the other, and then whatever else is on it
/// fades, at the very end.
private struct TheatrePageLeave: ViewModifier {
    let turn: TheatrePageTurn
    /// The page leaving, whose own run its items leave in.
    let key: TheatrePageKey
    let isLeaving: Bool

    func body(content: Content) -> some View {
        content
            .environment(\.theatreFeatherLeaving, isLeaving ? turn.leavings[key] : nil)
            .opacity(isLeaving ? Opacity.hidden : Opacity.opaque)
            .animation(
                .easeIn(duration: Theatre.featherOutTotal * 0.4).delay(Theatre.featherOutTotal * 0.6),
                value: isLeaving
            )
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

    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    /// Where the Now Playing tab and the song's chip are in the bar, for a drop to flow
    /// between them.
    @State private var stageTabFrame: CGRect = .zero
    @State private var chipFrame: CGRect = .zero
    @State private var flow = TheatreChipFlow()
    /// The Now Playing tab's width off the stage, with only its symbol: the drop's size as it
    /// travels, and where its symbol sits.
    @State private var stageIconWidth = Theatre.topBarPillHeight
    /// When the Now Playing tab last moved, as the sections slide over for the chip.
    @State private var stageTabMovedAt = Date.distantPast
    /// Counts the Now Playing tab's reports of where it is, for the drop to wait for the
    /// tab's place once it's back in the sections.
    @State private var stageTabReports = 0
    /// The song on the chip, kept once it's cleared, for the drop to carry the chip's content
    /// back into the tab.
    @State private var chipTrack: Track?
    /// Whether it was playing, and had a next song, as it was cleared: the drop carries the
    /// chip's buttons back as they were, rather than as the cleared player has them.
    @State private var chipIsPlaying = false
    @State private var chipHasNext = false

    /// The song's chip belongs in the bar: something's playing, and it isn't on the stage.
    /// The Now Playing tab then gives way to it, like an island splitting in two.
    private var wantsChip: Bool { screen != .stage && player.currentTrack != nil }

    /// The section tab showing the focus, read from the tabs' own flags so a focus move
    /// elsewhere doesn't redraw the bar.
    private var focusedTab: TheatreScreen? {
        TheatreScreen.allCases.first { model.shows(.screen($0)) }
    }

    var body: some View {
        // One glass container for the whole bar, so the chip's drop can split off the sections'
        // glass. Everything else stays further apart than glass melts across.
        // While the tab tears off or joins back, glass melts across a longer reach, for the neck
        // between the drop and the sections to stretch further before it snaps.
        GlassEffectContainer(spacing: flow.reach) {
            bar
                .overlay(alignment: .topLeading) { flowingDrop }
        }
        .coordinateSpace(.named(TheatreTopBarSpace.name))
        .onAppear {
            flow.isChipOut = wantsChip
            flow.isChipShown = wantsChip
            chipTrack = player.currentTrack
            chipIsPlaying = player.isPlaying
            chipHasNext = player.hasNext
        }
        .onChange(of: player.currentTrack) { _, track in
            if let track { chipTrack = track }
        }
        .onChange(of: player.isPlaying) { _, isPlaying in
            if player.currentTrack != nil { chipIsPlaying = isPlaying }
        }
        .onChange(of: player.hasNext) { _, hasNext in
            if player.currentTrack != nil { chipHasNext = hasNext }
        }
        // As a song starts or the stage is left, the tab drops off into the chip; as Now
        // Playing opens or the song is cleared, the chip drops back into the tab.
        .onChange(of: wantsChip) { _, wants in
            // Clearing the song runs it back too, as opening Now Playing does.
            if wants { splitChip() } else { mergeChip() }
        }
        // The picked section and the focus are drops of one liquid flowing along the bar, from
        // section to section and over to Settings, in front of the glass so it can't blur them.
        .theatreTopBarDroplets(pressSerial: model.activation?.serial ?? 0)
        .padding(.horizontal, Theatre.topBarEdgeMargin)
        .padding(.top, Theatre.topBarInset)
        .background(alignment: .top) {
            // The bar's empty space drags the window, as its title bar did.
            Color.clear
                .frame(height: Theatre.stageTopClearance)
                .contentShape(.rect)
                .gesture(WindowDragGesture())
        }
    }

    private var bar: some View {
        TheatreTopBarLayout(spacing: Spacing.large) {
            HStack(spacing: Spacing.large) {
                #if os(macOS)
                // The window's traffic lights sit here, in the bar, as Safari's do in its tabs.
                Color.clear
                    .frame(width: Theatre.windowButtonsWidth, height: Theatre.topBarPillHeight)
                #endif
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
        // Making room for the chip or giving it back, the sections slide over rather than
        // jumping, and a cleared chip evaporates rather than vanishing.
        .animation(isReduceMotionEnabled ? Theatre.Glass.reducedChange : Theatre.Glass.slideSpring, value: wantsChip)
        // A focused tab widens the bar's glass, and the bar settles around it, all on the
        // tab's own spring rather than snapping while the tab grows.
        .animation(Theatre.focusSpring, value: focusedTab)
    }

    // MARK: The tab and the chip, one drop

    /// A drop of glass, there only while the tab and the chip turn into each other, like the
    /// Dynamic Island splitting off a second activity and taking it back. It's the end of the
    /// sections' glass around the Now Playing tab, carrying the tab's symbol: in the bar's glass
    /// container, it necks off the sections' glass as it pulls away, and melts back in landing.
    @ViewBuilder private var flowingDrop: some View {
        if let base = flow.drop {
            let inset = Theatre.topBarItemSpacing
            // Bouncing, the whole drop overshoots its place along the bar and springs back, its
            // content with it.
            let rect = base.offsetBy(dx: flow.bounce * Theatre.Glass.bounceOvershoot, dy: 0)
            // Its content is drawn on its glass, as a tab's is, not under it.
            ZStack(alignment: .topLeading) {
                // The chip's content, held where the chip is while the drop grows over it, so
                // it's uncovered as the glass reaches it, as the Dynamic Island opens, and
                // covered again as it shrinks away.
                if let track = player.currentTrack ?? chipTrack {
                    chipRow(
                        track,
                        standsInForTab: false,
                        isPlaying: player.currentTrack == nil ? chipIsPlaying : player.isPlaying,
                        hasNext: player.currentTrack == nil ? chipHasNext : player.hasNext
                    )
                        .frame(width: chipFrame.width, height: chipFrame.height)
                        .offset(x: chipFrame.minX - base.minX, y: chipFrame.minY - base.minY)
                        .opacity(flow.isChipContentShown ? Opacity.opaque : Opacity.hidden)
                }
                // The tab's symbol, riding the drop's leading end, laid out as the tab lays it
                // out. Landing in Now Playing, its name rides along after it, uncovered as the
                // drop takes the tab's shape, so the tab's name never blinks out while it lands.
                HStack(spacing: Spacing.small) {
                    Image(systemName: TheatreScreen.stage.theatreSymbol)
                    if screen == .stage {
                        Text(TheatreScreen.stage.theatreTitle)
                            .lineLimit(1)
                            .fixedSize()
                    }
                }
                .font(Typography.theatreTopBar)
                .foregroundStyle(Palette.onPlayer)
                .padding(.horizontal, Spacing.large)
                .frame(height: max(base.height - inset * 2, 0))
                .fixedSize(horizontal: true, vertical: false)
                .opacity(flow.isIconShown ? Opacity.opaque : Opacity.hidden)
                .padding(inset)
            }
            .frame(width: base.width, height: base.height, alignment: .topLeading)
            .clipShape(.capsule)
            .glassEffect(.regular, in: .capsule)
            // The ripple as it tears off the sections, here rather than on the tab, which goes
            // as it does.
            .theatreRipple(trigger: flow.dropRipple, in: Capsule())
            // Heading back into Now Playing's tab, it carries the picked drop with it until the
            // tab shows, so that doesn't race ahead into the empty gap the tab will fill. It's
            // the tab's size inside the drop's glass, as it is inside the sections', so it
            // doesn't shrink as the tab takes over.
            .background {
                Color.clear
                    .theatreTopBarLens(.screen(.stage), shape: .pill, isSelected: flow.isTabHeld && screen == .stage, reportsFocus: false)
                    .padding(inset)
            }
            // Placed by layout rather than offset, so the picked drop finds where it is.
            .position(x: rect.midX, y: rect.midY)
                .allowsHitTesting(false)
                .accessibilityHidden(true)
        }
    }

    /// The tab's symbol and the glass around it, at the tab's leading end: the tab's end of
    /// the sections' glass, without its name if that's still fading out.
    private var tabSymbolEnd: CGRect {
        CGRect(x: stageTabFrame.minX, y: stageTabFrame.minY, width: stageIconWidth, height: stageTabFrame.height)
            .insetBy(dx: -Theatre.topBarItemSpacing, dy: -Theatre.topBarItemSpacing)
    }

    /// The tab's end of the sections' glass: the tab and the glass around it.
    private var tabEnd: CGRect {
        stageTabFrame.insetBy(dx: -Theatre.topBarItemSpacing, dy: -Theatre.topBarItemSpacing)
    }

    /// Eases how far glass melts across to `target` over `duration`, frame by frame. Easing it
    /// down while the drop's near the sections thins the neck between them until it snaps by
    /// itself, wherever the chip is; easing it up has a neck reach out to the drop landing.
    private func rampReach(to target: CGFloat, over duration: Double, _ serial: Int) {
        let from = flow.reach
        Task { @MainActor in
            let start = Date.now
            while flow.serial == serial {
                let progress = min(Date.now.timeIntervalSince(start) / duration, 1)
                flow.reach = from + (target - from) * progress * progress * (3 - 2 * progress)
                if progress >= 1 { return }
                try? await Task.sleep(for: .milliseconds(16))
            }
        }
    }

    /// The chip bounces as a whole as it arrives: it overshoots its place along the bar, and
    /// springs back to rest.
    private func bounceChip() {
        let glass = Theatre.Glass.self
        // Pushed out on a spring and turned back before it stops: springs carry their speed
        // into the next, so it's one arc out and back, not a push, a stop and a return.
        withAnimation(glass.bounceOutSpring) { flow.bounce = 1 }
        Task { @MainActor in
            try? await Task.sleep(for: .seconds(glass.bounceKick))
            withAnimation(glass.bounceSpring) { flow.bounce = 0 }
        }
    }

    /// Starts a new flow: what an interrupted one left behind is cleared, so it can't show
    /// on the next drop or keep the bar's glass melting further than it should.
    private func beginFlow() -> Int {
        flow.serial += 1
        flow.isLandingOnTab = false
        flow.isIconShown = false
        flow.isChipContentShown = false
        flow.bounce = 0
        flow.reach = Theatre.Glass.mergeSpacing
        return flow.serial
    }

    /// With Reduce Motion, or with the drop already where it's going, the bar just changes:
    /// a short fade with Reduce Motion, its usual spring otherwise.
    private var settleAnimation: Animation {
        isReduceMotionEnabled ? Theatre.Glass.reducedChange : Theatre.Glass.splitSpring
    }

    /// Waits, and says whether this flow is still the latest.
    private func hold(_ seconds: Double, _ serial: Int) async -> Bool {
        try? await Task.sleep(for: .seconds(seconds))
        return flow.serial == serial
    }

    /// The tab ripples, then its end of the sections' glass tears off and grows into the chip
    /// in one motion: as the glass closes up behind it, it stretches out to the chip's size and
    /// place, the neck between them thinning until it snaps.
    private func splitChip() {
        let serial = beginFlow()
        flow.isTabHeld = false
        guard !isReduceMotionEnabled, !flow.isChipOut else {
            withAnimation(settleAnimation) {
                flow.isChipOut = true
                flow.isChipShown = true
                flow.drop = nil
            }
            return
        }
        flow.isChipShown = false
        let glass = Theatre.Glass.self
        Task { @MainActor in
            // The tab settled at its size off the stage.
            guard await hold(glass.splitPause, serial) else { return }
            // While the sections slide over to make room for the chip, the drop would tear off
            // where they're going rather than where they are: it waits for them to settle.
            let sinceMoved = Date.now.timeIntervalSince(stageTabMovedAt)
            if sinceMoved < glass.slideSettle {
                guard await hold(glass.slideSettle - sinceMoved, serial) else { return }
            }
            // The tab's end becomes the drop, in place, as the tab leaves the sections: its
            // symbol's part of the tab, as leaving Now Playing its name may still be fading.
            flow.drop = tabSymbolEnd
            flow.isIconShown = true
            flow.reach = glass.tearSpacing
            // All at once: the glass closes up behind it, it grows into the chip, and the neck
            // between them thins until it snaps, however near the chip is.
            withAnimation(glass.splitSpring) { flow.isChipOut = true }
            // With the tab gone, the chip has more room and may widen: it grows to the chip as
            // it's laid out now, not as it was.
            guard await hold(glass.layoutBeat, serial) else { return }
            // It ripples as it tears off, now that it's there to ripple.
            flow.dropRipple += 1
            withAnimation(glass.expandSpring) { flow.drop = chipFrame }
            // If the chip's still being laid out at its new width, it follows.
            flow.isGrowingToChip = true
            rampReach(to: glass.mergeSpacing, over: glass.snapRamp, serial)
            // The symbol gives way to the chip's artwork as it sets off; the rest of the chip
            // is uncovered as the glass grows over it.
            withAnimation(.easeInOut(duration: glass.contentSwap).delay(glass.contentSwapDelay)) {
                flow.isChipContentShown = true
                flow.isIconShown = false
            }
            // Still growing into the chip, it carries on past its place and bounces back.
            guard await hold(glass.bounceAt, serial) else { return }
            bounceChip()
            // Grown and still: the chip takes over from the drop, the same shape with the same
            // content in the same place, so nothing fades.
            guard await hold(glass.expandSettle - glass.bounceAt, serial) else { return }
            flow.isGrowingToChip = false
            flow.isChipShown = true
            flow.drop = nil
            flow.isChipContentShown = false
        }
    }

    /// The chip shrinks back into the tab's end in one motion, as Now Playing opens or the
    /// song's cleared: as the sections' glass opens for the tab, it gathers to the tab's size
    /// and flows into the gap, a neck reaching out to it, and the tab ripples as it lands.
    private func mergeChip() {
        let serial = beginFlow()
        flow.isGrowingToChip = false
        guard !isReduceMotionEnabled, flow.isChipOut else {
            withAnimation(settleAnimation) {
                flow.isChipOut = false
                flow.isChipShown = false
                flow.isTabHeld = false
                flow.drop = nil
            }
            return
        }
        // The chip's gone from the bar, a drop of its glass in its place, and the sections'
        // glass opens for the tab, empty until the drop's in.
        flow.drop = chipFrame
        flow.isIconShown = false
        flow.isChipContentShown = true
        flow.isChipShown = false
        flow.isTabHeld = true
        let reports = stageTabReports
        withAnimation(Theatre.Glass.splitSpring) { flow.isChipOut = false }
        let glass = Theatre.Glass.self
        Task { @MainActor in
            // The tab's back in the sections: the drop waits for it to say where it is, as
            // other things changing at once, like clearing the song, can hold its layout up.
            // Otherwise it would land where the tab was before the chip split off.
            let deadline = Date.now.addingTimeInterval(glass.placeTimeout)
            while stageTabReports == reports, Date.now < deadline {
                guard await hold(glass.layoutBeat, serial) else { return }
            }
            guard await hold(glass.layoutBeat, serial) else { return }
            withAnimation(glass.expandSpring) { flow.drop = tabEnd }
            flow.isLandingOnTab = true
            // The chip's content is covered as the glass shrinks away from it, its artwork
            // giving way to the tab's symbol.
            withAnimation(.easeInOut(duration: glass.contentSwap).delay(glass.contentSwapDelay)) {
                flow.isChipContentShown = false
                flow.isIconShown = true
            }
            rampReach(to: glass.tearSpacing, over: glass.snapRamp, serial)
            guard await hold(glass.landing, serial) else { return }
            // If it set off after the tab as the sections slid on, it lands as they settle.
            let sinceMoved = Date.now.timeIntervalSince(stageTabMovedAt)
            if sinceMoved < glass.slideSettle {
                guard await hold(glass.slideSettle - sinceMoved, serial) else { return }
            }
            flow.ripple += 1
            // Once it's still, the tab takes over from the drop all at once: the same shape with
            // the same symbol and name in the same place, so there's nothing to fade, and a
            // fade would only dim the two as they cross.
            guard await hold(glass.landingSettle, serial) else { return }
            flow.isLandingOnTab = false
            flow.isTabHeld = false
            flow.drop = nil
            flow.isIconShown = false
            flow.isChipContentShown = false
            flow.reach = glass.mergeSpacing
        }
    }

    /// The song playing, the time and Settings. In a narrow window the song's title
    /// shortens to fit beside the sections; everything else keeps its size.
    private var trailingItems: some View {
        HStack(spacing: Spacing.large) {
            if screen != .stage, let track = player.currentTrack {
                // Laid out at once, so its drop knows where to go, and shown once the drop's
                // there. Leaving, a drop takes its place at once, so it just goes.
                nowPlayingChip(track, isShown: flow.isChipShown)
                    .onGeometryChange(for: CGRect.self) { $0.frame(in: .named(TheatreTopBarSpace.name)) } action: { frame in
                        if flow.isGrowingToChip {
                            // Laid out at its new width as the drop grows: the drop follows.
                            withAnimation(Theatre.Glass.expandSpring) {
                                chipFrame = frame
                                flow.drop = frame
                            }
                        } else {
                            chipFrame = frame
                        }
                    }
                    // Leaving, a drop takes its place at once, so it goes at once too, giving
                    // its room back for the sections to slide into, and the tab's place there
                    // known for the drop to land in.
                    .transition(.identity)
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
            ForEach(TheatreScreen.allCases.filter { $0 != .stage || !flow.isChipOut }, id: \.self) { screen in
                // The Now Playing tab comes and goes as the drop does, which stands in for it.
                pill(screen)
                    .transition(.identity)
            }
        }
        .padding(Theatre.topBarItemSpacing)
        .glassEffect(.regular, in: .capsule)
        // The bar's glass closes up behind the tab as it leaves, and opens for it to return.
        .animation(Theatre.Glass.splitSpring, value: flow.isChipOut)
    }

    private func pill(_ screen: TheatreScreen) -> some View {
        let isSelected = self.screen == screen
        let isFocused = model.shows(.screen(screen))
        return HStack(spacing: Spacing.small) {
            Image(systemName: screen.theatreSymbol)
                // Now Playing's tab with only its symbol, whatever its name's doing: the drop's
                // size as it tears off, and where its symbol sits.
                .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width in
                    if screen == .stage { stageIconWidth = width + Spacing.large * 2 }
                }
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
        // While its drop lands, the drop carries the picked drop instead.
        .theatreTopBarLens(.screen(screen), shape: .pill, isSelected: isSelected && !router.isTheatreSettingsShowing && !(screen == .stage && flow.isTabHeld))
        .modifier(TheatreStageTab(isStage: screen == .stage, isHeld: flow.isTabHeld, rippleSerial: flow.ripple) { frame in
            if frame.minX != stageTabFrame.minX { stageTabMovedAt = .now }
            if flow.isLandingOnTab {
                // The sections are still sliding over as the drop lands: it follows the tab on
                // the sections' own spring, moving with them rather than trailing behind.
                withAnimation(Theatre.Glass.slideSpring) {
                    stageTabFrame = frame
                    flow.drop = tabEnd
                }
            } else {
                stageTabFrame = frame
            }
            stageTabReports += 1
        })
        // Held for its drop, Now Playing's tab doesn't grow under the pointer: the drop
        // standing in for it couldn't grow with it, and the sections would widen around it.
        .modifier(TheatreRoomyGrowth(isFocused: isFocused && !(screen == .stage && flow.isTabHeld)))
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
        .theatreOwnGlass()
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
        .theatreOwnGlass()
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
    private func nowPlayingChip(_ track: Track, isShown: Bool) -> some View {
        chipRow(track, standsInForTab: flow.isChipOut && isShown, isPlaying: player.isPlaying, hasNext: player.hasNext)
            .opacity(isShown ? Opacity.opaque : Opacity.hidden)
            // No glass of its own until its drop has grown into it.
            .glassEffect(isShown ? .regular : .identity, in: .capsule)
            .allowsHitTesting(isShown)
            .accessibilityHidden(!isShown)
            .accessibilityElement(children: .contain)
    }

    /// What's on the chip: the song's artwork and title, then Play or Pause, Next and Clear.
    /// The drop carries a copy of it as it grows into the chip, or shrinks away from it.
    private func chipRow(_ track: Track, standsInForTab: Bool, isPlaying: Bool, hasNext: Bool) -> some View {
        HStack(spacing: Spacing.small) {
            HStack(spacing: Spacing.small) {
                // The large artwork, which the tile the song was played from has loaded already,
                // so it's there as soon as the drop uncovers it.
                ArtworkView(
                    url: track.largeArtworkURL ?? track.artworkURL,
                    size: Theatre.topBarPillHeight,
                    cornerRadius: Theatre.topBarPillHeight / 2,
                    previewURL: track.artworkURL
                )
                Text(track.title)
                    .font(Typography.theatreTileSubtitle)
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .frame(maxWidth: Theatre.chipTitleMaxWidth, alignment: .leading)
                    .layoutPriority(-1)
            }
            // Standing in for the Now Playing tab while it's gone: the bar's focus flows onto
            // it, and the pointer and arrows reach Now Playing here.
            // Room after the title, so the focus drop doesn't end tight on its last letter;
            // always there, so the chip doesn't change size as the tab comes and goes.
            .padding(.trailing, Spacing.small)
            .modifier(TheatreChipAsStageTab(isActive: standsInForTab))
            .contentShape(.rect)
            .onTapGesture { model.activate(.screen(.stage)) }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.isButton)
            .accessibilityHint("Shows the song playing")
            TheatreChipControl(
                symbol: isPlaying ? "pause.fill" : "play.fill",
                label: isPlaying ? "Pause" : "Play"
            ) {
                player.togglePlayPause()
            }
            TheatreChipControl(symbol: "forward.fill", label: "Next", isEnabled: hasNext) {
                if player.hasNext { player.next() }
            }
            // Stops the song and clears it, and the queue: the chip goes, and the Now Playing
            // tab comes back to the bar.
            TheatreChipControl(symbol: "xmark", label: "Stop and Clear") {
                player.stop()
            }
        }
        .foregroundStyle(Palette.onPlayer)
        .frame(minHeight: Theatre.topBarPillHeight)
        .padding(Theatre.topBarItemSpacing)
    }
}

/// The Now Playing tab and the song's chip turning into each other through a drop of glass.
private struct TheatreChipFlow {
    var serial = 0
    /// The tab's gone from the sections, the chip standing for it.
    var isChipOut = false
    /// The chip shows; while its drop is on the way it's laid out but not shown.
    var isChipShown = false
    /// The tab's back in the sections but not shown yet, its drop still on the way.
    var isTabHeld = false
    /// The drop, where it is in the bar...
    var drop: CGRect?
    /// ...whether it shows the tab's symbol...
    var isIconShown = false
    /// ...and whether it shows the chip's content.
    var isChipContentShown = false
    /// The drop is landing in the tab, following it if it moves...
    var isLandingOnTab = false
    /// ...or growing into the chip, following that.
    var isGrowingToChip = false
    /// Bumped for the drop to ripple as it tears off.
    var dropRipple = 0
    /// The chip's bounce as it arrives: past its place when above zero, short of it below.
    var bounce: CGFloat = 0
    /// How far the bar's glass melts across: further while the drop tears off or joins.
    var reach = Theatre.Glass.mergeSpacing
    /// Bumped for the tab to ripple, as its drop leaves or lands.
    var ripple = 0
}

/// The chip's artwork and title, standing in for the Now Playing tab while it's gone.
private struct TheatreChipAsStageTab: ViewModifier {
    let isActive: Bool
    @Environment(TheatreModel.self) private var model

    // The same structure either way: branching the content would rebuild it as the chip
    // takes over, reloading its artwork.
    func body(content: Content) -> some View {
        content
            .background {
                if isActive {
                    Color.clear.theatreTopBarLens(.screen(.stage), shape: .pill, isSelected: false)
                }
            }
            .onHover { isInside in
                guard isActive || !isInside else { return }
                if isInside { model.pointerEntered(.screen(.stage)) } else { model.pointerExited(.screen(.stage)) }
            }
    }
}

nonisolated enum TheatreTopBarSpace {
    static let name = "theatreTopBar"
}

/// The Now Playing tab's part in the chip splitting off it: it says where it is, and sends out
/// the ripple as a song starts. The other tabs pass through untouched.
private struct TheatreStageTab: ViewModifier {
    let isStage: Bool
    let isHeld: Bool
    let rippleSerial: Int
    let onFrame: (CGRect) -> Void

    @ViewBuilder func body(content: Content) -> some View {
        if isStage {
            content
                .opacity(isHeld ? Opacity.hidden : Opacity.opaque)
                .onGeometryChange(for: CGRect.self) { $0.frame(in: .named(TheatreTopBarSpace.name)) } action: { onFrame($0) }
                .theatreRipple(trigger: rippleSerial, in: Capsule())
        } else {
            content
        }
    }
}

/// A top bar pill growing as it takes the focus inside the glass it shares, and making room
/// for it across, so the bar's glass widens with it rather than the pill spilling past its edge.
///
/// The pointer only grows a tab once it rests there: passing over one on the way to another,
/// as it must to get from Home to Playlists, would widen the bar under it and shrink it again.
private struct TheatreRoomyGrowth: ViewModifier {
    let isFocused: Bool
    @Environment(TheatreModel.self) private var model
    @State private var width: CGFloat = 0
    @State private var isGrown = false

    func body(content: Content) -> some View {
        content
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
            .scaleEffect(isGrown ? Theatre.focusedControlScale : 1)
            .padding(.horizontal, isGrown ? width * (Theatre.focusedControlScale - 1) / 2 : 0)
            .task(id: isFocused) {
                guard isFocused else {
                    if isGrown { withAnimation(Theatre.focusSpring) { isGrown = false } }
                    return
                }
                if !model.focusMovedByKeyboard {
                    try? await Task.sleep(for: .seconds(Theatre.tabGrowthDwell))
                    guard !Task.isCancelled else { return }
                }
                withAnimation(Theatre.focusSpring) { isGrown = true }
            }
    }
}

/// A top bar button with glass of its own growing as it takes the focus, glass and all.
private extension View {
    /// Keeps a button's glass to itself, out of the bar's container: there, glass is drawn by
    /// the container and wouldn't grow with the button, coming apart from what's on it.
    func theatreOwnGlass() -> some View {
        GlassEffectContainer { self }
    }
}

private struct TheatreGlassGrowth: ViewModifier {
    let isFocused: Bool

    func body(content: Content) -> some View {
        content
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .animation(Theatre.focusSpring, value: isFocused)
    }
}

/// A playback button in the top bar's Now Playing chip: a symbol in a circle as tall as the
/// bar's pills, holding the menu's sheen under the pointer and dipping as it's pressed.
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
