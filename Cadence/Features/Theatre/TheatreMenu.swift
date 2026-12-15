#if os(macOS)
import AppKit
import SwiftUI

/// Theatre Mode's More menu, opened with ⌥Return: a song's, a playlist's or Up Next's actions,
/// as big rows the arrows move through. The same pane does all of Theatre Mode's asking, where
/// the usual window would show an alert or a sheet: it confirms before anything is cleared or
/// deleted, reports problems, takes a playlist's name in a field of its own, and offers the
/// playlists to add songs to.
struct TheatreMenu {
    let title: String
    var subtitle: String?
    var artworkURL: URL?
    var symbol = "ellipsis"
    /// A name to type, between the title and the rows.
    var field: TheatreMenuField?
    let items: [TheatreMenuItem]
}

struct TheatreMenuField {
    let placeholder: LocalizedStringKey
    /// What's in it to begin with, such as a playlist's name to rename.
    var text = ""
    let maxLength: Int
}

struct TheatreMenuItem: Identifiable {
    let id = UUID()
    let title: LocalizedStringKey
    let systemImage: String
    var isDestructive = false
    var isEnabled = true
    /// Only chosen with a name in the menu's field that fits.
    var needsText = false
    let action: () -> Void
}

/// What a More menu is for.
enum TheatreMenuSource {
    /// A song. `removal` takes it out of the list it's in; `showsAlbum` and `showsArtist` are
    /// off on that album's or artist's own page.
    case track(Track, removal: TrackRemoval? = nil, showsAlbum: Bool = true, showsArtist: Bool = true)
    case playlist(Playlist)
    /// A song in Up Next.
    case queue(QueueItem, isAutoplay: Bool)
    case custom(TheatreMenu)
}

/// Builds More menus from the app's services, the same actions the usual window offers.
@Observable
final class TheatreMenuContext {
    @ObservationIgnored let player: PlayerController
    @ObservationIgnored let router: AppRouter
    @ObservationIgnored let library: LibraryStore
    @ObservationIgnored let hub: ServiceHub
    @ObservationIgnored let likes: YouTubeLikes
    @ObservationIgnored let model: TheatreModel
    @ObservationIgnored var openURL: OpenURLAction?

    init(player: PlayerController, router: AppRouter, library: LibraryStore, hub: ServiceHub, likes: YouTubeLikes, model: TheatreModel) {
        self.player = player
        self.router = router
        self.library = library
        self.hub = hub
        self.likes = likes
        self.model = model
    }

    func menu(for source: TheatreMenuSource) -> TheatreMenu {
        switch source {
        case .track(let track, let removal, let showsAlbum, let showsArtist):
            return TheatreMenu(
                title: track.title,
                subtitle: track.artist,
                artworkURL: track.artworkURL ?? track.largeArtworkURL,
                items: trackItems(track, showsAlbum: showsAlbum, showsArtist: showsArtist)
                    + (removal.map { removal in
                        [TheatreMenuItem(title: removal.title, systemImage: "trash", isDestructive: true, action: removal.action)]
                    } ?? [])
            )
        case .playlist(let playlist):
            return playlistMenu(playlist)
        case .queue(let item, let isAutoplay):
            return queueMenu(item, isAutoplay: isAutoplay)
        case .custom(let menu):
            return menu
        }
    }

    // MARK: Songs

