package com.nerijus.cadence.desktop.updates

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.nerijus.cadence.updates.AppUpdates
import com.nerijus.cadence.updates.UpdateState
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.awt.Desktop
import java.io.File
import java.io.IOException
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.time.Duration

/**
 * Keeps the Windows app up to date from the release `updates/windows.json` on main describes,
 * as Sparkle does for the Mac app from appcast.xml. An installed copy downloads the new MSI,
 * checks its size and SHA-256 against the feed, and restarts into it: a hidden PowerShell waits
 * for Cadence to close, runs the installer (per user, so without an administrator prompt), and
 * opens Cadence again. A copy run from the zip opens the release's page instead.
 */
class WindowsUpdater(
    override val currentVersion: String,
    private val scope: CoroutineScope,
    /** Where downloads wait to be installed: `%LOCALAPPDATA%\Cadence\Updates`. */
    private val directory: File,
    private val executable: File? = ProcessHandle.current().info().command().orElse(null)?.let(::File),
    private val isInstalled: Boolean = isInstalledCopy(executable, System.getenv("LOCALAPPDATA")?.let(::File)),
    private val feedUrl: String = WindowsRelease.FEED_URL,
    /** Where installers may come from: this repository's releases. */
    private val downloadPrefix: String = WindowsRelease.DOWNLOAD_PREFIX,
) : AppUpdates {
    override var state by mutableStateOf<UpdateState>(UpdateState.Idle)
        private set

    /** Closes the app, the same way as closing its window, so the installer can replace it. */
    var onRestart: () -> Unit = {}

    internal var release: WindowsRelease? = null
        private set
    private var job: Job? = null

    private val http = HttpClient.newBuilder()
        .followRedirects(HttpClient.Redirect.NORMAL)
        .connectTimeout(Duration.ofSeconds(15))
        .build()

    override fun check() = check(quietly = false)

    /** Checks without reporting a failure, as at launch, when nobody asked. */
    fun checkQuietly() = check(quietly = true)

    private fun check(quietly: Boolean) {
        if (job?.isActive == true) return
        if (!quietly) state = UpdateState.Checking
        job = scope.launch {
            state = try {
                val found = withContext(Dispatchers.IO) { fetchRelease() }
                release = found
                if (found != null && isNewer(found, currentVersion)) {
                    UpdateState.Available(found.version, canInstall = isInstalled)
                } else {
                    UpdateState.UpToDate
                }
            } catch (error: IOException) {
                if (quietly) UpdateState.Idle else UpdateState.Failed("Couldn't check for updates. Check your connection and try again.")
            }
        }
    }

    override fun install() {
        val found = release ?: return
        if (state !is UpdateState.Available || job?.isActive == true) return
        if (!isInstalled) {
            openPage(found.notes ?: found.url)
            return
        }
        state = UpdateState.Downloading(found.version, null)
        job = scope.launch {
            try {
                val installer = withContext(Dispatchers.IO) {
                    download(found) { fraction -> state = UpdateState.Downloading(found.version, fraction) }
                }
                state = UpdateState.Installing(found.version)
                withContext(Dispatchers.IO) { startInstaller(installer) }
                onRestart()
            } catch (error: IOException) {
                state = UpdateState.Failed(error.message ?: "The update couldn't be downloaded.")
            }
        }
    }

    /** Deletes installers left from an earlier update, once it's installed. */
    fun removeOldDownloads() {
        directory.listFiles()?.forEach { it.delete() }
    }

    private fun fetchRelease(): WindowsRelease? {
        val request = HttpRequest.newBuilder(URI(feedUrl))
            .timeout(Duration.ofSeconds(20))
            .header("User-Agent", "Cadence/$currentVersion (Windows)")
            .build()
        val response = http.send(request, HttpResponse.BodyHandlers.ofString())
        return when (response.statusCode()) {
            200 -> WindowsRelease.parse(response.body(), downloadPrefix)
            // No Windows release published yet.
            404 -> null
            else -> throw IOException("Update feed: HTTP ${response.statusCode()}")
        }
    }

    internal fun download(release: WindowsRelease, onProgress: (Float) -> Unit): File {
        directory.mkdirs()
        val target = File(directory, "Cadence-${release.version}.msi")
        val part = File(directory, target.name + ".part")
        val request = HttpRequest.newBuilder(URI(release.url))
            .timeout(Duration.ofMinutes(30))
            .header("User-Agent", "Cadence/$currentVersion (Windows)")
            .build()
        val response = http.send(request, HttpResponse.BodyHandlers.ofInputStream())
        if (response.statusCode() != 200) {
            response.body().close()
            throw IOException("The update couldn't be downloaded (HTTP ${response.statusCode()}).")
        }
        response.body().use { input ->
            part.outputStream().use { output ->
                val buffer = ByteArray(1 shl 16)
                var total = 0L
                var reported = -1
                while (true) {
                    val count = input.read(buffer)
                    if (count < 0) break
                    total += count
                    if (total > release.size) throw IOException("The update is larger than expected.")
                    output.write(buffer, 0, count)
                    val percent = (total * 100 / release.size).toInt()
                    if (percent != reported) {
                        reported = percent
                        onProgress(total.toFloat() / release.size)
                    }
                }
            }
        }
        if (part.length() != release.size || part.inputStream().use(::sha256) != release.sha256) {
            part.delete()
            throw IOException("The update didn't match its release, so it wasn't installed. Try again later.")
        }
        target.delete()
        if (!part.renameTo(target)) throw IOException("The update couldn't be saved.")
        return target
    }

    private fun startInstaller(installer: File) {
        val app = executable ?: throw IOException("Cadence couldn't find itself to restart.")
        val script = installerScript(ProcessHandle.current().pid(), "msiexec.exe", installer, File(directory, "install.log"), app)
        runPowerShell(script)
    }

    internal companion object {
        /**
         * Waits for process [pid] (Cadence) to close, installs [installer] with the installer's
         * own progress window and no questions, logging to [log], then opens [app] again.
         */
        fun installerScript(pid: Long, msiexec: String, installer: File, log: File, app: File): String {
            fun literal(text: String) = "'" + text.replace("'", "''") + "'"
            // msiexec takes one command line; each path goes in double quotes inside it.
            fun quotedPath(file: File) = "('\"' + ${literal(file.absolutePath)} + '\"')"
            return listOf(
                "Wait-Process -Id $pid -Timeout 60 -ErrorAction SilentlyContinue",
                // Chromium's helpers run from the app's folder and can outlive Cadence for a few
                // seconds; while they hold its files the installer fails (error 1306).
                "\$folder = ${literal(app.absoluteFile.parentFile.absolutePath + File.separator)}",
                "\$until = (Get-Date).AddSeconds(30)",
                "while ((Get-Date) -lt \$until -and (Get-Process | Where-Object { \$_.Path -and \$_.Path.StartsWith(\$folder, [StringComparison]::OrdinalIgnoreCase) })) { Start-Sleep -Milliseconds 500 }",
                "Start-Process ${literal(msiexec)} -Wait -ArgumentList @('/i', ${quotedPath(installer)}, '/passive', '/norestart', '/l*v', ${quotedPath(log)})",
                "Start-Process ${literal(app.absolutePath)}",
            ).joinToString("\n")
        }

        /** Runs [script] in a hidden PowerShell that outlives Cadence. It goes as
         *  -EncodedCommand, since Java passes quotes inside arguments to Windows as they are. */
        fun runPowerShell(script: String): Process {
            val encoded = java.util.Base64.getEncoder().encodeToString(script.toByteArray(Charsets.UTF_16LE))
            return ProcessBuilder("powershell.exe", "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-EncodedCommand", encoded)
                .redirectErrorStream(true)
                .redirectOutput(ProcessBuilder.Redirect.DISCARD)
                .start()
        }
    }

    private fun openPage(url: String) {
        runCatching { Desktop.getDesktop().browse(URI(url)) }
            .onFailure { state = UpdateState.Failed("Open $url to download the update.") }
    }
}
