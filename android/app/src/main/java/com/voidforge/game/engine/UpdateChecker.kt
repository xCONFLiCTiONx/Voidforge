package com.voidforge.game.engine

import com.voidforge.game.BuildConfig
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

data class UpdateStatus(
    val currentVersion: String = BuildConfig.VERSION_NAME,
    val latestVersion: String = "",
    val updateAvailable: Boolean = false,
    val downloadUrl: String = "",
    val releasePageUrl: String = "",
    val statusText: String = "v${BuildConfig.VERSION_NAME}",
    val isChecking: Boolean = false
)

object UpdateChecker {
    const val REPO_OWNER = "xCONFLiCTiONx"
    const val REPO_NAME = "Voidforge"
    private const val LATEST_RELEASE_API_URL =
        "https://api.github.com/repos/$REPO_OWNER/$REPO_NAME/releases/latest"

    private val _status = MutableStateFlow(UpdateStatus())
    val status: StateFlow<UpdateStatus> = _status.asStateFlow()

    fun isNewerVersion(remoteTag: String, currentVersion: String): Boolean {
        val remote = parseVersionParts(remoteTag)
        val current = parseVersionParts(currentVersion)
        val len = maxOf(remote.size, current.size)
        for (i in 0 until len) {
            val r = if (i < remote.size) remote[i] else 0
            val c = if (i < current.size) current[i] else 0
            if (r > c) return true
            if (r < c) return false
        }
        return false
    }

    private fun parseVersionParts(raw: String): IntArray {
        val cleaned = raw.trim()
            .removePrefix("v")
            .removePrefix("V")
            .substringBefore('-')
        if (cleaned.isEmpty()) return intArrayOf(0)
        val parts = cleaned.split('.').filter { it.isNotEmpty() }
        return if (parts.isEmpty()) intArrayOf(0) else parts.map { it.toIntOrNull() ?: 0 }.toIntArray()
    }

    suspend fun checkForUpdate(silent: Boolean = false) {
        val current = BuildConfig.VERSION_NAME
        if (_status.value.isChecking) return
        _status.value = _status.value.copy(
            currentVersion = current,
            statusText = "Checking GitHub Releases...",
            isChecking = true
        )

        val result = withContext(Dispatchers.IO) {
            try {
                val conn = (URL(LATEST_RELEASE_API_URL).openConnection() as HttpURLConnection).apply {
                    requestMethod = "GET"
                    connectTimeout = 10_000
                    readTimeout = 10_000
                    setRequestProperty("User-Agent", "Voidforge-Android-Updater/1.0")
                    setRequestProperty("Accept", "application/vnd.github+json")
                }
                val code = conn.responseCode
                if (code !in 200..299) {
                    return@withContext UpdateStatus(
                        currentVersion = current,
                        statusText = if (silent) "v$current" else "Update check failed (HTTP $code)"
                    )
                }
                val body = conn.inputStream.bufferedReader().use { it.readText() }
                conn.disconnect()

                val root = JSONObject(body)
                val tagName = root.optString("tag_name", "")
                val htmlUrl = root.optString("html_url", "")
                var apkUrl = ""
                val assets = root.optJSONArray("assets")
                if (assets != null) {
                    for (i in 0 until assets.length()) {
                        val asset = assets.optJSONObject(i) ?: continue
                        val name = asset.optString("name", "")
                        val dl = asset.optString("browser_download_url", "")
                        if (name.endsWith(".apk", ignoreCase = true) && dl.isNotEmpty()) {
                            apkUrl = dl
                            break
                        }
                    }
                }

                val newer = isNewerVersion(tagName, current)
                val cleanTag = tagName.trimStart('v', 'V')
                UpdateStatus(
                    currentVersion = current,
                    latestVersion = cleanTag,
                    updateAvailable = newer,
                    downloadUrl = apkUrl,
                    releasePageUrl = htmlUrl,
                    statusText = if (newer) "Update available: v$cleanTag (current: v$current)" else "Up to date (v$current)"
                )
            } catch (e: Exception) {
                UpdateStatus(
                    currentVersion = current,
                    statusText = if (silent) "v$current" else "Update check error: ${e.message}"
                )
            }
        }
        _status.value = result
    }
}
