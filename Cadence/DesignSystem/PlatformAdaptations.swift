import SwiftUI

/// Small differences between iOS and macOS, kept in one place so screens read the same on both.

extension EnvironmentValues {
    /// Whether there's room for wide layouts: a regular-width iPad window, or any Mac window.
    /// Size classes don't exist on macOS.
    var isWideLayout: Bool {
        #if os(iOS)
        horizontalSizeClass == .regular
        #else
        true
        #endif
    }
}

// MARK: Folding displays

// Nonisolated, so `onGeometryChange` can read them while it measures, off the main actor.
extension GeometryProxy {
    /// Where a partly folded display bends across this view, in the view's own coordinates.
    /// `nil` when the display is flat, or has no fold.
    nonisolated var activeFold: CGRect? {
        guard #available(iOS 27.1, macOS 27.1, *) else { return nil }
        return reservedRegions(kind: .division).first(where: \.isActive)?.frame
    }

    /// Whether the display can fold across this view at all, even while it's open flat.
    nonisolated var canFold: Bool {
        guard #available(iOS 27.1, macOS 27.1, *) else { return false }
        return !reservedRegions(kind: .division, options: .includeInactive).isEmpty
    }
}

/// How an `EvenColumnGrid` sizes and spaces its columns.
struct GridColumns {
    var minimumWidth: CGFloat
    var columnSpacing: CGFloat
    var rowSpacing: CGFloat
    var alignment: Alignment

    /// Song rows: one column on iPhone, several in wide windows.
    static let tracks = GridColumns(
        minimumWidth: Layout.trackGridMinColumnWidth,
        columnSpacing: Spacing.xLarge,
        rowSpacing: Spacing.medium,
        alignment: .leading
    )
    /// Playlist artwork cards.
    static let cards = GridColumns(
        minimumWidth: ArtworkSize.cardLarge,
        columnSpacing: Spacing.xLarge,
        rowSpacing: Spacing.xLarge,
        alignment: .top
    )
    /// Discover's genre tiles.
    static let genres = GridColumns(
        minimumWidth: Layout.genreTileMinWidth,
        columnSpacing: Spacing.medium,
        rowSpacing: Spacing.medium,
        alignment: .center
    )

    /// As many columns as fit the width, less one when that's odd on a display that can fold.
    /// Nonisolated, so `onGeometryChange` can call it while it measures.
    nonisolated func columnCount(for width: CGFloat, canFold: Bool) -> Int {
        let fitting = max(1, Int((width + columnSpacing) / (minimumWidth + columnSpacing)))
        return canFold && fitting > 1 && !fitting.isMultiple(of: 2) ? fitting - 1 : fitting
    }
}

/// Columns that grow with the width like an adaptive `GridItem`, but keep to an even count on
/// a display that folds, so the fold runs between two columns rather than through one.
struct EvenColumnGrid<Content: View>: View {
    private let style: GridColumns
    private let content: Content
    @State private var columnCount = 1

    init(_ style: GridColumns, @ViewBuilder content: () -> Content) {
        self.style = style
        self.content = content()
    }

    var body: some View {
        let style = style
        LazyVGrid(
            columns: Array(
                repeating: GridItem(.flexible(), spacing: style.columnSpacing, alignment: style.alignment),
                count: columnCount
            ),
            spacing: style.rowSpacing
        ) {
            content
        }
        .onGeometryChange(for: Int.self) { proxy in
            style.columnCount(for: proxy.size.width, canFold: proxy.canFold)
        } action: { count in
            columnCount = count
        }
    }
}

enum NavigationTitleStyle {
    case inline
    case large
}

enum PointerHover {
    case lift
    case highlight
}

extension View {
    /// The navigation bar's title style on iOS; Mac windows have no such setting.
    @ViewBuilder
    func navigationTitleStyle(_ style: NavigationTitleStyle) -> some View {
        #if os(iOS)
        navigationBarTitleDisplayMode(style == .inline ? .inline : .large)
        #else
        self
        #endif
    }

    /// iPad pointer feedback; the Mac keeps its standard cursor.
    @ViewBuilder
    func pointerHover(_ effect: PointerHover) -> some View {
        #if os(iOS)
        switch effect {
        case .lift: hoverEffect(.lift)
        case .highlight: hoverEffect(.highlight)
        }
        #else
        self
        #endif
    }
}
