package com.voidforge.game.audio

import android.content.Context
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.util.Log
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.exp
import kotlin.math.min
import kotlin.math.sin

/**
 * Decoded 48 kHz interleaved stereo 16-bit PCM audio clip.
 * All SFX clips are normalized to this format at load time so the real-time mixer
 * never performs sample-rate conversion or memory allocation on the audio thread.
 */
data class PcmClip(
    val id: String,
    val samples: ShortArray,
    val sampleRate: Int = TARGET_SAMPLE_RATE,
    val channels: Int = TARGET_CHANNELS
) {
    val frameCount: Int get() = samples.size / channels

    companion object {
        const val TARGET_SAMPLE_RATE = 44100
        const val TARGET_CHANNELS = 2
    }
}

/**
 * Decodes compressed audio assets (MP3/OGG/WAV) into normalized 48 kHz stereo PCM16
 * using Android's MediaExtractor + MediaCodec on a background thread.
 */
object AudioAssetDecoder {
    private const val TAG = "VoidforgeAudioDecoder"
    private const val TIMEOUT_US = 10_000L

    fun decodeAsset(context: Context, assetPath: String, clipId: String): PcmClip? {
        if (assetPath.endsWith(".wav", ignoreCase = true)) {
            return decodeWavAsset(context, assetPath, clipId)
        }
        return decodeMediaCodecAsset(context, assetPath, clipId)
    }

    /**
     * Fast, bit-exact RIFF/WAV PCM16 reader (zero MediaCodec overhead).
     */
    private fun decodeWavAsset(context: Context, assetPath: String, clipId: String): PcmClip? {
        return try {
            val bytes = context.assets.open(assetPath).use { it.readBytes() }
            if (bytes.size < 44) {
                Log.e(TAG, "WAV asset too small: $assetPath")
                return null
            }
            val buf = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
            // Verify "RIFF" and "WAVE"
            if (bytes[0] != 'R'.code.toByte() || bytes[1] != 'I'.code.toByte() ||
                bytes[2] != 'F'.code.toByte() || bytes[3] != 'F'.code.toByte()
            ) {
                Log.e(TAG, "Invalid RIFF header in $assetPath")
                return null
            }
            var offset = 12
            var channels = 2
            var sampleRate = PcmClip.TARGET_SAMPLE_RATE
            var dataOffset = -1
            var dataSize = 0
            while (offset + 8 <= bytes.size) {
                val id = String(bytes, offset, 4, Charsets.US_ASCII)
                val chunkSize = buf.getInt(offset + 4)
                val chunkStart = offset + 8
                if (id == "fmt " && chunkStart + 16 <= bytes.size) {
                    channels = buf.getShort(chunkStart + 2).toInt()
                    sampleRate = buf.getInt(chunkStart + 4)
                } else if (id == "data") {
                    dataOffset = chunkStart
                    dataSize = chunkSize.coerceAtMost(bytes.size - chunkStart)
                    break
                }
                offset = chunkStart + chunkSize + (chunkSize and 1)
            }
            if (dataOffset < 0 || dataSize < 4) {
                Log.e(TAG, "No PCM data chunk found in WAV: $assetPath")
                return null
            }
            val shortCount = dataSize / 2
            val rawShorts = ShortArray(shortCount)
            ByteBuffer.wrap(bytes, dataOffset, shortCount * 2)
                .order(ByteOrder.LITTLE_ENDIAN)
                .asShortBuffer()
                .get(rawShorts)
            val stereoShorts = normalizeChannels(rawShorts, channels)
            val resampled = if (sampleRate == PcmClip.TARGET_SAMPLE_RATE) {
                stereoShorts
            } else {
                resampleStereo(stereoShorts, sampleRate, PcmClip.TARGET_SAMPLE_RATE)
            }
            Log.i(
                TAG,
                "Loaded PCM WAV $clipId ($assetPath): ${resampled.size / 2} frames @ ${PcmClip.TARGET_SAMPLE_RATE}Hz stereo " +
                    "(${(resampled.size * 2) / 1024}KB)"
            )
            PcmClip(id = clipId, samples = resampled)
        } catch (t: Throwable) {
            Log.e(TAG, "Failed to read WAV asset: $assetPath", t)
            null
        }
    }

