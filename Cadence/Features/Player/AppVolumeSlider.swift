import SwiftUI

/// Cadence's own volume on the Mac, separate from the system volume, like Apple Music's slider
/// there: it sets how loud YouTube plays without touching other apps. Apple Music has no volume
/// of its own to set, so the slider steps aside for it and the system volume takes over.
struct AppVolumeSlider: View {
    @Environment(PlayerController.self) private var player

    var body: some View {
        HStack(spacing: Spacing.medium) {
            Image(systemName: "speaker.fill")
                .accessibilityHidden(true)
            Slider(
                value: Binding(get: { player.volume }, set: { player.setVolume($0) }),
                in: 0...PlaybackPolicy.fullVolume
            )
            .tint(Palette.textPrimary)
            .frame(height: TouchTarget.minimum)
            .accessibilityLabel("Volume")
            Image(systemName: "speaker.wave.3.fill")
                .accessibilityHidden(true)
        }
        .font(Typography.caption)
        .foregroundStyle(Palette.textSecondary)
        .disabled(!player.supportsAppVolume)
        .opacity(player.supportsAppVolume ? Opacity.opaque : Opacity.unavailable)
        .help(player.supportsAppVolume ? "" : "Apple Music follows the system volume")
    }
}
