import SwiftUI

/// Spacing scale for padding, stack spacing and insets.
enum Spacing {
    static let none: CGFloat = 0
    static let xxSmall: CGFloat = 2
    static let xSmall: CGFloat = 4
    static let small: CGFloat = 8
    static let medium: CGFloat = 12
    static let large: CGFloat = 16
    static let xLarge: CGFloat = 24
    static let xxLarge: CGFloat = 32
    static let xxxLarge: CGFloat = 48
}

/// Corner radii for rounded rectangles.
enum Radius {
    static let none: CGFloat = 0
    static let small: CGFloat = 6
    static let medium: CGFloat = 12
    static let large: CGFloat = 20
    static let xLarge: CGFloat = 32
}

/// Fixed icon dimensions for decorative symbols.
enum IconSize {
    /// The download mark beside a song row's duration.
    static let downloadBadge: CGFloat = 14
    static let downloadRingWidth: CGFloat = 2
    static let large: CGFloat = 32
    static let xLarge: CGFloat = 56
    static let hero: CGFloat = 96
    /// Now Playing's Play and Pause, large and frameless like Apple Music's.
    static let transportPrimary: CGFloat = 44
    static let transportSecondary: CGFloat = 30
}

/// Square artwork sizes.
enum ArtworkSize {
    static let mini: CGFloat = 32
    /// The song's artwork in the Mac player bar.
    static let playerBar: CGFloat = 40
    static let row: CGFloat = 52
    static let card: CGFloat = 156
    /// Cards in regular-width windows, like iPad, where people view the screen from further away.
    static let cardLarge: CGFloat = 196
    static let header: CGFloat = 220
    /// The latest release card on an artist's page, and Home's newest addition.
    static let latestRelease: CGFloat = 96
    /// Home's playlist shortcut tiles.
    static let quickTile: CGFloat = 56
}

/// Minimum hit areas for tappable controls.
enum TouchTarget {
    static let minimum: CGFloat = 44
    static let secondary: CGFloat = 56
    static let primary: CGFloat = 76
}

