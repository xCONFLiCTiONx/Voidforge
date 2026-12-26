package com.voidforge.game.audio

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.util.Log

/**
 * Manages Android AudioManager focus requests and ACTION_AUDIO_BECOMING_NOISY events.
 */
class AudioFocusController(
    private val context: Context,
    private val listener: Listener
) {
    interface Listener {
        fun onAudioFocusGained()
        fun onAudioFocusLost(transient: Boolean)
        fun onAudioFocusDuck(duck: Boolean)
        fun onAudioBecomingNoisy()
    }

    private val audioManager = context.getSystemService(Context.AUDIO_SERVICE) as AudioManager
    private var hasFocus = false
    private var noisyReceiverRegistered = false

    private val audioAttributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_GAME)
        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
        .build()

    private val focusChangeListener = AudioManager.OnAudioFocusChangeListener { focusChange ->
        when (focusChange) {
            AudioManager.AUDIOFOCUS_GAIN -> {
                Log.d(TAG, "Audio focus gained")
                hasFocus = true
                listener.onAudioFocusDuck(false)
                listener.onAudioFocusGained()
            }
            AudioManager.AUDIOFOCUS_LOSS -> {
                Log.d(TAG, "Audio focus lost permanently")
                hasFocus = false
                listener.onAudioFocusLost(transient = false)
            }
            AudioManager.AUDIOFOCUS_LOSS_TRANSIENT -> {
                Log.d(TAG, "Audio focus lost transiently")
                hasFocus = false
                listener.onAudioFocusLost(transient = true)
            }
            AudioManager.AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK -> {
                Log.d(TAG, "Audio focus ducking requested")
                listener.onAudioFocusDuck(true)
            }
        }
    }

    private val focusRequest: AudioFocusRequest = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
        .setAudioAttributes(audioAttributes)
        .setAcceptsDelayedFocusGain(true)
        .setOnAudioFocusChangeListener(focusChangeListener)
        .build()

    private val noisyReceiver = object : BroadcastReceiver() {
        override fun onReceive(ctx: Context?, intent: Intent?) {
            if (intent?.action == AudioManager.ACTION_AUDIO_BECOMING_NOISY) {
                Log.d(TAG, "Audio becoming noisy (e.g. headphones unplugged)")
                listener.onAudioBecomingNoisy()
            }
        }
    }

    @Synchronized
    fun requestFocus(): Boolean {
        registerNoisyReceiver()
        if (hasFocus) return true
        val result = audioManager.requestAudioFocus(focusRequest)
        hasFocus = (result == AudioManager.AUDIOFOCUS_REQUEST_GRANTED)
        if (!hasFocus) {
            Log.w(TAG, "Audio focus request not immediately granted (result=$result)")
        }
        return hasFocus
    }

    @Synchronized
    fun abandonFocus() {
        unregisterNoisyReceiver()
        if (hasFocus) {
            audioManager.abandonAudioFocusRequest(focusRequest)
            hasFocus = false
        }
    }

    @Synchronized
    fun release() {
        abandonFocus()
    }

    private fun registerNoisyReceiver() {
        if (noisyReceiverRegistered) return
        try {
            val filter = IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY)
            context.registerReceiver(noisyReceiver, filter, Context.RECEIVER_NOT_EXPORTED)
            noisyReceiverRegistered = true
        } catch (t: Throwable) {
            Log.e(TAG, "Failed to register ACTION_AUDIO_BECOMING_NOISY receiver", t)
        }
    }

    private fun unregisterNoisyReceiver() {
        if (!noisyReceiverRegistered) return
        try {
            context.unregisterReceiver(noisyReceiver)
        } catch (t: Throwable) {
            Log.w(TAG, "Failed to unregister ACTION_AUDIO_BECOMING_NOISY receiver", t)
        } finally {
            noisyReceiverRegistered = false
        }
    }

    companion object {
        private const val TAG = "VoidforgeAudioFocus"
    }
}
