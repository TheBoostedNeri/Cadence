#if os(macOS)
import AuthenticationServices
import SwiftUI

/// Theatre Mode's Settings: everything the Settings window has, as a page of big rows the
/// arrows move through, so changing a setting never leaves Theatre Mode. The music service,
/// the account, the experimental switches, the app color, the configuration and the links.
struct TheatreSettingsPage: View {
    let size: CGSize

    @Environment(GoogleAuthService.self) private var auth
    @Environment(YouTubeAPIClient.self) private var api
    @Environment(LibraryStore.self) private var library
    @Environment(ServiceHub.self) private var hub
    @Environment(AppRouter.self) private var router
    @Environment(TheatreModel.self) private var model
    @Environment(TheatreMenuContext.self) private var menus
    @Environment(\.openURL) private var openURL
    @Environment(\.webAuthenticationSession) private var webAuthenticationSession
    @AppStorage(StorageKey.hasCompletedOnboarding) private var hasCompletedOnboarding = true
    @AppStorage(StorageKey.wordByWordLyrics) private var isWordSweepEnabled = false
    @AppStorage(StorageKey.youtubeBackgroundPlay) private var isYouTubeBackgroundPlayEnabled = false
    @Bindable private var appearance = AppearanceSettings.shared
    @State private var profile: LoadState<ChannelProfile?> = .idle
    @State private var isConnecting = false

    private static let key = TheatrePageKey.page(.settings)

    private var headerWidth: CGFloat {
        min(max(size.width * Theatre.listHeaderWidthFraction, Theatre.listHeaderMinWidth), Theatre.listHeaderMaxWidth)
    }

    var body: some View {
        let groups = groups
        // The list brings its own room for a focused row to grow into.
        HStack(alignment: .top, spacing: Theatre.stageSpacing - Theatre.rowFocusRoom) {
            header
                .frame(width: headerWidth, alignment: .leading)
                .padding(.top, Theatre.topBarHeight)
                .cascade(step: 1)
            list(groups)
                .cascade(step: 2)
        }
        .padding(.leading, Theatre.edgeMargin)
        .frame(width: size.width, height: size.height, alignment: .topLeading)
        .theatreRows(focusRows(groups), for: Self.key)
        .task(id: auth.isSignedIn) { await loadProfile() }
    }

    // MARK: Header

    private var header: some View {
        VStack(alignment: .leading, spacing: Spacing.large) {
            // Each part arrives in its turn with the rows.
            Image(systemName: "gearshape.fill")
                .font(Typography.theatreDisplay)
                .frame(width: Theatre.settingsIconSide, height: Theatre.settingsIconSide)
                .glassEffect(.regular, in: .rect(cornerRadius: Theatre.stageCornerRadius))
                .theatreFeather()
            Text("Settings")
                .font(Typography.theatreStageTitle)
                .theatreFeather()
            Text("Choose a setting with the arrows and Return. Esc goes back.")
                .font(Typography.theatreTileTitle)
                .opacity(Opacity.secondaryOnMedia)
                .theatreFeather()
        }
        .foregroundStyle(Palette.onPlayer)
    }

    // MARK: List

    private func list(_ groups: [SettingsGroup]) -> some View {
        ScrollViewReader { proxy in
            ScrollView(.vertical) {
                LazyVStack(alignment: .leading, spacing: Theatre.shelfSpacing) {
                    ForEach(groups) { group in
                        groupView(group)
                    }
                }
                // The focus is the More menu's flat sheen, flowing and bouncing from row to row.
                .theatreLensHost(
                    TheatreSheenLensKey.self,
                    material: .sheen,
                    pressSerial: model.activation?.serial ?? 0,
                    fadesUnderTopBar: true
                )
                .padding(.leading, Theatre.rowFocusRoom)
                .padding(.trailing, Theatre.edgeMargin)
                .padding(.vertical, Spacing.large)
            }
            .scrollIndicators(.hidden)
            .theatreScrollTrailSource(.vertical)
            .theatreTopBarRoom()
            .theatreOnFocusChange { previous, focus in
                guard model.focusMovedByKeyboard, case .item(let row, let index) = focus, row.hasPrefix(Self.rowPrefix) else { return }
                // Just far enough to show the row and the next one on the way, so the lens
                // glides and bounces between rows rather than the page sliding under it.
                var target = row
                if case .item(let ahead, _) = model.lookahead(for: .item(row: row, index: index), from: previous), ahead.hasPrefix(Self.rowPrefix) {
                    target = ahead
                }
                withAnimation(Theatre.focusSpring) {
                    proxy.scrollTo(target, anchor: nil)
                }
            }
        }
    }

