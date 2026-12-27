package com.voidforge.game.ui

import com.voidforge.game.engine.formatDuration
import android.graphics.Paint
import android.graphics.Typeface
import androidx.compose.animation.core.*
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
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
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.zIndex
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.voidforge.game.engine.GameEngine
import com.voidforge.game.engine.formatCr
import com.voidforge.game.engine.formatSec
import com.voidforge.game.model.*
import com.voidforge.game.render.ProjectedEntity
import com.voidforge.game.render.SpaceGLRenderer
import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.sin

@Composable
fun SpaceHud(
    state: GameState,
    engine: GameEngine,
    rendererProvider: () -> SpaceGLRenderer?,
    onResetCamera: () -> Unit
) {
    // 1. Live 3D-Projected Tactical Brackets Layer (in raw pixel space, always behind HUD!)
    if (state.activeOverlay == ActiveOverlay.NONE && state.flightMode != FlightMode.WARPING && state.flightMode != FlightMode.JUMPING) {
        TacticalBracketsLayer(
            state = state,
            rendererProvider = rendererProvider
        )
    }

    if (state.activeOverlay != ActiveOverlay.NONE) return

    val baseDensity = LocalDensity.current
    var overviewTab by remember { mutableIntStateOf(0) } // 0 = Local, 1 = Warp
    var overviewFilter by remember { mutableIntStateOf(0) } // 0=All, 1=Ore, 2=Hostiles, 3=Gates/Nav
    var warpRangeKm by remember { mutableFloatStateOf(0f) }
    var overviewCollapsed by remember { mutableStateOf(false) }

    val pulseTransition = rememberInfiniteTransition(label = "hudPulse")
    val pulseAlpha by pulseTransition.animateFloat(
        initialValue = 0.45f,
        targetValue = 1.0f,
        animationSpec = infiniteRepeatable(
            animation = tween(durationMillis = 1200, easing = FastOutSlowInEasing),
            repeatMode = RepeatMode.Reverse
        ),
        label = "pulseAlpha"
    )

    // Auto-fit HUD scale to ANY phone/tablet screen so panels NEVER overlap out of the box!
    BoxWithConstraints(modifier = Modifier.fillMaxSize()) {
        val autoFitScale = minOf(maxWidth.value / 860f, maxHeight.value / 440f).coerceIn(0.60f, 1.15f)
        val hudScale = (state.settings.hudScale.coerceIn(0.75f, 1.75f) * autoFitScale).coerceIn(0.56f, 1.60f)

        CompositionLocalProvider(
            LocalDensity provides Density(
                density = baseDensity.density * hudScale,
                fontScale = baseDensity.fontScale
            )
        ) {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .displayCutoutPadding()
                    .padding(horizontal = 8.dp, vertical = 6.dp)
            ) {
                // Always-on-top Quick Settings Gear (guaranteed clickable on any screen size/zoom)
                Surface(
                    onClick = { engine.setOverlay(ActiveOverlay.SETTINGS) },
                    color = XColors.CardGlass.copy(alpha = 0.92f),
                    shape = CircleShape,
                    border = BorderStroke(1.dp, XColors.Orange.copy(alpha = 0.85f)),
                    modifier = Modifier
                        .align(Alignment.TopEnd)
                        .padding(top = 2.dp, end = 2.dp)
                        .size(34.dp)
                        .zIndex(100f)
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = Icons.Rounded.Settings,
                            contentDescription = "Settings",
                            tint = XColors.OrangeBright,
                            modifier = Modifier.size(18.dp)
                        )
                    }
                }
            // === LEFT COLUMN: TELEMETRY POD + STATUS PILL + 2-COLUMN NEOCOM RAIL + CHAT/LOG (NEVER OVERLAPS) ===
            val warnSysId = state.pendingPoliceWarningSystemId
            if (!warnSysId.isNullOrEmpty()) {
                val targetName = GalaxyMap.systemById[warnSysId]?.name ?: warnSysId
                val regionName = state.pendingPoliceWarningRegion ?: "this region"
                val polScore = state.pendingPoliceWarningStanding
                AlertDialog(
                    onDismissRequest = { engine.cancelPoliceWarningJump() },
                    containerColor = XColors.CardDark,
                    titleContentColor = XColors.Red,
                    textContentColor = XColors.TextPrimary,
                    title = {
                        Text(
                            text = "AEGIS POLICE WARNING",
                            fontWeight = FontWeight.ExtraBold,
                            fontSize = 15.sp,
                            color = XColors.Red
                        )
                    },
                    text = {
                        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(
                                text = "You are about to jump into $targetName ($regionName), where your police security score is $polScore (below 0). AEGIS Police will immediately attack you on arrival!",
                                fontSize = 12.sp,
                                color = XColors.TextPrimary
                            )
                            Text(
                                text = "Are you sure you want to proceed?",
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Bold,
                                color = XColors.TextPrimary
                            )
                            Text(
                                text = "This is a one-time warning — always check your police security score before entering a system with valuables.",
                                fontSize = 11.sp,
                                color = XColors.Amber
                            )
                        }
                    },
                    confirmButton = {
                        Button(
                            onClick = { engine.confirmPoliceWarningJump() },
                            colors = ButtonDefaults.buttonColors(containerColor = XColors.Red, contentColor = XColors.TextPrimary)
                        ) {
                            Text("Jump Anyway", fontWeight = FontWeight.Bold)
                        }
                    },
                    dismissButton = {
                        OutlinedButton(onClick = { engine.cancelPoliceWarningJump() }) {
                            Text("Cancel", color = XColors.TextMuted)
                        }
                    }
                )
            }
            Column(
                modifier = Modifier
                    .align(Alignment.TopStart)
                    .fillMaxHeight()
                    .widthIn(max = 226.dp),
                verticalArrangement = Arrangement.spacedBy(5.dp)
            ) {
                val secColor = Color(state.currentSystem.securityBand.colorHex)
                TacticalGlassSurface(
                    cornerRadius = 10.dp,
                    accentColor = secColor,
                    topGlowAlpha = 0.55f,
                    showCornerTicks = true
                ) {
                    Column(
                        modifier = Modifier.padding(horizontal = 9.dp, vertical = 5.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp)
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            val hudCtx = androidx.compose.ui.platform.LocalContext.current
                            val hudPortraits = remember(hudCtx) {
                                runCatching {
                                    val bmp = android.graphics.BitmapFactory.decodeResource(hudCtx.resources, com.voidforge.game.R.drawable.portraits)
                                    if (bmp != null) {
                                        val tw = bmp.width / 4; val th = bmp.height / 2
                                        (0 until 8).map { idx ->
                                            android.graphics.Bitmap.createBitmap(bmp, (idx % 4) * tw, (idx / 4) * th, tw, th).asImageBitmap()
                                        }
                                    } else emptyList()
                                }.getOrDefault(emptyList())
                            }
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                                modifier = Modifier.weight(1f)
                            ) {
                                val pIdx = state.playerPortraitId.coerceIn(0, 7)
                                Box(
                                    modifier = Modifier
                                        .size(22.dp)
                                        .clip(RoundedCornerShape(4.dp))
                                        .background(XColors.RaisedDark)
                                        .border(1.dp, XColors.OrangeBright, RoundedCornerShape(4.dp))
                                        .clickable { engine.setOverlay(ActiveOverlay.SETTINGS) }
                                ) {
                                    if (pIdx < hudPortraits.size) {
                                        androidx.compose.foundation.Image(bitmap = hudPortraits[pIdx], contentDescription = "Pilot", modifier = Modifier.fillMaxSize())
                                    }
                                }
                                if (state.wingmanHired) {
                                    val wIdx = state.wingmanPortraitId.coerceIn(0, 7)
                                    Box(
                                        modifier = Modifier
                                            .size(22.dp)
                                            .clip(RoundedCornerShape(4.dp))
                                            .background(XColors.RaisedDark)
                                            .border(1.dp, XColors.Green, RoundedCornerShape(4.dp))
                                            .clickable { engine.setOverlay(ActiveOverlay.SETTINGS) }
                                    ) {
                                        if (wIdx < hudPortraits.size) {
                                            androidx.compose.foundation.Image(bitmap = hudPortraits[wIdx], contentDescription = state.wingmanName, modifier = Modifier.fillMaxSize())
                                        }
                                    }
                                }
                                Box(
                                    modifier = Modifier
                                        .background(secColor.copy(alpha = 0.20f), RoundedCornerShape(4.dp))
                                        .border(1.dp, secColor.copy(alpha = 0.85f), RoundedCornerShape(4.dp))
                                        .padding(horizontal = 4.5.dp, vertical = 1.dp)
                                ) {
                                    Text(
                                        text = formatSec(state.currentSystem.security),
                                        color = secColor,
                                        fontSize = 8.5.sp,
                                        fontWeight = FontWeight.ExtraBold,
                                        style = TnumStyle
                                    )
                                }
                                Text(
                                    text = state.currentSystem.name,
                                    color = XColors.TextPrimary,
                                    fontSize = 11.sp,
                                    fontWeight = FontWeight.ExtraBold,
                                    maxLines = 1,
                                    softWrap = false,
                                    overflow = TextOverflow.Ellipsis,
                                    modifier = Modifier.weight(1f, fill = false)
                                )
                                val modeColor = when (state.gameplayMode) {
                                    GameplayMode.EASY -> Color(0xFF38BDF8)
                                    GameplayMode.NORMAL -> Color(0xFF22C55E)
                                    GameplayMode.HARD -> Color(0xFFF59E0B)
                                    GameplayMode.SURVIVOR -> Color(0xFFEF4444)
                                }
                                Box(
                                    modifier = Modifier
                                        .background(modeColor.copy(alpha = 0.18f), RoundedCornerShape(3.dp))
                                        .border(0.8.dp, modeColor.copy(alpha = 0.70f), RoundedCornerShape(3.dp))
                                        .padding(horizontal = 3.5.dp, vertical = 0.5.dp)
                                ) {
                                    Text(
                                        text = state.gameplayMode.name,
                                        color = modeColor,
                                        fontSize = 7.5.sp,
                                        fontWeight = FontWeight.Bold,
                                        letterSpacing = 0.3.sp,
                                        maxLines = 1,
                                        softWrap = false
                                    )
                                }
                                val polRating = state.getRegionStanding(state.currentSystem.region)
                                val polColor = when {
                                    polRating < 0 -> XColors.Red
                                    polRating == 0 -> XColors.Amber
                                    else -> XColors.Green
                                }
                                val polText = if (polRating > 0) "POL +$polRating" else "POL $polRating"
                                Box(
                                    modifier = Modifier
                                        .background(polColor.copy(alpha = 0.18f), RoundedCornerShape(3.dp))
                                        .border(0.8.dp, polColor.copy(alpha = 0.70f), RoundedCornerShape(3.dp))
                                        .padding(horizontal = 3.5.dp, vertical = 0.5.dp)
                                ) {
                                    Text(
                                        text = polText,
                                        color = polColor,
                                        fontSize = 7.5.sp,
                                        fontWeight = FontWeight.ExtraBold,
                                        style = TnumStyle,
                                        maxLines = 1,
                                        softWrap = false
                                    )
                                }
                                if (state.conqueredSystems.containsKey(state.currentSystemId)) {
                                    Text(
                                        text = "SOV",
                                        color = XColors.OrangeBright,
                                        fontSize = 7.sp,
                                        fontWeight = FontWeight.ExtraBold,
                                        letterSpacing = 0.4.sp,
                                        maxLines = 1,
                                        softWrap = false,
                                        modifier = Modifier
                                            .background(XColors.OrangeTint, RoundedCornerShape(3.dp))
                                            .border(1.dp, XColors.Orange.copy(alpha = 0.7f), RoundedCornerShape(3.dp))
                                            .padding(horizontal = 3.5.dp, vertical = 0.5.dp)
                                    )
                                }
                            }
                            Spacer(Modifier.width(6.dp))
                            Text(
                                text = formatCr(state.credits),
                                color = XColors.Gold,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.ExtraBold,
                                style = TnumStyle,
                                modifier = Modifier.clickable { engine.setOverlay(ActiveOverlay.WEALTH) }
                            )
                        }
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Text(
                                text = "${state.currentSystem.region} • ${state.currentSiteName}",
                                color = XColors.TextMuted,
                                fontSize = 8.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f)
                            )
                            Spacer(Modifier.width(4.dp))
                            Text(
                                text = "NW ${formatCr(state.estimateNetWorth())}",
                                color = XColors.TextSubtle,
                                fontSize = 7.5.sp,
                                style = TnumStyle,
                                modifier = Modifier.clickable { engine.setOverlay(ActiveOverlay.WEALTH) }
                            )
                        }
                    }
                }

                // Live Safety / Danger / Cloak / Tether / AFK Belt Guard Status Pill
                val inBelt = state.currentSiteId.startsWith("belt_") && state.flightMode != FlightMode.DOCKED
                val afkDef = state.beltAfkDefensePower().toInt()
                val afkThreat = state.beltAfkThreatRequired().toInt()
                val afkSafe = state.dronesDeployed && afkDef >= afkThreat
                val statusBadge: Triple<String, Color, Color>? = when {
                    state.dangerAlertText != null -> Triple(state.dangerAlertText, XColors.Red, XColors.RedTint)
                    state.playerEcmJammedTimer > 0f -> Triple("ECM JAMMED (${state.playerEcmJammedTimer.toInt() + 1}s)", XColors.Cyan, XColors.RedTint)
                    state.playerSensorDisruptedTimer > 0f -> Triple("SENSORS DISRUPTED (${state.playerSensorDisruptedTimer.toInt() + 1}s)", XColors.OrangeBright, XColors.RedTint)
                    state.playerTargetPaintedTimer > 0f -> Triple("TARGET PAINTED (${state.playerTargetPaintedTimer.toInt() + 1}s)", XColors.OrangeBright, XColors.RedTint)
                    state.playerEccmActiveTimer > 0f -> Triple("ECCM COUNTERMEASURES ACTIVE", XColors.Green, XColors.GreenTint)
                    state.isInCitadelTether -> Triple("STARPORT TETHER • SAFE", XColors.Green, XColors.GreenTint)
                    state.gateCloakRemainingSec > 0f -> Triple("GATE CLOAK ${ceil(state.gateCloakRemainingSec).toInt()}s", XColors.Cyan, XColors.CyanTint)
                    inBelt && state.hasMiningModuleFitted() && afkSafe -> Triple("AFK MINING SAFE • DRONES GUARD", XColors.Green, XColors.GreenTint)
                    inBelt && state.hasMiningModuleFitted() -> Triple(
                        if (!state.dronesDeployed) "DEPLOY DRONES FOR AFK GUARD" else "AFK RISK (DEF $afkDef/$afkThreat)",
                        XColors.OrangeBright,
                        XColors.OrangeTint
                    )
                    state.currentSystem.security >= 0.5 -> Triple("AEGIS SECURE", XColors.Cyan, XColors.CardGlass)
                    else -> null
                }
                if (statusBadge != null) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(5.dp)
                    ) {
                        Surface(
                            color = statusBadge.third.copy(alpha = 0.90f),
                            shape = RoundedCornerShape(999.dp),
                            border = BorderStroke(1.dp, statusBadge.second.copy(alpha = 0.85f))
                        ) {
                            Row(
                                modifier = Modifier.padding(horizontal = 8.dp, vertical = 2.5.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(5.dp)
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(6.dp)
                                        .alpha(pulseAlpha)
                                        .clip(CircleShape)
                                        .background(statusBadge.second)
                                )
                                Text(
                                    text = statusBadge.first,
                                    color = statusBadge.second,
                                    fontSize = 8.sp,
                                    fontWeight = FontWeight.ExtraBold,
                                    letterSpacing = 0.5.sp,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                            }
                        }
                        if (state.inWarpBubble) {
                            HudPillButton(
                                text = "BURN OUT",
                                bg = XColors.Orange,
                                fg = XColors.BgDark,
                                border = XColors.OrangeBright
                            ) { engine.burnOutOfBubble() }
                        }
                    }
                }

                // === LEFT-SIDE 2-COLUMN TAB RAIL (bounded strictly between top status and bottom chat/log) ===
                val isDockedRail = state.flightMode == FlightMode.DOCKED
                val readyContracts = state.contracts.count { it.accepted && it.completed }
                val needsAcceptContract = state.contracts.none { it.accepted } && state.contracts.isNotEmpty()
                val needsSkillTrain = state.activeTrainings.size < state.maxConcurrentSkillTrainings() &&
                    SkillType.entries.any { (state.skillLevels[it] ?: 1) < 5 && state.activeTrainings.none { tr -> tr.skill == it } }
                val cargoRatio = if (state.oreHoldCapacityM3() > 0.0) (state.oreHoldUsedM3() / state.oreHoldCapacityM3()).coerceIn(0.0, 1.0) else 0.0
                val cargoPctInt = kotlin.math.round(cargoRatio * 100.0).toInt()
                val cargoNearlyFull = cargoRatio >= 0.90
                val fullMoons = state.moonExtractors.values.count { it.maxStorageUnits > 0 && it.storedUnits >= it.maxStorageUnits }
                val jobReady = state.manufacturingJobs.any { it.endsAtMs <= System.currentTimeMillis() }
                val moonsRailItem: @Composable () -> Unit = {
                    NeoComItem(
                        icon = Icons.Rounded.Brightness3,
                        label = if (fullMoons > 0) "MNS $fullMoons" else "MOONS",
                        accent = if (fullMoons > 0) XColors.Green else XColors.OrangeBright,
                        showDot = fullMoons > 0,
                        glow = fullMoons > 0
                    ) { engine.setOverlay(ActiveOverlay.MOONS) }
                }

                val contractsRailItem: @Composable () -> Unit = {
                    NeoComItem(
                        icon = Icons.Rounded.Assignment,
                        label = if (readyContracts > 0) "CNT $readyContracts" else "CONTRACTS",
                        accent = if (readyContracts > 0) XColors.Green else if (needsAcceptContract) XColors.OrangeBright else XColors.Purple,
                        showDot = readyContracts > 0 || needsAcceptContract,
                        glow = readyContracts > 0 || needsAcceptContract
                    ) { engine.setOverlay(ActiveOverlay.CONTRACTS) }
                }
                val skillsRailItem: @Composable () -> Unit = {
                    NeoComItem(
                        icon = Icons.Rounded.School,
                        label = if (state.activeTrainings.isNotEmpty()) "SKL ${state.activeTrainings.size}" else "SKILLS",
                        accent = if (needsSkillTrain) XColors.OrangeBright else if (state.activeTrainings.isNotEmpty()) XColors.Green else XColors.TextPrimary,
                        showDot = state.activeTrainings.isNotEmpty() || needsSkillTrain,
                        glow = needsSkillTrain
                    ) { engine.setOverlay(ActiveOverlay.SKILLS) }
                }
                val railItems: List<@Composable () -> Unit> = if (isDockedRail) {
                    listOf(
                        { NeoComItem(Icons.Rounded.Store, "PORT", if (jobReady) XColors.Green else XColors.Orange, showDot = jobReady, glow = jobReady) { engine.setOverlay(ActiveOverlay.STATION) } },
                        { NeoComItem(Icons.Rounded.RocketLaunch, "UNDOCK", XColors.Green) { engine.undock() } },
                        { NeoComItem(Icons.Rounded.Inventory2, "ALL CARGO", XColors.OrangeBright) { engine.setOverlay(ActiveOverlay.CARGO) } },
                        contractsRailItem,
                        skillsRailItem,
                        { NeoComItem(Icons.Rounded.Landscape, "MINE", XColors.Cyan) { engine.setOverlay(ActiveOverlay.MINING_GUIDE) } },
                        moonsRailItem,
                        { NeoComItem(Icons.Rounded.Shield, "SOV", XColors.Purple) { engine.setOverlay(ActiveOverlay.CONQUEST) } },
                        { NeoComItem(Icons.Rounded.AccountBalanceWallet, "WEALTH", XColors.Orange) { engine.setOverlay(ActiveOverlay.WEALTH) } },
                        { NeoComItem(Icons.Rounded.EmojiEvents, "TROPHIES", XColors.OrangeBright) { engine.setOverlay(ActiveOverlay.TROPHIES) } },
                        { NeoComItem(Icons.Rounded.Public, "MAP", XColors.Cyan) { engine.setOverlay(ActiveOverlay.STAR_MAP) } }
                    )
                } else {
                    listOf(
                        { NeoComItem(Icons.Rounded.Store, "DOCK", XColors.Orange) { engine.dockAtCurrentStation() } },
                        { NeoComItem(Icons.Rounded.Radar, "SCAN", XColors.Cyan) { engine.triggerSystemScan() } },
                        { NeoComItem(Icons.Rounded.Inventory2, if (cargoPctInt > 0) "CARGO $cargoPctInt%" else "SHIP CARGO", if (cargoNearlyFull) XColors.Red else XColors.Cyan, showDot = cargoNearlyFull, glow = cargoNearlyFull) { engine.setOverlay(ActiveOverlay.CARGO) } },
                        contractsRailItem,
                        { NeoComItem(Icons.Rounded.Public, "MAP", XColors.Cyan) { engine.setOverlay(ActiveOverlay.STAR_MAP) } },
                        { NeoComItem(Icons.Rounded.Landscape, "MINE", XColors.Cyan) { engine.setOverlay(ActiveOverlay.MINING_GUIDE) } },
                        skillsRailItem,
                        moonsRailItem,
                        { NeoComItem(Icons.Rounded.Shield, "SOV", XColors.Purple) { engine.setOverlay(ActiveOverlay.CONQUEST) } },
                        { NeoComItem(Icons.Rounded.AccountBalanceWallet, "WEALTH", XColors.Orange) { engine.setOverlay(ActiveOverlay.WEALTH) } },
                        { NeoComItem(Icons.Rounded.EmojiEvents, "TROPHIES", XColors.OrangeBright) { engine.setOverlay(ActiveOverlay.TROPHIES) } }
                    )
                }
                Box(
                    modifier = Modifier.weight(1f),
                    contentAlignment = Alignment.CenterStart
                ) {
                    TacticalGlassSurface(
                        cornerRadius = 10.dp,
                        topGlowAlpha = 0.32f,
                        modifier = Modifier.padding(start = 2.dp)
                    ) {
                        Column(
                            modifier = Modifier
                                .padding(4.dp)
                                .verticalScroll(rememberScrollState()),
                            verticalArrangement = Arrangement.spacedBy(3.dp),
                            horizontalAlignment = Alignment.Start
                        ) {
                            railItems.chunked(2).forEach { pair ->
                                Row(
                                    horizontalArrangement = Arrangement.spacedBy(3.dp),
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    pair.forEach { item -> item() }
                                }
                            }
                        }
                    }
                }

                // === BOTTOM-LEFT: COMPACT CHAT & EVENT LOG ===
                TacticalGlassSurface(
                    cornerRadius = 8.dp,
                    topGlowAlpha = 0.25f,
                    modifier = Modifier.widthIn(max = 222.dp)
                ) {
                    Column(
                        modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.5.dp),
                        verticalArrangement = Arrangement.spacedBy(1.5.dp)
                    ) {
                        val hasTrainableSkill = SkillType.entries.any { (state.skillLevels[it] ?: 1) < 5 }
                        if (state.activeTrainings.isEmpty() && hasTrainableSkill) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(5.dp),
                                modifier = Modifier.clickable { engine.setOverlay(ActiveOverlay.SKILLS) }
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(4.dp)
                                        .clip(CircleShape)
                                        .background(XColors.OrangeBright)
                                )
                                Text(
                                    text = "No skills training — tap to queue SKILLS",
                                    color = XColors.OrangeBright,
                                    fontSize = 8.5.sp,
                                    fontWeight = FontWeight.Bold,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                            }
                        }
                        state.logs.filter { it.message.startsWith("[LOCAL]") }.take(3).forEach { entry ->
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(5.dp)
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(4.dp)
                                        .clip(CircleShape)
                                        .background(Color(entry.colorHex))
                                )
                                Text(
                                    text = entry.message,
                                    color = Color(entry.colorHex),
                                    fontSize = 7.5.sp,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                            }
                        }
                        var chatDraft by remember { mutableStateOf("") }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(top = 3.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(4.dp)
                        ) {
                            androidx.compose.foundation.text.BasicTextField(
                                value = chatDraft,
                                onValueChange = { chatDraft = it },
                                singleLine = true,
                                textStyle = androidx.compose.ui.text.TextStyle(
                                    color = XColors.TextPrimary,
                                    fontSize = 9.sp
                                ),
                                cursorBrush = androidx.compose.ui.graphics.SolidColor(XColors.Orange),
                                decorationBox = { inner ->
                                    Box(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .clip(RoundedCornerShape(5.dp))
                                            .background(Color(0xCC121214))
                                            .border(1.dp, Color(0x4452525B), RoundedCornerShape(5.dp))
                                            .padding(horizontal = 6.dp, vertical = 3.5.dp)
                                    ) {
                                        if (chatDraft.isEmpty()) {
                                            Text(
                                                "Local chat (type help or talk)...",
                                                color = XColors.TextMuted,
                                                fontSize = 8.5.sp,
                                                maxLines = 1
                                            )
                                        }
                                        inner()
                                    }
                                },
                                modifier = Modifier.weight(1f)
                            )
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(5.dp))
                                    .background(Color(0xFF222227))
                                    .clickable { engine.sendChatMessage("o7") }
                                    .padding(horizontal = 6.dp, vertical = 3.5.dp)
                            ) {
                                Text(
                                    "o7",
                                    color = XColors.Cyan,
                                    fontSize = 8.sp,
                                    fontWeight = FontWeight.Bold
                                )
                            }
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(5.dp))
                                    .background(Color(0xFF331417))
                                    .clickable { engine.sendChatMessage("Help!") }
                                    .padding(horizontal = 6.dp, vertical = 3.5.dp)
                            ) {
                                Text(
                                    "Help!",
                                    color = XColors.Red,
                                    fontSize = 8.sp,
                                    fontWeight = FontWeight.Bold
                                )
                            }
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(5.dp))
                                    .background(XColors.Orange)
                                    .clickable {
                                        if (chatDraft.isNotBlank()) {
                                            engine.sendChatMessage(chatDraft)
                                            chatDraft = ""
                                        }
                                    }
                                    .padding(horizontal = 8.dp, vertical = 3.5.dp)
                            ) {
                                Text(
                                    "SEND",
                                    color = Color.White,
                                    fontSize = 8.sp,
                                    fontWeight = FontWeight.Bold
                                )
                            }
                        }
                    }
                }
            }

            // === TOP-CENTER: AUTOPILOT ROUTE RIBBON, OFFLINE REPORT, WARP/JUMP BANNER & LOCKED TARGETS ===
            Column(
                modifier = Modifier
                    .align(Alignment.TopCenter)
                    .widthIn(max = 320.dp)
                    .padding(top = 1.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                state.offlineSummary?.let { rep ->
                    TacticalGlassSurface(
                        cornerRadius = 10.dp,
                        accentColor = if (rep.retreatedToCitadel) XColors.OrangeBright else XColors.Green,
                        showCornerTicks = true
                    ) {
                        Column(
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp),
                            verticalArrangement = Arrangement.spacedBy(3.dp)
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Text(
                                    "WELCOME BACK • ${formatDuration(rep.elapsedSeconds)} OFFLINE",
                                    color = XColors.OrangeBright,
                                    fontSize = 9.sp,
                                    fontWeight = FontWeight.ExtraBold,
                                    style = TnumStyle
                                )
                                HudPillButton("OK", XColors.Green, XColors.BgDark) {
                                    engine.dismissOfflineSummary()
                                }
                            }
                            if (rep.minedOreM3 > 0.0) {
                                Text(
                                    "AFK Mined: +${rep.minedOreM3.toInt()} m³ (${rep.minedOreSummary ?: "Ore"})",
                                    color = XColors.Green,
                                    fontSize = 8.5.sp,
                                    fontWeight = FontWeight.Bold,
                                    style = TnumStyle
                                )
                            }
                            if (rep.ratsRepelled > 0) {
                                Text(
                                    "Drones repelled ${rep.ratsRepelled} belt pirates (+${formatCr(rep.ratBountiesCr)})",
                                    color = XColors.Cyan,
                                    fontSize = 8.5.sp,
                                    style = TnumStyle
                                )
                            }
                            if (rep.retreatedToCitadel && rep.retreatReason != null) {
                                Text(rep.retreatReason, color = XColors.OrangeBright, fontSize = 8.sp)
                            }
                            if (rep.moonOreUnits > 0) {
                                Text("Moon Extractors: +${rep.moonOreUnits} units ready", color = XColors.OrangeBright, fontSize = 8.5.sp, style = TnumStyle)
                            }
                            if (rep.jobsCompleted > 0) {
                                Text("Manufacturing: ${rep.jobsCompleted} job(s) ready at Station!", color = XColors.Green, fontSize = 8.5.sp, fontWeight = FontWeight.Bold)
                            }
                            if (rep.skillsCompleted.isNotEmpty()) {
                                Text("Skills Completed: ${rep.skillsCompleted.joinToString(", ")}", color = XColors.Cyan, fontSize = 8.5.sp)
                            }
                            if (rep.sovTaxCr > 0L) {
                                Text("Sov Taxes: +${formatCr(rep.sovTaxCr)}", color = XColors.OrangeBright, fontSize = 8.5.sp, style = TnumStyle)
                            }
                        }
                    }
                }
                if (state.autopilotRoute.isNotEmpty()) {
                    val nextSysName = GalaxyMap.systemById[state.autopilotRoute.first()]?.name ?: "Next"
                    TacticalGlassSurface(
                        cornerRadius = 10.dp,
                        accentColor = XColors.Orange,
                        backgroundBrush = Brush.verticalGradient(
                            listOf(XColors.OrangeTint.copy(alpha = 0.94f), XColors.GlassBottom)
                        )
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(5.dp)
                        ) {
                            Row(horizontalArrangement = Arrangement.spacedBy(3.dp)) {
                                state.autopilotRoute.take(5).forEach { hopId ->
                                    val hopSys = GalaxyMap.systemById[hopId]
                                    Box(
                                        modifier = Modifier
                                            .size(5.5.dp)
                                            .clip(CircleShape)
                                            .background(Color(hopSys?.securityBand?.colorHex ?: 0xFFA1A1AA))
                                    )
                                }
                            }
                            Text(
                                text = "${state.autopilotRoute.size}j → $nextSysName",
                                color = XColors.OrangeBright,
                                fontSize = 9.sp,
                                fontWeight = FontWeight.ExtraBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                style = TnumStyle,
                                modifier = Modifier.weight(1f, fill = false)
                            )
                            HudPillButton(
                                text = if (state.autopilotActive) "AUTO" else "MANUAL",
                                bg = if (state.autopilotActive) XColors.Green else XColors.RaisedDark,
                                fg = if (state.autopilotActive) XColors.BgDark else XColors.TextPrimary,
                                border = if (state.autopilotActive) XColors.Green else XColors.BorderHover
                            ) { engine.toggleAutopilot() }
                            HudPillButton("JUMP", XColors.Orange, XColors.BgDark) {
                                engine.jumpNextAutopilotHop()
                            }
                            HudPillButton("✕", XColors.RaisedDark, XColors.TextMuted, XColors.BorderDark) {
                                engine.cancelAutopilot()
                            }
                        }
                    }
                }

                when (state.flightMode) {
                    FlightMode.ALIGNING -> {
                        TravelBanner(
                            title = "ALIGNING • ${(state.alignProgress * 100).toInt()}%",
                            subtitle = state.warpTargetSiteName ?: "Destination",
                            progress = state.alignProgress,
                            accent = XColors.OrangeBright,
                            bg = XColors.OrangeTint,
                            actionLabel = "ABORT",
                            onAction = { engine.cancelWarp() }
                        )
                    }
                    FlightMode.WARPING -> {
                        TravelBanner(
                            title = "WARP • ${String.format("%.1f", state.warpDistanceRemainingAu)} AU • ${String.format("%.1f", state.warpCurrentSpeedAu)} AU/s",
                            subtitle = state.warpTargetSiteName ?: "Destination",
                            progress = state.warpProgress,
                            accent = XColors.Cyan,
                            bg = XColors.CyanTint
                        )
                    }
                    FlightMode.JUMPING -> {
                        TravelBanner(
                            title = "JUMP GATE TRANSIT • ${(state.jumpProgress * 100).toInt()}%",
                            subtitle = state.jumpTargetSystemName ?: "System",
                            progress = state.jumpProgress,
                            accent = XColors.OrangeBright,
                            bg = XColors.CyanTint
                        )
                    }
                    else -> {}
                }

                if (state.lockedEntityIds.isNotEmpty()) {
                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        items(state.lockedEntityIds) { id ->
                            val e = state.entities.firstOrNull { it.id == id } ?: return@items
                            val selected = state.selectedEntityId == id
                            LockedTargetMedallion(
                                entity = e,
                                selected = selected,
                                onSelect = { engine.selectEntity(id) },
                                onUnlock = { engine.toggleLockEntity(id) }
                            )
                        }
                    }
                }
            }

            // === TOP-RIGHT: SCANNER & CITADEL DOCK BUTTONS ===
            val isWarpLocked = state.flightMode == FlightMode.ALIGNING ||
                state.flightMode == FlightMode.WARPING ||
                state.flightMode == FlightMode.JUMPING
            Row(
                modifier = Modifier
                    .align(Alignment.TopEnd)
                    .padding(end = 42.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                val scanning = state.scanWaveProgress >= 0f
                HudIconPillButton(
                    icon = Icons.Rounded.Radar,
                    text = if (scanning) "SCANNING" else "SCAN",
                    bg = XColors.CyanTint.copy(alpha = 0.92f),
                    fg = XColors.Cyan,
                    border = if (scanning) XColors.Cyan else XColors.Cyan.copy(alpha = 0.72f),
                    enabled = !isWarpLocked
                ) { engine.triggerSystemScan() }

                if (state.flightMode == FlightMode.DOCKED) {
                    HudIconPillButton(
                        icon = Icons.Rounded.HomeWork,
                        text = "STATION",
                        bg = XColors.OrangeTint.copy(alpha = 0.92f),
                        fg = XColors.OrangeBright,
                        border = XColors.Orange,
                        enabled = !isWarpLocked
                    ) { engine.setOverlay(ActiveOverlay.STATION) }
                    HudIconPillButton(
                        icon = Icons.Rounded.RocketLaunch,
                        text = "UNDOCK",
                        bg = XColors.GreenTint.copy(alpha = 0.92f),
                        fg = XColors.Green,
                        border = XColors.Green,
                        enabled = !isWarpLocked
                    ) { engine.undock() }
                } else {
                    val atCitadel = state.currentSiteId.startsWith("station_")
                    val disrupted = !state.isInCitadelTether && (state.warpScrambleStrength > state.playerWarpStability() || state.inWarpBubble)
                    val dockBg = when {
                        disrupted -> XColors.RedTint
                        atCitadel -> XColors.GreenTint
                        else -> XColors.CyanTint
                    }
                    val dockFg = when {
                        disrupted -> XColors.Red
                        atCitadel -> XColors.Green
                        else -> XColors.Cyan
                    }
                    val dockLabel = when {
                        disrupted -> "SCRAMBLED"
                        atCitadel -> "DOCK STARPORT"
                        else -> "WARP & DOCK"
                    }
                    HudIconPillButton(
                        icon = Icons.Rounded.HomeWork,
                        text = dockLabel,
                        bg = dockBg.copy(alpha = 0.92f),
                        fg = dockFg,
                        border = dockFg,
                        enabled = !isWarpLocked
                    ) { engine.dockAtCurrentStation() }
                }
            }

            // === RIGHT SIDE: TRANSLUCENT OVERVIEW & WARP PANEL ===
            Column(
                modifier = Modifier
                    .align(Alignment.CenterEnd)
                    .padding(top = 42.dp, bottom = 58.dp)
                    .width(if (overviewCollapsed) 34.dp else 198.dp)
                    .fillMaxHeight()
            ) {
                TacticalGlassSurface(
                    cornerRadius = 11.dp,
                    accentColor = if (overviewCollapsed) XColors.Orange else null,
                    showCornerTicks = !overviewCollapsed,
                    modifier = Modifier.fillMaxSize()
                ) {
                    if (overviewCollapsed) {
                        Box(
                            modifier = Modifier
                                .fillMaxSize()
                                .clickable { overviewCollapsed = false },
                            contentAlignment = Alignment.Center
                        ) {
                            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                                Icon(Icons.Rounded.ChevronLeft, null, tint = XColors.OrangeBright, modifier = Modifier.size(18.dp))
                                Text("OVW", color = XColors.OrangeBright, fontSize = 8.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.6.sp)
                            }
                        }
                    } else {
                        Column(modifier = Modifier.fillMaxSize().padding(7.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                OverviewTabButton("LOCAL (${state.entities.size})", overviewTab == 0, Modifier.weight(1f)) {
                                    overviewTab = 0
                                }
                                OverviewTabButton("WARP", overviewTab == 1, Modifier.weight(1f)) {
                                    overviewTab = 1
                                }
                                Icon(
                                    imageVector = Icons.Rounded.ChevronRight,
                                    contentDescription = "Collapse",
                                    tint = XColors.TextMuted,
                                    modifier = Modifier
                                        .size(20.dp)
                                        .clip(CircleShape)
                                        .clickable { overviewCollapsed = true }
                                )
                            }

                            if (overviewTab == 0) {
                                Spacer(Modifier.height(4.dp))
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(3.dp)
                                ) {
                                    listOf("ALL", "ORE", "HOSTILES", "NAV").forEachIndexed { idx, lbl ->
                                        val active = overviewFilter == idx
                                        Box(
                                            modifier = Modifier
                                                .weight(1f)
                                                .clip(RoundedCornerShape(5.dp))
                                                .background(if (active) XColors.OrangeTint else Color(0x80181D2B))
                                                .border(1.dp, if (active) XColors.Orange.copy(alpha = 0.85f) else Color(0x18FFFFFF), RoundedCornerShape(5.dp))
                                                .clickable { overviewFilter = idx }
                                                .padding(vertical = 2.5.dp),
                                            contentAlignment = Alignment.Center
                                        ) {
                                            Text(
                                                text = lbl,
                                                color = if (active) XColors.OrangeBright else XColors.TextSubtle,
                                                fontSize = 7.sp,
                                                fontWeight = FontWeight.ExtraBold,
                                                letterSpacing = 0.3.sp
                                            )
                                        }
                                    }
                                }
                                Spacer(Modifier.height(5.dp))

                                val filteredEntities = remember(state.entities, overviewFilter) {
                                    when (overviewFilter) {
                                        1 -> state.entities.filter { it.type == EntityType.ASTEROID || it.type == EntityType.MOON_NODE }
                                        2 -> state.entities.filter { it.type == EntityType.PIRATE_RAT || it.type == EntityType.WARP_BUBBLE }
                                        3 -> state.entities.filter {
                                            it.type == EntityType.STATION || it.type == EntityType.STARGATE ||
                                                it.type == EntityType.STASH || it.type == EntityType.WRECK || it.type == EntityType.SOV_BEACON
                                        }
                                        else -> state.entities
                                    }
                                }

                                val offGridGates = remember(state.warpSites, state.currentSiteId, overviewFilter) {
                                    if (overviewFilter == 0 || overviewFilter == 3) {
                                        state.warpSites.filter {
                                            it.discovered && it.type == WarpSiteType.STARGATE && it.id != state.currentSiteId
                                        }
                                    } else {
                                        emptyList()
                                    }
                                }

                                LazyColumn(
                                    modifier = Modifier.weight(1f),
                                    verticalArrangement = Arrangement.spacedBy(3.5.dp)
                                ) {
                                    items(filteredEntities, key = { it.id }) { entity ->
                                        val distKm = hypot(entity.x - state.shipX, entity.z - state.shipZ) * 1.6f
                                        OverviewEntityRow(
                                            entity = entity,
                                            distKm = distKm,
                                            isSelected = state.selectedEntityId == entity.id,
                                            isLocked = entity.id in state.lockedEntityIds,
                                            onClick = { engine.selectEntity(entity.id) }
                                        )
                                    }
                                    if (offGridGates.isNotEmpty()) {
                                        items(offGridGates, key = { "ov_gate_${it.id}" }) { gate ->
                                            WarpSiteRow(
                                                site = gate,
                                                isCurrent = false,
                                                warpRangeKm = warpRangeKm,
                                                onWarp = { engine.warpToSite(gate.id, warpRangeKm) }
                                            )
                                        }
                                    }
                                }

                                val sel = state.entities.firstOrNull { it.id == state.selectedEntityId }
                                if (sel != null) {
                                    HorizontalDivider(color = XColors.BorderDark, modifier = Modifier.padding(vertical = 4.dp))
                                    Row(
                                        modifier = Modifier.fillMaxWidth(),
                                        horizontalArrangement = Arrangement.spacedBy(3.dp)
                                    ) {
                                        val isLocked = sel.id in state.lockedEntityIds
                                        HudActionSmall(
                                            if (isLocked) "UNLOCK" else "LOCK",
                                            if (isLocked) XColors.OrangeTint else XColors.RaisedDark,
                                            if (isLocked) XColors.OrangeBright else XColors.TextPrimary,
                                            Modifier.weight(1f)
                                        ) { engine.toggleLockEntity(sel.id) }

                                        HudActionSmall("ORBIT", XColors.RaisedDark, XColors.TextPrimary, Modifier.weight(1.1f)) {
                                            engine.setFlightMode(FlightMode.ORBIT)
                                        }
                                        HudActionSmall("-", XColors.RaisedDark, XColors.TextMuted, Modifier.width(22.dp)) {
                                            val nextOrb = (state.settings.orbitRangeKm - 5f).coerceIn(5f, 60f)
                                            engine.updateSettings { it.copy(orbitRangeKm = nextOrb) }
                                        }
                                        HudActionSmall("+", XColors.RaisedDark, XColors.TextMuted, Modifier.width(22.dp)) {
                                            val nextOrb = (state.settings.orbitRangeKm + 5f).coerceIn(5f, 60f)
                                            engine.updateSettings { it.copy(orbitRangeKm = nextOrb) }
                                        }

                                        val ctxLabel = when (sel.type) {
                                            EntityType.WRECK -> "LOOT"
                                            EntityType.STASH -> "CRACK"
                                            EntityType.SOV_BEACON -> "CLAIM"
                                            EntityType.STATION -> "DOCK"
                                            EntityType.STARGATE -> "JUMP"
                                            EntityType.MOON_NODE -> "MOON"
                                            else -> "APPR"
                                        }
                                        HudActionSmall(ctxLabel, XColors.Orange, XColors.BgDark, Modifier.weight(1f)) {
                                            if (sel.type == EntityType.ASTEROID || sel.type == EntityType.PIRATE_RAT || sel.type == EntityType.WARP_BUBBLE) {
                                                engine.setFlightMode(FlightMode.APPROACH)
                                            } else {
                                                engine.interactWithEntity(sel.id)
                                            }
                                        }
                                    }
                                }
                            } else {
                                Spacer(Modifier.height(4.dp))
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(3.dp)
                                ) {
                                    listOf(0f, 10f, 30f, 50f).forEach { km ->
                                        val activeKm = abs(warpRangeKm - km) < 0.1f
                                        Box(
                                            modifier = Modifier
                                                .weight(1f)
                                                .clip(RoundedCornerShape(5.dp))
                                                .background(if (activeKm) XColors.OrangeTint else Color(0x80181D2B))
                                                .border(1.dp, if (activeKm) XColors.Orange.copy(alpha = 0.85f) else Color(0x18FFFFFF), RoundedCornerShape(5.dp))
                                                .clickable { warpRangeKm = km }
                                                .padding(vertical = 2.5.dp),
                                            contentAlignment = Alignment.Center
                                        ) {
                                            Text(
                                                text = "${km.toInt()}km",
                                                color = if (activeKm) XColors.OrangeBright else XColors.TextSubtle,
                                                fontSize = 7.sp,
                                                fontWeight = FontWeight.ExtraBold
                                            )
                                        }
                                    }
                                }
                                Spacer(Modifier.height(4.dp))
                                val visibleSites = state.warpSites.filter { it.discovered }
                                LazyColumn(
                                    modifier = Modifier.weight(1f),
                                    verticalArrangement = Arrangement.spacedBy(3.5.dp)
                                ) {
                                    items(visibleSites, key = { it.id }) { site ->
                                        WarpSiteRow(
                                            site = site,
                                            isCurrent = site.id == state.currentSiteId,
                                            warpRangeKm = warpRangeKm,
                                            onWarp = { engine.warpToSite(site.id, warpRangeKm) }
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // === BOTTOM BAR: CENTER SHIP CONSOLE + RIGHT MODULE RACK (HUGGING SHIP CONSOLE) ===
            Row(
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .fillMaxWidth(),
                verticalAlignment = Alignment.Bottom,
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                Spacer(modifier = Modifier.weight(1f))

                // Center: Sculpted Radial Ship Console
                ShipStatusWheel(
                    state = state,
                    onBurnForward = {
                        val heading = rendererProvider()?.targetYaw?.let { it + kotlin.math.PI.toFloat() }
                        engine.burnForward(heading)
                    },
                    onStop = { engine.setFlightMode(FlightMode.IDLE) }
                )

                // Right: Luminous Holographic Module Rack starting immediately beside Ship Console
                val activeModules = state.modules.filter {
                    val d = GameCatalog.moduleById[it.moduleId]
                    (d?.cycleSeconds ?: 0f) > 0f || d?.category == ModuleCategory.RIFT_DRIVE
                }
                val latestActiveModules by rememberUpdatedState(activeModules)
                val haptics = LocalHapticFeedback.current
                val modStridePx = with(LocalDensity.current) { 48.dp.toPx() }
                var draggingSlotIndex by remember { mutableStateOf<Int?>(null) }
                var dragOffsetX by remember { mutableFloatStateOf(0f) }

                LazyRow(
                    modifier = Modifier
                        .weight(1f)
                        .padding(bottom = 1.dp),
                    horizontalArrangement = Arrangement.spacedBy(4.dp, Alignment.Start),
                    verticalAlignment = Alignment.Bottom,
                    userScrollEnabled = draggingSlotIndex == null
                ) {
                    if (state.activeShip.droneBandwidth > 0) {
                        item(key = "drn") {
                            ModuleButton(
                                icon = Icons.Rounded.FlightTakeoff,
                                label = "DRN",
                                active = state.dronesDeployed,
                                progress = if (state.dronesDeployed) 1f else 0f,
                                accent = XColors.Cyan,
                                onClick = { engine.toggleDrones() }
                            )
                        }
                    }
                    if (engine.hasRiftDriveFitted(state) && !state.inAlienSpace) {
                        item(key = "xenorift") {
                            ModuleButton(
                                icon = Icons.Rounded.Cyclone,
                                label = "RIFT",
                                active = false,
                                progress = 0f,
                                accent = XColors.Purple,
                                onClick = { engine.requestEnterAlienSpace() }
                            )
                        }
                    }
                    items(activeModules, key = { it.slotIndex }) { mod ->
                        val def = GameCatalog.moduleById[mod.moduleId] ?: return@items
                        val accent = moduleAccentColor(def.category)
                        val isDragging = draggingSlotIndex == mod.slotIndex
                        val dragMod = Modifier
                            .zIndex(if (isDragging) 10f else 0f)
                            .graphicsLayer {
                                if (isDragging) {
                                    translationX = dragOffsetX
                                    scaleX = 1.12f
                                    scaleY = 1.12f
                                }
                            }
                            .pointerInput(mod.slotIndex) {
                                detectDragGesturesAfterLongPress(
                                    onDragStart = {
                                        haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                                        draggingSlotIndex = mod.slotIndex
                                        dragOffsetX = 0f
                                    },
                                    onDragEnd = {
                                        draggingSlotIndex = null
                                        dragOffsetX = 0f
                                    },
                                    onDragCancel = {
                                        draggingSlotIndex = null
                                        dragOffsetX = 0f
                                    },
                                    onDrag = { change, dragAmount ->
                                        change.consume()
                                        val curSlot = draggingSlotIndex ?: return@detectDragGesturesAfterLongPress
                                        dragOffsetX += dragAmount.x
                                        val threshold = modStridePx * 0.55f
                                        if (abs(dragOffsetX) >= threshold) {
                                            val list = latestActiveModules
                                            val visIdx = list.indexOfFirst { it.slotIndex == curSlot }
                                            if (visIdx >= 0) {
                                                val dir = if (dragOffsetX > 0f) 1 else -1
                                                val targetVisIdx = visIdx + dir
                                                if (targetVisIdx in list.indices) {
                                                    val targetSlot = list[targetVisIdx].slotIndex
                                                    engine.reorderModule(curSlot, targetSlot)
                                                    draggingSlotIndex = targetSlot
                                                    dragOffsetX -= dir * modStridePx
                                                }
                                            }
                                        }
                                    }
                                )
                            }
                        ModuleButton(
                            category = def.category,
                            label = def.shortName,
                            active = mod.active,
                            progress = mod.cycleProgress,
                            accent = if (isDragging) XColors.Orange else accent,
                            modifier = dragMod,
                            onClick = {
                                if (def.category == ModuleCategory.RIFT_DRIVE && !state.inAlienSpace) {
                                    engine.requestEnterAlienSpace()
                                } else {
                                    engine.toggleModule(mod.slotIndex)
                                }
                            }
                        )
                    }
                }
            }
        }
    }
    }
}

@Composable
private fun TacticalBracketsLayer(
    state: GameState,
    rendererProvider: () -> SpaceGLRenderer?
) {
    var projected by remember { mutableStateOf<List<ProjectedEntity>>(emptyList()) }
    var floatingTexts by remember { mutableStateOf<List<com.voidforge.game.render.ProjectedFloatingText>>(emptyList()) }
    LaunchedEffect(rendererProvider) {
        while (true) {
            delay(33L) // ~30 Hz battery-friendly bracket refresh instead of 60-120 Hz VSync recomposition
            val renderer = rendererProvider()
            val latest = renderer?.projectedEntities ?: emptyList()
            val changed = latest.size != projected.size || latest.indices.any { i ->
                val a = latest[i]; val b = projected[i]
                a.id != b.id || a.inFront != b.inFront || abs(a.screenX - b.screenX) > 0.75f || abs(a.screenY - b.screenY) > 0.75f
            }
            if (changed) {
                projected = latest
            }
            val latestFt = renderer?.projectedFloatingTexts ?: emptyList()
            if (latestFt.isNotEmpty() || floatingTexts.isNotEmpty()) {
                floatingTexts = latestFt
            }
        }
    }

    val labelPaint = remember {
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textSize = 20f
            typeface = Typeface.create(Typeface.DEFAULT, Typeface.BOLD)
        }
    }
    val subPaint = remember {
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textSize = 15.5f
        }
    }

    val entityMap = remember(state.entities) { state.entities.associateBy { it.id } }
    val floatPaint = remember {
        Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textAlign = Paint.Align.CENTER
            typeface = Typeface.create(Typeface.DEFAULT, Typeface.BOLD)
        }
    }

    Canvas(modifier = Modifier.fillMaxSize()) {
        // Subtle floating combat & mining numbers
        for (ft in floatingTexts) {
            val p = ft.progress
            val easeOut = 1f - (1f - p) * (1f - p)
            val alpha = (if (p < 0.15f) (p / 0.15f) else (1f - ((p - 0.35f) / 0.65f).coerceIn(0f, 1f))) * 0.88f
            if (alpha <= 0.02f) continue
            val rise = easeOut * (if (ft.isCrit) 52f else 40f)
            floatPaint.textSize = if (ft.isCrit) 26f else 21f
            val aInt = (alpha * 255f).toInt().coerceIn(0, 255)
            val sInt = (alpha * 0.82f * 255f).toInt().coerceIn(0, 255)
            drawContext.canvas.nativeCanvas.apply {
                floatPaint.color = android.graphics.Color.argb(sInt, 10, 10, 15)
                drawText(ft.text, ft.screenX + 1.5f, ft.screenY - rise + 1.5f, floatPaint)
                floatPaint.color = android.graphics.Color.argb(
                    aInt,
                    (ft.r * 255f).toInt().coerceIn(0, 255),
                    (ft.g * 255f).toInt().coerceIn(0, 255),
                    (ft.b * 255f).toInt().coerceIn(0, 255)
                )
                drawText(ft.text, ft.screenX, ft.screenY - rise, floatPaint)
            }
        }

        for (p in projected) {
            if (!p.inFront) continue
            val e = entityMap[p.id] ?: continue
            val isSelected = e.id == state.selectedEntityId
            val isLocked = e.id in state.lockedEntityIds

            val color = when (e.type) {
                EntityType.ASTEROID -> Color(e.oreType?.colorHex ?: 0xFFFAAD3F)
                EntityType.PIRATE_RAT -> XColors.Red
                EntityType.STATION -> XColors.Green
                EntityType.STARGATE -> XColors.Cyan
                EntityType.SENTRY_TURRET -> XColors.Cyan
                EntityType.WARP_BUBBLE -> XColors.BubblePink
                EntityType.STASH -> XColors.Cyan
                EntityType.MOON_NODE -> XColors.OrangeBright
                EntityType.SOV_BEACON -> XColors.Purple
                EntityType.RIFT_EXIT -> XColors.Purple
                else -> XColors.TextMuted
            }

            val cx = p.screenX
            val cy = p.screenY
            val sz = if (e.type == EntityType.STATION || e.type == EntityType.STARGATE) 17f else 11.5f

            // Subtle dark halo behind reticle so it stays sharp against bright nebulas
            drawCircle(
                color = Color(0x66060910),
                radius = sz + 4f,
                center = Offset(cx, cy)
            )

            when (e.type) {
                EntityType.PIRATE_RAT -> {
                    val path = Path().apply {
                        moveTo(cx, cy - sz)
                        lineTo(cx + sz, cy + sz * 0.72f)
                        lineTo(cx, cy + sz * 0.22f)
                        lineTo(cx - sz, cy + sz * 0.72f)
                        close()
                    }
                    drawPath(path, color.copy(alpha = 0.92f), style = Stroke(2.4f))
                }
                EntityType.STATION, EntityType.STARGATE -> {
                    drawRect(
                        color = color.copy(alpha = 0.90f),
                        topLeft = Offset(cx - sz, cy - sz),
                        size = Size(sz * 2, sz * 2),
                        style = Stroke(2.4f)
                    )
                    drawRect(
                        color = color.copy(alpha = 0.40f),
                        topLeft = Offset(cx - sz * 0.55f, cy - sz * 0.55f),
                        size = Size(sz * 1.1f, sz * 1.1f),
                        style = Stroke(1.4f)
                    )
                }
                else -> {
                    val path = Path().apply {
                        moveTo(cx, cy - sz)
                        lineTo(cx + sz, cy)
                        lineTo(cx, cy + sz)
                        lineTo(cx - sz, cy)
                        close()
                    }
                    drawPath(path, color.copy(alpha = 0.85f), style = Stroke(2.1f))
                }
            }

            // Crisp tactical corner brackets on selected or locked entities
            if (isSelected || isLocked) {
                val br = sz + 11f
                val corner = 9f
                val brCol = if (isLocked) XColors.Orange else Color.White
                val sw = if (isLocked) 3.2f else 2.2f
                drawLine(brCol, Offset(cx - br, cy - br), Offset(cx - br + corner, cy - br), sw)
                drawLine(brCol, Offset(cx - br, cy - br), Offset(cx - br, cy - br + corner), sw)
                drawLine(brCol, Offset(cx + br, cy - br), Offset(cx + br - corner, cy - br), sw)
                drawLine(brCol, Offset(cx + br, cy - br), Offset(cx + br, cy - br + corner), sw)
                drawLine(brCol, Offset(cx - br, cy + br), Offset(cx - br + corner, cy + br), sw)
                drawLine(brCol, Offset(cx - br, cy + br), Offset(cx - br, cy + br - corner), sw)
                drawLine(brCol, Offset(cx + br, cy + br), Offset(cx + br - corner, cy + br), sw)
                drawLine(brCol, Offset(cx + br, cy + br), Offset(cx + br, cy + br - corner), sw)
            }

            val showLabel = isSelected || isLocked ||
                e.type == EntityType.STATION || e.type == EntityType.STARGATE ||
                e.type == EntityType.PIRATE_RAT || e.type == EntityType.WARP_BUBBLE || e.type == EntityType.SOV_BEACON

            if (showLabel) {
                val distKm = (p.distWorld * 1.6f).toInt()
                val shortName = if (e.name.length > 22) e.name.take(20) + "…" else e.name
                val extra = if (e.scramStrength > 0) " • SCRAM" else ""
                val textW = labelPaint.measureText(shortName).coerceAtLeast(98f)
                val safeLeft = (size.width - 248.dp.toPx() - textW).coerceAtLeast(80f)
                val lx = (cx + sz + 14f).coerceIn(18f, safeLeft)
                val ly = cy.coerceIn(72f, size.height - 92f)

                drawRoundRect(
                    color = Color(0xCC080C14),
                    topLeft = Offset(lx - 10f, ly - 24f),
                    size = Size(textW + 20f, 48f),
                    cornerRadius = CornerRadius(9f, 9f)
                )
                drawRoundRect(
                    color = color.copy(alpha = 0.42f),
                    topLeft = Offset(lx - 10f, ly - 24f),
                    size = Size(textW + 20f, 48f),
                    cornerRadius = CornerRadius(9f, 9f),
                    style = Stroke(1.3f)
                )
                // Left colored tactical bar inside floating tag
                drawLine(
                    color = color,
                    start = Offset(lx - 5f, ly - 17f),
                    end = Offset(lx - 5f, ly + 17f),
                    strokeWidth = 3f,
                    cap = StrokeCap.Round
                )
                labelPaint.color = android.graphics.Color.argb(
                    248,
                    (color.red * 255).toInt(),
                    (color.green * 255).toInt(),
                    (color.blue * 255).toInt()
                )
                subPaint.color = android.graphics.Color.argb(220, 214, 220, 232)
                drawContext.canvas.nativeCanvas.drawText(shortName, lx + 2f, ly - 3f, labelPaint)
                drawContext.canvas.nativeCanvas.drawText("${distKm}km$extra", lx + 2f, ly + 17f, subPaint)
            }
        }
    }
}

