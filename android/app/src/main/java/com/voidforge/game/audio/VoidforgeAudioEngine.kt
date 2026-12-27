package com.voidforge.game.audio

import android.content.Context
import android.util.Log
import com.voidforge.game.model.GameState
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Centralized Android audio engine for Voidforge.
 *
 * Owns:
 * - [MusicEngine] (Media3 ExoPlayer on a dedicated HandlerThread)
 * - [SfxMixerEngine] (48 kHz stereo float PCM mixer on a dedicated URGENT_AUDIO thread)
 * - [AudioFocusController] (AudioManager focus & becoming-noisy receiver)
 * - [GameAudioBridge] (off-UI-thread GameState -> SFX trigger dispatch)
 *
 * All public methods are thread-safe and non-blocking so the UI and OpenGL threads
 * never wait on audio decoding, player preparation, or AudioTrack writes.
 */
class VoidforgeAudioEngine(context: Context) : AudioFocusController.Listener {

    private val appContext = context.applicationContext
    private val nativeAudio = NativeMiniAudioEngine(appContext)
    private val gameAudioBridge = GameAudioBridge(nativeAudio)
    private val focusController = AudioFocusController(appContext, this)
    private val stateExecutor = Executors.newSingleThreadExecutor { r ->
        Thread(r, "VoidforgeAudioBridge").apply { isDaemon = true }
    }

    private val released = AtomicBoolean(false)
    @Volatile private var isActivityResumed = false
    @Volatile private var hasAudioFocus = false

    init {
        nativeAudio.start()
        Log.i(TAG, "VoidforgeAudioEngine initialized (miniaudio native C++ engine)")
    }

    fun applyMusicSettings(enabled: Boolean, volume: Float) {
        if (released.get()) return
        nativeAudio.applyMusicSettings(enabled, volume)
    }

    fun onGameStateChanged(state: GameState) {
        if (released.get()) return
        stateExecutor.execute {
            if (!released.get()) {
                gameAudioBridge.onGameState(state)
            }
        }
    }

    @Synchronized
    fun onResume() {
        if (released.get()) return
        isActivityResumed = true
        hasAudioFocus = focusController.requestFocus()
        if (hasAudioFocus) {
            nativeAudio.onResume()
        }
        Log.d(TAG, "onResume (hasAudioFocus=$hasAudioFocus)")
    }

    @Synchronized
    fun onPause() {
        if (released.get()) return
        isActivityResumed = false
        nativeAudio.onPause()
        focusController.abandonFocus()
        hasAudioFocus = false
        Log.d(TAG, "onPause")
    }

    @Synchronized
    fun onWindowFocusChanged(hasFocus: Boolean) {
        if (released.get()) return
        if (hasFocus && isActivityResumed && hasAudioFocus) {
            nativeAudio.onResume()
        }
    }

    @Synchronized
    fun release() {
        if (!released.compareAndSet(false, true)) return
        isActivityResumed = false
        hasAudioFocus = false
        focusController.release()
        stateExecutor.shutdownNow()
        nativeAudio.release()
        Log.i(TAG, "VoidforgeAudioEngine released")
    }

    // --- AudioFocusController.Listener ---

    @Synchronized
    override fun onAudioFocusGained() {
        if (released.get()) return
        hasAudioFocus = true
        if (isActivityResumed) {
            nativeAudio.onResume()
        }
    }

    @Synchronized
    override fun onAudioFocusLost(transient: Boolean) {
        if (released.get()) return
        hasAudioFocus = false
        nativeAudio.onPause()
    }

    override fun onAudioFocusDuck(duck: Boolean) {
        if (released.get()) return
        nativeAudio.setDucking(duck)
    }

    @Synchronized
    override fun onAudioBecomingNoisy() {
        if (released.get()) return
        nativeAudio.onPause()
    }

    companion object {
        private const val TAG = "VoidforgeAudioEngine"
    }
}
