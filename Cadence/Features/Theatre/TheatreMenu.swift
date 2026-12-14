#if os(macOS)
import AppKit
import SwiftUI

/// Theatre Mode's More menu, opened with ⌥Return: a song's, a playlist's or Up Next's actions,
/// as big rows the arrows move through. It also asks before anything is cleared or deleted.
struct TheatreMenu {
    let title: String
    var subtitle: String?
    var artworkURL: URL?
    var symbol = "ellipsis"
    let items: [TheatreMenuItem]
}

struct TheatreMenuItem: Identifiable {
    let id = UUID()
    let title: LocalizedStringKey
    let systemImage: String
    var isDestructive = false
    var isEnabled = true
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
            items.append(TheatreMenuItem(title: "Rename…", systemImage: "pencil") {
                model.renamingPlaylist = playlist
            })
            items.append(TheatreMenuItem(title: "Delete Playlist…", systemImage: "trash", isDestructive: true) {
                model.deletingPlaylist = playlist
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

/// The More menu over Theatre Mode: the screen dims and a pane of glass rises with the actions,
/// the focused one ringed and lifted.
struct TheatreMenuOverlay: View {
    let menu: TheatreMenu
    @Environment(TheatreModel.self) private var model

    var body: some View {
        ZStack {
            Palette.scrim
                .ignoresSafeArea()
                .onTapGesture { model.dismissMenu() }
            VStack(alignment: .leading, spacing: Spacing.large) {
                header
                VStack(spacing: Spacing.xSmall) {
                    ForEach(Array(menu.items.enumerated()), id: \.element.id) { index, item in
                        row(item, index: index)
                    }
                }
                HStack(spacing: Spacing.large) {
                    TheatreKeyHint(key: "↩", label: "Choose")
                    TheatreKeyHint(key: "esc", label: "Close")
                }
            }
            .padding(Spacing.xLarge)
            .frame(width: Theatre.menuWidth)
            .glassEffect(.regular, in: .rect(cornerRadius: Theatre.stageCornerRadius))
            .shadow(color: Palette.shadow, radius: Theatre.focusShadowRadius, y: Theatre.focusShadowOffsetY)
        }
        .foregroundStyle(Palette.onPlayer)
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

    private func row(_ item: TheatreMenuItem, index: Int) -> some View {
        let isFocused = model.menuIndex == index
        return Label(item.title, systemImage: item.systemImage)
            .font(Typography.theatreTileTitle)
            .foregroundStyle(item.isDestructive ? Palette.destructive : Palette.onPlayer)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, Spacing.large)
            .padding(.vertical, Spacing.medium)
            .background {
                RoundedRectangle(cornerRadius: Radius.medium, style: .continuous)
                    .fill(.white.opacity(isFocused ? Opacity.switchSelection : 0))
            }
            .overlay {
                RoundedRectangle(cornerRadius: Radius.medium, style: .continuous)
                    .strokeBorder(Palette.theatreAccent, lineWidth: Theatre.focusRingWidth)
                    .opacity(isFocused ? Opacity.opaque : Opacity.hidden)
            }
            .scaleEffect(isFocused ? Theatre.focusedRowScale : 1)
            .opacity(item.isEnabled ? Opacity.opaque : Opacity.inactive)
            .animation(Theatre.focusSpring, value: isFocused)
            .contentShape(.rect)
            .onContinuousHover { phase in
                if case .active = phase, item.isEnabled { model.menuIndex = index }
            }
            .onTapGesture { model.chooseMenuItem(at: index) }
            .accessibilityAddTraits(.isButton)
    }
}
#endif