    private func groupView(_ group: SettingsGroup) -> some View {
        VStack(alignment: .leading, spacing: Spacing.small) {
            Text(group.title)
                .font(Typography.theatreEyebrow)
                .textCase(.uppercase)
                .tracking(Theatre.eyebrowTracking)
                .opacity(Opacity.secondaryOnMedia)
                .padding(.horizontal, Spacing.large)
                .theatreFeather()
                .theatreEdgeBlur()
                .theatreTrail()
            ForEach(group.rows) { row in
                rowView(row)
                    .theatreTrail(anchor: .row(rowID(row)))
                    .id(rowID(row))
            }
            if let footer = group.footer {
                Text(footer)
                    .font(Typography.theatreTileSubtitle)
                    .opacity(Opacity.secondaryOnMedia)
                    .padding(.horizontal, Spacing.large)
                    .theatreFeather()
                    .theatreEdgeBlur()
                    .theatreTrail()
            }
        }
        .foregroundStyle(Palette.onPlayer)
    }

    @ViewBuilder private func rowView(_ row: SettingsRow) -> some View {
        switch row.kind {
        case .swatches:
            swatches(row)
        default:
            TheatreSettingRow(
                row: row,
                focusID: row.action == nil ? nil : .item(row: rowID(row), index: 0)
            )
        }
    }

    /// The app colors as a row of swatches, ← and → moving between them.
    private func swatches(_ row: SettingsRow) -> some View {
        HStack(spacing: Spacing.large) {
            ForEach(Array(AppAccent.allCases.enumerated()), id: \.element.id) { index, accent in
                TheatreSwatch(
                    accent: accent,
                    isSelected: appearance.accent == accent,
                    focusID: .item(row: rowID(row), index: index)
                ) {
                    withAnimation(Motion.quick) { appearance.choose(accent) }
                }
            }
        }
        .padding(.horizontal, Spacing.large)
        .padding(.vertical, Spacing.small)
        .theatreEdgeBlur()
    }

    // MARK: Focus

    private static let rowPrefix = "settings."

    private func rowID(_ row: SettingsRow) -> String { Self.rowPrefix + row.id }

    private func focusRows(_ groups: [SettingsGroup]) -> [TheatreFocusRow] {
        groups.flatMap(\.rows).compactMap { row in
            let id = rowID(row)
            if case .swatches = row.kind {
                return TheatreFocusRow(id: id, items: AppAccent.allCases.indices.map { .item(row: id, index: $0) })
            }
            guard row.action != nil else { return nil }
            return TheatreFocusRow(id: id, items: [.item(row: id, index: 0)])
        }
    }

    // MARK: Rows

    private var groups: [SettingsGroup] {
        var groups = [serviceGroup, accountGroup]
        groups += experimentalGroups
        groups.append(SettingsGroup(
            id: "color",
            title: "App Color",
            footer: "Used for buttons, highlights, the song that's playing and the app icon in the usual window. Theatre Mode keeps to white.",
            rows: [SettingsRow(id: "color", title: "App Color", systemImage: "paintpalette", kind: .swatches)]
        ))
        if hub.current == .youtube {
            groups.append(configurationGroup)
        }
        groups.append(aboutGroup)
        return groups
    }

    private var serviceGroup: SettingsGroup {
        SettingsGroup(
            id: "service",
            title: "Music Service",
            footer: "Home, Discover, Playlists, Search and Recently Played show only the selected service's music.",
            rows: MusicService.allCases.map { service in
                SettingsRow(
                    id: "service.\(service.rawValue)",
                    title: LocalizedStringKey(service.name),
                    detail: service.unavailableReason ?? service.summary,
                    systemImage: service.systemImage,
                    kind: .check(hub.current == service),
                    isEnabled: service.isAvailable,
                    action: service.isAvailable ? { hub.select(service) } : nil
                )
            }
        )
    }

