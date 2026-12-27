package com.voidforge.game.ui

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import com.voidforge.game.model.ModuleCategory
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.sin

internal fun moduleAccentColor(category: ModuleCategory): Color = when (category) {
    ModuleCategory.MINING_LASER      -> Color(0xFF33E6B3)
    ModuleCategory.STRIP_MINER       -> Color(0xFFFA8F24)
    ModuleCategory.ICE_HARVESTING    -> Color(0xFF66E0FF)
    ModuleCategory.TURRET            -> Color(0xFFF54D42)
    ModuleCategory.MISSILE           -> Color(0xFFFA702E)
    ModuleCategory.SMARTBOMB         -> Color(0xFFFFB020)
    ModuleCategory.SHIELD_BOOSTER    -> Color(0xFF3DC7FF)
    ModuleCategory.ARMOR_REPAIRER    -> Color(0xFF33DB75)
    ModuleCategory.AFTERBURNER       -> Color(0xFFFA9F33)
    ModuleCategory.MICROWARPDRIVE    -> Color(0xFF4DD6FF)
    ModuleCategory.CAP_BATTERY       -> Color(0xFFFACC3D)
    ModuleCategory.STASH_ANALYZER    -> Color(0xFFC27AFF)
    ModuleCategory.MINING_UPGRADE    -> Color(0xFFF0A83D)
    ModuleCategory.WEAPON_UPGRADE    -> Color(0xFFF05C4D)
    ModuleCategory.WARP_STABILIZER   -> Color(0xFF52D1DB)
    ModuleCategory.BASTION_CORE      -> Color(0xFFFF9E2C)
    ModuleCategory.SECTOR_CLAIM_LINK -> Color(0xFFFAB838)
    ModuleCategory.AUTO_LOOT         -> Color(0xFF38D9F5)
    ModuleCategory.RIFT_DRIVE        -> Color(0xFF2EF59E)
    ModuleCategory.JUMP_PORTAL_DRIVE -> Color(0xFFD95CFF)
    ModuleCategory.TARGET_PAINTER    -> Color(0xFFFF5CA8)
    ModuleCategory.SENSOR_DISRUPTOR  -> Color(0xFFFF6B4A)
    ModuleCategory.ECM_JAMMER        -> Color(0xFFB86BFF)
    ModuleCategory.ECCM_ARRAY        -> Color(0xFF4CE6C8)
    ModuleCategory.SHIELD_SIPHON     -> Color(0xFF33E0FF)
}