    private func trackItems(_ track: Track, showsAlbum: Bool = true, showsArtist: Bool = true) -> [TheatreMenuItem] {
        let player = player
        let router = router
        var items = [
            TheatreMenuItem(title: "Play Next", systemImage: "text.line.first.and.arrowtriangle.forward") {
                player.playNext(track)
            },
            TheatreMenuItem(title: "Play Last", systemImage: "text.line.last.and.arrowtriangle.forward") {
                player.playLast(track)
            },
            TheatreMenuItem(title: "Add to Playlist…", systemImage: "text.badge.plus") {
                router.addToPlaylist([track])
            },
        ]
        if likes.canLike(track) {
            items.append(likeItem(track))
        }
        if showsAlbum {
            items.append(TheatreMenuItem(title: "Go to Album", systemImage: "square.stack") {
                router.showAlbum(for: track)
            })
        }
        if showsArtist {
            items.append(TheatreMenuItem(title: "Go to Artist", systemImage: "music.mic") {
                router.showArtist(for: track)
            })
        }
        items.append(TheatreMenuItem(title: "Open in \(track.source.appName)", systemImage: "arrow.up.right.square") { [weak self] in
            self?.openURL?(track.externalURL)
        })
        items.append(TheatreMenuItem(title: "Copy Link", systemImage: "link") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(track.externalURL.absoluteString, forType: .string)
        })
        return items
    }

    private func likeItem(_ track: Track) -> TheatreMenuItem {
        let isLiked = likes.isLiked(track)
        let likes = likes
        let model = model
        return TheatreMenuItem(
            title: isLiked ? "Remove Like" : "Like on YouTube",
            systemImage: isLiked ? "star.slash" : "star"
        ) {
            Task {
                do {
                    try await likes.toggle(track)
                } catch where !error.isCancellation {
                    model.error = AppError(error)
                } catch {}
            }
        }
    }

    // MARK: Playlists

    private func playlistMenu(_ playlist: Playlist) -> TheatreMenu {
        let router = router
        let model = model
        var items = [
            TheatreMenuItem(title: "Open", systemImage: "music.note.list") {
                router.showTheatrePage(.playlist(playlist))
            },
            TheatreMenuItem(title: "Play", systemImage: "play.fill") { [weak self] in
                self?.play(playlist, shuffled: false)
            },
            TheatreMenuItem(title: "Shuffle", systemImage: "shuffle") { [weak self] in
                self?.play(playlist, shuffled: true)
            },
        ]
        if hub.catalog.isConnected && hub.catalog.capabilities.contains(.editPlaylists) {
            items.append(TheatreMenuItem(title: "Rename…", systemImage: "pencil") { [weak self] in
                guard let self else { return }
                model.present(renaming(playlist))
            })
            items.append(TheatreMenuItem(title: "Delete Playlist…", systemImage: "trash", isDestructive: true) { [weak self] in
                guard let self else { return }
                model.present(deleting(playlist))
            })
        }
        return TheatreMenu(
            title: playlist.title,
            subtitle: String(localized: "\(playlist.itemCount) songs"),
            artworkURL: playlist.artworkURL ?? playlist.largeArtworkURL,
            symbol: "music.note.list",
            items: items
        )
    }

    /// Plays a playlist's songs, loading them first. Returns whether anything started.
    @discardableResult
    func play(_ playlist: Playlist, shuffled: Bool) -> Task<Bool, Never> {
        let library = library
        let player = player
        let model = model
        return Task {
            do {
                let tracks = try await library.entries(in: playlist).map(\.track)
                guard !tracks.isEmpty else { return false }
                player.play(shuffled ? tracks.shuffled() : tracks)
                return true
            } catch {
                if !error.isCancellation { model.error = AppError(error) }
                return false
            }
        }
    }

    // MARK: Up Next

    private func queueMenu(_ item: QueueItem, isAutoplay: Bool) -> TheatreMenu {
        let player = player
        var items = [
            TheatreMenuItem(title: "Play Now", systemImage: "play.fill") {
                player.jump(to: item.index)
            },
        ]
        if player.canEditQueue {
            let isNext = item.index == (player.currentIndex ?? -1) + 1
            items.append(TheatreMenuItem(
                title: "Play Next",
                systemImage: "text.line.first.and.arrowtriangle.forward",
                isEnabled: !isNext || isAutoplay
            ) {
                player.playNext(queuedAt: item.index)
            })
            items.append(TheatreMenuItem(title: "Remove from Up Next", systemImage: "minus.circle", isDestructive: true) {
                guard let current = player.currentIndex else { return }
                player.removeUpNext(atOffsets: [item.index - current - 1])
            })
        }
        let rest = trackItems(item.track).filter { item in
            // Up Next's own Play Next and Play Last say it better.
            !item.systemImage.hasPrefix("text.line")
        }
        return TheatreMenu(
            title: item.track.title,
            subtitle: item.track.artist,
            artworkURL: item.track.artworkURL ?? item.track.largeArtworkURL,
            items: items + rest
        )
    }

    // MARK: Playlist prompts

    /// A new playlist's name, then Create, once for each visibility where the service has them.
    /// With `tracks`, they're added to it once it's made.
    func newPlaylist(adding tracks: [Track] = []) -> TheatreMenu {
        let library = library
        let model = model
        let hasPrivacy = hub.catalog.capabilities.contains(.playlistPrivacy)
        let privacies: [PlaylistPrivacy] = hasPrivacy ? PlaylistPrivacy.allCases : [.private]
        let creates = privacies.map { privacy in
            TheatreMenuItem(
                title: hasPrivacy ? "Create \(privacy.title) Playlist" : "Create Playlist",
                systemImage: hasPrivacy ? privacy.systemImage : "plus",
                needsText: true
            ) { [weak self] in
                let title = model.trimmedMenuText
                Task {
                    do {
                        let playlist = try await library.createPlaylist(title: title, privacy: privacy)
                        if !tracks.isEmpty { await self?.add(tracks, to: playlist) }
                    } catch {
                        model.error = AppError(error)
                    }
                }
            }
        }
        return TheatreMenu(
            title: String(localized: "New Playlist"),
            subtitle: String(localized: "Names can be up to \(YouTubeAPILimits.maxPlaylistTitleLength) characters."),
            symbol: "music.note.list",
            field: TheatreMenuField(placeholder: "Playlist name", maxLength: YouTubeAPILimits.maxPlaylistTitleLength),
            items: creates + [TheatreMenuItem(title: "Cancel", systemImage: "xmark") {}]
        )
    }

    private func renaming(_ playlist: Playlist) -> TheatreMenu {
        let library = library
        let model = model
        return TheatreMenu(
            title: String(localized: "Rename Playlist"),
            subtitle: String(localized: "Names can be up to \(YouTubeAPILimits.maxPlaylistTitleLength) characters."),
            artworkURL: playlist.artworkURL ?? playlist.largeArtworkURL,
            symbol: "pencil",
            field: TheatreMenuField(placeholder: "Playlist name", text: playlist.title, maxLength: YouTubeAPILimits.maxPlaylistTitleLength),
            items: [
                TheatreMenuItem(title: "Rename", systemImage: "pencil", needsText: true) {
                    let title = model.trimmedMenuText
                    guard title != playlist.title else { return }
                    Task {
                        do {
                            try await library.rename(playlist, to: title)
                        } catch {
                            model.error = AppError(error)
                        }
                    }
                },
                TheatreMenuItem(title: "Cancel", systemImage: "xmark") {},
            ]
        )
    }

    private func deleting(_ playlist: Playlist) -> TheatreMenu {
        let library = library
        let router = router
        let model = model
        return confirm(
            String(localized: "Delete \u{201C}\(playlist.title)\u{201D}?"),
            message: String(localized: "This deletes the playlist from your \(hub.current.name) account and can't be undone. The songs themselves aren't affected."),
            action: "Delete Playlist"
        ) {
            Task {
                do {
                    try await library.delete(playlist)
                    // A deleted playlist's page has nothing left to show.
                    if case .playlist = router.theatrePath.last { router.theatrePath.removeLast() }
                } catch {
                    model.error = AppError(error)
                }
            }
        }
    }

    // MARK: Adding to playlists

    /// Offers the user's playlists to add `tracks` to, loading them first; or says why it can't.
    func offerPlaylists(for tracks: [Track]) {
        let router = router
        if let other = tracks.first(where: { $0.source != hub.current })?.source {
            model.present(notice(
                title: String(localized: "Different Service"),
                message: String(localized: "These songs are from \(other.name). Switch to it in Settings to add them to a playlist there."),
                symbol: "arrow.left.arrow.right"
            ))
            return
        }
        guard hub.catalog.isConfigured else {
            model.error = .missingConfiguration(.googleClientID)
            return
        }
        guard hub.catalog.isConnected else {
            model.present(TheatreMenu(
                title: String(localized: "Connect to Save Songs"),
                subtitle: hub.catalog.connectPrompt,
                symbol: "text.badge.plus",
                items: [
                    TheatreMenuItem(title: "Open Settings", systemImage: "gearshape") { router.showTheatreSettings() },
                    TheatreMenuItem(title: "Cancel", systemImage: "xmark") {},
                ]
            ))
            return
        }
        Task {
            if library.playlists.value == nil { await library.loadPlaylists() }
            switch library.playlists {
            case .loaded(let playlists):
                model.present(playlistChoices(playlists, for: tracks))
            case .failed(let error):
                model.error = error
            case .idle, .loading:
                break
            }
        }
    }

    private func playlistChoices(_ playlists: [Playlist], for tracks: [Track]) -> TheatreMenu {
        var items: [TheatreMenuItem] = []
        if hub.catalog.capabilities.contains(.createPlaylists) {
            items.append(TheatreMenuItem(title: "New Playlist…", systemImage: "plus") { [weak self] in
                guard let self else { return }
                model.present(newPlaylist(adding: tracks))
            })
        }
        items += playlists.map { playlist in
            TheatreMenuItem(title: LocalizedStringKey(playlist.title), systemImage: "music.note.list") { [weak self] in
                Task { await self?.add(tracks, to: playlist) }
            }
        }
        let track = tracks.count == 1 ? tracks.first : nil
        return TheatreMenu(
            title: String(localized: "Add to Playlist"),
            subtitle: track.map { "\($0.title) · \($0.artist)" } ?? String(localized: "\(tracks.count) songs"),
            artworkURL: tracks.first.flatMap { $0.artworkURL ?? $0.largeArtworkURL },
            symbol: "text.badge.plus",
            items: items
        )
    }

    /// Adds the songs in order, then says so. One YouTube has no video for is skipped and
    /// counted; any other failure stops, leaving the songs before it added.
    private func add(_ tracks: [Track], to playlist: Playlist) async {
        var missing = 0
        for track in tracks {
            do {
                try await library.add(track, to: playlist)
            } catch AppError.playback(.noYouTubeMatch) {
                missing += 1
            } catch {
                model.error = AppError(error)
                return
            }
        }
        let router = router
        let message: String? = switch missing {
        case 0: nil
        case 1: String(localized: "One song has no video on YouTube, so it was left out. The rest were added.")
        default: String(localized: "\(missing) songs have no video on YouTube, so they were left out. The rest were added.")
        }
        model.present(TheatreMenu(
            title: String(localized: "Added to \(playlist.title)"),
            subtitle: message,
            artworkURL: playlist.artworkURL ?? playlist.largeArtworkURL,
            symbol: "checkmark.circle",
            items: [
                TheatreMenuItem(title: "Done", systemImage: "checkmark") {},
                TheatreMenuItem(title: "Go to Playlist", systemImage: "music.note.list") {
                    router.showTheatrePage(.playlist(playlist))
                },
            ]
        ))
    }

    // MARK: Notices

    /// A problem, or something to know, with OK to close it.
    func notice(title: String, message: String?, symbol: String) -> TheatreMenu {
        TheatreMenu(
            title: title,
            subtitle: message,
            symbol: symbol,
            items: [TheatreMenuItem(title: "OK", systemImage: "checkmark") {}]
        )
    }

    func notice(_ error: AppError) -> TheatreMenu {
        notice(title: error.title, message: error.message, symbol: error.systemImage)
    }

    // MARK: Confirmations

    /// Asks before something can't be undone, as the usual window's confirmation does.
    func confirm(_ title: String, message: String, action: LocalizedStringKey, perform: @escaping () -> Void) -> TheatreMenu {
        TheatreMenu(
            title: title,
            subtitle: message,
            symbol: "exclamationmark.triangle",
            items: [
                TheatreMenuItem(title: action, systemImage: "trash", isDestructive: true, action: perform),
                TheatreMenuItem(title: "Cancel", systemImage: "xmark") {},
            ]
        )
    }
}

