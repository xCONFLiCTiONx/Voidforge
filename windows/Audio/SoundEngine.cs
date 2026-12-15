using System;
using OpenTK.Audio.OpenAL;

namespace Voidforge.Audio;

/// <summary>
/// Procedural PC sci-fi audio engine powered by OpenAL (bundled with OpenTK).
/// Synthesizes warm ambient deep-space synth pad, laser fire, explosions, warp boom, and UI clicks in memory.
/// </summary>
public sealed class SoundEngine : IDisposable
{
    private ALDevice _device;
    private ALContext _context;
    private bool _ready;
    private float _masterVolume = 0.55f;

    private int _bufAmbient, _bufLaser, _bufExplosion, _bufWarp, _bufClick;
    private int _srcAmbient;
    private readonly int[] _sfxSources = new int[8];
    private int _nextSfx;

    public bool Enabled { get; set; } = true;
    public float MasterVolume
    {
        get => _masterVolume;
        set
        {
            _masterVolume = Math.Clamp(value, 0f, 1f);
            if (_ready) AL.Source(_srcAmbient, ALSourcef.Gain, Enabled ? _masterVolume * 0.24f : 0f);
        }
    }

    public void Initialize()
    {
        try
        {
            _device = ALC.OpenDevice(null);
            if (_device == ALDevice.Null) return;
            _context = ALC.CreateContext(_device, (int[]?)null);
            if (_context == ALContext.Null) return;
            ALC.MakeContextCurrent(_context);

            _bufAmbient   = CreateBuffer(SynthAmbientDrone(44100, 4.0f), 44100);
            _bufLaser     = CreateBuffer(SynthLaserPulse(44100, 0.22f), 44100);
            _bufExplosion = CreateBuffer(SynthExplosion(44100, 1.15f), 44100);
            _bufWarp      = CreateBuffer(SynthWarpSurge(44100, 1.4f), 44100);
            _bufClick     = CreateBuffer(SynthUiClick(44100, 0.06f), 44100);

            _srcAmbient = AL.GenSource();
            AL.Source(_srcAmbient, ALSourcei.Buffer, _bufAmbient);
            AL.Source(_srcAmbient, ALSourceb.Looping, true);
            AL.Source(_srcAmbient, ALSourcef.Gain, _masterVolume * 0.24f);
            AL.SourcePlay(_srcAmbient);

            for (int i = 0; i < _sfxSources.Length; i++)
                _sfxSources[i] = AL.GenSource();

            _ready = true;
        }
        catch
        {
            _ready = false;
        }
    }

    public void PlayLaser(float pitch = 1.0f) => PlaySfx(_bufLaser, 0.35f, pitch);
    public void PlayExplosion(float pitch = 1.0f) => PlaySfx(_bufExplosion, 0.72f, pitch);
    public void PlayWarp() => PlaySfx(_bufWarp, 0.58f, 1.0f);
    public void PlayClick(float pitch = 1.0f) => PlaySfx(_bufClick, 0.28f, pitch);

    private void PlaySfx(int buf, float gain, float pitch)
    {
        if (!_ready || !Enabled || buf == 0) return;
        int src = _sfxSources[_nextSfx];
        _nextSfx = (_nextSfx + 1) % _sfxSources.Length;
        AL.SourceStop(src);
        AL.Source(src, ALSourcei.Buffer, buf);
        AL.Source(src, ALSourcef.Gain, gain * _masterVolume);
        AL.Source(src, ALSourcef.Pitch, pitch);
        AL.SourcePlay(src);
    }

    private static int CreateBuffer(short[] pcm, int sampleRate)
    {
        int buf = AL.GenBuffer();
        AL.BufferData(buf, ALFormat.Mono16, pcm, sampleRate);
        return buf;
    }

    private static short[] SynthAmbientDrone(int sr, float sec)
    {
        int n = (int)(sr * sec);
        var data = new short[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            // Warm seamless deep-space fifth chord (55 Hz + 82.5 Hz + 110 Hz + soft shimmer)
            float s = MathF.Sin(2f * MathF.PI * 55f * t) * 0.42f
                    + MathF.Sin(2f * MathF.PI * 82.5f * t) * 0.24f
                    + MathF.Sin(2f * MathF.PI * 110f * t) * 0.16f
                    + MathF.Sin(2f * MathF.PI * 165f * t) * (0.08f + 0.04f * MathF.Sin(2f * MathF.PI * 0.25f * t));
            data[i] = (short)(Math.Clamp(s, -1f, 1f) * 14000f);
        }
        return data;
    }

    private static short[] SynthLaserPulse(int sr, float sec)
    {
        int n = (int)(sr * sec);
        var data = new short[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            float env = MathF.Exp(-t * 16f);
            float freq = 880f * MathF.Exp(-t * 9f) + 180f;
            float s = (MathF.Sin(2f * MathF.PI * freq * t) + 0.35f * MathF.Sin(4f * MathF.PI * freq * t)) * env;
            data[i] = (short)(Math.Clamp(s, -1f, 1f) * 18000f);
        }
        return data;
    }

    private static short[] SynthExplosion(int sr, float sec)
    {
        int n = (int)(sr * sec);
        var data = new short[n];
        var rng = new Random(99);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            float env = MathF.Exp(-t * 3.4f);
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp = lp * 0.88f + white * 0.12f;
            float sub = MathF.Sin(2f * MathF.PI * (65f * MathF.Exp(-t * 2.2f) + 28f) * t);
            float s = (lp * 1.4f + sub * 0.75f) * env;
            data[i] = (short)(Math.Clamp(s, -1f, 1f) * 26000f);
        }
        return data;
    }

    private static short[] SynthWarpSurge(int sr, float sec)
    {
        int n = (int)(sr * sec);
        var data = new short[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            float env = MathF.Sin(MathF.PI * Math.Clamp(t / sec, 0f, 1f));
            float freq = 75f + t * 240f;
            float s = (MathF.Sin(2f * MathF.PI * freq * t) * 0.55f + MathF.Sin(2f * MathF.PI * freq * 1.5f * t) * 0.3f) * env;
            data[i] = (short)(Math.Clamp(s, -1f, 1f) * 20000f);
        }
        return data;
    }

    private static short[] SynthUiClick(int sr, float sec)
    {
        int n = (int)(sr * sec);
        var data = new short[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)sr;
            float env = MathF.Exp(-t * 55f);
            float s = MathF.Sin(2f * MathF.PI * 1320f * t) * env;
            data[i] = (short)(Math.Clamp(s, -1f, 1f) * 14000f);
        }
        return data;
    }

    public void Dispose()
    {
        if (!_ready) return;
        AL.SourceStop(_srcAmbient);
        AL.DeleteSource(_srcAmbient);
        foreach (int s in _sfxSources) AL.DeleteSource(s);
        AL.DeleteBuffer(_bufAmbient);
        AL.DeleteBuffer(_bufLaser);
        AL.DeleteBuffer(_bufExplosion);
        AL.DeleteBuffer(_bufWarp);
        AL.DeleteBuffer(_bufClick);
        ALC.MakeContextCurrent(ALContext.Null);
        ALC.DestroyContext(_context);
        ALC.CloseDevice(_device);
        _ready = false;
    }
}
