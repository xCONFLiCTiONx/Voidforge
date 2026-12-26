package com.voidforge.game

import android.os.Bundle
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.voidforge.game.audio.VoidforgeAudioEngine
import com.voidforge.game.engine.GameEngine
import com.voidforge.game.engine.SaveManager
import com.voidforge.game.model.ActiveOverlay
import com.voidforge.game.model.EntityType
import com.voidforge.game.model.FlightMode
import com.voidforge.game.render.SpaceSurfaceView
import com.voidforge.game.ui.LoginScreen
import com.voidforge.game.ui.OverlayHost
import com.voidforge.game.ui.SpaceHud
import com.voidforge.game.ui.VoidforgeTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

class MainActivity : ComponentActivity() {

    private lateinit var engine: GameEngine
    private lateinit var audioEngine: VoidforgeAudioEngine
    private var glView: SpaceSurfaceView? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        // Immersive fullscreen landscape gaming
        WindowCompat.setDecorFitsSystemWindows(window, false)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        controller.hide(WindowInsetsCompat.Type.systemBars())
        controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE

        engine = GameEngine(SaveManager(applicationContext))
        audioEngine = VoidforgeAudioEngine(applicationContext)

        setContent {
            VoidforgeTheme {
                val state by engine.state.collectAsState()
                LaunchedEffect(state.settings.ambientMusicEnabled, state.settings.ambientMusicVolume) {
                    audioEngine.applyMusicSettings(state.settings.ambientMusicEnabled, state.settings.ambientMusicVolume)
                }
                LaunchedEffect(Unit) {
                    withContext(Dispatchers.Default) {
                        engine.state.collect { latestState ->
                            audioEngine.onGameStateChanged(latestState)
                        }
                    }
                }
                var showLoginScreen by remember { mutableStateOf(true) }
                Box(modifier = Modifier.fillMaxSize()) {
                    AndroidView(
                        modifier = Modifier.fillMaxSize(),
                        factory = { ctx ->
                            SpaceSurfaceView(
                                context = ctx,
                                stateProvider = { engine.liveState },
                                onTapEntity = { entityId -> engine.selectEntity(entityId) },
                                onDoubleTapEntity = { entityId ->
                                    engine.selectEntity(entityId)
                                    val ent = engine.liveState.entities.firstOrNull { it.id == entityId }
                                    if (ent != null) {
                                        when (ent.type) {
                                            EntityType.STATION,
                                            EntityType.STARGATE,
                                            EntityType.WRECK,
                                            EntityType.STASH,
                                            EntityType.MOON_NODE,
                                            EntityType.SOV_BEACON,
                                            EntityType.RIFT_EXIT -> engine.interactWithEntity(entityId)
                                            else -> engine.focusAllModulesAndDronesOnEntity(entityId)
                                        }
                                    }
                                },
                                onFlyToPoint = { x, z -> engine.flyToPoint(x, z) }
                            ).also {
                                glView = it
                            }
                        }
                    )
                    if (showLoginScreen) {
                        LoginScreen(
                            state = state,
                            engine = engine,
                            onEnterGame = { showLoginScreen = false }
                        )
                    } else {
                        SpaceHud(
                            state = state,
                            engine = engine,
                            rendererProvider = { glView?.spaceRenderer },
                            onResetCamera = { glView?.spaceRenderer?.resetCamera() }
                        )
                        OverlayHost(
                            state = state,
                            engine = engine
                        )
                    }
                }
            }
        }
    }

    override fun dispatchGenericMotionEvent(ev: MotionEvent): Boolean {
        if (ev.actionMasked == MotionEvent.ACTION_SCROLL) {
            val vScroll = ev.getAxisValue(MotionEvent.AXIS_VSCROLL)
            if (vScroll != 0f) {
                val st = engine.liveState
                val density = resources.displayMetrics.density
                val overviewWidthPx = 220f * density * st.settings.hudScale
                val overOverview = ev.x >= (resources.displayMetrics.widthPixels - overviewWidthPx)
                if (st.activeOverlay == ActiveOverlay.NONE && !overOverview) {
                    glView?.zoomCameraByStep(vScroll)
                    return true
                }
            }
        }
        return super.dispatchGenericMotionEvent(ev)
    }

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.action == KeyEvent.ACTION_DOWN) {
            val st = engine.liveState
            if (st.activeOverlay == ActiveOverlay.NONE) {
                when (event.keyCode) {
                    KeyEvent.KEYCODE_EQUALS, KeyEvent.KEYCODE_PLUS, KeyEvent.KEYCODE_NUMPAD_ADD -> {
                        glView?.zoomCameraByStep(1.5f)
                        return true
                    }
                    KeyEvent.KEYCODE_MINUS, KeyEvent.KEYCODE_NUMPAD_SUBTRACT -> {
                        glView?.zoomCameraByStep(-1.5f)
                        return true
                    }
                    KeyEvent.KEYCODE_R -> {
                        glView?.spaceRenderer?.resetCamera()
                        return true
                    }
                    KeyEvent.KEYCODE_F -> {
                        val yaw = glView?.spaceRenderer?.targetYaw?.let { it + kotlin.math.PI.toFloat() }
                        engine.burnForward(yaw)
                        return true
                    }
                    KeyEvent.KEYCODE_B -> {
                        engine.burnOutOfBubble()
                        return true
                    }
                    KeyEvent.KEYCODE_SPACE -> {
                        engine.setFlightMode(FlightMode.IDLE)
                        return true
                    }
                }
            }
        }
        return super.dispatchKeyEvent(event)
    }

    override fun onResume() {
        super.onResume()
        glView?.onResume()
        audioEngine.onResume()
        engine.startLoop()
        engine.syncOnResume()
    }

    override fun onPause() {
        glView?.onPause()
        audioEngine.onPause()
        engine.pauseAndSave()
        super.onPause()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (::audioEngine.isInitialized) {
            audioEngine.onWindowFocusChanged(hasFocus)
        }
    }

    override fun onDestroy() {
        audioEngine.release()
        engine.shutdown()
        super.onDestroy()
    }
}
