package com.nerijus.cadence.desktop

import java.lang.foreign.Arena
import java.lang.foreign.FunctionDescriptor
import java.lang.foreign.Linker
import java.lang.foreign.MemorySegment
import java.lang.foreign.SymbolLookup
import java.lang.foreign.ValueLayout
import java.lang.invoke.MethodHandle
import java.util.concurrent.CountDownLatch
import javax.swing.SwingUtilities

/** The keyboard's media keys. */
enum class MediaKey(internal val virtualKey: Int) {
    PlayPause(0xB3),
    Next(0xB0),
    Previous(0xB1),
    Stop(0xB2),
}

/**
 * The keyboard's media keys, wherever the focus is, as Windows hot keys: Windows sends them to
 * the one app that registered them, so [start] only while there's something to play and [stop]
 * after, leaving them to other apps. Keys another app holds already are skipped. [onKey] runs on
 * the AWT event thread. Does nothing outside Windows.
 */
class WindowsMediaKeys(private val onKey: (MediaKey) -> Unit) {
    @Volatile private var threadId = 0
    private var thread: Thread? = null

    /** The keys this registered, once [start] has run. */
    @Volatile var registered: Set<MediaKey> = emptySet()
        private set

    @Synchronized
    fun start() {
        if (!isWindows || thread != null) return
        val started = CountDownLatch(1)
        thread = Thread({ listen(started) }, "Cadence media keys").apply {
            isDaemon = true
            start()
        }
        started.await()
    }

    @Synchronized
    fun stop() {
        val running = thread ?: return
        thread = null
        runCatching { User32.postThreadMessage.invokeWithArguments(threadId, WM_QUIT, 0L, 0L) }
        running.join(1_000)
    }

    /** Delivers [key] as Windows delivers a hot key, to the listening thread. For tests. */
    internal fun deliver(key: MediaKey) {
        User32.postThreadMessage.invokeWithArguments(threadId, WM_HOTKEY, (key.ordinal + 1).toLong(), 0L)
    }

    // Hot keys belong to the thread that registers them, and arrive in its message queue.
    private fun listen(started: CountDownLatch) {
        val keys = try {
            threadId = Kernel32.currentThreadId.invokeWithArguments() as Int
            MediaKey.entries.filter { key ->
                User32.registerHotKey.invokeWithArguments(MemorySegment.NULL, key.ordinal + 1, MOD_NOREPEAT, key.virtualKey) as Int != 0
            }.toSet()
        } catch (failure: Throwable) {
            System.err.println("Cadence media keys: ${failure.message}")
            emptySet()
        }
        registered = keys
        started.countDown()
        if (keys.isEmpty()) return
        try {
            Arena.ofConfined().use { arena ->
                val message = arena.allocate(MSG_SIZE)
                // GetMessage returns 0 on WM_QUIT and -1 on failure.
                while (User32.getMessage.invokeWithArguments(message, MemorySegment.NULL, 0, 0) as Int > 0) {
                    if (message.get(ValueLayout.JAVA_INT, MSG_MESSAGE) != WM_HOTKEY) continue
                    val id = message.get(ValueLayout.JAVA_LONG, MSG_WPARAM).toInt()
                    val key = MediaKey.entries.getOrNull(id - 1) ?: continue
                    SwingUtilities.invokeLater { onKey(key) }
                }
            }
        } finally {
            keys.forEach { User32.unregisterHotKey.invokeWithArguments(MemorySegment.NULL, it.ordinal + 1) }
            registered = emptySet()
        }
    }

    private object User32 {
        private val linker = Linker.nativeLinker()
        private val library = SymbolLookup.libraryLookup("User32", Arena.global())
        private fun function(name: String, descriptor: FunctionDescriptor): MethodHandle =
            linker.downcallHandle(library.find(name).orElseThrow(), descriptor)

        val registerHotKey = function(
            "RegisterHotKey",
            FunctionDescriptor.of(ValueLayout.JAVA_INT, ValueLayout.ADDRESS, ValueLayout.JAVA_INT, ValueLayout.JAVA_INT, ValueLayout.JAVA_INT),
        )
        val unregisterHotKey = function(
            "UnregisterHotKey",
            FunctionDescriptor.of(ValueLayout.JAVA_INT, ValueLayout.ADDRESS, ValueLayout.JAVA_INT),
        )
        val getMessage = function(
            "GetMessageW",
            FunctionDescriptor.of(ValueLayout.JAVA_INT, ValueLayout.ADDRESS, ValueLayout.ADDRESS, ValueLayout.JAVA_INT, ValueLayout.JAVA_INT),
        )
        val postThreadMessage = function(
            "PostThreadMessageW",
            FunctionDescriptor.of(ValueLayout.JAVA_INT, ValueLayout.JAVA_INT, ValueLayout.JAVA_INT, ValueLayout.JAVA_LONG, ValueLayout.JAVA_LONG),
        )
    }

    private object Kernel32 {
        val currentThreadId: MethodHandle = Linker.nativeLinker().downcallHandle(
            SymbolLookup.libraryLookup("Kernel32", Arena.global()).find("GetCurrentThreadId").orElseThrow(),
            FunctionDescriptor.of(ValueLayout.JAVA_INT),
        )
    }

    private companion object {
        val isWindows = System.getProperty("os.name").orEmpty().startsWith("Windows")
        const val WM_QUIT = 0x0012
        const val WM_HOTKEY = 0x0312
        const val MOD_NOREPEAT = 0x4000

        // MSG on 64-bit Windows: HWND hwnd; UINT message; (padding) WPARAM wParam; LPARAM lParam;
        // DWORD time; POINT pt; DWORD lPrivate.
        const val MSG_SIZE = 48L
        const val MSG_MESSAGE = 8L
        const val MSG_WPARAM = 16L
    }
}