@Composable
private fun TravelBanner(
    title: String,
    subtitle: String,
    progress: Float,
    accent: Color,
    bg: Color,
    actionLabel: String? = null,
    onAction: (() -> Unit)? = null
) {
    TacticalGlassSurface(
        cornerRadius = 11.dp,
        accentColor = accent,
        backgroundBrush = Brush.verticalGradient(listOf(bg.copy(alpha = 0.92f), XColors.GlassBottom)),
        modifier = Modifier.widthIn(min = 220.dp, max = 310.dp)
    ) {
        Column(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(4.dp)
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = title,
                        color = accent,
                        fontSize = 9.5.sp,
                        fontWeight = FontWeight.ExtraBold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        style = TnumStyle
                    )
                    Text(
                        text = subtitle,
                        color = XColors.TextPrimary,
                        fontSize = 8.5.sp,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
                if (actionLabel != null && onAction != null) {
                    HudPillButton(actionLabel, XColors.RedTint, XColors.Red, XColors.Red, onClick = onAction)
                }
            }
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(4.dp)
                    .clip(RoundedCornerShape(2.dp))
                    .background(Color(0xFF080B10))
            ) {
                Box(
                    modifier = Modifier
                        .fillMaxHeight()
                        .fillMaxWidth(progress.coerceIn(0.02f, 1f))
                        .background(
                            Brush.horizontalGradient(listOf(accent.copy(alpha = 0.65f), accent))
                        )
                )
            }
        }
    }
}

