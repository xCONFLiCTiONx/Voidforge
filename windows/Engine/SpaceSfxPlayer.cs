using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Voidforge.Model;

namespace Voidforge.Engine;

/// <summary>
/// Distant, vacuum-attenuated space SFX engine for Windows.
/// Mixes one-shot weapon, cannon, impact, explosion, missile, and warp sounds
/// plus a smoothly faded in-warp tunnel drone through a single low-latency NAudio mixer.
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
    private LoopingBufferProvider? _warpLoopProvider;

    private bool _enabled = true;
    private float _volume = 0.18f;
    private bool _disposed;

    private FlightMode _prevFlightMode = FlightMode.Docked;
    private string? _prevSiteId;
    private int _prevMissileCount;
    private long _lastMissileMs;
    private long _lastExplosionMs;
    private long _lastImpactMs;
    private long _lastWeaponMs;
    private long _lastShipSpawnMs;
    private int _prevNpcWarpInCounter;
    private int _prevNpcWarpOutCounter;
    private string? _lastSeenChatMsg;
    private bool _chatInitialized;
    private long _lastChatPingMs;
    private bool _oreHoldInitialized;
    private bool _wasOreHoldFull;
    private string? _lastOreFullLogMsg;
    private long _lastOreFullMs;

    public SpaceSfxPlayer()
    {
        try
        {
            string audioDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Audio");
            string[] names =
            {
                "sfx_explosion_1",
                "sfx_explosion_2",
                "sfx_impact",
                "sfx_laser",
                "sfx_railgun",
                "sfx_tachyon",
                "sfx_missile",
                "sfx_warp",
                "sfx_warp_in",
                "sfx_warp_loop",
                "sfx_ore_hold_full"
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

                if (_clips.TryGetValue("sfx_warp_loop", out var warpLoopBuf))
                {
                    _warpLoopProvider = new LoopingBufferProvider(warpLoopBuf, format) { Gain = 0f };
                    _mixer.AddMixerInput(_warpLoopProvider);
                }

                _output = new WaveOutEvent { DesiredLatency = 60, NumberOfBuffers = 2 };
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
        // Warm, pleasant low-mid sci-fi comm chime (240 Hz -> 300 Hz, 210ms, clearly audible & non-annoying)
        int frames = (int)(SampleRate * 0.21f);
        var buf = new float[frames * Channels];
        double phase1 = 0.0;
        double phase2 = 0.0;
        for (int i = 0; i < frames; i++)
        {
            float t = i / (float)SampleRate;
            // First warm pulse (0..110ms @ 240 Hz) + gentle second note (75..210ms @ 300 Hz)
            float env1 = t < 0.12f ? MathF.Min(1f, t / 0.012f) * MathF.Exp(-t * 22f) : 0f;
            float t2 = t - 0.075f;
            float env2 = t2 > 0f ? MathF.Min(1f, t2 / 0.012f) * MathF.Exp(-t2 * 18f) : 0f;
            phase1 += 2.0 * Math.PI * 240.0 / SampleRate;
            phase2 += 2.0 * Math.PI * 300.0 / SampleRate;
            float s1 = (float)(Math.Sin(phase1) + 0.18 * Math.Sin(phase1 * 2.0)) * env1;
            float s2 = (float)(Math.Sin(phase2) + 0.15 * Math.Sin(phase2 * 2.0)) * env2;
            float s = (s1 * 0.48f + s2 * 0.56f) * 0.58f;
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

            // 1. Continuous deep sub-harmonic warp tunnel drone while IN warp (snappy fade in/out synced with warp)
            bool isWarpingNow = s.FlightMode is FlightMode.Warping or FlightMode.Jumping;
            bool warpEnding = s.FlightMode == FlightMode.Warping && s.WarpProgress >= 0.94f;
            if (_warpLoopProvider != null)
            {
                float targetWarpLoop = (active && isWarpingNow && !warpEnding) ? _volume * 0.72f : 0f;
                _warpLoopProvider.TargetGain = targetWarpLoop;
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

            // 3. Distant vacuum explosions & weapon/missile impacts
            for (int i = 0; i < s.Explosions.Count; i++)
            {
                var ex = s.Explosions[i];
                if (ex.Age >= 0.05f) continue;
                if (ex.Radius >= 0.80f && nowMs - _lastExplosionMs >= 180)
                {
                    float scale = Math.Clamp(0.65f + ex.Radius * 0.06f, 0.65f, 1.15f);
                    string clip = _rng.Next(2) == 0 ? "sfx_explosion_1" : "sfx_explosion_2";
                    PlayOneShotLocked(clip, _volume * 0.88f * scale);
                    _lastExplosionMs = nowMs;
                    break;
                }
                if (ex.Radius < 0.80f && nowMs - _lastImpactMs >= 110)
                {
                    PlayOneShotLocked("sfx_impact", _volume * 0.62f);
                    _lastImpactMs = nowMs;
                    break;
                }
            }

            // 4. Primary weapons, cannons, drones & combat fire
            if (s.Beams.Count == 0)
            {
                _seenBeamIds.Clear();
            }
            else
            {
                for (int i = 0; i < s.Beams.Count; i++)
                {
                    var b = s.Beams[i];
                    if (!_seenBeamIds.Add(b.Id)) continue;
                    if (b.IsMining || nowMs - _lastWeaponMs < 95) continue;

                    if (b.Id.StartsWith("wpn_", StringComparison.Ordinal))
                    {
                        string clip = "sfx_laser";
                        float gain = 0.72f;
                        if (int.TryParse(b.Id.AsSpan(4), out int slotIdx))
                        {
                            for (int m = 0; m < s.Modules.Count; m++)
                            {
                                if (s.Modules[m].SlotIndex == slotIdx)
                                {
                                    string defId = s.Modules[m].ModuleId;
                                    if (defId.Contains("rail", StringComparison.OrdinalIgnoreCase))
                                    {
                                        clip = "sfx_railgun";
                                        gain = 0.85f;
                                    }
                                    else if (defId.Contains("tachyon", StringComparison.OrdinalIgnoreCase))
                                    {
                                        clip = "sfx_tachyon";
                                        gain = 0.94f;
                                    }
                                    break;
                                }
                            }
                        }
                        PlayOneShotLocked(clip, _volume * gain);
                        _lastWeaponMs = nowMs;
                    }
                    else if (b.Id.StartsWith("nova_", StringComparison.Ordinal))
                    {
                        PlayOneShotLocked("sfx_tachyon", _volume * 0.90f);
                        _lastWeaponMs = nowMs;
                    }
                    else if (b.Id.StartsWith("drone_atk_", StringComparison.Ordinal) ||
                             b.Id.StartsWith("wm_drone_atk_", StringComparison.Ordinal) ||
                             b.Id == "wingman_atk")
                    {
                        PlayOneShotLocked("sfx_laser", _volume * 0.45f);
                        _lastWeaponMs = nowMs;
                    }
                    else if (b.Id.StartsWith("rat_", StringComparison.Ordinal) ||
                             b.Id.StartsWith("sentry_", StringComparison.Ordinal) ||
                             b.Id.StartsWith("pol_", StringComparison.Ordinal) ||
                             b.Id.StartsWith("gank_m_", StringComparison.Ordinal) ||
                             b.Id.StartsWith("war_g_", StringComparison.Ordinal) ||
                             b.Id.StartsWith("npc_kos_", StringComparison.Ordinal) ||
                             b.Id == "station_def_gun")
                    {
                        PlayOneShotLocked("sfx_laser", _volume * 0.36f);
                        _lastWeaponMs = nowMs;
                    }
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
            if (!_chatInitialized)
            {
                _chatInitialized = true;
                _lastSeenChatMsg = latestChat;
            }
            else if (latestChat != null && latestChat != _lastSeenChatMsg)
            {
                _lastSeenChatMsg = latestChat;
                if (s.Settings.ChatSoundEnabled && !latestChat.StartsWith("[LOCAL] You:", StringComparison.Ordinal) && nowMs - _lastChatPingMs >= 250)
                {
                    PlayOneShotLocked("sfx_chat_ping", MathF.Max(_volume * 1.15f, 0.22f));
                    _lastChatPingMs = nowMs;
                }
            }
            _prevMissileCount = s.Missiles.Count;

            // 7. Ore hold full alert (triggers once on fill transition or full-hold mining log, 4s cooldown)
            double oreCap = s.OreHoldCapacityM3();
            double oreUsed = s.OreHoldUsedM3();
            bool isOreHoldFull = oreCap > 0.0 && (oreUsed >= oreCap - 0.5 || oreUsed / oreCap >= 0.995);
            string? latestOreFullLog = null;
            for (int i = 0; i < s.Logs.Count; i++)
            {
                var msg = s.Logs[i].Message;
                if (msg.StartsWith("Ore hold full", StringComparison.OrdinalIgnoreCase))
                {
                    latestOreFullLog = msg;
                    break;
                }
            }
            if (!_oreHoldInitialized)
            {
                _oreHoldInitialized = true;
                _wasOreHoldFull = isOreHoldFull;
                _lastOreFullLogMsg = latestOreFullLog;
            }
            else
            {
                bool becameFull = isOreHoldFull && !_wasOreHoldFull && inSpace;
                bool newFullLog = latestOreFullLog != null && latestOreFullLog != _lastOreFullLogMsg;
                _wasOreHoldFull = isOreHoldFull;
                if (latestOreFullLog != null) _lastOreFullLogMsg = latestOreFullLog;

                if ((becameFull || newFullLog) && nowMs - _lastOreFullMs >= 4000)
                {
                    PlayOneShotLocked("sfx_ore_hold_full", MathF.Max(_volume * 1.10f, 0.22f));
                    _lastOreFullMs = nowMs;
                }
            }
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
            _warpLoopProvider = null;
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
                float coeff = TargetGain > Gain ? 0.00035f : 0.00045f;
                Gain += (TargetGain - Gain) * coeff;
                buffer[offset + i] = _buf[_pos] * Gain;
                _pos++;
                if (_pos >= _buf.Length) _pos = 0;
            }
            return count;
        }
    }
}
