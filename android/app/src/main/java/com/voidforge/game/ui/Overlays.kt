package com.voidforge.game.ui

import android.content.Intent
import android.graphics.Paint
import android.graphics.Typeface
import android.net.Uri
import androidx.compose.ui.platform.LocalContext
import com.voidforge.game.engine.UpdateChecker
import kotlinx.coroutines.launch
import androidx.compose.animation.core.*
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.voidforge.game.engine.GameEngine
import com.voidforge.game.engine.formatCr
import com.voidforge.game.engine.formatDuration
import com.voidforge.game.engine.formatSec
import com.voidforge.game.model.*
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.random.Random

@Composable
fun OverlayHost(state: GameState, engine: GameEngine) {
    if (state.showAlienWarningModal) {
        AlienWarningDialog(engine)
    }
    if (state.showFriendlyFireWarningModal) {
        FriendlyFireWarningDialog(state, engine)
    }

    if (state.activeOverlay == ActiveOverlay.NONE) return

    if (state.activeOverlay == ActiveOverlay.STATION && state.flightMode != FlightMode.DOCKED) {
        LaunchedEffect(Unit) {
            engine.setOverlay(ActiveOverlay.NONE)
        }
        return
    }

    if (state.activeOverlay == ActiveOverlay.STATION && state.flightMode == FlightMode.DOCKED) {
        val pulseTransition = rememberInfiniteTransition(label = "dockPulse")
        val pulseAlpha by pulseTransition.animateFloat(
            initialValue = 0.45f,
            targetValue = 1.0f,
            animationSpec = infiniteRepeatable(
                animation = tween(durationMillis = 1200, easing = FastOutSlowInEasing),
                repeatMode = RepeatMode.Reverse
            ),
            label = "dockPulseAlpha"
        )

        // Docked Starport view leaves the left 28% open to showcase the 3D Starport & ship!
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color(0x3A05070C))
                .displayCutoutPadding()
                .padding(8.dp)
        ) {
            Row(modifier = Modifier.fillMaxSize(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                // Left 3D Starport Showcase Callout
                Box(
                    modifier = Modifier
                        .weight(0.28f)
                        .fillMaxHeight()
                        .padding(4.dp)
                ) {
                    TacticalGlassSurface(
                        cornerRadius = 13.dp,
                        accentColor = XColors.Green,
                        showCornerTicks = true,
                        modifier = Modifier.align(Alignment.BottomStart).fillMaxWidth()
                    ) {
                        Column(modifier = Modifier.padding(11.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Box(
                                    Modifier
                                        .size(8.dp)
                                        .alpha(pulseAlpha)
                                        .clip(CircleShape)
                                        .background(XColors.Green)
                                )
                                Text(
                                    text = "STARPORT SANCTUARY",
                                    color = XColors.Green,
                                    fontSize = 9.sp,
                                    fontWeight = FontWeight.ExtraBold,
                                    letterSpacing = 0.6.sp
                                )
                            }
                            Text(state.activeShip.name, color = XColors.TextPrimary, fontSize = 13.5.sp, fontWeight = FontWeight.ExtraBold)
                            Text("Hull, Armor & Shields 100% Repaired", color = XColors.TextMuted, fontSize = 9.sp)
                            Row(horizontalArrangement = Arrangement.spacedBy(5.dp)) {
                                MiniInfoChip("STAB +${state.playerWarpStability()}", XColors.Cyan)
                                MiniInfoChip("ALIGN ${state.activeShip.alignTimeSec}s", XColors.OrangeBright)
                            }
                            Spacer(Modifier.height(2.dp))
                            Button(
                                onClick = { engine.undock() },
                                modifier = Modifier.fillMaxWidth(),
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                shape = RoundedCornerShape(8.dp),
                                contentPadding = PaddingValues(vertical = 7.dp)
                            ) {
                                Icon(Icons.Rounded.FlightTakeoff, null, modifier = Modifier.size(15.dp))
                                Spacer(Modifier.width(5.dp))
                                Text("UNDOCK INTO TETHER", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.4.sp)
                            }
                        }
                    }
                }

                // Right Starport Services Panel
                TacticalGlassSurface(
                    cornerRadius = 14.dp,
                    accentColor = XColors.Orange,
                    topGlowAlpha = 0.55f,
                    modifier = Modifier.weight(0.72f).fillMaxHeight()
                ) {
                    StationOverlay(state, engine)
                }
            }
        }
        return
    }

    // Daily Login Rewards popup
    val pendingBonus = state.pendingLoginBonus
    if (pendingBonus != null) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color(0xD805070C))
                .padding(16.dp),
            contentAlignment = Alignment.Center
        ) {
            TacticalGlassSurface(
                cornerRadius = 14.dp,
                accentColor = Color(0xFFFFB82E),
                topGlowAlpha = 0.7f,
                modifier = Modifier.fillMaxWidth(0.86f)
            ) {
                Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = if (pendingBonus.dayStreak == 1) "★ FIRST LOGIN BONUS — +5.00M CR! ★" else "★ DAILY LOGIN REWARDS — DAY ${pendingBonus.dayStreak} STREAK ★",
                        color = Color(0xFFFFD13B),
                        fontSize = 14.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                    Text(
                        text = "Streak Schedule: Day 1 = 5M CR | Day 2 = +1M CR | Day 3 = +2M CR | +1M CR every consecutive day!",
                        color = XColors.Cyan,
                        fontSize = 10.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                    Text(pendingBonus.summary, color = XColors.TextPrimary, fontSize = 11.sp)
                    Text("★ CREDITS: +${formatCr(pendingBonus.creditsReward)}", color = Color(0xFFFFD13B), fontSize = 13.sp, fontWeight = FontWeight.ExtraBold)
                    pendingBonus.mineralsReward.forEach { (m, qty) ->
                        Text("◆ ${m.displayName}: +$qty -> Station Hangar", color = XColors.Cyan, fontSize = 11.sp)
                    }
                    pendingBonus.lootReward.forEach { (l, qty) ->
                        Text("✦ ${l.displayName}: +$qty -> Station Hangar", color = XColors.Purple, fontSize = 11.sp)
                    }
                    if (pendingBonus.grantsFreeInsurance) {
                        Text("★ DAY 7 BONUS: FREE HULL INSURANCE APPLIED!", color = XColors.Green, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                    }
                    Button(
                        onClick = { engine.claimDailyLoginBonus() },
                        modifier = Modifier.fillMaxWidth().height(42.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = Color(0xFF0A0D14)),
                        shape = RoundedCornerShape(8.dp)
                    ) {
                        Text("CLAIM DAY ${pendingBonus.dayStreak} REWARDS (+${formatCr(pendingBonus.creditsReward)})", fontWeight = FontWeight.ExtraBold)
                    }
                }
            }
        }
        return
    }

    // Returning Player Reward popup (cross-game read-only save detection)
    val veteranReward = state.pendingVeteranReward
    if (veteranReward != null) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(Color(0xD805070C))
                .padding(16.dp),
            contentAlignment = Alignment.Center
        ) {
            TacticalGlassSurface(
                cornerRadius = 14.dp,
                accentColor = XColors.Orange,
                topGlowAlpha = 0.7f,
                modifier = Modifier.fillMaxWidth(0.86f)
            ) {
                Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = "★ THANK YOU, RETURNING PILOT ★",
                        color = Color(0xFFFFD13B),
                        fontSize = 14.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                    Text(
                        text = "DETECTED SAVE ON DISK: ${veteranReward.sourceGameNames.joinToString(", ").uppercase()}",
                        color = XColors.Cyan,
                        fontSize = 10.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                    Text(
                        text = "Thank you for playing my other game(s)! Here is a small one-time thank-you gift for this Voidforge pilot profile.",
                        color = XColors.TextPrimary,
                        fontSize = 11.sp
                    )
                    veteranReward.moduleIds.forEach { modId ->
                        val modName = GameCatalog.moduleById[modId]?.name ?: modId
                        Text("◆ $modName -> Station Hangar (fits Frostbite Cryo-Barge)", color = XColors.Cyan, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                    }
                    if (veteranReward.totalCreditsReward > 0L) {
                        Text("★ CREDITS: +${formatCr(veteranReward.totalCreditsReward)}", color = Color(0xFFFFD13B), fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                    }
                    veteranReward.notes.forEach { note ->
                        Text(note, color = XColors.TextMuted, fontSize = 10.sp)
                    }
                    Button(
                        onClick = { engine.dismissVeteranReward() },
                        modifier = Modifier.fillMaxWidth().height(42.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = Color(0xFF0A0D14)),
                        shape = RoundedCornerShape(8.dp)
                    ) {
                        Text("THANK YOU — CONTINUE", fontWeight = FontWeight.ExtraBold)
                    }
                }
            }
        }
        return
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(Color(0xBF05070C))
            .displayCutoutPadding()
            .padding(8.dp)
    ) {
        TacticalGlassSurface(
            cornerRadius = 14.dp,
            accentColor = XColors.Orange,
            topGlowAlpha = 0.55f,
            modifier = Modifier.fillMaxSize()
        ) {
            Box(modifier = Modifier.fillMaxSize()) {
                when (state.activeOverlay) {
                    ActiveOverlay.STAR_MAP -> StarMapOverlay(state, engine)
                    ActiveOverlay.MOONS -> MoonFarmingOverlay(state, engine)
                    ActiveOverlay.CONQUEST -> ConquestOverlay(state, engine)
                    ActiveOverlay.SKILLS -> SkillsOverlay(state, engine)
                    ActiveOverlay.WEALTH -> WealthOverlay(state, engine)
                    ActiveOverlay.CARGO -> CargoOverlay(state, engine)
                    ActiveOverlay.MINING_GUIDE -> MiningGuideOverlay(state, engine)
                    ActiveOverlay.CONTRACTS -> ContractsOverlay(state, engine)
                    ActiveOverlay.TROPHIES -> TrophiesOverlay(state, engine)
                    ActiveOverlay.SETTINGS -> SettingsOverlay(state, engine)
                    ActiveOverlay.VICTORY -> VictoryOverlay(state, engine)
                    else -> {
                        LaunchedEffect(state.activeOverlay) {
                            engine.setOverlay(ActiveOverlay.NONE)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun MiniInfoChip(text: String, color: Color) {
    Box(
        modifier = Modifier
            .background(color.copy(alpha = 0.14f), RoundedCornerShape(5.dp))
            .border(0.8.dp, color.copy(alpha = 0.45f), RoundedCornerShape(5.dp))
            .padding(horizontal = 6.dp, vertical = 2.dp)
    ) {
        Text(text, color = color, fontSize = 8.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
    }
}

@Composable
private fun OverlayHeader(
    title: String,
    subtitle: String,
    credits: Long,
    icon: ImageVector? = null,
    primaryActionLabel: String? = null,
    onPrimaryAction: (() -> Unit)? = null,
    onClose: () -> Unit
) {
    Column {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .background(
                    Brush.horizontalGradient(
                        listOf(Color(0xD9111623), Color(0xD90B0E17))
                    )
                )
                .padding(horizontal = 14.dp, vertical = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(9.dp),
                modifier = Modifier.weight(1f)
            ) {
                if (icon != null) {
                    Box(
                        modifier = Modifier
                            .size(32.dp)
                            .clip(RoundedCornerShape(9.dp))
                            .background(
                                Brush.verticalGradient(
                                    listOf(XColors.Orange.copy(alpha = 0.28f), XColors.OrangeTint)
                                )
                            )
                            .border(1.dp, XColors.Orange.copy(alpha = 0.72f), RoundedCornerShape(9.dp)),
                        contentAlignment = Alignment.Center
                    ) {
                        Icon(icon, contentDescription = null, tint = XColors.OrangeBright, modifier = Modifier.size(18.dp))
                    }
                }
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = title,
                        color = XColors.TextPrimary,
                        fontSize = 14.sp,
                        fontWeight = FontWeight.ExtraBold,
                        letterSpacing = 0.4.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                    Text(
                        text = subtitle,
                        color = XColors.OrangeBright,
                        fontSize = 9.5.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
            }
            Spacer(Modifier.width(8.dp))
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Box(
                    modifier = Modifier
                        .background(XColors.OrangeTint.copy(alpha = 0.85f), RoundedCornerShape(7.dp))
                        .border(1.dp, XColors.Orange.copy(alpha = 0.45f), RoundedCornerShape(7.dp))
                        .padding(horizontal = 9.dp, vertical = 4.dp)
                ) {
                    Text(
                        text = formatCr(credits),
                        color = XColors.Gold,
                        fontSize = 11.5.sp,
                        fontWeight = FontWeight.ExtraBold,
                        style = TnumStyle
                    )
                }
                if (primaryActionLabel != null && onPrimaryAction != null) {
                    Button(
                        onClick = onPrimaryAction,
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                        shape = RoundedCornerShape(8.dp),
                        contentPadding = PaddingValues(horizontal = 11.dp, vertical = 5.dp)
                    ) {
                        Text(primaryActionLabel, fontWeight = FontWeight.ExtraBold, fontSize = 10.5.sp)
                    }
                }
                OutlinedButton(
                    onClick = onClose,
                    border = BorderStroke(1.dp, XColors.BorderHover),
                    shape = RoundedCornerShape(8.dp),
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 5.dp)
                ) {
                    Text("CLOSE", color = XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.Bold, letterSpacing = 0.4.sp)
                }
            }
        }
        HorizontalDivider(color = XColors.BorderDark)
    }
}

@Composable
private fun StationOverlay(state: GameState, engine: GameEngine) {
    var tab by remember { mutableIntStateOf(0) } // 0=Hangar/Refine, 1=Manufacturing, 2=Shipyard, 3=Fitting, 4=Citadel
    val sov = state.conqueredSystems[state.currentSystemId]
    val sovMarketBonus = if (sov?.hasOutpost == true) 0.10 else 0.0
    val sovRefineBonus = if (sov?.hasOutpost == true) 8 else 0
    val marketPct = ((state.currentSystem.marketPriceMultiplier + sovMarketBonus) * 100).toInt()
    val readyJobsCount = state.manufacturingJobs.count { it.completed }
    val mfgTabTitle = if (readyJobsCount > 0) "MANUFACTURING ($readyJobsCount)" else "MANUFACTURING"
    val regStanding = state.getRegionStanding()

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = state.currentSiteName,
            subtitle = "${state.currentSystem.name} (${formatSec(state.currentSystem.security)}) • Market $marketPct% • Police Standing: ${if (regStanding > 0) "+$regStanding" else "$regStanding"}",
            credits = state.credits,
            icon = Icons.Rounded.HomeWork,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        if (regStanding < 0) {
            Row(
                modifier = Modifier.fillMaxWidth().background(Color(0xCC2A1014)).padding(horizontal = 12.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text("REGIONAL BOUNTY ACTIVE (${state.currentSystem.region}: $regStanding)", color = XColors.Red, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                Button(
                    onClick = { engine.payRegionalBounty() },
                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange)
                ) {
                    Text("PAY BOUNTY (${formatCr(state.getRegionalBountyCost())}) -> 0", color = Color.White, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                }
            }
        }
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .background(Color(0x900C101A))
                .padding(horizontal = 12.dp, vertical = 6.dp)
        ) {
            TacticalSegmentedTabBar(
                tabs = listOf("HANGAR & REFINE", mfgTabTitle, "SHIPYARD", "SHIP LAYOUT", "STARPORT", "TRADE"),
                selectedIndex = tab,
                onSelect = { tab = it }
            )
        }

        when (tab) {
            0 -> {
                var hangarSubTab by remember { mutableIntStateOf(0) } // 0 = Local Hangar, 1 = Places
                Column(modifier = Modifier.fillMaxSize().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    TacticalSegmentedTabBar(
                        tabs = listOf("LOCAL HANGAR", "PLACES"),
                        selectedIndex = hangarSubTab,
                        onSelect = { hangarSubTab = it }
                    )
                    if (hangarSubTab == 1) {
                        var filterSystemId by remember { mutableStateOf<String?>(null) } // null = ALL STATIONS
                        var destSystemId by remember(state.currentSystemId) { mutableStateOf(state.currentSystemId) }
                        var destDropdownOpen by remember { mutableStateOf(false) }
                        var selectedItems by remember { mutableStateOf(setOf<StationItemKey>()) }

                        val stationEntries = GalaxyMap.systems.mapNotNull { sys ->
                            val h = if (sys.id == state.currentSystemId) {
                                StationHangarStorage(state.hangarOres, state.hangarMinerals, state.hangarMoonOres, state.hangarLoot)
                            } else state.stationHangars[sys.id]
                            if (h != null && !h.isEmpty()) sys to h else null
                        }
                        if (filterSystemId != null && stationEntries.none { it.first.id == filterSystemId }) {
                            filterSystemId = null
                        }

                        data class PlacesItemRow(
                            val key: StationItemKey,
                            val sys: StarSystemDef,
                            val name: String,
                            val catTag: String,
                            val catColor: Color,
                            val qty: Int,
                            val baseVal: Long,
                            val marketVal: Long
                        )

                        val allItems = buildList {
                            for ((sys, h) in stationEntries) {
                                h.ores.entries.filter { it.value > 0 }.forEach { (o, q) ->
                                    add(PlacesItemRow(
                                        StationItemKey(sys.id, StationItemCategory.ORE, o.ordinal),
                                        sys, o.displayName, "ORE", XColors.OrangeBright, q, o.basePrice * q,
                                        engine.estimateStationItemSellValue(state, sys.id, StationItemCategory.ORE, o.ordinal, q)
                                    ))
                                }
                                h.minerals.entries.filter { it.value > 0 }.forEach { (m, q) ->
                                    add(PlacesItemRow(
                                        StationItemKey(sys.id, StationItemCategory.MINERAL, m.ordinal),
                                        sys, m.displayName, "MINERAL", XColors.Cyan, q, m.basePrice * q,
                                        engine.estimateStationItemSellValue(state, sys.id, StationItemCategory.MINERAL, m.ordinal, q)
                                    ))
                                }
                                h.moonOres.entries.filter { it.value > 0 }.forEach { (m, q) ->
                                    add(PlacesItemRow(
                                        StationItemKey(sys.id, StationItemCategory.MOON_ORE, m.ordinal),
                                        sys, m.displayName, "MOON", XColors.Purple, q, m.basePrice * q,
                                        engine.estimateStationItemSellValue(state, sys.id, StationItemCategory.MOON_ORE, m.ordinal, q)
                                    ))
                                }
                                h.loot.entries.filter { it.value > 0 }.forEach { (l, q) ->
                                    add(PlacesItemRow(
                                        StationItemKey(sys.id, StationItemCategory.LOOT, l.ordinal),
                                        sys, l.displayName, "LOOT", XColors.Green, q, l.basePrice * q,
                                        engine.estimateStationItemSellValue(state, sys.id, StationItemCategory.LOOT, l.ordinal, q)
                                    ))
                                }
                            }
                        }

                        val validKeys = allItems.map { it.key }.toSet()
                        val activeSelected = selectedItems.filter { it in validKeys }.toSet()
                        val visibleItems = if (filterSystemId == null) allItems else allItems.filter { it.sys.id == filterSystemId }
                        val destSys = GalaxyMap.systemById[destSystemId] ?: state.currentSystem

                        val selectedRows = allItems.filter { it.key in activeSelected }
                        val movableRows = selectedRows.filter { it.sys.id != destSys.id }
                        val selectedSellTotal = selectedRows.sumOf { it.marketVal }
                        var selectedMoveFee = 0L
                        var selectedMoveHops = 0
                        movableRows.groupBy { it.sys.id }.forEach { (originId, grp) ->
                            val hops = GalaxyMap.getJumpDistance(originId, destSys.id)
                            selectedMoveHops += hops
                            selectedMoveFee += engine.calculateTransferFee(grp.sumOf { it.baseVal }, hops)
                        }

                        val ownsFreighter = engine.ownsFreighter(state)
                        val freighterBlockReason = engine.getFreighterDispatchBlockReason(state)
                        val freighterDurSec = engine.getFreighterHaulDurationMs(selectedMoveHops) / 1000L

                        // 1. Active Freighter Haul Banner
                        val activeHaul = state.activeFreighterHaul
                        if (activeHaul != null) {
                            val now = System.currentTimeMillis()
                            val totalMs = maxOf(1L, activeHaul.endsAtMs - activeHaul.startedAtMs)
                            val remMs = maxOf(0L, activeHaul.endsAtMs - now)
                            val frac = ((now - activeHaul.startedAtMs).toFloat() / totalMs.toFloat()).coerceIn(0f, 1f)
                            val toName = GalaxyMap.systemById[activeHaul.toSystemId]?.let { it.stationName ?: it.name } ?: activeHaul.toSystemId
                            TacticalGlassSurface(cornerRadius = 9.dp, accentColor = XColors.Cyan) {
                                Column(modifier = Modifier.fillMaxWidth().padding(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                    Text(
                                        "TITAN FREIGHTER IN TRANSIT • ${activeHaul.fromLabel} -> $toName (${activeHaul.hops}j • FREE)",
                                        color = XColors.Cyan, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold
                                    )
                                    Text(
                                        "Hauling ${activeHaul.cargo.totalUnits()} units • ETA: ${formatDuration((remMs + 999L) / 1000L)}",
                                        color = XColors.TextMuted, fontSize = 9.sp, style = TnumStyle
                                    )
                                    LinearProgressIndicator(
                                        progress = { frac },
                                        modifier = Modifier.fillMaxWidth().height(5.dp),
                                        color = XColors.Cyan,
                                        trackColor = XColors.BgDark
                                    )
                                }
                            }
                        }

                        // 2. Station Filter Strip (ALL STATIONS + each station)
                        val totalAllVal = stationEntries.sumOf { it.second.estimateValue() }
                        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            item {
                                val sel = filterSystemId == null
                                OutlinedButton(
                                    onClick = { filterSystemId = null },
                                    colors = ButtonDefaults.outlinedButtonColors(
                                        containerColor = if (sel) XColors.Cyan.copy(alpha = 0.22f) else XColors.BgDark,
                                        contentColor = if (sel) XColors.Cyan else XColors.TextMuted
                                    ),
                                    border = BorderStroke(1.dp, if (sel) XColors.Cyan else XColors.BorderDark),
                                    shape = RoundedCornerShape(7.dp),
                                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                                ) {
                                    Text("ALL (${stationEntries.size}) • ${formatCr(totalAllVal)}", fontSize = 9.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
                                }
                            }
                            items(stationEntries) { (sys, h) ->
                                val sel = filterSystemId == sys.id
                                val isCur = sys.id == state.currentSystemId
                                val j = GalaxyMap.getJumpDistance(state.currentSystemId, sys.id)
                                val tag = if (isCur) "[HERE]" else "${j}j"
                                val accent = if (isCur) XColors.Green else XColors.Orange
                                OutlinedButton(
                                    onClick = { filterSystemId = sys.id },
                                    colors = ButtonDefaults.outlinedButtonColors(
                                        containerColor = if (sel) accent.copy(alpha = 0.22f) else XColors.BgDark,
                                        contentColor = if (sel) accent else XColors.TextPrimary
                                    ),
                                    border = BorderStroke(1.dp, if (sel) accent else XColors.BorderDark),
                                    shape = RoundedCornerShape(7.dp),
                                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                                ) {
                                    Text("${sys.name} $tag (${formatCr(h.estimateValue())})", fontSize = 9.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                                }
                            }
                        }

                        // 3. Selection & Destination Controls
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            OutlinedButton(
                                onClick = { selectedItems = activeSelected + visibleItems.map { it.key } },
                                shape = RoundedCornerShape(6.dp),
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)
                            ) { Text("ALL (${visibleItems.size})", fontSize = 8.5.sp, fontWeight = FontWeight.Bold) }

                            OutlinedButton(
                                onClick = { selectedItems = emptySet() },
                                shape = RoundedCornerShape(6.dp),
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)
                            ) { Text("CLEAR", fontSize = 8.5.sp, fontWeight = FontWeight.Bold) }

                            Box {
                                OutlinedButton(
                                    onClick = { destDropdownOpen = true },
                                    border = BorderStroke(1.dp, XColors.Cyan),
                                    shape = RoundedCornerShape(6.dp),
                                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)
                                ) {
                                    Text("TO: ${destSys.name}", color = XColors.Cyan, fontSize = 9.sp, fontWeight = FontWeight.ExtraBold)
                                }
                                DropdownMenu(
                                    expanded = destDropdownOpen,
                                    onDismissRequest = { destDropdownOpen = false }
                                ) {
                                    GalaxyMap.systems.forEach { sys ->
                                        val j = GalaxyMap.getJumpDistance(state.currentSystemId, sys.id)
                                        val jLabel = if (sys.id == state.currentSystemId) "[HERE]" else "${j}j"
                                        DropdownMenuItem(
                                            text = { Text("${sys.name} $jLabel — ${sys.stationName ?: sys.name}", fontSize = 11.sp) },
                                            onClick = {
                                                destSystemId = sys.id
                                                destDropdownOpen = false
                                            }
                                        )
                                    }
                                }
                            }
                        }

                        // Action Buttons Row
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Button(
                                onClick = {
                                    engine.transferSelectedItems(movableRows.map { it.key }, destSys.id, useFreighter = false)
                                    selectedItems = activeSelected - movableRows.map { it.key }.toSet()
                                },
                                enabled = movableRows.isNotEmpty(),
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                shape = RoundedCornerShape(7.dp),
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)
                            ) {
                                Text(
                                    if (movableRows.isNotEmpty()) "MOVE ${movableRows.size} (${selectedMoveHops}j • ${formatCr(selectedMoveFee)})" else "COURIER MOVE",
                                    fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle
                                )
                            }

                            if (ownsFreighter) {
                                Button(
                                    onClick = {
                                        engine.transferSelectedItems(movableRows.map { it.key }, destSys.id, useFreighter = true)
                                        selectedItems = activeSelected - movableRows.map { it.key }.toSet()
                                    },
                                    enabled = movableRows.isNotEmpty() && freighterBlockReason == null,
                                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Cyan.copy(alpha = 0.25f), contentColor = XColors.Cyan),
                                    border = BorderStroke(1.dp, if (movableRows.isNotEmpty() && freighterBlockReason == null) XColors.Cyan else XColors.BorderDark),
                                    shape = RoundedCornerShape(7.dp),
                                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)
                                ) {
                                    Text(
                                        if (movableRows.isNotEmpty()) "FREIGHTER (FREE • ${formatDuration(freighterDurSec)})" else "FREIGHTER (FREE)",
                                        fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle
                                    )
                                }
                            }

                            Button(
                                onClick = {
                                    engine.sellSelectedStationItems(selectedRows.map { it.key })
                                    selectedItems = activeSelected - selectedRows.map { it.key }.toSet()
                                },
                                enabled = selectedRows.isNotEmpty(),
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                                shape = RoundedCornerShape(7.dp),
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)
                            ) {
                                Text(
                                    if (selectedRows.isNotEmpty()) "SELL (+${formatCr(selectedSellTotal)})" else "SELL",
                                    fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle
                                )
                            }
                        }

                        // 4. Item List
                        LazyColumn(verticalArrangement = Arrangement.spacedBy(5.dp)) {
                            if (visibleItems.isEmpty()) {
                                item {
                                    Text("No items stored here yet.", color = XColors.TextMuted, fontSize = 11.sp, modifier = Modifier.padding(10.dp))
                                }
                            }
                            items(visibleItems, key = { "${it.key.systemId}_${it.key.category}_${it.key.enumOrdinal}" }) { row ->
                                val checked = row.key in activeSelected
                                val isHere = row.sys.id == state.currentSystemId
                                val hopsToDest = GalaxyMap.getJumpDistance(row.sys.id, destSys.id)
                                val locLabel = buildString {
                                    append(row.sys.name)
                                    if (isHere) append(" [HERE]")
                                    if (hopsToDest > 0) append(" • ${hopsToDest}j to ${destSys.name}")
                                    else append(" • at dest")
                                }
                                TacticalGlassSurface(cornerRadius = 8.dp, accentColor = if (checked) XColors.Cyan else row.catColor.copy(alpha = 0.45f)) {
                                    Row(
                                        modifier = Modifier.fillMaxWidth().padding(horizontal = 6.dp, vertical = 5.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(6.dp)
                                    ) {
                                        Checkbox(
                                            checked = checked,
                                            onCheckedChange = { c ->
                                                selectedItems = if (c) activeSelected + row.key else activeSelected - row.key
                                            },
                                            modifier = Modifier.size(22.dp)
                                        )
                                        Column(modifier = Modifier.weight(1f)) {
                                            Row(horizontalArrangement = Arrangement.spacedBy(5.dp), verticalAlignment = Alignment.CenterVertically) {
                                                Text("[${row.catTag}]", color = row.catColor, fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold)
                                                Text("${row.name} x${row.qty}", color = XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                                            }
                                            Text(locLabel, color = XColors.TextMuted, fontSize = 8.5.sp, style = TnumStyle)
                                        }
                                        Button(
                                            onClick = {
                                                engine.sellStationItem(row.key.systemId, row.key.category, row.key.enumOrdinal, row.qty)
                                                selectedItems = activeSelected - row.key
                                            },
                                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Green.copy(alpha = 0.22f), contentColor = XColors.Green),
                                            border = BorderStroke(1.dp, XColors.Green),
                                            shape = RoundedCornerShape(6.dp),
                                            contentPadding = PaddingValues(horizontal = 7.dp, vertical = 2.dp)
                                        ) {
                                            Text("SELL +${formatCr(row.marketVal)}", fontSize = 8.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
                                        }
                                    }
                                }
                            }
                        }
                    } else {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        val eff = 52 + ((state.skillLevels[SkillType.REPROCESSING] ?: 1) - 1) * 4 + sovRefineBonus
                        Button(
                            onClick = { engine.refineAllOres() },
                            enabled = state.hangarOres.isNotEmpty(),
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.OrangeTint, contentColor = XColors.OrangeBright),
                            border = BorderStroke(1.dp, if (state.hangarOres.isNotEmpty()) XColors.Orange else XColors.BorderDark),
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Icon(Icons.Rounded.PrecisionManufacturing, null, modifier = Modifier.size(14.dp))
                            Spacer(Modifier.width(5.dp))
                            Text("REFINE ALL ORE ($eff%)", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                        Button(
                            onClick = { engine.sellAllHangarItems() },
                            enabled = state.estimateHangarValue() > 0L,
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            val mult = state.currentSystem.marketPriceMultiplier + sovMarketBonus
                            val sellTotal = (state.estimateHangarValue() * mult).toLong()
                            Icon(Icons.Rounded.Sell, null, modifier = Modifier.size(14.dp))
                            Spacer(Modifier.width(5.dp))
                            Text("SELL ALL (+${formatCr(sellTotal)})", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
                        }
                        if (state.activeShip.shipClass == ShipClass.HAULER) {
                            Button(
                                onClick = { engine.loadAllHangarIntoFreighter() },
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Purple, contentColor = Color.White),
                                shape = RoundedCornerShape(8.dp)
                            ) {
                                Text("LOAD ALL", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                            }
                        }
                        val remoteVal = engine.getOtherStationsAssetValue(state)
                        if (remoteVal > 0L) {
                            val fee = engine.getConsolidateAllFee(state)
                            Button(
                                onClick = { engine.transferAllAssetsToCurrentStation() },
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Cyan.copy(alpha = 0.22f), contentColor = XColors.Cyan),
                                border = BorderStroke(1.dp, XColors.Cyan),
                                shape = RoundedCornerShape(8.dp)
                            ) {
                                Text("TRANSFER ALL (${formatCr(fee)})", fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
                            }
                        }
                    }

                    LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        val mult = state.currentSystem.marketPriceMultiplier + sovMarketBonus
                        val activeOres = state.hangarOres.entries.filter { it.value > 0 }
                        val activeMoons = state.hangarMoonOres.entries.filter { it.value > 0 }
                        val activeLoot = state.hangarLoot.entries.filter { it.value > 0 }
                        val activeMinerals = state.hangarMinerals.entries.filter { it.value > 0 }

                        val totalOreCr = activeOres.sumOf { (o, q) -> engine.calculateSellPayout(o.basePrice, q, mult) }
                        val totalMoonCr = activeMoons.sumOf { (m, q) -> engine.calculateSellPayout(m.basePrice, q, mult) }
                        val totalLootCr = activeLoot.sumOf { (l, q) -> engine.calculateSellPayout(l.basePrice, q, mult) }
                        val totalMinCr = activeMinerals.sumOf { (m, q) -> engine.calculateSellPayout(m.basePrice, q, mult) }

                        if (activeOres.isEmpty() && activeMoons.isEmpty() && activeLoot.isEmpty() && activeMinerals.isEmpty()) {
                            item {
                                TacticalGlassSurface(cornerRadius = 10.dp) {
                                    Text(
                                        text = "Starport Hangar is empty. Undock, mine asteroid belts, harvest moons, or crack stashes & pirate wrecks!",
                                        color = XColors.TextMuted,
                                        fontSize = 11.5.sp,
                                        modifier = Modifier.padding(14.dp)
                                    )
                                }
                            }
                        }

                        if (activeOres.isNotEmpty()) {
                            item {
                                Row(
                                    modifier = Modifier.fillMaxWidth().padding(top = 4.dp, bottom = 2.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Text("RAW ORES", color = XColors.Orange, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                                    Button(
                                        onClick = { engine.sellAllHangarOres() },
                                        colors = ButtonDefaults.buttonColors(containerColor = XColors.OrangeTint, contentColor = XColors.OrangeBright),
                                        shape = RoundedCornerShape(4.dp),
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                                        modifier = Modifier.height(24.dp)
                                    ) {
                                        Text("Sell All Ores (+${formatCr(totalOreCr)})", fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                                    }
                                }
                            }
                            items(activeOres) { (ore, qty) ->
                                val itemVal = engine.calculateSellPayout(ore.basePrice, qty, mult)
                                HangarSellRow(
                                    name = ore.displayName,
                                    sub = "Raw Ore • ${qty}u",
                                    value = formatCr(itemVal),
                                    color = Color(ore.colorHex),
                                    qty = qty,
                                    onSellOne = { engine.sellHangarOre(ore, 1) },
                                    onSellHalf = { engine.sellHangarOre(ore, qty / 2) },
                                    onSellAll = { engine.sellHangarOre(ore, qty) }
                                )
                            }
                        }

                        if (activeMoons.isNotEmpty()) {
                            item {
                                Row(
                                    modifier = Modifier.fillMaxWidth().padding(top = 6.dp, bottom = 2.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Text("MOON ORES", color = Color(0xFF60A5FA), fontSize = 11.sp, fontWeight = FontWeight.Bold)
                                    Button(
                                        onClick = { engine.sellAllHangarMoonOres() },
                                        colors = ButtonDefaults.buttonColors(containerColor = Color(0x3060A5FA), contentColor = Color(0xFF60A5FA)),
                                        shape = RoundedCornerShape(4.dp),
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                                        modifier = Modifier.height(24.dp)
                                    ) {
                                        Text("Sell All Moons (+${formatCr(totalMoonCr)})", fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                                    }
                                }
                            }
                            items(activeMoons) { (moon, qty) ->
                                val itemVal = engine.calculateSellPayout(moon.basePrice, qty, mult)
                                HangarSellRow(
                                    name = moon.displayName,
                                    sub = "Moon Material • ${qty}u",
                                    value = formatCr(itemVal),
                                    color = Color(moon.colorHex),
                                    qty = qty,
                                    onSellOne = { engine.sellHangarMoonOre(moon, 1) },
                                    onSellHalf = { engine.sellHangarMoonOre(moon, qty / 2) },
                                    onSellAll = { engine.sellHangarMoonOre(moon, qty) }
                                )
                            }
                        }

                        if (activeLoot.isNotEmpty()) {
                            item {
                                Row(
                                    modifier = Modifier.fillMaxWidth().padding(top = 6.dp, bottom = 2.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Text("SALVAGE & LOOT", color = Color(0xFFC084FC), fontSize = 11.sp, fontWeight = FontWeight.Bold)
                                    Button(
                                        onClick = { engine.sellAllHangarLoot() },
                                        colors = ButtonDefaults.buttonColors(containerColor = Color(0x30C084FC), contentColor = Color(0xFFC084FC)),
                                        shape = RoundedCornerShape(4.dp),
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                                        modifier = Modifier.height(24.dp)
                                    ) {
                                        Text("Sell All Loot (+${formatCr(totalLootCr)})", fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                                    }
                                }
                            }
                            items(activeLoot) { (loot, qty) ->
                                val itemVal = engine.calculateSellPayout(loot.basePrice, qty, mult)
                                HangarSellRow(
                                    name = loot.displayName,
                                    sub = "Salvage / Stash • ${qty}u",
                                    value = formatCr(itemVal),
                                    color = Color(loot.colorHex),
                                    qty = qty,
                                    onSellOne = { engine.sellHangarLoot(loot, 1) },
                                    onSellHalf = { engine.sellHangarLoot(loot, qty / 2) },
                                    onSellAll = { engine.sellHangarLoot(loot, qty) }
                                )
                            }
                        }

                        if (activeMinerals.isNotEmpty()) {
                            item {
                                Row(
                                    modifier = Modifier.fillMaxWidth().padding(top = 6.dp, bottom = 2.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Text("REFINED MINERALS", color = Color(0xFF38BDF8), fontSize = 11.sp, fontWeight = FontWeight.Bold)
                                    Button(
                                        onClick = { engine.sellAllHangarMinerals() },
                                        colors = ButtonDefaults.buttonColors(containerColor = Color(0x3038BDF8), contentColor = Color(0xFF38BDF8)),
                                        shape = RoundedCornerShape(4.dp),
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                                        modifier = Modifier.height(24.dp)
                                    ) {
                                        Text("Sell All Minerals (+${formatCr(totalMinCr)})", fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                                    }
                                }
                            }
                            items(activeMinerals) { (min, qty) ->
                                val itemVal = engine.calculateSellPayout(min.basePrice, qty, mult)
                                HangarSellRow(
                                    name = min.displayName,
                                    sub = "Refined Mineral • ${qty}u",
                                    value = formatCr(itemVal),
                                    color = Color(min.colorHex),
                                    qty = qty,
                                    onSellOne = { engine.sellHangarMineral(min, 1) },
                                    onSellHalf = { engine.sellHangarMineral(min, qty / 2) },
                                    onSellAll = { engine.sellHangarMineral(min, qty) }
                                )
                            }
                        }
                    }
                    }
                }
            }

            1 -> {
                val activeLines = state.manufacturingJobs.count { !it.completed }
                val maxLines = state.maxManufacturingSlots()
                val mult = state.currentSystem.marketPriceMultiplier + sovMarketBonus
                val skillValMult = state.manufacturingValueMultiplier()
                val skillTimeMult = state.manufacturingTimeMultiplier()
                val readyJobs = state.manufacturingJobs.filter { it.completed }
                val readyTotalCr = readyJobs.sumOf { job ->
                    val r = ManufacturingCatalog.recipeById[job.recipeId]
                    if (r != null) (r.baseSellPrice * job.quantity * mult * skillValMult).toLong() else 0L
                }

                LazyColumn(
                    modifier = Modifier.fillMaxSize().padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    item {
                        TacticalGlassSurface(cornerRadius = 10.dp, accentColor = XColors.Orange) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        "OFFLINE INDUSTRIAL MANUFACTURING  •  LINES: $activeLines / $maxLines",
                                        color = XColors.OrangeBright,
                                        fontSize = 10.5.sp,
                                        fontWeight = FontWeight.ExtraBold,
                                        style = TnumStyle
                                    )
                                    Text(
                                        "Craft components from refined ore & moon mats for ~2x+ profit. Runs offline! Industrial Production Lv ${state.skillLevels[SkillType.MANUFACTURING] ?: 1}: +${((skillValMult - 1.0) * 100).toInt()}% Value, -${((1.0 - skillTimeMult) * 100).toInt()}% Time.",
                                        color = XColors.TextMuted,
                                        fontSize = 9.5.sp
                                    )
                                }
                                if (readyJobs.isNotEmpty()) {
                                    Button(
                                        onClick = { engine.collectAllCompletedManufacturingJobs() },
                                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                                        shape = RoundedCornerShape(8.dp)
                                    ) {
                                        Text("DELIVER ALL (+${formatCr(readyTotalCr)})", fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
                                    }
                                }
                            }
                        }
                    }

                    if (state.manufacturingJobs.isNotEmpty()) {
                        item { TacticalSectionHeader("PRODUCTION QUEUE", XColors.Cyan) }
                        items(state.manufacturingJobs) { job ->
                            val recipe = ManufacturingCatalog.recipeById[job.recipeId] ?: return@items
                            val now = System.currentTimeMillis()
                            val totalMs = (job.endsAtMs - job.startedAtMs).coerceAtLeast(1000L)
                            val prog = if (job.completed) 1f else ((now - job.startedAtMs).toFloat() / totalMs).coerceIn(0f, 1f)
                            val remSec = ((job.endsAtMs - now) / 1000L).coerceAtLeast(0L)
                            val payout = (recipe.baseSellPrice * job.quantity * mult * skillValMult).toLong()
                            TacticalGlassSurface(
                                cornerRadius = 10.dp,
                                accentColor = if (job.completed) XColors.Green else XColors.Cyan.copy(alpha = 0.7f)
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth().padding(10.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.SpaceBetween
                                ) {
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                        Text(
                                            "${job.quantity}x ${recipe.name}",
                                            color = XColors.TextPrimary,
                                            fontSize = 12.sp,
                                            fontWeight = FontWeight.Bold
                                        )
                                        Text(
                                            if (job.completed) "READY • Sell Value: ${formatCr(payout)}"
                                            else "In Progress • ${formatDuration(remSec)} left • Est. ${formatCr(payout)}",
                                            color = if (job.completed) XColors.Green else XColors.Cyan,
                                            fontSize = 9.5.sp,
                                            style = TnumStyle
                                        )
                                        TacticalStatBar(
                                            if (job.completed) "COMPLETE" else "BUILDING",
                                            prog,
                                            if (job.completed) XColors.Green else XColors.Cyan,
                                            Modifier.fillMaxWidth(0.82f)
                                        )
                                    }
                                    if (job.completed) {
                                        Button(
                                            onClick = { engine.collectManufacturingJob(job.id) },
                                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                                            shape = RoundedCornerShape(8.dp)
                                        ) {
                                            Text("SELL +${formatCr(payout)}", fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
                                        }
                                    } else {
                                        MiniInfoChip(formatDuration(remSec), XColors.Cyan)
                                    }
                                }
                            }
                        }
                    }

                    item { TacticalSectionHeader("INDUSTRIAL BLUEPRINTS (REFINE ORE FIRST)", XColors.OrangeBright) }
                    items(ManufacturingCatalog.recipes) { recipe ->
                        val hasSlot = activeLines < maxLines
                        val can1 = hasSlot &&
                            recipe.mineralCosts.all { (m, req) -> (state.hangarMinerals[m] ?: 0) >= req } &&
                            recipe.moonOreCosts.all { (m, req) -> (state.hangarMoonOres[m] ?: 0) >= req }
                        val can5 = hasSlot &&
                            recipe.mineralCosts.all { (m, req) -> (state.hangarMinerals[m] ?: 0) >= req * 5 } &&
                            recipe.moonOreCosts.all { (m, req) -> (state.hangarMoonOres[m] ?: 0) >= req * 5 }
                        val rawVal = (recipe.rawMaterialValue() * mult).toLong().coerceAtLeast(1L)
                        val craftVal = (recipe.baseSellPrice * mult * skillValMult).toLong()
                        val profitMult = craftVal.toDouble() / rawVal.toDouble()
                        val dur1 = (recipe.baseDurationSeconds * skillTimeMult).toLong().coerceAtLeast(15L)

                        val matList = buildString {
                            recipe.mineralCosts.forEach { (m, req) ->
                                val have = state.hangarMinerals[m] ?: 0
                                append("${m.displayName} $have/$req  ")
                            }
                            recipe.moonOreCosts.forEach { (m, req) ->
                                val have = state.hangarMoonOres[m] ?: 0
                                append("${m.displayName} $have/$req  ")
                            }
                        }.trim()

                        TacticalGlassSurface(
                            cornerRadius = 10.dp,
                            accentColor = if (can1) Color(recipe.accentHex).copy(alpha = 0.65f) else null
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween
                            ) {
                                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        Text(recipe.name, color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                                        MiniInfoChip("T${recipe.tier}", Color(recipe.accentHex))
                                        MiniInfoChip("${String.format("%.1fx", profitMult)} PROFIT", XColors.Green)
                                    }
                                    Text(recipe.description, color = XColors.TextMuted, fontSize = 9.5.sp)
                                    Text(
                                        "Materials: $matList",
                                        color = if (can1) XColors.Green else XColors.TextSubtle,
                                        fontSize = 9.sp,
                                        style = TnumStyle
                                    )
                                    Text(
                                        "Raw: ${formatCr(rawVal)} -> Crafted: ${formatCr(craftVal)} • Time: ${formatDuration(dur1)}",
                                        color = XColors.OrangeBright,
                                        fontSize = 9.5.sp,
                                        style = TnumStyle
                                    )
                                }
                                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Button(
                                        onClick = { engine.startManufacturingJob(recipe.id, 1) },
                                        enabled = can1,
                                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                        shape = RoundedCornerShape(8.dp),
                                        contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp)
                                    ) {
                                        Text("BUILD 1x", fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold)
                                    }
                                    OutlinedButton(
                                        onClick = { engine.startManufacturingJob(recipe.id, 5) },
                                        enabled = can5,
                                        border = BorderStroke(1.dp, if (can5) XColors.Orange else XColors.BorderDark),
                                        contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp)
                                    ) {
                                        Text("5x", color = if (can5) XColors.OrangeBright else XColors.TextSubtle, fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold)
                                    }
                                }
                            }
                        }
                    }
                }
            }

            2 -> {
                LazyColumn(
                    modifier = Modifier.fillMaxSize().padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    item {
                        TacticalGlassSurface(
                            cornerRadius = 10.dp,
                            accentColor = if (state.autoInsureShips) XColors.Green else null
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 6.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text("AUTO-INSURE NEW SHIPS (18% HULL COST)", color = XColors.TextPrimary, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                                    Text("Automatically insures hull coverage upon purchase or manufacturing", color = XColors.TextMuted, fontSize = 8.5.sp)
                                }
                                Switch(
                                    checked = state.autoInsureShips,
                                    onCheckedChange = { engine.toggleAutoInsureShips() },
                                    colors = SwitchDefaults.colors(
                                        checkedThumbColor = XColors.Green,
                                        checkedTrackColor = XColors.GreenTint
                                    )
                                )
                            }
                        }
                    }
                    items(GameCatalog.ships) { ship ->
                        val owned = ship.id in state.ownedShipIds
                        val active = ship.id == state.activeShipId
                        val canBuild = !owned && ship.mineralBuildCost.isNotEmpty() &&
                            ship.mineralBuildCost.all { (m, req) -> (state.hangarMinerals[m] ?: 0) >= req }
                        TacticalGlassSurface(
                            cornerRadius = 11.dp,
                            accentColor = if (active) XColors.Orange else if (owned) XColors.Green.copy(alpha = 0.7f) else null
                        ) {
                            Column(modifier = Modifier.fillMaxWidth().padding(11.dp), verticalArrangement = Arrangement.spacedBy(7.dp)) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                                ) {
                                    ShipVectorIcon(
                                        shipId = ship.id,
                                        accent = if (active) XColors.Orange else if (owned) XColors.Green else XColors.Cyan,
                                        modifier = Modifier.size(46.dp)
                                    )
                                    Column(modifier = Modifier.weight(1f)) {
                                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                            Text(ship.name, color = XColors.TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.ExtraBold)
                                            Text(
                                                ship.shipClass.label.uppercase(),
                                                color = XColors.OrangeBright,
                                                fontSize = 8.sp,
                                                fontWeight = FontWeight.ExtraBold,
                                                letterSpacing = 0.5.sp,
                                                modifier = Modifier
                                                    .background(XColors.OrangeTint, RoundedCornerShape(4.dp))
                                                    .border(0.8.dp, XColors.Orange.copy(alpha = 0.5f), RoundedCornerShape(4.dp))
                                                    .padding(horizontal = 5.dp, vertical = 1.dp)
                                            )
                                            if (owned && !active) {
                                                Text(
                                                    "OWNED",
                                                    color = XColors.Green,
                                                    fontSize = 7.5.sp,
                                                    fontWeight = FontWeight.ExtraBold,
                                                    modifier = Modifier
                                                        .background(XColors.GreenTint, RoundedCornerShape(4.dp))
                                                        .padding(horizontal = 5.dp, vertical = 1.dp)
                                                )
                                            }
                                        }
                                        Text(ship.description, color = XColors.TextMuted, fontSize = 9.5.sp)
                                    }
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        if (!owned && ship.mineralBuildCost.isNotEmpty()) {
                                            OutlinedButton(
                                                onClick = { engine.manufactureShip(ship.id) },
                                                enabled = canBuild,
                                                border = BorderStroke(1.dp, if (canBuild) XColors.Green else XColors.BorderDark),
                                                contentPadding = PaddingValues(horizontal = 9.dp, vertical = 4.dp)
                                            ) {
                                                Text("BUILD", color = if (canBuild) XColors.Green else XColors.TextSubtle, fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold)
                                            }
                                        }
                                        Button(
                                            onClick = { if (owned) engine.switchShip(ship.id) else engine.buyShip(ship.id) },
                                            enabled = owned || state.credits >= ship.price,
                                            colors = ButtonDefaults.buttonColors(
                                                containerColor = if (active) XColors.RaisedDark else XColors.Orange,
                                                contentColor = if (active) XColors.OrangeBright else XColors.BgDark
                                            ),
                                            shape = RoundedCornerShape(8.dp),
                                            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                                        ) {
                                            Text(
                                                text = when {
                                                    active -> "ACTIVE"
                                                    owned -> "BOARD"
                                                    else -> formatCr(ship.price)
                                                },
                                                fontSize = 9.5.sp,
                                                fontWeight = FontWeight.ExtraBold,
                                                style = TnumStyle
                                            )
                                        }
                                    }
                                }

                                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    TacticalStatBar("TANK", ((ship.maxShield + ship.maxArmor) / 52_000f).coerceIn(0.05f, 1f), XColors.Cyan, Modifier.weight(1f), "${(ship.maxShield + ship.maxArmor).toInt()}")
                                    TacticalStatBar("ORE HOLD", (ship.oreHoldM3 / 95_000.0).toFloat().coerceIn(0.05f, 1f), XColors.OrangeBright, Modifier.weight(1f), "${ship.oreHoldM3.toInt()}m³")
                                    TacticalStatBar("ALIGN", (1f - (ship.alignTimeSec - 1.5f) / 5f).coerceIn(0.15f, 1f), XColors.Green, Modifier.weight(1f), "${ship.alignTimeSec}s")
                                    TacticalStatBar("SLOTS", ((ship.highSlots + ship.midSlots + ship.lowSlots) / 15f).coerceIn(0.2f, 1f), XColors.Purple, Modifier.weight(1f), "${ship.highSlots}/${ship.midSlots}/${ship.lowSlots}")
                                }

                                if (!owned && ship.mineralBuildCost.isNotEmpty()) {
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.fillMaxWidth()) {
                                        ship.mineralBuildCost.entries.take(4).forEach { (min, req) ->
                                            val have = state.hangarMinerals[min] ?: 0
                                            val ok = have >= req
                                            Box(
                                                modifier = Modifier
                                                    .background(if (ok) XColors.GreenTint else Color(0x80121622), RoundedCornerShape(4.dp))
                                                    .border(0.8.dp, if (ok) XColors.Green.copy(alpha = 0.5f) else XColors.BorderDark, RoundedCornerShape(4.dp))
                                                    .padding(horizontal = 5.dp, vertical = 1.5.dp)
                                            ) {
                                                Text(
                                                    text = "${min.displayName.take(4)} $have/$req",
                                                    color = if (ok) XColors.Green else XColors.TextSubtle,
                                                    fontSize = 8.sp,
                                                    fontWeight = FontWeight.Bold,
                                                    style = TnumStyle
                                                )
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            3 -> {
                ShipLayoutTab(state = state, engine = engine)
            }

            4 -> {
                val sys = state.currentSystem
                val isHome = state.homeCitadelSystemId == sys.id
                val tierLabel = when (sys.citadelTier) {
                    3 -> "Starforge Hub (Class III Imperial Hub)"
                    2 -> "Bulwark Bastion (Class II Armored Freeport)"
                    else -> "Sanctuary Outpost (Class I Safe Anchorage)"
                }
                Column(
                    modifier = Modifier
                        .fillMaxSize()
                        .verticalScroll(rememberScrollState())
                        .padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Green, showCornerTicks = true) {
                        Column(modifier = Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                            Text(sys.stationName ?: "${sys.name} Starport", color = XColors.TextPrimary, fontSize = 14.sp, fontWeight = FontWeight.ExtraBold)
                            Text(tierLabel, color = XColors.Green, fontSize = 10.5.sp, fontWeight = FontWeight.Bold)
                            Text(
                                "Provides full Safe Tether invulnerability within 32km outside, instant Shield/Armor/Hull restoration on dock, Refining Bay, and Regional Market ($marketPct%).",
                                color = XColors.TextMuted,
                                fontSize = 10.sp
                            )
                        }
                    }

                    TacticalGlassSurface(
                        cornerRadius = 11.dp,
                        accentColor = if (isHome) XColors.Green else XColors.Orange
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text("MEDICAL CLONE & POD RESPAWN", color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                                val homeName = GalaxyMap.systemById[state.homeCitadelSystemId]?.stationName ?: "Helios Prime Starforge"
                                Text(
                                    if (isHome) "Your Clone Bay is bound to this Starport." else "Current Home Clone: $homeName",
                                    color = if (isHome) XColors.Green else XColors.TextMuted,
                                    fontSize = 10.sp
                                )
                            }
                            Button(
                                onClick = { engine.setHomeCitadel() },
                                enabled = !isHome,
                                colors = ButtonDefaults.buttonColors(
                                    containerColor = if (isHome) XColors.RaisedDark else XColors.Orange,
                                    contentColor = if (isHome) XColors.Green else XColors.BgDark
                                ),
                                shape = RoundedCornerShape(8.dp)
                            ) {
                                Text(if (isHome) "HOME BOUND" else "SET HOME CLONE", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                            }
                        }
                    }

                    if (sys.isConquerable) {
                        TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Purple) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(12.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text("SOVEREIGNTY & DEFENSE STATUS", color = XColors.OrangeBright, fontSize = 11.5.sp, fontWeight = FontWeight.Bold)
                                    Text(
                                        if (sov != null) "Owned by You • Outpost: ${if (sov.hasOutpost) "Active (+8% Refine, +10% Market)" else "None"} • Gate Defense Lv ${sov.defenseLevel}/3"
                                        else "Unclaimed ${if (sys.security > 0.0) "Border-Sec" else "Void-Sec"} System — Capture the Sovereignty Beacon to upgrade Starport bonuses & cut gatecamp risk.",
                                        color = XColors.TextMuted,
                                        fontSize = 10.sp
                                    )
                                }
                                OutlinedButton(onClick = { engine.setOverlay(ActiveOverlay.CONQUEST) }) {
                                    Text("MANAGE SOV", color = XColors.OrangeBright, fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                                }
                            }
                        }
                    }
                }
            }
            else -> DockTradeTabContent(state, engine)
        }
    }
}

@Composable
private fun DockTradeTabContent(state: GameState, engine: GameEngine) {
    var subTab by remember { mutableIntStateOf(0) }
    var filterShipId by remember { mutableStateOf<String?>(null) }
    var showShipMenu by remember { mutableStateOf(false) }

    LaunchedEffect(state.currentSystemId, filterShipId) {
        engine.ensureDockTradeOffers(false, filterShipId)
    }

    Column(modifier = Modifier.fillMaxSize().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        TacticalSegmentedTabBar(
            tabs = listOf(
                "BLACKMARKET MODULES",
                "LEASING (${state.leasedShips.size})",
                "FOREMEN (${state.hiredForemen.size})"
            ),
            selectedIndex = subTab,
            onSelect = { subTab = it }
        )

        when (subTab) {
            0 -> {
                val activeFilterId = filterShipId ?: state.activeShipId
                val filterShip = GameCatalog.shipById[activeFilterId] ?: state.activeShip
                val isCurrentShip = filterShipId == null || filterShipId == state.activeShipId

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text("BLACKMARKET MODULES — DISCOUNTED SHIP GEAR", color = Color(0xFFC084FC), fontSize = 11.sp, fontWeight = FontWeight.Bold)
                    OutlinedButton(onClick = { engine.ensureDockTradeOffers(true, filterShipId) }) {
                        Text("REFRESH", fontSize = 10.sp)
                    }
                }

                // Ship Filter Row: Current Ship button + Full Ship List Dropdown
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Button(
                        onClick = {
                            filterShipId = null
                            engine.ensureDockTradeOffers(true, null)
                        },
                        colors = ButtonDefaults.buttonColors(
                            containerColor = if (isCurrentShip) XColors.Orange else XColors.CardDark,
                            contentColor = if (isCurrentShip) Color.Black else XColors.TextPrimary
                        ),
                        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                    ) {
                        Text("CURRENT SHIP", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }

                    Box(modifier = Modifier.weight(1f)) {
                        OutlinedButton(
                            onClick = { showShipMenu = true },
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            Text("SHIP: ${filterShip.name} (${filterShip.shipClass.label})", fontSize = 10.sp, maxLines = 1)
                        }
                        DropdownMenu(
                            expanded = showShipMenu,
                            onDismissRequest = { showShipMenu = false }
                        ) {
                            GameCatalog.ships.forEach { sh ->
                                val badge = when {
                                    sh.id == state.activeShipId -> " ★ ACTIVE"
                                    sh.id in state.ownedShipIds -> " [OWNED]"
                                    else -> ""
                                }
                                DropdownMenuItem(
                                    text = { Text("${sh.name} (${sh.shipClass.label})$badge", fontSize = 11.sp) },
                                    onClick = {
                                        showShipMenu = false
                                        filterShipId = if (sh.id == state.activeShipId) null else sh.id
                                        engine.ensureDockTradeOffers(true, filterShipId)
                                    }
                                )
                            }
                        }
                    }
                }

                val grouped = state.dockTradeOffers
                    .filter { !it.isShip }
                    .groupBy { it.baseModuleId.ifEmpty { GameCatalog.getBaseModuleId(it.itemId) } }

                LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.weight(1f)) {
                    grouped.forEach { (baseId, offers) ->
                        val baseMod = GameCatalog.moduleById[baseId]
                        item(key = "hdr_$baseId") {
                            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                if (baseMod != null) {
                                    val slotColor = when (baseMod.slot) {
                                        ModuleSlotType.HIGH -> Color(0xFF0078D4)
                                        ModuleSlotType.MID -> XColors.Cyan
                                        ModuleSlotType.LOW -> Color(0xFFC084FC)
                                    }
                                    val slotBadge = when (baseMod.slot) {
                                        ModuleSlotType.HIGH -> "[HIGH SLOT]"
                                        ModuleSlotType.MID -> "[MID SLOT]"
                                        ModuleSlotType.LOW -> "[LOW SLOT]"
                                    }
                                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                        Text(slotBadge, color = slotColor, fontWeight = FontWeight.ExtraBold, fontSize = 11.sp)
                                        Text(baseMod.name, color = XColors.TextPrimary, fontWeight = FontWeight.ExtraBold, fontSize = 11.5.sp)
                                    }
                                    Text(
                                        "${baseMod.category.name.replace('_', ' ')} • Store: ${formatCr(baseMod.price)}",
                                        color = XColors.TextMuted,
                                        fontSize = 9.5.sp
                                    )
                                    if (baseMod.description.isNotEmpty()) {
                                        Text(baseMod.description, color = XColors.TextSubtle, fontSize = 9.5.sp)
                                    }
                                } else {
                                    Text(baseId, color = XColors.TextPrimary, fontWeight = FontWeight.ExtraBold, fontSize = 11.5.sp)
                                }
                            }
                        }
                        items(offers.sortedBy { it.tier.ordinal }, key = { it.id }) { offer ->
                            val offerMod = GameCatalog.moduleById[offer.itemId] ?: baseMod
                            val tierColor = when (offer.tier) {
                                BlackMarketTier.KNOCKOFF -> Color(0xFFF59E0B)
                                BlackMarketTier.BLACKMARKET -> Color(0xFFC084FC)
                                BlackMarketTier.NORMAL -> XColors.Cyan
                            }
                            val tierLabel = when (offer.tier) {
                                BlackMarketTier.KNOCKOFF -> "CHEAP KNOCKOFF"
                                BlackMarketTier.BLACKMARKET -> "BLACKMARKET MOD"
                                BlackMarketTier.NORMAL -> "NORMAL (SURPLUS)"
                            }
                            val statLine = offerMod?.let { m ->
                                val shortStat = when (m.category) {
                                    ModuleCategory.MINING_LASER, ModuleCategory.STRIP_MINER, ModuleCategory.ICE_HARVESTING ->
                                        String.format("%.1f m3/s", m.powerValue / maxOf(1f, m.cycleSeconds))
                                    ModuleCategory.TURRET, ModuleCategory.MISSILE ->
                                        String.format("%.1f DPS", m.powerValue / maxOf(0.5f, m.cycleSeconds))
                                    ModuleCategory.SHIELD_BOOSTER -> "+${m.powerValue.toInt()} SHD"
                                    ModuleCategory.ARMOR_REPAIRER -> "+${m.powerValue.toInt()} ARM"
                                    ModuleCategory.AFTERBURNER, ModuleCategory.MICROWARPDRIVE -> "+${(m.powerValue * 100f).toInt()}% SPD"
                                    ModuleCategory.CAP_BATTERY -> "+${m.powerValue.toInt()} CAP"
                                    ModuleCategory.MINING_UPGRADE -> "+${(m.powerValue * 100f).toInt()}% YLD"
                                    ModuleCategory.WEAPON_UPGRADE -> "+${(m.powerValue * 100f).toInt()}% DMG"
                                    ModuleCategory.WARP_STABILIZER -> "+${m.powerValue.toInt()} STAB"
                                    else -> m.shortName
                                }
                                buildList {
                                    add(shortStat)
                                    if (m.cycleSeconds > 0f) add(String.format("%.1fs cycle", m.cycleSeconds)) else add("Passive")
                                    if (m.rangeKm > 0f) add(String.format("%.0f km", m.rangeKm))
                                    if (m.capCost > 0f) add("${m.capCost.toInt()} CAP")
                                }.joinToString(" | ")
                            }
                            TacticalGlassSurface(cornerRadius = 8.dp, accentColor = tierColor) {
                                Row(
                                    modifier = Modifier.fillMaxWidth().padding(9.dp),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                            Text(tierLabel, color = tierColor, fontWeight = FontWeight.ExtraBold, fontSize = 11.sp)
                                            Text("-${offer.discountPct}%", color = XColors.Green, fontWeight = FontWeight.Bold, fontSize = 10.sp)
                                        }
                                        if (offerMod != null) {
                                            val cardSlotColor = when (offerMod.slot) {
                                                ModuleSlotType.HIGH -> Color(0xFF0078D4)
                                                ModuleSlotType.MID -> XColors.Cyan
                                                ModuleSlotType.LOW -> Color(0xFFC084FC)
                                            }
                                            val cardSlotBadge = when (offerMod.slot) {
                                                ModuleSlotType.HIGH -> "[HIGH SLOT]"
                                                ModuleSlotType.MID -> "[MID SLOT]"
                                                ModuleSlotType.LOW -> "[LOW SLOT]"
                                            }
                                            Row(horizontalArrangement = Arrangement.spacedBy(5.dp), verticalAlignment = Alignment.CenterVertically) {
                                                Text(cardSlotBadge, color = cardSlotColor, fontWeight = FontWeight.ExtraBold, fontSize = 10.sp)
                                                Text(baseMod?.name ?: offerMod.name, color = XColors.TextPrimary, fontWeight = FontWeight.Bold, fontSize = 10.sp)
                                            }
                                        }
                                        if (!statLine.isNullOrEmpty()) {
                                            Text(statLine, color = Color(0xFFDBE6F5), fontWeight = FontWeight.SemiBold, fontSize = 9.5.sp)
                                        }
                                        Text(offer.originTag.ifEmpty { offer.traderRole }, color = XColors.TextMuted, fontSize = 9.5.sp)
                                        Text("Seller: ${offer.traderName}", color = XColors.TextSubtle, fontSize = 9.sp)
                                    }
                                    if (offer.sold) {
                                        Text("PURCHASED", color = XColors.TextMuted, fontWeight = FontWeight.Bold, fontSize = 10.sp)
                                    } else {
                                        Button(
                                            onClick = { engine.buyOrTradeNpcOffer(offer.id, null, null) },
                                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange),
                                            contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                                        ) {
                                            Text("BUY ${formatCr(offer.finalPrice)}", color = Color.Black, fontWeight = FontWeight.Bold, fontSize = 10.sp)
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            1 -> {
                val totalAccrued = state.leasedShips.values.sumOf { it.accruedCr }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text("SHIP LEASING — PASSIVE CREDITS FROM IDLE SHIPS", color = XColors.Cyan, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                    if (totalAccrued > 0L) {
                        Button(
                            onClick = { engine.collectAllLeasePayouts() },
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Green)
                        ) {
                            Text("COLLECT +${formatCr(totalAccrued)}", color = Color.Black, fontWeight = FontWeight.Bold, fontSize = 10.sp)
                        }
                    }
                }
                val leaseable = state.ownedShipIds.filter { it != state.activeShipId && it != "corvette_drifter" && !state.leasedShips.containsKey(it) }
                if (leaseable.isEmpty() && state.leasedShips.isEmpty()) {
                    Text(
                        "No idle ships available to lease. Your active ship and the free station Drifter Mk I cannot be leased — buy or board another ship first.",
                        color = XColors.TextMuted,
                        fontSize = 10.sp
                    )
                }
                LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.weight(1f)) {
                    items(state.leasedShips.values.toList()) { lease ->
                        val name = GameCatalog.shipById[lease.shipId]?.name ?: lease.shipId
                        val remSec = maxOf(0L, (lease.endsAtMs - System.currentTimeMillis()) / 1000L)
                        TacticalGlassSurface(cornerRadius = 8.dp, accentColor = XColors.Green) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(9.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Column {
                                    Text("$name -> ${lease.lesseeName}", color = XColors.Green, fontWeight = FontWeight.Bold, fontSize = 11.sp)
                                    Text("${formatCr(lease.ratePerHourCr)}/hr | Accrued: ${formatCr(lease.accruedCr)} | ${remSec / 60}m ${remSec % 60}s", color = XColors.TextMuted, fontSize = 10.sp)
                                }
                                OutlinedButton(onClick = { engine.recallLeasedShip(lease.shipId) }) {
                                    Text("RECALL", fontSize = 10.sp)
                                }
                            }
                        }
                    }
                    items(leaseable) { sid ->
                        val sh = GameCatalog.shipById[sid] ?: return@items
                        val pay10 = engine.getShipLeasePayout(state, sid, 10)
                        val pay30 = engine.getShipLeasePayout(state, sid, 30)
                        val pay60 = engine.getShipLeasePayout(state, sid, 60)
                        TacticalGlassSurface(cornerRadius = 8.dp, accentColor = XColors.Orange) {
                            Column(modifier = Modifier.fillMaxWidth().padding(9.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Text("${sh.name} [${sh.shipClass.label}]", color = XColors.TextPrimary, fontWeight = FontWeight.Bold, fontSize = 11.sp)
                                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    OutlinedButton(onClick = { engine.leaseShip(sid, 10) }) { Text("10m (${formatCr(pay10)})", fontSize = 9.5.sp) }
                                    OutlinedButton(onClick = { engine.leaseShip(sid, 30) }) { Text("30m (${formatCr(pay30)})", fontSize = 9.5.sp) }
                                    Button(
                                        onClick = { engine.leaseShip(sid, 60) },
                                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange)
                                    ) { Text("60m (${formatCr(pay60)})", color = Color.Black, fontWeight = FontWeight.Bold, fontSize = 9.5.sp) }
                                }
                            }
                        }
                    }
                }
            }
            else -> {
                Text("MINING FOREMEN — HIRE AUTONOMOUS CREWS (EXPENSIVE)", color = XColors.OrangeBright, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.weight(1f)) {
                    items(state.hiredForemen) { crew ->
                        TacticalGlassSurface(cornerRadius = 8.dp, accentColor = if (crew.active) XColors.Green else XColors.TextMuted) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(9.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text("[${if (crew.active) "MINING" else "PAUSED"}] ${crew.foremanName} — ${crew.crewTitle}", color = XColors.Green, fontWeight = FontWeight.Bold, fontSize = 11.sp)
                                    Text("${crew.unitsPerMinute} u/min ${crew.targetOre.displayName} | Upkeep: ${formatCr(crew.upkeepPerMinuteCr)}/min | Mined: ${crew.totalUnitsMined}", color = XColors.TextMuted, fontSize = 10.sp)
                                }
                                Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                    OutlinedButton(onClick = { engine.toggleForemanCrew(crew.id) }) {
                                        Text(if (crew.active) "PAUSE" else "RESUME", fontSize = 9.5.sp)
                                    }
                                    OutlinedButton(onClick = { engine.dismissForemanCrew(crew.id) }) {
                                        Text("DISMISS", fontSize = 9.5.sp)
                                    }
                                }
                            }
                        }
                    }
                    items(ForemanCatalog.tiers) { tier ->
                        val hireCost = (tier.hireCostCr * state.replacementCostMultiplier).toLong()
                        val canAfford = state.credits >= hireCost
                        TacticalGlassSurface(cornerRadius = 8.dp, accentColor = if (canAfford) XColors.Orange else XColors.TextMuted) {
                            Column(modifier = Modifier.fillMaxWidth().padding(9.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                    Text(tier.title, color = XColors.OrangeBright, fontWeight = FontWeight.Bold, fontSize = 11.sp)
                                    Text(formatCr(hireCost), color = if (canAfford) XColors.Green else XColors.Red, fontWeight = FontWeight.Bold, fontSize = 11.sp)
                                }
                                Text("${tier.unitsPerMinute} ${tier.defaultOre.displayName}/min | Upkeep ${formatCr(tier.upkeepPerMinuteCr)}/min", color = XColors.Cyan, fontSize = 10.sp)
                                Text(tier.description, color = XColors.TextMuted, fontSize = 10.sp)
                                Button(
                                    onClick = { engine.hireForemanCrew(tier.id) },
                                    enabled = canAfford,
                                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange)
                                ) {
                                    Text(if (canAfford) "HIRE CREW" else "NEED ${formatCr(hireCost - state.credits)} MORE", color = Color.Black, fontWeight = FontWeight.Bold, fontSize = 10.sp)
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun StarMapOverlay(state: GameState, engine: GameEngine) {
    var selectedSysId by remember { mutableStateOf(state.currentSystemId) }
    val selectedSys = GalaxyMap.systemById[selectedSysId] ?: state.currentSystem

    var panOffset by remember { mutableStateOf(Offset.Zero) }
    var zoomScale by remember { mutableStateOf(1.0f) }
    var canvasSize by remember { mutableStateOf(Size.Zero) }

    val pulseTransition = rememberInfiniteTransition(label = "mapPulse")
    val mapPulse by pulseTransition.animateFloat(
        initialValue = 0.45f,
        targetValue = 1.0f,
        animationSpec = infiniteRepeatable(
            animation = tween(1300, easing = FastOutSlowInEasing),
            repeatMode = RepeatMode.Reverse
        ),
        label = "mapPulseVal"
    )

    val mapStars = remember {
        val rng = Random(9191)
        List(95) { Triple(rng.nextFloat(), rng.nextFloat(), 0.35f + rng.nextFloat() * 0.65f) }
    }

    val labelPaint = remember {
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textSize = 18f
            typeface = Typeface.create(Typeface.DEFAULT, Typeface.BOLD)
            textAlign = Paint.Align.CENTER
        }
    }
    val subPaint = remember {
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textSize = 14.5f
            textAlign = Paint.Align.CENTER
        }
    }
    val regionPaint = remember {
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textSize = 21f
            typeface = Typeface.create(Typeface.DEFAULT, Typeface.BOLD)
            color = android.graphics.Color.argb(165, 250, 173, 63)
        }
    }

    fun mapNodePos(sys: StarSystemDef, w: Float, h: Float, pan: Offset, zoom: Float): Offset {
        val cx = w / 2f + pan.x
        val cy = h / 2f + pan.y
        val baseScale = minOf(w, h) * 1.05f * zoom
        val normX = sys.mapX - 0.55f
        val normY = sys.mapY - 0.48f
        return Offset(cx + normX * baseScale, cy + normY * baseScale)
    }

    fun regionPos(rx: Float, ry: Float, w: Float, h: Float, pan: Offset, zoom: Float): Offset {
        val cx = w / 2f + pan.x
        val cy = h / 2f + pan.y
        val baseScale = minOf(w, h) * 1.05f * zoom
        val normX = rx - 0.55f
        val normY = ry - 0.48f
        return Offset(cx + normX * baseScale, cy + normY * baseScale)
    }

    var hasAutoFocusedRegion by remember { mutableStateOf(false) }

    val regionCentroids = remember {
        listOf("Aurelia Core", "Cinder Reach", "Obsidian Expanse", "Abyssal Crown").associateWith { reg ->
            val rSys = GalaxyMap.systems.filter { it.region == reg }
            if (rSys.isNotEmpty()) {
                Offset(rSys.map { it.mapX }.average().toFloat(), rSys.map { it.mapY }.average().toFloat())
            } else Offset(0.55f, 0.48f)
        }
    }

    fun focusRegion(regionName: String, w: Float, h: Float, targetZoom: Float = 1.75f) {
        val rc = regionCentroids[regionName] ?: Offset(0.55f, 0.48f)
        zoomScale = targetZoom
        val baseScale = minOf(w, h) * 1.05f * targetZoom
        panOffset = Offset(-(rc.x - 0.55f) * baseScale, -(rc.y - 0.48f) * baseScale)
    }

    LaunchedEffect(canvasSize, state.currentSystem.region) {
        if (!hasAutoFocusedRegion && canvasSize.width > 10f && canvasSize.height > 10f) {
            hasAutoFocusedRegion = true
            focusRegion(state.currentSystem.region, canvasSize.width, canvasSize.height, 1.75f)
        }
    }

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "GALAXY STAR MAP — ${state.currentSystem.region.uppercase()}",
            subtitle = "${GalaxyMap.systems.size} Systems / 4 Regions • Focused on Your Region • Drag to Pan • Pinch to Zoom",
            credits = state.credits,
            icon = Icons.Rounded.Public,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        Row(modifier = Modifier.fillMaxSize().padding(10.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Box(
                modifier = Modifier
                    .weight(1.75f)
                    .fillMaxHeight()
                    .clip(RoundedCornerShape(11.dp))
                    .background(
                        Brush.radialGradient(
                            listOf(Color(0xFF0C1220), Color(0xFF05070D))
                        )
                    )
                    .border(1.dp, XColors.BorderDark, RoundedCornerShape(11.dp))
                    .pointerInput(Unit) {
                        detectTransformGestures { _, pan, zoom, _ ->
                            if (zoom != 1.0f) {
                                zoomScale = (zoomScale * zoom).coerceIn(0.5f, 3.5f)
                            }
                            if (pan != Offset.Zero) {
                                panOffset += pan
                            }
                        }
                    }
                    .pointerInput(Unit) {
                        detectTapGestures { offset ->
                            val w = canvasSize.width.coerceAtLeast(1f)
                            val h = canvasSize.height.coerceAtLeast(1f)
                            val hit = GalaxyMap.systems.minByOrNull { sys ->
                                val p = mapNodePos(sys, w, h, panOffset, zoomScale)
                                hypot(p.x - offset.x, p.y - offset.y)
                            }
                            if (hit != null) {
                                val p = mapNodePos(hit, w, h, panOffset, zoomScale)
                                val maxDist = 55f * maxOf(1.0f, zoomScale * 0.8f)
                                if (hypot(p.x - offset.x, p.y - offset.y) < maxDist) {
                                    selectedSysId = hit.id
                                }
                            }
                        }
                    }
            ) {
                Canvas(modifier = Modifier.fillMaxSize()) {
                    val w = size.width
                    val h = size.height
                    canvasSize = Size(w, h)

                    // Subtle background starfield
                    for ((sx, sy, br) in mapStars) {
                        drawCircle(Color.White.copy(alpha = 0.16f * br), radius = 1.4f * br, center = Offset(sx * w, sy * h))
                    }

                    // Astrogation coordinate grid
                    for (gx in 1..7) {
                        drawLine(Color(0x1238BDF8), Offset(w * gx / 8f, 0f), Offset(w * gx / 8f, h), 1f)
                    }
                    for (gy in 1..4) {
                        drawLine(Color(0x1238BDF8), Offset(0f, h * gy / 5f), Offset(w, h * gy / 5f), 1f)
                    }

                    // Regional blooms & territory boundaries scaled with galaxy panning
                    val regionDefs = listOf(
                        Triple("Aurelia Core", Color(0x3238BDF8), Color(0xFF38BDF8)),
                        Triple("Cinder Reach", Color(0x2EFAAD3F), Color(0xFFFAAD3F)),
                        Triple("Obsidian Expanse", Color(0x32A855F7), Color(0xFFA855F7)),
                        Triple("Abyssal Crown", Color(0x36EF4444), Color(0xFFEF4444))
                    )
                    for ((regName, bloomCol, borderCol) in regionDefs) {
                        val rc = regionCentroids[regName] ?: continue
                        val rp = regionPos(rc.x, rc.y, w, h, panOffset, zoomScale)
                        val rSys = GalaxyMap.systems.filter { it.region == regName }
                        val maxDist = rSys.maxOfOrNull { rs ->
                            val sp = mapNodePos(rs, w, h, panOffset, zoomScale)
                            hypot(sp.x - rp.x, sp.y - rp.y)
                        } ?: 60f
                        val regRad = maxOf(maxDist + 42f * zoomScale.coerceIn(0.7f, 1.4f), 85f)
                        val isMyRegion = regName == state.currentSystem.region

                        drawCircle(
                            brush = Brush.radialGradient(listOf(bloomCol, Color.Transparent), center = rp, radius = regRad * 1.15f),
                            radius = regRad * 1.15f,
                            center = rp
                        )
                        drawCircle(
                            color = borderCol.copy(alpha = if (isMyRegion) 0.55f else 0.22f),
                            radius = regRad,
                            center = rp,
                            style = Stroke(width = if (isMyRegion) 2.4f else 1.2f)
                        )
                        val titleY = (rp.y - regRad - 14f).coerceAtLeast(26f)
                        regionPaint.color = if (isMyRegion) android.graphics.Color.WHITE else android.graphics.Color.argb(175, 250, 173, 63)
                        regionPaint.textAlign = Paint.Align.CENTER
                        drawContext.canvas.nativeCanvas.drawText(regName.uppercase(), rp.x, titleY, regionPaint)
                        if (isMyRegion) {
                            subPaint.color = android.graphics.Color.argb(235, 56, 189, 248)
                            drawContext.canvas.nativeCanvas.drawText("[YOUR REGION]", rp.x, titleY + 15f, subPaint)
                        }
                    }

                    val previewRoute = if (selectedSys.id != state.currentSystemId) {
                        listOf(state.currentSystemId) + GalaxyMap.findRoute(state.currentSystemId, selectedSys.id)
                    } else emptyList()

                    // Dual-layer glowing Stargate jump lanes
                    for (sys in GalaxyMap.systems) {
                        val p1 = mapNodePos(sys, w, h, panOffset, zoomScale)
                        for (connId in sys.connections) {
                            val other = GalaxyMap.systemById[connId] ?: continue
                            if (sys.id < other.id) {
                                val p2 = mapNodePos(other, w, h, panOffset, zoomScale)
                                val inActive = sys.id in state.autopilotRoute && connId in state.autopilotRoute
                                val inPreview = previewRoute.zipWithNext().any { (a, b) -> (a == sys.id && b == connId) || (a == connId && b == sys.id) }
                                val laneCol = when {
                                    inActive -> XColors.Orange
                                    inPreview -> XColors.Cyan
                                    else -> Color(0xFF2B3448)
                                }
                                if (inActive || inPreview) {
                                    drawLine(laneCol.copy(alpha = 0.28f), p1, p2, strokeWidth = 10f * zoomScale.coerceIn(0.7f, 1.5f), cap = StrokeCap.Round)
                                }
                                drawLine(
                                    color = laneCol,
                                    start = p1,
                                    end = p2,
                                    strokeWidth = (if (inActive || inPreview) 4.0f else 1.9f) * zoomScale.coerceIn(0.7f, 1.5f),
                                    cap = StrokeCap.Round
                                )
                            }
                        }
                    }

                    // Star system nodes + pulsing beacons + crisp centered labels
                    for (sys in GalaxyMap.systems) {
                        val pos = mapNodePos(sys, w, h, panOffset, zoomScale)
                        val nodeCol = Color(sys.securityBand.colorHex)
                        val isCurrent = sys.id == state.currentSystemId
                        val isSelected = sys.id == selectedSysId
                        val isConquered = state.conqueredSystems.containsKey(sys.id)
                        val isHome = state.homeCitadelSystemId == sys.id
                        val nodeRad = 7.5f * zoomScale.coerceIn(0.7f, 1.4f)

                        // Miniature solar system orbital rings & orbiting moons/planets
                        val orbits = (sys.moons.size + 1).coerceIn(2, 3)
                        for (oi in 1..orbits) {
                            val orbitR = nodeRad + (5.5f * oi) * zoomScale.coerceIn(0.75f, 1.45f)
                            drawCircle(nodeCol.copy(alpha = 0.22f), radius = orbitR, center = pos, style = Stroke(1f))
                            val angle = sys.sunAngleRad + oi * 2.1f + mapPulse * 6.283f / oi
                            val bodyPos = Offset(pos.x + kotlin.math.cos(angle) * orbitR, pos.y + kotlin.math.sin(angle) * orbitR)
                            drawCircle(Color(0xFFD8E2F0), radius = if (oi == 1) 2.0f else 1.5f, center = bodyPos)
                        }

                        // Soft node ambient glow
                        drawCircle(nodeCol.copy(alpha = 0.24f), radius = nodeRad * 1.9f, center = pos)
                        if (isConquered) {
                            drawCircle(XColors.Orange.copy(alpha = 0.34f), radius = nodeRad * 2.8f, center = pos)
                        }
                        if (isHome) {
                            drawCircle(XColors.Green, radius = nodeRad * 2.4f, center = pos, style = Stroke(2.2f))
                        }
                        if (isSelected) {
                            drawCircle(Color.White.copy(alpha = 0.92f), radius = nodeRad * 2.0f + mapPulse * 3f, center = pos, style = Stroke(2.4f))
                        }
                        if (isCurrent) {
                            drawCircle(XColors.Cyan.copy(alpha = 0.55f + 0.4f * mapPulse), radius = nodeRad * 1.6f, center = pos, style = Stroke(3f))
                        }
                        drawCircle(nodeCol, radius = nodeRad, center = pos)
                        drawCircle(Color.White.copy(alpha = 0.55f), radius = nodeRad * 0.33f, center = pos)

                        val labelX = pos.x.coerceIn(58f, w - 58f)
                        val labelY = pos.y + 22f
                        labelPaint.color = if (isSelected || isCurrent) android.graphics.Color.WHITE else android.graphics.Color.argb(230, 224, 230, 240)
                        subPaint.color = android.graphics.Color.argb(
                            230,
                            (nodeCol.red * 255).toInt(),
                            (nodeCol.green * 255).toInt(),
                            (nodeCol.blue * 255).toInt()
                        )
                        drawContext.canvas.nativeCanvas.drawText(sys.name, labelX, labelY, labelPaint)
                        drawContext.canvas.nativeCanvas.drawText(formatSec(sys.security), labelX, labelY + 15f, subPaint)
                    }
                }

                // Overlay Controls (Zoom +, Zoom -, Reset, Focus)
                Row(
                    modifier = Modifier
                        .align(Alignment.TopEnd)
                        .padding(8.dp)
                        .background(Color(0xD90E121E), RoundedCornerShape(8.dp))
                        .border(1.dp, XColors.BorderDark, RoundedCornerShape(8.dp))
                        .padding(4.dp),
                    horizontalArrangement = Arrangement.spacedBy(4.dp)
                ) {
                    MapControlButton(text = "+") { zoomScale = (zoomScale * 1.25f).coerceAtMost(3.5f) }
                    MapControlButton(text = "−") { zoomScale = (zoomScale / 1.25f).coerceAtLeast(0.5f) }
                    MapControlButton(text = "Region") {
                        val w = canvasSize.width.coerceAtLeast(1f)
                        val h = canvasSize.height.coerceAtLeast(1f)
                        focusRegion(state.currentSystem.region, w, h, 1.75f)
                    }
                    MapControlButton(text = "All") { panOffset = Offset.Zero; zoomScale = 1.0f }
                }
            }

            TacticalGlassSurface(
                cornerRadius = 11.dp,
                accentColor = Color(selectedSys.securityBand.colorHex),
                showCornerTicks = true,
                modifier = Modifier.weight(1f).fillMaxHeight()
            ) {
                Column(
                    modifier = Modifier.fillMaxSize().padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Column(
                        modifier = Modifier
                            .weight(1f)
                            .verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(7.dp)
                    ) {
                        Text(selectedSys.name, color = XColors.TextPrimary, fontSize = 15.5.sp, fontWeight = FontWeight.ExtraBold)
                        Text(
                            "${selectedSys.region} • ${formatSec(selectedSys.security)} ${selectedSys.securityBand.label}",
                            color = Color(selectedSys.securityBand.colorHex),
                            fontSize = 10.5.sp,
                            fontWeight = FontWeight.Bold,
                            style = TnumStyle
                        )

                        val threatLabel = when {
                            selectedSys.security >= 0.5 -> "Aegis Patrolled • Safe Jump Gate Travel"
                            selectedSys.security >= 0.1 -> "Border-Sec • Pirate Gatecamp & Scrambler Risk"
                            else -> "Void-Sec • Interdiction Bubbles & Heavy Gatecamps!"
                        }
                        Surface(
                            color = Color(selectedSys.securityBand.colorHex).copy(alpha = 0.14f),
                            shape = RoundedCornerShape(7.dp),
                            border = BorderStroke(1.dp, Color(selectedSys.securityBand.colorHex).copy(alpha = 0.5f))
                        ) {
                            Text(
                                text = threatLabel,
                                color = Color(selectedSys.securityBand.colorHex),
                                fontSize = 9.2.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.padding(horizontal = 8.dp, vertical = 5.dp)
                            )
                        }

                        HorizontalDivider(color = XColors.BorderDark)
                        Text("Starport: ${selectedSys.stationName ?: "${selectedSys.name} Sanctuary"}", color = XColors.Green, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                        Text("Belts: ${selectedSys.beltCount} • Ores: ${selectedSys.availableOres().joinToString { it.displayName }}", color = XColors.TextMuted, fontSize = 9.5.sp)
                        Text("Moons: ${if (selectedSys.moons.isEmpty()) "None" else selectedSys.moons.joinToString { "${it.name} (${it.oreType.displayName})" }}", color = XColors.OrangeBright, fontSize = 9.5.sp)
                        if (selectedSys.isConquerable) {
                            val owned = state.conqueredSystems.containsKey(selectedSys.id)
                            Text(
                                if (owned) "Sovereignty: OWNED BY YOU" else "Sovereignty: Unclaimed ${if (selectedSys.security > 0.0) "Border-Sec" else "Void-Sec"}",
                                color = if (owned) XColors.Orange else XColors.Purple,
                                fontSize = 9.5.sp,
                                fontWeight = FontWeight.Bold
                            )
                        }
                    }

                    HorizontalDivider(color = XColors.BorderDark)
                    val route = GalaxyMap.findRoute(state.currentSystemId, selectedSys.id)
                    OutlinedButton(
                        onClick = {
                            val w = canvasSize.width.coerceAtLeast(1f)
                            val h = canvasSize.height.coerceAtLeast(1f)
                            val baseScale = minOf(w, h) * 1.05f * zoomScale
                            val normX = selectedSys.mapX - 0.55f
                            val normY = selectedSys.mapY - 0.48f
                            panOffset = Offset(-normX * baseScale, -normY * baseScale)
                        },
                        modifier = Modifier.fillMaxWidth(),
                        border = BorderStroke(1.dp, XColors.BorderDark),
                        contentPadding = PaddingValues(vertical = 6.dp)
                    ) {
                        Text("CENTER ON MAP", color = XColors.TextMuted, fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                    }

                    if (selectedSys.id != state.currentSystemId) {
                        Button(
                            onClick = { engine.jumpToSystem(selectedSys.id) },
                            modifier = Modifier.fillMaxWidth(),
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                            shape = RoundedCornerShape(8.dp),
                            contentPadding = PaddingValues(vertical = 8.dp)
                        ) {
                            Text(
                                text = if (route.size <= 1) "WARP TO JUMP GATE & JUMP" else "ENGAGE AUTOPILOT (${route.size} JUMPS)",
                                fontWeight = FontWeight.ExtraBold,
                                fontSize = 10.5.sp
                            )
                        }
                        if (state.jumpPortalMapMode || (state.activeShip.shipClass == ShipClass.HAULER && state.flightMode != FlightMode.DOCKED)) {
                            Button(
                                onClick = { engine.executeJumpPortalToSystem(selectedSys.id) },
                                modifier = Modifier.fillMaxWidth(),
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Purple, contentColor = Color.White),
                                shape = RoundedCornerShape(8.dp)
                            ) {
                                Text("SINGULARITY JUMP PORTAL -> ${selectedSys.stationName ?: selectedSys.name}", fontWeight = FontWeight.ExtraBold, fontSize = 10.sp)
                            }
                        }
                        if (route.size > 1 && state.activeShip.shipClass != ShipClass.HAULER) {
                            OutlinedButton(
                                onClick = {
                                    engine.setAutopilotDestination(selectedSys.id)
                                    engine.setOverlay(ActiveOverlay.NONE)
                                },
                                modifier = Modifier.fillMaxWidth(),
                                border = BorderStroke(1.dp, XColors.BorderHover),
                                contentPadding = PaddingValues(vertical = 7.dp)
                            ) {
                                Text("PLOT ROUTE ONLY", color = XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                            }
                        }
                    } else {
                        Text("You are currently in this system.", color = XColors.Cyan, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }
        }
    }
}

@Composable
private fun MapControlButton(text: String, onClick: () -> Unit) {
    Surface(
        onClick = onClick,
        color = Color(0xFF161E2E),
        shape = RoundedCornerShape(5.dp),
        border = BorderStroke(1.dp, XColors.BorderHover)
    ) {
        Text(
            text = text,
            color = XColors.TextPrimary,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
        )
    }
}


@Composable
private fun MoonFarmingOverlay(state: GameState, engine: GameEngine) {
    val moonLvl = state.skillLevels[SkillType.MOON_HARVESTING] ?: 0
    var confirmOfflineMoonId by remember { mutableStateOf<String?>(null) }
    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "MOON FARMING & EXTRACTION",
            subtitle = if (moonLvl < 1) "REQUIRES MOON HARVESTING SKILL (LVL 1+)" else "Active Extractors: ${state.moonExtractors.size} / ${if (moonLvl >= 5) "Unlimited" else moonLvl} • Passively mines online & offline",
            credits = state.credits,
            icon = Icons.Rounded.Brightness3,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        if (state.moonExtractors.isNotEmpty()) {
            val totalStored = state.moonExtractors.values.sumOf { it.storedUnits }
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "Stored Across ${state.moonExtractors.size} Extractor(s): ${"%,d".format(totalStored)} units",
                    color = XColors.TextMuted,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.Bold
                )
                Button(
                    onClick = { engine.collectAllMoonExtractors() },
                    enabled = totalStored > 0,
                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                    shape = RoundedCornerShape(8.dp),
                    contentPadding = PaddingValues(horizontal = 14.dp, vertical = 6.dp)
                ) {
                    Text("COLLECT ALL MOON ORE", fontSize = 10.5.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
        }
        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            item {
                TacticalSectionHeader("MOONS IN ${state.currentSystem.name.uppercase()}", XColors.Orange)
            }
            if (state.currentSystem.moons.isEmpty()) {
                item {
                    TacticalGlassSurface(cornerRadius = 10.dp) {
                        Text(
                            text = "No extractable moons in Core-Sec. Travel to Border-Sec (0.4–0.1) or Void-Sec (0.0 to -1.0) to deploy Moon Extractors!",
                            color = XColors.TextMuted,
                            fontSize = 11.sp,
                            modifier = Modifier.padding(12.dp)
                        )
                    }
                }
            } else {
                items(state.currentSystem.moons) { moon ->
                    val existing = state.moonExtractors[moon.id]
                    TacticalGlassSurface(cornerRadius = 10.dp, accentColor = if (existing != null) XColors.Green else null) {
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column {
                                Text(moon.name, color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                                Text(
                                    "${moon.oreType.displayName} (${formatCr(moon.oreType.basePrice)}/u) • Richness ${(moon.richness * 100).toInt()}%",
                                    color = Color(moon.oreType.colorHex),
                                    fontSize = 10.sp,
                                    style = TnumStyle
                                )
                            }
                            if (existing == null) {
                                Button(
                                    onClick = { engine.deployMoonExtractor(state.currentSystemId, moon) },
                                    enabled = moonLvl >= 1,
                                    colors = ButtonDefaults.buttonColors(
                                        containerColor = if (moonLvl >= 1) XColors.Orange else XColors.RaisedDark,
                                        contentColor = if (moonLvl >= 1) XColors.BgDark else XColors.TextSubtle
                                    ),
                                    shape = RoundedCornerShape(8.dp)
                                ) {
                                    Text(if (moonLvl >= 1) "DEPLOY (500K CR)" else "REQUIRES SKILL LVL 1", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                                }
                            } else {
                                Text("ACTIVE TIER ${existing.level}", color = XColors.Green, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                            }
                        }
                    }
                }
            }

            if (state.moonExtractors.isNotEmpty()) {
                item {
                    Spacer(Modifier.height(4.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        TacticalSectionHeader("YOUR GALAXY-WIDE MOON EXTRACTORS", XColors.OrangeBright)
                        Button(
                            onClick = { engine.collectAllMoonExtractors() },
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Text("COLLECT ALL", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                    }
                }
                items(state.moonExtractors.values.toList()) { ex ->
                    val sys = GalaxyMap.systemById[ex.systemId]
                    val sysLabel = if (sys != null) "${sys.name} (${formatSec(sys.security)})" else ex.systemId
                    val isConfirming = confirmOfflineMoonId == ex.moonId
                    val upgradeInvested = (1 until ex.level).sumOf { 750_000L * it }
                    val salvageCr = (500_000L + upgradeInvested) / 2L
                    TacticalGlassSurface(cornerRadius = 10.dp) {
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Text("${ex.moonName} [Tier ${ex.level}]", color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                                    MiniInfoChip(sysLabel, if ((sys?.security ?: 0.5) <= 0.0) XColors.Red else if ((sys?.security ?: 0.5) <= 0.4) XColors.OrangeBright else XColors.Green)
                                }
                                Text(
                                    "Stored: ${ex.storedUnits} / ${ex.maxStorageUnits} ${ex.oreType.displayName} (~${formatCr(ex.storedUnits * ex.oreType.basePrice)})",
                                    color = XColors.OrangeBright,
                                    fontSize = 10.sp,
                                    style = TnumStyle
                                )
                                TacticalStatBar("STORAGE", (ex.storedUnits.toFloat() / ex.maxStorageUnits.coerceAtLeast(1)), XColors.OrangeBright, Modifier.fillMaxWidth(0.78f))
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Button(
                                    onClick = { engine.collectMoonExtractor(ex.moonId) },
                                    enabled = ex.storedUnits > 0,
                                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                                    shape = RoundedCornerShape(8.dp)
                                ) {
                                    Text("COLLECT", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                                }
                                if (ex.level < 5) {
                                    OutlinedButton(
                                        onClick = { engine.upgradeMoonExtractor(ex.moonId) },
                                        border = BorderStroke(1.dp, XColors.Orange)
                                    ) {
                                        Text("UPG ${formatCr(750_000L * ex.level)}", color = XColors.OrangeBright, fontSize = 10.sp, style = TnumStyle)
                                    }
                                }
                                OutlinedButton(
                                    onClick = {
                                        if (isConfirming) {
                                            confirmOfflineMoonId = null
                                            engine.decommissionMoonExtractor(ex.moonId)
                                        } else {
                                            confirmOfflineMoonId = ex.moonId
                                        }
                                    },
                                    border = BorderStroke(1.dp, XColors.Red),
                                    colors = ButtonDefaults.outlinedButtonColors(
                                        containerColor = if (isConfirming) XColors.Red else XColors.RedTint,
                                        contentColor = if (isConfirming) XColors.TextPrimary else XColors.Red
                                    )
                                ) {
                                    Text(
                                        if (isConfirming) "CONFIRM (+${formatCr(salvageCr)})" else "OFFLINE",
                                        fontSize = 9.5.sp,
                                        fontWeight = FontWeight.ExtraBold,
                                        style = TnumStyle
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun ConquestOverlay(state: GameState, engine: GameEngine) {
    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "BORDER-SEC & VOID-SEC CONQUEST",
            subtitle = "Conquered Systems: ${state.conqueredSystems.size} / ${GalaxyMap.systems.count { it.isConquerable }}",
            credits = state.credits,
            icon = Icons.Rounded.Shield,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            if (state.conqueredSystems.isEmpty()) {
                item {
                    TacticalGlassSurface(cornerRadius = 10.dp) {
                        Text(
                            text = "You have not conquered any systems yet. Travel to any Border-Sec (0.4 to 0.1) or Void-Sec (0.0 to -1.0) system, warp to its Sovereignty Conquest Beacon, defeat the pirate defenders, and claim sovereignty!",
                            color = XColors.TextMuted,
                            fontSize = 11.5.sp,
                            modifier = Modifier.padding(14.dp)
                        )
                    }
                }
            }
            items(state.conqueredSystems.values.toList()) { cs ->
                val sys = GalaxyMap.systemById[cs.systemId] ?: return@items
                TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Orange, showCornerTicks = true) {
                    Column(modifier = Modifier.fillMaxWidth().padding(11.dp), verticalArrangement = Arrangement.spacedBy(7.dp)) {
                        Text("${sys.name} (${formatSec(sys.security)}) — SOVEREIGN TERRITORY", color = XColors.OrangeBright, fontSize = 13.sp, fontWeight = FontWeight.ExtraBold)
                        Text(
                            "Starport Sov Hub: ${if (cs.hasOutpost) "BUILT (+8% Refine, +10% Market)" else "None"} • Ore Array Lv ${cs.oreUpgradeLevel}/3 • Anomaly Hub Lv ${cs.anomalyUpgradeLevel}/3 • Gate Defense Lv ${cs.defenseLevel}/3",
                            color = XColors.TextMuted,
                            fontSize = 10.sp
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            if (!cs.hasOutpost) {
                                Button(
                                    onClick = { engine.upgradeConqueredSystem(cs.systemId, "outpost") },
                                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                    shape = RoundedCornerShape(8.dp)
                                ) { Text("SOV HUB (12M)", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold) }
                            }
                            if (cs.oreUpgradeLevel < 3) {
                                OutlinedButton(onClick = { engine.upgradeConqueredSystem(cs.systemId, "ore") }, border = BorderStroke(1.dp, XColors.Orange)) {
                                    Text("ORE + (${formatCr(4_000_000L * (cs.oreUpgradeLevel + 1))})", color = XColors.OrangeBright, fontSize = 10.sp, style = TnumStyle)
                                }
                            }
                            if (cs.anomalyUpgradeLevel < 3) {
                                OutlinedButton(onClick = { engine.upgradeConqueredSystem(cs.systemId, "anomaly") }, border = BorderStroke(1.dp, XColors.Red)) {
                                    Text("ANOM + (${formatCr(4_500_000L * (cs.anomalyUpgradeLevel + 1))})", color = XColors.Red, fontSize = 10.sp, style = TnumStyle)
                                }
                            }
                            if (cs.defenseLevel < 3) {
                                OutlinedButton(onClick = { engine.upgradeConqueredSystem(cs.systemId, "defense") }, border = BorderStroke(1.dp, XColors.Cyan)) {
                                    Text("DEF + (${formatCr(3_500_000L * (cs.defenseLevel + 1))})", color = XColors.Cyan, fontSize = 10.sp, style = TnumStyle)
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun SkillsOverlay(state: GameState, engine: GameEngine) {
    val maxSlots = state.maxConcurrentSkillTrainings()
    val now = System.currentTimeMillis()
    Column(modifier = Modifier.fillMaxSize()) {
        val activeText = if (state.activeTrainings.isNotEmpty()) {
            val summary = state.activeTrainings.joinToString(" • ") { tr ->
                val remSec = ((tr.endsAtMs - now) / 1000L).coerceAtLeast(0L)
                "${tr.skill.displayName} Lv ${tr.targetLevel} (${formatDuration(remSec)})"
            }
            "Slots ${state.activeTrainings.size}/$maxSlots • $summary"
        } else {
            "Slots 0/$maxSlots • Train Neural Multitasking to unlock up to 5 concurrent skills (trains offline!)"
        }

        OverlayHeader(
            title = "PILOT SKILLS",
            subtitle = activeText,
            credits = state.credits,
            icon = Icons.Rounded.School,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )

        // Auto-Train Skill Plan + Credit Surplus Reserve Buffer
        val reservePresets = listOf(
            "0" to 0L, "500K" to 500_000L, "1M" to 1_000_000L, "5M" to 5_000_000L,
            "25M" to 25_000_000L, "100M" to 100_000_000L, "1B" to 1_000_000_000L, "9B" to 9_000_000_000L
        )
        Column(modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp), verticalArrangement = Arrangement.spacedBy(5.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                val autoOn = state.settings.autoTrainSkills
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(if (autoOn) XColors.Green else XColors.RaisedDark)
                        .border(1.dp, if (autoOn) XColors.Green else XColors.BorderDark, RoundedCornerShape(6.dp))
                        .clickable { engine.setAutoTrainSkills(!autoOn) }
                        .padding(horizontal = 10.dp, vertical = 5.dp)
                ) {
                    Text(
                        if (autoOn) "AUTO-TRAIN PLAN: ON" else "AUTO-TRAIN PLAN: OFF",
                        color = if (autoOn) Color(0xFF0A0D14) else XColors.TextPrimary,
                        fontSize = 10.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                }
                Text(
                    "Reserve: ${formatCr(state.settings.skillReserveCredits)}",
                    color = XColors.OrangeBright,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.Bold
                )
            }
            LazyRow(horizontalArrangement = Arrangement.spacedBy(5.dp)) {
                items(reservePresets) { (lbl, amt) ->
                    val sel = state.settings.skillReserveCredits == amt
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(6.dp))
                            .background(if (sel) XColors.Cyan else XColors.RaisedDark)
                            .border(1.dp, if (sel) XColors.Cyan else XColors.BorderDark, RoundedCornerShape(6.dp))
                            .clickable { engine.setSkillReserveCredits(amt) }
                            .padding(horizontal = 8.dp, vertical = 4.dp)
                    ) {
                        Text(lbl, color = if (sel) Color(0xFF0A0D14) else XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                    }
                }
            }
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            items(SkillType.progressiveOrder) { skill ->
                val lvl = state.skillLevels[skill] ?: 0
                val activeTr = state.activeTrainings.firstOrNull { it.skill == skill }
                val isTraining = activeTr != null
                val hasFreeSlot = state.activeTrainings.size < maxSlots
                TacticalGlassSurface(
                    cornerRadius = 10.dp,
                    accentColor = if (isTraining) XColors.Orange else if (lvl >= 5) XColors.Green.copy(alpha = 0.7f) else null
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Text("${skill.displayName}  —  Lv $lvl / 5", color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                                MiniInfoChip(skill.category.uppercase(), XColors.Cyan)
                            }
                            Text("${skill.description} (${skill.bonusPerLevel})", color = XColors.TextMuted, fontSize = 10.sp)
                            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                for (i in 1..5) {
                                    val filled = i <= lvl
                                    Box(
                                        modifier = Modifier
                                            .width(24.dp)
                                            .height(5.5.dp)
                                            .clip(RoundedCornerShape(3.dp))
                                            .background(
                                                if (filled) Brush.horizontalGradient(listOf(XColors.Orange, XColors.OrangeBright))
                                                else Brush.horizontalGradient(listOf(Color(0xFF141824), Color(0xFF141824)))
                                            )
                                            .border(0.6.dp, if (filled) XColors.OrangeBright.copy(alpha = 0.6f) else XColors.BorderDark, RoundedCornerShape(3.dp))
                                    )
                                }
                            }
                        }
                        if (lvl < 5) {
                            if (isTraining && activeTr != null) {
                                val remSec = ((activeTr.endsAtMs - now) / 1000L).coerceAtLeast(0L)
                                Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                    MiniInfoChip(formatDuration(remSec), XColors.OrangeBright)
                                    OutlinedButton(
                                        onClick = { engine.cancelSkillTraining(skill) },
                                        border = BorderStroke(1.dp, XColors.BorderHover),
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp)
                                    ) {
                                        Text("PAUSE", color = XColors.TextMuted, fontSize = 9.sp, fontWeight = FontWeight.Bold)
                                    }
                                }
                            } else {
                                val cost = skill.trainingCost(lvl + 1)
                                val dur = skill.trainingDurationSec(lvl)
                                val canAfford = state.credits >= cost
                                val canTrain = hasFreeSlot && canAfford
                                Button(
                                    onClick = { engine.startSkillTraining(skill) },
                                    enabled = canTrain,
                                    colors = ButtonDefaults.buttonColors(
                                        containerColor = if (canTrain) XColors.Orange else XColors.RaisedDark,
                                        contentColor = if (canTrain) XColors.BgDark else XColors.TextSubtle
                                    ),
                                    shape = RoundedCornerShape(8.dp)
                                ) {
                                    Text(
                                        when {
                                            !hasFreeSlot -> "SLOTS FULL"
                                            !canAfford -> "NEED ${formatCr(cost)}"
                                            else -> "LV ${lvl + 1} • ${formatCr(cost)} (${formatDuration(dur)})"
                                        },
                                        fontSize = 10.sp,
                                        fontWeight = FontWeight.ExtraBold
                                    )
                                }
                            }
                        } else {
                            MiniInfoChip("MAXED", XColors.Green)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun WealthOverlay(state: GameState, engine: GameEngine) {
    val elapsedHours = ((System.currentTimeMillis() - state.wealth.sessionStartMs) / 3_600_000.0).coerceAtLeast(1.0 / 60.0)
    val crPerHour = (state.wealth.sessionEarnedCr / elapsedHours).toLong()
    val totalLifetime = (state.wealth.lifetimeMiningCr + state.wealth.lifetimeRattingCr +
        state.wealth.lifetimeMoonCr + state.wealth.lifetimeStashCr + state.wealth.lifetimeConquestCr +
        state.wealth.lifetimeIndustryCr).coerceAtLeast(1L)

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "WEALTH & FARMING LEDGER",
            subtitle = "100% Free-To-Play Economy • Track Every Credit Earned",
            credits = state.credits,
            icon = Icons.Rounded.AccountBalanceWallet,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                StatCard("TOTAL NET WORTH", formatCr(state.estimateNetWorth()), XColors.OrangeBright, Modifier.weight(1f))
                StatCard("LIQUID WALLET", formatCr(state.credits), XColors.Green, Modifier.weight(1f))
                StatCard("SESSION RATE", "${formatCr(crPerHour)} / hr", XColors.Cyan, Modifier.weight(1f))
                StatCard("ORE MINED", "${state.wealth.totalOreMinedM3.toInt()} m³", XColors.Orange, Modifier.weight(1f))
            }

            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Orange, showCornerTicks = true, modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    TacticalSectionHeader("LIFETIME EARNINGS BY SOURCE", XColors.Orange)
                    WealthBarRow("Mining & Refining", state.wealth.lifetimeMiningCr, totalLifetime, XColors.Orange)
                    WealthBarRow("Industrial Manufacturing", state.wealth.lifetimeIndustryCr, totalLifetime, XColors.Green)
                    WealthBarRow("Ratting Bounties (${state.wealth.totalRatsDestroyed} kills)", state.wealth.lifetimeRattingCr, totalLifetime, XColors.Red)
                    WealthBarRow("Moon Farming", state.wealth.lifetimeMoonCr, totalLifetime, XColors.OrangeBright)
                    WealthBarRow("Exploration Stashes (${state.wealth.totalStashesCracked} cracked)", state.wealth.lifetimeStashCr, totalLifetime, XColors.Cyan)
                    WealthBarRow("Void-Sec Conquest Tax", state.wealth.lifetimeConquestCr, totalLifetime, XColors.Purple)
                }
            }
        }
    }
}

@Composable
private fun MiningGuideOverlay(state: GameState, engine: GameEngine) {
    var selectedTab by remember { mutableStateOf(0) }
    val buildableShips = remember {
        GameCatalog.ships.filter { it.mineralBuildCost.isNotEmpty() }.sortedBy { it.price }
    }
    val nextUnowned = remember(state.ownedShipIds) {
        buildableShips.firstOrNull { it.id !in state.ownedShipIds } ?: buildableShips.lastOrNull()
    }
    var selectedShipId by remember(nextUnowned?.id) { mutableStateOf(nextUnowned?.id) }
    var filterMineral by remember { mutableStateOf<MineralType?>(null) }

    val distCache = remember(state.currentSystemId) {
        GalaxyMap.systems.associate { sys ->
            sys.id to if (sys.id == state.currentSystemId) 0 else GalaxyMap.findRoute(state.currentSystemId, sys.id).size
        }
    }
    val refineEff = 0.62 + ((state.skillLevels[SkillType.REPROCESSING] ?: 1) - 1) * 0.04

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "MINING GUIDE & SHIP PLANNER",
            subtitle = "Exact Ores & Star Systems • Tap any system to plot route",
            credits = state.credits,
            icon = Icons.Rounded.Landscape,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )

        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            listOf("NEXT SHIP PLANNER", "MINERAL → ORE → SYSTEMS").forEachIndexed { idx, label ->
                val active = selectedTab == idx
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(8.dp))
                        .background(if (active) XColors.Orange else XColors.RaisedDark)
                        .border(1.dp, if (active) XColors.OrangeBright else XColors.BorderDark, RoundedCornerShape(8.dp))
                        .clickable { selectedTab = idx }
                        .padding(horizontal = 12.dp, vertical = 6.dp)
                ) {
                    Text(
                        label,
                        color = if (active) XColors.BgDark else XColors.TextPrimary,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                }
            }
        }

        if (selectedTab == 0) {
            val targetShip = buildableShips.firstOrNull { it.id == selectedShipId } ?: nextUnowned
            LazyColumn(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(horizontal = 12.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                contentPadding = PaddingValues(bottom = 16.dp)
            ) {
                item {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(buildableShips) { sh ->
                            val isSel = sh.id == targetShip?.id
                            val owned = sh.id in state.ownedShipIds
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(8.dp))
                                    .background(if (isSel) XColors.OrangeTint else XColors.CardDark)
                                    .border(1.dp, if (isSel) XColors.Orange else XColors.BorderDark, RoundedCornerShape(8.dp))
                                    .clickable { selectedShipId = sh.id }
                                    .padding(horizontal = 10.dp, vertical = 6.dp)
                            ) {
                                Text(
                                    "${sh.name}${if (owned) " ✓" else ""}",
                                    color = if (isSel) XColors.OrangeBright else if (owned) XColors.Green else XColors.TextPrimary,
                                    fontSize = 10.5.sp,
                                    fontWeight = FontWeight.Bold
                                )
                            }
                        }
                    }
                }

                if (targetShip != null) {
                    items(targetShip.mineralBuildCost.entries.toList()) { (minType, need) ->
                        val have = state.hangarMinerals[minType] ?: 0
                        val missing = (need - have).coerceAtLeast(0)
                        val frac = if (need > 0) (have.toFloat() / need.toFloat()).coerceIn(0f, 1f) else 1f
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(10.dp))
                                .background(XColors.CardDark)
                                .border(1.dp, XColors.BorderDark, RoundedCornerShape(10.dp))
                                .padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(5.dp)
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Text(minType.displayName, color = Color(minType.colorHex), fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                                Text(
                                    if (missing == 0) "READY ($have / $need)" else "NEED $missing MORE ($have / $need)",
                                    color = if (missing == 0) XColors.Green else XColors.OrangeBright,
                                    fontSize = 10.5.sp,
                                    fontWeight = FontWeight.Bold,
                                    style = TnumStyle
                                )
                            }
                            LinearProgressIndicator(
                                progress = { frac },
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(5.dp)
                                    .clip(RoundedCornerShape(3.dp)),
                                color = if (missing == 0) XColors.Green else XColors.Orange,
                                trackColor = XColors.RaisedDark
                            )
                            if (missing > 0) {
                                val bestOres = OreType.entries
                                    .filter { (it.refineYieldPer100[minType] ?: 0) > 0 }
                                    .sortedByDescending { it.refineYieldPer100[minType] ?: 0 }
                                    .take(2)
                                bestOres.forEach { ore ->
                                    val y100 = ore.refineYieldPer100[minType] ?: 0
                                    val estUnits = kotlin.math.ceil((missing / (y100 * refineEff).coerceAtLeast(1.0)) * 100.0).toInt()
                                    Text(
                                        "Mine ${ore.displayName} ($y100/100 → ~$estUnits ore units)",
                                        color = Color(ore.colorHex),
                                        fontSize = 10.5.sp,
                                        fontWeight = FontWeight.SemiBold
                                    )
                                    val systems = GalaxyMap.systems
                                        .filter { ore in it.availableOres() }
                                        .sortedWith(compareBy<StarSystemDef> { distCache[it.id] ?: 99 }.thenByDescending { it.security })
                                        .take(5)
                                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        items(systems) { sys ->
                                            val jumps = distCache[sys.id] ?: 0
                                            val tag = if (jumps == 0) "HERE" else "${jumps}j"
                                            Box(
                                                modifier = Modifier
                                                    .clip(RoundedCornerShape(6.dp))
                                                    .background(if (jumps == 0) XColors.GreenTint else XColors.RaisedDark)
                                                    .border(1.dp, if (jumps == 0) XColors.Green else XColors.BorderHover, RoundedCornerShape(6.dp))
                                                    .clickable(enabled = jumps > 0) {
                                                        engine.setAutopilotDestination(sys.id)
                                                        engine.setOverlay(ActiveOverlay.NONE)
                                                    }
                                                    .padding(horizontal = 8.dp, vertical = 4.dp)
                                            ) {
                                                Text(
                                                    "${sys.name} [${String.format("%.1f", sys.security)}] ($tag)",
                                                    color = if (jumps == 0) XColors.Green else XColors.TextPrimary,
                                                    fontSize = 9.5.sp,
                                                    fontWeight = FontWeight.Bold
                                                )
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        } else {
            LazyRow(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 12.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                item {
                    val active = filterMineral == null
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(6.dp))
                            .background(if (active) XColors.Orange else XColors.RaisedDark)
                            .clickable { filterMineral = null }
                            .padding(horizontal = 9.dp, vertical = 4.dp)
                    ) {
                        Text("ALL", color = if (active) XColors.BgDark else XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }
                }
                items(MineralType.entries) { m ->
                    val active = filterMineral == m
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(6.dp))
                            .background(if (active) XColors.Orange else XColors.RaisedDark)
                            .clickable { filterMineral = m }
                            .padding(horizontal = 9.dp, vertical = 4.dp)
                    ) {
                        Text(m.displayName, color = if (active) XColors.BgDark else Color(m.colorHex), fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }

            val minsToShow = filterMineral?.let { listOf(it) } ?: MineralType.entries
            LazyColumn(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(horizontal = 12.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                contentPadding = PaddingValues(bottom = 16.dp)
            ) {
                items(minsToShow) { m ->
                    val stock = state.hangarMinerals[m] ?: 0
                    val ores = OreType.entries
                        .filter { (it.refineYieldPer100[m] ?: 0) > 0 }
                        .sortedByDescending { it.refineYieldPer100[m] ?: 0 }
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(10.dp))
                            .background(XColors.CardDark)
                            .border(1.dp, XColors.BorderDark, RoundedCornerShape(10.dp))
                            .padding(10.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp)
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Text(m.displayName, color = Color(m.colorHex), fontSize = 12.5.sp, fontWeight = FontWeight.ExtraBold)
                            Text("In Hangar: $stock", color = XColors.TextMuted, fontSize = 10.5.sp, style = TnumStyle)
                        }
                        ores.forEach { ore ->
                            val y100 = ore.refineYieldPer100[m] ?: 0
                            Text(
                                "${ore.displayName} (yields $y100/100 • Tier ${ore.tier})",
                                color = Color(ore.colorHex),
                                fontSize = 10.5.sp,
                                fontWeight = FontWeight.Bold
                            )
                            val systems = GalaxyMap.systems
                                .filter { ore in it.availableOres() }
                                .sortedWith(compareBy<StarSystemDef> { distCache[it.id] ?: 99 }.thenByDescending { it.security })
                            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                items(systems) { sys ->
                                    val jumps = distCache[sys.id] ?: 0
                                    val tag = if (jumps == 0) "HERE" else "${jumps}j"
                                    Box(
                                        modifier = Modifier
                                            .clip(RoundedCornerShape(6.dp))
                                            .background(if (jumps == 0) XColors.GreenTint else XColors.RaisedDark)
                                            .border(1.dp, if (jumps == 0) XColors.Green else XColors.BorderHover, RoundedCornerShape(6.dp))
                                            .clickable(enabled = jumps > 0) {
                                                engine.setAutopilotDestination(sys.id)
                                                engine.setOverlay(ActiveOverlay.NONE)
                                            }
                                            .padding(horizontal = 8.dp, vertical = 4.dp)
                                    ) {
                                        Text(
                                            "${sys.name} [${String.format("%.1f", sys.security)}] ($tag)",
                                            color = if (jumps == 0) XColors.Green else XColors.TextPrimary,
                                            fontSize = 9.5.sp,
                                            fontWeight = FontWeight.Bold
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

private data class AssetItemRow(
    val key: String,
    val name: String,
    val category: String,
    val location: String,
    val qty: Int,
    val unitValue: Long,
    val totalValue: Long,
    val color: Color,
    val vaultModuleId: String? = null,
    val modCat: ModuleCategory? = null
)

private data class ShipCargoRow(
    val key: String,
    val name: String,
    val category: String,
    val qty: Int,
    val volumeM3: Double,
    val totalValue: Long,
    val color: Color
)

@Composable
private fun ShipCargoHoldOverlay(
    state: GameState,
    engine: GameEngine,
    onShowAllAssets: () -> Unit
) {
    val categories = listOf("ALL", "ORES", "MOON ORES", "LOOT")
    var selectedCat by remember { mutableStateOf("ALL") }
    var shipSortCol by remember { mutableIntStateOf(4) } // 0=Item, 1=Type, 2=Qty, 3=Vol, 4=Value
    var shipSortAsc by remember { mutableStateOf(false) }

    val usedM3 = state.oreHoldUsedM3()
    val capM3 = state.oreHoldCapacityM3()
    val pct = if (capM3 > 0.0) (usedM3 / capM3).coerceIn(0.0, 1.0) else 0.0
    val barColor = when {
        pct >= 0.90 -> XColors.Red
        pct >= 0.75 -> XColors.Orange
        else -> XColors.Cyan
    }

    val shipRows = remember(state.oreHold, state.moonHold, state.lootHold) {
        buildList {
            state.oreHold.filterValues { it > 0 }.forEach { (ore, qty) ->
                add(ShipCargoRow("s_ore_${ore.name}", ore.displayName, "ORES", qty, ore.volumeM3 * qty, ore.basePrice * qty, Color(ore.colorHex)))
            }
            state.moonHold.filterValues { it > 0 }.forEach { (m, qty) ->
                add(ShipCargoRow("s_moon_${m.name}", m.displayName, "MOON ORES", qty, m.volumeM3 * qty, m.basePrice * qty, Color(m.colorHex)))
            }
            state.lootHold.filterValues { it > 0 }.forEach { (l, qty) ->
                add(ShipCargoRow("s_loot_${l.name}", l.displayName, "LOOT", qty, 2.0 * qty, l.basePrice * qty, Color(l.colorHex)))
            }
        }
    }

    val filtered = shipRows
        .filter { selectedCat == "ALL" || it.category == selectedCat }
        .let { list ->
            when (shipSortCol to shipSortAsc) {
                0 to true -> list.sortedBy { it.name }
                0 to false -> list.sortedByDescending { it.name }
                1 to true -> list.sortedWith(compareBy<ShipCargoRow> { it.category }.thenByDescending { it.totalValue })
                1 to false -> list.sortedWith(compareByDescending<ShipCargoRow> { it.category }.thenByDescending { it.totalValue })
                2 to true -> list.sortedBy { it.qty }
                2 to false -> list.sortedByDescending { it.qty }
                3 to true -> list.sortedBy { it.volumeM3 }
                3 to false -> list.sortedByDescending { it.volumeM3 }
                4 to true -> list.sortedBy { it.totalValue }
                else -> list.sortedWith(compareByDescending<ShipCargoRow> { it.totalValue }.thenBy { it.name })
            }
        }
    val totalVal = filtered.sumOf { it.totalValue }
    val totalUnits = filtered.sumOf { it.qty }

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "SHIP CARGO HOLD",
            subtitle = "${state.activeShip.name} (${state.activeShip.shipClass.name}) • ${filtered.size} types ($totalUnits units) • Est. ${formatCr(totalVal)}",
            credits = state.credits,
            icon = Icons.Rounded.Inventory2,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )

        // Visual Capacity Bar + All Assets toggle
        Column(modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "HOLD CAPACITY: ${"%.1f".format(usedM3)} / ${"%.1f".format(capM3)} m³ (${(pct * 100.0).toInt()}%)",
                    color = barColor,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.ExtraBold
                )
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(XColors.RaisedDark)
                        .border(1.dp, XColors.Orange.copy(alpha = 0.6f), RoundedCornerShape(6.dp))
                        .clickable { onShowAllAssets() }
                        .padding(horizontal = 9.dp, vertical = 4.dp)
                ) {
                    Text("ALL ASSETS", color = XColors.OrangeBright, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
            Spacer(Modifier.height(5.dp))
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(10.dp)
                    .clip(RoundedCornerShape(5.dp))
                    .background(Color(0xFF0A0D14))
                    .border(1.dp, XColors.BorderDark, RoundedCornerShape(5.dp))
            ) {
                Box(
                    modifier = Modifier
                        .fillMaxHeight()
                        .fillMaxWidth(pct.toFloat())
                        .clip(RoundedCornerShape(5.dp))
                        .background(barColor)
                )
            }
        }

        // Category Filter Chips
        LazyRow(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 4.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            items(categories) { cat ->
                val active = selectedCat == cat
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(if (active) XColors.Cyan else XColors.RaisedDark)
                        .border(1.dp, if (active) XColors.Cyan else XColors.BorderDark, RoundedCornerShape(6.dp))
                        .clickable { selectedCat = cat }
                        .padding(horizontal = 10.dp, vertical = 5.dp)
                ) {
                    Text(cat, color = if (active) Color(0xFF0A0D14) else XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
        }

        // Clickable Sortable Column Headers (Ship Cargo Hold)
        Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 4.dp),
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            listOf(0 to "ITEM", 1 to "TYPE", 2 to "QTY", 3 to "VOL", 4 to "VALUE").forEach { (col, lbl) ->
                val active = shipSortCol == col
                val arrow = if (active) (if (shipSortAsc) " ▲" else " ▼") else ""
                Text(
                    text = "$lbl$arrow",
                    color = if (active) XColors.Cyan else XColors.TextMuted,
                    fontSize = 10.sp,
                    fontWeight = FontWeight.ExtraBold,
                    modifier = Modifier.clickable {
                        if (shipSortCol == col) shipSortAsc = !shipSortAsc
                        else { shipSortCol = col; shipSortAsc = (col == 0 || col == 1) }
                    }
                )
            }
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(5.dp)
        ) {
            if (filtered.isEmpty()) {
                item {
                    TacticalGlassSurface(cornerRadius = 10.dp) {
                        Text(
                            text = if (shipRows.isEmpty())
                                "Ship cargo hold is empty. Mine asteroids, harvest moons, or loot wrecks in space."
                            else
                                "No ${selectedCat.lowercase()} currently in ship cargo hold.",
                            color = XColors.TextMuted,
                            fontSize = 12.sp,
                            modifier = Modifier.padding(14.dp)
                        )
                    }
                }
            }
            items(filtered, key = { it.key }) { row ->
                TacticalGlassSurface(cornerRadius = 8.dp) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 9.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp)
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(row.name, color = row.color, fontSize = 13.sp, fontWeight = FontWeight.Bold)
                            Text("${row.category} • x${row.qty} • ${"%.1f".format(row.volumeM3)} m³", color = XColors.TextMuted, fontSize = 10.sp)
                        }
                        Text(formatCr(row.totalValue), color = XColors.OrangeBright, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }
        }
    }
}

@Composable
private fun CargoOverlay(state: GameState, engine: GameEngine) {
    val isDocked = state.flightMode == FlightMode.DOCKED
    var showAllAssetsInSpace by remember(isDocked) { mutableStateOf(false) }

    if (!isDocked && !showAllAssetsInSpace) {
        ShipCargoHoldOverlay(state, engine, onShowAllAssets = { showAllAssetsInSpace = true })
        return
    }

    val categories = listOf("ALL", "MODULES", "ORES", "MINERALS", "MOON", "LOOT", "SHIPS")
    val sortLabels = listOf("VALUE ↓", "VALUE ↑", "NAME A-Z", "QTY ↓", "CATEGORY")
    var selectedCat by remember { mutableStateOf("ALL") }
    var sortIdx by remember { mutableIntStateOf(0) }
    var searchQuery by remember { mutableStateOf("") }

    val allRows = remember(
        state.ownedModuleIds, state.modules, state.oreHold, state.hangarOres,
        state.hangarMinerals, state.moonHold, state.hangarMoonOres,
        state.lootHold, state.hangarLoot, state.ownedShipIds, state.activeShipId
    ) {
        buildList {
            state.ownedModuleIds.groupingBy { it }.eachCount().forEach { (id, qty) ->
                val mod = GameCatalog.moduleById[id] ?: return@forEach
                add(AssetItemRow("vault_$id", mod.name, "MODULES", "MODULE VAULT", qty, mod.price, mod.price * qty, moduleAccentColor(mod.category), id, mod.category))
            }
            state.modules.groupingBy { it.moduleId }.eachCount().forEach { (id, qty) ->
                val mod = GameCatalog.moduleById[id] ?: return@forEach
                add(AssetItemRow("fit_$id", mod.name, "MODULES", "FITTED", qty, mod.price, mod.price * qty, moduleAccentColor(mod.category), null, mod.category))
            }
            state.oreHold.filterValues { it > 0 }.forEach { (ore, qty) ->
                add(AssetItemRow("s_ore_${ore.name}", ore.displayName, "ORES", "SHIP HOLD", qty, ore.basePrice, ore.basePrice * qty, Color(ore.colorHex)))
            }
            state.hangarOres.filterValues { it > 0 }.forEach { (ore, qty) ->
                add(AssetItemRow("h_ore_${ore.name}", ore.displayName, "ORES", "HANGAR", qty, ore.basePrice, ore.basePrice * qty, Color(ore.colorHex)))
            }
            state.hangarMinerals.filterValues { it > 0 }.forEach { (m, qty) ->
                add(AssetItemRow("h_min_${m.name}", m.displayName, "MINERALS", "HANGAR", qty, m.basePrice, m.basePrice * qty, Color(m.colorHex)))
            }
            state.moonHold.filterValues { it > 0 }.forEach { (m, qty) ->
                add(AssetItemRow("s_moon_${m.name}", m.displayName, "MOON", "SHIP HOLD", qty, m.basePrice, m.basePrice * qty, Color(m.colorHex)))
            }
            state.hangarMoonOres.filterValues { it > 0 }.forEach { (m, qty) ->
                add(AssetItemRow("h_moon_${m.name}", m.displayName, "MOON", "HANGAR", qty, m.basePrice, m.basePrice * qty, Color(m.colorHex)))
            }
            state.lootHold.filterValues { it > 0 }.forEach { (l, qty) ->
                add(AssetItemRow("s_loot_${l.name}", l.displayName, "LOOT", "SHIP HOLD", qty, l.basePrice, l.basePrice * qty, Color(l.colorHex)))
            }
            state.hangarLoot.filterValues { it > 0 }.forEach { (l, qty) ->
                add(AssetItemRow("h_loot_${l.name}", l.displayName, "LOOT", "HANGAR", qty, l.basePrice, l.basePrice * qty, Color(l.colorHex)))
            }
            state.ownedShipIds.forEach { sid ->
                val sh = GameCatalog.shipById[sid] ?: return@forEach
                val loc = if (sid == state.activeShipId) "ACTIVE SHIP" else "SHIP HANGAR"
                add(AssetItemRow("ship_$sid", "${sh.name} (${sh.shipClass.name})", "SHIPS", loc, 1, sh.price, sh.price, XColors.OrangeBright))
            }
        }
    }

    val q = searchQuery.trim()
    val filtered = allRows.filter { r ->
        (selectedCat == "ALL" || r.category == selectedCat) &&
            (q.isEmpty() || r.name.contains(q, ignoreCase = true) || r.location.contains(q, ignoreCase = true))
    }.let { list ->
        when (sortIdx) {
            1 -> list.sortedWith(compareBy<AssetItemRow> { it.totalValue }.thenBy { it.name })
            2 -> list.sortedBy { it.name }
            3 -> list.sortedWith(compareByDescending<AssetItemRow> { it.qty }.thenByDescending { it.totalValue })
            4 -> list.sortedWith(compareBy<AssetItemRow> { it.category }.thenByDescending { it.totalValue })
            else -> list.sortedWith(compareByDescending<AssetItemRow> { it.totalValue }.thenBy { it.name })
        }
    }
    val totalVal = filtered.sumOf { it.totalValue }

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "ASSETS & INVENTORY",
            subtitle = "${filtered.size} items • Value ${formatCr(totalVal)} • Hold ${state.oreHoldUsedM3().toInt()}/${state.oreHoldCapacityM3().toInt()} m³",
            credits = state.credits,
            icon = Icons.Rounded.Inventory2,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )

        if (!isDocked) {
            Row(
                modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.End
            ) {
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(XColors.RaisedDark)
                        .border(1.dp, XColors.Cyan.copy(alpha = 0.65f), RoundedCornerShape(6.dp))
                        .clickable { showAllAssetsInSpace = false }
                        .padding(horizontal = 10.dp, vertical = 4.dp)
                ) {
                    Text("SHIP CARGO VIEW", color = XColors.Cyan, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
        }

        // Category Filter Chips
        LazyRow(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            items(categories) { cat ->
                val active = selectedCat == cat
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(if (active) XColors.Orange else XColors.RaisedDark)
                        .border(1.dp, if (active) XColors.OrangeBright else XColors.BorderDark, RoundedCornerShape(6.dp))
                        .clickable { selectedCat = cat }
                        .padding(horizontal = 10.dp, vertical = 5.dp)
                ) {
                    Text(cat, color = if (active) Color(0xFF0A0D14) else XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
        }

        // Search + Sort Row
        Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 2.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            OutlinedTextField(
                value = searchQuery,
                onValueChange = { searchQuery = it },
                placeholder = { Text("Search assets...", fontSize = 11.sp, color = XColors.TextSubtle) },
                singleLine = true,
                modifier = Modifier.weight(1f),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedTextColor = XColors.TextPrimary,
                    unfocusedTextColor = XColors.TextPrimary,
                    focusedContainerColor = Color(0xFF0A0D14),
                    unfocusedContainerColor = Color(0xFF0A0D14),
                    focusedBorderColor = XColors.Orange,
                    unfocusedBorderColor = XColors.BorderDark
                )
            )
            Box(
                modifier = Modifier
                    .clip(RoundedCornerShape(8.dp))
                    .background(XColors.RaisedDark)
                    .border(1.dp, XColors.Cyan.copy(alpha = 0.55f), RoundedCornerShape(8.dp))
                    .clickable { sortIdx = (sortIdx + 1) % sortLabels.size }
                    .padding(horizontal = 10.dp, vertical = 10.dp)
            ) {
                Text("SORT: ${sortLabels[sortIdx]}", color = XColors.Cyan, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
            }
        }

        // Clickable Sortable Column Headers (Assets & Inventory)
        Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 4.dp),
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            listOf(2 to "ITEM", 4 to "LOCATION", 3 to "QTY", 0 to "VALUE").forEach { (mode, lbl) ->
                val active = sortIdx == mode || (mode == 0 && sortIdx == 1)
                val arrow = if (active) (if (sortIdx == 1 || sortIdx == 2) " ▲" else " ▼") else ""
                Text(
                    text = "$lbl$arrow",
                    color = if (active) XColors.OrangeBright else XColors.TextMuted,
                    fontSize = 10.sp,
                    fontWeight = FontWeight.ExtraBold,
                    modifier = Modifier.clickable {
                        sortIdx = if (mode == 0 && sortIdx == 0) 1 else mode
                    }
                )
            }
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(5.dp)
        ) {
            if (filtered.isEmpty()) {
                item {
                    TacticalGlassSurface(cornerRadius = 10.dp) {
                        Text(
                            text = "No matching assets found.",
                            color = XColors.TextMuted,
                            fontSize = 12.sp,
                            modifier = Modifier.padding(14.dp)
                        )
                    }
                }
            }
            items(filtered, key = { it.key }) { row ->
                TacticalGlassSurface(cornerRadius = 8.dp) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        if (row.modCat != null) {
                            ModuleVectorIcon(category = row.modCat, tint = row.color, modifier = Modifier.size(20.dp))
                        }
                        Column(modifier = Modifier.weight(1f)) {
                            Text(row.name, color = row.color, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                            Text("${row.location} • x${row.qty}", color = XColors.TextMuted, fontSize = 10.sp)
                        }
                        Text(formatCr(row.totalValue), color = XColors.OrangeBright, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                        if (row.vaultModuleId != null) {
                            if (isDocked) {
                                Box(
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(6.dp))
                                        .background(XColors.Orange)
                                        .clickable { engine.fitModuleFromVault(row.vaultModuleId) }
                                        .padding(horizontal = 8.dp, vertical = 4.dp)
                                ) {
                                    Text("FIT", color = Color(0xFF0A0D14), fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                                }
                            }
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(6.dp))
                                    .background(XColors.RaisedDark)
                                    .border(1.dp, XColors.BorderHover, RoundedCornerShape(6.dp))
                                    .clickable { engine.sellVaultModule(row.vaultModuleId) }
                                    .padding(horizontal = 8.dp, vertical = 4.dp)
                            ) {
                                Text("SELL", color = XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                            }
                            if (row.qty > 1) {
                                Box(
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(6.dp))
                                        .background(XColors.RaisedDark)
                                        .border(1.dp, XColors.Orange.copy(alpha = 0.6f), RoundedCornerShape(6.dp))
                                        .clickable { engine.sellAllVaultModules(row.vaultModuleId) }
                                        .padding(horizontal = 7.dp, vertical = 4.dp)
                                ) {
                                    Text("ALL", color = XColors.OrangeBright, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun SettingsOverlay(state: GameState, engine: GameEngine) {
    val switchColors = SwitchDefaults.colors(
        checkedThumbColor = XColors.BgDark,
        checkedTrackColor = XColors.Orange,
        checkedBorderColor = XColors.OrangeBright,
        uncheckedThumbColor = XColors.TextMuted,
        uncheckedTrackColor = XColors.RaisedDark,
        uncheckedBorderColor = XColors.BorderHover
    )
    val inputColors = OutlinedTextFieldDefaults.colors(
        focusedTextColor = XColors.TextPrimary,
        unfocusedTextColor = XColors.TextPrimary,
        focusedContainerColor = Color(0xFF0A0D14),
        unfocusedContainerColor = Color(0xFF0A0D14),
        focusedBorderColor = XColors.Orange,
        unfocusedBorderColor = XColors.BorderDark,
        cursorColor = XColors.OrangeBright,
        focusedLabelColor = XColors.OrangeBright,
        unfocusedLabelColor = XColors.TextMuted
    )

    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val updateStatus by UpdateChecker.status.collectAsState()
    LaunchedEffect(Unit) {
        UpdateChecker.checkForUpdate(silent = true)
    }

    var serverInput by remember(state.settings.syncServerUrl) { mutableStateOf(state.settings.syncServerUrl) }
    var profileInput by remember(state.settings.syncProfileId) { mutableStateOf(state.settings.syncProfileId) }
    var keyInput by remember(state.settings.syncKey) { mutableStateOf(state.settings.syncKey) }

    fun saveSyncInputs() {
        val cleanedUrl = serverInput.trim()
        val cleanedProfile = profileInput.trim().ifBlank { "default" }
        val cleanedKey = keyInput.trim()
        engine.updateSettings {
            it.copy(
                syncServerUrl = cleanedUrl,
                syncProfileId = cleanedProfile,
                syncKey = cleanedKey
            )
        }
    }

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "SETTINGS — SYNC, HUD & GRAPHICS",
            subtitle = "Cross-device save sync, readability, framerate, and tactical automation",
            credits = state.credits,
            icon = Icons.Rounded.Settings,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            if (state.conqueredSystems.containsKey("apex_throne")) {
                TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Gold, showCornerTicks = true) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text("★ SOVEREIGN CONQUEROR BADGE", color = XColors.Gold, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                            Text("Thanks for playing Voidforge! View your Legacy & Hall of Fame.", color = XColors.TextMuted, fontSize = 9.5.sp)
                        }
                        Spacer(Modifier.width(8.dp))
                        Button(
                            onClick = { engine.setOverlay(ActiveOverlay.VICTORY) },
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Gold, contentColor = XColors.BgDark),
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Text("LEGACY", fontSize = 10.5.sp, fontWeight = FontWeight.ExtraBold)
                        }
                    }
                }
            }
            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = if (updateStatus.updateAvailable) XColors.Orange else XColors.Cyan, showCornerTicks = true) {
                Column(
                    modifier = Modifier.fillMaxWidth().padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                "GAME UPDATES (GITHUB RELEASES — v${updateStatus.currentVersion})",
                                color = if (updateStatus.updateAvailable) XColors.OrangeBright else XColors.Cyan,
                                fontSize = 11.sp,
                                fontWeight = FontWeight.ExtraBold
                            )
                            Text(updateStatus.statusText, color = XColors.TextMuted, fontSize = 9.5.sp)
                        }
                        Spacer(Modifier.width(8.dp))
                        Button(
                            onClick = { scope.launch { UpdateChecker.checkForUpdate(silent = false) } },
                            enabled = !updateStatus.isChecking,
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.RaisedDark, contentColor = XColors.TextPrimary),
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Text(if (updateStatus.isChecking) "CHECKING..." else "CHECK", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                        }
                    }
                    if (updateStatus.updateAvailable) {
                        val targetUrl = updateStatus.downloadUrl.ifBlank { updateStatus.releasePageUrl }
                        if (targetUrl.isNotBlank()) {
                            Button(
                                onClick = {
                                    // Save progress locally & trigger sync before leaving app to update
                                    engine.pauseAndSave()
                                    if (state.settings.syncServerUrl.isNotBlank()) {
                                        engine.uploadSaveToServer(force = true)
                                    }
                                    runCatching {
                                        context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(targetUrl)))
                                    }
                                },
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                shape = RoundedCornerShape(8.dp),
                                modifier = Modifier.fillMaxWidth()
                            ) {
                                Text(
                                    "DOWNLOAD UPDATE v${updateStatus.latestVersion} (SAVES FIRST)",
                                    fontSize = 10.5.sp,
                                    fontWeight = FontWeight.ExtraBold
                                )
                            }
                        }
                    }
                }
            }
            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Green, showCornerTicks = true) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text("SAVE PROGRESS & SYNC TO SERVER", color = XColors.Green, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                        Text(if (state.settings.syncServerUrl.isNotBlank()) "Saves locally and pushes latest save to your cloud sync server" else "Saves local progress to storage", color = XColors.TextMuted, fontSize = 9.5.sp)
                    }
                    Button(
                        onClick = {
                            engine.pauseAndSave()
                            if (state.settings.syncServerUrl.isNotBlank()) {
                                engine.syncNow()
                            }
                        },
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                        shape = RoundedCornerShape(8.dp)
                    ) {
                        Text(if (state.settings.syncServerUrl.isNotBlank()) "SAVE & SYNC NOW" else "SAVE NOW", fontSize = 10.5.sp, fontWeight = FontWeight.ExtraBold)
                    }
                }
            }

            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Orange, showCornerTicks = true) {
                Column(modifier = Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    TacticalSectionHeader(
                        title = "PILOT PORTRAIT & CONTRACT WINGMAN",
                        accent = XColors.OrangeBright,
                        trailing = if (state.wingmanHired) "RANK ${state.wingmanLoyaltyRank}/10" else "NO WINGMAN"
                    )
                    val portraitTiles = remember(context) {
                        runCatching {
                            val bmp = android.graphics.BitmapFactory.decodeResource(context.resources, com.voidforge.game.R.drawable.portraits)
                            if (bmp != null) {
                                val tw = bmp.width / 4
                                val th = bmp.height / 2
                                (0 until 8).map { idx ->
                                    val c = idx % 4
                                    val r = idx / 4
                                    android.graphics.Bitmap.createBitmap(bmp, c * tw, r * th, tw, th).asImageBitmap()
                                }
                            } else emptyList()
                        }.getOrDefault(emptyList())
                    }
                    Text("Pilot Portrait (tap to change)", color = XColors.TextMuted, fontSize = 9.5.sp)
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(5.dp)
                    ) {
                        for (pid in 0 until 8) {
                            val selected = state.playerPortraitId == pid
                            Box(
                                modifier = Modifier
                                    .size(34.dp)
                                    .clip(RoundedCornerShape(6.dp))
                                    .background(XColors.RaisedDark)
                                    .border(if (selected) 2.dp else 1.dp, if (selected) XColors.OrangeBright else XColors.BorderDark, RoundedCornerShape(6.dp))
                                    .clickable { engine.setPlayerPortrait(pid) },
                                contentAlignment = Alignment.Center
                            ) {
                                if (pid < portraitTiles.size) {
                                    androidx.compose.foundation.Image(
                                        bitmap = portraitTiles[pid],
                                        contentDescription = "Portrait $pid",
                                        modifier = Modifier.fillMaxSize()
                                    )
                                } else {
                                    Text(if (pid < 4) "M${pid + 1}" else "F${pid - 3}", color = XColors.TextPrimary, fontSize = 9.sp)
                                }
                            }
                        }
                    }
                    var selectedWmPreview by remember { mutableIntStateOf(0) }
                    data class WmCandidate(val name: String, val gender: String, val portraitId: Int, val role: String, val bonus: String, val bonusSkill: SkillType)
                    val wmCandidates = listOf(
                        WmCandidate("Kaelen Voss", "Male",   0, "Combat Specialist",     "+2 Gunnery & +15% Combat DPS",       SkillType.GUNNERY),
                        WmCandidate("Dax Mercer",  "Male",   1, "Industrial Specialist", "+2 Mining & +18% Ore Yield",         SkillType.MINING),
                        WmCandidate("Sera Vance",  "Female", 4, "Tactical Specialist",   "+2 Drone Ops & +15% Shield/Tank",     SkillType.DRONE_OPS),
                        WmCandidate("Nyla Corvus", "Female", 5, "Recon Specialist",      "+2 Exploration & +20% Bounty Payout", SkillType.EXPLORATION)
                    )
                    Text("Contract Wingman (tap a portrait to inspect & hire — 1 active max)", color = XColors.TextMuted, fontSize = 9.5.sp)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        wmCandidates.forEachIndexed { idx, cand ->
                            val isSel = selectedWmPreview == idx
                            Box(
                                modifier = Modifier
                                    .size(42.dp)
                                    .clip(RoundedCornerShape(8.dp))
                                    .background(XColors.RaisedDark)
                                    .border(if (isSel) 2.dp else 1.dp, if (isSel) XColors.Green else XColors.BorderDark, RoundedCornerShape(8.dp))
                                    .clickable { selectedWmPreview = idx },
                                contentAlignment = Alignment.Center
                            ) {
                                if (cand.portraitId < portraitTiles.size) {
                                    androidx.compose.foundation.Image(
                                        bitmap = portraitTiles[cand.portraitId],
                                        contentDescription = cand.name,
                                        modifier = Modifier.fillMaxSize()
                                    )
                                }
                            }
                        }
                    }
                    val selWm = wmCandidates[selectedWmPreview.coerceIn(0, wmCandidates.lastIndex)]
                    val isCurrentActive = state.wingmanHired && state.wingmanName.equals(selWm.name, ignoreCase = true)
                    val baseLv = state.skillLevels[selWm.bonusSkill] ?: 0
                    val matchedLv = baseLv + 2
                    val cutPct = kotlin.math.round((if (state.wingmanHired) state.wingmanCutRate else 0.08) * 100.0).toInt()
                    Column(verticalArrangement = Arrangement.spacedBy(3.dp)) {
                        Text(
                            text = "${selWm.name} (${selWm.gender}) — ${selWm.role}" + if (isCurrentActive) " [ACTIVE • Rank ${state.wingmanLoyaltyRank}/10]" else "",
                            color = if (isCurrentActive) XColors.Green else XColors.TextPrimary,
                            fontSize = 11.sp,
                            fontWeight = FontWeight.ExtraBold
                        )
                        Text("Skills: Matches yours + ${selWm.bonusSkill.name} Lv $matchedLv (yours: Lv $baseLv) • ${selWm.bonus}", color = XColors.TextMuted, fontSize = 9.sp)
                        Text("Contract Cut: $cutPct% on dock • Long-term Loyalty up to Rank 10", color = XColors.TextMuted, fontSize = 9.sp)
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            if (!isCurrentActive) {
                                Button(
                                    onClick = { engine.hireWingmanById(selectedWmPreview) },
                                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark)
                                ) { Text(if (state.wingmanHired) "SWITCH TO ${selWm.name.uppercase()}" else "HIRE ${selWm.name.uppercase()}", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold) }
                            } else {
                                OutlinedButton(onClick = { engine.dismissWingman() }) { Text("END CONTRACT", color = XColors.Red, fontSize = 9.5.sp) }
                            }
                        }
                    }
                }
            }

            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Cyan, showCornerTicks = true) {
                Column(modifier = Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    TacticalSectionHeader(
                        title = "CLOUD SAVE SYNC (CROSS-DEVICE)",
                        accent = XColors.Cyan,
                        trailing = "REV #${state.syncRevision}"
                    )

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        val statusColor = when {
                            state.isSyncing -> XColors.Cyan
                            state.syncStatusText.startsWith("Synced") || state.syncStatusText.startsWith("Connected") || state.syncStatusText.startsWith("Up to date") -> XColors.Green
                            state.syncStatusText.contains("Failed", ignoreCase = true) || state.syncStatusText.contains("Offline", ignoreCase = true) || state.syncStatusText.contains("Conflict", ignoreCase = true) -> XColors.Red
                            else -> XColors.OrangeBright
                        }
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            Box(
                                modifier = Modifier
                                    .size(7.dp)
                                    .clip(CircleShape)
                                    .background(statusColor)
                            )
                            Text(
                                text = "Status: ${state.syncStatusText}",
                                color = statusColor,
                                fontSize = 10.5.sp,
                                fontWeight = FontWeight.Bold
                            )
                        }
                        if (state.settings.deviceId.isNotBlank()) {
                            Text(
                                text = "ID: ${state.settings.deviceId}",
                                color = XColors.TextSubtle,
                                fontSize = 9.sp,
                                style = TnumStyle
                            )
                        }
                    }

                    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedTextField(
                            value = serverInput,
                            onValueChange = { serverInput = it },
                            label = { Text("Sync Server (Hostname or IP)", fontSize = 10.sp) },
                            placeholder = { Text("e.g. voidforge.local:8799", color = XColors.TextSubtle, fontSize = 10.5.sp) },
                            singleLine = true,
                            colors = inputColors,
                            modifier = Modifier.weight(1.7f)
                        )
                        OutlinedTextField(
                            value = profileInput,
                            onValueChange = { profileInput = it },
                            label = { Text("Profile", fontSize = 10.sp) },
                            placeholder = { Text("default", color = XColors.TextSubtle, fontSize = 10.5.sp) },
                            singleLine = true,
                            colors = inputColors,
                            modifier = Modifier.weight(0.7f)
                        )
                        OutlinedTextField(
                            value = keyInput,
                            onValueChange = { keyInput = it },
                            label = { Text("Sync Key (Optional)", fontSize = 10.sp) },
                            placeholder = { Text("Optional", color = XColors.TextSubtle, fontSize = 10.5.sp) },
                            singleLine = true,
                            colors = inputColors,
                            modifier = Modifier.weight(0.8f)
                        )
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text(
                            "Auto-Sync immediately when progress saves & on app resume",
                            color = XColors.TextPrimary,
                            fontSize = 11.sp
                        )
                        Switch(
                            checked = state.settings.autoSyncEnabled,
                            onCheckedChange = { checked -> engine.updateSettings { it.copy(autoSyncEnabled = checked) } },
                            colors = switchColors
                        )
                    }

                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .horizontalScroll(rememberScrollState()),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        OutlinedButton(
                            onClick = {
                                saveSyncInputs()
                                engine.testSyncConnection()
                            },
                            enabled = !state.isSyncing,
                            border = BorderStroke(1.dp, XColors.Cyan)
                        ) {
                            Text("SAVE & TEST", color = XColors.Cyan, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                        Button(
                            onClick = {
                                saveSyncInputs()
                                engine.syncNow()
                            },
                            enabled = !state.isSyncing,
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                            shape = RoundedCornerShape(8.dp)
                        ) {
                            Text("SYNC NOW", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                        OutlinedButton(
                            onClick = {
                                saveSyncInputs()
                                engine.uploadSaveToServer(force = true)
                            },
                            enabled = !state.isSyncing,
                            border = BorderStroke(1.dp, XColors.Green)
                        ) {
                            Text("UPLOAD THIS DEVICE", color = XColors.Green, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                        OutlinedButton(
                            onClick = {
                                saveSyncInputs()
                                engine.downloadSaveFromServer()
                            },
                            enabled = !state.isSyncing,
                            border = BorderStroke(1.dp, XColors.OrangeBright)
                        ) {
                            Text("LOAD FROM SERVER", color = XColors.OrangeBright, fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                    }

                    Text(
                        text = "Autosaves locally + syncs to your server. Server keeps 50 rolling backups and blocks blank starter saves from overwriting progress.",
                        color = XColors.TextMuted,
                        fontSize = 9.5.sp
                    )
                }
            }

            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.Orange, showCornerTicks = true) {
                Column(modifier = Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        Text("HUD ZOOM SCALE", color = XColors.OrangeBright, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold)
                        Text("${(state.settings.hudScale * 100).toInt()}%", color = XColors.TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                    }
                    Slider(
                        value = state.settings.hudScale,
                        onValueChange = { v -> engine.updateSettings { it.copy(hudScale = v) } },
                        valueRange = 0.75f..1.75f,
                        colors = SliderDefaults.colors(
                            thumbColor = XColors.OrangeBright,
                            activeTrackColor = XColors.Orange,
                            inactiveTrackColor = XColors.RaisedDark
                        )
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        listOf("Compact 85%" to 0.85f, "Standard 105%" to 1.05f, "Large 135%" to 1.35f, "XL 165%" to 1.65f).forEach { (lbl, scale) ->
                            val selected = abs(state.settings.hudScale - scale) < 0.05f
                            OutlinedButton(
                                onClick = { engine.updateSettings { it.copy(hudScale = scale) } },
                                border = BorderStroke(1.dp, if (selected) XColors.Orange else XColors.BorderDark),
                                colors = ButtonDefaults.outlinedButtonColors(
                                    containerColor = if (selected) XColors.OrangeTint else Color.Transparent
                                )
                            ) {
                                Text(lbl, color = if (selected) XColors.OrangeBright else XColors.TextPrimary, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                            }
                        }
                    }
                }
            }

            TacticalGlassSurface(cornerRadius = 11.dp, accentColor = XColors.OrangeBright, showCornerTicks = true) {
                Column(modifier = Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    TacticalSectionHeader("GAMEPLAY MODE & RISK SIMULATION", XColors.OrangeBright)
                    Text("Select pilot risk profile & economic scale. Mode persists with pilot save & cloud sync.", color = XColors.TextMuted, fontSize = 10.sp)
                    listOf(
                        GameplayMode.EASY to ("Easy — AFK-Friendly" to "1.5x Income | Zero Ship Loss | Emergency Citadel Retreat"),
                        GameplayMode.NORMAL to ("Normal — Standard Risk" to "1.0x Baseline Economy | Standard World Hazards & Risk"),
                        GameplayMode.HARD to ("Hard — Constrained Economy" to "0.6x Income | 1.5x Replacement & Insurance Cost"),
                        GameplayMode.SURVIVOR to ("Survivor — Severe Simulation" to "0.35x Income | 2.0x Replacement & Insurance Cost")
                    ).forEach { (mode, pair) ->
                        val (title, desc) = pair
                        val selected = state.gameplayMode == mode
                        val modeColor = when (mode) {
                            GameplayMode.EASY -> Color(0xFF38BDF8)
                            GameplayMode.NORMAL -> Color(0xFF22C55E)
                            GameplayMode.HARD -> Color(0xFFF59E0B)
                            GameplayMode.SURVIVOR -> Color(0xFFEF4444)
                        }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .background(if (selected) modeColor.copy(alpha = 0.15f) else XColors.RaisedDark, RoundedCornerShape(8.dp))
                                .border(1.dp, if (selected) modeColor else XColors.BorderDark, RoundedCornerShape(8.dp))
                                .clickable { engine.setGameplayMode(mode) }
                                .padding(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(title, color = if (selected) modeColor else XColors.TextPrimary, fontSize = 11.5.sp, fontWeight = FontWeight.ExtraBold)
                                Text(desc, color = XColors.TextMuted, fontSize = 9.5.sp)
                            }
                            if (selected) {
                                Text("ACTIVE", color = modeColor, fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold)
                            }
                        }
                    }
                }
            }

            TacticalGlassSurface(cornerRadius = 11.dp) {
                Column(modifier = Modifier.fillMaxWidth().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    TacticalSectionHeader("BATTERY & GRAPHICS", XColors.Orange)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                        Text("FPS Cap:", color = XColors.TextMuted, fontSize = 11.sp)
                        listOf(30 to "30 FPS (Eco)", 45 to "45 FPS (Balanced)", 60 to "60 FPS (Smooth)").forEach { (fps, lbl) ->
                            val selected = state.settings.targetFps == fps
                            FilterChip(
                                selected = selected,
                                onClick = { engine.updateSettings { it.copy(targetFps = fps) } },
                                label = { Text(lbl, fontSize = 10.sp, fontWeight = FontWeight.Bold) },
                                colors = FilterChipDefaults.filterChipColors(
                                    selectedContainerColor = XColors.OrangeTint,
                                    selectedLabelColor = XColors.OrangeBright,
                                    containerColor = XColors.RaisedDark,
                                    labelColor = XColors.TextMuted
                                ),
                                border = FilterChipDefaults.filterChipBorder(
                                    enabled = true,
                                    selected = selected,
                                    borderColor = XColors.BorderDark,
                                    selectedBorderColor = XColors.Orange
                                )
                            )
                        }
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("Battery Saver (throttles 3D rendering in menus/docked)", color = XColors.TextPrimary, fontSize = 11.sp)
                        Switch(
                            checked = state.settings.batterySaver,
                            onCheckedChange = { checked -> engine.updateSettings { it.copy(batterySaver = checked) } },
                            colors = switchColors
                        )
                    }
                    HorizontalDivider(color = XColors.BorderDark)
                    Text(
                        "POST-PROCESSING PIPELINE (ACES + 9 FX)",
                        color = XColors.OrangeBright,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(6.dp)
                    ) {
                        val presets = listOf("OFF", "LOW", "MED", "HIGH", "ULTRA")
                        presets.forEachIndexed { idx, label ->
                            val selected = state.settings.postProcessQuality == idx
                            Button(
                                onClick = { engine.updateSettings { it.withPostProcessPreset(idx) } },
                                colors = ButtonDefaults.buttonColors(
                                    containerColor = if (selected) XColors.Orange else XColors.RaisedDark,
                                    contentColor = if (selected) XColors.BgDark else XColors.TextPrimary
                                ),
                                contentPadding = PaddingValues(horizontal = 6.dp, vertical = 4.dp),
                                shape = RoundedCornerShape(6.dp),
                                modifier = Modifier.weight(1f).height(30.dp)
                            ) {
                                Text(label, fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold)
                            }
                        }
                    }

                    @Composable
                    fun PostFxControl(
                        label: String,
                        enabled: Boolean,
                        intensity: Float,
                        valueRange: ClosedFloatingPointRange<Float> = 0f..1f,
                        onToggle: (Boolean) -> Unit,
                        onValueChange: (Float) -> Unit
                    ) {
                        Column(modifier = Modifier.fillMaxWidth()) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween
                            ) {
                                Text(
                                    "$label (${(intensity * 100).toInt()}%)",
                                    color = if (enabled && state.settings.postProcessQuality > 0) XColors.TextPrimary else XColors.TextMuted,
                                    fontSize = 10.5.sp
                                )
                                Switch(
                                    checked = enabled,
                                    onCheckedChange = onToggle,
                                    colors = switchColors
                                )
                            }
                            if (enabled && state.settings.postProcessQuality > 0) {
                                Slider(
                                    value = intensity.coerceIn(valueRange.start, valueRange.endInclusive),
                                    onValueChange = onValueChange,
                                    valueRange = valueRange,
                                    colors = SliderDefaults.colors(
                                        thumbColor = XColors.Orange,
                                        activeTrackColor = XColors.Orange,
                                        inactiveTrackColor = XColors.RaisedDark
                                    )
                                )
                            }
                        }
                    }

                    PostFxControl(
                        label = "Bloom",
                        enabled = state.settings.bloomEnabled,
                        intensity = state.settings.bloomIntensity,
                        valueRange = 0f..1.8f,
                        onToggle = { v -> engine.updateSettings { it.copy(bloomEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(bloomIntensity = v) } }
                    )
                    PostFxControl(
                        label = "Chromatic Aberration",
                        enabled = state.settings.chromaticAberrationEnabled,
                        intensity = state.settings.chromaticAberrationIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(chromaticAberrationEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(chromaticAberrationIntensity = v) } }
                    )
                    PostFxControl(
                        label = "Vignette",
                        enabled = state.settings.vignetteEnabled,
                        intensity = state.settings.vignetteIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(vignetteEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(vignetteIntensity = v) } }
                    )
                    PostFxControl(
                        label = "Film Grain",
                        enabled = state.settings.filmGrainEnabled,
                        intensity = state.settings.filmGrainIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(filmGrainEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(filmGrainIntensity = v) } }
                    )
                    PostFxControl(
                        label = "Color Grading",
                        enabled = state.settings.colorGradingEnabled,
                        intensity = state.settings.colorGradingIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(colorGradingEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(colorGradingIntensity = v) } }
                    )
                    if (state.settings.colorGradingEnabled && state.settings.postProcessQuality > 0) {
                        val palettes = listOf("Voidforge", "Cold", "Amber", "Synth", "Neutral")
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(4.dp)
                        ) {
                            palettes.forEachIndexed { pIdx, pLabel ->
                                val sel = state.settings.colorGradingPreset == pIdx
                                Button(
                                    onClick = { engine.updateSettings { it.copy(colorGradingPreset = pIdx) } },
                                    colors = ButtonDefaults.buttonColors(
                                        containerColor = if (sel) XColors.Cyan else XColors.RaisedDark,
                                        contentColor = if (sel) XColors.BgDark else XColors.TextPrimary
                                    ),
                                    contentPadding = PaddingValues(horizontal = 4.dp, vertical = 2.dp),
                                    shape = RoundedCornerShape(6.dp),
                                    modifier = Modifier.weight(1f).height(26.dp)
                                ) {
                                    Text(pLabel, fontSize = 8.5.sp, fontWeight = FontWeight.Bold)
                                }
                            }
                        }
                    }
                    PostFxControl(
                        label = "SSAO (Contact Shadows)",
                        enabled = state.settings.ssaoEnabled,
                        intensity = state.settings.ssaoIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(ssaoEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(ssaoIntensity = v) } }
                    )
                    PostFxControl(
                        label = "Lens Flare",
                        enabled = state.settings.lensFlareEnabled,
                        intensity = state.settings.lensFlareIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(lensFlareEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(lensFlareIntensity = v) } }
                    )
                    PostFxControl(
                        label = "Depth of Field",
                        enabled = state.settings.depthOfFieldEnabled,
                        intensity = state.settings.depthOfFieldIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(depthOfFieldEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(depthOfFieldIntensity = v) } }
                    )
                    PostFxControl(
                        label = "God Rays",
                        enabled = state.settings.godRaysEnabled,
                        intensity = state.settings.godRaysIntensity,
                        onToggle = { v -> engine.updateSettings { it.copy(godRaysEnabled = v) } },
                        onValueChange = { v -> engine.updateSettings { it.copy(godRaysIntensity = v) } }
                    )
                    HorizontalDivider(color = XColors.BorderDark)
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("Auto-Lock Next Asteroid when rock depletes", color = XColors.TextPrimary, fontSize = 11.sp)
                        Switch(
                            checked = state.settings.autoMineNext,
                            onCheckedChange = { checked -> engine.updateSettings { it.copy(autoMineNext = checked) } },
                            colors = switchColors
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("Ambient Space Music (Shuffled)", color = XColors.TextPrimary, fontSize = 11.sp)
                        Switch(
                            checked = state.settings.ambientMusicEnabled,
                            onCheckedChange = { checked -> engine.updateSettings { it.copy(ambientMusicEnabled = checked) } },
                            colors = switchColors
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("Music Volume (${(state.settings.ambientMusicVolume * 100f).toInt()}%)", color = XColors.TextPrimary, fontSize = 11.sp)
                        Slider(
                            value = state.settings.ambientMusicVolume,
                            onValueChange = { v -> engine.updateSettings { it.copy(ambientMusicVolume = v) } },
                            valueRange = 0f..1f,
                            modifier = Modifier.width(160.dp),
                            colors = SliderDefaults.colors(
                                thumbColor = XColors.Orange,
                                activeTrackColor = XColors.Orange,
                                inactiveTrackColor = XColors.RaisedDark
                            )
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("Distant Vacuum Ship & Weapon SFX", color = XColors.TextPrimary, fontSize = 11.sp)
                        Switch(
                            checked = state.settings.sfxEnabled,
                            onCheckedChange = { checked -> engine.updateSettings { it.copy(sfxEnabled = checked) } },
                            colors = switchColors
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("SFX Volume (${(state.settings.sfxVolume * 100f).toInt()}%)", color = XColors.TextPrimary, fontSize = 11.sp)
                        Slider(
                            value = state.settings.sfxVolume,
                            onValueChange = { v -> engine.updateSettings { it.copy(sfxVolume = v) } },
                            valueRange = 0f..1f,
                            modifier = Modifier.width(160.dp),
                            colors = SliderDefaults.colors(
                                thumbColor = XColors.Orange,
                                activeTrackColor = XColors.Orange,
                                inactiveTrackColor = XColors.RaisedDark
                            )
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("Local Chat Notification Sound", color = XColors.TextPrimary, fontSize = 11.sp)
                        Switch(
                            checked = state.settings.chatSoundEnabled,
                            onCheckedChange = { checked -> engine.updateSettings { it.copy(chatSoundEnabled = checked) } },
                            colors = switchColors
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun InventoryRow(name: String, sub: String, value: String, color: Color) {
    TacticalGlassSurface(cornerRadius = 9.dp) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 7.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Box(modifier = Modifier.width(3.dp).height(22.dp).clip(RoundedCornerShape(2.dp)).background(color))
                Box(modifier = Modifier.size(8.dp).clip(CircleShape).background(color))
                Column {
                    Text(name, color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                    Text(sub, color = XColors.TextMuted, fontSize = 10.sp, style = TnumStyle)
                }
            }
            Text(value, color = XColors.Gold, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
        }
    }
}

@Composable
private fun StatCard(label: String, value: String, color: Color, modifier: Modifier) {
    TacticalGlassSurface(cornerRadius = 10.dp, accentColor = color, topGlowAlpha = 0.5f, modifier = modifier) {
        Column(modifier = Modifier.padding(11.dp)) {
            Text(label, color = XColors.TextSubtle, fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.6.sp)
            Spacer(Modifier.height(4.dp))
            Text(value, color = color, fontSize = 14.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
        }
    }
}

@Composable
private fun WealthBarRow(label: String, amount: Long, total: Long, color: Color) {
    val frac = (amount.toDouble() / total.toDouble()).toFloat().coerceIn(0f, 1f)
    TacticalStatBar(label = label, frac = frac, color = color, valueText = formatCr(amount))
}

@Composable
private fun HangarSellRow(
    name: String,
    sub: String,
    value: String,
    color: Color,
    qty: Int,
    onSellOne: () -> Unit,
    onSellHalf: () -> Unit,
    onSellAll: () -> Unit
) {
    TacticalGlassSurface(cornerRadius = 9.dp) {
        Column(modifier = Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 7.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Box(modifier = Modifier.width(3.dp).height(22.dp).clip(RoundedCornerShape(2.dp)).background(color))
                    Box(modifier = Modifier.size(8.dp).clip(CircleShape).background(color))
                    Column {
                        Text(name, color = XColors.TextPrimary, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                        Text(sub, color = XColors.TextMuted, fontSize = 10.sp, style = TnumStyle)
                    }
                }
                Text(value, color = XColors.Gold, fontSize = 12.sp, fontWeight = FontWeight.ExtraBold, style = TnumStyle)
            }
            Spacer(Modifier.height(4.dp))
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.End,
                verticalAlignment = Alignment.CenterVertically
            ) {
                if (qty > 1) {
                    OutlinedButton(
                        onClick = onSellOne,
                        modifier = Modifier.height(26.dp),
                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                        colors = ButtonDefaults.outlinedButtonColors(contentColor = XColors.OrangeBright),
                        border = BorderStroke(1.dp, XColors.BorderDark),
                        shape = RoundedCornerShape(4.dp)
                    ) {
                        Text("SELL 1", fontSize = 9.sp, fontWeight = FontWeight.Bold)
                    }
                    Spacer(Modifier.width(4.dp))
                    OutlinedButton(
                        onClick = onSellHalf,
                        modifier = Modifier.height(26.dp),
                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                        colors = ButtonDefaults.outlinedButtonColors(contentColor = XColors.OrangeBright),
                        border = BorderStroke(1.dp, XColors.BorderDark),
                        shape = RoundedCornerShape(4.dp)
                    ) {
                        Text("SELL 50%", fontSize = 9.sp, fontWeight = FontWeight.Bold)
                    }
                    Spacer(Modifier.width(4.dp))
                }
                Button(
                    onClick = onSellAll,
                    modifier = Modifier.height(26.dp),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                    shape = RoundedCornerShape(4.dp)
                ) {
                    Text("SELL ALL", fontSize = 9.sp, fontWeight = FontWeight.ExtraBold)
                }
            }
        }
    }
}

@Composable
fun AlienWarningDialog(engine: GameEngine) {
    androidx.compose.ui.window.Dialog(onDismissRequest = { engine.cancelEnterAlienSpace() }) {
        TacticalGlassSurface(cornerRadius = 14.dp, accentColor = XColors.Red) {
            Column(
                modifier = Modifier
                    .fillMaxWidth(0.95f)
                    .padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                Text(
                    "WARNING — UNSTABLE XENORIFT (ALIEN SPACE)",
                    color = XColors.Red,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.ExtraBold
                )
                Text(
                    "EXTREME LETHALITY WARNING — DO NOT GO AFK!",
                    color = XColors.OrangeBright,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.Bold
                )
                Text(
                    "Inside Alien Space, rich Xenocrystals and XenoCores (540K+ Cr each) await — but escalating waves of Alien Leviathans will relentlessly hunt your ship and standard warp is LOCKED.",
                    color = XColors.TextPrimary,
                    fontSize = 11.sp
                )
                Text(
                    "If you go AFK or fail to reach the Xenorift Extraction Conduit, YOUR SHIP WILL BE DESTROYED and all cargo lost!",
                    color = XColors.Red,
                    fontSize = 10.5.sp,
                    fontWeight = FontWeight.SemiBold
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Button(
                        onClick = { engine.confirmEnterAlienSpace() },
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Red, contentColor = Color.White),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("BREACH XENORIFT NOW", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                    }
                    Spacer(Modifier.width(8.dp))
                    OutlinedButton(
                        onClick = { engine.cancelEnterAlienSpace() },
                        colors = ButtonDefaults.outlinedButtonColors(contentColor = XColors.TextMuted),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("CANCEL", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }
        }
    }
}

@Composable
fun FriendlyFireWarningDialog(state: GameState, engine: GameEngine) {
    val targetName = state.pendingFriendlyFireTargetName?.takeIf { it.isNotBlank() } ?: "this friendly vessel"
    androidx.compose.ui.window.Dialog(onDismissRequest = { engine.cancelFriendlyFireWarning() }) {
        TacticalGlassSurface(cornerRadius = 14.dp, accentColor = XColors.Red) {
            Column(
                modifier = Modifier
                    .fillMaxWidth(0.95f)
                    .padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Text(
                    "WARNING — FRIENDLY FIRE ENGAGEMENT",
                    color = XColors.Red,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.ExtraBold
                )
                Text(
                    "ARE YOU SURE YOU WANT TO FIRE ON ${targetName.uppercase()}?",
                    color = XColors.OrangeBright,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.Bold
                )
                Text(
                    "Engaging friendly NPCs is a criminal act with severe consequences:",
                    color = XColors.TextPrimary,
                    fontSize = 11.sp
                )
                Text(
                    "• Regional Standing drops (-1 on attack, -2 on kill) in the current region.\n" +
                        "• AEGIS Police (Interceptors, Battlecruisers & Dreadnoughts) will warp in and engage you in High-Sec and Low-Sec (Security >= 0.1).\n" +
                        "• Nearby friendly vessels and defense allies may retaliate or flee.",
                    color = XColors.Red,
                    fontSize = 10.5.sp,
                    fontWeight = FontWeight.SemiBold
                )
                Text(
                    "This is a one-time warning. Once confirmed, you can freely engage targeted friendlies.",
                    color = XColors.TextMuted,
                    fontSize = 10.sp
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Button(
                        onClick = { engine.confirmFriendlyFireWarning() },
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Red, contentColor = Color.White),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("YES, FIRE ON FRIENDLY", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                    }
                    Spacer(Modifier.width(8.dp))
                    OutlinedButton(
                        onClick = { engine.cancelFriendlyFireWarning() },
                        colors = ButtonDefaults.outlinedButtonColors(contentColor = XColors.TextMuted),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("CANCEL", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }
        }
    }
}

@Composable
private fun VictoryOverlay(state: GameState, engine: GameEngine) {
    var showResetConfirm by remember { mutableStateOf(false) }

    Column(modifier = Modifier.fillMaxSize()) {
        OverlayHeader(
            title = "VICTORY — YOU OWN VOIDFORGE!",
            subtitle = "Apex Throne Conquered • Sovereign Victory",
            credits = state.credits,
            icon = Icons.Rounded.Star,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
            horizontalAlignment = Alignment.CenterHorizontally
        ) {
            TacticalGlassSurface(
                cornerRadius = 14.dp,
                accentColor = XColors.Gold,
                topGlowAlpha = 0.8f,
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(
                    modifier = Modifier.padding(20.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(12.dp)
                ) {
                    Icon(
                        imageVector = Icons.Rounded.Star,
                        contentDescription = "Victory",
                        tint = XColors.Gold,
                        modifier = Modifier.size(64.dp)
                    )
                    Text(
                        "★ BADGE: SOVEREIGN CONQUEROR ★",
                        color = XColors.Gold,
                        fontSize = 18.sp,
                        fontWeight = FontWeight.Black,
                        letterSpacing = 1.5.sp
                    )
                    Text(
                        "THANK YOU FOR PLAYING VOIDFORGE!",
                        color = XColors.Green,
                        fontSize = 14.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                    Text(
                        "Commander, thank you for journeying from Helios Prime all the way to conquering Apex Throne! You defeated the Voidforge Sovereign Dreadnought and claimed complete control of the galaxy. Your Sovereign Conqueror Badge is now permanently unlocked.",
                        color = XColors.TextPrimary,
                        fontSize = 13.sp,
                        textAlign = androidx.compose.ui.text.style.TextAlign.Center,
                        lineHeight = 19.sp
                    )
                }
            }

            TacticalGlassSurface(
                cornerRadius = 12.dp,
                accentColor = XColors.Cyan,
                modifier = Modifier.fillMaxWidth()
            ) {
                val maxedSkills = state.skillLevels.values.count { it >= 5 }
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    TacticalSectionHeader(title = "COMMANDER'S HALL OF FAME", accent = XColors.Cyan)
                    Text("★ +500,000,000 CR Sovereign Victory Bonus & Conqueror Badge", color = XColors.Gold, fontSize = 12.5.sp, fontWeight = FontWeight.Bold)
                    Text("• Systems Conquered: ${state.conqueredSystems.size} / ${GalaxyMap.systems.size}", color = XColors.OrangeBright, fontSize = 12.sp)
                    Text("• Liquid Credits: ${formatCr(state.credits)}", color = XColors.TextPrimary, fontSize = 12.sp)
                    Text("• Hostiles Destroyed: ${state.wealth.totalRatsDestroyed} (${formatCr(state.wealth.lifetimeRattingCr)})", color = XColors.TextPrimary, fontSize = 12.sp)
                    Text("• Ore Mined: ${state.wealth.totalOreMinedM3.toLong()} m³ (${formatCr(state.wealth.lifetimeMiningCr)})", color = XColors.TextPrimary, fontSize = 12.sp)
                    Text("• Fleet: ${state.ownedShipIds.size} ships  •  Moon Extractors: ${state.moonExtractors.size}  •  Maxed Skills: $maxedSkills", color = XColors.TextMuted, fontSize = 11.5.sp)
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                Button(
                    onClick = { engine.setOverlay(ActiveOverlay.NONE) },
                    modifier = Modifier.weight(1f).height(48.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange)
                ) {
                    Text("CONTINUE OWNING", color = Color.Black, fontWeight = FontWeight.Bold, fontSize = 13.sp)
                }

                OutlinedButton(
                    onClick = { showResetConfirm = true },
                    modifier = Modifier.weight(1f).height(48.dp),
                    border = BorderStroke(1.dp, XColors.Red)
                ) {
                    Text("START NEW GAME", color = XColors.Red, fontWeight = FontWeight.Bold, fontSize = 13.sp)
                }
            }

            if (showResetConfirm) {
                TacticalGlassSurface(
                    cornerRadius = 12.dp,
                    accentColor = XColors.Red,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                        horizontalAlignment = Alignment.CenterHorizontally
                    ) {
                        Text(
                            "START NEW GAME CONFIRMATION",
                            color = XColors.Red,
                            fontSize = 14.sp,
                            fontWeight = FontWeight.Bold
                        )
                        Text(
                            "This will reset your current pilot save file and start a fresh game from Helios Prime. Are you sure?",
                            color = XColors.TextPrimary,
                            fontSize = 12.sp,
                            textAlign = androidx.compose.ui.text.style.TextAlign.Center
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            Button(
                                onClick = {
                                    showResetConfirm = false
                                    engine.startNewGame()
                                },
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Red)
                            ) {
                                Text("CONFIRM RESET", color = Color.White, fontWeight = FontWeight.Bold)
                            }
                            OutlinedButton(onClick = { showResetConfirm = false }) {
                                Text("CANCEL", color = XColors.TextPrimary)
                            }
                        }
                    }
                }
            }
        }
    }
}


private enum class LayoutPickSource { NONE, FITTED, VAULT, STORE }

@Composable
private fun ShipLayoutTab(state: GameState, engine: GameEngine) {
    val ship = state.activeShip
    var rightTab by remember { mutableIntStateOf(0) } // 0 = Store, 1 = Vault
    var slotFilter by remember { mutableIntStateOf(0) } // 0 = All, 1 = High, 2 = Mid, 3 = Low
    var showAll by remember { mutableStateOf(false) }

    var pickSource by remember { mutableStateOf(LayoutPickSource.NONE) }
    var pickModId by remember { mutableStateOf<String?>(null) }
    var pickSlotIndex by remember { mutableIntStateOf(-1) }
    var pickSlotType by remember { mutableStateOf(ModuleSlotType.HIGH) }

    fun clearPick() {
        pickSource = LayoutPickSource.NONE
        pickModId = null
        pickSlotIndex = -1
    }

    fun slotAccent(slot: ModuleSlotType): Color = when (slot) {
        ModuleSlotType.HIGH -> XColors.Orange
        ModuleSlotType.MID -> XColors.Cyan
        ModuleSlotType.LOW -> XColors.Purple
    }

    Row(
        modifier = Modifier.fillMaxSize().padding(10.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        // ── LEFT PANE: INTERACTIVE SHIP SCHEMATIC & HARDPOINT DECK ──
        TacticalGlassSurface(
            modifier = Modifier.weight(1.2f).fillMaxHeight(),
            cornerRadius = 11.dp,
            accentColor = XColors.Cyan,
            showCornerTicks = true
        ) {
            Box(modifier = Modifier.fillMaxSize()) {
                // Blueprint grid + radar rings background
                Canvas(modifier = Modifier.fillMaxSize()) {
                    val step = 28.dp.toPx()
                    val gridCol = Color(0x1C38BDF8)
                    var gx = step
                    while (gx < size.width) {
                        drawLine(gridCol, Offset(gx, 0f), Offset(gx, size.height), strokeWidth = 1f)
                        gx += step
                    }
                    var gy = step
                    while (gy < size.height) {
                        drawLine(gridCol, Offset(0f, gy), Offset(size.width, gy), strokeWidth = 1f)
                        gy += step
                    }
                    val c = Offset(size.width * 0.5f, size.height * 0.45f)
                    val r = minOf(size.width, size.height) * 0.28f
                    drawCircle(Color(0x2238BDF8), radius = r * 1.15f, center = c, style = Stroke(1.4f))
                    drawCircle(Color(0x2AF38020), radius = r * 0.78f, center = c, style = Stroke(1.6f))
                }

                Column(
                    modifier = Modifier.fillMaxSize().padding(10.dp).verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    TacticalSectionHeader(
                        title = "SHIP SCHEMATIC // ${ship.name.uppercase()}",
                        accent = XColors.OrangeBright,
                        trailing = if (pickSource != LayoutPickSource.NONE) "TAP SLOT TO PLACE" else "WARP STAB +${state.playerWarpStability()}"
                    )

                    listOf(
                        Triple(ModuleSlotType.HIGH, "HIGH SLOTS", ship.highSlots),
                        Triple(ModuleSlotType.MID, "MID SLOTS", ship.midSlots),
                        Triple(ModuleSlotType.LOW, "LOW SLOTS", ship.lowSlots)
                    ).forEach { (slotType, label, maxSlots) ->
                        val fitted = state.modules.filter { GameCatalog.moduleById[it.moduleId]?.slot == slotType }
                        val accent = slotAccent(slotType)
                        val isCompatible = pickSource != LayoutPickSource.NONE && pickSlotType == slotType

                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(
                                "$label [${fitted.size}/$maxSlots]",
                                color = accent,
                                fontSize = 9.5.sp,
                                fontWeight = FontWeight.ExtraBold,
                                letterSpacing = 0.6.sp
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                                horizontalArrangement = Arrangement.spacedBy(7.dp)
                            ) {
                                for (i in 0 until maxSlots) {
                                    val fm = fitted.getOrNull(i)
                                    val def = fm?.let { GameCatalog.moduleById[it.moduleId] }
                                    val isSelected = pickSource == LayoutPickSource.FITTED && fm != null && fm.slotIndex == pickSlotIndex
                                    val borderColor = when {
                                        isSelected -> XColors.OrangeBright
                                        isCompatible -> XColors.Green
                                        def != null -> accent.copy(alpha = 0.75f)
                                        else -> XColors.BorderDark
                                    }
                                    Box(
                                        modifier = Modifier
                                            .size(62.dp)
                                            .clip(RoundedCornerShape(8.dp))
                                            .background(
                                                when {
                                                    isSelected -> XColors.OrangeTint
                                                    isCompatible -> XColors.Green.copy(alpha = 0.14f)
                                                    def != null -> Color(0xCC121724)
                                                    else -> Color(0x660B0E17)
                                                }
                                            )
                                            .border(if (isSelected || isCompatible) 1.8.dp else 1.dp, borderColor, RoundedCornerShape(8.dp))
                                            .clickable {
                                                if (isCompatible) {
                                                    when (pickSource) {
                                                        LayoutPickSource.FITTED -> {
                                                            if (fm != null && fm.slotIndex != pickSlotIndex) {
                                                                engine.reorderModule(pickSlotIndex, fm.slotIndex)
                                                            }
                                                            clearPick()
                                                        }
                                                        LayoutPickSource.VAULT -> {
                                                            pickModId?.let { engine.fitModuleFromVault(it, fm?.slotIndex ?: -1) }
                                                            clearPick()
                                                        }
                                                        LayoutPickSource.STORE -> {
                                                            pickModId?.let { engine.buyAndFitModule(it, fm?.slotIndex ?: -1) }
                                                            clearPick()
                                                        }
                                                        LayoutPickSource.NONE -> Unit
                                                    }
                                                } else if (fm != null && def != null) {
                                                    if (isSelected) clearPick()
                                                    else {
                                                        pickSource = LayoutPickSource.FITTED
                                                        pickModId = def.id
                                                        pickSlotIndex = fm.slotIndex
                                                        pickSlotType = def.slot
                                                    }
                                                }
                                            },
                                        contentAlignment = Alignment.Center
                                    ) {
                                        if (def != null && fm != null) {
                                            Column(
                                                horizontalAlignment = Alignment.CenterHorizontally,
                                                verticalArrangement = Arrangement.Center
                                            ) {
                                                ModuleVectorIcon(
                                                    category = def.category,
                                                    tint = accent,
                                                    modifier = Modifier.size(26.dp)
                                                )
                                                Spacer(Modifier.height(2.dp))
                                                Text(
                                                    def.shortName,
                                                    color = XColors.TextPrimary,
                                                    fontSize = 8.5.sp,
                                                    fontWeight = FontWeight.ExtraBold,
                                                    maxLines = 1
                                                )
                                            }
                                            // Quick unfit badge
                                            Box(
                                                modifier = Modifier
                                                    .align(Alignment.TopEnd)
                                                    .padding(2.dp)
                                                    .size(15.dp)
                                                    .clip(CircleShape)
                                                    .background(Color(0xCCDC2626))
                                                    .clickable {
                                                        engine.unfitModule(fm.slotIndex)
                                                        if (isSelected) clearPick()
                                                    },
                                                contentAlignment = Alignment.Center
                                            ) {
                                                Text("×", color = Color.White, fontSize = 9.sp, fontWeight = FontWeight.ExtraBold)
                                            }
                                        } else {
                                            Text(
                                                if (isCompatible) "ATTACH" else "EMPTY",
                                                color = if (isCompatible) XColors.Green else XColors.TextSubtle,
                                                fontSize = 8.sp,
                                                fontWeight = FontWeight.Bold
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }

                    // Telemetry footer
                    val ehp = (state.maxShield + state.maxArmor + state.maxHull).toInt()
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .background(Color(0xAA0C101A), RoundedCornerShape(7.dp))
                            .border(1.dp, XColors.BorderDark, RoundedCornerShape(7.dp))
                            .padding(horizontal = 8.dp, vertical = 6.dp),
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("EHP $ehp", color = XColors.Cyan, fontSize = 9.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                        Text("CAP ${state.maxCapacitor.toInt()}", color = XColors.OrangeBright, fontSize = 9.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                        Text("HOLD ${ship.oreHoldM3.toInt()}m³", color = XColors.Green, fontSize = 9.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                        Text("WARP ${ship.warpSpeedAu} AU/s", color = XColors.Purple, fontSize = 9.sp, fontWeight = FontWeight.Bold, style = TnumStyle)
                    }
                }
            }
        }

        // ── RIGHT PANE: MODULE STORE & MODULE VAULT DOCK ──
        TacticalGlassSurface(
            modifier = Modifier.weight(1.0f).fillMaxHeight(),
            cornerRadius = 11.dp,
            accentColor = if (rightTab == 0) XColors.Orange else XColors.Cyan
        ) {
            Column(
                modifier = Modifier.fillMaxSize().padding(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                TacticalSegmentedTabBar(
                    tabs = listOf("STORE", "VAULT (${state.ownedModuleIds.size})"),
                    selectedIndex = rightTab,
                    onSelect = { rightTab = it }
                )

                Row(horizontalArrangement = Arrangement.spacedBy(4.dp), modifier = Modifier.fillMaxWidth()) {
                    listOf(0 to "ALL", 1 to "HIGH", 2 to "MID", 3 to "LOW").forEach { (idx, lbl) ->
                        val active = slotFilter == idx
                        Box(
                            modifier = Modifier
                                .weight(1f)
                                .clip(RoundedCornerShape(5.dp))
                                .background(if (active) XColors.OrangeTint else Color(0x660E121D))
                                .border(1.dp, if (active) XColors.Orange else XColors.BorderDark, RoundedCornerShape(5.dp))
                                .clickable { slotFilter = idx }
                                .padding(vertical = 4.dp),
                            contentAlignment = Alignment.Center
                        ) {
                            Text(lbl, color = if (active) XColors.OrangeBright else XColors.TextMuted, fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold)
                        }
                    }
                }

                if (rightTab == 1) {
                    val grouped = state.ownedModuleIds.groupingBy { it }.eachCount().entries.toList()
                        .mapNotNull { (id, qty) -> GameCatalog.moduleById[id]?.let { it to qty } }
                        .filter { (m, _) -> slotFilter == 0 || (slotFilter == 1 && m.slot == ModuleSlotType.HIGH) || (slotFilter == 2 && m.slot == ModuleSlotType.MID) || (slotFilter == 3 && m.slot == ModuleSlotType.LOW) }

                    LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        if (grouped.isEmpty()) {
                            item {
                                Text(
                                    "Vault is empty. Tap × on a fitted slot or buy spares (+ VAULT) from Store.",
                                    color = XColors.TextMuted,
                                    fontSize = 10.sp,
                                    modifier = Modifier.padding(8.dp)
                                )
                            }
                        }
                        items(grouped) { (mod, qty) ->
                            val accent = slotAccent(mod.slot)
                            val selected = pickSource == LayoutPickSource.VAULT && pickModId == mod.id
                            val sellCr = maxOf(1_000L, (mod.price * 0.70).toLong())
                            TacticalGlassSurface(
                                cornerRadius = 8.dp,
                                accentColor = if (selected) XColors.Green else accent.copy(alpha = 0.45f)
                            ) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clickable {
                                            if (selected) clearPick()
                                            else {
                                                pickSource = LayoutPickSource.VAULT
                                                pickModId = mod.id
                                                pickSlotIndex = -1
                                                pickSlotType = mod.slot
                                            }
                                        }
                                        .padding(7.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(7.dp)
                                ) {
                                    ModuleVectorIcon(mod.category, accent, Modifier.size(24.dp))
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text("${mod.name} x$qty", color = XColors.TextPrimary, fontSize = 10.5.sp, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                        Text(if (selected) "TAP A ${mod.slot.name} SLOT TO ATTACH" else mod.slot.name, color = if (selected) XColors.Green else accent, fontSize = 8.5.sp, fontWeight = FontWeight.Bold)
                                    }
                                    Column(verticalArrangement = Arrangement.spacedBy(3.dp), horizontalAlignment = Alignment.End) {
                                        Button(
                                            onClick = { engine.fitModuleFromVault(mod.id); clearPick() },
                                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 0.dp),
                                            modifier = Modifier.height(22.dp),
                                            shape = RoundedCornerShape(5.dp)
                                        ) {
                                            Text("FIT", fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold)
                                        }
                                        OutlinedButton(
                                            onClick = { engine.sellVaultModule(mod.id); clearPick() },
                                            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 0.dp),
                                            modifier = Modifier.height(20.dp),
                                            shape = RoundedCornerShape(5.dp)
                                        ) {
                                            Text("SELL ${formatCr(sellCr)}", color = XColors.Red, fontSize = 7.5.sp, fontWeight = FontWeight.Bold)
                                        }
                                    }
                                }
                            }
                        }
                    }
                } else {
                    val isMiningShip = ship.shipClass == ShipClass.MINING_FRIGATE || ship.shipClass == ShipClass.MINING_BARGE || ship.shipClass == ShipClass.EXHUMER
                    val isCombatShip = ship.shipClass in listOf(ShipClass.FRIGATE, ShipClass.DESTROYER, ShipClass.CRUISER, ShipClass.BATTLECRUISER, ShipClass.BATTLESHIP, ShipClass.DREADNOUGHT)
                    val filtered = GameCatalog.modules.filter { mod ->
                        val slotOk = slotFilter == 0 || (slotFilter == 1 && mod.slot == ModuleSlotType.HIGH) || (slotFilter == 2 && mod.slot == ModuleSlotType.MID) || (slotFilter == 3 && mod.slot == ModuleSlotType.LOW)
                        val roleOk = showAll || !(isMiningShip && mod.category in listOf(ModuleCategory.TURRET, ModuleCategory.MISSILE, ModuleCategory.WARP_STABILIZER)) &&
                            !(isCombatShip && mod.category in listOf(ModuleCategory.MINING_LASER, ModuleCategory.STRIP_MINER, ModuleCategory.MINING_UPGRADE))
                        slotOk && roleOk
                    }

                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(checked = showAll, onCheckedChange = { showAll = it }, modifier = Modifier.size(20.dp))
                        Spacer(Modifier.width(6.dp))
                        Text("Show All Modules", color = XColors.TextMuted, fontSize = 9.sp)
                    }

                    LazyColumn(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(filtered) { mod ->
                            val accent = slotAccent(mod.slot)
                            val selected = pickSource == LayoutPickSource.STORE && pickModId == mod.id
                            TacticalGlassSurface(
                                cornerRadius = 8.dp,
                                accentColor = if (selected) XColors.Green else accent.copy(alpha = 0.45f)
                            ) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clickable {
                                            if (selected) clearPick()
                                            else {
                                                pickSource = LayoutPickSource.STORE
                                                pickModId = mod.id
                                                pickSlotIndex = -1
                                                pickSlotType = mod.slot
                                            }
                                        }
                                        .padding(7.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(7.dp)
                                ) {
                                    ModuleVectorIcon(mod.category, accent, Modifier.size(24.dp))
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(mod.name, color = XColors.TextPrimary, fontSize = 10.5.sp, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                        Text(
                                            if (selected) "TAP A ${mod.slot.name} SLOT TO BUY & ATTACH" else "${mod.slot.name} • ${formatCr(mod.price)}",
                                            color = if (selected) XColors.Green else XColors.TextMuted,
                                            fontSize = 8.5.sp,
                                            fontWeight = FontWeight.Bold,
                                            style = TnumStyle
                                        )
                                    }
                                    Column(verticalArrangement = Arrangement.spacedBy(3.dp), horizontalAlignment = Alignment.End) {
                                        Button(
                                            onClick = { engine.buyAndFitModule(mod.id); clearPick() },
                                            enabled = state.credits >= mod.price,
                                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                            contentPadding = PaddingValues(horizontal = 7.dp, vertical = 0.dp),
                                            modifier = Modifier.height(22.dp),
                                            shape = RoundedCornerShape(5.dp)
                                        ) {
                                            Text("FIT", fontSize = 8.5.sp, fontWeight = FontWeight.ExtraBold)
                                        }
                                        OutlinedButton(
                                            onClick = { engine.buyModuleToVault(mod.id) },
                                            enabled = state.credits >= mod.price,
                                            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 0.dp),
                                            modifier = Modifier.height(20.dp),
                                            shape = RoundedCornerShape(5.dp)
                                        ) {
                                            Text("+VAULT", color = XColors.Cyan, fontSize = 7.5.sp, fontWeight = FontWeight.Bold)
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}


@Composable
private fun ContractsOverlay(state: GameState, engine: GameEngine) {
    val streakMult = state.contractStreakMultiplier
    val streakPct = ((streakMult - 1.0) * 100.0).toInt()
    val ordered = state.contracts.sortedWith(
        compareByDescending<AgentContract> { it.accepted && it.completed }
            .thenByDescending { it.accepted }
            .thenByDescending { it.tier }
    )

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        OverlayHeader(
            title = "AGENT CONTRACTS",
            subtitle = "Rank: ${state.agentRankTitle}  •  Standing: ${"%.2f".format(state.agentStanding)}  •  Streak: ${state.contractStreak} (+$streakPct% Cr)",
            credits = state.credits,
            onClose = { engine.setOverlay(ActiveOverlay.NONE) }
        )

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                "Completed: ${state.completedContractsCount}  •  Higher standing & streaks unlock Tier II/III payouts, bonus minerals & skill boosts.",
                color = XColors.TextMuted,
                fontSize = 10.sp,
                modifier = Modifier.weight(1f)
            )
            Spacer(Modifier.width(8.dp))
            val openCount = state.contracts.count { !it.accepted }
            if (openCount > 0) {
                Button(
                    onClick = { engine.acceptAllContracts() },
                    colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = Color.White),
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                    modifier = Modifier.height(28.dp),
                    shape = RoundedCornerShape(6.dp)
                ) {
                    Text("ACCEPT ALL ($openCount)", fontSize = 9.5.sp, fontWeight = FontWeight.ExtraBold)
                }
                Spacer(Modifier.width(6.dp))
            }
            OutlinedButton(
                onClick = { engine.refreshContractBoard() },
                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                modifier = Modifier.height(28.dp),
                shape = RoundedCornerShape(6.dp)
            ) {
                Text("REFRESH BOARD", color = XColors.Cyan, fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
            }
        }

        LazyColumn(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            items(ordered, key = { it.id }) { c ->
                val accent = when {
                    c.completed -> XColors.Green
                    c.tier >= 3 -> XColors.OrangeBright
                    c.tier == 2 -> XColors.Purple
                    else -> XColors.Cyan
                }
                val tierTag = when {
                    c.tier >= 3 -> "TIER III ELITE"
                    c.tier == 2 -> "TIER II PRIORITY"
                    else -> "TIER I STANDARD"
                }
                val effectiveCr = (c.rewardCr * state.incomeMultiplier * streakMult).toLong()
                val bonusParts = buildList {
                    add(formatCr(effectiveCr))
                    if (c.bonusMineral != null && c.bonusMineralQty > 0) {
                        add("+${c.bonusMineralQty} ${c.bonusMineral.displayName}")
                    }
                    if (c.skillBoostSeconds > 0) {
                        add("-${c.skillBoostSeconds}s Skill")
                    }
                    add("+${"%.2f".format(c.standingGain)} Standing")
                }.joinToString("  •  ")

                Surface(
                    color = XColors.CardDark,
                    shape = RoundedCornerShape(10.dp),
                    border = BorderStroke(1.dp, accent.copy(alpha = 0.45f)),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Column(
                        modifier = Modifier.padding(10.dp),
                        verticalArrangement = Arrangement.spacedBy(5.dp)
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Text(
                                "[$tierTag]  ${c.title}",
                                color = accent,
                                fontWeight = FontWeight.Bold,
                                fontSize = 12.sp
                            )
                            Text(
                                c.type.name.replace('_', ' '),
                                color = XColors.TextSubtle,
                                fontSize = 9.5.sp
                            )
                        }
                        Text(c.description, color = XColors.TextPrimary, fontSize = 11.sp)
                        Text(bonusParts, color = XColors.OrangeBright, fontSize = 10.5.sp, fontWeight = FontWeight.SemiBold)

                        if (c.accepted) {
                            val pct = (c.currentAmount.toFloat() / maxOf(1, c.targetAmount).toFloat()).coerceIn(0f, 1f)
                            val progLabel = if (c.type == ContractType.MARKET_DELIVERY) {
                                "${c.currentAmount}k / ${c.targetAmount}k Cr"
                            } else {
                                "${c.currentAmount} / ${c.targetAmount}"
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp)
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    LinearProgressIndicator(
                                        progress = { pct },
                                        color = accent,
                                        trackColor = XColors.BgDark,
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .height(7.dp)
                                            .clip(RoundedCornerShape(4.dp))
                                    )
                                    Text(progLabel, color = XColors.TextMuted, fontSize = 9.5.sp)
                                }
                                if (c.completed) {
                                    Button(
                                        onClick = { engine.claimContractReward(c.id) },
                                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Green, contentColor = XColors.BgDark),
                                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp),
                                        modifier = Modifier.height(30.dp),
                                        shape = RoundedCornerShape(6.dp)
                                    ) {
                                        Text("CLAIM REWARD", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                                    }
                                } else {
                                    OutlinedButton(
                                        onClick = { engine.abandonContract(c.id) },
                                        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                                        modifier = Modifier.height(28.dp),
                                        shape = RoundedCornerShape(6.dp)
                                    ) {
                                        Text("ABANDON", color = XColors.Red, fontSize = 9.5.sp, fontWeight = FontWeight.Bold)
                                    }
                                }
                            }
                        } else {
                            Button(
                                onClick = { engine.acceptContract(c.id) },
                                colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp),
                                modifier = Modifier.height(30.dp),
                                shape = RoundedCornerShape(6.dp)
                            ) {
                                Text("ACCEPT CONTRACT", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun TrophiesOverlay(state: GameState, engine: GameEngine) {
    var gjUser by remember { mutableStateOf(state.settings.gameJoltUsername) }
    var gjToken by remember { mutableStateOf(state.settings.gameJoltToken) }
    var gjKey by remember { mutableStateOf(state.settings.gameJoltPrivateKey) }
    var showGjLogin by remember { mutableStateOf(false) }
    var activeTab by remember { mutableStateOf(0) } // 0 = Trophies, 1 = Scoreboards

    val unlockedCount = state.unlockedTrophyIds.size
    val totalCount = TrophyCatalog.all.size
    val frac = if (totalCount > 0) unlockedCount.toFloat() / totalCount.toFloat() else 0f

    Column(modifier = Modifier.fillMaxSize().padding(12.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Column {
                Text(
                    "VOIDFORGE  —  $unlockedCount / $totalCount TROPHIES",
                    color = XColors.Orange,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.ExtraBold
                )
                Text(
                    "Game Jolt (#${TrophyCatalog.GAMEJOLT_GAME_ID}): ${state.gameJoltStatusText}",
                    color = if (state.gameJoltConnected) XColors.Green else XColors.TextMuted,
                    fontSize = 10.sp
                )
            }
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                Button(
                    onClick = { activeTab = 0 },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = if (activeTab == 0) XColors.Orange else XColors.RaisedDark,
                        contentColor = if (activeTab == 0) XColors.BgDark else XColors.TextPrimary
                    ),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                    modifier = Modifier.height(30.dp),
                    shape = RoundedCornerShape(6.dp)
                ) {
                    Text("TROPHIES", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                }
                Button(
                    onClick = {
                        activeTab = 1
                        if (!state.gameJoltScoresLoading && state.gameJoltScores.isEmpty()) {
                            engine.fetchGameJoltScores(state.gameJoltSelectedBoardId)
                        }
                    },
                    colors = ButtonDefaults.buttonColors(
                        containerColor = if (activeTab == 1) XColors.Orange else XColors.RaisedDark,
                        contentColor = if (activeTab == 1) XColors.BgDark else XColors.TextPrimary
                    ),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                    modifier = Modifier.height(30.dp),
                    shape = RoundedCornerShape(6.dp)
                ) {
                    Text("SCORES", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                }
                OutlinedButton(
                    onClick = { showGjLogin = !showGjLogin },
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                    modifier = Modifier.height(30.dp),
                    shape = RoundedCornerShape(6.dp)
                ) {
                    Text(if (showGjLogin) "HIDE GJ" else "GJ", fontSize = 10.sp, color = XColors.OrangeBright)
                }
                Button(
                    onClick = { engine.setOverlay(ActiveOverlay.NONE) },
                    colors = ButtonDefaults.buttonColors(containerColor = XColors.RaisedDark, contentColor = XColors.TextPrimary),
                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                    modifier = Modifier.height(30.dp),
                    shape = RoundedCornerShape(6.dp)
                ) {
                    Text("CLOSE", fontSize = 10.sp, fontWeight = FontWeight.Bold)
                }
            }
        }

        Spacer(Modifier.height(6.dp))
        if (activeTab == 0) {
            LinearProgressIndicator(
                progress = { frac },
                modifier = Modifier.fillMaxWidth().height(8.dp).clip(RoundedCornerShape(4.dp)),
                color = XColors.Orange,
                trackColor = XColors.RaisedDark
            )
            Spacer(Modifier.height(8.dp))
        }

        if (showGjLogin) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(XColors.CardDark, RoundedCornerShape(8.dp))
                    .border(1.dp, XColors.BorderDark, RoundedCornerShape(8.dp))
                    .padding(10.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                Text("Game Jolt Sign-In", color = XColors.OrangeBright, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                OutlinedTextField(
                    value = gjUser,
                    onValueChange = { gjUser = it },
                    label = { Text("Username", fontSize = 10.sp) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
                OutlinedTextField(
                    value = gjToken,
                    onValueChange = { gjToken = it },
                    label = { Text("Profile Game Token", fontSize = 10.sp) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(
                        onClick = { engine.signInGameJolt(gjUser, gjToken, gjKey) },
                        colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("SIGN IN", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                    }
                    OutlinedButton(
                        onClick = { engine.signOutGameJolt() },
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("SIGN OUT", fontSize = 10.sp, color = XColors.TextMuted)
                    }
                }
            }
            Spacer(Modifier.height(8.dp))
        }

        if (activeTab == 0) {
            LazyColumn(
                modifier = Modifier.weight(1f).fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                items(TrophyCatalog.all) { def ->
                    val unlocked = state.unlockedTrophyIds.contains(def.id)
                    val tierCol = when (def.difficulty) {
                        TrophyDifficulty.Bronze -> Color(0xFFCC8040)
                        TrophyDifficulty.Silver -> Color(0xFFC2CCD9)
                        TrophyDifficulty.Gold -> Color(0xFFFAC733)
                        TrophyDifficulty.Platinum -> Color(0xFF59DCFF)
                    }
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .background(if (unlocked) XColors.CardDark else XColors.BgDark.copy(alpha = 0.7f), RoundedCornerShape(8.dp))
                            .border(1.dp, if (unlocked) tierCol.copy(alpha = 0.65f) else XColors.BorderDark, RoundedCornerShape(8.dp))
                            .padding(10.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                                Text(
                                    "[${def.difficulty.name.uppercase()}]",
                                    color = if (unlocked) tierCol else XColors.TextMuted,
                                    fontSize = 10.sp,
                                    fontWeight = FontWeight.ExtraBold
                                )
                                Text(
                                    def.title,
                                    color = if (unlocked) XColors.TextPrimary else XColors.TextMuted,
                                    fontSize = 12.sp,
                                    fontWeight = FontWeight.Bold
                                )
                                Text("(${def.category})", color = XColors.TextMuted, fontSize = 10.sp)
                            }
                            Text(def.description, color = XColors.TextMuted, fontSize = 10.5.sp)
                        }
                        Text(
                            if (unlocked) "UNLOCKED" else "LOCKED",
                            color = if (unlocked) XColors.Green else XColors.TextMuted,
                            fontSize = 10.sp,
                            fontWeight = FontWeight.ExtraBold
                        )
                    }
                }
            }
        } else {
            // Scoreboards tab
            Row(
                modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                for (b in ScoreboardCatalog.all) {
                    val sel = state.gameJoltSelectedBoardId.equals(b.id, ignoreCase = true)
                    Button(
                        onClick = { engine.fetchGameJoltScores(b.id) },
                        colors = ButtonDefaults.buttonColors(
                            containerColor = if (sel) XColors.Orange else XColors.RaisedDark,
                            contentColor = if (sel) XColors.BgDark else XColors.TextPrimary
                        ),
                        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                        modifier = Modifier.height(28.dp),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text(b.name, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                    }
                }
            }
            Spacer(Modifier.height(6.dp))

            val activeBoard = ScoreboardCatalog.byId[state.gameJoltSelectedBoardId.lowercase()] ?: ScoreboardCatalog.all.first()
            val (_, myDisplay) = ScoreboardCatalog.evaluate(activeBoard.id, state)

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text("YOUR SCORE: $myDisplay", color = XColors.Orange, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                    Text(
                        if (state.gameJoltScoresLoading) "Loading..." else state.gameJoltScoresStatus.ifBlank { activeBoard.description },
                        color = XColors.TextMuted,
                        fontSize = 10.sp
                    )
                }
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    if (state.gameJoltConnected) {
                        Button(
                            onClick = { engine.syncGameJoltScores(force = true) },
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Orange, contentColor = XColors.BgDark),
                            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                            modifier = Modifier.height(28.dp),
                            shape = RoundedCornerShape(6.dp)
                        ) {
                            Text("SYNC", fontSize = 10.sp, fontWeight = FontWeight.ExtraBold)
                        }
                    }
                    OutlinedButton(
                        onClick = { engine.fetchGameJoltScores(activeBoard.id) },
                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                        modifier = Modifier.height(28.dp),
                        shape = RoundedCornerShape(6.dp)
                    ) {
                        Text("REFRESH", fontSize = 10.sp, color = XColors.TextPrimary)
                    }
                }
            }
            Spacer(Modifier.height(6.dp))

            LazyColumn(
                modifier = Modifier.weight(1f).fillMaxWidth(),
                verticalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                if (state.gameJoltScores.isEmpty()) {
                    item {
                        Text(
                            if (state.gameJoltScoresLoading) "Fetching Game Jolt scoreboard..."
                            else "No scores yet. Sign in to Game Jolt and tap SYNC!",
                            color = XColors.TextMuted,
                            fontSize = 11.sp,
                            modifier = Modifier.padding(8.dp)
                        )
                    }
                } else {
                    items(state.gameJoltScores) { entry ->
                        val isMe = state.settings.gameJoltUsername.isNotBlank() &&
                            entry.playerName.equals(state.settings.gameJoltUsername, ignoreCase = true)
                        val rowCol = when {
                            isMe -> XColors.Orange
                            entry.rank <= 3 -> Color(0xFFFAC733)
                            else -> XColors.TextPrimary
                        }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .background(XColors.CardDark, RoundedCornerShape(6.dp))
                                .border(1.dp, if (isMe) XColors.Orange.copy(alpha = 0.6f) else XColors.BorderDark, RoundedCornerShape(6.dp))
                                .padding(horizontal = 10.dp, vertical = 6.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                                Text("#${entry.rank}", color = rowCol, fontSize = 11.sp, fontWeight = FontWeight.ExtraBold)
                                Text(entry.playerName, color = rowCol, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                            }
                            Column(horizontalAlignment = Alignment.End) {
                                Text(entry.scoreText, color = rowCol, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                                if (entry.storedAt.isNotBlank()) {
                                    Text(entry.storedAt, color = XColors.TextMuted, fontSize = 9.sp)
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
