package com.nerijus.cadence.desktop

import java.lang.foreign.Arena
import java.lang.foreign.FunctionDescriptor
import java.lang.foreign.Linker
import java.lang.foreign.MemorySegment
import java.lang.foreign.SymbolLookup
import java.lang.foreign.ValueLayout
import java.lang.invoke.MethodHandle

/**
 * Windows draws the window's title bar, light unless asked otherwise. This asks the Desktop Window
 * Manager for its dark one while the app is dark, through the JDK's foreign function API.
 */
object WindowsTitleBar {
    private val isWindows = System.getProperty("os.name").orEmpty().startsWith("Windows")

    /** `DWMWA_USE_IMMERSIVE_DARK_MODE`, from Windows 10 20H1 and 11. */
    private const val USE_IMMERSIVE_DARK_MODE = 20

    private val setWindowAttribute: MethodHandle? by lazy {
        runCatching {
            val dwmapi = SymbolLookup.libraryLookup("Dwmapi", Arena.global())
            Linker.nativeLinker().downcallHandle(
                dwmapi.find("DwmSetWindowAttribute").orElseThrow(),
                FunctionDescriptor.of(
                    ValueLayout.JAVA_INT, // HRESULT
                    ValueLayout.ADDRESS, // HWND
                    ValueLayout.JAVA_INT, // attribute
                    ValueLayout.ADDRESS, // value
                    ValueLayout.JAVA_INT, // value size
                ),
            )
        }.getOrNull()
    }

    /** Makes the title bar of the window with handle [hwnd] dark or light. Does nothing elsewhere. */
    fun setDark(hwnd: Long, dark: Boolean) {
        if (!isWindows || hwnd == 0L) return
        val function = setWindowAttribute ?: return
        Arena.ofConfined().use { arena ->
            val value = arena.allocate(ValueLayout.JAVA_INT)
            value.set(ValueLayout.JAVA_INT, 0, if (dark) 1 else 0)
            // Older Windows doesn't know the attribute and keeps its light title bar.
            runCatching {
                function.invokeWithArguments(MemorySegment.ofAddress(hwnd), USE_IMMERSIVE_DARK_MODE, value, Int.SIZE_BYTES)
            }
        }
    }
}
