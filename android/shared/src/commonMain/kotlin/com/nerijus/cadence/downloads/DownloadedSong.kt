package com.nerijus.cadence.downloads

import com.nerijus.cadence.lyrics.LyricLine
import com.nerijus.cadence.lyrics.Lyrics
import com.nerijus.cadence.model.Track
import com.nerijus.cadence.model.VideoKind
import org.json.JSONArray
import org.json.JSONObject

/** A song saved for offline listening: its YouTube video, files and lyrics. */
data class DownloadedSong(
    /** The YouTube video, matched already for catalog songs. */
    val track: Track,
    val audioFileName: String,
    val artworkFileName: String?,
    val bytes: Long,
    val downloadedAtMillis: Long,
    val lyrics: Lyrics?,
) {
    fun toJson(): JSONObject = JSONObject()
        .put("videoId", track.id)
        .put("title", track.title)
        .put("artist", track.artist)
        .put("artworkUrl", track.artworkUrl)
        .put("largeArtworkUrl", track.largeArtworkUrl)
        .put("duration", track.duration)
        .put("albumTitle", track.albumTitle)
        .put("releaseYear", track.releaseYear)
        .put("appleCatalogId", track.appleCatalogId)
        .put("videoKind", track.videoKind?.name)
        .put("audioFileName", audioFileName)
        .put("artworkFileName", artworkFileName)
        .put("bytes", bytes)
        .put("downloadedAt", downloadedAtMillis)
        .put("lyrics", lyrics?.let(::lyricsJson))

    companion object {
        fun fromJson(json: JSONObject): DownloadedSong? {
            fun text(name: String) = if (json.isNull(name)) null else json.optString(name).ifEmpty { null }
            val id = text("videoId") ?: return null
            val audioFileName = text("audioFileName") ?: return null
            return DownloadedSong(
                track = Track(
                    id = id,
                    title = json.optString("title"),
                    artist = json.optString("artist"),
                    artworkUrl = text("artworkUrl"),
                    largeArtworkUrl = text("largeArtworkUrl"),
                    duration = json.optDouble("duration").takeUnless(Double::isNaN),
                    albumTitle = text("albumTitle"),
                    releaseYear = if (json.isNull("releaseYear")) null else json.optInt("releaseYear"),
                    appleCatalogId = text("appleCatalogId"),
                    videoKind = text("videoKind")?.let { name -> VideoKind.entries.firstOrNull { it.name == name } },
                ),
                audioFileName = audioFileName,
                artworkFileName = text("artworkFileName"),
                bytes = json.optLong("bytes"),
                downloadedAtMillis = json.optLong("downloadedAt"),
                lyrics = json.optJSONObject("lyrics")?.let(::lyrics),
            )
        }

        private fun lyricsJson(lyrics: Lyrics): JSONObject = when (lyrics) {
            is Lyrics.Synced -> JSONObject().put("kind", "synced").put(
                "lines",
                JSONArray(lyrics.lines.map { JSONObject().put("time", it.time).put("end", it.end).put("text", it.text) }),
            )
            is Lyrics.Plain -> JSONObject().put("kind", "plain").put("text", lyrics.text)
            Lyrics.Instrumental -> JSONObject().put("kind", "instrumental")
        }

        private fun lyrics(json: JSONObject): Lyrics? = when (json.optString("kind")) {
            "synced" -> {
                val lines = json.optJSONArray("lines") ?: JSONArray()
                Lyrics.Synced(
                    (0 until lines.length()).mapNotNull { index ->
                        val line = lines.optJSONObject(index) ?: return@mapNotNull null
                        LyricLine(
                            id = index,
                            time = line.optDouble("time", 0.0),
                            end = line.optDouble("end").takeUnless(Double::isNaN),
                            text = line.optString("text"),
                        )
                    },
                )
            }
            "plain" -> Lyrics.Plain(json.optString("text"))
            "instrumental" -> Lyrics.Instrumental
            else -> null
        }
    }
}
