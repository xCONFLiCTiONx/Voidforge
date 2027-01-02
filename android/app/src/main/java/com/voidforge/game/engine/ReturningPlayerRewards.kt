package com.voidforge.game.engine

import java.io.File

/**
 * Strictly read-only detection of sibling game save files on disk so returning players
 * receive a modest, thematic one-time-per-profile thank-you reward. Games remain completely
 * separate and never read contents of, write to, or modify each other's save files.
 *
 * On Android 11+ scoped storage safely blocks cross-app reads; probes degrade cleanly to empty.
 */
object ReturningPlayerRewards {
    data class RewardGrant(
        val sourceGameId: String,
        val sourceGameName: String,
        val creditsReward: Long,
        val moduleIds: List<String>,
        val note: String
    )

    private data class GameProbe(
        val id: String,
        val displayName: String,
        val existsOnDisk: () -> Boolean,
        val creditsReward: Long,
        val moduleIds: List<String>,
        val note: String
    )

    private val probes = listOf(
        GameProbe(
            id = "deepcore",
            displayName = "DeepCore",
            existsOnDisk = {
                hasFile("/storage/emulated/0/Android/data/com.UnityTechnologies.URPBlank/files/deepcore_save.json") ||
                    hasFile("/storage/emulated/0/Android/data/com.DeepCore.DeepCore/files/deepcore_save.json")
            },
            creditsReward = 0L,
            moduleIds = listOf("bm_mod_ice_harvester_mk1"),
            note = "A Blackmarket Cryo Harvesting Beam I (+30% yield, -12% cycle, -10% cap, +15% range) has been placed in your station hangar — ready to fit onto your Frostbite Cryo-Barge."
        ),
        GameProbe(
            id = "the_unseen",
            displayName = "The Unseen",
            existsOnDisk = {
                hasMatchingFile("/storage/emulated/0/Android/data/com.burrowbound.theunseen/files", "save")
            },
            creditsReward = 15_000L,
            moduleIds = emptyList(),
            note = "Thank you for playing The Unseen — enjoy a small supply stipend in Voidforge."
        )
    )

    fun detectUnclaimedRewards(alreadyClaimedIds: Set<String>): List<RewardGrant> {
        val claimedLower = alreadyClaimedIds.map { it.lowercase() }.toSet()
        return probes.mapNotNull { probe ->
            if (probe.id.lowercase() in claimedLower) return@mapNotNull null
            val found = runCatching { probe.existsOnDisk() }.getOrDefault(false)
            if (!found) null
            else RewardGrant(
                sourceGameId = probe.id,
                sourceGameName = probe.displayName,
                creditsReward = probe.creditsReward,
                moduleIds = probe.moduleIds,
                note = probe.note
            )
        }
    }

    private fun hasFile(path: String): Boolean =
        runCatching { File(path).exists() }.getOrDefault(false)

    private fun hasMatchingFile(dirPath: String, prefix: String): Boolean =
        runCatching {
            val dir = File(dirPath)
            dir.exists() && dir.isDirectory &&
                (dir.listFiles()?.any { it.isFile && it.name.startsWith(prefix, ignoreCase = true) } == true)
        }.getOrDefault(false)
}