enum Layout {
    /// YouTube API Services policy: the embedded player viewport must be at least 200×200.
    static let playerMinimumSide: CGFloat = 200
    static let videoAspectRatio: CGFloat = 16.0 / 9.0
    /// How small the video gets as Up Next scrolls beneath it, so more songs fit. This goes
    /// below `playerMinimumSide`, which YouTube's policy asks for.
    static let collapsedVideoScale: CGFloat = 0.5
    /// The off-screen spot the YouTube player waits in while Now Playing is closed.
    static let hiddenPlayerSide: CGFloat = 1
    /// Artwork eases back to this size while paused, as in Apple Music.
    static let pausedArtworkScale: CGFloat = 0.85
    /// Full-bleed Now Playing artwork is as tall as it is wide, but never takes more than this
    /// share of the screen, so the controls stay in view on short screens.
    static let immersiveArtworkMaxHeightFraction: CGFloat = 0.55
    /// The bottom share of full-bleed artwork that fades into the backdrop.
    static let immersiveArtworkFadeFraction: CGFloat = 0.35
    /// The artwork gives up height so the controls fit, down to this share of Now Playing.
    static let immersiveArtworkMinHeightFraction: CGFloat = 0.25
    /// Fits a two-digit chart position so every row's artwork lines up.
    static let chartRankWidth: CGFloat = 28
    /// Album track numbers line up the same way.
    static let trackNumberWidth: CGFloat = chartRankWidth
    /// Height of the soft fade at the top and bottom of the lyrics.
    static let lyricsEdgeFade: CGFloat = 48
    /// Generous gaps between synced lyric lines, so each stands on its own, as in Apple Music.
    static let lyricsLineSpacing: CGFloat = Spacing.xxxLarge
    /// Where the line being sung sits, as a fraction of the lyrics' height: near the top, like
    /// Apple Music, so upcoming lines get most of the room.
    static let lyricsFocus: CGFloat = 0.25
    /// Upcoming lines fade out over this fraction of the lyrics' height.
    static let lyricsBottomFadeFraction: CGFloat = 0.3
    /// Height of the fade where Now Playing's scrolling content meets the video.
    static let scrollEdgeFade: CGFloat = 32
    static let readableContentWidth: CGFloat = 560
    /// Narrowest column in song grids, so iPhone keeps one column and wide iPad windows get several.
    static let trackGridMinColumnWidth: CGFloat = 320
    /// The playlist's artwork and actions beside its songs in regular-width windows.
    static let detailHeaderColumnWidth: CGFloat = 340
    /// An artist's header is as tall as the page is wide, up to this share of its height.
    static let artistHeaderMaxHeightFraction: CGFloat = 0.5
    /// Home's hero is as tall as the page is wide, up to this share of its height.
    static let homeHeroMaxHeightFraction: CGFloat = 0.7
    /// Where the hero's sharp artwork starts and finishes fading into its blurred copy, as
    /// fractions of the hero's height.
    static let heroSharpFadeStart: CGFloat = 0.55
    static let heroSharpFadeEnd: CGFloat = 1
    /// Where the darkening behind the hero's greeting is strongest, as a fraction of its height.
    static let heroScrimPeak: CGFloat = 0.75
    /// How far the page's sheet rises over the bottom of a hero: its corner radius, so the
    /// corners curve over the artwork.
    static let heroSheetOverlap: CGFloat = Radius.xLarge
    /// How much a parallax hero's artwork holds back as the page scrolls: at 0.5 it moves at
    /// half the page's speed, so the sheet below slides up over it.
    static let heroParallaxRate: CGFloat = 0.5
    /// About how far a Mac window's toolbar reaches down from the top edge: a hero is over it
    /// until its sheet rises this far.
    static let heroToolbarClearance: CGFloat = 60
    /// How far Home is pulled down before it refreshes, about where the system's own does.
    static let pullToRefreshDistance: CGFloat = 110
    /// How far a hero's blurred backdrop reaches above it: more than any pull-down, refresh
    /// included, so the top of the screen is never uncovered.
    static let heroPullCoverHeight: CGFloat = 1_000
    /// Home's playlist shortcuts: as many across as fit at this width.
    static let quickTileMinWidth: CGFloat = 160
    /// Songs swiped through in columns, like Apple Music's Top Songs: four to a column.
    static let songColumnRows = 4
    /// How many songs an artist's Top Songs and Discover's Trending show before See All.
    static let songColumnsShown = 20
    /// Discover's genre tiles: as many across as fit at this width.
    static let genreTileMinWidth: CGFloat = 160
    static let genreTileHeight: CGFloat = 96
    /// How much of the next column or card shows, so a row clearly scrolls.
    static let carouselPeek: CGFloat = 32
    /// Song columns in regular-width windows, where several fit side by side.
    static let wideSongColumnWidth: CGFloat = 360
    /// The Now Playing panel beside the app on the Mac.
    static let nowPlayingPanelWidth: CGFloat = 380
    /// Wide full-screen Now Playing's column of artwork and controls: alone in the middle, or
    /// beside the lyrics or Up Next, as on iPad's Apple Music.
    static let nowPlayingSoloColumnWidth: CGFloat = 560
    static let nowPlayingSideColumnWidth: CGFloat = 440
    /// The narrowest the lyrics or Up Next get beside that column.
    static let nowPlayingSidePanelMinWidth: CGFloat = 260
    /// Below this width, full-screen Now Playing uses the iPhone layout: the column, the gap,
    /// the narrowest panel and the margins either side.
    static let nowPlayingWideMinWidth: CGFloat =
        nowPlayingSideColumnWidth + Spacing.xxxLarge + nowPlayingSidePanelMinWidth + Spacing.xxLarge * 2
    /// The Mac window fits the sidebar, the player bar at its narrowest and the Now Playing panel.
    static let macWindowMinWidth: CGFloat = 1_040
    static let macWindowMinHeight: CGFloat = 640
    static let macWindowDefaultWidth: CGFloat = 1_280
    static let macWindowDefaultHeight: CGFloat = 820
    static let macSettingsWidth: CGFloat = 520
    static let macSettingsHeight: CGFloat = 640
    /// The "Add to Playlist" sheet on the Mac: tall enough for the song and several playlists.
    static let macPlaylistSheetWidth: CGFloat = 440
    static let macPlaylistSheetHeight: CGFloat = 520
    /// The Mac's floating player bar, like Apple Music's.
    static let macPlayerBarHeight: CGFloat = 56
    /// The song in the middle of the Mac player bar, at most; it narrows with the window, and
    /// Shuffle and Repeat step aside before it gets narrower than the minimum.
    static let macDisplayWidth: CGFloat = 400
    static let macDisplayMinWidth: CGFloat = 200
    /// The least room the Mac player bar's song title and progress get; narrower, only the
    /// artwork shows.
    static let macDisplayTextMinWidth: CGFloat = 120
    /// The Mac player bar's buttons once it's too narrow for them at full width, squeezed
    /// together so the song's title and progress keep their room.
    static let macCompactBarButtonWidth: CGFloat = 30
    static let displayProgressHeight: CGFloat = 3
    /// The progress bar is thin, but takes clicks a little above and below it.
    static let displayProgressHitHeight: CGFloat = 8
    static let macVolumeSliderWidth: CGFloat = 96
    static let buttonMaxWidth: CGFloat = 320
    static let stateMinimumHeight: CGFloat = 320
    static let placeholderSymbolScale: CGFloat = 0.4
    static let cardTitleLineLimit = 2
    /// Now Playing's scrubber is a thin bar that thickens while dragged, like Apple Music's.
    static let scrubberHeight: CGFloat = 6
    static let scrubberActiveHeight: CGFloat = 12
    /// The scrubber takes touches a little above and below the bar.
    static let scrubberHitHeight: CGFloat = 28
    /// The handle at the top of Now Playing, the system grabber's size.
    static let grabberWidth: CGFloat = 36
    static let grabberHeight: CGFloat = 5
    /// The handle takes taps across a wider strip than it draws.
    static let grabberHitWidth: CGFloat = 88
    /// Up Next fades out over this much at an edge with more songs past it.
    static let queueEdgeFade: CGFloat = 32
    /// Lyrics, AirPlay and Up Next along the bottom of Now Playing: grouped toward the middle,
    /// like Apple Music's, rather than pushed to the edges.
    static let nowPlayingAccessorySide: CGFloat = 50
    static let nowPlayingAccessorySpacing: CGFloat = 52
    /// The system draws the AirPlay icon at a fixed size; this brings it up to match the others.
    static let airPlayIconScale: CGFloat = 1.15
    /// The strip along the bottom of the lyrics that brings hidden controls back when tapped.
    static let controlsRevealHeight: CGFloat = 160
    /// The star and ⋯ beside the song in Now Playing, as small as Apple Music's.
    static let headerIconSide: CGFloat = 32
    /// Now Playing's frameless buttons shrink slightly while pressed.
    static let pressedControlScale: CGFloat = 0.88
    /// The app color swatches in Settings, and the ring around the chosen one.
    static let colorSwatchSide: CGFloat = 32
    static let colorSwatchRingGap: CGFloat = 4
    static let colorSwatchRingWidth: CGFloat = 2
    static let stepIndicatorDot: CGFloat = 8
    static let stepIndicatorActiveWidth: CGFloat = 24
}

