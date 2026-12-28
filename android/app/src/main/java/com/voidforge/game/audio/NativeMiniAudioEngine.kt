package com.voidforge.game.audio

import android.content.Context
import android.content.res.AssetManager
import android.os.Handler
import android.os.HandlerThread
import android.os.Process
import android.util.Log
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.pow

/**
 * Unified native C/C++ audio engine powered by open-source `miniaudio` (AAudio / OpenSL ES).
 *
 * Runs BOTH ambient music (.ogg via stb_vorbis) and polyphonic SFX (.wav + chat tone)
 * through a single 48 kHz stereo native C audio stream — zero JVM/ART/GC pauses,
 * zero ExoPlayer/AudioTrack dual-track contention, zero AudioFlinger resampling.
 */
class NativeMiniAudioEngine(private val context: Context) {

    private val trackPaths: List<String> = MusicEngine.discoverAmbientTracks(context)
        .filter { p ->
            p.endsWith(".ogg", ignoreCase = true) ||
                p.endsWith(".mp3", ignoreCase = true) ||
                p.endsWith(".wav", ignoreCase = true) ||
                p.endsWith(".flac", ignoreCase = true)
        }
    private val thread = HandlerThread("VoidforgeMiniAudioCtrl", Process.THREAD_PRIORITY_BACKGROUND).apply { start() }
    private val handler = Handler(thread.looper)
    private val released = AtomicBoolean(false)

    private var initialized = false
    private var paused = true
    private var musicEnabled = true
    private var rawMusicVolume = 0.12f
    private var sfxMasterGain = 0.5f
    private var duckMultiplier = 1.0f

    private var playedIntroTrack = false
    private var lastPlayedTrack: String? = null
    private var playlist: List<String> = emptyList()
    private var playlistIndex = 0
    private var musicStarted = false

    private val pollRunnable = object : Runnable {
        override fun run() {
            if (released.get() || paused || !musicEnabled || !initialized) return
            if (musicStarted && nativeIsMusicAtEnd()) {
                advanceTrack()
            }
            handler.postDelayed(this, 300L)
        }
    }

    fun start() {
        handler.post {
            if (released.get() || initialized) return@post
            initialized = nativeInit()
            if (!initialized) {
                Log.e(TAG, "Failed to initialize native miniaudio engine")
                return@post
            }
            // Preload all SFX assets into native float PCM memory
            nativeLoadChatTone(SfxMixerEngine.CLIP_CHAT_TONE)
            val assets = context.assets
            val sfxList = listOf(
                Triple(SfxMixerEngine.CLIP_WARP, "audio/sfx_warp.wav", false),
                Triple(SfxMixerEngine.CLIP_WARP_IN, "audio/sfx_warp_in.wav", false),
                Triple(SfxMixerEngine.CLIP_EXPLOSION_1, "audio/sfx_explosion_1.wav", false),
                Triple(SfxMixerEngine.CLIP_EXPLOSION_2, "audio/sfx_explosion_2.wav", false),
                Triple(SfxMixerEngine.CLIP_IMPACT, "audio/sfx_impact.wav", false),
                Triple(SfxMixerEngine.CLIP_LASER, "audio/sfx_laser.wav", false),
                Triple(SfxMixerEngine.CLIP_RAILGUN, "audio/sfx_railgun.wav", false),
                Triple(SfxMixerEngine.CLIP_TACHYON, "audio/sfx_tachyon.wav", false),
                Triple(SfxMixerEngine.CLIP_MISSILE, "audio/sfx_missile.wav", false),
                Triple(SfxMixerEngine.CLIP_ORE_HOLD_FULL, "audio/sfx_ore_hold_full.wav", false),
                Triple("sfx_warp_loop", "audio/sfx_warp_loop.wav", true)
            )
            for ((id, path, loop) in sfxList) {
                if (released.get()) break
                nativePreloadSfx(assets, id, path, loop)
            }
            updateMusicGain()
            updateSfxGain()
            if (!paused && musicEnabled && computeMusicGain() > 0.001f) {
                ensureMusicPlaying()
            }
        }
    }

    fun applyMusicSettings(enabled: Boolean, volume: Float) {
        handler.post {
            if (released.get()) return@post
            musicEnabled = enabled
            rawMusicVolume = volume.coerceIn(0f, 1f)
            if (!initialized) return@post
            val gain = computeMusicGain()
            if (!musicEnabled || gain <= 0.001f) {
                nativeStopMusic()
                musicStarted = false
                handler.removeCallbacks(pollRunnable)
            } else {
                updateMusicGain()
                if (!paused) ensureMusicPlaying()
            }
        }
    }

