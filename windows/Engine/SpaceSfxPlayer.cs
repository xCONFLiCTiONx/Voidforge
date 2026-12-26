using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Voidforge.Model;

namespace Voidforge.Engine;

/// <summary>
/// Distant, vacuum-attenuated space SFX engine for Windows.
/// Mixes a subtle looping ship idle hum with one-shot weapon, explosion, and warp sounds
/// through a single low-latency NAudio mixer.
/// </summary>
public sealed class SpaceSfxPlayer : IDisposable
{
    private const int SampleRate = 44100;
    private const int Channels = 2;

    private readonly object _lock = new();
    private readonly Dictionary<string, float[]> _clips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _rng = new();
    private readonly HashSet<string> _seenBeamIds = new();
    private readonly HashSet<string> _seenShipIds = new();

    private WaveOutEvent? _output;
    private MixingSampleProvider? _mixer;
    private LoopingBufferProvider? _idleProvider;

    private bool _enabled = true;
    private float _volume = 0.18f;
    private bool _disposed;

    private FlightMode _prevFlightMode = FlightMode.Docked;
    private string? _prevSiteId;
    private int _prevMissileCount;
    private long _lastMissileMs;
    private long _lastExplosionMs;
    private long _lastShipSpawnMs;
    private int _prevNpcWarpInCounter;
    private int _prevNpcWarpOutCounter;
    private string? _lastSeenChatMsg;
    private long _lastChatPingMs;

