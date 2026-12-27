package com.voidforge.game.audio

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import android.os.Process
import android.util.Log
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import kotlin.math.abs
import kotlin.math.tanh

/**
 * Dedicated low-latency polyphonic PCM software mixer for Voidforge SFX.
 *
 * Architecture:
 * - Pre-decodes all SFX assets asynchronously into 48 kHz stereo PCM16 buffers.
 * - Mixes up to [MAX_VOICES] simultaneous voices into a single 48 kHz stereo FLOAT AudioTrack.
 * - Uses per-sample smoothed gain ramping and a tanh soft-clipping limiter so overlapping
 *   explosions, missiles, warps, and ship idle hum never click, clip, or underrun.
 * - Automatically suspends the AudioTrack when no voices are active or when paused.
 */
class SfxMixerEngine(private val context: Context) {

    private class Voice {
        @Volatile var active: Boolean = false
        var clip: PcmClip? = null
        var framePos: Int = 0
        var looping: Boolean = false
        var priority: Int = 0
        var startSeq: Long = 0L
        var currentGain: Float = 0f
        var targetGain: Float = 0f
        var gainStepPerFrame: Float = 0f
        var stopWhenSilent: Boolean = false
    }

    private sealed class MixerCommand {
        class PlayOneShot(val clip: PcmClip, val gain: Float, val priority: Int) : MixerCommand()
        class SetIdleGain(val targetGain: Float, val clip: PcmClip) : MixerCommand()
        object ClearAll : MixerCommand()
    }

    private val clips = ConcurrentHashMap<String, PcmClip>()
    private val commandQueue = ConcurrentLinkedQueue<MixerCommand>()
    private val voices = Array(MAX_VOICES) { Voice() }
    private val sequenceGen = AtomicLong(0L)

    @Volatile private var masterGain = 0.5f
    @Volatile private var duckMultiplier = 1.0f
    @Volatile private var paused = false
    @Volatile private var released = false
    @Volatile private var lastRequestedIdleGain = -1f

    private var idleVoiceIndex = -1
    private var mixerThread: Thread? = null
    private var loaderThread: Thread? = null
    private val wakeLock = Object()
    private val running = AtomicBoolean(false)

    fun start() {
        if (released) return
        if (running.compareAndSet(false, true)) {
            startAssetLoader()
            startMixerThread()
        }
    }

    fun setMasterVolume(gain: Float) {
        masterGain = gain.coerceIn(0f, 1f)
    }

    fun setDucking(ducked: Boolean) {
        duckMultiplier = if (ducked) 0.25f else 1.0f
    }

    fun playOneShot(clipId: String, gain: Float, priority: Int = 5) {
        if (released || paused) return
        val clampedGain = gain.coerceIn(0f, 1f)
        if (clampedGain <= 0.001f) return
        val clip = clips[clipId] ?: return

        commandQueue.offer(MixerCommand.PlayOneShot(clip, clampedGain, priority))
        wakeMixer()
    }

    /**
     * Smoothly drives the continuous ship idle hum loop.
     * Passing targetGain <= 0.001f fades it out cleanly and releases the voice.
     * Deduplicated so repeated identical calls from GameState ticks do zero work.
     */
    fun setIdleLoopGain(targetGain: Float) {
        if (released) return
        val clamped = targetGain.coerceIn(0f, 1f)
        val idleClip = clips[CLIP_SHIP_IDLE] ?: return
        if (abs(clamped - lastRequestedIdleGain) < 0.0005f) return
        lastRequestedIdleGain = clamped

        commandQueue.offer(MixerCommand.SetIdleGain(clamped, idleClip))
        wakeMixer()
    }

    fun onPause() {
        paused = true
        wakeMixer()
    }

    fun onResume() {
        if (released) return
        paused = false
        wakeMixer()
    }

    fun release() {
        released = true
        paused = true
        running.set(false)
        commandQueue.clear()
        wakeMixer()
        try {
            mixerThread?.join(500)
        } catch (_: InterruptedException) {
        }
        mixerThread = null
        loaderThread = null
        for (v in voices) {
            v.active = false
            v.clip = null
        }
        idleVoiceIndex = -1
        lastRequestedIdleGain = -1f
        clips.clear()
    }