    private var accountGroup: SettingsGroup {
        var rows: [SettingsRow] = []
        if auth.isSignedIn {
            rows.append(profileRow)
            rows.append(SettingsRow(
                id: "account.disconnect",
                title: "Disconnect Account",
                systemImage: "rectangle.portrait.and.arrow.right",
                kind: .button,
                isDestructive: true
            ) {
                confirmDisconnect()
            })
        } else {
            let canConnect = auth.isConfigured && !isConnecting
            let detail = auth.isConfigured
                ? String(localized: "Connect to play your YouTube playlists, create new ones and add songs.")
                : String(localized: "Add GOOGLE_CLIENT_ID to Config/Secrets.xcconfig to enable this.")
            let kind: SettingsRow.Kind = isConnecting ? .progress : .arrow
            let action: (() -> Void)? = canConnect ? { connect() } : nil
            rows.append(SettingsRow(
                id: "account.connect",
                title: LocalizedStringKey(hub.catalog.connectTitle),
                detail: detail,
                systemImage: hub.catalog.service.systemImage,
                kind: kind,
                isEnabled: canConnect,
                action: action
            ))
        }
        return SettingsGroup(id: "account", title: "YouTube Account", rows: rows)
    }

    private var profileRow: SettingsRow {
        switch profile {
        case .idle, .loading:
            return SettingsRow(id: "account.profile", title: "Loading account…", systemImage: "person.crop.circle", kind: .progress)
        case .loaded(let channel):
            return SettingsRow(
                id: "account.profile",
                title: LocalizedStringKey(channel?.title ?? String(localized: "YouTube Account")),
                detail: String(localized: "Connected"),
                systemImage: "person.crop.circle.fill",
                artworkURL: channel?.avatarURL,
                kind: .status(isGood: true)
            )
        case .failed(let error):
            return SettingsRow(
                id: "account.profile",
                title: LocalizedStringKey(error.title),
                detail: error.message,
                systemImage: error.systemImage,
                kind: .status(isGood: false)
            )
        }
    }

    /// One group per switch, so each explanation sits right under the switch it belongs to.
    private var experimentalGroups: [SettingsGroup] {
        [
            SettingsGroup(
                id: "experimental.lyrics",
                title: "Experimental",
                footer: "Lights up synced lyrics word by word. LRCLIB only times whole lines, so the pace within a line is estimated.",
                rows: [SettingsRow(
                    id: "wordByWord",
                    title: "Word-by-Word Lyrics",
                    systemImage: "text.word.spacing",
                    kind: .toggle(isWordSweepEnabled)
                ) {
                    isWordSweepEnabled.toggle()
                }]
            ),
            SettingsGroup(
                id: "experimental.background",
                title: "Background Play",
                footer: "Unofficial and for personal use only: keeps YouTube playing in the background or with the phone locked.",
                rows: [SettingsRow(
                    id: "backgroundPlay",
                    title: "YouTube Background Play",
                    systemImage: "lock.iphone",
                    kind: .toggle(isYouTubeBackgroundPlayEnabled)
                ) {
                    isYouTubeBackgroundPlayEnabled.toggle()
                }]
            ),
        ]
    }

    private var configurationGroup: SettingsGroup {
        SettingsGroup(
            id: "configuration",
            title: "Configuration",
            footer: "Set these in Config/Secrets.xcconfig. Browsing works with an API key or a connected account.",
            rows: [
                SettingsRow(id: "config.apiKey", title: "YouTube API key", systemImage: "key", kind: .configured(api.hasAPIKey)),
                SettingsRow(id: "config.clientID", title: "Google client ID", systemImage: "person.badge.key", kind: .configured(auth.isConfigured)),
                SettingsRow(id: "config.region", title: "Charts region", detail: api.regionName, systemImage: "globe", kind: .plain),
            ]
        )
    }

    private var aboutGroup: SettingsGroup {
        SettingsGroup(
            id: "about",
            title: "About",
            rows: [
                link("terms", "YouTube Terms of Service", "doc.text", LegalLink.youtubeTerms),
                link("privacy", "Google Privacy Policy", "hand.raised", LegalLink.googlePrivacy),
                link("access", "Manage Google Account Access", "key", LegalLink.manageAccess),
                link("lyrics", "Lyrics by LRCLIB", "quote.bubble", LyricsEndpoint.homepage),
                SettingsRow(id: "about.onboarding", title: "Show Onboarding Again", systemImage: "sparkles", kind: .arrow) {
                    // Onboarding fills the usual window, so Theatre Mode makes way for it.
                    router.exitTheatre()
                    hasCompletedOnboarding = false
                },
            ]
        )
    }