@Composable
private fun NeoComItem(
    icon: ImageVector,
    label: String,
    accent: Color,
    showDot: Boolean = false,
    glow: Boolean = false,
    onClick: () -> Unit
) {
    val glowAlpha = if (glow) {
        val transition = rememberInfiniteTransition(label = "neocomGlow_$label")
        transition.animateFloat(
            initialValue = 0.32f,
            targetValue = 0.95f,
            animationSpec = infiniteRepeatable(
                animation = tween(durationMillis = 850, easing = FastOutSlowInEasing),
                repeatMode = RepeatMode.Reverse
            ),
            label = "neocomGlowAlpha_$label"
        ).value
    } else 0f

    Box(
        modifier = Modifier
            .width(46.dp)
            .clip(RoundedCornerShape(7.dp))
            .background(if (glow) accent.copy(alpha = 0.14f + 0.14f * glowAlpha) else Color(0x66161C2B))
            .border(
                width = if (glow) 1.3.dp else 0.8.dp,
                color = if (glow) accent.copy(alpha = glowAlpha) else Color(0x1EFFFFFF),
                shape = RoundedCornerShape(7.dp)
            )
            .clickable { onClick() }
            .padding(horizontal = 2.dp, vertical = 3.dp),
        contentAlignment = Alignment.Center
    ) {
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(1.5.dp)) {
            Box(
                modifier = Modifier
                    .size(20.dp)
                    .clip(CircleShape)
                    .background(accent.copy(alpha = 0.14f)),
                contentAlignment = Alignment.Center
            ) {
                Icon(icon, contentDescription = label, tint = accent, modifier = Modifier.size(12.dp))
                if (showDot) {
                    Box(
                        modifier = Modifier
                            .size(5.dp)
                            .clip(CircleShape)
                            .background(XColors.Green)
                            .align(Alignment.TopEnd)
                    )
                }
            }
            Text(
                text = label,
                color = XColors.TextMuted,
                fontSize = 6.2.sp,
                fontWeight = FontWeight.ExtraBold,
                letterSpacing = 0.2.sp,
                maxLines = 1,
                softWrap = false,
                overflow = TextOverflow.Ellipsis
            )
        }
    }
}

