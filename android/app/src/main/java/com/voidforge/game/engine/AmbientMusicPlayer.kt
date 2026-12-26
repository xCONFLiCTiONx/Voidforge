package com.voidforge.game.engine

import android.content.Context
import android.media.AudioAttributes
import android.media.MediaPlayer
import kotlin.random.Random

/**
 * Shuffled, continuous ambient space music player for Android.
 * Starts on a random track each launch and loops through all tracks in shuffled order.
 */
class AmbientMusicPlayer(private val context: Context) {
    private val tracks: MutableList<String> = mutableListOf()
    private var trackIndex = -1
    private var lastPlayedTrack: String? = null
    private var playedIntroTrack = false
    private var player: MediaPlayer? = null
    private var enabled = true
    private var volume = 0.12f
    private var isPaused = false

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
        // Perceptual quadratic curve + headroom cap to prevent Android AudioFlinger/speaker distortion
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
            try {
                current.setVolume(clamped, clamped)
                if (!isPaused && !current.isPlaying) {
                    current.start()
                }
            } catch (_: Throwable) {
                playNextTrack()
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
            try {
                current.setVolume(volume, volume)
                if (!current.isPlaying) current.start()
            } catch (_: Throwable) {
                playNextTrack()
            }
        } else {
            if (trackIndex < 0) shuffleTracks()
            playNextTrack()
        }
    }

    @Synchronized
    fun onPause() {
        isPaused = true
        try {
            if (player?.isPlaying == true) {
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
        // Always play the signature intro track (ambient_01_*) first on launch, then randomize the rest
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
            val mp = MediaPlayer().apply {
                setAudioAttributes(
                    AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_GAME)
                        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                        .build()
                )
                setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
                afd.close()
                setVolume(volume, volume)
                setOnCompletionListener {
                    synchronized(this@AmbientMusicPlayer) {
                        if (!isPaused && enabled && volume > 0.001f) {
                            playNextTrack()
                        }
                    }
                }
                prepare()
                start()
            }
            player = mp
        } catch (_: Throwable) {
            stopPlayer()
        }
    }

    private fun stopPlayer() {
        val mp = player ?: return
        player = null
        try {
            mp.setOnCompletionListener(null)
            if (mp.isPlaying) mp.stop()
            mp.release()
        } catch (_: Throwable) {
        }
    }
}
