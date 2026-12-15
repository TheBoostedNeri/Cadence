package com.nerijus.cadence.desktop.auth

import java.lang.foreign.Arena
import java.lang.foreign.FunctionDescriptor
import java.lang.foreign.Linker
import java.lang.foreign.MemoryLayout
import java.lang.foreign.MemorySegment
import java.lang.foreign.SymbolLookup
import java.lang.foreign.ValueLayout
import java.lang.invoke.MethodHandle

/**
 * Windows' Data Protection API: encrypts bytes with a key that belongs to the signed-in Windows
 * user, so another user, or the file copied to another PC, can't read them. Called through the
 * JDK's foreign function API, with no native library of the app's own.
 */
object WindowsDataProtection {
    val isAvailable: Boolean get() = System.getProperty("os.name").orEmpty().startsWith("Windows")

    fun protect(plain: ByteArray): ByteArray = transform(protectData, plain)

    fun unprotect(encrypted: ByteArray): ByteArray = transform(unprotectData, encrypted)

    /** `DATA_BLOB`: a byte count, then (after padding, on 64-bit) a pointer to the bytes. */
    private val dataBlob = MemoryLayout.structLayout(
        ValueLayout.JAVA_INT.withName("cbData"),
        MemoryLayout.paddingLayout(4),
        ValueLayout.ADDRESS.withName("pbData"),
    )
    private const val DATA_OFFSET = 8L

    /** No dialog may ever be shown. */
    private const val CRYPTPROTECT_UI_FORBIDDEN = 0x1

    private val linker = Linker.nativeLinker()
    private val libraries = Arena.global()

    /** `CryptProtectData` and `CryptUnprotectData` take the same arguments, in the same order. */
    private val cryptFunction = FunctionDescriptor.of(
        ValueLayout.JAVA_INT, // BOOL
        ValueLayout.ADDRESS, // DATA_BLOB* in
        ValueLayout.ADDRESS, // description
        ValueLayout.ADDRESS, // DATA_BLOB* optional entropy
        ValueLayout.ADDRESS, // reserved
        ValueLayout.ADDRESS, // prompt
        ValueLayout.JAVA_INT, // flags
        ValueLayout.ADDRESS, // DATA_BLOB* out
    )

    private val protectData: MethodHandle by lazy { crypt32("CryptProtectData") }
    private val unprotectData: MethodHandle by lazy { crypt32("CryptUnprotectData") }
    private val localFree: MethodHandle by lazy {
        val kernel32 = SymbolLookup.libraryLookup("Kernel32", libraries)
        linker.downcallHandle(
            kernel32.find("LocalFree").orElseThrow(),
            FunctionDescriptor.of(ValueLayout.ADDRESS, ValueLayout.ADDRESS),
        )
    }

    private fun crypt32(name: String): MethodHandle {
        val crypt32 = SymbolLookup.libraryLookup("Crypt32", libraries)
        return linker.downcallHandle(crypt32.find(name).orElseThrow(), cryptFunction)
    }

    private fun transform(function: MethodHandle, bytes: ByteArray): ByteArray {
        check(isAvailable) { "The Data Protection API is only on Windows." }
        Arena.ofConfined().use { arena ->
            val data = arena.allocate(maxOf(bytes.size, 1).toLong())
            MemorySegment.copy(bytes, 0, data, ValueLayout.JAVA_BYTE, 0, bytes.size)
            val input = arena.allocate(dataBlob)
            input.set(ValueLayout.JAVA_INT, 0, bytes.size)
            input.set(ValueLayout.ADDRESS, DATA_OFFSET, data)
            val output = arena.allocate(dataBlob)
            val succeeded = function.invokeWithArguments(
                input,
                MemorySegment.NULL,
                MemorySegment.NULL,
                MemorySegment.NULL,
                MemorySegment.NULL,
                CRYPTPROTECT_UI_FORBIDDEN,
                output,
            ) as Int
            check(succeeded != 0) { "Windows couldn't protect or unprotect the data." }
            val length = output.get(ValueLayout.JAVA_INT, 0)
            val result = output.get(ValueLayout.ADDRESS, DATA_OFFSET).reinterpret(length.toLong())
            try {
                return result.toArray(ValueLayout.JAVA_BYTE)
            } finally {
                // Windows allocated the result; it frees it too.
                localFree.invokeWithArguments(result)
            }
        }
    }
}