@Composable
private fun ShipStatusWheel(
    state: GameState,
    modifier: Modifier = Modifier,
    onBurnForward: () -> Unit,
    onStop: () -> Unit
) {
    val shieldFrac = (state.shield / state.maxShield.coerceAtLeast(1f)).coerceIn(0f, 1f)
    val armorFrac = (state.armor / state.maxArmor.coerceAtLeast(1f)).coerceIn(0f, 1f)
    val hullFrac = (state.hull / state.maxHull.coerceAtLeast(1f)).coerceIn(0f, 1f)
    val capFrac = (state.capacitor / state.maxCapacitor.coerceAtLeast(1f)).coerceIn(0f, 1f)
    val oreFrac = (state.oreHoldUsedM3() / state.oreHoldCapacityM3().coerceAtLeast(1.0)).toFloat().coerceIn(0f, 1f)

    TacticalGlassSurface(
        cornerRadius = 15.dp,
        accentColor = if (state.flightMode == FlightMode.WARPING) XColors.Cyan else XColors.Orange,
        topGlowAlpha = 0.42f,
        showCornerTicks = true,
        modifier = modifier
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            // Concentric Radial Shield / Armor / Hull Gauge + STOP Core & FWD Button
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(4.dp)
            ) {
                Box(
                    modifier = Modifier
                        .size(56.dp)
                        .clickable { onStop() },
                    contentAlignment = Alignment.Center
                ) {
                Canvas(modifier = Modifier.fillMaxSize()) {
                    val strokeW = 3.5.dp.toPx()
                    val rOuter = size.width * 0.5f

                    // Subtle outer compass ticks
                    for (t in 0..8) {
                        val a = Math.toRadians(145.0 + t * (250.0 / 8.0))
                        val ca = cos(a).toFloat(); val sa = sin(a).toFloat()
                        drawLine(
                            color = Color(0x36FFFFFF),
                            start = Offset(rOuter + ca * (rOuter - 1f), rOuter + sa * (rOuter - 1f)),
                            end = Offset(rOuter + ca * (rOuter + 2.5f), rOuter + sa * (rOuter + 2.5f)),
                            strokeWidth = 1.2f
                        )
                    }

                    // Shield Arc (Cyan + soft glow)
                    drawArc(Color(0xFF141B29), 145f, 250f, false, style = Stroke(strokeW, cap = StrokeCap.Round))
                    drawArc(XColors.Cyan.copy(alpha = 0.25f), 145f, 250f * shieldFrac, false, style = Stroke(strokeW * 2.1f, cap = StrokeCap.Round))
                    drawArc(XColors.Cyan, 145f, 250f * shieldFrac, false, style = Stroke(strokeW, cap = StrokeCap.Round))

                    // Armor Arc (Amber + soft glow)
                    val pad1 = 5.2.dp.toPx()
                    drawArc(
                        Color(0xFF141B29), 145f, 250f, false,
                        topLeft = Offset(pad1, pad1),
                        size = Size(size.width - pad1 * 2, size.height - pad1 * 2),
                        style = Stroke(strokeW, cap = StrokeCap.Round)
                    )
                    drawArc(
                        XColors.Amber.copy(alpha = 0.22f), 145f, 250f * armorFrac, false,
                        topLeft = Offset(pad1, pad1),
                        size = Size(size.width - pad1 * 2, size.height - pad1 * 2),
                        style = Stroke(strokeW * 1.9f, cap = StrokeCap.Round)
                    )
                    drawArc(
                        XColors.Amber, 145f, 250f * armorFrac, false,
                        topLeft = Offset(pad1, pad1),
                        size = Size(size.width - pad1 * 2, size.height - pad1 * 2),
                        style = Stroke(strokeW, cap = StrokeCap.Round)
                    )

                    // Hull Arc (Red)
                    val pad2 = 10.4.dp.toPx()
                    drawArc(
                        Color(0xFF141B29), 145f, 250f, false,
                        topLeft = Offset(pad2, pad2),
                        size = Size(size.width - pad2 * 2, size.height - pad2 * 2),
                        style = Stroke(strokeW, cap = StrokeCap.Round)
                    )
                    drawArc(
                        XColors.Red, 145f, 250f * hullFrac, false,
                        topLeft = Offset(pad2, pad2),
                        size = Size(size.width - pad2 * 2, size.height - pad2 * 2),
                        style = Stroke(strokeW, cap = StrokeCap.Round)
                    )
                }
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(
                        text = "${(capFrac * 100).toInt()}%",
                        color = XColors.OrangeBright,
                        fontSize = 8.5.sp,
                        fontWeight = FontWeight.ExtraBold,
                        style = TnumStyle
                    )
                    Text(
                        text = "STOP",
                        color = XColors.TextMuted,
                        fontSize = 6.sp,
                        fontWeight = FontWeight.ExtraBold,
                        letterSpacing = 0.5.sp
                    )
                }
            }

            Box(
                modifier = Modifier
                    .clip(RoundedCornerShape(6.dp))
                    .background(if (state.flightMode == FlightMode.MANUAL_FORWARD) XColors.OrangeTint else Color(0x80181D2B))
                    .border(1.dp, if (state.flightMode == FlightMode.MANUAL_FORWARD) XColors.OrangeBright else Color(0x28FFFFFF), RoundedCornerShape(6.dp))
                    .clickable { onBurnForward() }
                    .padding(horizontal = 6.dp, vertical = 5.dp),
                contentAlignment = Alignment.Center
            ) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Icon(
                        Icons.Rounded.RocketLaunch,
                        contentDescription = "Burn Forward",
                        tint = if (state.flightMode == FlightMode.MANUAL_FORWARD) XColors.OrangeBright else XColors.TextPrimary,
                        modifier = Modifier.size(14.dp)
                    )
                    Text(
                        text = "FWD",
                        color = if (state.flightMode == FlightMode.MANUAL_FORWARD) XColors.OrangeBright else XColors.TextPrimary,
                        fontSize = 7.sp,
                        fontWeight = FontWeight.ExtraBold,
                        letterSpacing = 0.4.sp
                    )
                }
            }
        }

            Column(verticalArrangement = Arrangement.spacedBy(2.5.dp)) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(5.dp)
                ) {
                    Text(
                        text = state.activeShip.name,
                        color = XColors.TextPrimary,
                        fontSize = 10.sp,
                        fontWeight = FontWeight.ExtraBold
                    )
                    Text(
                        text = state.activeShip.shipClass.label.uppercase(),
                        color = XColors.OrangeBright,
                        fontSize = 6.8.sp,
                        fontWeight = FontWeight.Bold,
                        letterSpacing = 0.4.sp,
                        modifier = Modifier
                            .background(XColors.OrangeTint, RoundedCornerShape(4.dp))
                            .border(0.8.dp, XColors.Orange.copy(alpha = 0.5f), RoundedCornerShape(4.dp))
                            .padding(horizontal = 4.dp, vertical = 0.5.dp)
                    )
                }
                val speedText = if (state.flightMode == FlightMode.WARPING) {
                    "${String.format("%.1f", state.warpCurrentSpeedAu)} AU/s"
                } else {
                    "${state.shipSpeedMs.toInt()} m/s"
                }
                val modeColor = when (state.flightMode) {
                    FlightMode.WARPING, FlightMode.JUMPING -> XColors.Cyan
                    FlightMode.ORBIT, FlightMode.APPROACH -> XColors.Green
                    FlightMode.ALIGNING -> XColors.OrangeBright
                    else -> XColors.TextMuted
                }
                Text(
                    text = "$speedText • ${state.flightMode.name}",
                    color = modeColor,
                    fontSize = 8.sp,
                    fontWeight = FontWeight.Bold,
                    style = TnumStyle
                )
                // Luminous 10-cell Capacitor Energy Bar
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(2.dp)
                ) {
                    Text("CAP", color = XColors.Orange, fontSize = 7.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.4.sp)
                    val litCells = (capFrac * 10f).toInt()
                    for (c in 0 until 10) {
                        val lit = c < litCells
                        Box(
                            modifier = Modifier
                                .width(6.dp)
                                .height(4.dp)
                                .clip(RoundedCornerShape(1.5.dp))
                                .background(
                                    if (lit) {
                                        Brush.verticalGradient(listOf(XColors.Gold, XColors.Orange))
                                    } else {
                                        Brush.verticalGradient(listOf(Color(0xFF141925), Color(0xFF0E121B)))
                                    }
                                )
                        )
                    }
                }
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(5.dp)
                ) {
                    Text("ORE", color = XColors.OrangeBright, fontSize = 7.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.4.sp)
                    Box(
                        modifier = Modifier
                            .width(66.dp)
                            .height(4.5.dp)
                            .clip(RoundedCornerShape(3.dp))
                            .background(Color(0xFF0D111A))
                            .border(0.5.dp, Color(0x22FFFFFF), RoundedCornerShape(3.dp))
                    ) {
                        val barCol = if (oreFrac > 0.9f) XColors.Red else XColors.Orange
                        if (oreFrac > 0.005f) {
                            Box(
                                modifier = Modifier
                                    .fillMaxHeight()
                                    .fillMaxWidth(oreFrac)
                                    .background(Brush.horizontalGradient(listOf(barCol.copy(alpha = 0.7f), barCol)))
                            )
                        }
                    }
                    Text(
                        text = "${state.oreHoldUsedM3().toInt()}/${state.oreHoldCapacityM3().toInt()}m³",
                        color = XColors.TextMuted,
                        fontSize = 7.sp,
                        style = TnumStyle
                    )
                }
            }
        }
    }
}