    private fun drainCommandsOnAudioThread() {
        while (true) {
            val cmd = commandQueue.poll() ?: break
            when (cmd) {
                is MixerCommand.PlayOneShot -> {
                    val idx = allocateVoiceLocked(cmd.priority)
                    if (idx >= 0) {
                        val v = voices[idx]
                        v.clip = cmd.clip
                        v.framePos = 0
                        v.looping = false
                        v.priority = cmd.priority
                        v.startSeq = sequenceGen.incrementAndGet()
                        v.currentGain = 0f
                        v.targetGain = cmd.gain
                        v.gainStepPerFrame = cmd.gain / ATTACK_FRAMES
                        v.stopWhenSilent = false
                        v.active = true
                    }
                }
                is MixerCommand.SetIdleGain -> {
                    val clamped = cmd.targetGain
                    if (clamped <= 0.001f) {
                        if (idleVoiceIndex >= 0) {
                            val v = voices[idleVoiceIndex]
                            if (v.active) {
                                v.targetGain = 0f
                                v.gainStepPerFrame = (v.currentGain / IDLE_FADE_FRAMES).coerceAtLeast(0.00005f)
                                v.stopWhenSilent = true
                            }
                        }
                    } else if (idleVoiceIndex < 0 || !voices[idleVoiceIndex].active || voices[idleVoiceIndex].clip?.id != CLIP_SHIP_IDLE) {
                        val idx = allocateVoiceLocked(priority = 10)
                        if (idx >= 0) {
                            idleVoiceIndex = idx
                            val v = voices[idx]
                            v.clip = cmd.clip
                            v.framePos = 0
                            v.looping = true
                            v.priority = 10
                            v.startSeq = sequenceGen.incrementAndGet()
                            v.currentGain = 0f
                            v.targetGain = clamped
                            v.gainStepPerFrame = (clamped / IDLE_FADE_FRAMES).coerceAtLeast(0.00005f)
                            v.stopWhenSilent = false
                            v.active = true
                        }
                    } else {
                        val v = voices[idleVoiceIndex]
                        v.targetGain = clamped
                        v.stopWhenSilent = false
                        val diff = abs(clamped - v.currentGain)
                        v.gainStepPerFrame = (diff / IDLE_FADE_FRAMES).coerceAtLeast(0.00005f)
                    }
                }
                MixerCommand.ClearAll -> {
                    for (v in voices) {
                        v.active = false
                        v.clip = null
                    }
                    idleVoiceIndex = -1
                }
            }
        }
    }

    fun loadedClipCount(): Int = clips.size

    private fun allocateVoiceLocked(priority: Int): Int {
        // 1. Prefer an inactive voice
        for (i in voices.indices) {
            if (!voices[i].active) return i
        }
        // 2. Steal the oldest voice with lowest priority (<= requested priority)
        var bestIdx = -1
        var bestPriority = Int.MAX_VALUE
        var oldestSeq = Long.MAX_VALUE
        for (i in voices.indices) {
            val v = voices[i]
            if (v.looping) continue // Never steal the looping idle hum
            if (v.priority <= priority) {
                if (v.priority < bestPriority || (v.priority == bestPriority && v.startSeq < oldestSeq)) {
                    bestPriority = v.priority
                    oldestSeq = v.startSeq
                    bestIdx = i
                }
            }
        }
        return bestIdx
    }

    private fun wakeMixer() {
        synchronized(wakeLock) {
            wakeLock.notifyAll()
        }
    }

    private fun hasActiveVoices(): Boolean {
        for (i in voices.indices) {
            if (voices[i].active) return true
        }
        return false
    }

