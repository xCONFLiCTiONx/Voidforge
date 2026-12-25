package com.voidforge.game.model

enum class TrophyDifficulty {
    Bronze,
    Silver,
    Gold,
    Platinum
}

data class TrophyDef(
    val id: String,
    val title: String,
    val description: String,
    val difficulty: TrophyDifficulty,
    val category: String,
    val gameJoltTrophyId: Int? = null
)

object TrophyCatalog {
    const val GAMEJOLT_GAME_ID = "1136707"

    val all: List<TrophyDef> = listOf(
        // Mining
        TrophyDef("first_ore", "First Vein", "Mine 100 m3 of asteroid ore.", TrophyDifficulty.Bronze, "Mining"),
        TrophyDef("deep_core_miner", "Deep-Core Veteran", "Mine 10,000 m3 of asteroid ore.", TrophyDifficulty.Silver, "Mining"),
        TrophyDef("strip_titan", "Asteroid Stripper", "Mine 100,000 m3 of asteroid ore.", TrophyDifficulty.Gold, "Mining"),

        // Combat
        TrophyDef("first_blood", "First Blood", "Destroy your first pirate vessel.", TrophyDifficulty.Bronze, "Combat"),
        TrophyDef("bounty_hunter", "Bounty Hunter", "Destroy 25 pirate vessels.", TrophyDifficulty.Silver, "Combat"),
        TrophyDef("void_reaper", "Void Reaper", "Destroy 150 pirate vessels.", TrophyDifficulty.Gold, "Combat"),
        TrophyDef("alien_encounter", "Into the Rift", "Venture into Alien Space.", TrophyDifficulty.Silver, "Combat"),

        // Exploration & Contracts
        TrophyDef("relic_hunter", "Relic Hunter", "Crack 5 hidden stashes.", TrophyDifficulty.Bronze, "Exploration"),
        TrophyDef("master_cracker", "Vault Breaker", "Crack 25 hidden stashes.", TrophyDifficulty.Silver, "Exploration"),
        TrophyDef("agent_contractor", "Trusted Contractor", "Complete 10 Agent Contracts.", TrophyDifficulty.Silver, "Contracts"),

        // Industry & Moons
        TrophyDef("moon_pioneer", "Lunar Pioneer", "Deploy your first Moon Extractor.", TrophyDifficulty.Bronze, "Industry"),
        TrophyDef("moon_baron", "Moon Baron", "Operate 4 Moon Extractors simultaneously.", TrophyDifficulty.Silver, "Industry"),
        TrophyDef("foreman_boss", "Industrialist", "Hire a Mining Foreman crew.", TrophyDifficulty.Silver, "Industry"),

        // Fleet & Wingman
        TrophyDef("fleet_commander", "Fleet Commander", "Own 4 different ship hulls.", TrophyDifficulty.Bronze, "Fleet"),
        TrophyDef("armada_admiral", "Armada Admiral", "Own 8 different ship hulls.", TrophyDifficulty.Gold, "Fleet"),
        TrophyDef("wingman_bond", "Trusted Wingman", "Hire a contract Wingman.", TrophyDifficulty.Bronze, "Fleet"),

        // Wealth & Sovereignty
        TrophyDef("first_million", "Millionaire", "Reach 1,000,000 CR net worth.", TrophyDifficulty.Bronze, "Wealth"),
        TrophyDef("hundred_million", "Tycoon", "Reach 100,000,000 CR net worth.", TrophyDifficulty.Silver, "Wealth"),
        TrophyDef("first_sovereignty", "Star Sovereign", "Conquer your first star system.", TrophyDifficulty.Gold, "Sovereignty"),
        TrophyDef("voidforge_victor", "Lord of the Void", "Achieve Voidforge Victory.", TrophyDifficulty.Platinum, "Sovereignty")
    )

    val byId: Map<String, TrophyDef> = all.associateBy { it.id.lowercase() }

    fun isConditionMet(trophyId: String, s: GameState): Boolean = when (trophyId) {
        "first_ore" -> s.wealth.totalOreMinedM3 >= 100.0
        "deep_core_miner" -> s.wealth.totalOreMinedM3 >= 10_000.0
        "strip_titan" -> s.wealth.totalOreMinedM3 >= 100_000.0

        "first_blood" -> s.wealth.totalRatsDestroyed >= 1
        "bounty_hunter" -> s.wealth.totalRatsDestroyed >= 25
        "void_reaper" -> s.wealth.totalRatsDestroyed >= 150
        "alien_encounter" -> s.inAlienSpace || s.alienWaveNumber > 0

        "relic_hunter" -> s.wealth.totalStashesCracked >= 5
        "master_cracker" -> s.wealth.totalStashesCracked >= 25
        "agent_contractor" -> s.completedContractsCount >= 10

        "moon_pioneer" -> s.moonExtractors.size >= 1
        "moon_baron" -> s.moonExtractors.size >= 4
        "foreman_boss" -> s.hiredForemen.size >= 1

        "fleet_commander" -> s.ownedShipIds.size >= 4
        "armada_admiral" -> s.ownedShipIds.size >= 8
        "wingman_bond" -> s.wingmanHired

        "first_million" -> s.estimateNetWorth() >= 1_000_000L
        "hundred_million" -> s.estimateNetWorth() >= 100_000_000L
        "first_sovereignty" -> s.conqueredSystems.size >= 1
        "voidforge_victor" -> s.hasWonGame
        else -> false
    }
}

data class ScoreboardDef(
    val id: String,
    val name: String,
    val description: String,
    val isPrimary: Boolean = false,
    val gameJoltTableId: Int? = null
)

data class ScoreboardEntry(
    val rank: Int,
    val playerName: String,
    val scoreText: String,
    val sortValue: Long,
    val storedAt: String
)

object ScoreboardCatalog {
    val all: List<ScoreboardDef> = listOf(
        ScoreboardDef("net_worth", "Net Worth", "Total empire net worth in Credits (CR).", isPrimary = true),
        ScoreboardDef("pirates_destroyed", "Pirates Destroyed", "Total pirate vessels destroyed."),
        ScoreboardDef("ore_mined", "Ore Mined", "Total asteroid ore mined (m3)."),
        ScoreboardDef("stashes_cracked", "Stashes Cracked", "Total hidden stashes cracked."),
        ScoreboardDef("systems_conquered", "Systems Conquered", "Total star systems conquered.")
    )

    val byId: Map<String, ScoreboardDef> = all.associateBy { it.id.lowercase() }

    private fun fmt(v: Long): String = "%,d".format(v)

    fun evaluate(boardId: String, s: GameState): Pair<Long, String> = when (boardId.lowercase()) {
        "net_worth" -> {
            val v = maxOf(0L, s.estimateNetWorth())
            v to "${fmt(v)} CR"
        }
        "pirates_destroyed" -> {
            val v = maxOf(0L, s.wealth.totalRatsDestroyed.toLong())
            v to "${fmt(v)} Pirates"
        }
        "ore_mined" -> {
            val v = maxOf(0L, s.wealth.totalOreMinedM3.toLong())
            v to "${fmt(v)} m3"
        }
        "stashes_cracked" -> {
            val v = maxOf(0L, s.wealth.totalStashesCracked.toLong())
            v to "${fmt(v)} Stashes"
        }
        "systems_conquered" -> {
            val v = maxOf(0L, s.conqueredSystems.size.toLong())
            v to "${fmt(v)} Systems"
        }
        else -> 0L to "0"
    }
}
