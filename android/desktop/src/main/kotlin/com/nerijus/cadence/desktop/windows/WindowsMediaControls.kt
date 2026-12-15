package com.nerijus.cadence.desktop.windows

import java.lang.foreign.Arena
import java.lang.foreign.FunctionDescriptor
import java.lang.foreign.Linker
import java.lang.foreign.MemorySegment
import java.lang.foreign.ValueLayout.ADDRESS
import java.lang.foreign.ValueLayout.JAVA_BYTE
import java.lang.foreign.ValueLayout.JAVA_INT
import java.lang.invoke.MethodHandles
import java.util.UUID
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/**
 * Cadence in Windows' media controls (the System Media Transport Controls): the overlay that
 * appears with the volume keys, the media keys, and the player in Quick Settings and on the lock
 * screen. It shows the song and the app's play, pause, next and previous, and Windows sends the
 * media keys here, to whichever app played last, as it does for any player.
 *
 * Every call runs on a thread of its own in the multithreaded apartment. [onButton] runs on
 * whatever thread Windows calls from.
 */
class WindowsMediaControls private constructor(
    private val controls: MemorySegment,
    private val thread: ExecutorService,
) {
    enum class Button { Play, Pause, Stop, Next, Previous }

    /** What the controls show: a song, or nothing (they hide). */
    data class NowPlaying(
        val title: String,
        val artist: String,
        val artworkUrl: String?,
        val isPlaying: Boolean,
        val hasNext: Boolean,
        val hasPrevious: Boolean,
    )

    private var shown: NowPlaying? = null

    /** Shows [nowPlaying], or hides the controls for null. */
    fun show(nowPlaying: NowPlaying?) {
        thread.execute {
            runCatching { apply(shown, nowPlaying) }
                .onFailure { System.err.println("Cadence media controls: ${it.message}") }
            shown = nowPlaying
        }
    }

    fun release() {
        show(null)
        thread.execute { WinRt.release(controls) }
        thread.shutdown()
    }

    private fun apply(old: NowPlaying?, new: NowPlaying?) = Arena.ofConfined().use { arena ->
        if (new == null) {
            WinRt.check(controls, IS_ENABLED, "put_IsEnabled", false)
            return@use
        }
        WinRt.check(controls, IS_ENABLED, "put_IsEnabled", true)
        WinRt.check(controls, IS_PLAY_ENABLED, "put_IsPlayEnabled", true)
        WinRt.check(controls, IS_PAUSE_ENABLED, "put_IsPauseEnabled", true)
        WinRt.check(controls, IS_NEXT_ENABLED, "put_IsNextEnabled", new.hasNext)
        WinRt.check(controls, IS_PREVIOUS_ENABLED, "put_IsPreviousEnabled", new.hasPrevious)
        WinRt.check(controls, PLAYBACK_STATUS, "put_PlaybackStatus", if (new.isPlaying) STATUS_PLAYING else STATUS_PAUSED)
        // The song's details change less often than whether it's playing.
        if (old?.copy(isPlaying = false, hasNext = false, hasPrevious = false) == new.copy(isPlaying = false, hasNext = false, hasPrevious = false)) return@use
        val updater = WinRt.get(arena, controls, DISPLAY_UPDATER, "get_DisplayUpdater")
        try {
            WinRt.check(updater, UPDATER_TYPE, "put_Type", TYPE_MUSIC)
            val music = WinRt.get(arena, updater, UPDATER_MUSIC_PROPERTIES, "get_MusicProperties")
            try {
                WinRt.withString(new.title) { WinRt.check(music, MUSIC_TITLE, "put_Title", it) }
                WinRt.withString(new.artist) { WinRt.check(music, MUSIC_ARTIST, "put_Artist", it) }
            } finally {
                WinRt.release(music)
            }
            val thumbnail = new.artworkUrl?.let { url -> runCatching { thumbnail(arena, url) }.getOrNull() }
            WinRt.check(updater, UPDATER_THUMBNAIL, "put_Thumbnail", thumbnail ?: MemorySegment.NULL)
            thumbnail?.let(WinRt::release)
            WinRt.check(updater, UPDATER_UPDATE, "Update")
        } finally {
            WinRt.release(updater)
        }
    }

    /** A stream reference Windows loads the artwork from itself. */
    private fun thumbnail(arena: Arena, url: String): MemorySegment {
        val uris = WinRt.factory(arena, "Windows.Foundation.Uri", URI_FACTORY)
        val references = WinRt.factory(arena, "Windows.Storage.Streams.RandomAccessStreamReference", STREAM_REFERENCE_STATICS)
        try {
            val uri = WinRt.withString(url) { WinRt.get(arena, uris, WinRt.FIRST_METHOD, "CreateUri", it) }
            try {
                return WinRt.get(arena, references, WinRt.FIRST_METHOD + 1, "CreateFromUri", uri)
            } finally {
                WinRt.release(uri)
            }
        } finally {
            WinRt.release(uris)
            WinRt.release(references)
        }
    }

    companion object {
        private val isWindows = System.getProperty("os.name").orEmpty().startsWith("Windows")

        /**
         * The media controls of the window with handle [hwnd], or null outside Windows or if
         * Windows refuses them.
         */
        fun create(hwnd: Long, onButton: (Button) -> Unit): WindowsMediaControls? {
            if (!isWindows || hwnd == 0L) return null
            val thread = Executors.newSingleThreadExecutor { Thread(it, "Cadence media controls").apply { isDaemon = true } }
            val controls = runCatching {
                thread.submit<MemorySegment> {
                    WinRt.initializeThread()
                    Arena.ofConfined().use { arena ->
                        val interop = WinRt.factory(arena, "Windows.Media.SystemMediaTransportControls", INTEROP)
                        try {
                            val controls = WinRt.get(
                                arena, interop, WinRt.FIRST_METHOD, "GetForWindow",
                                MemorySegment.ofAddress(hwnd), WinRt.guid(arena, CONTROLS),
                            )
                            val token = arena.allocate(8)
                            WinRt.check(controls, ADD_BUTTON_PRESSED, "add_ButtonPressed", ButtonHandler.create(onButton), token)
                            controls
                        } finally {
                            WinRt.release(interop)
                        }
                    }
                }.get()
            }.onFailure { System.err.println("Cadence media controls: ${it.cause?.message ?: it.message}") }.getOrNull()
            if (controls == null) {
                thread.shutdown()
                return null
            }
            return WindowsMediaControls(controls, thread)
        }

        private val INTEROP = UUID.fromString("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a")
        private val CONTROLS = UUID.fromString("99fa3ff4-1742-42a6-902e-087d41f965ec")
        private val URI_FACTORY = UUID.fromString("44a9796f-723e-4fdf-a218-033e75b0c084")
        private val STREAM_REFERENCE_STATICS = UUID.fromString("857309dc-3fbf-4e7d-986f-ef3b1a07a964")

        // ISystemMediaTransportControls, in the order windows.media.h declares them.
        private const val PLAYBACK_STATUS = 7
        private const val DISPLAY_UPDATER = 8
        private const val IS_ENABLED = 11
        private const val IS_PLAY_ENABLED = 13
        private const val IS_PAUSE_ENABLED = 17
        private const val IS_PREVIOUS_ENABLED = 25
        private const val IS_NEXT_ENABLED = 27
        private const val ADD_BUTTON_PRESSED = 32

        // ISystemMediaTransportControlsDisplayUpdater and IMusicDisplayProperties.
        private const val UPDATER_TYPE = 7
        private const val UPDATER_THUMBNAIL = 11
        private const val UPDATER_MUSIC_PROPERTIES = 12
        private const val UPDATER_UPDATE = 17
        private const val MUSIC_TITLE = 7
        private const val MUSIC_ARTIST = 11

        private const val STATUS_PLAYING = 3
        private const val STATUS_PAUSED = 4
        private const val TYPE_MUSIC = 1
    }
}