    fun setMasterVolume(gain: Float) {
        sfxMasterGain = gain.coerceIn(0f, 1f)
        if (initialized && !released.get()) {
            nativeSetSfxMasterVolume(sfxMasterGain * duckMultiplier)
        }
    }

    fun setDucking(ducked: Boolean) {
        duckMultiplier = if (ducked) 0.25f else 1.0f
        if (initialized && !released.get()) {
            updateMusicGain()
            updateSfxGain()
        }
    }

    fun playOneShot(clipId: String, gain: Float, priority: Int = 5) {
        if (released.get() || paused || !initialized) return
        val g = gain.coerceIn(0f, 1f)
        if (g <= 0.001f) return
        nativePlaySfx(clipId, g)
    }

    fun setIdleLoopGain(targetGain: Float) {
        if (released.get() || !initialized) return
        nativeSetIdleLoopGain(SfxMixerEngine.CLIP_SHIP_IDLE, targetGain.coerceIn(0f, 1f))
    }

    fun setWarpLoopGain(targetGain: Float) {
        if (released.get() || !initialized) return
        nativeSetWarpLoopGain("sfx_warp_loop", targetGain.coerceIn(0f, 1f))
    }

    fun onResume() {
        handler.post {
            if (released.get()) return@post
            paused = false
            if (!initialized) return@post
            nativeSetPaused(false)
            updateMusicGain()
            updateSfxGain()
            if (musicEnabled && computeMusicGain() > 0.001f) {
                ensureMusicPlaying()
            }
        }
    }

    fun onPause() {
        handler.post {
            if (released.get()) return@post
            paused = true
            handler.removeCallbacks(pollRunnable)
            if (initialized) {
                nativeSetPaused(true)
            }
        }
    }

    fun release() {
        if (!released.compareAndSet(false, true)) return
        val done = Object()
        var finished = false
        handler.post {
            handler.removeCallbacks(pollRunnable)
            if (initialized) {
                nativeRelease()
                initialized = false
            }
            synchronized(done) {
                finished = true
                done.notifyAll()
            }
        }
        synchronized(done) {
            if (!finished) {
                try {
                    done.wait(1000L)
                } catch (_: InterruptedException) {
                }
            }
        }
        thread.quitSafely()
    }

    private fun computeMusicGain(): Float {
        if (!musicEnabled || paused) return 0f
        return (rawMusicVolume * duckMultiplier).coerceIn(0f, 1.0f)
    }

    private fun updateMusicGain() {
        if (initialized) nativeSetMusicVolume(computeMusicGain())
    }

    private fun updateSfxGain() {
        if (initialized) nativeSetSfxMasterVolume((sfxMasterGain * duckMultiplier).coerceIn(0f, 1f))
    }

    private fun ensureMusicPlaying() {
        if (trackPaths.isEmpty()) return
        if (!musicStarted) {
            advanceTrack()
        }
        handler.removeCallbacks(pollRunnable)
        handler.postDelayed(pollRunnable, 300L)
    }

    private fun advanceTrack() {
        if (trackPaths.isEmpty()) return
        if (playlist.isEmpty() || playlistIndex >= playlist.size) {
            playlist = MusicEngine.buildNextPlaylist(trackPaths, lastPlayedTrack)
            playedIntroTrack = true
            playlistIndex = 0
        }
        val path = playlist[playlistIndex++]
        lastPlayedTrack = path
        musicStarted = nativePlayMusicTrack(context.assets, path, computeMusicGain())
    }

    private external fun nativeInit(): Boolean
    private external fun nativePlayMusicTrack(assetManager: AssetManager, assetPath: String, volume: Float): Boolean
    private external fun nativeIsMusicAtEnd(): Boolean
    private external fun nativeSetMusicVolume(volume: Float)
    private external fun nativeStopMusic()
    private external fun nativePreloadSfx(assetManager: AssetManager, clipId: String, assetPath: String, isLooping: Boolean): Boolean
    private external fun nativeLoadChatTone(clipId: String)
    private external fun nativePlaySfx(clipId: String, gain: Float)
    private external fun nativeSetSfxMasterVolume(volume: Float)
    private external fun nativeSetIdleLoopGain(clipId: String, gain: Float)
    private external fun nativeSetWarpLoopGain(clipId: String, gain: Float)
    private external fun nativeSetPaused(paused: Boolean)
    private external fun nativeRelease()

    companion object {
        private const val TAG = "VoidforgeMiniAudio"
        init {
            System.loadLibrary("voidforge_audio")
        }
    }
}
