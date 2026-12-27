// Voidforge Browser Demo — Chrome/Browser Autoplay-Compliant Audio Engine
// Unlocks Web Audio API + ambient music cleanly on first user gesture.

window.VF_AUDIO = (() => {
  let ctx = null;
  let masterGain = null;
  let musicGain = null;
  let sfxGain = null;
  let unlocked = false;
  let muted = false;
  let musicVolume = 0.42;
  let sfxVolume = 0.65;

  const sfxBuffers = new Map();
  let ambientEl = null;
  let ambientIndex = 0;
  const AMBIENT_TRACKS = [
    'assets/audio/ambient_01_hollow_fifth.mp3',
    'assets/audio/ambient_08_neon_horizon.mp3',
  ];

  const SFX_MAP = {
    laser: 'assets/audio/sfx_laser.mp3',
    railgun: 'assets/audio/sfx_railgun.mp3',
    missile: 'assets/audio/sfx_missile.mp3',
    impact: 'assets/audio/sfx_impact.mp3',
    explosion1: 'assets/audio/sfx_explosion_1.mp3',
    explosion2: 'assets/audio/sfx_explosion_2.mp3',
    warp: 'assets/audio/sfx_warp.mp3',
    warp_in: 'assets/audio/sfx_warp_in.mp3',
  };

  function ensureContext() {
    if (!ctx) {
      const AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return null;
      ctx = new AC();
      masterGain = ctx.createGain();
      musicGain = ctx.createGain();
      sfxGain = ctx.createGain();
      masterGain.gain.value = muted ? 0 : 1;
      musicGain.gain.value = musicVolume;
      sfxGain.gain.value = sfxVolume;
      musicGain.connect(masterGain);
      sfxGain.connect(masterGain);
      masterGain.connect(ctx.destination);
    }
    return ctx;
  }

  async function preloadSfx() {
    const ac = ensureContext();
    if (!ac) return;
    const entries = Object.entries(SFX_MAP);
    await Promise.all(entries.map(async ([key, url]) => {
      if (sfxBuffers.has(key)) return;
      try {
        const res = await fetch(url);
        if (!res.ok) return;
        const arr = await res.arrayBuffer();
        const buf = await ac.decodeAudioData(arr);
        sfxBuffers.set(key, buf);
      } catch (_) {
        // Ignore individual decode errors
      }
    }));
  }

  function startAmbient() {
    if (muted) return;
    if (!ambientEl) {
      ambientEl = new Audio(AMBIENT_TRACKS[ambientIndex]);
      ambientEl.loop = false;
      ambientEl.preload = 'auto';
      ambientEl.volume = muted ? 0 : musicVolume;
      ambientEl.addEventListener('ended', () => {
        ambientIndex = (ambientIndex + 1) % AMBIENT_TRACKS.length;
        ambientEl.src = AMBIENT_TRACKS[ambientIndex];
        if (!muted) ambientEl.play().catch(() => {});
      });
    }
    ambientEl.volume = muted ? 0 : musicVolume;
    ambientEl.play().catch(() => {});
  }

  function unlock() {
    const ac = ensureContext();
    if (ac && ac.state === 'suspended') {
      ac.resume().catch(() => {});
    }
    if (!unlocked) {
      unlocked = true;
      preloadSfx();
      startAmbient();
      window.dispatchEvent(new CustomEvent('vf-audio-unlocked'));
    } else if (ambientEl && ambientEl.paused && !muted) {
      ambientEl.play().catch(() => {});
    }
  }

  // Bind global first-gesture unlock listeners for Chrome/Safari/Firefox autoplay policies
  ['pointerdown', 'keydown', 'touchstart'].forEach((evt) => {
    window.addEventListener(evt, unlock, { passive: true });
  });

  function playSfx(name, volumeScale = 1.0, pitchJitter = 0.06) {
    if (muted || !unlocked) return;
    const ac = ensureContext();
    if (!ac) return;
    if (ac.state === 'suspended') ac.resume().catch(() => {});
    const buf = sfxBuffers.get(name);
    if (!buf) return;
    try {
      const src = ac.createBufferSource();
      src.buffer = buf;
      if (pitchJitter > 0) {
        src.playbackRate.value = 1 + (Math.random() * 2 - 1) * pitchJitter;
      }
      const g = ac.createGain();
      g.gain.value = Math.max(0, Math.min(1.5, volumeScale));
      src.connect(g);
      g.connect(sfxGain);
      src.start(0);
    } catch (_) {}
  }

  function setMuted(m) {
    muted = !!m;
    if (masterGain) masterGain.gain.value = muted ? 0 : 1;
    if (ambientEl) {
      ambientEl.volume = muted ? 0 : musicVolume;
      if (muted) ambientEl.pause();
      else if (unlocked) ambientEl.play().catch(() => {});
    }
  }

  function toggleMute() {
    setMuted(!muted);
    return muted;
  }

  function setMusicVolume(v) {
    musicVolume = Math.max(0, Math.min(1, v));
    if (musicGain) musicGain.gain.value = musicVolume;
    if (ambientEl) ambientEl.volume = muted ? 0 : musicVolume;
  }

  function setSfxVolume(v) {
    sfxVolume = Math.max(0, Math.min(1, v));
    if (sfxGain) sfxGain.gain.value = sfxVolume;
  }

  return {
    unlock,
    playSfx,
    setMuted,
    toggleMute,
    setMusicVolume,
    setSfxVolume,
    isMuted: () => muted,
    isUnlocked: () => unlocked,
    getMusicVolume: () => musicVolume,
    getSfxVolume: () => sfxVolume,
  };
})();
