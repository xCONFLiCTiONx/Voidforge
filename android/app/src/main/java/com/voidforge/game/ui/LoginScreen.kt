package com.voidforge.game.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.foundation.border
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.voidforge.game.engine.GameEngine
import com.voidforge.game.engine.formatCr
import com.voidforge.game.model.GameState
import com.voidforge.game.model.GameplayMode

@Composable
fun LoginScreen(
    state: GameState,
    engine: GameEngine,
    onEnterGame: () -> Unit
) {
    var confirmNewGame by remember { mutableStateOf(false) }
    var selectedMode by remember { mutableStateOf(state.gameplayMode) }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(Color(0x88080A0E)),
        contentAlignment = Alignment.Center
    ) {
        Surface(
            color = Color(0xEC151518),
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.2.dp, XColors.Orange.copy(alpha = 0.75f)),
            modifier = Modifier
                .widthIn(min = 320.dp, max = 460.dp)
                .padding(horizontal = 16.dp, vertical = 10.dp)
        ) {
            Column(
                modifier = Modifier
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 18.dp, vertical = 14.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                horizontalAlignment = Alignment.CenterHorizontally
            ) {
                Text(
                    text = "VOIDFORGE",
                    color = XColors.Orange,
                    fontSize = 22.sp,
                    fontWeight = FontWeight.Black,
                    letterSpacing = 3.sp
                )
                val loginCtx = androidx.compose.ui.platform.LocalContext.current
                val loginPortraits = remember(loginCtx) {
                    runCatching {
                        val bmp = android.graphics.BitmapFactory.decodeResource(loginCtx.resources, com.voidforge.game.R.drawable.portraits)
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
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    val pIdx = state.playerPortraitId.coerceIn(0, 7)
                    Box(
                        modifier = Modifier
                            .size(44.dp)
                            .clip(RoundedCornerShape(8.dp))
                            .border(1.5.dp, XColors.OrangeBright, RoundedCornerShape(8.dp))
                    ) {
                        if (pIdx < loginPortraits.size) {
                            androidx.compose.foundation.Image(bitmap = loginPortraits[pIdx], contentDescription = "Pilot", modifier = Modifier.fillMaxSize())
                        }
                    }
                    if (state.wingmanHired) {
                        val wIdx = state.wingmanPortraitId.coerceIn(0, 7)
                        Box(
                            modifier = Modifier
                                .size(44.dp)
                                .clip(RoundedCornerShape(8.dp))
                                .border(1.5.dp, XColors.Green, RoundedCornerShape(8.dp))
                        ) {
                            if (wIdx < loginPortraits.size) {
                                androidx.compose.foundation.Image(bitmap = loginPortraits[wIdx], contentDescription = state.wingmanName, modifier = Modifier.fillMaxSize())
                            }
                        }
                    }
                }
                Text(
                    text = "${state.activeShip.name} • ${formatCr(state.credits)} • ${state.currentSystem.name}",
                    color = XColors.TextMuted,
                    fontSize = 12.sp
                )

                // Gameplay Mode selector (Easy / Normal / Hard / Survivor)
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    GameplayMode.entries.forEach { mode ->
                        val active = selectedMode == mode
                        OutlinedButton(
                            onClick = {
                                selectedMode = mode
                                engine.setGameplayMode(mode)
                            },
                            modifier = Modifier.weight(1f),
                            contentPadding = PaddingValues(horizontal = 4.dp, vertical = 6.dp),
                            shape = RoundedCornerShape(8.dp),
                            border = BorderStroke(
                                1.dp,
                                if (active) XColors.Orange else Color(0xFF2C2C33)
                            ),
                            colors = ButtonDefaults.outlinedButtonColors(
                                containerColor = if (active) XColors.OrangeTint else Color(0xFF1A1A1E),
                                contentColor = if (active) XColors.OrangeBright else XColors.TextMuted
                            )
                        ) {
                            Text(
                                text = mode.name,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1
                            )
                        }
                    }
                }

                // Login Bonus Callout Banner
                Surface(
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(8.dp),
                    color = Color(0xDD1A140A),
                    border = BorderStroke(1.dp, XColors.Orange.copy(alpha = 0.8f))
                ) {
                    Column(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp)
                    ) {
                        Text(
                            text = "★ LOGIN BONUS: +5.00M CR ON FIRST LOGIN + INSURED STARTER SHIPS!",
                            color = Color(0xFFFFD13B),
                            fontSize = 10.sp,
                            fontWeight = FontWeight.ExtraBold
                        )
                        Text(
                            text = "Consecutive Daily Login: +1M CR Day 2, +2M Day 3, growing +1M CR each day!",
                            color = XColors.Cyan,
                            fontSize = 9.sp,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }

                // Primary Continue / Enter Space CTA
                Button(
                    onClick = {
                        engine.setGameplayMode(selectedMode)
                        engine.checkDailyLoginBonus()
                        onEnterGame()
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(40.dp),
                    shape = RoundedCornerShape(8.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = XColors.Orange,
                        contentColor = Color(0xFF121214)
                    )
                ) {
                    Text(
                        text = "CONTINUE PILOT",
                        fontWeight = FontWeight.ExtraBold,
                        letterSpacing = 1.sp
                    )
                }

                // New Game button with confirmation
                if (!confirmNewGame) {
                    OutlinedButton(
                        onClick = { confirmNewGame = true },
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(40.dp),
                        shape = RoundedCornerShape(8.dp),
                        border = BorderStroke(1.dp, Color(0xFF2C2C33)),
                        colors = ButtonDefaults.outlinedButtonColors(
                            containerColor = Color(0xFF222227),
                            contentColor = XColors.TextPrimary
                        )
                    ) {
                        Text(
                            text = "START NEW GAME",
                            fontWeight = FontWeight.Bold,
                            fontSize = 12.sp
                        )
                    }
                } else {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        Button(
                            onClick = {
                                engine.startNewGame()
                                engine.setGameplayMode(selectedMode)
                                confirmNewGame = false
                                onEnterGame()
                            },
                            modifier = Modifier
                                .weight(1f)
                                .height(40.dp),
                            shape = RoundedCornerShape(8.dp),
                            colors = ButtonDefaults.buttonColors(
                                containerColor = XColors.Red,
                                contentColor = Color.White
                            )
                        ) {
                            Text("CONFIRM NEW GAME", fontSize = 11.sp, fontWeight = FontWeight.Bold)
                        }
                        OutlinedButton(
                            onClick = { confirmNewGame = false },
                            modifier = Modifier
                                .weight(0.6f)
                                .height(40.dp),
                            shape = RoundedCornerShape(8.dp),
                            border = BorderStroke(1.dp, Color(0xFF2C2C33))
                        ) {
                            Text("CANCEL", fontSize = 11.sp, color = XColors.TextMuted)
                        }
                    }
                }
            }
        }
    }
}
