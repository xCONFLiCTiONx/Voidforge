package com.xconflict.game.engine

import org.json.JSONObject
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

data class SyncHealthResult(
    val ok: Boolean,
    val message: String,
    val latencyMs: Long = 0L
)

data class RemoteSaveEnvelope(
    val exists: Boolean,
    val profileId: String,
    val revision: Int = 0,
    val savedAtMs: Long = 0L,
    val deviceId: String = "",
    val progressScore: Long = 0L,
    val stateJson: JSONObject? = null,
    val error: String? = null
)

data class UploadResult(
    val ok: Boolean,
    val revision: Int = 0,
    val conflictReason: String? = null,
    val serverEnvelope: RemoteSaveEnvelope? = null,
    val error: String? = null
)

object CloudSyncClient {
    private val IPV4_REGEX = Regex("""^\d{1,3}(\.\d{1,3}){3}(:\d+)?(/.*)?$""")

    fun normalizeServerUrl(raw: String): String {
        val trimmed = raw.trim().trimEnd('/')
        if (trimmed.isBlank()) return ""
        if (trimmed.startsWith("http://", ignoreCase = true) || trimmed.startsWith("https://", ignoreCase = true)) {
            return trimmed
        }
        val lower = trimmed.lowercase()
        val isLocalIpOrHost = IPV4_REGEX.matches(trimmed) ||
            lower == "localhost" ||
            lower.startsWith("localhost:") ||
            lower.startsWith("[")
        val scheme = if (isLocalIpOrHost) "http://" else "https://"
        return scheme + trimmed
    }

    fun sanitizeProfileId(raw: String): String {
        val cleaned = raw.trim().replace(Regex("[^a-zA-Z0-9_-]"), "_")
        return cleaned.ifBlank { "default" }.take(48)
    }

    fun testHealth(rawUrl: String, syncKey: String): SyncHealthResult {
        val base = normalizeServerUrl(rawUrl)
        if (base.isBlank()) return SyncHealthResult(false, "Enter a server hostname or IP")
        val start = System.currentTimeMillis()
        return try {
            val conn = openConnection("$base/api/health", "GET", syncKey)
            val code = conn.responseCode
            val body = readBody(conn, code >= 400)
            val ms = System.currentTimeMillis() - start
            if (code in 200..299) {
                val json = JSONObject(body)
                if (json.optBoolean("ok", false)) {
                    SyncHealthResult(true, "Connected (${ms}ms)", ms)
                } else {
                    SyncHealthResult(false, "Unexpected response", ms)
                }
            } else {
                SyncHealthResult(false, "HTTP $code", ms)
            }
        } catch (e: Exception) {
            SyncHealthResult(false, e.message ?: e.javaClass.simpleName)
        }
    }

    fun fetchRemote(rawUrl: String, profileId: String, syncKey: String): RemoteSaveEnvelope? {
        val base = normalizeServerUrl(rawUrl)
        if (base.isBlank()) return null
        val prof = URLEncoder.encode(sanitizeProfileId(profileId), "UTF-8")
        return try {
            val conn = openConnection("$base/api/save?profile=$prof", "GET", syncKey)
            val code = conn.responseCode
            val body = readBody(conn, code >= 400)
            if (code !in 200..299) {
                return RemoteSaveEnvelope(
                    exists = false,
                    profileId = sanitizeProfileId(profileId),
                    error = "HTTP $code"
                )
            }
            parseEnvelope(JSONObject(body))
        } catch (e: Exception) {
            RemoteSaveEnvelope(
                exists = false,
                profileId = sanitizeProfileId(profileId),
                error = e.message ?: e.javaClass.simpleName
            )
        }
    }

    fun uploadSave(
        rawUrl: String,
        profileId: String,
        syncKey: String,
        deviceId: String,
        baseRevision: Int,
        savedAtMs: Long,
        stateJson: JSONObject,
        force: Boolean = false
    ): UploadResult {
        val base = normalizeServerUrl(rawUrl)
        if (base.isBlank()) return UploadResult(ok = false, error = "No sync server URL")
        val prof = URLEncoder.encode(sanitizeProfileId(profileId), "UTF-8")
        return try {
            val conn = openConnection("$base/api/save?profile=$prof", "PUT", syncKey).apply {
                doOutput = true
                setRequestProperty("Content-Type", "application/json; charset=utf-8")
            }
            val payload = JSONObject().apply {
                put("savedAtMs", savedAtMs)
                put("deviceId", deviceId)
                put("baseRevision", baseRevision)
                put("force", force)
                put("state", stateJson)
            }
            conn.outputStream.use { out ->
                out.write(payload.toString().toByteArray(Charsets.UTF_8))
            }
            val code = conn.responseCode
            val body = readBody(conn, code >= 400)
            val json = JSONObject(body)
            if (code in 200..299 && json.optBoolean("ok", false)) {
                UploadResult(ok = true, revision = json.optInt("revision", baseRevision + 1))
            } else if (code == 409) {
                val serverObj = json.optJSONObject("server")
                UploadResult(
                    ok = false,
                    conflictReason = json.optString("reason", "conflict"),
                    serverEnvelope = serverObj?.let { parseEnvelope(it.put("exists", true)) },
                    error = json.optString("reason", "Conflict")
                )
            } else {
                UploadResult(ok = false, error = json.optString("error", "HTTP $code"))
            }
        } catch (e: Exception) {
            UploadResult(ok = false, error = e.message ?: e.javaClass.simpleName)
        }
    }

    private fun parseEnvelope(json: JSONObject): RemoteSaveEnvelope {
        val exists = json.optBoolean("exists", json.has("state"))
        return RemoteSaveEnvelope(
            exists = exists,
            profileId = json.optString("profileId", "default"),
            revision = json.optInt("revision", 0),
            savedAtMs = json.optLong("savedAtMs", 0L),
            deviceId = json.optString("deviceId", ""),
            progressScore = json.optLong("progressScore", 0L),
            stateJson = json.optJSONObject("state"),
            error = json.optString("error", "").ifBlank { null }
        )
    }

    private fun openConnection(urlStr: String, method: String, syncKey: String): HttpURLConnection {
        val conn = (URL(urlStr).openConnection() as HttpURLConnection).apply {
            requestMethod = method
            connectTimeout = 8_000
            readTimeout = 10_000
            useCaches = false
            setRequestProperty("Accept", "application/json")
            if (syncKey.isNotBlank()) {
                setRequestProperty("X-Sync-Key", syncKey.trim())
            }
        }
        return conn
    }

    private fun readBody(conn: HttpURLConnection, isError: Boolean): String {
        val stream = if (isError) conn.errorStream ?: conn.inputStream else conn.inputStream
        if (stream == null) return "{}"
        return BufferedReader(InputStreamReader(stream, Charsets.UTF_8)).use { it.readText() }
    }
}