    private fun startAssetLoader() {
        loaderThread = Thread({
            Process.setThreadPriority(Process.THREAD_PRIORITY_BACKGROUND)
            // Pre-render synthetic chat tone immediately
            clips[CLIP_CHAT_TONE] = AudioAssetDecoder.createSoftChatToneClip(CLIP_CHAT_TONE)

            val assetList = listOf(
                CLIP_WARP to "audio/sfx_warp.wav",
                CLIP_WARP_IN to "audio/sfx_warp_in.wav",
                CLIP_EXPLOSION_1 to "audio/sfx_explosion_1.wav",
                CLIP_EXPLOSION_2 to "audio/sfx_explosion_2.wav",
                CLIP_MISSILE to "audio/sfx_missile.wav",
                CLIP_SHIP_IDLE to "audio/sfx_ship_idle.wav",
                CLIP_ORE_HOLD_FULL to "audio/sfx_ore_hold_full.wav"
            )

            for ((id, path) in assetList) {
                if (released) break
                val decoded = AudioAssetDecoder.decodeAsset(context, path, id)
                if (decoded != null) {
                    clips[id] = if (id == CLIP_SHIP_IDLE) {
                        AudioAssetDecoder.applySeamlessLoopCrossfade(decoded, crossfadeFrames = 4410)
                    } else {
                        AudioAssetDecoder.applyZeroCrossingFades(decoded)
                    }
                }
            }
            Log.i(TAG, "SFX asset loading complete: ${clips.size} clips ready")
        }, "VoidforgeSfxLoader").apply {
            isDaemon = true
            start()
        }
    }