@Composable
private fun ModuleButton(
    icon: ImageVector? = null,
    category: ModuleCategory? = null,
    label: String,
    active: Boolean,
    progress: Float,
    accent: Color,
    modifier: Modifier = Modifier,
    onClick: () -> Unit
) {
    Box(
        modifier = modifier
            .size(44.dp)
            .clip(CircleShape)
            .background(
                if (active) {
                    Brush.radialGradient(listOf(accent.copy(alpha = 0.34f), Color(0xCC0A0E17)))
                } else {
                    Brush.radialGradient(listOf(Color(0xCC131926), Color(0xDD080B12)))
                }
            )
            .clickable { onClick() },
        contentAlignment = Alignment.Center
    ) {
        Canvas(modifier = Modifier.fillMaxSize()) {
            val sw = 2.6.dp.toPx()
            val inset = 2.dp.toPx()
            val arcSize = Size(size.width - inset * 2, size.height - inset * 2)
            val topLeft = Offset(inset, inset)

            // Outer ambient glow ring when active
            if (active) {
                drawCircle(
                    color = accent.copy(alpha = 0.22f),
                    radius = size.width * 0.48f,
                    style = Stroke(4.dp.toPx())
                )
            }
            drawArc(
                color = if (active) accent.copy(alpha = 0.32f) else Color(0x30FFFFFF),
                startAngle = 0f,
                sweepAngle = 360f,
                useCenter = false,
                topLeft = topLeft,
                size = arcSize,
                style = Stroke(sw)
            )
            if (active) {
                val sweep = 360f * progress.coerceIn(0.08f, 1f)
                drawArc(
                    color = accent,
                    startAngle = -90f,
                    sweepAngle = sweep,
                    useCenter = false,
                    topLeft = topLeft,
                    size = arcSize,
                    style = Stroke(sw, cap = StrokeCap.Round)
                )
                // Bright leading head pip
                val endRad = Math.toRadians((-90f + sweep).toDouble())
                val r = arcSize.width * 0.5f
                val cx = size.width * 0.5f + cos(endRad).toFloat() * r
                val cy = size.height * 0.5f + sin(endRad).toFloat() * r
                drawCircle(Color.White, radius = 2.dp.toPx(), center = Offset(cx, cy))
            }
        }
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            val iconTint = if (active) accent else XColors.TextMuted
            if (category != null) {
                ModuleVectorIcon(
                    category = category,
                    tint = iconTint,
                    modifier = Modifier.size(16.dp)
                )
            } else if (icon != null) {
                Icon(
                    imageVector = icon,
                    contentDescription = label,
                    tint = iconTint,
                    modifier = Modifier.size(14.5.dp)
                )
            }
            Text(
                text = label,
                color = if (active) XColors.TextPrimary else XColors.TextSubtle,
                fontSize = 6.8.sp,
                fontWeight = FontWeight.ExtraBold,
                letterSpacing = 0.3.sp
            )
        }
    }
}

