package com.voidforge.game.engine

import com.voidforge.game.model.TrophyCatalog
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap

/**
 * Game Jolt Game API v1.2 client for Voidforge Android (Game ID: 1136707).
 * Handles user authentication, session heartbeat, and trophy synchronization.
 */
class GameJoltClient {
    companion object {
        private const val BASE_URL = "https://api.gamejolt.com/api/game/v1_2/"
    }

    private val gameId = TrophyCatalog.GAMEJOLT_GAME_ID
    @Volatile private var privateKey = ""
    @Volatile private var username = ""
    @Volatile private var userToken = ""

    private val remoteTrophyIdsByTitle = ConcurrentHashMap<String, Int>()
    private val remoteAchievedIds = ConcurrentHashMap.newKeySet<Int>()

    @Volatile var isAuthenticated = false
        private set
    @Volatile var sessionOpen = false
        private set
    @Volatile var statusText = "Not signed in"
        private set

    fun signIn(
        user: String,
        token: String,
        key: String,
        locallyUnlockedIds: Collection<String>
    ): Pair<Boolean, String> {
        username = user.trim()
        userToken = token.trim()
        privateKey = key.trim()
        isAuthenticated = false
        sessionOpen = false

        if (privateKey.isEmpty()) {
            statusText = "Private key not configured"
            return false to statusText
        }
        if (username.isEmpty() || userToken.isEmpty()) {
            statusText = "Enter Game Jolt username and token"
            return false to statusText
        }

        statusText = "Authenticating..."
        val (authOk, authMsg, _) = getJson(
            "users/auth/?game_id=${enc(gameId)}&username=${enc(username)}&user_token=${enc(userToken)}"
        )
        if (!authOk) {
            statusText = "Auth failed: $authMsg"
            return false to statusText
        }

        isAuthenticated = true
        statusText = "Signed in as $username"

        val (sessOk, _, _) = getJson(
            "sessions/open/?game_id=${enc(gameId)}&username=${enc(username)}&user_token=${enc(userToken)}"
        )
        sessionOpen = sessOk

        fetchRemoteTrophies()

        var synced = 0
        for (localId in locallyUnlockedIds) {
            if (syncTrophy(localId)) synced++
        }

        statusText = if (synced > 0) "Connected as $username ($synced synced)" else "Connected as $username"
        return true to statusText
    }

    fun fetchRemoteTrophies() {
        if (!isAuthenticated) return
        val (ok, _, root) = getJson(
            "trophies/?game_id=${enc(gameId)}&username=${enc(username)}&user_token=${enc(userToken)}"
        )
        if (!ok || root == null) return

        remoteTrophyIdsByTitle.clear()
        remoteAchievedIds.clear()

        val resp = root.optJSONObject("response") ?: return
        val arr = resp.optJSONArray("trophies") ?: return
        for (i in 0 until arr.length()) {
            val item = arr.optJSONObject(i) ?: continue
            val id = item.optString("id", "0").toIntOrNull() ?: item.optInt("id", 0)
            val title = item.optString("title", "").trim()
            if (id > 0 && title.isNotEmpty()) {
                remoteTrophyIdsByTitle[title.lowercase()] = id
                val achRaw = item.optString("achieved", "false")
                if (achRaw.isNotBlank() && !achRaw.equals("false", ignoreCase = true)) {
                    remoteAchievedIds.add(id)
                }
            }
        }
    }

    fun syncTrophy(localTrophyId: String): Boolean {
        if (!isAuthenticated) return false
        val def = TrophyCatalog.byId[localTrophyId.lowercase()] ?: return false
        val gjId = def.gameJoltTrophyId ?: remoteTrophyIdsByTitle[def.title.lowercase()] ?: return false
        if (gjId <= 0 || remoteAchievedIds.contains(gjId)) return false

        val (ok, _, _) = getJson(
            "trophies/add-achieved/?game_id=${enc(gameId)}&username=${enc(username)}&user_token=${enc(userToken)}&trophy_id=$gjId"
        )
        if (ok) {
            remoteAchievedIds.add(gjId)
            return true
        }
        return false
    }

    fun pingSession() {
        if (!isAuthenticated || !sessionOpen) return
        getJson("sessions/ping/?game_id=${enc(gameId)}&username=${enc(username)}&user_token=${enc(userToken)}&status=active")
    }

    fun signOut() {
        if (isAuthenticated && sessionOpen) {
            try {
                getJson("sessions/close/?game_id=${enc(gameId)}&username=${enc(username)}&user_token=${enc(userToken)}")
            } catch (_: Throwable) { }
        }
        isAuthenticated = false
        sessionOpen = false
        remoteTrophyIdsByTitle.clear()
        remoteAchievedIds.clear()
        statusText = "Not signed in"
    }

    private fun getJson(endpointAndQuery: String): Triple<Boolean, String, JSONObject?> {
        return try {
            val unsignedUrl = BASE_URL + endpointAndQuery
            val sig = md5Hex(unsignedUrl + privateKey)
            val signedUrl = "$unsignedUrl&signature=$sig"

            val conn = (URL(signedUrl).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                connectTimeout = 10_000
                readTimeout = 10_000
            }
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            val body = stream?.bufferedReader()?.use { it.readText() } ?: ""
            conn.disconnect()

            if (code !in 200..299) return Triple(false, "HTTP $code", null)
            val root = JSONObject(body)
            val resp = root.optJSONObject("response")
            val ok = resp?.optString("success", "false").equals("true", ignoreCase = true)
            val msg = resp?.optString("message", "") ?: ""
            Triple(ok, if (ok) "OK" else msg.ifBlank { "Request failed" }, root)
        } catch (t: Throwable) {
            Triple(false, t.message ?: "Network error", null)
        }
    }

    private fun enc(s: String): String = URLEncoder.encode(s, "UTF-8")

    private fun md5Hex(input: String): String {
        val bytes = MessageDigest.getInstance("MD5").digest(input.toByteArray(Charsets.UTF_8))
        val sb = StringBuilder(bytes.size * 2)
        for (b in bytes) sb.append(String.format("%02x", b))
        return sb.toString()
    }
}