nonisolated enum Opacity {
    static let hidden: Double = 0
    static let opaque: Double = 1
    static let inactive: Double = 0.3
    /// Options that can't be chosen yet.
    static let unavailable: Double = 0.5
    /// Nearly invisible but still rendered, so WebKit keeps the hidden player running.
    static let hiddenPlayer: Double = 0.01
    /// Lyric lines that aren't being sung right now.
    static let inactiveLyric: Double = 0.35
    /// Words on the current line that the sweep hasn't reached yet.
    static let unsungLyric: Double = 0.55
    static let tint: Double = 0.25
    static let scrim: Double = 0.6
    /// Secondary text drawn over video or artwork.
    static let secondaryOnMedia: Double = 0.85
    static let shadow: Double = 0.18
    /// The translucent circles and capsules behind Now Playing's buttons.
    static let controlFill: Double = 0.14
    /// The chosen side of the Song and Video switch, on its glass.
    static let switchSelection: Double = 0.22
    /// Darkens Now Playing's artwork-colored background so white text stays readable.
    static let backdropDim: Double = 0.3
    /// The large symbol tucked into a genre tile's corner.
    static let genreSymbol: Double = 0.35
}

enum Elevation {
    static let shadowRadius: CGFloat = 24
    static let shadowOffsetY: CGFloat = 10
}

/// How the lyrics move when they advance to the next line.
enum LyricMotion {
    /// Each line follows the one above it this much later, so the lyrics move as a chain.
    static let followDelayPerLine: TimeInterval = 0.05
    /// Lines further below the sung one than this all share the last delay.
    static let maxTrailingLines = 5
    /// A soft spring with a touch of overshoot, like Apple Music's lyrics.
    static let followSpring = Spring(mass: 0.9, stiffness: 90, damping: 15)
    /// Width of the soft edge between sung and unsung text, in glyphs.
    static let sweepEdgeGlyphs: Double = 3
}

/// Now Playing's background, like Apple Music's: the artwork's colors drifting slowly behind
/// the blur while music plays, rather than reacting to the sound.
enum LivingBackdrop {
    /// Zoomed in past the screen's edges, so the drifting layers never show a corner.
    static let baseScale: CGFloat = 1.6
    /// One full turn of the back layer, and of the front layer the other way.
    static let backTurn: TimeInterval = 90
    static let frontTurn: TimeInterval = 70
    /// How far the front layer wanders from the center, as a share of the size, and how long
    /// one loop of its wandering takes.
    static let wander: CGFloat = 0.12
    static let wanderPeriod: TimeInterval = 40
    /// The front layer, a mirrored copy of the artwork, lets the back one show through.
    static let frontOpacity: Double = 0.65
    /// A slow breath: the whole background swells this much and back.
    static let breath: CGFloat = 0.04
    static let breathPeriod: TimeInterval = 9
    /// Redrawn up to this often: the motion is slow, and the blur is costly to redraw.
    static let frameInterval: TimeInterval = 1.0 / 30
}