    private fun startMixerThread() {
        mixerThread = Thread({
            Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO)
            runMixerLoop()
        }, "VoidforgeSfxMixer").apply {
            isDaemon = true
            start()
        }
    }

    private fun runMixerLoop() {
        val sampleRate = PcmClip.TARGET_SAMPLE_RATE
        val minBufBytes = AudioTrack.getMinBufferSize(
            sampleRate,
            AudioFormat.CHANNEL_OUT_STEREO,
            AudioFormat.ENCODING_PCM_16BIT
        )
        if (minBufBytes <= 0) {
            Log.e(TAG, "AudioTrack.getMinBufferSize failed: $minBufBytes")
            return
        }

        // "Best Performance" DSP buffer: 8x min buffer (>= 6 mix blocks) to eliminate underruns
        // on emulators and mid-range Android devices under heavy GPU/CPU load.
        val trackBufferBytes = (minBufBytes * 8).coerceAtLeast(MIX_BLOCK_FRAMES * 2 * 2 * 6)
        val audioAttributes = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_GAME)
            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
            .build()
        val audioFormat = AudioFormat.Builder()
            .setSampleRate(sampleRate)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
            .build()

        val track = try {
            AudioTrack.Builder()
                .setAudioAttributes(audioAttributes)
                .setAudioFormat(audioFormat)
                .setBufferSizeInBytes(trackBufferBytes)
                .setTransferMode(AudioTrack.MODE_STREAM)
                .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_NONE)
                .build()
        } catch (t: Throwable) {
            Log.e(TAG, "Failed to create SfxMixerEngine AudioTrack", t)
            return
        }

        Log.i(TAG, "SfxMixerEngine AudioTrack initialized (rate=$sampleRate, PCM16, bufBytes=$trackBufferBytes)")

        val mixBuffer = FloatArray(MIX_BLOCK_FRAMES * 2)
        val outPcm16 = ShortArray(MIX_BLOCK_FRAMES * 2)
        val silenceBlock = ShortArray(MIX_BLOCK_FRAMES * 2)
        var trackPlaying = false
        var smoothedMaster = masterGain * duckMultiplier
        var compGain = 1f
        var drainBlocksRemaining = 0

        try {
            while (running.get() && !released) {
                drainCommandsOnAudioThread()

                val activeNow = !paused && hasActiveVoices()
                if (activeNow) {
                    drainBlocksRemaining = DRAIN_SILENCE_BLOCKS
                } else if (trackPlaying && !paused && drainBlocksRemaining > 0) {
                    // Drain the AudioTrack ring buffer with silence so the tail of the last
                    // SFX plays out completely instead of being hard-cut by pause()+flush().
                    drainBlocksRemaining--
                    track.write(silenceBlock, 0, silenceBlock.size, AudioTrack.WRITE_BLOCKING)
                    continue
                } else {
                    if (trackPlaying) {
                        try {
                            // Smooth 11.6 ms fade-out ramp on pause/stop so waveform reaches exact 0
                            // before pausing/flushing (prevents zero-crossing cut pops).
                            if (paused && hasActiveVoices()) {
                                val fadeFrames = PAUSE_FADE_FRAMES.coerceAtMost(MIX_BLOCK_FRAMES)
                                for (f in 0 until fadeFrames) {
                                    val ramp = 1f - ((f + 1).toFloat() / fadeFrames.toFloat())
                                    val idx = f * 2
                                    outPcm16[idx] = (outPcm16[idx] * ramp).toInt().toShort()
                                    outPcm16[idx + 1] = (outPcm16[idx + 1] * ramp).toInt().toShort()
                                }
                                for (f in fadeFrames until MIX_BLOCK_FRAMES) {
                                    val idx = f * 2
                                    outPcm16[idx] = 0
                                    outPcm16[idx + 1] = 0
                                }
                                track.write(outPcm16, 0, outPcm16.size, AudioTrack.WRITE_BLOCKING)
                            } else {
                                track.write(silenceBlock, 0, silenceBlock.size, AudioTrack.WRITE_BLOCKING)
                            }
                            track.pause()
                            track.flush()
                        } catch (t: Throwable) {
                            Log.w(TAG, "Error pausing/flushing AudioTrack", t)
                        }
                        trackPlaying = false
                        drainBlocksRemaining = 0
                        compGain = 1f
                    }
                    synchronized(wakeLock) {
                        if (running.get() && !released && commandQueue.isEmpty() && (paused || !hasActiveVoices())) {
                            try {
                                wakeLock.wait(250L)
                            } catch (_: InterruptedException) {
                            }
                        }
                    }
                    continue
                }

                if (!trackPlaying) {
                    try {
                        // Pre-fill 2 silent blocks before play() so the AudioTrack never
                        // starts with an empty buffer and underruns on the first HAL callback.
                        track.write(silenceBlock, 0, silenceBlock.size, AudioTrack.WRITE_BLOCKING)
                        track.write(silenceBlock, 0, silenceBlock.size, AudioTrack.WRITE_BLOCKING)
                        track.play()
                        trackPlaying = true
                    } catch (t: Throwable) {
                        Log.e(TAG, "Failed to start AudioTrack", t)
                        Thread.sleep(50L)
                        continue
                    }
                }

                // Clear mix buffer
                mixBuffer.fill(0f)

                // Mix active voices (lock-free: voices are exclusively owned by this audio thread)
                for (vIdx in voices.indices) {
                    val v = voices[vIdx]
                    if (!v.active) continue
                    val clip = v.clip ?: run {
                        v.active = false
                        continue
                    }
                    val pcm = clip.samples
                    val totalFrames = clip.frameCount
                    if (totalFrames <= 0) {
                        v.active = false
                        continue
                    }

                    var pos = v.framePos
                    var gain = v.currentGain
                    val target = v.targetGain
                    val step = v.gainStepPerFrame

                    for (f in 0 until MIX_BLOCK_FRAMES) {
                        if (pos >= totalFrames) {
                            if (v.looping) {
                                pos = 0
                            } else {
                                v.active = false
                                break
                            }
                        }

                        // Per-sample linear gain ramp
                        if (gain < target) {
                            gain = (gain + step).coerceAtMost(target)
                        } else if (gain > target) {
                            gain = (gain - step).coerceAtLeast(target)
                        }

                        if (v.stopWhenSilent && gain <= 0.0001f) {
                            v.active = false
                            break
                        }

                        val sIdx = pos * 2
                        val sampleL = pcm[sIdx] * INV_SHORT_MAX * gain
                        val sampleR = pcm[sIdx + 1] * INV_SHORT_MAX * gain
                        val outIdx = f * 2
                        mixBuffer[outIdx] += sampleL
                        mixBuffer[outIdx + 1] += sampleR
                        pos++
                    }

                    v.framePos = pos
                    v.currentGain = gain
                }

                // Apply smoothed master volume + ducking + Master Compressor/Limiter, convert to PCM16
                val targetMaster = masterGain * duckMultiplier
                for (f in 0 until MIX_BLOCK_FRAMES) {
                    smoothedMaster += (targetMaster - smoothedMaster) * 0.005f
                    val idx = f * 2
                    val rawL = mixBuffer[idx] * smoothedMaster
                    val rawR = mixBuffer[idx + 1] * smoothedMaster

                    // Master Bus Compressor (4:1 above 0.65 threshold, ~1 ms attack, ~80 ms release)
                    val peak = maxOf(abs(rawL), abs(rawR))
                    val desiredCompGain = if (peak > COMP_THRESHOLD) {
                        val compressed = COMP_THRESHOLD + (peak - COMP_THRESHOLD) * COMP_INV_RATIO
                        compressed / peak
                    } else {
                        1f
                    }
                    val coeff = if (desiredCompGain < compGain) COMP_ATTACK_COEFF else COMP_RELEASE_COEFF
                    compGain += (desiredCompGain - compGain) * coeff

                    // Brickwall C1-continuous soft limiter on top of compressor
                    val l = softLimit(rawL * compGain)
                    val r = softLimit(rawR * compGain)
                    outPcm16[idx] = (l * 32767f).toInt().coerceIn(-32768, 32767).toShort()
                    outPcm16[idx + 1] = (r * 32767f).toInt().coerceIn(-32768, 32767).toShort()
                }

                val written = track.write(outPcm16, 0, outPcm16.size, AudioTrack.WRITE_BLOCKING)
                if (written < 0) {
                    Log.e(TAG, "AudioTrack.write error: $written")
                    Thread.sleep(20L)
                }
            }
        } catch (t: Throwable) {
            Log.e(TAG, "Unexpected error in SfxMixerEngine loop", t)
        } finally {
            try {
                if (trackPlaying) {
                    track.pause()
                    track.flush()
                }
                track.release()
            } catch (t: Throwable) {
                Log.w(TAG, "Error releasing AudioTrack", t)
            }
            Log.i(TAG, "SfxMixerEngine AudioTrack released")
        }
    }

    private fun softLimit(x: Float): Float {
        // C1-continuous soft knee: linear below 0.85, smooth tanh saturation from 0.85 -> 1.0
        val ax = abs(x)
        if (ax <= 0.85f) return x
        val excess = ax - 0.85f
        val limited = 0.85f + 0.15f * tanh((excess / 0.15f).toDouble()).toFloat()
        return if (x >= 0f) limited else -limited
    }

    companion object {
        private const val TAG = "VoidforgeSfxMixer"
        private const val MAX_VOICES = 24
        private const val MIX_BLOCK_FRAMES = 2048 // ~46.4 ms at 44.1 kHz ("Best Performance" DSP buffer)
        private const val DRAIN_SILENCE_BLOCKS = 8 // ~371 ms drain before pausing AudioTrack
        private const val PAUSE_FADE_FRAMES = 512  // ~11.6 ms zero-crossing fade-out on pause
        private const val ATTACK_FRAMES = 220      // ~5 ms attack at 44.1 kHz
        private const val IDLE_FADE_FRAMES = 8820  // 200 ms smooth idle fade at 44.1 kHz
        private const val INV_SHORT_MAX = 1f / 32768f

        // Master bus compressor constants (44.1 kHz)
        private const val COMP_THRESHOLD = 0.65f
        private const val COMP_INV_RATIO = 0.25f   // 4:1 compression ratio
        private const val COMP_ATTACK_COEFF = 0.022f  // ~1 ms fast attack
        private const val COMP_RELEASE_COEFF = 0.00028f // ~80 ms smooth release

        const val CLIP_WARP = "sfx_warp"
        const val CLIP_WARP_IN = "sfx_warp_in"
        const val CLIP_EXPLOSION_1 = "sfx_explosion_1"
        const val CLIP_EXPLOSION_2 = "sfx_explosion_2"
        const val CLIP_IMPACT = "sfx_impact"
        const val CLIP_LASER = "sfx_laser"
        const val CLIP_RAILGUN = "sfx_railgun"
        const val CLIP_TACHYON = "sfx_tachyon"
        const val CLIP_MISSILE = "sfx_missile"
        const val CLIP_SHIP_IDLE = "sfx_ship_idle"
        const val CLIP_CHAT_TONE = "sfx_chat_tone"
        const val CLIP_ORE_HOLD_FULL = "sfx_ore_hold_full"
    }
}
