package com.voidforge.game.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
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
                .widthIn(min = 320.dp, max = 440.dp)
                .padding(16.dp)
        ) {
            Column(
                modifier = Modifier.padding(20.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
                horizontalAlignment = Alignment.CenterHorizontally
            ) {
                Text(
                    text = "VOIDFORGE",
                    color = XColors.Orange,
                    fontSize = 26.sp,
                    fontWeight = FontWeight.Black,
                    letterSpacing = 3.sp
                )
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

                // Primary Continue / Enter Space CTA
                Button(
                    onClick = {
                        engine.setGameplayMode(selectedMode)
                        onEnterGame()
                    },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(44.dp),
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