/**
 * The ButtonPressed handler: a COM object made by hand, a pointer to a table of four functions
 * (QueryInterface, AddRef, Release, Invoke) that call back into Kotlin. It lives as long as the
 * app, so it doesn't count references.
 */
private object ButtonHandler {
    private val linker = Linker.nativeLinker()
    private val arena = Arena.global()
    private var onButton: (WindowsMediaControls.Button) -> Unit = {}

    private val IUNKNOWN = UUID.fromString("00000000-0000-0000-c000-000000000046")
    private val IAGILE_OBJECT = UUID.fromString("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")
    /** TypedEventHandler<SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs>. */
    private val HANDLER = UUID.fromString("0557e996-7b23-5bae-aa81-ea0d671143a4")
    private val accepted = listOf(IUNKNOWN, IAGILE_OBJECT, HANDLER).map(WinRt::guidBytes)

    private const val S_OK = 0
    private const val E_NOINTERFACE = 0x80004002.toInt()
    private const val GET_BUTTON = WinRt.FIRST_METHOD

    private val self: MemorySegment by lazy {
        val methods = arena.allocate(ADDRESS, 4)
        methods.setAtIndex(ADDRESS, 0, upcall("queryInterface", FunctionDescriptor.of(JAVA_INT, ADDRESS, ADDRESS, ADDRESS)))
        methods.setAtIndex(ADDRESS, 1, upcall("addRef", FunctionDescriptor.of(JAVA_INT, ADDRESS)))
        methods.setAtIndex(ADDRESS, 2, upcall("release", FunctionDescriptor.of(JAVA_INT, ADDRESS)))
        methods.setAtIndex(ADDRESS, 3, upcall("invoke", FunctionDescriptor.of(JAVA_INT, ADDRESS, ADDRESS, ADDRESS)))
        arena.allocate(ADDRESS).also { it.set(ADDRESS, 0, methods) }
    }