    public SpaceSfxPlayer()
    {
        try
        {
            string audioDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Audio");
            string[] names =
            {
                "sfx_ship_idle",
                "sfx_missile",
                "sfx_explosion_1",
                "sfx_explosion_2",
                "sfx_warp",
                "sfx_warp_in"
            };
            foreach (var name in names)
            {
                string path = Path.Combine(audioDir, name + ".mp3");
                if (File.Exists(path))
                    _clips[name] = LoadClipSamples(path);
            }
            _clips["sfx_chat_ping"] = BuildChatPingSamples();

            if (_clips.Count > 0)
            {
                var format = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);
                _mixer = new MixingSampleProvider(format) { ReadFully = true };

                if (_clips.TryGetValue("sfx_ship_idle", out var idleBuf))
                {
                    _idleProvider = new LoopingBufferProvider(idleBuf, format) { Gain = 0f };
                    _mixer.AddMixerInput(_idleProvider);
                }

                _output = new WaveOutEvent();
                _output.Init(_mixer);
                _output.Play();
            }
        }
        catch
        {
            Dispose();
        }
    }

    private static float[] BuildChatPingSamples()
    {
        // Subtle, low-toned 110ms soft hum blip (185 Hz -> 215 Hz, stereo, no harsh overtones)
        int frames = (int)(SampleRate * 0.11f);
        var buf = new float[frames * Channels];
        double phase = 0.0;
        for (int i = 0; i < frames; i++)
        {
            float t = i / (float)SampleRate;
            float progress = i / (float)frames;
            float env = MathF.Min(1f, t / 0.015f) * MathF.Exp(-t * 24f) * (1f - progress * progress);
            double freq = 185.0 + 30.0 * progress;
            phase += 2.0 * Math.PI * freq / SampleRate;
            float s = (float)(Math.Sin(phase) * env * 0.16);
            buf[i * 2] = s;
            buf[i * 2 + 1] = s;
        }
        return buf;
    }

    private static float[] LoadClipSamples(string path)
    {
        using var reader = new AudioFileReader(path);
        ISampleProvider provider = reader;
        if (reader.WaveFormat.SampleRate != SampleRate)
            provider = new WdlResamplingSampleProvider(provider, SampleRate);
        if (provider.WaveFormat.Channels == 1)
            provider = new MonoToStereoSampleProvider(provider);

        var samples = new List<float>();
        var buf = new float[SampleRate * Channels];
        int read;
        while ((read = provider.Read(buf, 0, buf.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
                samples.Add(buf[i]);
        }
        return samples.ToArray();
    }

    public void Update(GameState s)
    {
        lock (_lock)
        {
            if (_disposed || _mixer == null) return;

            _enabled = s.Settings.SfxEnabled;
            _volume = Math.Clamp(s.Settings.SfxVolume, 0f, 1f);

            bool active = _enabled && _volume > 0.001f;

            // 1. Subtle distant ship idle hum in space (silent when docked)
            if (_idleProvider != null)
            {
                float targetIdle = (active && s.FlightMode != FlightMode.Docked) ? _volume * 0.38f : 0f;
                _idleProvider.TargetGain = targetIdle;
            }

            if (!active)
            {
                _prevFlightMode = s.FlightMode;
                _prevSiteId = s.CurrentSiteId;
                _prevMissileCount = s.Missiles.Count;
                _prevNpcWarpInCounter = s.NpcWarpInSfxCounter;
                _prevNpcWarpOutCounter = s.NpcWarpOutSfxCounter;
                SyncSeenShipsLocked(s);
                return;
            }

            long nowMs = Environment.TickCount64;

            // 2. Warp OUT (ignition away) and Warp IN (arrival deceleration boom)
            bool isWarping = s.FlightMode is FlightMode.Warping or FlightMode.Jumping;
            bool wasWarping = _prevFlightMode is FlightMode.Warping or FlightMode.Jumping;
            bool wasInTransitOrDocked = _prevFlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping;
            if (isWarping && !wasWarping)
            {
                PlayOneShotLocked("sfx_warp", _volume * 0.92f);
            }
            else if (!isWarping && wasWarping && s.FlightMode != FlightMode.Docked)
            {
                PlayOneShotLocked("sfx_warp_in", _volume * 0.88f);
            }
            _prevFlightMode = s.FlightMode;

            // 2b. NPC warp-in & warp-out sounds (subtle distant rumble)
            bool inSpace = s.FlightMode is not (FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping);
            if (!inSpace || wasInTransitOrDocked || _prevSiteId != s.CurrentSiteId)
            {
                _prevSiteId = s.CurrentSiteId;
                _prevNpcWarpInCounter = s.NpcWarpInSfxCounter;
                _prevNpcWarpOutCounter = s.NpcWarpOutSfxCounter;
                SyncSeenShipsLocked(s);
            }
            else
            {
                if (s.NpcWarpInSfxCounter > _prevNpcWarpInCounter && nowMs - _lastShipSpawnMs >= 450)
                {
                    PlayOneShotLocked("sfx_warp_in", _volume * 0.65f);
                    _lastShipSpawnMs = nowMs;
                }
                _prevNpcWarpInCounter = s.NpcWarpInSfxCounter;

                if (s.NpcWarpOutSfxCounter > _prevNpcWarpOutCounter && nowMs - _lastShipSpawnMs >= 450)
                {
                    PlayOneShotLocked("sfx_warp", _volume * 0.62f);
                    _lastShipSpawnMs = nowMs;
                }
                _prevNpcWarpOutCounter = s.NpcWarpOutSfxCounter;

                bool playedSpawn = false;
                for (int i = 0; i < s.Entities.Count; i++)
                {
                    var e = s.Entities[i];
                    if (e.Type is EntityType.PirateRat or EntityType.NpcAlly)
                    {
                        if (_seenShipIds.Add(e.Id) && !playedSpawn && nowMs - _lastShipSpawnMs >= 450)
                        {
                            PlayOneShotLocked("sfx_warp_in", _volume * 0.72f);
                            _lastShipSpawnMs = nowMs;
                            playedSpawn = true;
                        }
                    }
                }
                if (_seenShipIds.Count > 256)
                    SyncSeenShipsLocked(s);
            }

            // 3. Distant vacuum explosions (only real missile/ship/asteroid explosions, not small turret hit sparks)
            if (nowMs - _lastExplosionMs >= 180)
            {
                for (int i = 0; i < s.Explosions.Count; i++)
                {
                    var ex = s.Explosions[i];
                    if (ex.Age < 0.05f && ex.Radius >= 0.80f)
                    {
                        float scale = Math.Clamp(0.65f + ex.Radius * 0.06f, 0.65f, 1.15f);
                        string clip = _rng.Next(2) == 0 ? "sfx_explosion_1" : "sfx_explosion_2";
                        PlayOneShotLocked(clip, _volume * 0.85f * scale);
                        _lastExplosionMs = nowMs;
                        break;
                    }
                }
            }

            // 4. Primary weapon / drone shots (smaller distant impacts; mining is handled as continuous background loop)
            if (s.Beams.Count == 0)
            {
                _seenBeamIds.Clear();
            }
            else
            {
                for (int i = 0; i < s.Beams.Count; i++)
                {
                    _seenBeamIds.Add(s.Beams[i].Id);
                }
                if (_seenBeamIds.Count > 256)
                    _seenBeamIds.Clear();
            }

            // 5. Distant missile launches
            if (s.Missiles.Count > _prevMissileCount && nowMs - _lastMissileMs >= 200)
            {
                PlayOneShotLocked("sfx_missile", _volume * 0.70f);
                _lastMissileMs = nowMs;
            }

            // 6. Incoming Local Chat notification tone (ONLY for [LOCAL] chat messages, never spam logs)
            string? latestChat = null;
            for (int i = 0; i < s.Logs.Count; i++)
            {
                var msg = s.Logs[i].Message;
                if (msg.StartsWith("[LOCAL]", StringComparison.Ordinal))
                {
                    latestChat = msg;
                    break;
                }
            }
            if (latestChat != null && latestChat != _lastSeenChatMsg)
            {
                bool hadPrev = _lastSeenChatMsg != null;
                _lastSeenChatMsg = latestChat;
                if (hadPrev && s.Settings.ChatSoundEnabled && !latestChat.StartsWith("[LOCAL] You:", StringComparison.Ordinal) && nowMs - _lastChatPingMs >= 250)
                {
                    PlayOneShotLocked("sfx_chat_ping", _volume * 0.40f);
                    _lastChatPingMs = nowMs;
                }
            }
            _prevMissileCount = s.Missiles.Count;
        }
    }

    private void SyncSeenShipsLocked(GameState s)
    {
        _seenShipIds.Clear();
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (e.Type is EntityType.PirateRat or EntityType.NpcMiner or EntityType.NpcAlly)
                _seenShipIds.Add(e.Id);
        }
    }

    private void PlayOneShotLocked(string name, float gain)
    {
        if (_mixer == null || !_clips.TryGetValue(name, out var buf) || gain <= 0.001f)
            return;
        _mixer.AddMixerInput(new OneShotBufferProvider(buf, _mixer.WaveFormat, gain));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            if (_output != null)
            {
                try { _output.Stop(); } catch { }
                try { _output.Dispose(); } catch { }
                _output = null;
            }
            _mixer = null;
            _idleProvider = null;
        }
    }

    private sealed class OneShotBufferProvider : ISampleProvider
    {
        private readonly float[] _buf;
        private readonly float _gain;
        private int _pos;
        public WaveFormat WaveFormat { get; }

        public OneShotBufferProvider(float[] buf, WaveFormat fmt, float gain)
        {
            _buf = buf;
            WaveFormat = fmt;
            _gain = gain;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int avail = Math.Min(count, _buf.Length - _pos);
            for (int i = 0; i < avail; i++)
                buffer[offset + i] = _buf[_pos + i] * _gain;
            _pos += avail;
            return avail;
        }
    }

    private sealed class LoopingBufferProvider : ISampleProvider
    {
        private readonly float[] _buf;
        private int _pos;
        public float Gain;
        public float TargetGain;
        public WaveFormat WaveFormat { get; }

        public LoopingBufferProvider(float[] buf, WaveFormat fmt)
        {
            _buf = buf;
            WaveFormat = fmt;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Gain += (TargetGain - Gain) * 0.0005f;
                buffer[offset + i] = _buf[_pos] * Gain;
                _pos++;
                if (_pos >= _buf.Length) _pos = 0;
            }
            return count;
        }
    }
}