@Composable
internal fun ModuleVectorIcon(
    category: ModuleCategory,
    tint: Color,
    modifier: Modifier = Modifier
) {
    Canvas(modifier = modifier) {
        val c = Offset(size.width * 0.5f, size.height * 0.5f)
        val r = minOf(size.width, size.height) * 0.44f
        val sw = maxOf(1.5f, size.minDimension * 0.08f)
        val dim = tint.copy(alpha = 0.35f)
        val cutout = Color(0xFF0D0D11)

        when (category) {
            ModuleCategory.MINING_LASER -> {
                // Classic pickaxe: diagonal handle + curved twin-point head
                drawLine(tint, Offset(c.x - r * 0.72f, c.y + r * 0.72f), Offset(c.x + r * 0.38f, c.y - r * 0.38f), strokeWidth = sw * 1.35f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.22f, c.y - r * 0.78f), Offset(c.x + r * 0.42f, c.y - r * 0.42f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.42f, c.y - r * 0.42f), Offset(c.x + r * 0.78f, c.y + r * 0.22f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
                drawCircle(tint, radius = r * 0.16f, center = Offset(c.x + r * 0.34f, c.y - r * 0.34f))
            }

            ModuleCategory.STRIP_MINER -> {
                // Heavy industrial drill / auger pointing right
                drawRoundRect(
                    color = tint,
                    topLeft = Offset(c.x - r * 0.85f, c.y - r * 0.42f),
                    size = Size(r * 0.63f, r * 0.84f),
                    cornerRadius = CornerRadius(r * 0.12f, r * 0.12f)
                )
                val bit = Path().apply {
                    moveTo(c.x - r * 0.18f, c.y - r * 0.38f)
                    lineTo(c.x + r * 0.90f, c.y)
                    lineTo(c.x - r * 0.18f, c.y + r * 0.38f)
                    close()
                }
                drawPath(bit, dim)
                drawPath(bit, tint, style = Stroke(width = sw * 1.1f))
                drawLine(tint, Offset(c.x + r * 0.04f, c.y - r * 0.28f), Offset(c.x + r * 0.18f, c.y + r * 0.24f), strokeWidth = sw * 1.05f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.34f, c.y - r * 0.18f), Offset(c.x + r * 0.46f, c.y + r * 0.15f), strokeWidth = sw * 1.05f, cap = StrokeCap.Round)
            }

            ModuleCategory.ICE_HARVESTING -> {
                // 6-pointed snowflake
                for (i in 0 until 3) {
                    val a = i * (PI / 3.0)
                    val dx = (cos(a) * r * 0.86f).toFloat()
                    val dy = (sin(a) * r * 0.86f).toFloat()
                    drawLine(tint, Offset(c.x - dx, c.y - dy), Offset(c.x + dx, c.y + dy), strokeWidth = sw * 1.05f, cap = StrokeCap.Round)
                }
                for (i in 0 until 6) {
                    val a = i * (PI / 3.0)
                    val tip = Offset(c.x + (cos(a) * r * 0.56f).toFloat(), c.y + (sin(a) * r * 0.56f).toFloat())
                    val a1 = a + 0.65
                    val a2 = a - 0.65
                    drawLine(tint, tip, Offset(tip.x + (cos(a1) * r * 0.28f).toFloat(), tip.y + (sin(a1) * r * 0.28f).toFloat()), strokeWidth = sw * 0.9f, cap = StrokeCap.Round)
                    drawLine(tint, tip, Offset(tip.x + (cos(a2) * r * 0.28f).toFloat(), tip.y + (sin(a2) * r * 0.28f).toFloat()), strokeWidth = sw * 0.9f, cap = StrokeCap.Round)
                }
                drawCircle(tint, radius = r * 0.16f, center = c)
            }

            ModuleCategory.TURRET -> {
                // Crisp weapon crosshair reticle + center dot
                drawCircle(tint, radius = r * 0.66f, center = c, style = Stroke(width = sw * 1.2f))
                drawLine(tint, Offset(c.x - r * 0.96f, c.y), Offset(c.x - r * 0.36f, c.y), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.36f, c.y), Offset(c.x + r * 0.96f, c.y), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x, c.y - r * 0.96f), Offset(c.x, c.y - r * 0.36f), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x, c.y + r * 0.36f), Offset(c.x, c.y + r * 0.96f), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawCircle(tint, radius = r * 0.18f, center = c)
            }

            ModuleCategory.MISSILE, ModuleCategory.SMARTBOMB -> {
                // Bold angled rocket / missile with nosecone, fins, and exhaust
                drawLine(tint, Offset(c.x - r * 0.48f, c.y + r * 0.48f), Offset(c.x + r * 0.44f, c.y - r * 0.44f), strokeWidth = sw * 2.2f, cap = StrokeCap.Round)
                val nose = Path().apply {
                    moveTo(c.x + r * 0.86f, c.y - r * 0.86f)
                    lineTo(c.x + r * 0.18f, c.y - r * 0.56f)
                    lineTo(c.x + r * 0.56f, c.y - r * 0.18f)
                    close()
                }
                drawPath(nose, tint)
                val fin1 = Path().apply {
                    moveTo(c.x - r * 0.25f, c.y + r * 0.25f)
                    lineTo(c.x - r * 0.82f, c.y + r * 0.12f)
                    lineTo(c.x - r * 0.52f, c.y + r * 0.52f)
                    close()
                }
                val fin2 = Path().apply {
                    moveTo(c.x - r * 0.25f, c.y + r * 0.25f)
                    lineTo(c.x - r * 0.12f, c.y + r * 0.82f)
                    lineTo(c.x - r * 0.52f, c.y + r * 0.52f)
                    close()
                }
                drawPath(fin1, tint)
                drawPath(fin2, tint)
                drawLine(dim, Offset(c.x - r * 0.62f, c.y + r * 0.62f), Offset(c.x - r * 0.88f, c.y + r * 0.88f), strokeWidth = sw * 1.5f, cap = StrokeCap.Round)
            }

            ModuleCategory.SHIELD_BOOSTER -> {
                // Classic heraldic shield silhouette + bold '+' boost symbol
                val shield = Path().apply {
                    moveTo(c.x - r * 0.72f, c.y - r * 0.72f)
                    lineTo(c.x + r * 0.72f, c.y - r * 0.72f)
                    lineTo(c.x + r * 0.66f, c.y + r * 0.15f)
                    lineTo(c.x, c.y + r * 0.88f)
                    lineTo(c.x - r * 0.66f, c.y + r * 0.15f)
                    close()
                }
                drawPath(shield, dim)
                drawPath(shield, tint, style = Stroke(width = sw * 1.2f))
                drawLine(tint, Offset(c.x, c.y - r * 0.38f), Offset(c.x, c.y + r * 0.34f), strokeWidth = sw * 1.45f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.36f, c.y - r * 0.02f), Offset(c.x + r * 0.36f, c.y - r * 0.02f), strokeWidth = sw * 1.45f, cap = StrokeCap.Round)
            }

            ModuleCategory.ARMOR_REPAIRER -> {
                // Diagonal repair wrench (spanner)
                drawLine(tint, Offset(c.x - r * 0.62f, c.y + r * 0.62f), Offset(c.x + r * 0.32f, c.y - r * 0.32f), strokeWidth = sw * 1.8f, cap = StrokeCap.Round)
                drawCircle(tint, radius = r * 0.34f, center = Offset(c.x + r * 0.44f, c.y - r * 0.44f), style = Stroke(width = sw * 1.35f))
                drawCircle(cutout, radius = r * 0.18f, center = Offset(c.x + r * 0.62f, c.y - r * 0.62f))
                drawCircle(tint, radius = r * 0.20f, center = Offset(c.x - r * 0.64f, c.y + r * 0.64f))
            }

            ModuleCategory.AFTERBURNER -> {
                // Classic flame / thruster plume
                val flame = Path().apply {
                    moveTo(c.x, c.y - r * 0.92f)
                    lineTo(c.x - r * 0.60f, c.y + r * 0.28f)
                    lineTo(c.x + r * 0.60f, c.y + r * 0.28f)
                    close()
                }
                drawPath(flame, tint)
                drawCircle(tint, radius = r * 0.56f, center = Offset(c.x, c.y + r * 0.28f))
                val core = Path().apply {
                    moveTo(c.x, c.y - r * 0.25f)
                    lineTo(c.x - r * 0.28f, c.y + r * 0.42f)
                    lineTo(c.x + r * 0.28f, c.y + r * 0.42f)
                    close()
                }
                drawPath(core, cutout)
            }

            ModuleCategory.MICROWARPDRIVE -> {
                // High-speed double forward chevrons (>>)
                drawLine(tint, Offset(c.x - r * 0.78f, c.y - r * 0.56f), Offset(c.x - r * 0.12f, c.y), strokeWidth = sw * 1.5f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.12f, c.y), Offset(c.x - r * 0.78f, c.y + r * 0.56f), strokeWidth = sw * 1.5f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.08f, c.y - r * 0.56f), Offset(c.x + r * 0.76f, c.y), strokeWidth = sw * 1.5f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.76f, c.y), Offset(c.x + r * 0.08f, c.y + r * 0.56f), strokeWidth = sw * 1.5f, cap = StrokeCap.Round)
                drawLine(dim, Offset(c.x - r * 0.90f, c.y), Offset(c.x - r * 0.36f, c.y), strokeWidth = sw * 1.05f, cap = StrokeCap.Round)
            }

            ModuleCategory.CAP_BATTERY -> {
                // Battery silhouette with top terminal + lightning bolt
                drawRoundRect(tint, topLeft = Offset(c.x - r * 0.26f, c.y - r * 0.92f), size = Size(r * 0.52f, r * 0.22f), cornerRadius = CornerRadius(r * 0.06f, r * 0.06f))
                drawRoundRect(dim, topLeft = Offset(c.x - r * 0.58f, c.y - r * 0.70f), size = Size(r * 1.16f, r * 1.55f), cornerRadius = CornerRadius(r * 0.14f, r * 0.14f))
                drawRoundRect(tint, topLeft = Offset(c.x - r * 0.58f, c.y - r * 0.70f), size = Size(r * 1.16f, r * 1.55f), cornerRadius = CornerRadius(r * 0.14f, r * 0.14f), style = Stroke(width = sw * 1.2f))
                drawLine(tint, Offset(c.x + r * 0.12f, c.y - r * 0.44f), Offset(c.x - r * 0.22f, c.y + r * 0.06f), strokeWidth = sw * 1.35f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.22f, c.y + r * 0.06f), Offset(c.x + r * 0.22f, c.y + r * 0.06f), strokeWidth = sw * 1.35f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.22f, c.y + r * 0.06f), Offset(c.x - r * 0.12f, c.y + r * 0.56f), strokeWidth = sw * 1.35f, cap = StrokeCap.Round)
            }

            ModuleCategory.STASH_ANALYZER -> {
                // Magnifying glass (scan / analyze)
                val lensCenter = Offset(c.x - r * 0.16f, c.y - r * 0.16f)
                drawCircle(dim, radius = r * 0.52f, center = lensCenter)
                drawCircle(tint, radius = r * 0.52f, center = lensCenter, style = Stroke(width = sw * 1.4f))
                drawLine(tint, Offset(c.x + r * 0.22f, c.y + r * 0.22f), Offset(c.x + r * 0.82f, c.y + r * 0.82f), strokeWidth = sw * 1.85f, cap = StrokeCap.Round)
                drawCircle(tint, radius = r * 0.12f, center = Offset(c.x - r * 0.30f, c.y - r * 0.30f))
            }

            ModuleCategory.MINING_UPGRADE -> {
                // Hexagonal ore crystal + bold upward yield arrow
                val hex = Path().apply {
                    val cx = c.x - r * 0.28f
                    val cy = c.y + r * 0.24f
                    val hr = r * 0.46f
                    for (i in 0 until 6) {
                        val a = i * (PI / 3.0)
                        val px = cx + (cos(a) * hr).toFloat()
                        val py = cy + (sin(a) * hr).toFloat()
                        if (i == 0) moveTo(px, py) else lineTo(px, py)
                    }
                    close()
                }
                drawPath(hex, dim)
                drawPath(hex, tint, style = Stroke(width = sw * 1.2f))
                drawLine(tint, Offset(c.x + r * 0.44f, c.y + r * 0.48f), Offset(c.x + r * 0.44f, c.y - r * 0.62f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.12f, c.y - r * 0.28f), Offset(c.x + r * 0.44f, c.y - r * 0.66f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.76f, c.y - r * 0.28f), Offset(c.x + r * 0.44f, c.y - r * 0.66f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
            }

            ModuleCategory.WEAPON_UPGRADE -> {
                // Bullet / warhead + bold upward damage arrow
                drawRoundRect(tint, topLeft = Offset(c.x - r * 0.62f, c.y - r * 0.10f), size = Size(r * 0.48f, r * 0.80f), cornerRadius = CornerRadius(r * 0.08f, r * 0.08f))
                val tip = Path().apply {
                    moveTo(c.x - r * 0.38f, c.y - r * 0.64f)
                    lineTo(c.x - r * 0.62f, c.y - r * 0.08f)
                    lineTo(c.x - r * 0.14f, c.y - r * 0.08f)
                    close()
                }
                drawPath(tip, tint)
                drawLine(tint, Offset(c.x + r * 0.44f, c.y + r * 0.56f), Offset(c.x + r * 0.44f, c.y - r * 0.56f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.14f, c.y - r * 0.22f), Offset(c.x + r * 0.44f, c.y - r * 0.60f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.74f, c.y - r * 0.22f), Offset(c.x + r * 0.44f, c.y - r * 0.60f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
            }

            ModuleCategory.WARP_STABILIZER -> {
                // Anchor (warp stability / anti-scram)
                drawCircle(tint, radius = r * 0.22f, center = Offset(c.x, c.y - r * 0.62f), style = Stroke(width = sw * 1.2f))
                drawLine(tint, Offset(c.x, c.y - r * 0.40f), Offset(c.x, c.y + r * 0.72f), strokeWidth = sw * 1.35f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.46f, c.y - r * 0.16f), Offset(c.x + r * 0.46f, c.y - r * 0.16f), strokeWidth = sw * 1.25f, cap = StrokeCap.Round)
                drawArc(
                    color = tint,
                    startAngle = 15f,
                    sweepAngle = 150f,
                    useCenter = false,
                    topLeft = Offset(c.x - r * 0.66f, c.y + r * 0.12f - r * 0.66f),
                    size = Size(r * 1.32f, r * 1.32f),
                    style = Stroke(width = sw * 1.4f, cap = StrokeCap.Round)
                )
            }

            ModuleCategory.BASTION_CORE -> {
                // Fortress battlement / castle tower (siege mode)
                drawRoundRect(dim, topLeft = Offset(c.x - r * 0.70f, c.y - r * 0.18f), size = Size(r * 1.40f, r * 0.94f), cornerRadius = CornerRadius(r * 0.08f, r * 0.08f))
                drawRoundRect(tint, topLeft = Offset(c.x - r * 0.70f, c.y - r * 0.18f), size = Size(r * 1.40f, r * 0.94f), cornerRadius = CornerRadius(r * 0.08f, r * 0.08f), style = Stroke(width = sw * 1.2f))
                drawRect(tint, topLeft = Offset(c.x - r * 0.74f, c.y - r * 0.68f), size = Size(r * 0.40f, r * 0.52f))
                drawRect(tint, topLeft = Offset(c.x - r * 0.20f, c.y - r * 0.68f), size = Size(r * 0.40f, r * 0.52f))
                drawRect(tint, topLeft = Offset(c.x + r * 0.34f, c.y - r * 0.68f), size = Size(r * 0.40f, r * 0.52f))
                drawRoundRect(tint, topLeft = Offset(c.x - r * 0.18f, c.y + r * 0.22f), size = Size(r * 0.36f, r * 0.54f), cornerRadius = CornerRadius(r * 0.10f, r * 0.10f))
            }

            ModuleCategory.SECTOR_CLAIM_LINK -> {
                // Flag on a mast (sector capture / claim)
                drawLine(tint, Offset(c.x - r * 0.46f, c.y + r * 0.84f), Offset(c.x - r * 0.46f, c.y - r * 0.82f), strokeWidth = sw * 1.4f, cap = StrokeCap.Round)
                val flag = Path().apply {
                    moveTo(c.x - r * 0.42f, c.y - r * 0.78f)
                    lineTo(c.x + r * 0.78f, c.y - r * 0.36f)
                    lineTo(c.x - r * 0.42f, c.y + r * 0.08f)
                    close()
                }
                drawPath(flag, tint)
                drawLine(tint, Offset(c.x - r * 0.74f, c.y + r * 0.84f), Offset(c.x - r * 0.18f, c.y + r * 0.84f), strokeWidth = sw * 1.25f, cap = StrokeCap.Round)
            }

            ModuleCategory.AUTO_LOOT -> {
                // U-shaped horseshoe magnet (tractor auto-loot)
                drawArc(
                    color = tint,
                    startAngle = 0f,
                    sweepAngle = 180f,
                    useCenter = false,
                    topLeft = Offset(c.x - r * 0.56f, c.y + r * 0.08f - r * 0.56f),
                    size = Size(r * 1.12f, r * 1.12f),
                    style = Stroke(width = sw * 1.8f, cap = StrokeCap.Round)
                )
                drawLine(tint, Offset(c.x - r * 0.56f, c.y + r * 0.08f), Offset(c.x - r * 0.56f, c.y - r * 0.56f), strokeWidth = sw * 1.8f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.56f, c.y + r * 0.08f), Offset(c.x + r * 0.56f, c.y - r * 0.56f), strokeWidth = sw * 1.8f, cap = StrokeCap.Round)
                drawRect(tint, topLeft = Offset(c.x - r * 0.70f, c.y - r * 0.72f), size = Size(r * 0.28f, r * 0.26f))
                drawRect(tint, topLeft = Offset(c.x + r * 0.42f, c.y - r * 0.72f), size = Size(r * 0.28f, r * 0.26f))
            }

            ModuleCategory.RIFT_DRIVE -> {
                // Swirling dimensional vortex (3 spiral arms + glowing core)
                for (i in 0 until 3) {
                    val startDeg = i * 120f
                    drawArc(
                        color = tint,
                        startAngle = startDeg,
                        sweepAngle = 78f,
                        useCenter = false,
                        topLeft = Offset(c.x - r * 0.74f, c.y - r * 0.74f),
                        size = Size(r * 1.48f, r * 1.48f),
                        style = Stroke(width = sw * 1.3f, cap = StrokeCap.Round)
                    )
                    drawArc(
                        color = dim,
                        startAngle = startDeg + 35f,
                        sweepAngle = 72f,
                        useCenter = false,
                        topLeft = Offset(c.x - r * 0.44f, c.y - r * 0.44f),
                        size = Size(r * 0.88f, r * 0.88f),
                        style = Stroke(width = sw * 1.15f, cap = StrokeCap.Round)
                    )
                }
                drawCircle(tint, radius = r * 0.24f, center = c)
            }

            ModuleCategory.JUMP_PORTAL_DRIVE -> {
                // Black hole / singularity with tilted accretion disk
                rotate(degrees = -20f, pivot = c) {
                    drawOval(
                        color = tint,
                        topLeft = Offset(c.x - r * 0.96f, c.y - r * 0.34f),
                        size = Size(r * 1.92f, r * 0.68f),
                        style = Stroke(width = sw * 1.3f)
                    )
                }
                drawCircle(cutout, radius = r * 0.42f, center = c)
                drawCircle(tint, radius = r * 0.42f, center = c, style = Stroke(width = sw * 1.3f))
            }

            ModuleCategory.TARGET_PAINTER -> {
                // Bullseye target + 4 corner lock-on brackets
                drawCircle(tint, radius = r * 0.52f, center = c, style = Stroke(width = sw * 1.15f))
                drawCircle(tint, radius = r * 0.20f, center = c)
                val b = r * 0.84f
                val k = r * 0.42f
                drawLine(tint, Offset(c.x - b, c.y - k), Offset(c.x - b, c.y - b), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - b, c.y - b), Offset(c.x - k, c.y - b), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + k, c.y - b), Offset(c.x + b, c.y - b), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + b, c.y - b), Offset(c.x + b, c.y - k), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - b, c.y + k), Offset(c.x - b, c.y + b), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - b, c.y + b), Offset(c.x - k, c.y + b), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + k, c.y + b), Offset(c.x + b, c.y + b), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + b, c.y + b), Offset(c.x + b, c.y + k), strokeWidth = sw * 1.2f, cap = StrokeCap.Round)
            }

            ModuleCategory.SENSOR_DISRUPTOR -> {
                // Eye with diagonal slash (blind / disrupt sensors)
                drawOval(
                    color = tint,
                    topLeft = Offset(c.x - r * 0.84f, c.y - r * 0.46f),
                    size = Size(r * 1.68f, r * 0.92f),
                    style = Stroke(width = sw * 1.2f)
                )
                drawCircle(tint, radius = r * 0.24f, center = c)
                drawLine(tint, Offset(c.x - r * 0.76f, c.y + r * 0.72f), Offset(c.x + r * 0.76f, c.y - r * 0.72f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
            }

            ModuleCategory.ECM_JAMMER -> {
                // Signal waves with diagonal slash (ECM jammer)
                drawCircle(tint, radius = r * 0.18f, center = c)
                for (rad in listOf(r * 0.50f, r * 0.82f)) {
                    drawArc(tint, startAngle = -48f, sweepAngle = 96f, useCenter = false, topLeft = Offset(c.x - rad, c.y - rad), size = Size(rad * 2f, rad * 2f), style = Stroke(width = sw * 1.15f, cap = StrokeCap.Round))
                    drawArc(tint, startAngle = 132f, sweepAngle = 96f, useCenter = false, topLeft = Offset(c.x - rad, c.y - rad), size = Size(rad * 2f, rad * 2f), style = Stroke(width = sw * 1.15f, cap = StrokeCap.Round))
                }
                drawLine(tint, Offset(c.x - r * 0.74f, c.y + r * 0.74f), Offset(c.x + r * 0.74f, c.y - r * 0.74f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
            }

            ModuleCategory.ECCM_ARRAY -> {
                // Shield with checkmark (EWAR countermeasure protection)
                val shield = Path().apply {
                    moveTo(c.x - r * 0.70f, c.y - r * 0.70f)
                    lineTo(c.x + r * 0.70f, c.y - r * 0.70f)
                    lineTo(c.x + r * 0.64f, c.y + r * 0.14f)
                    lineTo(c.x, c.y + r * 0.86f)
                    lineTo(c.x - r * 0.64f, c.y + r * 0.14f)
                    close()
                }
                drawPath(shield, dim)
                drawPath(shield, tint, style = Stroke(width = sw * 1.15f))
                drawLine(tint, Offset(c.x - r * 0.34f, c.y + r * 0.02f), Offset(c.x - r * 0.06f, c.y + r * 0.32f), strokeWidth = sw * 1.45f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.06f, c.y + r * 0.32f), Offset(c.x + r * 0.40f, c.y - r * 0.28f), strokeWidth = sw * 1.45f, cap = StrokeCap.Round)
            }

            ModuleCategory.SHIELD_SIPHON -> {
                // Lightning bolt siphoning into a shield ring
                drawCircle(dim, radius = r * 0.74f, center = c, style = Stroke(width = sw * 1.25f))
                drawLine(tint, Offset(c.x + r * 0.22f, c.y - r * 0.72f), Offset(c.x - r * 0.20f, c.y + r * 0.02f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x - r * 0.20f, c.y + r * 0.02f), Offset(c.x + r * 0.18f, c.y + r * 0.02f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
                drawLine(tint, Offset(c.x + r * 0.18f, c.y + r * 0.02f), Offset(c.x - r * 0.24f, c.y + r * 0.74f), strokeWidth = sw * 1.55f, cap = StrokeCap.Round)
            }
        }
    }
}

@Composable
internal fun ShipVectorIcon(
    shipId: String,
    accent: Color,
    modifier: Modifier = Modifier
) {
    Canvas(modifier = modifier) {
        val c = Offset(size.width * 0.5f, size.height * 0.5f)
        val r = minOf(size.width, size.height) * 0.42f
        val sw = maxOf(1.5f, size.minDimension * 0.045f)
        val hullFill = Color(0xFF232835)
        val panelFill = Color(0xFF363E52)
        val cockpit = Color(0xFF38D9F5)
        val engine = Color(0xFFF98F29)
        val cryoGlow = Color(0xFF73ECFF)

        drawRoundRect(
            color = Color(0xD90F121A),
            topLeft = Offset.Zero,
            size = size,
            cornerRadius = CornerRadius(size.minDimension * 0.16f, size.minDimension * 0.16f)
        )
        drawRoundRect(
            color = accent.copy(alpha = 0.45f),
            topLeft = Offset.Zero,
            size = size,
            cornerRadius = CornerRadius(size.minDimension * 0.16f, size.minDimension * 0.16f),
            style = Stroke(width = 1.2f)
        )

        fun pt(x: Float, y: Float) = Offset(c.x + x * r, c.y + y * r)
        fun rect(x1: Float, y1: Float, x2: Float, y2: Float, fill: Color, stroke: Color? = null) {
            val tl = pt(x1, y1)
            val sz = Size((x2 - x1) * r, (y2 - y1) * r)
            drawRoundRect(fill, topLeft = tl, size = sz, cornerRadius = CornerRadius(2.5f, 2.5f))
            if (stroke != null) {
                drawRoundRect(stroke, topLeft = tl, size = sz, cornerRadius = CornerRadius(2.5f, 2.5f), style = Stroke(width = sw))
            }
        }
        fun poly(pts: List<Offset>, fill: Color, stroke: Color? = null) {
            val p = Path().apply {
                moveTo(pts.first().x, pts.first().y)
                for (i in 1 until pts.size) lineTo(pts[i].x, pts[i].y)
                close()
            }
            drawPath(p, fill)
            if (stroke != null) drawPath(p, stroke, style = Stroke(width = sw))
        }

        when (shipId) {
            "barge_frostbite" -> {
                rect(-0.78f, -0.88f, -0.34f, 0.72f, hullFill, accent)
                rect(0.34f, -0.88f, 0.78f, 0.72f, hullFill, accent)
                rect(-0.36f, -0.18f, 0.36f, 0.62f, panelFill, accent)
                rect(-0.66f, -0.45f, -0.46f, 0.35f, cryoGlow)
                rect(0.46f, -0.45f, 0.66f, 0.35f, cryoGlow)
                drawCircle(cockpit, radius = r * 0.16f, center = pt(0f, 0.15f))
                rect(-0.62f, 0.72f, -0.48f, 0.88f, cryoGlow)
                rect(0.48f, 0.72f, 0.62f, 0.88f, cryoGlow)
            }
            "corvette_drifter" -> {
                poly(listOf(pt(0f, -0.92f), pt(0.68f, 0.65f), pt(-0.68f, 0.65f)), hullFill, accent)
                poly(listOf(pt(0f, -0.45f), pt(0.22f, 0.15f), pt(-0.22f, 0.15f)), cockpit)
                rect(-0.18f, 0.65f, 0.18f, 0.85f, engine)
            }
            "miner_prospector" -> {
                rect(-0.56f, -0.82f, -0.22f, 0.12f, hullFill, accent)
                rect(0.22f, -0.82f, 0.56f, 0.12f, hullFill, accent)
                rect(-0.62f, 0.05f, 0.62f, 0.72f, panelFill, accent)
                rect(-0.22f, 0.20f, 0.22f, 0.45f, cockpit)
                rect(-0.42f, 0.72f, -0.18f, 0.88f, engine)
                rect(0.18f, 0.72f, 0.42f, 0.88f, engine)
            }
            "combat_viper" -> {
                poly(listOf(pt(0f, -0.96f), pt(0.90f, 0.58f), pt(0.24f, 0.35f), pt(0f, 0.80f), pt(-0.24f, 0.35f), pt(-0.90f, 0.58f)), hullFill, accent)
                poly(listOf(pt(0f, -0.45f), pt(0.14f, 0.05f), pt(-0.14f, 0.05f)), cockpit)
                rect(-0.22f, 0.66f, -0.06f, 0.88f, engine)
                rect(0.06f, 0.66f, 0.22f, 0.88f, engine)
            }
            "explorer_specter" -> {
                poly(listOf(pt(0f, -0.88f), pt(0.94f, 0.45f), pt(0f, 0.05f), pt(-0.94f, 0.45f)), hullFill, accent)
                drawCircle(cockpit, radius = r * 0.16f, center = pt(0f, -0.32f))
                drawCircle(cryoGlow, radius = r * 0.34f, center = pt(0f, -0.32f), style = Stroke(width = 1.2f))
                rect(-0.14f, 0.10f, 0.14f, 0.32f, cryoGlow)
            }
            "miner_harvester" -> {
                rect(-0.74f, -0.78f, -0.44f, 0.55f, hullFill, accent)
                rect(0.44f, -0.78f, 0.74f, 0.55f, hullFill, accent)
                rect(-0.18f, -0.88f, 0.18f, 0.70f, panelFill, accent)
                rect(-0.68f, 0.15f, 0.68f, 0.72f, hullFill, accent)
                rect(-0.14f, 0.22f, 0.14f, 0.48f, cockpit)
                rect(-0.55f, 0.72f, -0.30f, 0.88f, engine)
                rect(0.30f, 0.72f, 0.55f, 0.88f, engine)
            }
            "combat_talon" -> {
                poly(listOf(pt(0f, -0.82f), pt(0.84f, 0.35f), pt(0.46f, 0.76f), pt(-0.46f, 0.76f), pt(-0.84f, 0.35f)), hullFill, accent)
                drawLine(accent, pt(-0.48f, -0.94f), pt(-0.48f, -0.20f), strokeWidth = sw * 1.1f)
                drawLine(accent, pt(0.48f, -0.94f), pt(0.48f, -0.20f), strokeWidth = sw * 1.1f)
                drawLine(accent, pt(-0.22f, -0.98f), pt(-0.22f, -0.40f), strokeWidth = sw)
                drawLine(accent, pt(0.22f, -0.98f), pt(0.22f, -0.40f), strokeWidth = sw)
                rect(-0.16f, -0.10f, 0.16f, 0.25f, cockpit)
                rect(-0.36f, 0.76f, -0.12f, 0.90f, engine)
                rect(0.12f, 0.76f, 0.36f, 0.90f, engine)
            }
            "hauler_mammoth" -> {
                rect(-0.30f, -0.90f, 0.30f, 0.80f, panelFill, accent)
                rect(-0.74f, -0.58f, -0.32f, -0.20f, hullFill, accent)
                rect(0.32f, -0.58f, 0.74f, -0.20f, hullFill, accent)
                rect(-0.74f, -0.10f, -0.32f, 0.28f, hullFill, accent)
                rect(0.32f, -0.10f, 0.74f, 0.28f, hullFill, accent)
                rect(-0.18f, -0.82f, 0.18f, -0.62f, cockpit)
                rect(-0.28f, 0.80f, 0.28f, 0.94f, engine)
            }
            "barge_excavator" -> {
                rect(-0.76f, -0.86f, -0.32f, 0.72f, hullFill, accent)
                rect(0.32f, -0.86f, 0.76f, 0.72f, hullFill, accent)
                rect(-0.34f, -0.20f, 0.34f, 0.66f, panelFill, accent)
                rect(-0.18f, 0.05f, 0.18f, 0.35f, cockpit)
                rect(-0.62f, 0.72f, -0.42f, 0.90f, engine)
                rect(0.42f, 0.72f, 0.62f, 0.90f, engine)
            }
            "combat_valkyrie" -> {
                poly(listOf(pt(0f, -0.96f), pt(0.24f, -0.20f), pt(0.92f, 0.35f), pt(0.28f, 0.55f), pt(0.32f, 0.76f), pt(-0.32f, 0.76f), pt(-0.28f, 0.55f), pt(-0.92f, 0.35f), pt(-0.24f, -0.20f)), hullFill, accent)
                rect(-0.10f, -0.40f, 0.10f, -0.05f, cockpit)
                rect(-0.26f, 0.76f, -0.10f, 0.92f, engine)
                rect(-0.06f, 0.76f, 0.06f, 0.94f, engine)
                rect(0.10f, 0.76f, 0.26f, 0.92f, engine)
            }
            "barge_vanguard" -> {
                rect(-0.84f, -0.82f, -0.46f, 0.74f, hullFill, accent)
                rect(0.46f, -0.82f, 0.84f, 0.74f, hullFill, accent)
                rect(-0.22f, -0.90f, 0.22f, 0.74f, panelFill, accent)
                rect(-0.55f, 0.05f, 0.55f, 0.68f, hullFill, accent)
                rect(-0.14f, 0.15f, 0.14f, 0.45f, cockpit)
                rect(-0.72f, 0.74f, -0.54f, 0.90f, engine)
                rect(-0.10f, 0.74f, 0.10f, 0.90f, engine)
                rect(0.54f, 0.74f, 0.72f, 0.90f, engine)
            }
            "combat_bastion" -> {
                poly(listOf(pt(0f, -0.96f), pt(0.92f, 0.10f), pt(0.54f, 0.80f), pt(-0.54f, 0.80f), pt(-0.92f, 0.10f)), hullFill, accent)
                rect(-0.26f, -0.52f, 0.26f, 0.68f, panelFill)
                rect(-0.16f, -0.25f, 0.16f, 0.10f, cockpit)
                rect(-0.40f, 0.80f, -0.14f, 0.94f, engine)
                rect(0.14f, 0.80f, 0.40f, 0.94f, engine)
            }
            "exhumer_sovereign" -> {
                rect(-0.88f, -0.78f, -0.56f, 0.72f, hullFill, accent)
                rect(0.56f, -0.78f, 0.88f, 0.72f, hullFill, accent)
                rect(-0.42f, -0.92f, -0.12f, 0.72f, panelFill, accent)
                rect(0.12f, -0.92f, 0.42f, 0.72f, panelFill, accent)
                rect(-0.76f, -0.05f, 0.76f, 0.72f, hullFill, accent)
                rect(-0.22f, 0.15f, 0.22f, 0.45f, cockpit)
                rect(-0.74f, 0.72f, -0.52f, 0.92f, engine)
                rect(-0.20f, 0.72f, 0.20f, 0.92f, engine)
                rect(0.52f, 0.72f, 0.74f, 0.92f, engine)
            }
            "combat_leviathan" -> {
                poly(listOf(pt(0f, -0.98f), pt(0.88f, 0.38f), pt(0.56f, 0.84f), pt(-0.56f, 0.84f), pt(-0.88f, 0.38f)), hullFill, accent)
                poly(listOf(pt(0f, -0.68f), pt(0.42f, 0.40f), pt(0.30f, 0.74f), pt(-0.30f, 0.74f), pt(-0.42f, 0.40f)), panelFill)
                drawLine(accent, pt(0f, -0.90f), pt(0f, 0.75f), strokeWidth = sw * 0.8f)
                rect(-0.18f, 0.05f, 0.18f, 0.32f, cockpit)
                rect(-0.48f, 0.84f, -0.30f, 0.96f, engine)
                rect(-0.20f, 0.84f, -0.04f, 0.96f, engine)
                rect(0.04f, 0.84f, 0.20f, 0.96f, engine)
                rect(0.30f, 0.84f, 0.48f, 0.96f, engine)
            }
            "dread_sovereign" -> {
                rect(-0.58f, -0.96f, -0.14f, 0.82f, hullFill, accent)
                rect(0.14f, -0.96f, 0.58f, 0.82f, hullFill, accent)
                rect(-0.92f, -0.25f, 0.92f, 0.65f, panelFill, accent)
                rect(-0.07f, -0.98f, 0.07f, 0.35f, engine)
                rect(-0.22f, 0.20f, 0.22f, 0.48f, cockpit)
                rect(-0.74f, 0.65f, -0.56f, 0.92f, engine)
                rect(-0.42f, 0.82f, -0.22f, 0.96f, engine)
                rect(0.22f, 0.82f, 0.42f, 0.96f, engine)
                rect(0.56f, 0.65f, 0.74f, 0.92f, engine)
            }
            else -> {
                poly(listOf(pt(0f, -0.92f), pt(0.82f, 0.72f), pt(-0.82f, 0.72f)), hullFill, accent)
                drawCircle(cockpit, radius = r * 0.16f, center = pt(0f, -0.15f))
            }
        }
    }
}