    private func link(_ id: String, _ title: LocalizedStringKey, _ systemImage: String, _ url: URL) -> SettingsRow {
        SettingsRow(id: "about.\(id)", title: title, systemImage: systemImage, kind: .external) {
            openURL(url)
        }
    }

    // MARK: Acting

    private func confirmDisconnect() {
        model.present(menus.confirm(
            String(localized: "Disconnect your YouTube account?"),
            message: String(localized: "Your playlists stay on YouTube. Recently played history on this device is kept."),
            action: "Disconnect"
        ) {
            Task {
                await auth.signOut()
                library.reset()
            }
        })
    }

    private func connect() {
        isConnecting = true
        Task {
            defer { isConnecting = false }
            do {
                try await hub.catalog.connect(using: webAuthenticationSession)
            } catch AppError.signInCancelled {
                // The user closed the sheet; nothing to report.
            } catch {
                model.error = AppError(error)
            }
        }
    }

    private func loadProfile() async {
        guard auth.isSignedIn else {
            profile = .idle
            return
        }
        await refreshContent($profile) { try await api.myChannel() }
    }
}

// MARK: - Model

private struct SettingsGroup: Identifiable {
    let id: String
    let title: LocalizedStringKey
    var footer: LocalizedStringKey?
    let rows: [SettingsRow]
}

private struct SettingsRow: Identifiable {
    enum Kind {
        /// A choice among several, checked when chosen.
        case check(Bool)
        case toggle(Bool)
        /// Something that's set up or missing.
        case configured(Bool)
        /// How something stands, good or not.
        case status(isGood: Bool)
        /// Opens or starts something here.
        case arrow
        /// Opens a page in the browser.
        case external
        case button
        case progress
        /// Just information.
        case plain
        /// The app colors.
        case swatches
    }

    let id: String
    let title: LocalizedStringKey
    var detail: String?
    let systemImage: String
    var artworkURL: URL?
    let kind: Kind
    var isEnabled = true
    var isDestructive = false
    var action: (() -> Void)?
}

// MARK: - Views

/// A big settings row: its symbol, title and explanation, and how it stands at the end: a
/// checkmark, a switch, a status. Focused, it lifts onto the lens's glass.
private struct TheatreSettingRow: View {
    let row: SettingsRow
    /// Nil for rows that only show something.
    let focusID: TheatreFocusID?

    @Environment(TheatreModel.self) private var model

    private var isFocused: Bool { model.shows(focusID) }

