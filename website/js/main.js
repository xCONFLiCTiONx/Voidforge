// Voidforge Website — Navigation & Accessible Lightbox Dialog

document.addEventListener('DOMContentLoaded', () => {
  // Mobile Navigation Toggle
  const menuToggle = document.getElementById('menuToggle');
  const navLinks = document.getElementById('navLinks');
  if (menuToggle && navLinks) {
    menuToggle.addEventListener('click', () => {
      const expanded = navLinks.classList.toggle('open');
      menuToggle.setAttribute('aria-expanded', String(expanded));
    });
  }

  // Accessible Lightbox Dialog (Modern Web Guidance: closedby="any" + Safari fallback)
  const dialog = document.getElementById('lightboxDialog');
  if (!dialog) return;

  const imgEl = document.getElementById('lightboxImg');
  const titleEl = document.getElementById('lightboxTitle');
  const captionEl = document.getElementById('lightboxCaption');

  document.querySelectorAll('[data-lightbox-src]').forEach((trigger) => {
    trigger.addEventListener('click', () => {
      imgEl.src = trigger.dataset.lightboxSrc;
      imgEl.alt = trigger.dataset.lightboxTitle || 'Voidforge Screenshot';
      titleEl.textContent = trigger.dataset.lightboxTitle || 'Voidforge';
      captionEl.textContent = trigger.dataset.lightboxCaption || '';
      dialog.showModal();
    });
  });

  // Fallback light-dismiss for browsers without closedby="any" support (e.g. Safari)
  if (!('closedBy' in HTMLDialogElement.prototype)) {
    dialog.addEventListener('click', (event) => {
      if (event.target !== dialog) return;
      const rect = dialog.getBoundingClientRect();
      const inside =
        rect.top <= event.clientY &&
        event.clientY <= rect.top + rect.height &&
        rect.left <= event.clientX &&
        event.clientX <= rect.left + rect.width;
      if (!inside) {
        dialog.close();
      }
    });
  }
});


