package com.voidforge.game.audio

import android.content.Context
import android.os.Handler
import android.os.HandlerThread
import android.os.Process
import android.util.Log
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.exoplayer.DefaultLoadControl
import androidx.media3.exoplayer.ExoPlayer
import kotlin.math.abs
import kotlin.math.pow
import kotlin.random.Random

/**
 * Continuous ambient music subsystem backed by AndroidX Media3 ExoPlayer.
 *
 * Runs entirely on a dedicated HandlerThread so preparation, decoding, playlist
 * transitions, and smooth volume ramping never block the UI or OpenGL thread.
 *
 * Features:
 * - Plays `ambient_01*` first on initial launch, then shuffles all ambient tracks.
 * - Avoids immediate repeats across playlist reshuffles.
 * - Gapless track transitions via ExoPlayer's native playlist pre-buffering.
 * - Smooth 60 Hz gain ramping for start/resume/pause/volume/ducking (zero clicks).
 */
class MusicEngine(private val context: Context) {

    private val trackPaths: List<String> = discoverAmbientTracks(context)
    private val thread = HandlerThread("VoidforgeMusic", Process.THREAD_PRIORITY_AUDIO).apply { start() }
    private val handler = Handler(thread.looper)

    private var player: ExoPlayer? = null
    private var playedIntroTrack = false
    private var lastPlayedTrack: String? = null
    private var currentPlaylist: List<String> = emptyList()
    private var consecutiveErrors = 0

    private var enabled = true
    private var rawVolume = 0.12f
    private var duckMultiplier = 1.0f
    private var paused = true
    private var released = false

    private var currentGain = 0f
    private var targetGain = 0f
    private var pauseAfterFade = false
    private var fadeRunnable: Runnable? = null

    init {
        Log.i(TAG, "Discovered ${trackPaths.size} ambient tracks: $trackPaths")
    }

    fun applySettings(enabled: Boolean, volume: Float) {
        postToMusicThread {
            if (released) return@postToMusicThread
            this.enabled = enabled
            this.rawVolume = volume.coerceIn(0f, 1f)
            updatePlaybackState(fadeMs = 150L)
        }
    }

    fun setDucking(ducked: Boolean) {
        postToMusicThread {
            if (released) return@postToMusicThread
            duckMultiplier = if (ducked) 0.25f else 1.0f
            if (!paused && enabled && player != null) {
                rampVolumeTo(computeTargetGain(), durationMs = 250L, pauseOnZero = false)
            }
        }
    }

    fun onResume() {
        postToMusicThread {
            if (released) return@postToMusicThread
            if (!paused && player?.playWhenReady == true) return@postToMusicThread
            paused = false
            updatePlaybackState(fadeMs = 450L)
        }
    }

    fun onPause() {
        postToMusicThread {
            if (released) return@postToMusicThread
            paused = true
            val p = player ?: return@postToMusicThread
            if (p.isPlaying || p.playWhenReady) {
                // Quick 80ms fade-out to avoid click on pause
                rampVolumeTo(0f, durationMs = 80L, pauseOnZero = true)
            }
        }
    }