    var body: some View {
        let content = HStack(spacing: Spacing.large) {
            leading
                .frame(width: Theatre.songRowArtwork, height: Theatre.songRowArtwork)
            VStack(alignment: .leading, spacing: Spacing.xxSmall) {
                Text(row.title)
                    .font(Typography.theatreTileTitle)
                    .foregroundStyle(row.isDestructive ? Palette.destructive : Palette.onPlayer)
                if let detail = row.detail {
                    Text(detail)
                        .font(Typography.theatreTileSubtitle)
                        .opacity(Opacity.secondaryOnMedia)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: Spacing.medium)
            trailing
        }
        .foregroundStyle(Palette.onPlayer)
        .padding(.horizontal, Spacing.large)
        .padding(.vertical, Spacing.medium)
        .modifier(TheatreLensReporter<TheatreSheenLensKey>(id: focusID, shape: .row, isFocused: isFocused))
        .scaleEffect(isFocused ? Theatre.focusedRowScale : 1)
        .opacity(row.isEnabled ? Opacity.opaque : Opacity.unavailable)
        .animation(Theatre.focusSpring, value: isFocused)
        .theatreEdgeBlur()

        if let focusID, let action = row.action {
            content
                .theatreFocusable(focusID, lens: nil) { _ in action() }
                .accessibilityElement(children: .combine)
        } else {
            // A row with nothing to do, like one that's unavailable, isn't focusable, which
            // is what flies the others in; it flies in with them all the same.
            content
                .theatreFeather()
                .accessibilityElement(children: .combine)
        }
    }

    @ViewBuilder private var leading: some View {
        if let url = row.artworkURL {
            ArtworkView(url: url, size: Theatre.songRowArtwork, placeholderSymbol: row.systemImage)
                .clipShape(.circle)
        } else {
            Image(systemName: row.systemImage)
                .font(Typography.theatreControl)
        }
    }

    @ViewBuilder private var trailing: some View {
        switch row.kind {
        case .check(let isChosen):
            Image(systemName: isChosen ? "checkmark.circle.fill" : "circle")
                .font(Typography.theatreControl)
                .opacity(isChosen ? Opacity.opaque : Opacity.inactive)
                .contentTransition(.symbolEffect(.replace))
                .accessibilityAddTraits(isChosen ? .isSelected : [])
        case .toggle(let isOn):
            TheatreSwitch(isOn: isOn)
        case .configured(let isConfigured):
            status(isConfigured ? "Configured" : "Missing", isGood: isConfigured)
        case .status(let isGood):
            Image(systemName: isGood ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                .font(Typography.theatreControl)
                .foregroundStyle(isGood ? Palette.success : Palette.warning)
        case .arrow:
            Image(systemName: "chevron.right")
                .font(Typography.theatreSmallControl)
                .opacity(Opacity.secondaryOnMedia)
        case .external:
            Image(systemName: "arrow.up.right")
                .font(Typography.theatreSmallControl)
                .opacity(Opacity.secondaryOnMedia)
        case .progress:
            TheatreSpinner(side: Theatre.smallSpinnerSide)
        case .button, .plain, .swatches:
            EmptyView()
        }
    }

    private func status(_ title: LocalizedStringKey, isGood: Bool) -> some View {
        HStack(spacing: Spacing.xSmall) {
            Image(systemName: isGood ? "checkmark.circle.fill" : "xmark.circle.fill")
            Text(title)
        }
        .font(Typography.theatreTileSubtitle)
        .foregroundStyle(isGood ? Palette.success : Palette.warning)
    }
}

/// A switch drawn for Theatre Mode: white and full when on, a faint track when off. The knob
/// stretches like a drop as it slides across, and settles round.
private struct TheatreSwitch: View {
    let isOn: Bool

    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled

    private var knobSide: CGFloat { Theatre.switchHeight - Theatre.switchKnobInset * 2 }

    var body: some View {
        Capsule()
            .fill(isOn ? Palette.theatreAccent : .white.opacity(Opacity.switchSelection))
            .frame(width: Theatre.switchWidth, height: Theatre.switchHeight)
            .overlay(alignment: isOn ? .trailing : .leading) {
                let side = knobSide
                Capsule()
                    .fill(isOn ? Palette.onTheatreAccent : Palette.onPlayer)
                    .keyframeAnimator(initialValue: CGFloat(1), trigger: isReduceMotionEnabled ? false : isOn) { knob, stretch in
                        knob.frame(width: side * stretch, height: side)
                    } keyframes: { _ in
                        CubicKeyframe(Theatre.Glass.knobStretch, duration: Theatre.Glass.knobStretchDuration)
                        SpringKeyframe(1, duration: Theatre.Glass.knobSettle, spring: .bouncy)
                    }
                    .padding(Theatre.switchKnobInset)
            }
            .animation(Theatre.focusSpring, value: isOn)
            .accessibilityValue(isOn ? Text("On") : Text("Off"))
    }
}

/// One app color. Chosen, it wears a ring and a checkmark; focused, it grows in a pool of the
/// lens's glass.
private struct TheatreSwatch: View {
    let accent: AppAccent
    let isSelected: Bool
    let focusID: TheatreFocusID
    let choose: () -> Void

    @Environment(TheatreModel.self) private var model

    private var isFocused: Bool { model.shows(focusID) }

    var body: some View {
        Circle()
            .fill(accent.color)
            .frame(width: Theatre.swatchSide, height: Theatre.swatchSide)
            .overlay {
                if isSelected {
                    Image(systemName: "checkmark")
                        .font(Typography.theatreSmallControl)
                        .foregroundStyle(Palette.onBrand)
                }
            }
            .padding(Layout.colorSwatchRingGap)
            .overlay {
                Circle()
                    .strokeBorder(Palette.theatreAccent, lineWidth: Theatre.focusRingWidth)
                    .opacity(isSelected ? Opacity.opaque : Opacity.hidden)
            }
            .theatreSheenLens(focusID, shape: .control)
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .animation(Theatre.focusSpring, value: isFocused)
            .theatreFocusable(focusID, lens: nil) { _ in choose() }
            .accessibilityLabel(Text(accent.name))
            .accessibilityAddTraits(isSelected ? .isSelected : [])
    }
}
#endif
