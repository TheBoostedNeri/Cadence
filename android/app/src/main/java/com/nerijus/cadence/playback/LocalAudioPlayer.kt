package com.nerijus.cadence.playback

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaPlayer
import android.os.Handler
import android.os.Looper
import com.nerijus.cadence.config.PlaybackPolicy
import com.nerijus.cadence.model.AppError
import java.io.File
import kotlin.math.roundToInt

/**
 * Plays downloaded songs from their files with Android's own `MediaPlayer`, for songs that don't
 * go through YouTube's player. It takes audio focus while it plays, and pauses when another app
 * takes it or headphones are unplugged.
 */
class LocalAudioPlayer(context: Context) {

    sealed interface Event {
        data class Status(val status: PlaybackStatus) : Event
        /** Seconds into the song, and its length. */
        data class Progress(val current: Double, val duration: Double) : Event
        data object Ended : Event
    }

    var onEvent: (Event) -> Unit = {}

    private val appContext = context.applicationContext
    private val audioManager = appContext.getSystemService(AudioManager::class.java)
    private val mainThread = Handler(Looper.getMainLooper())
    private var player: MediaPlayer? = null
    private var isPrepared = false
    private var playsWhenPrepared = false
    private var startPosition = 0.0
    private var isReceivingNoise = false

    private val attributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_MEDIA)
        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
        .build()

    private val focusRequest = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
        .setAudioAttributes(attributes)
        .setOnAudioFocusChangeListener { change ->
            if (change == AudioManager.AUDIOFOCUS_LOSS || change == AudioManager.AUDIOFOCUS_LOSS_TRANSIENT) pause()
        }
        .build()

    /** Headphones unplugged or Bluetooth disconnected: pause rather than play out loud. */
    private val noisyReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == AudioManager.ACTION_AUDIO_BECOMING_NOISY) pause()
        }
    }

    private val progressTick = object : Runnable {
        override fun run() {
            reportProgress()
            mainThread.postDelayed(this, (PlaybackPolicy.PROGRESS_INTERVAL * MILLIS_PER_SECOND).toLong())
        }
    }

    val isPlaying: Boolean get() = isPrepared && player?.isPlaying == true

    fun load(file: File, startingAt: Double, autoplay: Boolean) {
        stop()
        startPosition = startingAt
        playsWhenPrepared = autoplay
        onEvent(Event.Status(PlaybackStatus.Loading))
        val player = MediaPlayer()
        this.player = player
        player.setAudioAttributes(attributes)
        player.setOnPreparedListener { prepared ->
            if (this.player !== prepared) return@setOnPreparedListener
            isPrepared = true
            if (startPosition > 0) prepared.seekTo(millis(startPosition))
            reportProgress()
            if (playsWhenPrepared) play() else onEvent(Event.Status(PlaybackStatus.Paused))
        }
        player.setOnCompletionListener { completed ->
            if (this.player !== completed) return@setOnCompletionListener
            stopTicking()
            onEvent(Event.Ended)
        }
        player.setOnErrorListener { failed, _, _ ->
            if (this.player === failed) {
                stop()
                onEvent(Event.Status(PlaybackStatus.Failed(unplayable)))
            }
            true
        }
        try {
            player.setDataSource(file.path)
            player.prepareAsync()
        } catch (error: Exception) {
            stop()
            onEvent(Event.Status(PlaybackStatus.Failed(unplayable)))
        }
    }

    fun play() {
        val player = player ?: return
        if (!isPrepared) {
            playsWhenPrepared = true
            return
        }
        if (audioManager.requestAudioFocus(focusRequest) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED) return
        if (!isReceivingNoise) {
            appContext.registerReceiver(noisyReceiver, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY))
            isReceivingNoise = true
        }
        player.start()
        startTicking()
        onEvent(Event.Status(PlaybackStatus.Playing))
    }

    fun pause() {
        val player = player ?: return
        if (!isPrepared) {
            playsWhenPrepared = false
            return
        }
        if (player.isPlaying) player.pause()
        stopTicking()
        reportProgress()
        onEvent(Event.Status(PlaybackStatus.Paused))
    }

    fun seek(seconds: Double) {
        val player = player ?: return
        if (isPrepared) player.seekTo(millis(seconds)) else startPosition = seconds
    }

    /** Stops and lets go of the file and audio focus. */
    fun stop() {
        stopTicking()
        player?.let {
            it.setOnPreparedListener(null)
            it.setOnCompletionListener(null)
            it.setOnErrorListener(null)
            it.release()
        }
        player = null
        isPrepared = false
        audioManager.abandonAudioFocusRequest(focusRequest)
        if (isReceivingNoise) {
            appContext.unregisterReceiver(noisyReceiver)
            isReceivingNoise = false
        }
    }

    private fun startTicking() {
        mainThread.removeCallbacks(progressTick)
        mainThread.post(progressTick)
    }

    private fun stopTicking() = mainThread.removeCallbacks(progressTick)

    private fun reportProgress() {
        val player = player ?: return
        if (!isPrepared) return
        onEvent(Event.Progress(player.currentPosition / MILLIS_PER_SECOND, player.duration / MILLIS_PER_SECOND))
    }

    private fun millis(seconds: Double) = (seconds * MILLIS_PER_SECOND).roundToInt()

    private companion object {
        const val MILLIS_PER_SECOND = 1_000.0
        val unplayable = AppError.Download("This download can't be played. Remove it and download the song again.")
    }
}
