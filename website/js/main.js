// Voidforge Website — Persistent Soundtrack Top Bar, SPA Navigation & Accessible Lightbox

(() => {
  const TRACKS = [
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

  const fmtTime = (sec) => {
    if (!Number.isFinite(sec) || sec < 0) return '0:00';
    const m = Math.floor(sec / 60);
    const s = Math.floor(sec % 60);
    return `${m}:${s.toString().padStart(2, '0')}`;
  };

  let currentIdx = 0;
  let isPlaying = false;
  let audio = null;
  let audioCtx = null;
  let analyser = null;
  let dataArray = null;
  let visualizerRafId = null;

  // Persistent Top Bar refs
  let topPlayBtn, topPlayIcon, topTitle, topCurTime, topDur, topSeek, topVol;

  // Homepage Soundtrack Deck refs (re-bound when on /)
  let homeDeck = null;

  function ensureAudio() {
    if (audio) return audio;
    audio = document.createElement('audio');
    audio.id = 'ostGlobalAudio';
    audio.preload = 'metadata';
    audio.volume = 0.75;
    audio.style.display = 'none';
    document.body.appendChild(audio);

    audio.addEventListener('ended', () => {
      loadTrack(currentIdx + 1, true);
    });

    audio.addEventListener('loadedmetadata', () => {
      if (Number.isFinite(audio.duration)) {
        const d = fmtTime(audio.duration);
        if (topDur) topDur.textContent = d;
        if (homeDeck?.durEl) homeDeck.durEl.textContent = d;
      }
    });

    audio.addEventListener('timeupdate', () => {
      if (!Number.isFinite(audio.duration) || audio.duration <= 0) return;
      const cur = fmtTime(audio.currentTime);
      const val = String(Math.round((audio.currentTime / audio.duration) * 1000));
      if (topCurTime) topCurTime.textContent = cur;
      if (topSeek) topSeek.value = val;
      if (homeDeck?.curTimeEl) homeDeck.curTimeEl.textContent = cur;
      if (homeDeck?.seekEl) homeDeck.seekEl.value = val;
    });

    return audio;
  }

  function initWebAudio() {
    if (audioCtx || !audio) return;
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

  async function playCurrentAudio() {
    ensureAudio();
    initWebAudio();
    if (audioCtx && audioCtx.state === 'suspended') {
      try {
        await audioCtx.resume();
      } catch {
        // Ignore resume failure and let native audio play
      }
    }
    try {
      await audio.play();
      isPlaying = true;
      syncAllUI();
    } catch {
      isPlaying = false;
      syncAllUI();
    }
  }

  function togglePlayPause() {
    ensureAudio();
    if (!audio.src) {
      loadTrack(currentIdx, true);
      return;
    }
    if (audio.paused) {
      playCurrentAudio();
    } else {
      audio.pause();
      isPlaying = false;
      syncAllUI();
    }
  }

  function loadTrack(idx, autoPlay) {
    ensureAudio();
    currentIdx = (idx + TRACKS.length) % TRACKS.length;
    audio.src = TRACKS[currentIdx].src;
    audio.load();
    if (topSeek) topSeek.value = '0';
    if (topCurTime) topCurTime.textContent = '0:00';
    if (topDur) topDur.textContent = TRACKS[currentIdx].duration;
    if (homeDeck) {
      if (homeDeck.seekEl) homeDeck.seekEl.value = '0';
      if (homeDeck.curTimeEl) homeDeck.curTimeEl.textContent = '0:00';
      if (homeDeck.durEl) homeDeck.durEl.textContent = TRACKS[currentIdx].duration;
    }
    if (autoPlay) {
      playCurrentAudio();
    } else {
      isPlaying = false;
      syncAllUI();
    }
  }

  function setVolume(vol01) {
    ensureAudio();
    const clamped = Math.max(0, Math.min(1, vol01));
    audio.volume = clamped;
    const pct = String(Math.round(clamped * 100));
    if (topVol && topVol.value !== pct) topVol.value = pct;
    if (homeDeck?.volEl && homeDeck.volEl.value !== pct) homeDeck.volEl.value = pct;
  }

  function seekToRatio(ratio) {
    if (!audio || !Number.isFinite(audio.duration) || audio.duration <= 0) return;
    audio.currentTime = Math.max(0, Math.min(1, ratio)) * audio.duration;
  }

  function syncAllUI() {
    const tr = TRACKS[currentIdx];
    const iconHtml = isPlaying ? '&#10074;&#10074;' : '&#9654;';

    if (topTitle) topTitle.textContent = tr.title;
    if (topPlayIcon) topPlayIcon.innerHTML = iconHtml;
    if (topPlayBtn) topPlayBtn.setAttribute('aria-label', isPlaying ? 'Pause soundtrack' : 'Play soundtrack');

    if (homeDeck) {
      if (homeDeck.nowTitle) homeDeck.nowTitle.textContent = tr.title;
      if (homeDeck.nowMeta) homeDeck.nowMeta.textContent = `${tr.mood} • Track ${currentIdx + 1} of ${TRACKS.length}`;
      if (homeDeck.playIcon) homeDeck.playIcon.innerHTML = iconHtml;
      if (homeDeck.playText) homeDeck.playText.textContent = isPlaying ? 'Pause' : 'Play Soundtrack';
      if (homeDeck.playBtn) homeDeck.playBtn.setAttribute('aria-label', isPlaying ? 'Pause soundtrack' : 'Play soundtrack');
      renderHomePlaylist();
    }
  }

  function mountTopBar() {
    const header = document.querySelector('.site-header');
    if (!header || header.querySelector('.ost-topbar')) return;

    const bar = document.createElement('div');
    bar.className = 'ost-topbar';
    bar.setAttribute('role', 'region');
    bar.setAttribute('aria-label', 'Voidforge Soundtrack Player');
    bar.innerHTML = `
      <div class="ost-topbar-inner">
        <div class="ost-top-controls">
          <button id="ostTopPrev" class="ost-top-btn" type="button" aria-label="Previous track" title="Previous track">&#9198;</button>
          <button id="ostTopPlay" class="ost-top-btn ost-top-btn-play" type="button" aria-label="Play soundtrack" title="Play / Pause"><span id="ostTopPlayIcon">&#9654;</span></button>
          <button id="ostTopNext" class="ost-top-btn" type="button" aria-label="Next track" title="Next track">&#9197;</button>
        </div>
        <div class="ost-top-info">
          <span class="ost-top-note" aria-hidden="true">&#9835;</span>
          <span id="ostTopTitle" class="ost-top-title">${TRACKS[0].title}</span>
        </div>
        <div class="ost-top-progress">
          <span id="ostTopCurTime" class="ost-top-time">0:00</span>
          <input id="ostTopSeek" class="ost-top-seek" type="range" min="0" max="1000" value="0" aria-label="Seek soundtrack">
          <span id="ostTopDur" class="ost-top-time">${TRACKS[0].duration}</span>
        </div>
        <div class="ost-top-vol-wrap">
          <span class="ost-top-time" aria-hidden="true">&#128266;</span>
          <input id="ostTopVol" class="ost-top-vol" type="range" min="0" max="100" value="75" aria-label="Soundtrack volume">
        </div>
      </div>
    `;
    header.insertBefore(bar, header.firstChild);

    topPlayBtn = bar.querySelector('#ostTopPlay');
    topPlayIcon = bar.querySelector('#ostTopPlayIcon');
    topTitle = bar.querySelector('#ostTopTitle');
    topCurTime = bar.querySelector('#ostTopCurTime');
    topDur = bar.querySelector('#ostTopDur');
    topSeek = bar.querySelector('#ostTopSeek');
    topVol = bar.querySelector('#ostTopVol');

    bar.querySelector('#ostTopPrev').addEventListener('click', () => loadTrack(currentIdx - 1, true));
    bar.querySelector('#ostTopNext').addEventListener('click', () => loadTrack(currentIdx + 1, true));
    topPlayBtn.addEventListener('click', togglePlayPause);
    topSeek.addEventListener('input', () => seekToRatio(Number(topSeek.value) / 1000));
    topVol.addEventListener('input', () => setVolume(Number(topVol.value) / 100));
  }

  function renderHomePlaylist() {
    if (!homeDeck?.playlistEl) return;
    homeDeck.playlistEl.innerHTML = '';
    TRACKS.forEach((tr, idx) => {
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
      btn.addEventListener('click', () => loadTrack(idx, true));
      homeDeck.playlistEl.appendChild(btn);
    });
  }

  function drawHomeVisualizer() {
    if (!homeDeck?.ctx || !homeDeck?.canvas || !document.body.contains(homeDeck.canvas)) {
      visualizerRafId = null;
      return;
    }
    const { ctx, canvas } = homeDeck;
    const w = canvas.width;
    const h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    const bars = 48;
    const gap = 5;
    const barW = (w - gap * (bars - 1)) / bars;

    if (analyser && isPlaying && dataArray) {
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

    visualizerRafId = requestAnimationFrame(drawHomeVisualizer);
  }

  function bindHomeSoundtrackDeck() {
    if (visualizerRafId) {
      cancelAnimationFrame(visualizerRafId);
      visualizerRafId = null;
    }
    const deck = document.getElementById('ostDeck');
    if (!deck) {
      homeDeck = null;
      return;
    }

    const canvas = document.getElementById('ostVisualizer');
    homeDeck = {
      playlistEl: document.getElementById('ostPlaylist'),
      nowTitle: document.getElementById('ostNowTitle'),
      nowMeta: document.getElementById('ostNowMeta'),
      playBtn: document.getElementById('ostPlayPause'),
      playIcon: document.getElementById('ostPlayIcon'),
      playText: document.getElementById('ostPlayText'),
      prevBtn: document.getElementById('ostPrev'),
      nextBtn: document.getElementById('ostNext'),
      seekEl: document.getElementById('ostSeek'),
      curTimeEl: document.getElementById('ostCurrentTime'),
      durEl: document.getElementById('ostDuration'),
      volEl: document.getElementById('ostVolume'),
      canvas,
      ctx: canvas ? canvas.getContext('2d') : null,
    };

    homeDeck.playBtn?.addEventListener('click', togglePlayPause);
    homeDeck.prevBtn?.addEventListener('click', () => loadTrack(currentIdx - 1, true));
    homeDeck.nextBtn?.addEventListener('click', () => loadTrack(currentIdx + 1, true));
    homeDeck.seekEl?.addEventListener('input', () => seekToRatio(Number(homeDeck.seekEl.value) / 1000));
    if (homeDeck.volEl) {
      homeDeck.volEl.value = String(Math.round((audio?.volume ?? 0.75) * 100));
      homeDeck.volEl.addEventListener('input', () => setVolume(Number(homeDeck.volEl.value) / 100));
    }

    if (audio && Number.isFinite(audio.duration) && audio.duration > 0) {
      if (homeDeck.curTimeEl) homeDeck.curTimeEl.textContent = fmtTime(audio.currentTime);
      if (homeDeck.durEl) homeDeck.durEl.textContent = fmtTime(audio.duration);
      if (homeDeck.seekEl) homeDeck.seekEl.value = String(Math.round((audio.currentTime / audio.duration) * 1000));
    } else if (homeDeck.durEl) {
      homeDeck.durEl.textContent = TRACKS[currentIdx].duration;
    }

    syncAllUI();
    drawHomeVisualizer();
  }

  function bindLightbox() {
    const dialog = document.getElementById('lightboxDialog');
    if (!dialog) return;

    const imgEl = document.getElementById('lightboxImg');
    const titleEl = document.getElementById('lightboxTitle');
    const captionEl = document.getElementById('lightboxCaption');

    document.querySelectorAll('[data-lightbox-src]').forEach((trigger) => {
      if (trigger.dataset.lbBound) return;
      trigger.dataset.lbBound = '1';
      trigger.addEventListener('click', () => {
        imgEl.src = trigger.dataset.lightboxSrc;
        imgEl.alt = trigger.dataset.lightboxTitle || 'Voidforge Screenshot';
        titleEl.textContent = trigger.dataset.lightboxTitle || 'Voidforge';
        captionEl.textContent = trigger.dataset.lightboxCaption || '';
        dialog.showModal();
      });
    });

    if (!('closedBy' in HTMLDialogElement.prototype) && !dialog.dataset.lbBackdropBound) {
      dialog.dataset.lbBackdropBound = '1';
      dialog.addEventListener('click', (event) => {
        if (event.target !== dialog) return;
        const rect = dialog.getBoundingClientRect();
        const inside =
          rect.top <= event.clientY &&
          event.clientY <= rect.top + rect.height &&
          rect.left <= event.clientX &&
          event.clientX <= rect.left + rect.width;
        if (!inside) dialog.close();
      });
    }
  }

  function updateActiveNav(pathname) {
    const norm = pathname.endsWith('/') ? pathname : `${pathname}/`;
    document.querySelectorAll('.nav-links a[href]').forEach((a) => {
      const href = a.getAttribute('href');
      if (!href || href.startsWith('http') || href.startsWith('#')) return;
      const hrefNorm = href.endsWith('/') ? href : `${href}/`;
      a.classList.toggle('active', hrefNorm === norm);
    });
  }

  async function navigateTo(urlStr, pushHistory) {
    try {
      const targetUrl = new URL(urlStr, window.location.origin);
      const res = await fetch(targetUrl.pathname + targetUrl.search, { credentials: 'same-origin' });
      if (!res.ok) {
        window.location.href = targetUrl.href;
        return;
      }
      const html = await res.text();
      const doc = new DOMParser().parseFromString(html, 'text/html');
      const newMain = doc.querySelector('main');
      const curMain = document.querySelector('main');
      if (!newMain || !curMain) {
        window.location.href = targetUrl.href;
        return;
      }

      curMain.replaceWith(newMain);
      document.title = doc.title;

      // Sync lightbox dialog if target page has one
      const newDialog = doc.getElementById('lightboxDialog');
      const curDialog = document.getElementById('lightboxDialog');
      if (newDialog && !curDialog) {
        document.body.appendChild(newDialog);
      } else if (!newDialog && curDialog) {
        curDialog.remove();
      }

      if (pushHistory) {
        history.pushState({ url: targetUrl.href }, '', targetUrl.href);
      }

      updateActiveNav(targetUrl.pathname);

      // Close mobile nav if open
      const navLinks = document.getElementById('navLinks');
      const menuToggle = document.getElementById('menuToggle');
      if (navLinks?.classList.contains('open')) {
        navLinks.classList.remove('open');
        menuToggle?.setAttribute('aria-expanded', 'false');
      }

      bindLightbox();
      bindHomeSoundtrackDeck();

      if (targetUrl.hash) {
        const targetEl = document.querySelector(targetUrl.hash);
        if (targetEl) {
          targetEl.scrollIntoView();
          return;
        }
      }
      window.scrollTo({ top: 0, behavior: 'instant' });
    } catch {
      window.location.href = urlStr;
    }
  }

  function setupSpaNavigation() {
    document.addEventListener('click', (event) => {
      if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
        return;
      }
      const link = event.target.closest('a[href]');
      if (!link) return;
      if (link.target && link.target !== '_self') return;
      if (link.hasAttribute('download')) return;

      const href = link.getAttribute('href');
      if (!href || href.startsWith('#') || href.startsWith('mailto:') || href.startsWith('tel:')) return;

      const targetUrl = new URL(link.href, window.location.origin);
      if (targetUrl.origin !== window.location.origin) return;

      // Same-page hash navigation
      if (targetUrl.pathname === window.location.pathname && targetUrl.hash) {
        return;
      }

      event.preventDefault();
      navigateTo(targetUrl.href, true);
    });

    window.addEventListener('popstate', () => {
      navigateTo(window.location.href, false);
    });
  }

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

    ensureAudio();
    mountTopBar();
    loadTrack(0, false);
    bindLightbox();
    bindHomeSoundtrackDeck();
    setupSpaNavigation();
  });
})();