/// Where a menu's rows are in their scroll view, each with how tall its open part is in its
/// x. A reference, so scrolling doesn't redraw the menu.
final class TheatreMenuRowLayout {
    var rows: [Int: CGRect] = [:]
}

/// The More menu over Theatre Mode: a pane of glass that grows out of the item it's for, with
/// the actions on it and a sheen flowing down them to the one chosen. Theatre Mode dims the
/// screen behind it.
/// A menu pane's runs of rows flying in, one per menu shown in it, made as each is first drawn.
@MainActor
final class TheatreMenuRuns {
    private var serial: Int?
    private var current: TheatreFeatherRun?

    func run(for serial: Int) -> TheatreFeatherRun {
        if let current, self.serial == serial { return current }
        // The pane's first menu grows out of what opened it; later ones take its place.
        let run = TheatreFeatherRun(.arriving, after: self.serial == nil ? Theatre.featherMenuDelay : 0)
        self.serial = serial
        current = run
        return run
    }
}

struct TheatreMenuOverlay: View {
    let menu: TheatreMenu
    /// The most height the pane takes before its rows scroll.
    let maxHeight: CGFloat
    var keyFocus: FocusState<TheatreKeyFocus?>.Binding
    @Environment(TheatreModel.self) private var model
    /// Where the rows are in the scroll view as it scrolls, read when needed rather than
    /// redrawn for.
    @State private var layout = TheatreMenuRowLayout()
    /// Each menu shown here's rows flying in, one after the other.
    @State private var runs = TheatreMenuRuns()
    /// Holds the sheen back until the focused row's turn to arrive has come.
    @State private var isLensHeld = true
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    /// The run for the menu showing: the pane's first waits for it to grow out of what opened
    /// it, which would hide the first rows' swings; one taking another's place goes at once.
    private var arrival: TheatreFeatherRun { runs.run(for: model.menuSerial) }