    private fun upcall(name: String, descriptor: FunctionDescriptor): MemorySegment {
        val handle = MethodHandles.lookup()
            .findVirtual(ButtonHandler::class.java, name, descriptor.toMethodType())
            .bindTo(ButtonHandler)
        return linker.upcallStub(handle, descriptor, arena)
    }

    fun create(onButton: (WindowsMediaControls.Button) -> Unit): MemorySegment {
        this.onButton = onButton
        return self
    }

    fun queryInterface(target: MemorySegment, iid: MemorySegment, out: MemorySegment): Int {
        val asked = iid.reinterpret(16).toArray(JAVA_BYTE)
        val result = out.reinterpret(ADDRESS.byteSize())
        if (accepted.none { it.contentEquals(asked) }) {
            result.set(ADDRESS, 0, MemorySegment.NULL)
            return E_NOINTERFACE
        }
        result.set(ADDRESS, 0, target)
        return S_OK
    }

    fun addRef(target: MemorySegment): Int = 1

    fun release(target: MemorySegment): Int = 1

    fun invoke(target: MemorySegment, sender: MemorySegment, args: MemorySegment): Int {
        runCatching {
            Arena.ofConfined().use { arena ->
                val out = arena.allocate(JAVA_INT)
                if (WinRt.call(args, GET_BUTTON, out) >= 0) {
                    // SystemMediaTransportControlsButton: Play, Pause, Stop, Record, FastForward,
                    // Rewind, Next, Previous, ...
                    when (out.get(JAVA_INT, 0)) {
                        0 -> WindowsMediaControls.Button.Play
                        1 -> WindowsMediaControls.Button.Pause
                        2 -> WindowsMediaControls.Button.Stop
                        6 -> WindowsMediaControls.Button.Next
                        7 -> WindowsMediaControls.Button.Previous
                        else -> null
                    }?.let(onButton)
                }
            }
        }.onFailure { System.err.println("Cadence media controls: ${it.message}") }
        return S_OK
    }
}
