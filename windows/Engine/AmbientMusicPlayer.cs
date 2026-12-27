using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Wave;

namespace Voidforge.Engine;

/// <summary>
/// Shuffled, continuous ambient space music player for Windows.
/// Starts on a random track each launch and loops through all tracks in shuffled order.
/// </summary>
public sealed class AmbientMusicPlayer : IDisposable
{
    private readonly object _lock = new();
    private readonly List<string> _tracks = new();
    private readonly Random _rng = new();
    private int _trackIndex = -1;
    private string? _lastPlayedTrack;
    private bool _playedIntroTrack;

    private IWavePlayer? _output;
    private AudioFileReader? _reader;
    private bool _enabled = true;
    private float _volume = 0.12f;
    private float EffectiveVolume => Math.Clamp(_volume * 0.50f, 0f, 0.50f);
    private bool _disposed;
    private bool _manualStop;

    public AmbientMusicPlayer()
    {
        try
        {
            string audioDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Audio");
            if (Directory.Exists(audioDir))
            {
                _tracks.AddRange(Directory.GetFiles(audioDir, "ambient_*.mp3")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
        }
        catch { }
    }

    public void Start(bool enabled, float volume)
    {
        lock (_lock)
        {
            _enabled = enabled;
            _volume = Math.Clamp(volume, 0f, 1f);
            if (_disposed || _tracks.Count == 0 || !_enabled || _volume <= 0.001f)
                return;

            ShuffleTracks();
            PlayNextTrackLocked();
        }
    }

    public void ApplySettings(bool enabled, float volume)
    {
        lock (_lock)
        {
            if (_disposed) return;
            float clamped = Math.Clamp(volume, 0f, 1f);
            bool changedEnable = enabled != _enabled;
            bool changedVol = Math.Abs(clamped - _volume) > 0.002f;
            if (!changedEnable && !changedVol) return;

            _enabled = enabled;
            _volume = clamped;

            if (!_enabled || _volume <= 0.001f)
            {
                StopPlaybackLocked();
                return;
            }

            if (_reader != null && _output != null)
            {
                _reader.Volume = EffectiveVolume;
                if (_output.PlaybackState != PlaybackState.Playing)
                    _output.Play();
            }
            else if (_tracks.Count > 0)
            {
                if (_trackIndex < 0) ShuffleTracks();
                PlayNextTrackLocked();
            }
        }
    }

    private void ShuffleTracks()
    {
        for (int i = _tracks.Count - 1; i > 0; i--)
        {
            int j = _rng.Next(i + 1);
            (_tracks[i], _tracks[j]) = (_tracks[j], _tracks[i]);
        }
        // Always play the signature intro track (ambient_01_*) first on launch, then randomize the rest
        if (!_playedIntroTrack)
        {
            int introIdx = _tracks.FindIndex(f =>
                Path.GetFileName(f).StartsWith("ambient_01", StringComparison.OrdinalIgnoreCase));
            if (introIdx > 0)
            {
                (_tracks[0], _tracks[introIdx]) = (_tracks[introIdx], _tracks[0]);
            }
            _playedIntroTrack = true;
        }
        // Avoid repeating the exact same track back-to-back across reshuffles
        else if (_tracks.Count > 1 && _lastPlayedTrack != null && _tracks[0] == _lastPlayedTrack)
        {
            int swapIdx = _rng.Next(1, _tracks.Count);
            (_tracks[0], _tracks[swapIdx]) = (_tracks[swapIdx], _tracks[0]);
        }
        _trackIndex = 0;
    }

    private void PlayNextTrackLocked()
    {
        StopPlaybackLocked();
        if (_disposed || !_enabled || _volume <= 0.001f || _tracks.Count == 0)
            return;

        if (_trackIndex < 0 || _trackIndex >= _tracks.Count)
            ShuffleTracks();

        string path = _tracks[_trackIndex++];
        _lastPlayedTrack = path;

        try
        {
            var reader = new AudioFileReader(path) { Volume = EffectiveVolume };
            var output = new WaveOutEvent();
            output.PlaybackStopped += OnPlaybackStopped;
            output.Init(reader);
            _reader = reader;
            _output = output;
            _manualStop = false;
            output.Play();
        }
        catch
        {
            StopPlaybackLocked();
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        lock (_lock)
        {
            if (_disposed || _manualStop || !_enabled || _volume <= 0.001f)
                return;
            PlayNextTrackLocked();
        }
    }

    private void StopPlaybackLocked()
    {
        _manualStop = true;
        if (_output != null)
        {
            _output.PlaybackStopped -= OnPlaybackStopped;
            try { _output.Stop(); } catch { }
            try { _output.Dispose(); } catch { }
            _output = null;
        }
        if (_reader != null)
        {
            try { _reader.Dispose(); } catch { }
            _reader = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            StopPlaybackLocked();
        }
    }
}