/// Theatre Mode on the Mac: a lean-back, console-style Cadence that fills the window, read
/// from further away. Bigger artwork, bigger type, and a glowing focus moved with the arrows.
enum Theatre {
    // MARK: Layout

    /// The margin down each side of the window.
    static let edgeMargin: CGFloat = 64
    /// The top bar's distance from the window's top edge, clear of the traffic lights' row.
    static let topBarInset: CGFloat = 20
    /// The top bar's distance from each side of the window: nearer the edges than the pages,
    /// leaving more room between its ends for the sections and the song's chip.
    static let topBarEdgeMargin: CGFloat = 24
    /// The window's traffic lights, sitting in the top bar at its start: from one light to
    /// the next, and the room the three take.
    static let windowButtonPitch: CGFloat = 20
    static let windowButtonsWidth: CGFloat = windowButtonPitch * 2 + 14
    static let topBarItemSpacing: CGFloat = 6
    /// The pointer rests on a section tab this long before it grows, widening the bar.
    static let tabGrowthDwell: Double = 0.15
    /// How tall the top bar's pills are, sections and all; Settings and Back are circles this wide.
    static let topBarPillHeight: CGFloat = 34
    /// The hero takes this much of the window's height above the shelves.
    static let heroHeightFraction: CGFloat = 0.42
    static let heroTextMaxWidth: CGFloat = 720
    /// A shelf's tiles are this share of the window's height, within the limits below.
    static let tileHeightFraction: CGFloat = 0.22
    static let tileMinSide: CGFloat = 140
    static let tileMaxSide: CGFloat = 260
    static let tileSpacing: CGFloat = 28
    static let tileCornerRadius: CGFloat = 18
    static let tileTitleSpacing: CGFloat = 10
    static let shelfSpacing: CGFloat = 28
    static let shelfTitleSpacing: CGFloat = 14
    /// The strip at the top holding the top bar. Home scrolls up under it, blurring
    /// progressively toward the window's top edge.
    static let topBarHeight: CGFloat = 96
    /// The darkening under the top bar reaches this far down, past the bar's bottom.
    static let topBlurHeight: CGFloat = 140
    /// How blurred content gets as it scrolls up under the top bar: sharp at the bar's bottom,
    /// fully blurred this close to the window's top edge.
    static let topBlurRadius: CGFloat = 14
    static let topBlurFullDepth: CGFloat = 16
    /// How dark it gets along the top edge, so the bar reads over bright artwork.
    static let topBlurDim: Double = 0.25
    /// The hero is gone once it has scrolled this share of its height under the top bar, and
    /// it drifts up this much faster than the page as it goes.
    static let heroFadeDistanceFraction: CGFloat = 0.5
    static let heroScrollDrift: CGFloat = 0.4
    /// The hero's fade is worked out in this many steps rather than on every frame.
    static let heroFadeSteps: Double = 20
    /// The small capitals over the hero's title, spaced out.
    static let eyebrowTracking: CGFloat = 1.5
    /// Room above and below a shelf's tiles, so a focused one grows without being clipped.
    static let shelfFocusRoom: CGFloat = 24
    /// Placeholder tiles shown while a shelf loads, pulsing, with a bar for a title.
    static let placeholderTiles = 6
    static let placeholderTitleFraction: CGFloat = 0.6
    static let placeholderPulse: Animation = .easeInOut(duration: 0.9).repeatForever(autoreverses: true)
    /// Songs per track shelf.
    static let shelfLimit = 20
    /// The stage's artwork fills the height above the dock, and this much of it beside the
    /// lyrics or Up Next.
    static let stageCompactArtworkScale: CGFloat = 0.62
    /// The most of the window's width the stage's artwork takes.
    static let stageArtworkMaxWidthFraction: CGFloat = 0.42
    /// The music video may run a little wider than artwork would.
    static let stageVideoMaxWidthFraction: CGFloat = 0.5
    static let lyricsFadeLength: CGFloat = 48
    /// Room above the stage for the top bar.
    static let stageTopClearance: CGFloat = topBarHeight + 8
    static let stageColumnMaxWidth: CGFloat = 560
    static let stageSpacing: CGFloat = 56
    static let stageCornerRadius: CGFloat = 24
    // Now Playing's dock: every control on one slab of glass along the bottom.
    static let dockMaxWidth: CGFloat = 1120
    static let dockCornerRadius: CGFloat = 34
    static let dockHorizontalPadding: CGFloat = 28
    static let dockVerticalPadding: CGFloat = 20
    static let dockRowSpacing: CGFloat = 14
    /// Between the stage above and the dock, and the dock and the window's bottom edge.
    static let dockGap: CGFloat = 36
    static let dockBottomMargin: CGFloat = 32
    static let dockVolumeWidth: CGFloat = 170
    static let dockTimeWidth: CGFloat = 52
    static let stageControlSide: CGFloat = 48
    static let stagePrimaryControlSide: CGFloat = 64
    static let stageControlSpacing: CGFloat = 10
    /// Between the dock's groups of controls: the song's, the playback buttons, the rest.
    static let dockGroupSpacing: CGFloat = 32
    static let progressHeight: CGFloat = 6
    static let focusedProgressHeight: CGFloat = 12
    /// How far ← and → move through the song while the progress bar is focused.
    static let seekStep: TimeInterval = 10
    /// How far ← and → turn the volume.
    static let volumeStep: Double = 0.1
    static let nextUpArtwork: CGFloat = 48
    static let chipTitleMaxWidth: CGFloat = 220
    // Song lists
    /// A song list's header column: a share of the window's width, within these bounds.
    static let listHeaderWidthFraction: CGFloat = 0.3
    static let listHeaderMinWidth: CGFloat = 280
    static let listHeaderMaxWidth: CGFloat = 420
    /// The header's artwork, at most this share of the window's height.
    static let listArtworkHeightFraction: CGFloat = 0.36
    static let songRowArtwork: CGFloat = 44
    /// Room beside a list's rows, inside its scroll view, for a focused row to grow and glow
    /// into without being clipped.
    static let rowFocusRoom: CGFloat = 24