@Composable
private fun LockedTargetMedallion(
    entity: SpaceEntity,
    selected: Boolean,
    onSelect: () -> Unit,
    onUnlock: () -> Unit
) {
    val maxTotalHp = entity.maxShield + entity.maxArmor + entity.maxHull
    val ringFrac: Float
    val ringColor: Color
    val statText: String
    val statColor: Color

    when {
        maxTotalHp > 0f && entity.type != EntityType.ASTEROID -> {
            val curHp = entity.shield + entity.armor + entity.hull
            ringFrac = (curHp / maxTotalHp).coerceIn(0f, 1f)
            ringColor = when {
                entity.shield > 0.5f -> XColors.Cyan
                entity.armor > 0.5f -> XColors.Amber
                else -> XColors.Red
            }
            val pct = (ringFrac * 100f).toInt()
            statText = if (entity.scramStrength > 0) "$pct% SCRAM" else "$pct%"
            statColor = if (entity.type == EntityType.PIRATE_RAT) XColors.Red else XColors.Cyan
        }
        entity.type == EntityType.ASTEROID && entity.maxUnits > 0 -> {
            ringFrac = (entity.remainingUnits.toFloat() / entity.maxUnits.toFloat()).coerceIn(0f, 1f)
            ringColor = Color(entity.oreType?.colorHex ?: 0xFFFAAD3F)
            statText = "${entity.remainingUnits} u"
            statColor = ringColor
        }
        entity.crackProgress > 0f -> {
            ringFrac = entity.crackProgress.coerceIn(0f, 1f)
            ringColor = XColors.Cyan
            statText = "${(ringFrac * 100f).toInt()}%"
            statColor = XColors.Cyan
        }
        else -> {
            ringFrac = 1f
            ringColor = XColors.Cyan
            statText = ""
            statColor = XColors.TextMuted
        }
    }

    Column(
        horizontalAlignment = Alignment.CenterHorizontally,
        modifier = Modifier
            .width(64.dp)
            .clickable { onSelect() }
    ) {
        Box(
            modifier = Modifier.size(56.dp),
            contentAlignment = Alignment.Center
        ) {
            Canvas(modifier = Modifier.size(52.dp)) {
                val cx = size.width * 0.5f
                val cy = size.height * 0.5f
                val center = Offset(cx, cy)
                val ringStroke = 3.6.dp.toPx()
                val ringR = size.minDimension * 0.5f - ringStroke * 0.5f
                val innerR = ringR - ringStroke * 0.6f

                // Selected outer halo
                if (selected) {
                    drawCircle(
                        color = XColors.Orange.copy(alpha = 0.22f),
                        radius = size.minDimension * 0.5f + 2.dp.toPx(),
                        center = center
                    )
                    drawCircle(
                        color = XColors.Orange,
                        radius = size.minDimension * 0.5f + 1.5.dp.toPx(),
                        center = center,
                        style = Stroke(1.6.dp.toPx())
                    )
                }

                // Dark round medallion interior
                drawCircle(
                    color = if (selected) Color(0xEB1E242C) else Color(0xE6141418),
                    radius = innerR,
                    center = center
                )
                drawCircle(
                    color = Color.White.copy(alpha = 0.22f),
                    radius = innerR - 0.5.dp.toPx(),
                    center = center,
                    style = Stroke(0.8.dp.toPx())
                )

                // Outer-edge life / ore bar track
                drawCircle(
                    color = Color(0xAA1F1F26),
                    radius = ringR,
                    center = center,
                    style = Stroke(ringStroke)
                )

                // Outer-edge life / ore progress arc (12 o'clock clockwise)
                if (ringFrac > 0.005f) {
                    val arcInset = ringStroke * 0.5f
                    drawArc(
                        color = ringColor,
                        startAngle = -90f,
                        sweepAngle = 360f * ringFrac,
                        useCenter = false,
                        topLeft = Offset(arcInset, arcInset),
                        size = Size(size.width - arcInset * 2f, size.height - arcInset * 2f),
                        style = Stroke(width = ringStroke, cap = StrokeCap.Round)
                    )
                }

                // Draw locked ship / ore / entity icon inside the circle
                val r = innerR * 0.64f
                when (entity.type) {
                    EntityType.ASTEROID -> {
                        val oreCol = Color(entity.oreType?.colorHex ?: 0xFFFAAD3F)
                        val lightCol = Color(
                            red = (oreCol.red * 1.32f + 0.12f).coerceAtMost(1f),
                            green = (oreCol.green * 1.32f + 0.12f).coerceAtMost(1f),
                            blue = (oreCol.blue * 1.32f + 0.12f).coerceAtMost(1f),
                            alpha = 1f
                        )
                        val darkCol = Color(
                            red = oreCol.red * 0.55f,
                            green = oreCol.green * 0.55f,
                            blue = oreCol.blue * 0.55f,
                            alpha = 1f
                        )
                        val isIce = entity.oreType == OreType.ICE_GLACIER ||
                            entity.oreType == OreType.ICE_CLEARICING ||
                            entity.oreType == OreType.ICE_BLUE_GLAZE ||
                            entity.oreType == OreType.ICE_DARK_GLAZE
                        if (isIce) {
                            val mainShard = Path().apply {
                                moveTo(cx, cy - r * 0.95f)
                                lineTo(cx - r * 0.45f, cy + r * 0.45f)
                                lineTo(cx + r * 0.45f, cy + r * 0.45f)
                                close()
                            }
                            drawPath(mainShard, oreCol)
                            val litShard = Path().apply {
                                moveTo(cx, cy - r * 0.95f)
                                lineTo(cx - r * 0.45f, cy + r * 0.45f)
                                lineTo(cx, cy + r * 0.25f)
                                close()
                            }
                            drawPath(litShard, lightCol)
                            val leftShard = Path().apply {
                                moveTo(cx - r * 0.68f, cy - r * 0.25f)
                                lineTo(cx - r * 0.82f, cy + r * 0.68f)
                                lineTo(cx - r * 0.12f, cy + r * 0.68f)
                                close()
                            }
                            drawPath(leftShard, darkCol)
                            val rightShard = Path().apply {
                                moveTo(cx + r * 0.65f, cy - r * 0.18f)
                                lineTo(cx + r * 0.15f, cy + r * 0.68f)
                                lineTo(cx + r * 0.85f, cy + r * 0.62f)
                                close()
                            }
                            drawPath(rightShard, lightCol)
                        } else {
                            val rock = Path().apply {
                                moveTo(cx - r * 0.15f, cy - r * 0.88f)
                                lineTo(cx + r * 0.62f, cy - r * 0.55f)
                                lineTo(cx + r * 0.88f, cy + r * 0.12f)
                                lineTo(cx + r * 0.42f, cy + r * 0.82f)
                                lineTo(cx - r * 0.48f, cy + r * 0.74f)
                                lineTo(cx - r * 0.86f, cy + r * 0.08f)
                                lineTo(cx - r * 0.62f, cy - r * 0.58f)
                                close()
                            }
                            drawPath(rock, oreCol)
                            val litFacet = Path().apply {
                                moveTo(cx - r * 0.15f, cy - r * 0.88f)
                                lineTo(cx - r * 0.62f, cy - r * 0.58f)
                                lineTo(cx - r * 0.05f, cy - r * 0.05f)
                                lineTo(cx + r * 0.62f, cy - r * 0.55f)
                                close()
                            }
                            drawPath(litFacet, lightCol)
                            val darkFacet = Path().apply {
                                moveTo(cx + r * 0.88f, cy + r * 0.12f)
                                lineTo(cx + r * 0.42f, cy + r * 0.82f)
                                lineTo(cx - r * 0.48f, cy + r * 0.74f)
                                lineTo(cx + r * 0.05f, cy + r * 0.15f)
                                close()
                            }
                            drawPath(darkFacet, darkCol)
                            drawCircle(Color.White.copy(alpha = 0.85f), r * 0.11f, Offset(cx + r * 0.22f, cy - r * 0.28f))
                            drawCircle(Color.White.copy(alpha = 0.65f), r * 0.09f, Offset(cx - r * 0.30f, cy + r * 0.18f))
                        }
                    }
                    EntityType.PIRATE_RAT, EntityType.NPC_MINER, EntityType.NPC_ALLY, EntityType.NPC_TRAFFIC -> {
                        val hullCol = when (entity.type) {
                            EntityType.PIRATE_RAT -> when {
                                entity.isAlien -> Color(0xFF44FF88)
                                entity.isGanker -> Color(0xFFFF2222)
                                else -> Color(0xFFF04A4A)
                            }
                            EntityType.NPC_MINER -> Color(0xFFFAB83F)
                            EntityType.NPC_ALLY -> XColors.Cyan
                            else -> Color(0xFF94A8B8)
                        }
                        val accentCol = if (entity.type == EntityType.PIRATE_RAT) Color(0xFFFF9999) else Color.White
                        val glowCol = if (entity.type == EntityType.PIRATE_RAT) Color(0xFFFF8020) else Color(0xFF40D8FF)

                        when {
                            entity.isDreadnought -> {
                                val hull = Path().apply {
                                    moveTo(cx, cy - r * 0.96f)
                                    lineTo(cx - r * 0.78f, cy + r * 0.45f)
                                    lineTo(cx + r * 0.78f, cy + r * 0.45f)
                                    close()
                                }
                                drawPath(hull, hullCol)
                                drawRect(hullCol, Offset(cx - r * 0.56f, cy + r * 0.25f), Size(r * 1.12f, r * 0.50f))
                                drawLine(accentCol, Offset(cx, cy - r * 0.75f), Offset(cx, cy + r * 0.55f), 1.5.dp.toPx())
                                drawCircle(glowCol, r * 0.13f, Offset(cx - r * 0.30f, cy + r * 0.78f))
                                drawCircle(glowCol, r * 0.13f, Offset(cx + r * 0.30f, cy + r * 0.78f))
                            }
                            entity.isAlien -> {
                                val leftProng = Path().apply {
                                    moveTo(cx - r * 0.42f, cy - r * 0.92f)
                                    lineTo(cx - r * 0.72f, cy + r * 0.52f)
                                    lineTo(cx, cy + r * 0.18f)
                                    close()
                                }
                                val rightProng = Path().apply {
                                    moveTo(cx + r * 0.42f, cy - r * 0.92f)
                                    lineTo(cx + r * 0.72f, cy + r * 0.52f)
                                    lineTo(cx, cy + r * 0.18f)
                                    close()
                                }
                                drawPath(leftProng, hullCol)
                                drawPath(rightProng, hullCol)
                                drawCircle(accentCol, r * 0.22f, Offset(cx, cy + r * 0.28f))
                            }
                            else -> {
                                val fuselage = Path().apply {
                                    moveTo(cx, cy - r * 0.95f)
                                    lineTo(cx - r * 0.34f, cy + r * 0.55f)
                                    lineTo(cx + r * 0.34f, cy + r * 0.55f)
                                    close()
                                }
                                val leftWing = Path().apply {
                                    moveTo(cx - r * 0.22f, cy - r * 0.10f)
                                    lineTo(cx - r * 0.85f, cy + r * 0.62f)
                                    lineTo(cx - r * 0.22f, cy + r * 0.45f)
                                    close()
                                }
                                val rightWing = Path().apply {
                                    moveTo(cx + r * 0.22f, cy - r * 0.10f)
                                    lineTo(cx + r * 0.85f, cy + r * 0.62f)
                                    lineTo(cx + r * 0.22f, cy + r * 0.45f)
                                    close()
                                }
                                val cockpit = Path().apply {
                                    moveTo(cx, cy - r * 0.42f)
                                    lineTo(cx - r * 0.12f, cy - r * 0.05f)
                                    lineTo(cx + r * 0.12f, cy - r * 0.05f)
                                    close()
                                }
                                drawPath(fuselage, hullCol)
                                drawPath(leftWing, hullCol)
                                drawPath(rightWing, hullCol)
                                drawPath(cockpit, accentCol)
                                drawCircle(glowCol, r * 0.14f, Offset(cx, cy + r * 0.66f))
                            }
                        }
                    }
                    EntityType.WARP_BUBBLE -> {
                        drawCircle(XColors.BubblePink, r * 0.78f, center, style = Stroke(1.6.dp.toPx()))
                        drawCircle(XColors.BubblePink.copy(alpha = 0.65f), r * 0.44f, center, style = Stroke(1.1.dp.toPx()))
                        drawCircle(Color.White, r * 0.16f, center)
                    }
                    EntityType.WRECK -> {
                        drawLine(Color(0xFFAA9988), Offset(cx - r * 0.6f, cy - r * 0.5f), Offset(cx + r * 0.6f, cy + r * 0.5f), 2.dp.toPx())
                        drawLine(Color(0xFF887766), Offset(cx + r * 0.5f, cy - r * 0.55f), Offset(cx - r * 0.45f, cy + r * 0.55f), 1.8.dp.toPx())
                        drawCircle(XColors.Amber, r * 0.16f, center)
                    }
                    EntityType.STASH -> {
                        drawRect(XColors.Cyan, Offset(cx - r * 0.52f, cy - r * 0.45f), Size(r * 1.04f, r * 0.90f))
                        drawLine(Color(0xFF141418), Offset(cx - r * 0.52f, cy), Offset(cx + r * 0.52f, cy), 1.6.dp.toPx())
                        drawCircle(Color.White, r * 0.14f, center)
                    }
                    EntityType.STARGATE, EntityType.RIFT_EXIT -> {
                        drawCircle(XColors.Cyan, r * 0.72f, center, style = Stroke(2.dp.toPx()))
                        drawCircle(XColors.Cyan.copy(alpha = 0.35f), r * 0.34f, center)
                    }
                    else -> {
                        val diamond = Path().apply {
                            moveTo(cx, cy - r * 0.78f)
                            lineTo(cx + r * 0.78f, cy)
                            lineTo(cx, cy + r * 0.78f)
                            lineTo(cx - r * 0.78f, cy)
                            close()
                        }
                        drawPath(diamond, XColors.Orange)
                        drawCircle(Color.White, r * 0.22f, center)
                    }
                }
            }

            // Small X button in top-right corner to untarget
            Box(
                modifier = Modifier
                    .align(Alignment.TopEnd)
                    .size(18.dp)
                    .clip(CircleShape)
                    .background(Color(0xF018181E))
                    .border(1.dp, Color(0xBB666677), CircleShape)
                    .clickable { onUnlock() },
                contentAlignment = Alignment.Center
            ) {
                Text(
                    text = "✕",
                    color = XColors.TextPrimary,
                    fontSize = 9.sp,
                    fontWeight = FontWeight.Bold
                )
            }
        }

        Text(
            text = entity.name,
            color = if (selected) Color.White else XColors.TextPrimary,
            fontSize = 8.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
        )
        if (statText.isNotEmpty()) {
            Text(
                text = statText,
                color = statColor,
                fontSize = 7.5.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                style = TnumStyle
            )
        }
    }
}

