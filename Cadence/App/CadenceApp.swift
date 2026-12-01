import SwiftUI

@main
struct CadenceApp: App {
    @State private var environment = AppEnvironment.live()

    var body: some Scene {
        WindowGroup {
            RootView()
                .appEnvironment(environment)
                #if targetEnvironment(macCatalyst)
                .onAppear(perform: MacWindow.configure)
                #endif
        }
        .commands {
            AppCommands(player: environment.player, router: environment.router)
        }
    }
}

#if targetEnvironment(macCatalyst)
/// The Mac window, which runs the iPad interface through Mac Catalyst.
private enum MacWindow {
    static func configure() {
        for case let scene as UIWindowScene in UIApplication.shared.connectedScenes {
            // Never so small that the interface switches to the iPhone layout: the sidebar
            // and the two-column Now Playing need a regular-width window.
            scene.sizeRestrictions?.minimumSize = CGSize(
                width: Layout.macWindowMinWidth,
                height: Layout.macWindowMinHeight
            )
            // No title bar, as on iPad: the page runs up to the top edge under the window
            // buttons, and Now Playing covers the whole window.
            scene.titlebar?.titleVisibility = .hidden
            scene.titlebar?.toolbar = nil
        }
    }
}
#endif