    // Settings
    static let settingsIconSide: CGFloat = 120
    static let switchWidth: CGFloat = 52
    static let switchHeight: CGFloat = 30
    static let switchKnobInset: CGFloat = 3
    static let swatchSide: CGFloat = 36

    /// The More menu's pane.
    static let menuWidth: CGFloat = 420
    /// Rows scrolling behind a menu's header or hints start to blur and fade this far before
    /// them (inside the room rows keep from them at rest, so those stay sharp), and are gone
    /// altogether this far behind, so the header and hints over them stay clean.
    static let scrollEdgeClearInset: CGFloat = 12
    static let scrollEdgeBlurReach: CGFloat = 28
    static let scrollEdgeDim: CGFloat = 1
    /// How far behind a menu's header or hints a row may reach and still count as clear.
    static let menuClearSlack: CGFloat = 4
    /// Room around the menu's rows for its sheen to swell into.
    static let menuFocusRoom: CGFloat = 16
    /// Theatre Mode's spinner: its sizes, how thick its arc is for its size, how much of a
    /// circle the arc is, and how long one turn takes.
    static let spinnerSide: CGFloat = 36
    static let smallSpinnerSide: CGFloat = 16
    static let spinnerLineFraction: CGFloat = 0.1
    static let spinnerArc: CGFloat = 0.72
    static let spinnerTurn: TimeInterval = 0.9
    /// The menu's rows scroll once it would be taller than this share of the window's height.
    static let menuHeightFraction: CGFloat = 0.75
    /// A focused row in a list or menu grows a little, as tiles do.
    static let focusedRowScale: CGFloat = 1.02
    static let equalizerSide: CGFloat = 26

    // MARK: Focus

    /// A focused tile grows this much and lifts on a deep shadow, framed by the glass lens.
    static let focusScale: CGFloat = 1.1
    static let focusedControlScale: CGFloat = 1.12
    /// The ring around the app color that's chosen.
    static let focusRingWidth: CGFloat = 3
    static let focusShadowRadius: CGFloat = 30
    static let focusShadowOffsetY: CGFloat = 18
    /// Tiles beside the focused one step back a little.
    static let unfocusedOpacity: Double = 0.72
    /// Moving the pointer counts as pointing for this long, so content scrolling under a still
    /// pointer never steals the focus from the keyboard.
    static let pointerGrace: TimeInterval = 0.6
    /// How long after a list last scrolled hovering starts moving the focus again.
    static let scrollHoverPause: TimeInterval = 0.2
    /// How long the pointer rests over nothing before the focus's highlight goes away.
    static let focusHideDelay: Duration = .milliseconds(250)

    // MARK: Motion