    private fun decodeMediaCodecAsset(context: Context, assetPath: String, clipId: String): PcmClip? {
        val extractor = MediaExtractor()
        var codec: MediaCodec? = null
        try {
            context.assets.openFd(assetPath).use { afd ->
                extractor.setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
            }

            var audioTrackIndex = -1
            var inputFormat: MediaFormat? = null
            for (i in 0 until extractor.trackCount) {
                val fmt = extractor.getTrackFormat(i)
                val mime = fmt.getString(MediaFormat.KEY_MIME) ?: continue
                if (mime.startsWith("audio/")) {
                    audioTrackIndex = i
                    inputFormat = fmt
                    break
                }
            }

            if (audioTrackIndex < 0 || inputFormat == null) {
                Log.e(TAG, "No audio track found in asset: $assetPath")
                return null
            }

            extractor.selectTrack(audioTrackIndex)
            val mime = inputFormat.getString(MediaFormat.KEY_MIME)
                ?: run {
                    Log.e(TAG, "Missing MIME type for asset: $assetPath")
                    return null
                }

            var sourceSampleRate = inputFormat.getInteger(MediaFormat.KEY_SAMPLE_RATE)
            var sourceChannels = inputFormat.getInteger(MediaFormat.KEY_CHANNEL_COUNT)

            codec = MediaCodec.createDecoderByType(mime).apply {
                configure(inputFormat, null, null, 0)
                start()
            }

            val rawPcmBytes = ByteArrayOutputStream(256 * 1024)
            val bufferInfo = MediaCodec.BufferInfo()
            var inputDone = false
            var outputDone = false
            var tempBytes = ByteArray(16384)

            while (!outputDone) {
                if (!inputDone) {
                    val inIndex = codec.dequeueInputBuffer(TIMEOUT_US)
                    if (inIndex >= 0) {
                        val inBuf = codec.getInputBuffer(inIndex)
                        if (inBuf != null) {
                            val sampleSize = extractor.readSampleData(inBuf, 0)
                            if (sampleSize < 0) {
                                codec.queueInputBuffer(
                                    inIndex, 0, 0, 0L, MediaCodec.BUFFER_FLAG_END_OF_STREAM
                                )
                                inputDone = true
                            } else {
                                val pts = extractor.sampleTime
                                codec.queueInputBuffer(inIndex, 0, sampleSize, pts, 0)
                                extractor.advance()
                            }
                        }
                    }
                }

                val outIndex = codec.dequeueOutputBuffer(bufferInfo, TIMEOUT_US)
                when {
                    outIndex >= 0 -> {
                        val outBuf = codec.getOutputBuffer(outIndex)
                        if (outBuf != null && bufferInfo.size > 0) {
                            outBuf.position(bufferInfo.offset)
                            outBuf.limit(bufferInfo.offset + bufferInfo.size)
                            if (tempBytes.size < bufferInfo.size) {
                                tempBytes = ByteArray(bufferInfo.size)
                            }
                            outBuf.get(tempBytes, 0, bufferInfo.size)
                            rawPcmBytes.write(tempBytes, 0, bufferInfo.size)
                        }
                        codec.releaseOutputBuffer(outIndex, false)
                        if ((bufferInfo.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) {
                            outputDone = true
                        }
                    }
                    outIndex == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED -> {
                        val outFmt = codec.outputFormat
                        if (outFmt.containsKey(MediaFormat.KEY_SAMPLE_RATE)) {
                            sourceSampleRate = outFmt.getInteger(MediaFormat.KEY_SAMPLE_RATE)
                        }
                        if (outFmt.containsKey(MediaFormat.KEY_CHANNEL_COUNT)) {
                            sourceChannels = outFmt.getInteger(MediaFormat.KEY_CHANNEL_COUNT)
                        }
                    }
                }
            }

            val bytes = rawPcmBytes.toByteArray()
            if (bytes.size < 4) {
                Log.e(TAG, "Decoded PCM is empty for asset: $assetPath")
                return null
            }

            val shortCount = bytes.size / 2
            val rawShorts = ShortArray(shortCount)
            ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().get(rawShorts)

            val stereoShorts = normalizeChannels(rawShorts, sourceChannels)
            val resampled = if (sourceSampleRate == PcmClip.TARGET_SAMPLE_RATE) {
                stereoShorts
            } else {
                resampleStereo(stereoShorts, sourceSampleRate, PcmClip.TARGET_SAMPLE_RATE)
            }

            Log.i(
                TAG,
                "Decoded $clipId ($assetPath): ${resampled.size / 2} frames @ ${PcmClip.TARGET_SAMPLE_RATE}Hz stereo " +
                    "(src=${sourceSampleRate}Hz/${sourceChannels}ch, ${(resampled.size * 2) / 1024}KB)"
            )
            return PcmClip(id = clipId, samples = resampled)
        } catch (t: Throwable) {
            Log.e(TAG, "Failed to decode audio asset: $assetPath", t)
            return null
        } finally {
            try {
                codec?.stop()
            } catch (_: Throwable) {
            }
            try {
                codec?.release()
            } catch (_: Throwable) {
            }
            try {
                extractor.release()
            } catch (_: Throwable) {
            }
        }
    }

    /**
     * Synthesizes the subtle local chat notification tone directly into a normalized
     * 48 kHz stereo PCM clip so it plays through the exact same mixer with zero extra AudioTracks.
     */
    fun createSoftChatToneClip(clipId: String): PcmClip {
        val sampleRate = PcmClip.TARGET_SAMPLE_RATE
        val frames = (sampleRate * 0.11f).toInt()
        val pcm = ShortArray(frames * 2)
        var phase = 0.0
        for (i in 0 until frames) {
            val t = i / sampleRate.toFloat()
            val progress = i / frames.toFloat()
            val env = min(1f, t / 0.015f) * exp(-t * 24f) * (1f - progress * progress)
            val freq = 185.0 + 30.0 * progress
            phase += 2.0 * PI * freq / sampleRate
            val sample = (sin(phase) * env * 0.32).toFloat()
            val s16 = (sample * Short.MAX_VALUE)
                .toInt()
                .coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt())
                .toShort()
            pcm[i * 2] = s16
            pcm[i * 2 + 1] = s16
        }
        return PcmClip(id = clipId, samples = pcm)
    }

