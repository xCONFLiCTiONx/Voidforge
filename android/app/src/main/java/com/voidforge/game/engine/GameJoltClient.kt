package com.voidforge.game.engine

import com.voidforge.game.model.ScoreboardCatalog
import com.voidforge.game.model.ScoreboardDef
import com.voidforge.game.model.ScoreboardEntry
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
    private val remoteTableIdsByName = ConcurrentHashMap<String, Int>()
    private val lastSubmittedScores = ConcurrentHashMap<String, Long>()
    @Volatile private var primaryTableId: Int? = null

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
        fetchScoreboardTables()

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

    fun fetchScoreboardTables() {
        if (privateKey.isEmpty()) return
        val (ok, _, root) = getJson("scores/tables/?game_id=${enc(gameId)}")
        if (!ok || root == null) return

        remoteTableIdsByName.clear()
        primaryTableId = null

        val resp = root.optJSONObject("response") ?: return
        val arr = resp.optJSONArray("tables") ?: return
        for (i in 0 until arr.length()) {
            val item = arr.optJSONObject(i) ?: continue
            val id = item.optString("id", "0").toIntOrNull() ?: item.optInt("id", 0)
            val name = item.optString("name", "").trim()
            val primaryRaw = item.optString("primary", "0")
            val isPrimary = primaryRaw == "1" || primaryRaw.equals("true", ignoreCase = true)
            if (id > 0) {
                if (name.isNotEmpty()) remoteTableIdsByName[name.lowercase()] = id
                if (isPrimary || primaryTableId == null) primaryTableId = id
            }
        }
    }

    private fun resolveTableId(def: ScoreboardDef): Int? {
        if (def.gameJoltTableId != null && def.gameJoltTableId > 0) return def.gameJoltTableId
        val mapped = remoteTableIdsByName[def.name.lowercase()]
        if (mapped != null && mapped > 0) return mapped
        if (def.isPrimary && primaryTableId != null && primaryTableId!! > 0) return primaryTableId
        return null
    }

    fun submitScore(def: ScoreboardDef, sortValue: Long, displayScore: String, force: Boolean = false): Boolean {
        if (!isAuthenticated || sortValue <= 0L) return false
        if (remoteTableIdsByName.isEmpty() && primaryTableId == null) fetchScoreboardTables()

        val tableId = resolveTableId(def) ?: return false
        if (tableId <= 0) return false
        if (!force && lastSubmittedScores[def.id.lowercase()] == sortValue) return false

        val (ok, _, _) = getJson(
            "scores/add/?game_id=${enc(gameId)}" +
                "&username=${enc(username)}" +
                "&user_token=${enc(userToken)}" +
                "&score=${enc(displayScore)}" +
                "&sort=$sortValue" +
                "&table_id=$tableId"
        )
        if (ok) {
            lastSubmittedScores[def.id.lowercase()] = sortValue
            return true
        }
        return false
    }

    fun syncAllScores(scores: List<Triple<ScoreboardDef, Long, String>>, force: Boolean = false): Int {
        if (!isAuthenticated) return 0
        if (remoteTableIdsByName.isEmpty() && primaryTableId == null) fetchScoreboardTables()

        var submitted = 0
        for ((def, sort, display) in scores) {
            if (submitScore(def, sort, display, force)) submitted++
        }
        return submitted
    }

    fun fetchScores(boardId: String, limit: Int = 25): Triple<Boolean, String, List<ScoreboardEntry>> {
        if (privateKey.isEmpty()) return Triple(false, "Private key not configured", emptyList())
        val def = ScoreboardCatalog.byId[boardId.lowercase()]
            ?: return Triple(false, "Unknown scoreboard", emptyList())

        if (remoteTableIdsByName.isEmpty() && primaryTableId == null) fetchScoreboardTables()
        val tableId = resolveTableId(def)
            ?: return Triple(false, "Scoreboard '${def.name}' not created on Game Jolt yet", emptyList())

        val clamped = limit.coerceIn(1, 100)
        val (ok, msg, root) = getJson("scores/?game_id=${enc(gameId)}&table_id=$tableId&limit=$clamped")
        if (!ok || root == null) return Triple(false, msg, emptyList())

        val list = mutableListOf<ScoreboardEntry>()
        val resp = root.optJSONObject("response")
        val arr = resp?.optJSONArray("scores")
        if (arr != null) {
            for (i in 0 until arr.length()) {
                val item = arr.optJSONObject(i) ?: continue
                val user = item.optString("user", "").trim()
                val guest = item.optString("guest", "").trim()
                val player = user.ifEmpty { guest.ifEmpty { "Pilot" } }
                val scoreText = item.optString("score", "")
                val sortVal = item.optString("sort", "0").toLongOrNull() ?: item.optLong("sort", 0L)
                val stored = item.optString("stored", "")
                list.add(ScoreboardEntry(i + 1, player, scoreText, sortVal, stored))
            }
        }
        return Triple(true, if (list.isNotEmpty()) "Loaded ${list.size} scores" else "No scores recorded yet", list)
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
        remoteTableIdsByName.clear()
        lastSubmittedScores.clear()
        primaryTableId = null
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
