#include <jni.h>
#include <android/asset_manager.h>
#include <android/asset_manager_jni.h>
#include <android/log.h>
#include <algorithm>
#include <cmath>
#include <cstring>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

#define STB_VORBIS_HEADER_ONLY
#include "stb_vorbis.c"

#define MINIAUDIO_IMPLEMENTATION
#define MA_NO_ENCODING
#define MA_ENABLE_ONLY_SPECIFIC_BACKENDS
#define MA_ENABLE_AAUDIO
#define MA_ENABLE_OPENSL
#include "miniaudio.h"

#undef STB_VORBIS_HEADER_ONLY
#include "stb_vorbis.c"

#define TAG "VoidforgeMiniAudio"

static constexpr int MAX_SFX_VOICES = 16;
static constexpr uint32_t ENGINE_SAMPLE_RATE = 48000;
static constexpr uint32_t ENGINE_CHANNELS = 2;

struct DecodedSfxClip {
    std::vector<float> samples;
    ma_uint64 frameCount = 0;
};

struct SfxVoice {
    ma_audio_buffer buffer{};
    ma_sound sound{};
    bool initialized = false;
};

static ma_engine gEngine;
static ma_sound_group gMusicGroup;
static ma_sound_group gSfxGroup;
static bool gEngineInit = false;

static ma_decoder gMusicDecoder;
static ma_sound gMusicSound;
static bool gMusicDecoderInit = false;
static bool gMusicSoundInit = false;
static std::vector<uint8_t> gMusicBytes;

static std::map<std::string, std::shared_ptr<DecodedSfxClip>> gSfxClips;
static SfxVoice gSfxVoices[MAX_SFX_VOICES];
static int gNextVoice = 0;

static ma_audio_buffer gIdleBuffer;
static ma_sound gIdleSound;
static bool gIdleInit = false;
static float gCurrentIdleGain = 0.0f;

static ma_audio_buffer gWarpBuffer;
static ma_sound gWarpSound;
static bool gWarpInit = false;
static float gCurrentWarpGain = 0.0f;

static std::mutex gMutex;

static void uninitMusicLocked() {
    if (gMusicSoundInit) {
        ma_sound_uninit(&gMusicSound);
        gMusicSoundInit = false;
    }
    if (gMusicDecoderInit) {
        ma_decoder_uninit(&gMusicDecoder);
        gMusicDecoderInit = false;
    }
    gMusicBytes.clear();
}

static void uninitAllSfxVoicesLocked() {
    for (int i = 0; i < MAX_SFX_VOICES; i++) {
        if (gSfxVoices[i].initialized) {
            ma_sound_uninit(&gSfxVoices[i].sound);
            ma_audio_buffer_uninit(&gSfxVoices[i].buffer);
            gSfxVoices[i].initialized = false;
        }
    }
    if (gIdleInit) {
        ma_sound_uninit(&gIdleSound);
        ma_audio_buffer_uninit(&gIdleBuffer);
        gIdleInit = false;
    }
    gCurrentIdleGain = 0.0f;
    if (gWarpInit) {
        ma_sound_uninit(&gWarpSound);
        ma_audio_buffer_uninit(&gWarpBuffer);
        gWarpInit = false;
    }
    gCurrentWarpGain = 0.0f;
}

static void applyZeroCrossingFades(std::vector<float> &samples, ma_uint64 frames) {
    if (frames <= 8) return;
    ma_uint64 fadeIn = std::min<ma_uint64>(240, frames / 2);  // 5 ms at 48 kHz
    ma_uint64 fadeOut = std::min<ma_uint64>(384, frames / 2); // 8 ms at 48 kHz
    for (ma_uint64 f = 0; f < fadeIn; f++) {
        float g = (float)f / (float)fadeIn;
        samples[f * 2] *= g;
        samples[f * 2 + 1] *= g;
    }
    ma_uint64 outStart = frames - fadeOut;
    for (ma_uint64 f = 0; f < fadeOut; f++) {
        float g = 1.0f - ((float)(f + 1) / (float)fadeOut);
        samples[(outStart + f) * 2] *= g;
        samples[(outStart + f) * 2 + 1] *= g;
    }
}