@Composable
private fun OverviewEntityRow(
    entity: SpaceEntity,
    distKm: Float,
    isSelected: Boolean,
    isLocked: Boolean,
    onClick: () -> Unit
) {
    val (dotColor, icon) = when (entity.type) {
        EntityType.ASTEROID -> Color(entity.oreType?.colorHex ?: 0xFFFAAD3F) to Icons.Rounded.Hexagon
        EntityType.PIRATE_RAT -> XColors.Red to Icons.Rounded.Warning
        EntityType.WRECK -> XColors.TextMuted to Icons.Rounded.BuildCircle
        EntityType.STASH -> XColors.Cyan to Icons.Rounded.Inventory
        EntityType.MOON_NODE -> XColors.OrangeBright to Icons.Rounded.Brightness3
        EntityType.SOV_BEACON -> XColors.Purple to Icons.Rounded.Flag
        EntityType.STATION -> XColors.Green to Icons.Rounded.HomeWork
        EntityType.STARGATE -> XColors.Cyan to Icons.Rounded.TripOrigin
        EntityType.SENTRY_TURRET -> XColors.Cyan to Icons.Rounded.Security
        EntityType.WARP_BUBBLE -> XColors.BubblePink to Icons.Rounded.BlurCircular
        EntityType.RIFT_EXIT -> XColors.Purple to Icons.Rounded.Cyclone
        EntityType.LANDMARK -> XColors.Cyan to Icons.Rounded.TripOrigin
        EntityType.NPC_MINER -> XColors.OrangeBright to Icons.Rounded.PrecisionManufacturing
        EntityType.NPC_ALLY -> XColors.Green to Icons.Rounded.Shield
        EntityType.NPC_TRAFFIC -> XColors.Cyan to Icons.Rounded.LocalShipping
    }
    val gankFlashOn = entity.isGanker && ((System.currentTimeMillis() / 220L) % 2L == 0L)
    val rowBg = when {
        entity.isGanker && gankFlashOn -> Color(0x88DC2626)
        entity.isGanker -> Color(0x44991B1B)
        isSelected -> XColors.OrangeTint.copy(alpha = 0.90f)
        else -> Color(0x8A151B28)
    }
    val effectiveDotColor = if (entity.isGanker) (if (gankFlashOn) Color(0xFFFF2222) else Color(0xFFCC1111)) else dotColor
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(7.dp))
            .background(rowBg)
            .border(
                width = 1.dp,
                color = if (entity.isGanker) Color(0xCCFF2222) else if (isLocked) XColors.Orange else if (isSelected) XColors.Orange.copy(alpha = 0.55f) else Color(0x16FFFFFF),
                shape = RoundedCornerShape(7.dp)
            )
            .clickable { onClick() }
            .padding(start = 5.dp, end = 7.dp, top = 4.5.dp, bottom = 4.5.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(5.dp)
    ) {
        // Colored tactical edge bar
        Box(
            modifier = Modifier
                .width(2.5.dp)
                .height(20.dp)
                .clip(RoundedCornerShape(2.dp))
                .background(effectiveDotColor)
        )
        Icon(icon, contentDescription = null, tint = effectiveDotColor, modifier = Modifier.size(13.dp))
        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(1.dp)) {
            val rolePrefix = if (entity.type == EntityType.PIRATE_RAT && entity.roleTag.isNotEmpty()) "[${entity.roleTag}] " else ""
            val ewarSuffix = buildString {
                if (entity.ecmJammedTimer > 0f) append(" [JAM]")
                if (entity.targetPaintedTimer > 0f) append(" [PNT]")
                if (entity.sensorDisruptedTimer > 0f) append(" [DSR]")
            }
            Text(
                text = "$rolePrefix${entity.name}$ewarSuffix",
                color = if (entity.isGanker) effectiveDotColor else XColors.TextPrimary,
                fontSize = 9.5.sp,
                fontWeight = if (isSelected) FontWeight.ExtraBold else FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            val sub = when (entity.type) {
                EntityType.ASTEROID -> "${entity.remainingUnits}u • ${formatCr(entity.oreType?.basePrice ?: 0L)}/u"
                EntityType.PIRATE_RAT -> "Bounty ${formatCr(entity.bountyCr)}${if (entity.scramStrength > 0) " • SCRAM" else ""}"
                EntityType.WRECK -> "Lootable Wreck"
                EntityType.STASH -> "Decrypt ${(entity.crackProgress * 100).toInt()}%"
                EntityType.SOV_BEACON -> "Capture ${(entity.crackProgress * 100).toInt()}%"
                EntityType.STATION -> "Starport Safe Tether"
                EntityType.WARP_BUBBLE -> "Blocks Warp (${(entity.bubbleRadius * 1.6f).toInt()}km)"
                EntityType.SENTRY_TURRET -> "Defense Sentry"
                else -> entity.type.name
            }
            Text(
                text = sub,
                color = if (entity.scramStrength > 0 || entity.type == EntityType.WARP_BUBBLE) XColors.Red else XColors.TextSubtle,
                fontSize = 7.8.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            if (entity.type == EntityType.PIRATE_RAT || entity.type == EntityType.WARP_BUBBLE) {
                val hpFrac = ((entity.shield + entity.armor + entity.hull) /
                    (entity.maxShield + entity.maxArmor + entity.maxHull).coerceAtLeast(1f)).coerceIn(0f, 1f)
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(2.5.dp)
                        .clip(RoundedCornerShape(2.dp))
                        .background(Color(0xFF0A0D14))
                ) {
                    Box(
                        modifier = Modifier
                            .fillMaxHeight()
                            .fillMaxWidth(hpFrac)
                            .background(if (entity.type == EntityType.WARP_BUBBLE) XColors.BubblePink else XColors.Red)
                    )
                }
            }
        }
        Text(
            text = "${distKm.toInt()}km",
            color = XColors.TextMuted,
            fontSize = 8.5.sp,
            fontWeight = FontWeight.SemiBold,
            style = TnumStyle
        )
    }
}

