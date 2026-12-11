#if os(macOS)
import SwiftUI

/// Theatre Mode: the whole window becomes a lean-back, console-style Cadence, without going
/// full screen. Home's shelves as big tiles and a stage for the song playing, over the
/// artwork's colors drifting behind everything. The arrows move a glowing focus, Return plays,
/// Esc steps back, and Space still plays and pauses. The pointer works too: hovering moves the
/// focus and clicking plays.
struct TheatreView: View {
    @Environment(AppRouter.self) private var router
    @Environment(PlayerController.self) private var player
    @Environment(\.accessibilityReduceMotion) private var isReduceMotionEnabled
    @State private var model = TheatreModel()
    @FocusState private var hasKeyFocus: Bool
    @Namespace private var artworkNamespace

    private var screen: TheatreScreen { router.theatreScreen }

    /// The stage puts its controls, the top bar and the pointer away while music plays untouched.
    private var isQuiet: Bool { model.isIdle && screen == .stage && player.isPlaying }

    var body: some View {
        GeometryReader { proxy in
            let size = proxy.size
            ZStack(alignment: .top) {
                backdrop
                    .cascade(step: 0)
                screenContent(size: size)
                TheatreTopBar(isQuiet: isQuiet)
                    .opacity(model.hasArrived && !isQuiet ? Opacity.opaque : Opacity.hidden)
                    .offset(y: model.hasArrived || isReduceMotionEnabled ? 0 : Theatre.topBarDrop)
                    .animation(Theatre.enter, value: model.hasArrived)
                    .animation(Theatre.enter, value: isQuiet)
            }
            .frame(width: size.width, height: size.height)
        }
        .ignoresSafeArea()
        .environment(model)
        .environment(\.colorScheme, .dark)
        .background(TheatreWindowChrome(showsButtons: model.isChromeRevealed && !isQuiet))
        .toolbar(removing: .title)
        .toolbarVisibility(.hidden, for: .windowToolbar)
        .focusable()
        .focusEffectDisabled()
        .focused($hasKeyFocus)
        .onKeyPress(keys: [.upArrow, .downArrow, .leftArrow, .rightArrow], phases: [.down, .repeat]) { press in
            guard press.modifiers.isDisjoint(with: [.command, .option, .control]), let move = TheatreMove(press.key) else {
                return .ignored
            }
            model.keyPressed()
            if let seek = model.move(move, on: screen) {
                let step = seek == .left ? -Theatre.seekStep : Theatre.seekStep
                player.seek(to: min(max(player.currentTime + step, 0), max(player.duration, 0)))
            }
            return .handled
        }
        .onKeyPress(.return, phases: .down) { press in
            model.keyPressed()
            model.activate(isShuffled: press.modifiers.contains(.shift))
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
            if case .screen(let target) = activation?.target { show(target) }
        }
        .onChange(of: screen) { _, screen in
            model.screenDidChange(to: screen)
            model.noteActivity()
        }
        .onChange(of: isQuiet) { _, isQuiet in
            if isQuiet { NSCursor.setHiddenUntilMouseMoves(true) }
        }
        .onChange(of: hasKeyFocus) { _, hasFocus in
            // Clicking a tile or a control mustn't leave the arrows with nothing to move.
            if !hasFocus { hasKeyFocus = true }
        }
        .task(id: model.activity) {
            try? await Task.sleep(for: Theatre.idleDelay)
            guard !Task.isCancelled else { return }
            model.becameIdle()
        }
        .onAppear {
            hasKeyFocus = true
            // Home's first tile takes the focus as its shelves arrive (see `TheatreModel.shelves`).
            if screen == .stage { model.setFocus(model.defaultFocus(on: .stage)) }
            model.hasArrived = true
        }
    }

    // MARK: Backdrop

