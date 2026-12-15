package com.nerijus.cadence.desktop.app

import com.nerijus.cadence.auth.GoogleAccount
import com.nerijus.cadence.model.AppError
import com.nerijus.cadence.model.PlaybackFailure
import com.nerijus.cadence.playback.AudioFilePlayer
import com.nerijus.cadence.playback.PlaybackStatus
import java.io.File

/**
 * No Google sign-in on desktop yet. The iPhone app's OAuth client only redirects to its reversed
 * client ID, which a Windows app can't claim; desktop needs a "Desktop app" OAuth client and a
 * loopback redirect. Until then the Connect button shows as unavailable.
 */
object NoGoogleAccount : GoogleAccount {
    override val isConfigured = false
    override val isSignedIn = false
    override suspend fun validAccessToken(): String? = null
    override suspend fun refreshAccessToken() = Unit
    override suspend fun signOut() = Unit
}

/** Downloaded songs don't play on desktop yet: each one fails, so the queue can move on. */
class UnsupportedAudioFilePlayer : AudioFilePlayer {
    override var onEvent: (AudioFilePlayer.Event) -> Unit = {}

    override fun load(file: File, startingAt: Double, autoplay: Boolean) {
        onEvent(AudioFilePlayer.Event.Status(PlaybackStatus.Failed(AppError.Playback(PlaybackFailure.PlayerError))))
    }

    override fun play() = Unit
    override fun pause() = Unit
    override fun seek(seconds: Double) = Unit
    override fun stop() = Unit
}
