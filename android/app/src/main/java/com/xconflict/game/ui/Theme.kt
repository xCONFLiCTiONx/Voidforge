package com.xconflict.game.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

object XColors {
    val BgDark = Color(0xFF0A0C12)
    val DrawerDark = Color(0xFF10131C)
    val CardDark = Color(0xFF151924)
    val CardGlass = Color(0xC80C1018)
    val GlassDeep = Color(0xDE090C14)
    val GlassTop = Color(0xD4121826)
    val GlassBottom = Color(0xE2080B12)
    val GlassBorderTop = Color(0x3DFFFFFF)
    val GlassBorderBot = Color(0x14FFFFFF)
    val RaisedDark = Color(0xFF1E2332)
    val BorderDark = Color(0xFF272E40)
    val BorderHover = Color(0xFF4B5670)

    val Orange = Color(0xFFF38020)
    val OrangeBright = Color(0xFFFAAD3F)
    val OrangeTint = Color(0xFF29180B)
    val OrangeGlow = Color(0x4DF38020)
    val Gold = Color(0xFFFBBF24)

    val Green = Color(0xFF22C55E)
    val GreenTint = Color(0xFF0C2618)
    val GreenGlow = Color(0x4D22C55E)
    val Red = Color(0xFFEF4444)
    val RedTint = Color(0xFF331216)
    val RedGlow = Color(0x4DEF4444)
    val Cyan = Color(0xFF38BDF8)
    val CyanTint = Color(0xFF0B2233)
    val CyanGlow = Color(0x4D38BDF8)
    val Purple = Color(0xFFC084FC)
    val BubblePink = Color(0xFFEC4899)

    val TextPrimary = Color(0xFFF4F4F5)
    val TextMuted = Color(0xFFA1A1AA)
    val TextSubtle = Color(0xFF71717A)
}

val TnumStyle = TextStyle(fontFeatureSettings = "tnum")

private val DarkScheme = darkColorScheme(
    primary = XColors.Orange,
    onPrimary = XColors.BgDark,
    secondary = XColors.OrangeBright,
    background = XColors.BgDark,
    surface = XColors.CardDark,
    onBackground = XColors.TextPrimary,
    onSurface = XColors.TextPrimary,
    error = XColors.Red
)

@Composable
fun XConflictTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = DarkScheme,
        content = content
    )
}

/**
 * Translucent dark-space glass container with vertical gradient fill, bevel top-to-bottom glass
 * border, optional glowing top accent hairline, and crisp precision corner ticks.
 */
@Composable
fun TacticalGlassSurface(
    modifier: Modifier = Modifier,
    cornerRadius: Dp = 11.dp,
    accentColor: Color? = null,
    borderBrush: Brush? = null,
    showCornerTicks: Boolean = false,
    topGlowAlpha: Float = 0.72f,
    backgroundBrush: Brush = Brush.verticalGradient(listOf(XColors.GlassTop, XColors.GlassBottom)),
    content: @Composable BoxScope.() -> Unit
) {
    val shape = RoundedCornerShape(cornerRadius)
    val resolvedBorder = borderBrush ?: if (accentColor != null) {
        Brush.verticalGradient(
            listOf(accentColor.copy(alpha = 0.72f), accentColor.copy(alpha = 0.24f))
        )
    } else {
        Brush.verticalGradient(
            listOf(XColors.GlassBorderTop, XColors.GlassBorderBot)
        )
    }

    Box(
        modifier = modifier
            .clip(shape)
            .background(backgroundBrush, shape)
            .border(1.dp, resolvedBorder, shape)
            .drawBehind {
                if (accentColor != null && topGlowAlpha > 0f) {
                    val pad = cornerRadius.toPx().coerceAtMost(size.width * 0.25f)
                    drawLine(
                        brush = Brush.horizontalGradient(
                            listOf(
                                Color.Transparent,
                                accentColor.copy(alpha = topGlowAlpha),
                                Color.Transparent
                            )
                        ),
                        start = Offset(pad, 1.dp.toPx()),
                        end = Offset(size.width - pad, 1.dp.toPx()),
                        strokeWidth = 1.4.dp.toPx()
                    )
                }
                if (showCornerTicks) {
                    val tickCol = (accentColor ?: XColors.Cyan).copy(alpha = 0.55f)
                    val len = 5.dp.toPx()
                    val ins = 3.dp.toPx()
                    val sw = 1.2.dp.toPx()
                    // Top-left
                    drawLine(tickCol, Offset(ins, ins), Offset(ins + len, ins), sw)
                    drawLine(tickCol, Offset(ins, ins), Offset(ins, ins + len), sw)
                    // Top-right
                    drawLine(tickCol, Offset(size.width - ins, ins), Offset(size.width - ins - len, ins), sw)
                    drawLine(tickCol, Offset(size.width - ins, ins), Offset(size.width - ins, ins + len), sw)
                    // Bottom-left
                    drawLine(tickCol, Offset(ins, size.height - ins), Offset(ins + len, size.height - ins), sw)
                    drawLine(tickCol, Offset(ins, size.height - ins), Offset(ins, size.height - ins - len), sw)
                    // Bottom-right
                    drawLine(tickCol, Offset(size.width - ins, size.height - ins), Offset(size.width - ins - len, size.height - ins), sw)
                    drawLine(tickCol, Offset(size.width - ins, size.height - ins), Offset(size.width - ins, size.height - ins - len), sw)
                }
            },
        content = content
    )
}