    /**
     * Applies tiny fade-in (5 ms) and fade-out (8 ms) ramps to one-shot clips so every
     * clip starts and ends at exact zero amplitude (zero-crossing cut prevention).
     */
    fun applyZeroCrossingFades(
        clip: PcmClip,
        fadeInFrames: Int = 220,   // ~5 ms at 44.1 kHz
        fadeOutFrames: Int = 352   // ~8 ms at 44.1 kHz
    ): PcmClip {
        val totalFrames = clip.frameCount
        if (totalFrames <= 4) return clip
        val out = clip.samples.copyOf()
        val inLen = fadeInFrames.coerceAtMost(totalFrames / 2)
        val outLen = fadeOutFrames.coerceAtMost(totalFrames / 2)

        for (f in 0 until inLen) {
            val g = f.toFloat() / inLen.toFloat()
            val idx = f * 2
            out[idx] = (out[idx] * g).toInt().toShort()
            out[idx + 1] = (out[idx + 1] * g).toInt().toShort()
        }
        val outStart = totalFrames - outLen
        for (f in 0 until outLen) {
            val g = 1f - ((f + 1).toFloat() / outLen.toFloat())
            val idx = (outStart + f) * 2
            out[idx] = (out[idx] * g).toInt().toShort()
            out[idx + 1] = (out[idx + 1] * g).toInt().toShort()
        }
        return clip.copy(samples = out)
    }

    /**
     * Applies a short loop-boundary crossfade to a looping clip so the seam between
     * the end and start of the waveform is guaranteed click-free.
     */
    fun applySeamlessLoopCrossfade(clip: PcmClip, crossfadeFrames: Int = 2400): PcmClip {
        val totalFrames = clip.frameCount
        if (totalFrames <= crossfadeFrames * 2) return clip

        val outFrames = totalFrames - crossfadeFrames
        val out = ShortArray(outFrames * 2)
        // Copy body
        System.arraycopy(clip.samples, 0, out, 0, outFrames * 2)

        // Blend the tail (outFrames .. totalFrames-1) into the head (0 .. crossfadeFrames-1)
        for (f in 0 until crossfadeFrames) {
            val fadeIn = f.toFloat() / crossfadeFrames.toFloat()
            val fadeOut = 1f - fadeIn
            val headIdx = f * 2
            val tailIdx = (outFrames + f) * 2
            val l = (clip.samples[headIdx] * fadeIn + clip.samples[tailIdx] * fadeOut)
                .toInt().coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()
            val r = (clip.samples[headIdx + 1] * fadeIn + clip.samples[tailIdx + 1] * fadeOut)
                .toInt().coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()
            out[headIdx] = l
            out[headIdx + 1] = r
        }
        return clip.copy(samples = out)
    }

    private fun normalizeChannels(input: ShortArray, channels: Int): ShortArray {
        if (channels == 2) return input
        if (channels == 1) {
            val out = ShortArray(input.size * 2)
            for (i in input.indices) {
                val s = input[i]
                out[i * 2] = s
                out[i * 2 + 1] = s
            }
            return out
        }
        val frames = input.size / channels.coerceAtLeast(1)
        val out = ShortArray(frames * 2)
        for (f in 0 until frames) {
            val base = f * channels
            out[f * 2] = input[base]
            out[f * 2 + 1] = input[base + 1]
        }
        return out
    }

    private fun resampleStereo(input: ShortArray, srcRate: Int, dstRate: Int): ShortArray {
        val srcFrames = input.size / 2
        if (srcFrames < 2 || srcRate <= 0) return input
        val dstFrames = ((srcFrames.toLong() * dstRate) / srcRate).toInt().coerceAtLeast(1)
        val out = ShortArray(dstFrames * 2)
        val ratio = srcRate.toDouble() / dstRate.toDouble()

        for (i in 0 until dstFrames) {
            val srcPos = i * ratio
            val idx0 = srcPos.toInt().coerceIn(0, srcFrames - 1)
            val idx1 = (idx0 + 1).coerceAtMost(srcFrames - 1)
            val frac = (srcPos - idx0).toFloat()

            val l0 = input[idx0 * 2].toFloat()
            val r0 = input[idx0 * 2 + 1].toFloat()
            val l1 = input[idx1 * 2].toFloat()
            val r1 = input[idx1 * 2 + 1].toFloat()

            out[i * 2] = (l0 + (l1 - l0) * frac).toInt()
                .coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()
            out[i * 2 + 1] = (r0 + (r1 - r0) * frac).toInt()
                .coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()
        }
        return out
    }
}
