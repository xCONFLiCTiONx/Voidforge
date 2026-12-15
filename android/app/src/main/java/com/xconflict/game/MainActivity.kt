package com.xconflict.game

import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.xconflict.game.engine.GameEngine
import com.xconflict.game.engine.SaveManager
import com.xconflict.game.render.SpaceSurfaceView
import com.xconflict.game.ui.OverlayHost
import com.xconflict.game.ui.SpaceHud
import com.xconflict.game.ui.XConflictTheme

class MainActivity : ComponentActivity() {

    private lateinit var engine: GameEngine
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

        setContent {
            XConflictTheme {
                val state by engine.state.collectAsState()
                Box(modifier = Modifier.fillMaxSize()) {
                    AndroidView(
                        modifier = Modifier.fillMaxSize(),
                        factory = { ctx ->
                            SpaceSurfaceView(
                                context = ctx,
                                stateProvider = { engine.liveState },
                                onTapEntity = { entityId -> engine.selectEntity(entityId) }
                            ).also {
                                glView = it
                            }
                        }
                    )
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

    override fun onResume() {
        super.onResume()
        glView?.onResume()
        engine.startLoop()
        engine.syncOnResume()
    }

    override fun onPause() {
        glView?.onPause()
        engine.pauseAndSave()
        super.onPause()
    }

    override fun onDestroy() {
        engine.shutdown()
        super.onDestroy()
    }
}