@Composable
private fun WarpSiteRow(
    site: WarpSite,
    isCurrent: Boolean,
    warpRangeKm: Float,
    onWarp: () -> Unit
) {
    val (accent, icon) = when (site.type) {
        WarpSiteType.ASTEROID_BELT -> XColors.OrangeBright to Icons.Rounded.Hexagon
        WarpSiteType.ICE_FIELD -> XColors.Cyan to Icons.Rounded.Hexagon
        WarpSiteType.COMBAT_ANOMALY -> XColors.Red to Icons.Rounded.Warning
        WarpSiteType.MOON -> XColors.Orange to Icons.Rounded.Brightness3
        WarpSiteType.STASH_SITE -> XColors.Cyan to Icons.Rounded.Inventory
        WarpSiteType.SOV_CONQUEST -> XColors.Purple to Icons.Rounded.Flag
        WarpSiteType.STATION -> XColors.Green to Icons.Rounded.HomeWork
        WarpSiteType.STARGATE -> XColors.Cyan to Icons.Rounded.TripOrigin
    }
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(7.dp))
            .background(if (isCurrent) XColors.OrangeTint.copy(alpha = 0.88f) else Color(0x8A151B28))
            .border(1.dp, if (isCurrent) XColors.Orange.copy(alpha = 0.65f) else Color(0x16FFFFFF), RoundedCornerShape(7.dp))
            .clickable { onWarp() }
            .padding(start = 5.dp, end = 7.dp, top = 4.5.dp, bottom = 4.5.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(5.dp)
    ) {
        Box(
            modifier = Modifier
                .width(2.5.dp)
                .height(20.dp)
                .clip(RoundedCornerShape(2.dp))
                .background(accent)
        )
        Icon(icon, contentDescription = null, tint = accent, modifier = Modifier.size(13.dp))
        Column(modifier = Modifier.weight(1f)) {
            Text(
                text = site.name,
                color = XColors.TextPrimary,
                fontSize = 9.5.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            Text(
                text = "${String.format("%.1f", site.distanceAu)} AU • ${site.subtitle}",
                color = XColors.TextSubtle,
                fontSize = 7.8.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TnumStyle
            )
        }
        Text(
            text = if (isCurrent && site.type == WarpSiteType.STATION) "DOCK"
            else if (isCurrent && site.type == WarpSiteType.STARGATE) "JUMP"
            else if (isCurrent) "HERE"
            else if (warpRangeKm > 0.5f) "${warpRangeKm.toInt()}KM"
            else "WARP",
            color = accent,
            fontSize = 8.sp,
            fontWeight = FontWeight.ExtraBold,
            letterSpacing = 0.4.sp
        )
    }
}

@Composable
private fun OverviewTabButton(text: String, active: Boolean, modifier: Modifier, onClick: () -> Unit) {
    Box(
        modifier = modifier
            .clip(RoundedCornerShape(6.dp))
            .background(
                if (active) Brush.verticalGradient(listOf(XColors.Orange.copy(alpha = 0.25f), XColors.OrangeTint))
                else Brush.verticalGradient(listOf(Color(0x90171D2B), Color(0x9010141F)))
            )
            .border(1.dp, if (active) XColors.Orange.copy(alpha = 0.85f) else Color(0x1CFFFFFF), RoundedCornerShape(6.dp))
            .clickable { onClick() }
            .padding(vertical = 3.5.dp),
        contentAlignment = Alignment.Center
    ) {
        Text(
            text = text,
            color = if (active) XColors.OrangeBright else XColors.TextMuted,
            fontSize = 8.2.sp,
            fontWeight = FontWeight.ExtraBold,
            letterSpacing = 0.4.sp
        )
    }
}

@Composable
private fun HudPillButton(
    text: String,
    bg: Color,
    fg: Color,
    border: Color = bg,
    enabled: Boolean = true,
    onClick: () -> Unit
) {
    Surface(
        color = bg.copy(alpha = if (enabled) bg.alpha else bg.alpha * 0.45f),
        shape = RoundedCornerShape(8.dp),
        border = BorderStroke(1.dp, border.copy(alpha = if (enabled) border.alpha else border.alpha * 0.4f)),
        modifier = Modifier.clickable(enabled = enabled) { onClick() }
    ) {
        Text(
            text = text,
            color = fg.copy(alpha = if (enabled) fg.alpha else fg.alpha * 0.45f),
            fontSize = 8.8.sp,
            fontWeight = FontWeight.ExtraBold,
            letterSpacing = 0.3.sp,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
        )
    }
}

@Composable
private fun HudIconPillButton(
    icon: ImageVector,
    text: String,
    bg: Color,
    fg: Color,
    border: Color = bg,
    enabled: Boolean = true,
    onClick: () -> Unit
) {
    Surface(
        color = bg.copy(alpha = if (enabled) bg.alpha else bg.alpha * 0.45f),
        shape = RoundedCornerShape(9.dp),
        border = BorderStroke(1.dp, border.copy(alpha = if (enabled) border.alpha else border.alpha * 0.4f)),
        modifier = Modifier.clickable(enabled = enabled) { onClick() }
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(4.dp)
        ) {
            Icon(icon, contentDescription = null, tint = fg.copy(alpha = if (enabled) fg.alpha else fg.alpha * 0.45f), modifier = Modifier.size(12.5.dp))
            Text(
                text = text,
                color = fg.copy(alpha = if (enabled) fg.alpha else fg.alpha * 0.45f),
                fontSize = 8.5.sp,
                fontWeight = FontWeight.ExtraBold,
                letterSpacing = 0.4.sp
            )
        }
    }
}

@Composable
private fun HudActionSmall(
    text: String,
    bg: Color,
    fg: Color,
    modifier: Modifier,
    onClick: () -> Unit
) {
    Box(
        modifier = modifier
            .clip(RoundedCornerShape(6.dp))
            .background(bg)
            .border(0.8.dp, Color(0x1EFFFFFF), RoundedCornerShape(6.dp))
            .clickable { onClick() }
            .padding(vertical = 4.5.dp),
        contentAlignment = Alignment.Center
    ) {
        Text(text, color = fg, fontSize = 8.2.sp, fontWeight = FontWeight.ExtraBold, letterSpacing = 0.3.sp)
    }
}