// ==========================================================================
// Voidforge Soundtrack Demo Player (Manual Play + Auto-Advance + Visualizer)
// ==========================================================================
document.addEventListener('DOMContentLoaded', () => {
  const deck = document.getElementById('ostDeck');
  if (!deck) return;

  const tracks = [
    {
      title: 'Hollow Fifth (Signature Theme)',
      mood: 'Official Voidforge Intro Theme • F Minor Fifths',
      duration: '1:24',
      src: '/assets/audio/ambient_01_hollow_fifth.mp3',
    },
    {
      title: 'The Descent',
      mood: 'Deep Atmospheric Swells • D Minor',
      duration: '2:12',
      src: '/assets/audio/ambient_02_the_descent.mp3',
    },
    {
      title: 'Elegy of the Void',
      mood: 'Open Lonely Dark World • E Minor / Phrygian',
      duration: '2:24',
      src: '/assets/audio/ambient_03_elegy_of_the_void.mp3',
    },
    {
      title: 'Open Horizon (1:45 Edition)',
      mood: 'Vast Lonely Dark World • F Minor Fifths',
      duration: '1:28',
      src: '/assets/audio/ambient_04_145_open_world.mp3',
    },
    {
      title: 'Distant Drift (22:38 Edition)',
      mood: 'Submerged Open Space • C Minor',
      duration: '1:40',
      src: '/assets/audio/ambient_05_2238_open_world.mp3',
    },
    {
      title: 'Submerged Organ',
      mood: 'Warm Low-Mid Resonance • C Minor',
      duration: '1:36',
      src: '/assets/audio/ambient_06_submerged_organ.mp3',
    },
  ];

  const audio = document.getElementById('ostAudio');
  const playlistEl = document.getElementById('ostPlaylist');
  const nowTitle = document.getElementById('ostNowTitle');
  const nowMeta = document.getElementById('ostNowMeta');
  const playBtn = document.getElementById('ostPlayPause');
  const playIcon = document.getElementById('ostPlayIcon');
  const playText = document.getElementById('ostPlayText');
  const prevBtn = document.getElementById('ostPrev');
  const nextBtn = document.getElementById('ostNext');
  const seekEl = document.getElementById('ostSeek');
  const curTimeEl = document.getElementById('ostCurrentTime');
  const durEl = document.getElementById('ostDuration');
  const volEl = document.getElementById('ostVolume');
  const canvas = document.getElementById('ostVisualizer');
  const ctx = canvas ? canvas.getContext('2d') : null;

  let currentIdx = 0;
  let isPlaying = false;
  let audioCtx = null;
  let analyser = null;
  let dataArray = null;
  let animId = null;

  const fmtTime = (sec) => {
    if (!Number.isFinite(sec) || sec < 0) return '0:00';
    const m = Math.floor(sec / 60);
    const s = Math.floor(sec % 60);
    return `${m}:${s.toString().padStart(2, '0')}`;
  };

  function initWebAudio() {
    if (audioCtx || !canvas) return;
    try {
      const AudioContextCtor = window.AudioContext || window.webkitAudioContext;
      audioCtx = new AudioContextCtor();
      const source = audioCtx.createMediaElementSource(audio);
      analyser = audioCtx.createAnalyser();
      analyser.fftSize = 128;
      analyser.smoothingTimeConstant = 0.84;
      source.connect(analyser);
      analyser.connect(audioCtx.destination);
      dataArray = new Uint8Array(analyser.frequencyBinCount);
    } catch {
      audioCtx = null;
      analyser = null;
    }
  }

  function drawVisualizer() {
    if (!ctx || !canvas) return;
    const w = canvas.width;
    const h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    const bars = 48;
    const gap = 5;
    const barW = (w - gap * (bars - 1)) / bars;

    if (analyser && isPlaying) {
      analyser.getByteFrequencyData(dataArray);
    }

    const t = performance.now() * 0.0015;
    for (let i = 0; i < bars; i++) {
      let val = 0.08 + 0.04 * Math.sin(t + i * 0.35);
      if (analyser && isPlaying && dataArray) {
        const bin = Math.min(dataArray.length - 1, Math.floor((i / bars) * (dataArray.length * 0.72)));
        val = Math.max(0.06, dataArray[bin] / 255);
      }
      const barH = Math.max(6, val * (h * 0.78));
      const x = i * (barW + gap);
      const y = h - barH;
      const grad = ctx.createLinearGradient(0, y, 0, h);
      grad.addColorStop(0, isPlaying ? 'rgba(77, 168, 240, 0.92)' : 'rgba(77, 168, 240, 0.28)');
      grad.addColorStop(1, isPlaying ? 'rgba(0, 120, 212, 0.20)' : 'rgba(0, 120, 212, 0.06)');
      ctx.fillStyle = grad;
      ctx.beginPath();
      ctx.roundRect(x, y, barW, barH, [3, 3, 0, 0]);
      ctx.fill();
    }

    animId = requestAnimationFrame(drawVisualizer);
  }

  function renderPlaylist() {
    playlistEl.innerHTML = '';
    tracks.forEach((tr, idx) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'ost-track' + (idx === currentIdx ? ' active' : '') + (idx === currentIdx && isPlaying ? ' playing' : '');
      btn.setAttribute('role', 'listitem');
      btn.innerHTML = `
        <div class="ost-track-left">
          <span class="ost-track-num">${String(idx + 1).padStart(2, '0')}</span>
          <div class="ost-track-info">
            <div class="ost-track-title">${tr.title}</div>
            <div class="ost-track-mood">${tr.mood}</div>
          </div>
        </div>
        <div class="ost-track-right">
          <span class="ost-eq" aria-hidden="true"><span></span><span></span><span></span></span>
          <span class="ost-track-dur">${tr.duration}</span>
        </div>
      `;
      btn.addEventListener('click', () => {
        loadTrack(idx, true);
      });
      playlistEl.appendChild(btn);
    });
  }

  function updateUI() {
    const tr = tracks[currentIdx];
    nowTitle.textContent = tr.title;
    nowMeta.textContent = `${tr.mood} • Track ${currentIdx + 1} of ${tracks.length}`;
    playIcon.innerHTML = isPlaying ? '&#10074;&#10074;' : '&#9654;';
    playText.textContent = isPlaying ? 'Pause' : 'Play Soundtrack';
    playBtn.setAttribute('aria-label', isPlaying ? 'Pause soundtrack' : 'Play soundtrack');
    renderPlaylist();
  }

  async function playCurrentAudio() {
    initWebAudio();
    if (audioCtx && audioCtx.state === 'suspended') {
      try {
        await audioCtx.resume();
      } catch {
        // Ignore resume failure and let native audio element play
      }
    }
    try {
      await audio.play();
      isPlaying = true;
      updateUI();
    } catch {
      isPlaying = false;
      updateUI();
    }
  }

  function loadTrack(idx, autoPlay) {
    currentIdx = (idx + tracks.length) % tracks.length;
    audio.src = tracks[currentIdx].src;
    audio.load();
    seekEl.value = '0';
    curTimeEl.textContent = '0:00';
    durEl.textContent = tracks[currentIdx].duration;
    if (autoPlay) {
      playCurrentAudio();
    } else {
      isPlaying = false;
      updateUI();
    }
  }

  playBtn.addEventListener('click', () => {
    if (!audio.src) {
      loadTrack(currentIdx, true);
      return;
    }
    if (audio.paused) {
      playCurrentAudio();
    } else {
      audio.pause();
      isPlaying = false;
      updateUI();
    }
  });

  prevBtn.addEventListener('click', () => loadTrack(currentIdx - 1, true));
  nextBtn.addEventListener('click', () => loadTrack(currentIdx + 1, true));

  audio.addEventListener('ended', () => {
    loadTrack(currentIdx + 1, true);
  });

  audio.addEventListener('loadedmetadata', () => {
    if (Number.isFinite(audio.duration)) {
      durEl.textContent = fmtTime(audio.duration);
    }
  });

  audio.addEventListener('timeupdate', () => {
    if (!Number.isFinite(audio.duration) || audio.duration <= 0) return;
    curTimeEl.textContent = fmtTime(audio.currentTime);
    seekEl.value = String(Math.round((audio.currentTime / audio.duration) * 1000));
  });

  seekEl.addEventListener('input', () => {
    if (!Number.isFinite(audio.duration) || audio.duration <= 0) return;
    audio.currentTime = (Number(seekEl.value) / 1000) * audio.duration;
  });

  audio.volume = Number(volEl.value) / 100;
  volEl.addEventListener('input', () => {
    audio.volume = Number(volEl.value) / 100;
  });

  // Initialize track 1 metadata without autoplaying
  loadTrack(0, false);
  drawVisualizer();
});