    /// The whole of Theatre Mode arriving and leaving.
    static let enter: Animation = .spring(duration: 0.7, bounce: 0.12)
    /// Focus springs between tiles with a little life in it.
    static let focusSpring: Animation = .spring(duration: 0.35, bounce: 0.28)
    /// Home and the stage trading places, and the stage's artwork gliding.
    static let screenChange: Animation = .spring(duration: 0.6, bounce: 0.14)
    /// The backdrop and hero follow the focus, softly, once it rests.
    static let backdropCrossfade: Animation = .easeInOut(duration: 0.8)
    static let heroChange: Animation = .spring(duration: 0.45, bounce: 0.1)
    static let backdropFocusDelay: Duration = .milliseconds(150)
    /// The cascade as Theatre Mode arrives: each part, then each shelf, a little after the last.
    static let cascadeStep: Double = 0.06
    static let cascadeOffset: CGFloat = 36
    static let topBarDrop: CGFloat = -24
    /// The app's usual window steps back behind Theatre Mode, and Theatre Mode grows into place.
    static let recedeScale: CGFloat = 0.94
    static let recedeBlur: CGFloat = 20
    static let arriveScale: CGFloat = 1.06
    /// Pages change as on Windows Phone, item by item: the items in view of the page leaving
    /// fly off one after the other, from the bottom up, then the next page's fly in from the
    /// top down, all swinging on one hinge at the page's leading edge. Forward they travel right
    /// to left; back, left to right. Menu rows arrive like this as the menu opens.
    /// Like the classic turnstile: a gentle swing, a fade that runs with it, and no shading.
    static let featherPerspective: CGFloat = 0.35
    /// Turned away mid-swing, an item darkens this much.
    static let featherShade: Double = 0
    /// Arriving, each item swings round from edge-on, most of the way at once and then easing
    /// off over a long, slow finish, so it comes to rest gently rather than stopping...
    static let featherInAngle: Double = 90
    static let featherIn: Animation = .timingCurve(0.05, 0.95, 0.02, 1, duration: 0.25)
    /// ...while it travels this far in from the trailing side, then glides slowly the last of
    /// the way into place.
    static let featherDistance: CGFloat = 70
    static let featherSettle: Animation = .timingCurve(0.02, 0.95, 0.05, 1, duration: 0.9)
    /// It fades in with its swing: unseen while edge-on, all there well before it's flat.
    static let featherFadeIn: Animation = .easeOut(duration: 0.1)
    /// Each step of the wave this long after the last, up to this many, so a full page never
    /// drags: past it, the rest go together.
    static let featherInStep: Double = 0.035
    static let featherInMaxSteps = 12
    /// A menu's rows wait this long for its pane to grow out of what opened it, which would
    /// otherwise hide the first rows' swings.
    static let featherMenuDelay: Double = 0.12
    /// An item takes the pointer, and the highlight, this long after its swing starts.
    static let featherLiveAfter: Double = 0.12
    /// Leaving, each item swings on round to edge-on, fading as it goes, on the same swing...
    static let featherOutAngle: Double = 90
    static let featherOutSlide: CGFloat = 0
    static let featherOut: Animation = .easeIn(duration: 0.15)
    /// ...each this long after the last, up to this many steps: quicker than arriving.
    static let featherOutStep: Double = 0.015
    static let featherOutMaxSteps = 8
    /// How long the page leaving takes, all its items gone, before the next one's arrive.
    static let featherOutTotal: Double = 0.28
    /// Items appearing this long after their page or menu was due, scrolled into view, just show.
    static let featherWindow: Double = 0.5
    /// The focus lens comes back this long after a page's items start arriving.
    static let featherLensHold: Double = 0.15
    /// A page's runs are let go this long after they start.
    static let featherRunLifetime: Double = 3
    /// Sorting top to bottom, items within this much of each other count as one row.
    static let featherRowTolerance: CGFloat = 12
    /// A new song's artwork slides in from the side, growing from this size.
    static let trackChangeScale: CGFloat = 0.9
    static let trackChangeOffset: CGFloat = 120
    /// The traffic lights fading in and out.
    static let chromeFade: TimeInterval = 0.25
    /// Untouched for this long, the stage puts its controls and the pointer away.
    static let idleDelay: Duration = .seconds(4)

    // MARK: Liquid glass

    /// Theatre Mode's moving glass: the lens that flows to whatever is focused, the glass
    /// that melts together in a row of controls, and the glass that menus and panels grow
    /// out of and pages pass behind.
    /// Springy scrolling for every list, as BouncyLayout's regular style: each line follows
    /// the scroll on a spring, looser the further it is from the pointer.
    nonisolated enum ScrollTrail {
        /// Lines this share of the scroll view's length from the pointer or further follow on
        /// the loosest spring; nearer ones, on one that much tighter.
        static let resistanceReach: CGFloat = 0.8
        /// The loosest spring, quick and all but unbouncing, so lines only just trail.
        static let response: Double = 0.2
        static let damping: Double = 0.95
        /// The tightest spring, for the line right by the pointer: it trails least, but still
        /// smooths the scroll's steps as the lines around it do, rather than showing each one.
        static let minResponse: Double = 0.1
        /// A move bigger than this in one step is a jump, not a scroll, and nothing trails.
        static let maxStep: CGFloat = 240
        /// How many spring strengths lines are grouped into, each group moved in one update.
        static let springLevels = 12
        /// Lines report where they are to the nearest this many points as they scroll past.
        static let positionStep: CGFloat = 8
    }