    fun release() {
        val done = Object()
        var finished = false
        handler.post {
            released = true
            paused = true
            cancelFade()
            try {
                player?.stop()
                player?.release()
            } catch (t: Throwable) {
                Log.w(TAG, "Error releasing ExoPlayer", t)
            } finally {
                player = null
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
        Log.i(TAG, "MusicEngine released")
    }

    fun trackCount(): Int = trackPaths.size

    private fun postToMusicThread(action: () -> Unit) {
        if (!thread.isAlive) return
        handler.post(action)
    }

    private fun computeTargetGain(): Float {
        if (!enabled || paused) return 0f
        val c = rawVolume.coerceIn(0f, 1f)
        // Perceptual curve that stays clearly audible at low default settings (12%) with clean headroom
        val curved = c.toDouble().pow(1.35).toFloat()
        return (curved * 0.85f * duckMultiplier).coerceIn(0f, 0.85f)
    }

    private fun updatePlaybackState(fadeMs: Long) {
        val desired = computeTargetGain()
        if (!enabled || desired <= 0.001f || trackPaths.isEmpty()) {
            val p = player
            if (p != null) {
                rampVolumeTo(0f, durationMs = 80L, pauseOnZero = true)
            }
            return
        }

        val p = ensurePlayer()
        if (p.mediaItemCount == 0) {
            enqueueNextShuffledCycle(p)
        }
        pauseAfterFade = false
        if (!p.playWhenReady) {
            p.volume = currentGain
            p.playWhenReady = true
            if (p.playbackState == Player.STATE_IDLE || p.playbackState == Player.STATE_ENDED) {
                p.prepare()
            }
        }
        rampVolumeTo(desired, durationMs = fadeMs, pauseOnZero = false)
    }

    private fun ensurePlayer(): ExoPlayer {
        player?.let { return it }

        val loadControl = DefaultLoadControl.Builder()
            .setBufferDurationsMs(
                /* minBufferMs = */ 15_000,
                /* maxBufferMs = */ 45_000,
                /* bufferForPlaybackMs = */ 500,
                /* bufferForPlaybackAfterRebufferMs = */ 1_000
            )
            .setPrioritizeTimeOverSizeThresholds(true)
            .build()

        val audioAttrs = AudioAttributes.Builder()
            .setUsage(C.USAGE_GAME)
            .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
            .build()

        val exo = ExoPlayer.Builder(context)
            .setLooper(thread.looper)
            .setLoadControl(loadControl)
            .setAudioAttributes(audioAttrs, /* handleAudioFocus = */ false)
            .build()

        exo.repeatMode = Player.REPEAT_MODE_OFF
        exo.volume = 0f
        currentGain = 0f

        exo.addListener(object : Player.Listener {
            override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) {
                val idx = exo.currentMediaItemIndex
                if (idx in currentPlaylist.indices) {
                    lastPlayedTrack = currentPlaylist[idx]
                    consecutiveErrors = 0
                    Log.i(TAG, "Now playing ambient track: $lastPlayedTrack (reason=$reason)")
                }
            }

            override fun onPlaybackStateChanged(playbackState: Int) {
                if (playbackState == Player.STATE_ENDED && !released && !paused && enabled) {
                    Log.i(TAG, "Ambient playlist cycle ended; enqueueing reshuffled cycle")
                    enqueueNextShuffledCycle(exo)
                    exo.prepare()
                    exo.playWhenReady = true
                }
            }

            override fun onPlayerError(error: PlaybackException) {
                consecutiveErrors++
                Log.e(TAG, "ExoPlayer error (count=$consecutiveErrors): ${error.errorCodeName}", error)
                if (consecutiveErrors <= trackPaths.size.coerceAtLeast(1) && !released && !paused && enabled) {
                    if (exo.hasNextMediaItem()) {
                        exo.seekToNextMediaItem()
                        exo.prepare()
                        exo.playWhenReady = true
                    } else {
                        enqueueNextShuffledCycle(exo)
                        exo.prepare()
                        exo.playWhenReady = true
                    }
                } else {
                    Log.e(TAG, "Too many consecutive music errors; halting playback")
                    exo.playWhenReady = false
                }
            }
        })

        player = exo
        return exo
    }

    private fun enqueueNextShuffledCycle(exo: ExoPlayer) {
        val shuffled = buildNextPlaylist(trackPaths, playedIntroTrack, lastPlayedTrack)
        playedIntroTrack = true
        currentPlaylist = shuffled
        val items = shuffled.map { path -> MediaItem.fromUri("asset:///$path") }
        exo.setMediaItems(items, /* resetPosition = */ true)
        exo.prepare()
        if (shuffled.isNotEmpty()) {
            lastPlayedTrack = shuffled.first()
        }
    }

    private fun cancelFade() {
        fadeRunnable?.let { handler.removeCallbacks(it) }
        fadeRunnable = null
    }

    private fun rampVolumeTo(target: Float, durationMs: Long, pauseOnZero: Boolean) {
        cancelFade()
        targetGain = target.coerceIn(0f, 1f)
        pauseAfterFade = pauseOnZero

        val p = player ?: return
        if (durationMs <= 16L || abs(targetGain - currentGain) < 0.001f) {
            currentGain = targetGain
            p.volume = currentGain
            if (pauseAfterFade && currentGain <= 0.001f) {
                p.playWhenReady = false
            }
            return
        }

        val startGain = currentGain
        val steps = (durationMs / 16L).coerceAtLeast(1L).toInt()
        var step = 0

        val r = object : Runnable {
            override fun run() {
                val activePlayer = player ?: return
                if (released) return
                step++
                val t = (step.toFloat() / steps.toFloat()).coerceIn(0f, 1f)
                // Smoothstep interpolation for click-free volume ramps
                val smooth = t * t * (3f - 2f * t)
                currentGain = startGain + (targetGain - startGain) * smooth
                activePlayer.volume = currentGain.coerceIn(0f, 1f)
                if (step < steps) {
                    handler.postDelayed(this, 16L)
                } else {
                    fadeRunnable = null
                    if (pauseAfterFade && targetGain <= 0.001f) {
                        activePlayer.playWhenReady = false
                    }
                }
            }
        }
        fadeRunnable = r
        handler.postDelayed(r, 16L)
    }

    companion object {
        private const val TAG = "VoidforgeMusicEngine"

        internal fun discoverAmbientTracks(context: Context): List<String> {
            return try {
                context.assets.list("audio")
                    ?.filter {
                        it.startsWith("ambient_", ignoreCase = true) &&
                            (it.endsWith(".m4a", ignoreCase = true) ||
                                it.endsWith(".mp3", ignoreCase = true) ||
                                it.endsWith(".ogg", ignoreCase = true))
                    }
                    ?.sorted()
                    ?.map { "audio/$it" }
                    .orEmpty()
            } catch (t: Throwable) {
                Log.e(TAG, "Failed to list ambient audio assets", t)
                emptyList()
            }
        }

        /**
         * Pure function for playlist ordering (unit-testable):
         * - On first cycle, places `ambient_01*` at index 0.
         * - On subsequent cycles, guarantees index 0 != [lastPlayed] when size > 1.
         */
        internal fun buildNextPlaylist(
            tracks: List<String>,
            playedIntro: Boolean,
            lastPlayed: String?,
            random: Random = Random.Default
        ): List<String> {
            if (tracks.isEmpty()) return emptyList()
            val list = tracks.toMutableList()
            list.shuffle(random)
            if (!playedIntro) {
                val introIdx = list.indexOfFirst {
                    it.substringAfterLast('/').startsWith("ambient_01", ignoreCase = true)
                }
                if (introIdx > 0) {
                    val tmp = list[0]
                    list[0] = list[introIdx]
                    list[introIdx] = tmp
                }
            } else if (list.size > 1 && lastPlayed != null && list[0] == lastPlayed) {
                val swapIdx = random.nextInt(1, list.size)
                val tmp = list[0]
                list[0] = list[swapIdx]
                list[swapIdx] = tmp
            }
            return list
        }
    }
}
