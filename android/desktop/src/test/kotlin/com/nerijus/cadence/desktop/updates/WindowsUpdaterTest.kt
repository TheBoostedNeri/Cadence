package com.nerijus.cadence.desktop.updates

import com.nerijus.cadence.updates.UpdateState
import com.sun.net.httpserver.HttpServer
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.yield
import java.io.File
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.nio.file.Files
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Against a local server standing in for GitHub. Nothing is installed: only installed copies
 *  run the installer, and these say they aren't. */
class WindowsUpdaterTest {
    private val installer = ByteArray(300_000) { (it % 251).toByte() }
    private var feed: String? = null
    private val server = HttpServer.create(InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0).apply {
        createContext("/") { exchange ->
            val body = when (exchange.requestURI.path) {
                "/windows.json" -> feed?.toByteArray()
                "/download/Cadence-0.6.0.msi" -> installer
                else -> null
            }
            if (body == null) {
                exchange.sendResponseHeaders(404, -1)
            } else {
                exchange.sendResponseHeaders(200, body.size.toLong())
                exchange.responseBody.use { it.write(body) }
            }
            exchange.close()
        }
        start()
    }
    private val base = "http://127.0.0.1:${server.address.port}"
    private val directory = Files.createTempDirectory("cadence-updates").toFile()

    @AfterTest
    fun stop() {
        server.stop(0)
        directory.deleteRecursively()
    }

    private fun publish(version: String = "0.6.0", sha: String = sha256(installer.inputStream()), size: Int = installer.size) {
        feed = """{"version":"$version","url":"$base/download/Cadence-0.6.0.msi","size":$size,"sha256":"$sha"}"""
    }

    private fun updater(current: String = "0.5.0") = WindowsUpdater(
        currentVersion = current,
        scope = CoroutineScope(Dispatchers.Default),
        directory = directory,
        executable = File(directory, "Cadence.exe"),
        isInstalled = false,
        feedUrl = "$base/windows.json",
        downloadPrefix = "$base/download/",
    )

    private fun checked(updater: WindowsUpdater): UpdateState = runBlocking {
        updater.check()
        withTimeout(10_000) {
            while (updater.state == UpdateState.Checking) yield()
        }
        updater.state
    }

    @Test
    fun findsANewerVersion() {
        publish()
        assertEquals(UpdateState.Available("0.6.0", canInstall = false), checked(updater()))
        assertEquals(UpdateState.UpToDate, checked(updater(current = "0.6.0")))
    }

    @Test
    fun noFeedYetIsUpToDate() {
        assertEquals(UpdateState.UpToDate, checked(updater()))
    }

    @Test
    fun aFeedPointingElsewhereIsIgnored() {
        feed = """{"version":"9.0.0","url":"https://example.com/Cadence.msi","size":1,"sha256":"${"a".repeat(64)}"}"""
        assertEquals(UpdateState.UpToDate, checked(updater()))
    }

    @Test
    fun downloadsAndChecksTheInstaller() {
        publish()
        val updater = updater()
        checked(updater)
        val progress = mutableListOf<Float>()
        val file = updater.download(updater.release!!) { progress += it }
        assertContentEquals(installer, file.readBytes())
        assertEquals("Cadence-0.6.0.msi", file.name)
        assertEquals(1f, progress.last())
        assertFalse(File(directory, "Cadence-0.6.0.msi.part").exists())
    }

    @Test
    fun theRestartScriptWaitsThenInstallsThenReopens() {
        if (!System.getProperty("os.name").orEmpty().startsWith("Windows")) return
        // Stand-ins for msiexec and Cadence, in a folder whose name needs quoting.
        val folder = File(directory, "it's a folder").apply { mkdirs() }
        val record = File(folder, "record.txt")
        val msiexec = File(folder, "fake msiexec.cmd").apply {
            writeText(
                "@echo off\r\n" +
                    "tasklist /fi \"imagename eq cadence-check-helper.exe\" | find /i \"cadence-check-helper.exe\" >nul && " +
                    "echo a helper was still running >> \"${record.absolutePath}\"\r\n" +
                    "echo installer %* >> \"${record.absolutePath}\"\r\n",
            )
        }
        val app = File(folder, "fake Cadence.cmd").apply {
            writeText("@echo off\r\necho reopened >> \"${record.absolutePath}\"\r\n")
        }
        val installer = File(folder, "Cadence 0.6.0.msi").apply { writeText("msi") }
        val log = File(folder, "install.log")
        // Cadence, still closing.
        val cadence = ProcessBuilder("powershell.exe", "-NoProfile", "-Command", "Start-Sleep -Seconds 3").start()
        // One of Chromium's helpers, run from the app's folder, outliving Cadence by a few seconds.
        val helperExe = File(folder, "cadence-check-helper.exe")
        File(System.getenv("SystemRoot"), "System32\\PING.EXE").copyTo(helperExe, overwrite = true)
        val helper = ProcessBuilder(helperExe.absolutePath, "-n", "6", "127.0.0.1").redirectOutput(ProcessBuilder.Redirect.DISCARD).start()

        val script = WindowsUpdater.installerScript(cadence.pid(), msiexec.absolutePath, installer, log, app)
        val started = System.nanoTime()
        val runner = WindowsUpdater.runPowerShell(script)
        assertTrue(runner.waitFor(60, java.util.concurrent.TimeUnit.SECONDS), "The script didn't finish")
        // The fake app is started without waiting, so give it a moment to write.
        val deadline = System.currentTimeMillis() + 10_000
        while (record.readLinesOrEmpty().none { it.contains("reopened") } && System.currentTimeMillis() < deadline) Thread.sleep(100)

        assertTrue(!cadence.isAlive, "Cadence should have closed first")
        assertTrue(!helper.isAlive, "Chromium's helper should have closed first")
        assertTrue((System.nanoTime() - started) / 1_000_000 >= 4_000, "It didn't wait for Cadence and its helpers to close")
        val lines = record.readLinesOrEmpty().map { it.trim() }
        assertEquals(
            listOf("installer /i \"${installer.absolutePath}\" /passive /norestart /l*v \"${log.absolutePath}\"", "reopened"),
            lines,
        )
    }

    private fun File.readLinesOrEmpty() = if (exists()) readLines() else emptyList()

    @Test
    fun refusesAnInstallerThatDoesntMatch() {
        publish(sha = "b".repeat(64))
        val updater = updater()
        checked(updater)
        assertFailsWith<IOException> { updater.download(updater.release!!) {} }
        assertTrue(directory.listFiles().orEmpty().isEmpty(), "The bad download was kept")

        publish(size = installer.size - 1)
        checked(updater)
        assertFailsWith<IOException> { updater.download(updater.release!!) {} }
    }
}