    /// The rows fill the pane, scrolling behind the header over their top and the hints under
    /// their bottom, which blur them away as they pass, as a bar's edge does on iOS.
    var body: some View {
        rows
            .frame(width: Theatre.menuWidth)
            .clipShape(.rect(cornerRadius: Theatre.stageCornerRadius))
            .glassEffect(.regular, in: .rect(cornerRadius: Theatre.stageCornerRadius))
            .shadow(color: Palette.shadow, radius: Theatre.focusShadowRadius, y: Theatre.focusShadowOffsetY)
            .foregroundStyle(Palette.onPlayer)
    }

    /// The header, and the name to type when there is one, over the rows' top.
    private var top: some View {
        VStack(alignment: .leading, spacing: Spacing.large) {
            header
            if let field = menu.field {
                fieldView(field)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding([.horizontal, .top], Spacing.xLarge)
        .contentShape(.rect)
    }

    /// The keys' hints, under the rows' bottom.
    private var hints: some View {
        HStack(spacing: Spacing.large) {
            TheatreKeyHint(key: "↩", label: "Choose")
            TheatreKeyHint(key: "esc", label: "Close")
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding([.horizontal, .bottom], Spacing.xLarge)
        .contentShape(.rect)
    }

    private var header: some View {
        HStack(spacing: Spacing.medium) {
            if let url = menu.artworkURL {
                ArtworkView(url: url, size: Theatre.nextUpArtwork, cornerRadius: Radius.small)
            } else {
                Image(systemName: menu.symbol)
                    .font(Typography.theatreControl)
                    .frame(width: Theatre.nextUpArtwork, height: Theatre.nextUpArtwork)
            }
            VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                Text(menu.title)
                    .font(Typography.theatreShelfTitle)
                    .lineLimit(2)
                if let subtitle = menu.subtitle {
                    Text(subtitle)
                        .font(Typography.theatreTileSubtitle)
                        .lineLimit(3)
                        .opacity(Opacity.secondaryOnMedia)
                }
            }
        }
    }

    /// The rows, scrolling once there are more than fit, with the chosen one and the next kept
    /// clear of the header and hints. Those sit in the scroll view's safe area, so the rows
    /// start below the header and end above the hints, and scroll behind them; in its space the
    /// open part between them runs from 0 to its height.
    private var rows: some View {
        ScrollViewReader { proxy in
            ScrollView(.vertical) {
                VStack(spacing: Spacing.xSmall) {
                    // Made anew for each menu shown, so a menu taking another's place flies in.
                    ForEach(Array(menu.items.enumerated()), id: \.element.id) { index, item in
                        row(item, index: index)
                            .theatreScrollEdgeBlur()
                            .theatreTrail(anchor: .fixed(model.menuIndex == index))
                            .onGeometryChange(for: CGRect.self) { geometry in
                                var frame = geometry.frame(in: .scrollView)
                                // How tall the open part is, carried in the frame's x.
                                frame.origin.x = geometry.bounds(of: .scrollView)?.height ?? 0
                                return frame
                            } action: { frame in
                                layout.rows[index] = frame
                            }
                            .id(index)
                    }
                }
                .id(model.menuSerial)
                .theatreLensHost(TheatreMenuLensKey.self, material: .sheen, pressSerial: model.menuPresses, isHidden: isLensHeld)
                .task(id: model.menuSerial) {
                    guard !isReduceMotionEnabled else {
                        isLensHeld = false
                        return
                    }
                    isLensHeld = true
                    // A turn after the header's.
                    let turn = Double(min(model.menuIndex + 1, Theatre.featherInMaxSteps)) * Theatre.featherInStep
                    try? await Task.sleep(for: .seconds(max(arrival.start.timeIntervalSinceNow, 0) + turn + Theatre.featherLiveAfter))
                    guard !Task.isCancelled else { return }
                    isLensHeld = false
                }
                // Room for the sheen to swell and stretch past a row without its edges cut off,
                // which is also the space between the rows and the header and hints.
                .padding(Theatre.menuFocusRoom)
                .padding(.horizontal, Spacing.xLarge - Theatre.menuFocusRoom)
            }
            // Rubber-bands at either end, even when every row fits, the rows sliding behind the
            // header and hints as they stretch.
            .scrollBounceBehavior(.always)
            .scrollIndicators(.hidden)
            .theatreScrollTrailSource(.vertical)
            // The header first, then the rows, then the hints, one after the other.
            .safeAreaInset(edge: .top, spacing: Spacing.none) {
                top
                    .theatreFeather(index: -1)
                    .environment(\.theatreFeatherArrival, arrival)
                    .id(model.menuSerial)
            }
            .safeAreaInset(edge: .bottom, spacing: Spacing.none) {
                hints
                    .theatreFeather(index: menu.items.count)
                    .environment(\.theatreFeatherArrival, arrival)
                    .id(model.menuSerial)
            }
            .frame(maxHeight: maxHeight)
            .fixedSize(horizontal: false, vertical: true)
            .onChange(of: model.menuIndex) { previous, index in
                withAnimation(Theatre.focusSpring) {
                    proxy.theatreReveal(index, from: previous, count: menu.items.count)
                }
            }
        }
    }

    /// Whether a row is out in the open, not behind the header or hints.
    private func isClear(_ index: Int) -> Bool {
        guard let frame = layout.rows[index] else { return true }
        let openHeight = frame.minX
        return frame.minY >= -Theatre.menuClearSlack && frame.maxY <= openHeight + Theatre.menuClearSlack
    }

    /// A name to type: Return chooses the row picked, ↑ and ↓ move through the rows, and Esc
    /// closes the pane.
    private func fieldView(_ field: TheatreMenuField) -> some View {
        @Bindable var model = model
        let isTooLong = model.trimmedMenuText.count > field.maxLength
        return TextField(field.placeholder, text: $model.menuText)
            .textFieldStyle(.plain)
            .font(Typography.theatreTileTitle)
            .focused(keyFocus, equals: .menuField)
            .onSubmit { model.chooseMenuItem() }
            .onKeyPress(.downArrow) {
                model.moveInMenu(.down)
                return .handled
            }
            .onKeyPress(.upArrow) {
                model.moveInMenu(.up)
                return .handled
            }
            .onKeyPress(.escape) {
                model.dismissMenu()
                return .handled
            }
            .padding(.horizontal, Spacing.large)
            .padding(.vertical, Spacing.medium)
            .background(.white.opacity(Opacity.tint), in: .capsule)
            .overlay {
                Capsule().strokeBorder(isTooLong ? Palette.destructive : .white.opacity(Opacity.inactive), lineWidth: 1)
            }
            .onAppear { keyFocus.wrappedValue = .menuField }
    }

    private func row(_ item: TheatreMenuItem, index: Int) -> some View {
        let isFocused = model.menuIndex == index
        return Label(item.title, systemImage: item.systemImage)
            .font(Typography.theatreTileTitle)
            .foregroundStyle(item.isDestructive ? Palette.destructive : Palette.onPlayer)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, Spacing.large)
            .padding(.vertical, Spacing.medium)
            .theatreMenuLens(index: index, isFocused: isFocused)
            .scaleEffect(isFocused ? Theatre.focusedRowScale : 1)
            .opacity(model.canChooseMenuItem(at: index) ? Opacity.opaque : Opacity.inactive)
            .animation(Theatre.focusSpring, value: isFocused)
            .contentShape(.rect)
            .onHover { isInside in
                // Rows behind the header or hints don't take the pointer's pick.
                if isInside, item.isEnabled, isClear(index), !model.isScrolling { model.menuIndex = index }
            }
            .onTapGesture {
                // A row behind the header or hints is brought out first.
                if isClear(index) {
                    model.chooseMenuItem(at: index)
                } else if item.isEnabled {
                    model.menuIndex = index
                }
            }
            // Outermost, so until it's swung in the pointer can't pick it, nor grow it mid-swing.
            .theatreFeather(index: index)
            .environment(\.theatreFeatherArrival, arrival)
            .accessibilityAddTraits(.isButton)
    }
}
#endif
