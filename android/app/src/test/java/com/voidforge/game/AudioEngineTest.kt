package com.voidforge.game

import com.voidforge.game.audio.AudioAssetDecoder
import com.voidforge.game.audio.MusicEngine
import com.voidforge.game.audio.PcmClip
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.random.Random

class AudioEngineTest {

    private val sampleTracks = listOf(
        "audio/ambient_01_hollow_fifth.m4a",
        "audio/ambient_02_the_descent.m4a",
        "audio/ambient_03_elegy_of_the_void.m4a",
        "audio/ambient_04_145_open_world.m4a",
        "audio/ambient_05_2238_open_world.m4a",
        "audio/ambient_06_submerged_organ.m4a"
    )

    @Test
    fun playlistShufflesStartupTrackAndPlaysAllTracksEqually() {
        val firstTracks = mutableSetOf<String>()
        for (seed in 0 until 25) {
            val playlist = MusicEngine.buildNextPlaylist(
                tracks = sampleTracks,
                lastPlayed = null,
                random = Random(seed)
            )
            assertEquals(sampleTracks.size, playlist.size)
            assertEquals(sampleTracks.toSet(), playlist.toSet())
            firstTracks.add(playlist.first())
        }
        assertTrue("Startup track should be shuffled across launches", firstTracks.size > 1)
    }

    @Test
    fun playlistAvoidsImmediateRepeatAcrossReshuffles() {
        var last = sampleTracks.last()
        val playCounts = mutableMapOf<String, Int>()
        for (seed in 0 until 50) {
            val playlist = MusicEngine.buildNextPlaylist(
                tracks = sampleTracks,
                lastPlayed = last,
                random = Random(seed)
            )
            assertEquals(sampleTracks.size, playlist.size)
            assertNotEquals("First track of new cycle must not repeat last played track", last, playlist.first())
            for (t in playlist) {
                playCounts[t] = (playCounts[t] ?: 0) + 1
            }
            last = playlist.last()
        }
        for (t in sampleTracks) {
            assertEquals("Every track must have equal play count", 50, playCounts[t])
        }
    }

    @Test
    fun softChatToneIsValid48kStereoPcm() {
        val clip = AudioAssetDecoder.createSoftChatToneClip("chat")
        assertEquals(PcmClip.TARGET_SAMPLE_RATE, clip.sampleRate)
        assertEquals(PcmClip.TARGET_CHANNELS, clip.channels)
        assertTrue(clip.frameCount > 4000)
        assertEquals(clip.frameCount * 2, clip.samples.size)
        // Ensure non-silent and no clipping
        var maxAbs = 0
        for (s in clip.samples) {
            val a = kotlin.math.abs(s.toInt())
            if (a > maxAbs) maxAbs = a
        }
        assertTrue("Chat tone should be audible", maxAbs > 1000)
        assertTrue("Chat tone should not clip", maxAbs < 20000)
    }

    @Test
    fun seamlessLoopCrossfadeReducesLengthAndBlendsBoundary() {
        val frames = 10_000
        val samples = ShortArray(frames * 2) { idx ->
            if (idx < 2000) 1000 else 10_000
        }
        val clip = PcmClip("idle", samples)
        val looped = AudioAssetDecoder.applySeamlessLoopCrossfade(clip, crossfadeFrames = 1000)
        assertEquals(frames - 1000, looped.frameCount)
        // First sample should be blended with tail (10000 * 1.0 + 1000 * 0.0 = 10000)
        assertEquals(10_000.toShort(), looped.samples[0])
    }
}
