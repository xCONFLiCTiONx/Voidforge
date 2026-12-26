package com.voidforge.game.engine

import android.content.Context
import android.media.AudioAttributes
import android.media.MediaPlayer
import android.os.Handler
import android.os.Looper
import kotlin.random.Random

/**
 * Shuffled, continuous ambient space music player for Android.
 * Uses USAGE_MEDIA + prepareAsync() + smooth fade-in so track starts never stall
 * the UI/GL thread or cause buffer underrun clicks at the beginning of a track.
 */
class AmbientMusicPlayer(private val context: Context) {
    private val tracks: MutableList<String> = mutableListOf()
    private val handler = Handler(Looper.getMainLooper())
    private var trackIndex = -1
    private var lastPlayedTrack: String? = null
    private var playedIntroTrack = false
    private var player: MediaPlayer? = null
    private var isPrepared = false
    private var enabled = true
    private var volume = 0.06f
    private var isPaused = false
    private var fadeRunnable: Runnable? = null

    init {
        try {
            val list = context.assets.list("audio")
                ?.filter { it.startsWith("ambient_", ignoreCase = true) && it.endsWith(".mp3", ignoreCase = true) }
                ?.sorted()
                .orEmpty()
            tracks.addAll(list.map { "audio/$it" })
        } catch (_: Throwable) {
        }
    }

    private fun scaledVolume(raw: Float): Float {
        val c = raw.coerceIn(0f, 1f)
        return (c * c * 0.55f).coerceIn(0f, 0.55f)
    }

    @Synchronized
    fun applySettings(enabled: Boolean, volume: Float) {
        val clamped = scaledVolume(volume)
        this.enabled = enabled
        this.volume = clamped

        if (!enabled || clamped <= 0.001f) {
            stopPlayer()
            return
        }

        val current = player
        if (current != null) {
            if (isPrepared) {
                try {
                    cancelFade()
                    current.setVolume(clamped, clamped)
                    if (!isPaused && !current.isPlaying) {
                        current.start()
                    }
                } catch (_: Throwable) {
                    playNextTrack()
                }
            }
        } else if (!isPaused && tracks.isNotEmpty()) {
            if (trackIndex < 0) shuffleTracks()
            playNextTrack()
        }
    }

    @Synchronized
    fun onResume() {
        isPaused = false
        if (!enabled || volume <= 0.001f || tracks.isEmpty()) return
        val current = player
        if (current != null) {
            if (isPrepared) {
                try {
                    current.setVolume(0f, 0f)
                    if (!current.isPlaying) current.start()
                    startFadeIn(current)
                } catch (_: Throwable) {
                    playNextTrack()
                }
            }
        } else {
            if (trackIndex < 0) shuffleTracks()
            playNextTrack()
        }
    }

    @Synchronized
    fun onPause() {
        isPaused = true
        cancelFade()
        try {
            if (isPrepared && player?.isPlaying == true) {
                player?.pause()
            }
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun release() {
        isPaused = true
        stopPlayer()
    }

    private fun shuffleTracks() {
        tracks.shuffle(Random.Default)
        if (!playedIntroTrack) {
            val introIdx = tracks.indexOfFirst { it.substringAfterLast('/').startsWith("ambient_01", ignoreCase = true) }
            if (introIdx > 0) {
                val tmp = tracks[0]
                tracks[0] = tracks[introIdx]
                tracks[introIdx] = tmp
            }
            playedIntroTrack = true
        } else if (tracks.size > 1 && lastPlayedTrack != null && tracks[0] == lastPlayedTrack) {
            val swapIdx = Random.nextInt(1, tracks.size)
            val tmp = tracks[0]
            tracks[0] = tracks[swapIdx]
            tracks[swapIdx] = tmp
        }
        trackIndex = 0
    }

    private fun cancelFade() {
        fadeRunnable?.let { handler.removeCallbacks(it) }
        fadeRunnable = null
    }

    private fun startFadeIn(mp: MediaPlayer) {
        cancelFade()
        val steps = 12
        var step = 0
        val r = object : Runnable {
            override fun run() {
                synchronized(this@AmbientMusicPlayer) {
                    if (player !== mp || !isPrepared || isPaused || !enabled) return
                    step++
                    val frac = (step.toFloat() / steps.toFloat()).coerceIn(0f, 1f)
                    val v = volume * frac
                    runCatching { mp.setVolume(v, v) }
                    if (step < steps) {
                        handler.postDelayed(this, 45L)
                    } else {
                        fadeRunnable = null
                    }
                }
            }
        }
        fadeRunnable = r
        handler.postDelayed(r, 45L)
    }

    private fun playNextTrack() {
        stopPlayer()
        if (isPaused || !enabled || volume <= 0.001f || tracks.isEmpty()) return
        if (trackIndex < 0 || trackIndex >= tracks.size) {
            shuffleTracks()
        }
        val assetPath = tracks[trackIndex++]
        lastPlayedTrack = assetPath

        try {
            val afd = context.assets.openFd(assetPath)
            val mp = MediaPlayer()
            player = mp
            isPrepared = false
            mp.setAudioAttributes(
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                    .build()
            )
            mp.setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
            afd.close()
            mp.setVolume(0f, 0f)
            mp.setOnPreparedListener { preparedMp ->
                synchronized(this@AmbientMusicPlayer) {
                    if (player !== preparedMp) {
                        runCatching { preparedMp.release() }
                        return@synchronized
                    }
                    isPrepared = true
                    if (!isPaused && enabled && volume > 0.001f) {
                        runCatching {
                            preparedMp.setVolume(0f, 0f)
                            preparedMp.start()
                            startFadeIn(preparedMp)
                        }
                    }
                }
            }
            mp.setOnCompletionListener {
                synchronized(this@AmbientMusicPlayer) {
                    if (!isPaused && enabled && volume > 0.001f) {
                        playNextTrack()
                    }
                }
            }
            mp.setOnErrorListener { _, _, _ ->
                synchronized(this@AmbientMusicPlayer) {
                    stopPlayer()
                }
                true
            }
            mp.prepareAsync()
        } catch (_: Throwable) {
            stopPlayer()
        }
    }

    private fun stopPlayer() {
        cancelFade()
        isPrepared = false
        val mp = player ?: return
        player = null
        try {
            mp.setOnPreparedListener(null)
            mp.setOnCompletionListener(null)
            mp.setOnErrorListener(null)
            if (mp.isPlaying) mp.stop()
            mp.release()
        } catch (_: Throwable) {
        }
    }
}
