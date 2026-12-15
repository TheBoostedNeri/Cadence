package com.nerijus.cadence.desktop.windows

import java.lang.foreign.Arena
import java.lang.foreign.FunctionDescriptor
import java.lang.foreign.Linker
import java.lang.foreign.MemoryLayout
import java.lang.foreign.MemorySegment
import java.lang.foreign.SymbolLookup
import java.lang.foreign.ValueLayout
import java.lang.foreign.ValueLayout.ADDRESS
import java.lang.foreign.ValueLayout.JAVA_INT
import java.lang.invoke.MethodHandle
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap

/**
 * Just enough of COM and the Windows Runtime, through the JDK's foreign function API, to use
 * Windows APIs that have no Java binding: activation factories, method calls by vtable slot,
 * strings and GUIDs. A WinRT object is a pointer to a pointer to its table of methods; the first
 * three are IUnknown's and the next three IInspectable's, so an interface's own methods start at
 * slot 6.
 */
internal object WinRt {
    private val linker = Linker.nativeLinker()
    private val combase = SymbolLookup.libraryLookup("combase", Arena.global())

    private fun function(name: String, descriptor: FunctionDescriptor): MethodHandle =
        linker.downcallHandle(combase.find(name).orElseThrow(), descriptor)

    private val roInitialize = function("RoInitialize", FunctionDescriptor.of(JAVA_INT, JAVA_INT))
    private val createString = function("WindowsCreateString", FunctionDescriptor.of(JAVA_INT, ADDRESS, JAVA_INT, ADDRESS))
    private val deleteString = function("WindowsDeleteString", FunctionDescriptor.of(JAVA_INT, ADDRESS))
    private val activationFactory = function("RoGetActivationFactory", FunctionDescriptor.of(JAVA_INT, ADDRESS, ADDRESS, ADDRESS))

    const val FIRST_METHOD = 6
    private const val RELEASE = 2
    private const val RO_INIT_MULTITHREADED = 1
    private const val RPC_E_CHANGED_MODE = 0x80010106.toInt()

    /** Joins this thread to the multithreaded apartment, which WinRT calls need. */
    fun initializeThread() {
        val result = roInitialize.invokeWithArguments(RO_INIT_MULTITHREADED) as Int
        // S_OK, S_FALSE (already initialized), or already in another apartment, which also works.
        if (result < 0 && result != RPC_E_CHANGED_MODE) throw ComException("RoInitialize", result)
    }

    /** Calls method [slot] of [target], whose own pointer goes first, with [arguments] after it. */
    fun call(target: MemorySegment, slot: Int, vararg arguments: Any): Int {
        val types = arrayOf<MemoryLayout>(ADDRESS) + arguments.map(::layoutOf)
        val handle = handles.getOrPut(types.toList()) { linker.downcallHandle(FunctionDescriptor.of(JAVA_INT, *types)) }
        val methods = target.reinterpret(ADDRESS.byteSize()).get(ADDRESS, 0).reinterpret((slot + 1) * ADDRESS.byteSize())
        val method = methods.getAtIndex(ADDRESS, slot.toLong())
        return handle.invokeWithArguments(method, target, *arguments) as Int
    }

    private val handles = ConcurrentHashMap<List<MemoryLayout>, MethodHandle>()

    private fun layoutOf(argument: Any): MemoryLayout = when (argument) {
        is MemorySegment -> ADDRESS
        is Int -> JAVA_INT
        is Long -> ValueLayout.JAVA_LONG
        is Double -> ValueLayout.JAVA_DOUBLE
        is Boolean -> ValueLayout.JAVA_BOOLEAN
        else -> error("No native type for ${argument::class}")
    }

    /** Calls method [slot] and throws if it failed. */
    fun check(target: MemorySegment, slot: Int, what: String, vararg arguments: Any) {
        val result = call(target, slot, *arguments)
        if (result < 0) throw ComException(what, result)
    }

    /** Calls method [slot], which hands back an object through its last argument. */
    fun get(arena: Arena, target: MemorySegment, slot: Int, what: String, vararg arguments: Any): MemorySegment {
        val out = arena.allocate(ADDRESS)
        check(target, slot, what, *arguments, out)
        return out.get(ADDRESS, 0).also { if (it == MemorySegment.NULL) throw ComException(what, 0) }
    }

    fun release(target: MemorySegment) {
        if (target != MemorySegment.NULL) call(target, RELEASE)
    }

    /** The activation factory of runtime class [className], as interface [iid]. */
    fun factory(arena: Arena, className: String, iid: UUID): MemorySegment = withString(className) { name ->
        val out = arena.allocate(ADDRESS)
        val result = activationFactory.invokeWithArguments(name, guid(arena, iid), out) as Int
        if (result < 0) throw ComException("RoGetActivationFactory($className)", result)
        out.get(ADDRESS, 0)
    }

    /** Runs [block] with [text] as an HSTRING, which the callee copies if it keeps it. */
    fun <T> withString(text: String, block: (MemorySegment) -> T): T = Arena.ofConfined().use { arena ->
        val chars = arena.allocateFrom(text, Charsets.UTF_16LE)
        val out = arena.allocate(ADDRESS)
        val result = createString.invokeWithArguments(chars, text.length, out) as Int
        if (result < 0) throw ComException("WindowsCreateString", result)
        val string = out.get(ADDRESS, 0)
        try {
            block(string)
        } finally {
            deleteString.invokeWithArguments(string)
        }
    }

    /** A GUID as Windows lays it out: one little-endian int and two shorts, then eight bytes. */
    fun guid(arena: Arena, uuid: UUID): MemorySegment = arena.allocate(16).also { it.copyFrom(MemorySegment.ofArray(guidBytes(uuid))) }

    fun guidBytes(uuid: UUID): ByteArray {
        val high = uuid.mostSignificantBits
        val buffer = ByteBuffer.allocate(16).order(ByteOrder.LITTLE_ENDIAN)
        buffer.putInt((high ushr 32).toInt())
        buffer.putShort((high ushr 16).toShort())
        buffer.putShort(high.toShort())
        buffer.order(ByteOrder.BIG_ENDIAN).putLong(uuid.leastSignificantBits)
        return buffer.array()
    }
}

internal class ComException(what: String, result: Int) :
    RuntimeException("$what failed: 0x%08X".format(result))