    private var backdropURL: URL? {
        switch screen {
        case .home: model.homeBackdropURL
        case .stage: player.currentTrack.flatMap { $0.largeArtworkURL ?? $0.artworkURL }
        }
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

    // MARK: Screens

    /// Home and the stage trade places: Home's shelves sink away as the stage rises, and the
    /// artwork of the tile that started the song grows into the stage's.
    @ViewBuilder private func screenContent(size: CGSize) -> some View {
        ZStack {
            switch screen {
            case .home:
                TheatreHomeView(size: size, artworkNamespace: artworkNamespace)
                    .transition(homeTransition)
            case .stage:
                TheatreStageView(size: size, artworkNamespace: artworkNamespace, isQuiet: isQuiet)
                    .transition(stageTransition)
            }
        }
        .animation(Theatre.screenChange, value: screen)
    }

    private var homeTransition: AnyTransition {
        isReduceMotionEnabled ? .opacity : .opacity.combined(with: .offset(y: Theatre.cascadeOffset * 2))
    }

    private var stageTransition: AnyTransition {
        isReduceMotionEnabled ? .opacity : .opacity.combined(with: .scale(scale: Theatre.arriveScale))
    }

    private func show(_ target: TheatreScreen) {
        router.theatreScreen = target
    }

    /// Esc: from the stage back to Home, and from Home out of Theatre Mode.
    private func goBack() {
        switch screen {
        case .stage: router.theatreScreen = .home
        case .home: router.exitTheatre()
        }
    }
}

/// Theatre Mode's top bar: the wordmark, Home and Now Playing, and the song playing, the
/// time and how to leave.
private struct TheatreTopBar: View {
    let isQuiet: Bool

    @Environment(AppRouter.self) private var router
    @Environment(PlayerController.self) private var player
    @Environment(TheatreModel.self) private var model
    @Namespace private var selection

    var body: some View {
        ZStack {
            HStack(spacing: Spacing.large) {
                Text("Cadence")
                    .font(Typography.theatreWordmark)
                    .foregroundStyle(Palette.onPlayer)
                Spacer()
                if router.theatreScreen == .home, let track = player.currentTrack {
                    nowPlayingChip(track)
                        .transition(.opacity.combined(with: .scale))
                }
                TimelineView(.everyMinute) { context in
                    Text(context.date, format: .dateTime.hour().minute())
                        .font(Typography.theatreTopBar)
                        .monospacedDigit()
                        .foregroundStyle(Palette.onPlayer)
                }
                TheatreKeyHint(key: "esc", label: router.theatreScreen == .stage ? "Back" : "Exit")
            }
            screenPicker
        }
        .animation(Motion.standard, value: router.theatreScreen)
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

    private var screenPicker: some View {
        HStack(spacing: Theatre.topBarItemSpacing) {
            pill(.home, title: "Home", symbol: "house.fill")
            pill(.stage, title: "Now Playing", symbol: "play.circle.fill")
        }
        .padding(Theatre.topBarItemSpacing)
        .glassEffect(.regular, in: .capsule)
    }

    private func pill(_ screen: TheatreScreen, title: LocalizedStringKey, symbol: String) -> some View {
        let isSelected = router.theatreScreen == screen
        let isFocused = model.focus == .screen(screen)
        return Label(title, systemImage: symbol)
            .font(Typography.theatreTopBar)
            .foregroundStyle(Palette.onPlayer)
            .padding(.horizontal, Spacing.large)
            .padding(.vertical, Spacing.small)
            .background {
                if isSelected {
                    Capsule()
                        .fill(.white.opacity(Opacity.switchSelection))
                        .matchedGeometryEffect(id: "selection", in: selection)
                }
            }
            .overlay {
                Capsule()
                    .strokeBorder(Palette.brand, lineWidth: Theatre.focusRingWidth)
                    .opacity(isFocused ? Opacity.opaque : Opacity.hidden)
            }
            .scaleEffect(isFocused ? Theatre.focusedControlScale : 1)
            .animation(Theatre.focusSpring, value: isFocused)
            .contentShape(.capsule)
            .onContinuousHover { phase in
                if case .active = phase, model.isPointing {
                    model.setFocus(.screen(screen), byKeyboard: false)
                }
            }
            .onTapGesture { model.activate(.screen(screen)) }
            .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
    }

    private func nowPlayingChip(_ track: Track) -> some View {
        HStack(spacing: Spacing.small) {
            ArtworkView(url: track.artworkURL ?? track.largeArtworkURL, size: Theatre.chipArtwork, cornerRadius: Radius.small)
            Text(track.title)
                .font(Typography.theatreTileSubtitle)
                .lineLimit(1)
                .frame(maxWidth: Theatre.chipTitleMaxWidth, alignment: .leading)
            Image(systemName: "waveform")
                .font(Typography.theatreKeycap)
                .symbolEffect(.variableColor.iterative, isActive: player.isPlaying)
        }
        .foregroundStyle(Palette.onPlayer)
        .padding(.leading, Spacing.xSmall)
        .padding(.trailing, Spacing.medium)
        .padding(.vertical, Spacing.xSmall)
        .glassEffect(.regular.interactive(), in: .capsule)
        .contentShape(.capsule)
        .onTapGesture { model.activate(.screen(.stage)) }
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isButton)
        .accessibilityHint("Shows the song playing")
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
