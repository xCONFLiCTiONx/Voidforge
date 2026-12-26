package com.voidforge.game

import android.app.Activity
import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioTrack
import android.media.MediaPlayer
import android.os.Bundle
import android.os.Process
import android.os.SystemClock
import android.util.Log
import android.view.Gravity
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import java.io.BufferedOutputStream
import java.io.File
import java.io.FileOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.PI
import kotlin.math.sin

/**
 * Isolated Android audio diagnostic harness.
 * Completely bypasses Voidforge's game engine, OpenGL, Compose, Media3, and SoundPool.
 *
 * Supports three independent 60-second 440 Hz tests (launchable via UI buttons or
 * `adb shell am start -n com.voidforge.game/.AudioDiagActivity --es test <1|2|3>`):
 *   1: MediaPlayer playing a locally generated 60s 48 kHz 16-bit stereo PCM WAV file
 *   2: AudioTrack MODE_STREAM (48 kHz stereo PCM16, blocking writes, 8x minBufferSize)
 *   3: AudioTrack MODE_STREAM (device native sample rate & buffer, blocking writes, 8x minBufferSize)
 */
class AudioDiagActivity : Activity() {

    private val running = AtomicBoolean(false)
    private var workerThread: Thread? = null
    private var activeMediaPlayer: MediaPlayer? = null
    private lateinit var statusView: TextView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        val layout = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            setBackgroundColor(0xFF121214.toInt())
            setPadding(40, 40, 40, 40)
        }

        statusView = TextView(this).apply {
            text = "Isolated Audio Diagnostic\nSelect a 60s test below"
            textSize = 16f
            setTextColor(0xFFF4F4F5.toInt())
            gravity = Gravity.CENTER
        }

        val btn1 = Button(this).apply {
            text = "Test 1: MediaPlayer (60s 48kHz PCM WAV)"
            setOnClickListener { startTest(1) }
        }
        val btn2 = Button(this).apply {
            text = "Test 2: AudioTrack 48kHz (8x MinBuf)"
            setOnClickListener { startTest(2) }
        }
        val btn3 = Button(this).apply {
            text = "Test 3: AudioTrack Native Rate (8x MinBuf)"
            setOnClickListener { startTest(3) }
        }
        val btn4 = Button(this).apply {
            text = "Test 4: Desktop WAV (44.1kHz Stereo PCM)"
            setOnClickListener { startTest(4) }
        }
        val btnStop = Button(this).apply {
            text = "Stop Active Test"
            setOnClickListener { stopActiveTest() }
        }

        layout.addView(statusView)
        layout.addView(btn1)
        layout.addView(btn2)
        layout.addView(btn3)
        layout.addView(btn4)
        layout.addView(btnStop)
        setContentView(layout)

        val requested = intent?.getStringExtra("test")?.toIntOrNull()
        if (requested in 1..4) {
            startTest(requested!!)
        }
    }

    override fun onPause() {
        stopActiveTest()
        super.onPause()
    }

    private fun stopActiveTest() {
        running.set(false)
        try {
            activeMediaPlayer?.let { mp ->
                if (mp.isPlaying) mp.stop()
                mp.release()
            }
        } catch (t: Throwable) {
            Log.w(TAG, "Error stopping MediaPlayer", t)
        } finally {
            activeMediaPlayer = null
        }
        try {
            workerThread?.join(1000)
        } catch (_: InterruptedException) {
        }
        workerThread = null
        setStatus("Stopped (silence)")
    }

    private fun startTest(testNumber: Int) {
        stopActiveTest()
        running.set(true)
        workerThread = Thread({
            Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO)
            when (testNumber) {
                1 -> runTest1MediaPlayerWav()
                2 -> runTest2AudioTrack48k8x()
                3 -> runTest3AudioTrackNative()
                4 -> runTest4DesktopWav()
            }
        }, "AudioDiagTest$testNumber").apply {
            isDaemon = true
            start()
        }
    }

    private fun setStatus(msg: String) {
        runOnUiThread { statusView.text = msg }
    }

    private fun logOutputDeviceInfo(): Pair<Int, Int> {
        val am = getSystemService(Context.AUDIO_SERVICE) as AudioManager
        val nativeRate = am.getProperty(AudioManager.PROPERTY_OUTPUT_SAMPLE_RATE)?.toIntOrNull() ?: 48000
        val nativeFrames = am.getProperty(AudioManager.PROPERTY_OUTPUT_FRAMES_PER_BUFFER)?.toIntOrNull() ?: 256
        val outputs = am.getDevices(AudioManager.GET_DEVICES_OUTPUTS)
            .joinToString { "${it.productName}(type=${it.type}, rates=${it.sampleRates.joinToString(",")})" }
        Log.i(TAG, "AudioManager nativeRate=${nativeRate}Hz nativeFramesPerBuf=$nativeFrames outputs=[$outputs]")
        return nativeRate to nativeFrames
    }

    private fun runTest1MediaPlayerWav() {
        Log.i(TAG, "=== TEST 1 START: MediaPlayer 60s 48kHz 16-bit stereo PCM WAV ===")
        logOutputDeviceInfo()
        setStatus("Test 1: Generating 60s 48kHz PCM WAV...")

        val wavFile = File(cacheDir, "diag_440_48k_60s.wav")
        val genStart = SystemClock.elapsedRealtime()
        generateWavFile(wavFile, sampleRate = 48000, durationSec = TEST_DURATION_SEC)
        Log.i(TAG, "Test 1: Generated ${wavFile.absolutePath} (${wavFile.length()} bytes) in ${SystemClock.elapsedRealtime() - genStart}ms")

        if (!running.get()) return

        val attrs = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA)
            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
            .build()

        val mp = MediaPlayer()
        activeMediaPlayer = mp
        try {
            mp.setAudioAttributes(attrs)
            mp.setDataSource(wavFile.absolutePath)
            mp.prepare()
            val startMs = SystemClock.elapsedRealtime()
            mp.start()
            val routed = mp.routedDevice
            Log.i(
                TAG,
                "Test 1: MediaPlayer started at t=0ms | sampleRate=48000Hz ch=2(STEREO) duration=${mp.duration}ms " +
                    "routedDevice=${routed?.productName}(type=${routed?.type})"
            )
            setStatus("Test 1 RUNNING: MediaPlayer 48kHz WAV (60s)")

            var nextLogSec = 5
            while (running.get() && mp.isPlaying) {
                val elapsedSec = ((SystemClock.elapsedRealtime() - startMs) / 1000L).toInt()
                if (elapsedSec >= nextLogSec) {
                    Log.i(TAG, "Test 1 [t=${elapsedSec}s]: pos=${mp.currentPosition}ms playing=${mp.isPlaying}")
                    nextLogSec += 5
                }
                Thread.sleep(200)
            }
            val totalMs = SystemClock.elapsedRealtime() - startMs
            Log.i(TAG, "=== TEST 1 COMPLETE: elapsed=${totalMs}ms ===")
            setStatus("Test 1 COMPLETE (${totalMs / 1000}s)")
        } catch (t: Throwable) {
            Log.e(TAG, "Test 1 error", t)
            setStatus("Test 1 ERROR: ${t.message}")
        } finally {
            try {
                if (mp.isPlaying) mp.stop()
                mp.release()
            } catch (_: Throwable) {
            }
            activeMediaPlayer = null
        }
    }

    private fun runTest2AudioTrack48k8x() {
        Log.i(TAG, "=== TEST 2 START: AudioTrack MODE_STREAM 48kHz Stereo 8x MinBuf ===")
        logOutputDeviceInfo()
        runAudioTrackSine(
            testLabel = "Test 2 (48kHz 8x)",
            sampleRate = 48000,
            bufferMultiplier = 8
        )
    }

    private fun runTest3AudioTrackNative() {
        Log.i(TAG, "=== TEST 3 START: AudioTrack MODE_STREAM Native Rate 8x MinBuf ===")
        val (nativeRate, _) = logOutputDeviceInfo()
        runAudioTrackSine(
            testLabel = "Test 3 (Native ${nativeRate}Hz 8x)",
            sampleRate = nativeRate,
            bufferMultiplier = 8
        )
    }

    private fun runTest4DesktopWav() {
        Log.i(TAG, "=== TEST 4 START: MediaPlayer Desktop WAV (clean_audio_test_44100_stereo_pcm.wav) ===")
        logOutputDeviceInfo()
        setStatus("Test 4: Loading clean_audio_test_44100_stereo_pcm.wav...")

        val attrs = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA)
            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
            .build()

        val mp = MediaPlayer()
        activeMediaPlayer = mp
        try {
            mp.setAudioAttributes(attrs)
            assets.openFd("audio/clean_audio_test_44100_stereo_pcm.wav").use { afd ->
                mp.setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
            }
            mp.isLooping = true
            mp.prepare()
            val startMs = SystemClock.elapsedRealtime()
            mp.start()
            val routed = mp.routedDevice
            Log.i(
                TAG,
                "Test 4: MediaPlayer started at t=0ms | asset=audio/clean_audio_test_44100_stereo_pcm.wav " +
                    "duration=${mp.duration}ms looping=true routedDevice=${routed?.productName}(type=${routed?.type})"
            )
            setStatus("Test 4 RUNNING: Desktop WAV (looping)\nclean_audio_test_44100_stereo_pcm.wav")

            var nextLogSec = 5
            while (running.get() && mp.isPlaying) {
                val elapsedSec = ((SystemClock.elapsedRealtime() - startMs) / 1000L).toInt()
                if (elapsedSec >= nextLogSec) {
                    Log.i(TAG, "Test 4 [t=${elapsedSec}s]: pos=${mp.currentPosition}ms playing=${mp.isPlaying}")
                    nextLogSec += 5
                }
                Thread.sleep(200)
            }
            val totalMs = SystemClock.elapsedRealtime() - startMs
            Log.i(TAG, "=== TEST 4 COMPLETE: elapsed=${totalMs}ms ===")
            setStatus("Test 4 STOPPED (${totalMs / 1000}s)")
        } catch (t: Throwable) {
            Log.e(TAG, "Test 4 error", t)
            setStatus("Test 4 ERROR: ${t.message}")
        } finally {
            try {
                if (mp.isPlaying) mp.stop()
                mp.release()
            } catch (_: Throwable) {
            }
            activeMediaPlayer = null
        }
    }

    private fun runAudioTrackSine(testLabel: String, sampleRate: Int, bufferMultiplier: Int) {
        val channelMask = AudioFormat.CHANNEL_OUT_STEREO
        val encoding = AudioFormat.ENCODING_PCM_16BIT
        val minBufBytes = AudioTrack.getMinBufferSize(sampleRate, channelMask, encoding)
        val bufBytes = minBufBytes * bufferMultiplier
        val blockFrames = 1024
        val pcm = ShortArray(blockFrames * 2)

        val attrs = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA)
            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
            .build()
        val format = AudioFormat.Builder()
            .setSampleRate(sampleRate)
            .setEncoding(encoding)
            .setChannelMask(channelMask)
            .build()

        val track = AudioTrack.Builder()
            .setAudioAttributes(attrs)
            .setAudioFormat(format)
            .setBufferSizeInBytes(bufBytes)
            .setTransferMode(AudioTrack.MODE_STREAM)
            .build()

        val startMs = SystemClock.elapsedRealtime()
        var phase = 0.0
        val phaseInc = 2.0 * PI * 440.0 / sampleRate
        val twoPi = 2.0 * PI
        val amplitude = 0.25 * Short.MAX_VALUE // -12 dB

        try {
            track.play()
            val routed = track.routedDevice
            Log.i(
                TAG,
                "$testLabel: AudioTrack started at t=0ms | actualRate=${track.sampleRate}Hz ch=${track.channelCount} " +
                    "minBuf=${minBufBytes}B bufBytes=${bufBytes}B bufFrames=${track.bufferSizeInFrames} " +
                    "routedDevice=${routed?.productName}(type=${routed?.type})"
            )
            setStatus("$testLabel RUNNING (60s)\nrate=${track.sampleRate}Hz buf=${bufBytes}B")

            var nextLogSec = 5
            val targetMs = TEST_DURATION_SEC * 1000L
            while (running.get() && (SystemClock.elapsedRealtime() - startMs) < targetMs) {
                for (i in 0 until blockFrames) {
                    val s = (sin(phase) * amplitude).toInt().toShort()
                    pcm[i * 2] = s
                    pcm[i * 2 + 1] = s
                    phase += phaseInc
                    if (phase >= twoPi) phase -= twoPi
                }
                val written = track.write(pcm, 0, pcm.size, AudioTrack.WRITE_BLOCKING)
                if (written < 0) {
                    Log.e(TAG, "$testLabel: AudioTrack.write error=$written")
                    break
                }
                val elapsedSec = ((SystemClock.elapsedRealtime() - startMs) / 1000L).toInt()
                if (elapsedSec >= nextLogSec) {
                    Log.i(
                        TAG,
                        "$testLabel [t=${elapsedSec}s]: underrunCount=${track.underrunCount} " +
                            "headPos=${track.playbackHeadPosition}"
                    )
                    nextLogSec += 5
                }
            }
            val totalMs = SystemClock.elapsedRealtime() - startMs
            Log.i(
                TAG,
                "=== $testLabel COMPLETE: elapsed=${totalMs}ms finalUnderrunCount=${track.underrunCount} ==="
            )
            setStatus("$testLabel COMPLETE (${totalMs / 1000}s)\nunderruns=${track.underrunCount}")
        } catch (t: Throwable) {
            Log.e(TAG, "$testLabel error", t)
            setStatus("$testLabel ERROR: ${t.message}")
        } finally {
            try {
                track.pause()
                track.flush()
                track.release()
            } catch (_: Throwable) {
            }
        }
    }

    private fun generateWavFile(file: File, sampleRate: Int, durationSec: Int) {
        val channels = 2
        val bitsPerSample = 16
        val totalFrames = sampleRate * durationSec
        val dataBytes = totalFrames * channels * (bitsPerSample / 8)
        val byteRate = sampleRate * channels * (bitsPerSample / 8)
        val blockAlign = channels * (bitsPerSample / 8)

        BufferedOutputStream(FileOutputStream(file), 65536).use { out ->
            val header = ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN)
            header.put("RIFF".toByteArray(Charsets.US_ASCII))
            header.putInt(36 + dataBytes)
            header.put("WAVE".toByteArray(Charsets.US_ASCII))
            header.put("fmt ".toByteArray(Charsets.US_ASCII))
            header.putInt(16) // PCM fmt chunk size
            header.putShort(1) // PCM format
            header.putShort(channels.toShort())
            header.putInt(sampleRate)
            header.putInt(byteRate)
            header.putShort(blockAlign.toShort())
            header.putShort(bitsPerSample.toShort())
            header.put("data".toByteArray(Charsets.US_ASCII))
            header.putInt(dataBytes)
            out.write(header.array())

            val chunkFrames = 4096
            val chunkBytes = ByteArray(chunkFrames * 4)
            val bb = ByteBuffer.wrap(chunkBytes).order(ByteOrder.LITTLE_ENDIAN)
            var phase = 0.0
            val phaseInc = 2.0 * PI * 440.0 / sampleRate
            val twoPi = 2.0 * PI
            val amplitude = 0.25 * Short.MAX_VALUE

            var writtenFrames = 0
            while (writtenFrames < totalFrames) {
                val n = minOf(chunkFrames, totalFrames - writtenFrames)
                bb.clear()
                for (i in 0 until n) {
                    val s = (sin(phase) * amplitude).toInt().toShort()
                    bb.putShort(s)
                    bb.putShort(s)
                    phase += phaseInc
                    if (phase >= twoPi) phase -= twoPi
                }
                out.write(chunkBytes, 0, n * 4)
                writtenFrames += n
            }
        }
    }

    companion object {
        private const val TAG = "AudioDiag440"
        private const val TEST_DURATION_SEC = 60
    }
}