    nonisolated enum Glass {
        // The lens

        /// The lens's glass is tinted this much white, so it reads over dark artwork.
        static let lensTint: Double = 0.1
        /// A lens over glass that's already there (the top bar, the More menu) is a plain
        /// sheen of white instead of more glass, as bright as a picked section's.
        static let sheenOpacity: Double = Opacity.switchSelection
        /// The edge catching the light on the side the lens is heading toward.
        static let highlightOpacity: Double = 0.45
        static let highlightWidth: CGFloat = 1
        /// The glass reaches this far past a tile's artwork, framing it.
        static let tileOutset: CGFloat = 8
        /// The pool of glass a focused button or control sits in.
        static let controlOutset: CGFloat = 6
        /// The lens's spring: how long it takes to get there, and how much it wobbles on
        /// arrival (a damping fraction under 1 overshoots).
        static let lensResponse: Double = 0.42
        static let lensDamping: Double = 0.68
        /// On the move, the lens stretches along its way by this much per point a second...
        static let stretchPerSpeed: CGFloat = 0.00012
        /// ...up to this much longer, thinning across its way as it does.
        static let stretchMax: CGFloat = 0.22
        /// The speed (points a second) past which the light falls fully on the leading edge.
        static let highlightSpeed: CGFloat = 400
        /// Appearing, the lens condenses from this size, overshooting a little as it settles.
        static let condenseScale: CGFloat = 0.82
        /// A press knocks the lens in this fast (scale a second); it springs back past full
        /// size, a liquid ripple.
        static let pressKick: CGFloat = -1.1
        static let pressResponse: Double = 0.36
        static let pressDamping: Double = 0.42
        /// The ring a press sends out across the lens.
        static let rippleDuration: Double = 0.55
        static let rippleMaxScale: CGFloat = 1.12
        static let rippleOpacity: Double = 0.3
        static let rippleWidth: CGFloat = 1.5
        /// The lens fading in and out when there's nothing for it, or it's put away.
        static let lensFade: Animation = .easeOut(duration: 0.25)
        /// Below these, the lens's springs count as settled and it stops redrawing.
        static let restDistance: CGFloat = 0.25
        static let restSpeed: CGFloat = 2
        /// The same for the lens's scale, as a share of its full size.
        static let restScale: CGFloat = 0.001
        static let restScaleSpeed: CGFloat = 0.01
        /// The longest step taken at once, so a stalled frame can't fling the lens; and the
        /// size of the small steps it's broken into, which keep the springs steady.
        static let maxFrameStep: Double = 1.0 / 30
        static let springStep: Double = 1.0 / 240

        /// The top bar's drops of liquid are blurred together this much before they're cut
        /// out again, which is how close they have to come to grow a neck between them: this
        /// much on the move, from this speed (points a second) up...
        static let dropletBlur: CGFloat = 12
        static let dropletSpeed: CGFloat = 180
        /// ...and only this much at rest, too little to join neighbouring sections.
        static let dropletRestBlur: CGFloat = 1.5
        /// How far past the top bar its drops may bounce and stretch before they'd be cut off.
        static let dropletRoom: CGFloat = 48


        // Groups of glass

        /// The top bar's glass melts together at rest when closer than this: well under the
        /// space between its sections and the song's chip, so they stand apart even when a
        /// narrow window pushes them as close as they go.
        static let mergeSpacing: CGFloat = 8
        /// The Now Playing tab and the song's chip turn into each other through a drop of
        /// glass, like the Dynamic Island taking a second activity. Leaving the sections, the
        /// tab's end of their glass waits `splitPause` for the ripple's first beat, then tears
        /// off and grows into the chip in one motion on `expandSpring`, as the sections' glass
        /// closes on `splitSpring`. Glass melts across `tearSpacing` as it starts, easing back
        /// over `snapRamp`, so the neck between them thins until it snaps. The chip's content
        /// is uncovered as the glass grows over it, the tab's symbol giving way to its artwork
        /// over `contentSwap`, `contentSwapDelay` in; after `expandSettle` the chip takes over.
        /// Back to the tab, the chip shrinks into it on `expandSpring`, landing after
        /// `landing`, and the tab shows over `tabReveal`.
        static let splitPause: Double = 0.08
        /// Further than the sections and the chip ever melt, but short of the bar's other
        /// glass, across the wordmark or the clock.
        static let tearSpacing: CGFloat = 56
        /// The drop grows into the chip, or shrinks into the tab, without its edge overshooting:
        /// the chip bounces as a whole instead. The sections' glass springs closed or open.
        static let expandSpring: Animation = .spring(duration: 0.5, bounce: 0.08)
        static let splitSpring: Animation = .spring(duration: 0.55, bounce: 0.24)
        static let contentSwapDelay: Double = 0.05
        static let contentSwap: Double = 0.22
        /// When the chip takes over from the drop, once the drop's bounce has died down.
        static let expandSettle: Double = 1.0
        static let landing: Double = 0.32
        /// Landing, the tab shows this quickly, over the drop that brought its symbol, and
        /// the drop stays this much longer, under it, for its wobble to die down.
        static let tabReveal: Double = 0.15
        static let landingSettle: Double = 0.3
        /// The chip overshooting its place along the bar as it arrives, this far into growing:
        /// heading `bounceOvershoot` past it on `bounceOutSpring`, turned back after
        /// `bounceKick` while still moving, and bouncing back to rest on `bounceSpring`.
        static let bounceAt: Double = 0.18
        static let bounceKick: Double = 0.14
        static let bounceOutSpring: Animation = .spring(duration: 0.4, bounce: 0)
        static let bounceOvershoot: CGFloat = 10
        static let bounceSpring: Animation = .spring(duration: 0.5, bounce: 0.45)
        /// Coming back, the sections' glass opens for the tab, and the drop sets off once
        /// it's laid out.
        static let layoutBeat: Double = 0.03
        /// The longest the drop waits for the tab to say where it is.
        static let placeTimeout: Double = 0.25
        /// How long the neck takes to thin until it snaps, or to reach out to a landing drop.
        static let snapRamp: Double = 0.45
        /// The sections sliding over as the chip makes room or gives it back, and how long
        /// the tab waits for them to settle before tearing off.
        static let slideSpring: Animation = .spring(duration: 0.35, bounce: 0.2)
        /// With Reduce Motion, the tab and the chip just swap, the bar settling with no bounce.
        static let reducedChange: Animation = .easeInOut(duration: 0.2)
        static let slideSettle: Double = 0.3
        /// A pressed control dips, then swells into its neighbours before springing back.
        static let pressDip: CGFloat = 0.94
        static let pressSwell: CGFloat = 1.2
        static let pressDipDuration: Double = 0.08
        static let pressSwellDuration: Double = 0.14
        static let pressSettle: Double = 0.55
        /// A new song sends a ripple of swells along the playback buttons, this far apart.
        static let waveStep: Double = 0.06
        static let waveSwell: CGFloat = 1.1
        static let waveRise: Double = 0.16
        static let waveSettle: Double = 0.45
        /// A settings switch's knob stretches this much wider halfway across.
        static let knobStretch: CGFloat = 1.45
        static let knobStretchDuration: Double = 0.12
        static let knobSettle: Double = 0.4

        // Budding

        /// Menus and panels grow out of what opened them on this spring...
        static let budSpring: Animation = .spring(duration: 0.5, bounce: 0.24)
        /// ...from no smaller than this, and as blurred as this.
        static let budMinScale: CGFloat = 0.12
        static let budBlur: CGFloat = 10
    }