static void applySeamlessLoopCrossfade(std::vector<float> &samples, ma_uint64 &frames) {
    ma_uint64 cf = 4800; // 100 ms at 48 kHz
    if (frames <= cf * 2) return;
    ma_uint64 outFrames = frames - cf;
    for (ma_uint64 f = 0; f < cf; f++) {
        float fadeIn = (float)f / (float)cf;
        float fadeOut = 1.0f - fadeIn;
        samples[f * 2] = samples[f * 2] * fadeIn + samples[(outFrames + f) * 2] * fadeOut;
        samples[f * 2 + 1] = samples[f * 2 + 1] * fadeIn + samples[(outFrames + f) * 2 + 1] * fadeOut;
    }
    samples.resize(outFrames * 2);
    frames = outFrames;
}

extern "C" JNIEXPORT jboolean JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeInit(JNIEnv *, jobject) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (gEngineInit) return JNI_TRUE;

    ma_engine_config cfg = ma_engine_config_init();
    cfg.channels = ENGINE_CHANNELS;
    cfg.sampleRate = ENGINE_SAMPLE_RATE;
    cfg.periodSizeInMilliseconds = 40;
    cfg.noAutoStart = MA_FALSE;

    ma_result r = ma_engine_init(&cfg, &gEngine);
    if (r != MA_SUCCESS) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "ma_engine_init failed: %d", (int)r);
        return JNI_FALSE;
    }
    if (ma_sound_group_init(&gEngine, 0, nullptr, &gMusicGroup) != MA_SUCCESS ||
        ma_sound_group_init(&gEngine, 0, nullptr, &gSfxGroup) != MA_SUCCESS) {
        ma_engine_uninit(&gEngine);
        __android_log_print(ANDROID_LOG_ERROR, TAG, "ma_sound_group_init failed");
        return JNI_FALSE;
    }

    gEngineInit = true;
    __android_log_print(ANDROID_LOG_INFO, TAG, "miniaudio initialized (backend=%s, rate=%u Hz, ch=%u)",
                        ma_get_backend_name(gEngine.pDevice->pContext->backend),
                        ma_engine_get_sample_rate(&gEngine),
                        ma_engine_get_channels(&gEngine));
    return JNI_TRUE;
}

extern "C" JNIEXPORT jboolean JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativePlayMusicTrack(
        JNIEnv *env, jobject, jobject assetMgrObj, jstring pathStr, jfloat volume) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return JNI_FALSE;

    uninitMusicLocked();

    AAssetManager *mgr = AAssetManager_fromJava(env, assetMgrObj);
    const char *path = env->GetStringUTFChars(pathStr, nullptr);
    AAsset *asset = AAssetManager_open(mgr, path, AASSET_MODE_BUFFER);
    if (!asset) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "Failed to open music asset: %s", path);
        env->ReleaseStringUTFChars(pathStr, path);
        return JNI_FALSE;
    }
    size_t len = (size_t)AAsset_getLength(asset);
    gMusicBytes.resize(len);
    AAsset_read(asset, gMusicBytes.data(), len);
    AAsset_close(asset);

    ma_decoder_config dcfg = ma_decoder_config_init(ma_format_f32, ENGINE_CHANNELS, ma_engine_get_sample_rate(&gEngine));
    ma_result r = ma_decoder_init_memory(gMusicBytes.data(), gMusicBytes.size(), &dcfg, &gMusicDecoder);
    if (r != MA_SUCCESS) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "ma_decoder_init_memory failed (%d) for %s", (int)r, path);
        env->ReleaseStringUTFChars(pathStr, path);
        return JNI_FALSE;
    }
    gMusicDecoderInit = true;

    r = ma_sound_init_from_data_source(&gEngine, &gMusicDecoder, 0, &gMusicGroup, &gMusicSound);
    if (r != MA_SUCCESS) {
        ma_decoder_uninit(&gMusicDecoder);
        gMusicDecoderInit = false;
        __android_log_print(ANDROID_LOG_ERROR, TAG, "ma_sound_init_from_data_source failed (%d) for %s", (int)r, path);
        env->ReleaseStringUTFChars(pathStr, path);
        return JNI_FALSE;
    }
    ma_sound_set_looping(&gMusicSound, MA_FALSE);
    ma_sound_group_set_volume(&gMusicGroup, volume);
    ma_sound_set_fade_in_milliseconds(&gMusicSound, 0.0f, 1.0f, 350);
    ma_sound_start(&gMusicSound);
    gMusicSoundInit = true;

    __android_log_print(ANDROID_LOG_INFO, TAG, "Now playing music: %s (vol=%.3f)", path, volume);
    env->ReleaseStringUTFChars(pathStr, path);
    return JNI_TRUE;
}

