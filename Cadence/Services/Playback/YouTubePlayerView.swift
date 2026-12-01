import SwiftUI
import WebKit
import UIKit

/// Holds the player and never takes a touch itself or lets one through to it: the app's own
/// controls drive playback, and YouTube's overlay must never appear.
final class PlayerContainerView: UIView {
    override func hitTest(_ point: CGPoint, with event: UIEvent?) -> UIView? { nil }
}

/// Hosts the single long-lived player web view so playback state survives re-presentation.
struct YouTubePlayerView {
    let webView: WKWebView
    /// Called after the player moves into this view from somewhere else.
    var onAttach: () -> Void = {}

    private func makeContainer() -> PlayerContainerView {
        let container = PlayerContainerView()
        // The player never draws, or reaches, past the spot it's given.
        container.clipsToBounds = true
        container.backgroundColor = UIColor(Palette.playerBackground)
        return container
    }

    private func attachWebView(to container: PlayerContainerView) {
        guard webView.superview !== container else { return }
        webView.removeFromSuperview()
        webView.frame = container.bounds
        webView.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        container.addSubview(webView)
        onAttach()
    }
}

extension YouTubePlayerView: UIViewRepresentable {
    func makeUIView(context: Context) -> PlayerContainerView { makeContainer() }
    func updateUIView(_ container: PlayerContainerView, context: Context) { attachWebView(to: container) }
}