    // MARK: Type

    enum FontSize {
        static let display: CGFloat = 60
        static let heroSubtitle: CGFloat = 22
        static let eyebrow: CGFloat = 13
        static let shelfTitle: CGFloat = 22
        static let tileTitle: CGFloat = 16
        static let tileSubtitle: CGFloat = 13
        static let stageTitle: CGFloat = 44
        static let stageArtist: CGFloat = 24
        static let topBar: CGFloat = 15
        static let wordmark: CGFloat = 20
        static let keycap: CGFloat = 12
        static let control: CGFloat = 24
        static let dockControl: CGFloat = 20
        static let smallControl: CGFloat = 17
        static let primaryControl: CGFloat = 26
        static let time: CGFloat = 13
        static let tileSymbol: CGFloat = 44
    }

    /// Long titles shrink this far before truncating.
    static let titleMinimumScale: CGFloat = 0.6
}

/// Color treatments applied to images.
enum ColorAdjustment {
    /// Now Playing's background deepens the artwork's colors, like Apple Music.
    static let backdropSaturation: Double = 1.5
}

enum BlurRadius {
    static let backdrop: CGFloat = 60
    /// The most the hero's artwork blurs toward its bottom: light, so the artwork still shows
    /// through and the glass card over it does the rest.
    static let heroArtwork: CGFloat = 20
    /// Blurred artwork behind a featured card, and behind a small tile.
    static let card: CGFloat = 40
    static let tile: CGFloat = 24
    /// Extra blur per line of distance from the lyric being sung, kept subtle so nearby lines
    /// stay readable.
    static let lyricStep: CGFloat = 0.8
    static let lyricMaximum: CGFloat = 3
    /// Blur spreads past the text by about twice its radius; lyrics leave that much room.
    static let lyricOverflow: CGFloat = lyricMaximum * 2
}

enum Motion {
    static let standard: Animation = .spring(duration: 0.4, bounce: 0.15)
    static let quick: Animation = .easeOut(duration: 0.2)
    /// The lyrics glide to the next line on a soft, slightly longer spring.
    static let lyricFollow: Animation = .spring(duration: 0.6, bounce: 0.12)
    /// How long a success checkmark stays visible before a sheet closes.
    static let confirmationHold: Duration = .milliseconds(600)
    /// How long the controls stay over playing lyrics, untouched, before stepping away.
    static let controlsAutoHideDelay: Duration = .seconds(4)
}