@Composable
fun TacticalSectionHeader(
    title: String,
    accent: Color = XColors.Orange,
    trailing: String? = null,
    modifier: Modifier = Modifier
) {
    Row(
        modifier = modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp)
    ) {
        Box(
            modifier = Modifier
                .width(3.dp)
                .height(11.dp)
                .clip(RoundedCornerShape(2.dp))
                .background(accent)
        )
        Text(
            text = title,
            color = accent,
            fontSize = 9.5.sp,
            fontWeight = FontWeight.ExtraBold,
            letterSpacing = 0.9.sp
        )
        Box(
            modifier = Modifier
                .weight(1f)
                .height(1.dp)
                .background(
                    Brush.horizontalGradient(
                        listOf(accent.copy(alpha = 0.45f), Color.Transparent)
                    )
                )
        )
        if (trailing != null) {
            Text(
                text = trailing,
                color = XColors.TextMuted,
                fontSize = 8.5.sp,
                fontWeight = FontWeight.SemiBold,
                style = TnumStyle
            )
        }
    }
}

@Composable
fun TacticalSegmentedTabBar(
    tabs: List<String>,
    selectedIndex: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
    accent: Color = XColors.Orange
) {
    Row(
        modifier = modifier
            .clip(RoundedCornerShape(9.dp))
            .background(Color(0xB0070A10))
            .border(1.dp, XColors.BorderDark, RoundedCornerShape(9.dp))
            .padding(3.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp)
    ) {
        tabs.forEachIndexed { idx, title ->
            val selected = idx == selectedIndex
            Box(
                modifier = Modifier
                    .clip(RoundedCornerShape(7.dp))
                    .background(
                        if (selected) {
                            Brush.verticalGradient(
                                listOf(accent.copy(alpha = 0.28f), accent.copy(alpha = 0.14f))
                            )
                        } else {
                            Brush.verticalGradient(listOf(Color.Transparent, Color.Transparent))
                        }
                    )
                    .border(
                        width = 1.dp,
                        color = if (selected) accent.copy(alpha = 0.8f) else Color.Transparent,
                        shape = RoundedCornerShape(7.dp)
                    )
                    .clickable { onSelect(idx) }
                    .padding(horizontal = 10.dp, vertical = 5.dp),
                contentAlignment = Alignment.Center
            ) {
                Text(
                    text = title,
                    color = if (selected) XColors.OrangeBright else XColors.TextMuted,
                    fontSize = 9.5.sp,
                    fontWeight = if (selected) FontWeight.ExtraBold else FontWeight.SemiBold,
                    letterSpacing = 0.5.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
            }
        }
    }
}

@Composable
fun TacticalStatBar(
    label: String,
    frac: Float,
    color: Color,
    modifier: Modifier = Modifier,
    valueText: String? = null
) {
    val clamped = frac.coerceIn(0f, 1f)
    Column(modifier = modifier, verticalArrangement = Arrangement.spacedBy(3.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = label,
                color = XColors.TextMuted,
                fontSize = 8.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                style = TnumStyle
            )
            if (valueText != null) {
                Text(
                    text = valueText,
                    color = color,
                    fontSize = 8.sp,
                    fontWeight = FontWeight.Bold,
                    style = TnumStyle
                )
            }
        }
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(4.5.dp)
                .clip(RoundedCornerShape(3.dp))
                .background(Color(0xFF0A0D14))
                .border(0.5.dp, Color(0x22FFFFFF), RoundedCornerShape(3.dp))
        ) {
            if (clamped > 0.005f) {
                Box(
                    modifier = Modifier
                        .fillMaxHeight()
                        .fillMaxWidth(clamped)
                        .clip(RoundedCornerShape(3.dp))
                        .background(
                            Brush.horizontalGradient(
                                listOf(color.copy(alpha = 0.65f), color)
                            )
                        )
                )
            }
        }
    }
}

@Composable
fun TacticalStatusDot(color: Color, size: Dp = 6.dp) {
    Box(
        modifier = Modifier
            .size(size)
            .clip(CircleShape)
            .background(color)
    )
}