extern "C" JNIEXPORT jboolean JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeIsMusicAtEnd(JNIEnv *, jobject) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit || !gMusicSoundInit) return JNI_FALSE;
    return ma_sound_at_end(&gMusicSound) ? JNI_TRUE : JNI_FALSE;
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeSetMusicVolume(JNIEnv *, jobject, jfloat volume) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;
    ma_sound_group_set_volume(&gMusicGroup, std::clamp(volume, 0.0f, 1.0f));
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeStopMusic(JNIEnv *, jobject) {
    std::lock_guard<std::mutex> lock(gMutex);
    uninitMusicLocked();
}

extern "C" JNIEXPORT jboolean JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativePreloadSfx(
        JNIEnv *env, jobject, jobject assetMgrObj, jstring clipIdStr, jstring pathStr, jboolean isLooping) {
    const char *clipId = env->GetStringUTFChars(clipIdStr, nullptr);
    const char *path = env->GetStringUTFChars(pathStr, nullptr);

    AAssetManager *mgr = AAssetManager_fromJava(env, assetMgrObj);
    AAsset *asset = AAssetManager_open(mgr, path, AASSET_MODE_BUFFER);
    if (!asset) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "Failed to open SFX asset: %s", path);
        env->ReleaseStringUTFChars(clipIdStr, clipId);
        env->ReleaseStringUTFChars(pathStr, path);
        return JNI_FALSE;
    }
    size_t len = (size_t)AAsset_getLength(asset);
    std::vector<uint8_t> raw(len);
    AAsset_read(asset, raw.data(), len);
    AAsset_close(asset);

    ma_decoder_config dcfg = ma_decoder_config_init(ma_format_f32, ENGINE_CHANNELS, ENGINE_SAMPLE_RATE);
    ma_uint64 frameCount = 0;
    void *pFrames = nullptr;
    ma_result r = ma_decode_memory(raw.data(), raw.size(), &dcfg, &frameCount, &pFrames);
    if (r != MA_SUCCESS || !pFrames || frameCount == 0) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "ma_decode_memory failed (%d) for %s", (int)r, path);
        env->ReleaseStringUTFChars(clipIdStr, clipId);
        env->ReleaseStringUTFChars(pathStr, path);
        return JNI_FALSE;
    }

    auto clip = std::make_shared<DecodedSfxClip>();
    clip->frameCount = frameCount;
    clip->samples.assign((float *)pFrames, (float *)pFrames + (frameCount * ENGINE_CHANNELS));
    ma_free(pFrames, nullptr);

    if (isLooping) {
        applySeamlessLoopCrossfade(clip->samples, clip->frameCount);
    } else {
        applyZeroCrossingFades(clip->samples, clip->frameCount);
    }

    {
        std::lock_guard<std::mutex> lock(gMutex);
        gSfxClips[clipId] = clip;
    }

    __android_log_print(ANDROID_LOG_INFO, TAG, "Preloaded SFX %s (%s): %llu frames @ %u Hz",
                        clipId, path, (unsigned long long)clip->frameCount, ENGINE_SAMPLE_RATE);
    env->ReleaseStringUTFChars(clipIdStr, clipId);
    env->ReleaseStringUTFChars(pathStr, path);
    return JNI_TRUE;
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeLoadChatTone(JNIEnv *env, jobject, jstring clipIdStr) {
    const char *clipId = env->GetStringUTFChars(clipIdStr, nullptr);
    // Warm, pleasant low-mid sci-fi comm chime (240 Hz -> 300 Hz, 210ms, clearly audible & non-annoying)
    ma_uint64 frames = (ma_uint64)(ENGINE_SAMPLE_RATE * 0.21f);
    auto clip = std::make_shared<DecodedSfxClip>();
    clip->frameCount = frames;
    clip->samples.resize(frames * ENGINE_CHANNELS);
    double phase1 = 0.0;
    double phase2 = 0.0;
    for (ma_uint64 i = 0; i < frames; i++) {
        float t = (float)i / (float)ENGINE_SAMPLE_RATE;
        float env1 = (t < 0.12f) ? (std::min(1.0f, t / 0.012f) * std::exp(-t * 22.0f)) : 0.0f;
        float t2 = t - 0.075f;
        float env2 = (t2 > 0.0f) ? (std::min(1.0f, t2 / 0.012f) * std::exp(-t2 * 18.0f)) : 0.0f;
        phase1 += 2.0 * M_PI * 240.0 / (double)ENGINE_SAMPLE_RATE;
        phase2 += 2.0 * M_PI * 300.0 / (double)ENGINE_SAMPLE_RATE;
        float s1 = (float)(std::sin(phase1) + 0.18 * std::sin(phase1 * 2.0)) * env1;
        float s2 = (float)(std::sin(phase2) + 0.15 * std::sin(phase2 * 2.0)) * env2;
        float s = (s1 * 0.48f + s2 * 0.56f) * 0.58f;
        clip->samples[i * 2] = s;
        clip->samples[i * 2 + 1] = s;
    }
    {
        std::lock_guard<std::mutex> lock(gMutex);
        gSfxClips[clipId] = clip;
    }
    env->ReleaseStringUTFChars(clipIdStr, clipId);
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativePlaySfx(JNIEnv *env, jobject, jstring clipIdStr, jfloat gain) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;

    const char *clipId = env->GetStringUTFChars(clipIdStr, nullptr);
    auto it = gSfxClips.find(clipId);
    env->ReleaseStringUTFChars(clipIdStr, clipId);
    if (it == gSfxClips.end() || !it->second) return;

    const auto &clip = it->second;
    int slot = -1;
    for (int i = 0; i < MAX_SFX_VOICES; i++) {
        int idx = (gNextVoice + i) % MAX_SFX_VOICES;
        if (!gSfxVoices[idx].initialized || ma_sound_at_end(&gSfxVoices[idx].sound) || !ma_sound_is_playing(&gSfxVoices[idx].sound)) {
            slot = idx;
            break;
        }
    }
    if (slot < 0) slot = gNextVoice;
    gNextVoice = (slot + 1) % MAX_SFX_VOICES;

    SfxVoice &v = gSfxVoices[slot];
    if (v.initialized) {
        ma_sound_uninit(&v.sound);
        ma_audio_buffer_uninit(&v.buffer);
        v.initialized = false;
    }

    ma_audio_buffer_config bcfg = ma_audio_buffer_config_init(
            ma_format_f32, ENGINE_CHANNELS, clip->frameCount, clip->samples.data(), nullptr);
    bcfg.sampleRate = ENGINE_SAMPLE_RATE;
    if (ma_audio_buffer_init(&bcfg, &v.buffer) != MA_SUCCESS) return;
    if (ma_sound_init_from_data_source(&gEngine, &v.buffer, 0, &gSfxGroup, &v.sound) != MA_SUCCESS) {
        ma_audio_buffer_uninit(&v.buffer);
        return;
    }
    ma_sound_set_volume(&v.sound, std::clamp(gain, 0.0f, 1.0f));
    ma_sound_start(&v.sound);
    v.initialized = true;
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeSetSfxMasterVolume(JNIEnv *, jobject, jfloat volume) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;
    ma_sound_group_set_volume(&gSfxGroup, std::clamp(volume, 0.0f, 1.0f));
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeSetIdleLoopGain(JNIEnv *env, jobject, jstring clipIdStr, jfloat gain) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;

    float clamped = std::clamp(gain, 0.0f, 1.0f);
    if (std::abs(clamped - gCurrentIdleGain) < 0.001f) return;
    gCurrentIdleGain = clamped;

    if (clamped <= 0.001f) {
        if (gIdleInit) {
            ma_sound_set_fade_in_milliseconds(&gIdleSound, -1.0f, 0.0f, 180);
            ma_sound_set_stop_time_in_milliseconds(&gIdleSound, ma_engine_get_time_in_milliseconds(&gEngine) + 200);
        }
        return;
    }

    if (!gIdleInit) {
        const char *clipId = env->GetStringUTFChars(clipIdStr, nullptr);
        auto it = gSfxClips.find(clipId);
        env->ReleaseStringUTFChars(clipIdStr, clipId);
        if (it == gSfxClips.end() || !it->second) return;
        const auto &clip = it->second;

        ma_audio_buffer_config bcfg = ma_audio_buffer_config_init(
                ma_format_f32, ENGINE_CHANNELS, clip->frameCount, clip->samples.data(), nullptr);
        bcfg.sampleRate = ENGINE_SAMPLE_RATE;
        if (ma_audio_buffer_init(&bcfg, &gIdleBuffer) != MA_SUCCESS) return;
        if (ma_sound_init_from_data_source(&gEngine, &gIdleBuffer, 0, &gSfxGroup, &gIdleSound) != MA_SUCCESS) {
            ma_audio_buffer_uninit(&gIdleBuffer);
            return;
        }
        ma_sound_set_looping(&gIdleSound, MA_TRUE);
        gIdleInit = true;
    }

    ma_sound_set_stop_time_in_milliseconds(&gIdleSound, (ma_uint64)-1);
    if (!ma_sound_is_playing(&gIdleSound)) {
        ma_sound_set_fade_in_milliseconds(&gIdleSound, 0.0f, clamped, 200);
        ma_sound_start(&gIdleSound);
    } else {
        ma_sound_set_fade_in_milliseconds(&gIdleSound, -1.0f, clamped, 180);
    }
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeSetWarpLoopGain(JNIEnv *env, jobject, jstring clipIdStr, jfloat gain) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;

    float clamped = std::clamp(gain, 0.0f, 1.0f);
    if (std::abs(clamped - gCurrentWarpGain) < 0.001f) return;
    gCurrentWarpGain = clamped;

    if (clamped <= 0.001f) {
        if (gWarpInit) {
            ma_sound_set_fade_in_milliseconds(&gWarpSound, -1.0f, 0.0f, 260);
            ma_sound_set_stop_time_in_milliseconds(&gWarpSound, ma_engine_get_time_in_milliseconds(&gEngine) + 280);
        }
        return;
    }

    if (!gWarpInit) {
        const char *clipId = env->GetStringUTFChars(clipIdStr, nullptr);
        auto it = gSfxClips.find(clipId);
        env->ReleaseStringUTFChars(clipIdStr, clipId);
        if (it == gSfxClips.end() || !it->second) return;
        const auto &clip = it->second;

        ma_audio_buffer_config bcfg = ma_audio_buffer_config_init(
                ma_format_f32, ENGINE_CHANNELS, clip->frameCount, clip->samples.data(), nullptr);
        bcfg.sampleRate = ENGINE_SAMPLE_RATE;
        if (ma_audio_buffer_init(&bcfg, &gWarpBuffer) != MA_SUCCESS) return;
        if (ma_sound_init_from_data_source(&gEngine, &gWarpBuffer, 0, &gSfxGroup, &gWarpSound) != MA_SUCCESS) {
            ma_audio_buffer_uninit(&gWarpBuffer);
            return;
        }
        ma_sound_set_looping(&gWarpSound, MA_TRUE);
        gWarpInit = true;
    }

    ma_sound_set_stop_time_in_milliseconds(&gWarpSound, (ma_uint64)-1);
    if (!ma_sound_is_playing(&gWarpSound)) {
        ma_sound_set_fade_in_milliseconds(&gWarpSound, 0.0f, clamped, 280);
        ma_sound_start(&gWarpSound);
    } else {
        ma_sound_set_fade_in_milliseconds(&gWarpSound, -1.0f, clamped, 240);
    }
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeSetPaused(JNIEnv *, jobject, jboolean paused) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;
    if (paused) {
        ma_engine_stop(&gEngine);
    } else {
        ma_engine_start(&gEngine);
    }
}

extern "C" JNIEXPORT void JNICALL
Java_com_voidforge_game_audio_NativeMiniAudioEngine_nativeRelease(JNIEnv *, jobject) {
    std::lock_guard<std::mutex> lock(gMutex);
    if (!gEngineInit) return;
    uninitMusicLocked();
    uninitAllSfxVoicesLocked();
    gSfxClips.clear();
    ma_sound_group_uninit(&gMusicGroup);
    ma_sound_group_uninit(&gSfxGroup);
    ma_engine_uninit(&gEngine);
    gEngineInit = false;
    __android_log_print(ANDROID_LOG_INFO, TAG, "miniaudio engine released");
}
