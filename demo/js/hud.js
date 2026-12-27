// Voidforge Browser Demo — Deep Void Glass HUD, Controls, Fullscreen & Modals

window.VF_HUD = (() => {
  const E = window.VF_ENGINE;
  const D = window.VF_DATA;

  let ovTab = 'space'; // space | sites
  let ovFilter = 'all'; // all | ore | hostiles | nav

  const $ = (id) => document.getElementById(id);

  function fmtCr(n) {
    if (n >= 1_000_000) return (n / 1_000_000).toFixed(2) + 'M CR';
    if (n >= 1_000) return Math.round(n).toLocaleString() + ' CR';
    return Math.round(n) + ' CR';
  }

  function drawArcGauge() {
    const canvas = $('arc-canvas');
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    const p = E.state.player;
    ctx.clearRect(0, 0, canvas.width, canvas.height);

    const cx = canvas.width / 2;
    const cy = canvas.height - 4;
    const rings = [
      { r: 30, pct: p.shield / p.maxShield, color: '#38BDF8' },
      { r: 23, pct: p.armor / p.maxArmor, color: '#FAAD3F' },
      { r: 16, pct: p.hull / p.maxHull, color: '#EF4444' },
    ];
    for (const ring of rings) {
      ctx.beginPath();
      ctx.arc(cx, cy, ring.r, Math.PI, 0, false);
      ctx.strokeStyle = 'rgba(255,255,255,0.12)';
      ctx.lineWidth = 4.5;
      ctx.stroke();

      ctx.beginPath();
      ctx.arc(cx, cy, ring.r, Math.PI, Math.PI + Math.PI * Math.max(0, Math.min(1, ring.pct)), false);
      ctx.strokeStyle = ring.color;
      ctx.lineWidth = 4.5;
      ctx.stroke();
    }
  }

  function renderBrackets() {
    const layer = $('brackets-layer');
    if (!layer || E.state.docked || E.state.warping) {
      if (layer) layer.innerHTML = '';
      return;
    }
    const ids = new Set();
    if (E.state.selectedId) ids.add(E.state.selectedId);
    E.state.lockedIds.forEach((id) => ids.add(id));

    let html = '';
    for (const id of ids) {
      const ent = E.getEntity(id);
      if (!ent) continue;
      const pt = window.VF_RENDERER.projectToScreen(ent);
      if (!pt) continue;
      const d = E.distKm(E.state.player, ent).toFixed(1);
      const isHostile = ent.type === 'pirate';
      html += `<div class="bracket ${isHostile ? 'hostile' : ''}" style="left:${pt.x}px;top:${pt.y}px">
        <div class="bracket-lbl">${ent.name} [${d} km]</div>
      </div>`;
    }
    layer.innerHTML = html;
  }

  let lastOvSig = '';

  function renderOverview() {
    const list = $('ov-list');
    if (!list) return;
    if (ovTab === 'sites') {
      const sig = 'sites:' + E.state.currentSiteId;
      if (sig === lastOvSig) return;
      lastOvSig = sig;
      list.innerHTML = D.WARP_SITES.map((s) => {
        const isHere = E.state.currentSiteId === s.id;
        const dotCls = s.type === 'station' ? 'dot-station' : s.type === 'combat' ? 'dot-pirate' : s.type === 'cryo' ? 'dot-ice' : s.type === 'gate' ? 'dot-gate' : 'dot-ore';
        return `<div class="ov-row ${isHere ? 'selected' : ''}" data-warp="${s.id}">
          <span class="ov-name"><span class="dot ${dotCls}"></span>${s.name}</span>
          <span style="color:${isHere ? '#22C55E' : '#94A3B8'}">${isHere ? 'HERE' : s.distAu + ' AU'}</span>
        </div>`;
      }).join('');
      list.querySelectorAll('[data-warp]').forEach((el) => {
        el.onclick = () => {
          const sid = el.getAttribute('data-warp');
          if (sid === 'gate_solaris') {
            openDemoModal('Inter-system Jump Gates are locked in the Browser Demo. Download the full game to explore all 23 systems across 4 regions!');
          } else {
            E.warpToSite(sid);
          }
        };
      });
      return;
    }

    const ents = E.state.entities
      .map((e) => ({ e, d: E.distKm(E.state.player, e) }))
      .filter(({ e }) => {
        if (ovFilter === 'ore') return e.type === 'asteroid';
        if (ovFilter === 'hostiles') return e.type === 'pirate' || e.type === 'wreck';
        if (ovFilter === 'nav') return e.type === 'station' || e.type === 'gate' || e.type === 'npc_miner';
        return true;
      });

    const sig = 'space:' + ovFilter + ':' + ents.map(({ e }) => e.id).join(',');
    if (sig !== lastOvSig) {
      lastOvSig = sig;
      list.innerHTML = ents.map(({ e, d }) => {
        const dotCls = e.type === 'pirate' ? 'dot-pirate' : e.type === 'station' ? 'dot-station' : e.type === 'npc_miner' ? 'dot-npc' : e.type === 'wreck' ? 'dot-wreck' : e.type === 'gate' ? 'dot-gate' : (e.oreId === 'ice_glacier' ? 'dot-ice' : 'dot-ore');
        return `<div class="ov-row" data-ent="${e.id}">
          <span class="ov-name"><span class="dot ${dotCls}"></span>${e.name}</span>
          <span class="ov-dist" style="color:#94A3B8">${d.toFixed(1)} km</span>
        </div>`;
      }).join('');

      list.querySelectorAll('[data-ent]').forEach((el) => {
        const id = el.getAttribute('data-ent');
        el.onclick = () => {
          E.selectEntity(id);
          if (!E.state.lockedIds.includes(id)) E.toggleLock(id);
          renderOverview();
          renderLocked();
        };
        el.ondblclick = () => { E.engageEntity(id); };
        el.oncontextmenu = (ev) => {
          ev.preventDefault();
          E.selectEntity(id);
          showContextMenu(ev.clientX, ev.clientY, id);
        };
      });
    }

    // Update selection & distances in-place (zero flicker!)
    const distMap = new Map(ents.map(({ e, d }) => [e.id, d]));
    list.querySelectorAll('[data-ent]').forEach((el) => {
      const id = el.getAttribute('data-ent');
      el.classList.toggle('selected', id === E.state.selectedId);
      const dEl = el.querySelector('.ov-dist');
      const d = distMap.get(id);
      if (dEl && d !== undefined) dEl.textContent = d.toFixed(1) + ' km';
    });
  }

  function showContextMenu(x, y, entId) {
    const menu = $('ctx-menu');
    const ent = E.getEntity(entId);
    if (!menu || !ent) return;
    const isLocked = E.state.lockedIds.includes(entId);
    let items = [
      { label: isLocked ? 'Unlock Target [L]' : 'Lock Target [L]', fn: () => E.toggleLock(entId) },
      { label: 'Approach [Q]', fn: () => E.setNav('approach', entId) },
      { label: `Orbit ${E.state.orbitRangeKm}km [W]`, fn: () => E.setNav('orbit', entId) },
      { label: 'Keep at Range', fn: () => E.setNav('keep', entId) },
    ];
    if (ent.type === 'station') items.unshift({ label: 'Dock at Starforge [E]', fn: () => E.dockAtStation() });
    if (ent.type === 'wreck') items.unshift({ label: 'Loot Wreck [E]', fn: () => E.interactSelected() });

    menu.innerHTML = items.map((it, idx) => `<div class="ctx-item" data-i="${idx}">${it.label}</div>`).join('');
    menu.style.left = Math.min(window.innerWidth - 160, x) + 'px';
    menu.style.top = Math.min(window.innerHeight - 150, y) + 'px';
    menu.style.display = 'block';
    menu.querySelectorAll('.ctx-item').forEach((el) => {
      el.onclick = () => {
        items[Number(el.getAttribute('data-i'))].fn();
        menu.style.display = 'none';
      };
    });
  }

  let lastModSig = '';

  function renderModules() {
    const grid = $('mod-grid');
    if (!grid) return;
    const sig = E.state.modules.map((m) => m.def.id).join(',');
    if (sig !== lastModSig) {
      lastModSig = sig;
      grid.innerHTML = E.state.modules.map((m, idx) => `
        <button class="mod-btn" data-mod="${idx}" title="${m.def.name}: ${m.def.desc}">
          <span style="color:${m.def.color}">${m.def.shortName}</span>
          <span class="mod-sub" style="font-size:8px;color:#94A3B8">${m.def.slot}</span>
          <span class="mod-key">F${idx + 1}</span>
        </button>`).join('');
      grid.querySelectorAll('[data-mod]').forEach((btn) => {
        btn.onclick = (e) => {
          e.stopPropagation();
          E.toggleModule(Number(btn.getAttribute('data-mod')));
          renderModules();
        };
      });
    }
    // Update active state & cycle percentage in-place (zero DOM thrashing / flicker!)
    const btns = grid.querySelectorAll('[data-mod]');
    E.state.modules.forEach((m, idx) => {
      const btn = btns[idx];
      if (!btn) return;
      btn.classList.toggle('active', !!m.active);
      const sub = btn.querySelector('.mod-sub');
      if (sub) {
        const pct = m.active && m.def.cycleSec > 0 ? Math.max(0, Math.min(100, (1 - m.timer / m.def.cycleSec) * 100)) : 0;
        sub.textContent = m.active ? Math.round(pct) + '%' : m.def.slot;
      }
    });
  }

  let lastLockedSig = '';

  function renderLocked() {
    const box = $('locked-list');
    const hdr = $('locked-hdr');
    if (!box || !hdr) return;
    hdr.textContent = `TARGETS (${E.state.lockedIds.length}/${E.state.ship.maxTargets})`;
    const sig = E.state.lockedIds.join(',');
    if (sig !== lastLockedSig) {
      lastLockedSig = sig;
      if (E.state.lockedIds.length === 0) {
        box.innerHTML = '<div style="color:#64748b;font-size:10px">None [L]</div>';
        return;
      }
      box.innerHTML = E.state.lockedIds.map((id) => {
        const e = E.getEntity(id);
        if (!e) return '';
        const cls = e.type === 'pirate' ? 'hostile' : e.type === 'asteroid' ? 'ore' : '';
        const tag = e.type === 'pirate' ? 'PIR' : e.type === 'asteroid' ? (e.oreId === 'ice_glacier' ? 'ICE' : 'ORE') : 'TGT';
        const bars = e.type === 'pirate' ? `
          <div class="hp-bars">
            <div class="hp-bar"><div class="hp-fill-s" style="width:100%"></div></div>
            <div class="hp-bar"><div class="hp-fill-a" style="width:100%"></div></div>
            <div class="hp-bar"><div class="hp-fill-h" style="width:100%"></div></div>
          </div>` : '';
        return `<div class="locked-item ${cls}" data-lt="${id}" title="${e.name}">
          <button class="locked-x" data-unlock="${id}">×</button>
          <span>${tag}</span>
          <span class="lt-dist" style="font-size:8px;color:#94A3B8">0km</span>
          ${bars}
        </div>`;
      }).join('');
      box.querySelectorAll('[data-unlock]').forEach((b) => {
        b.onclick = (ev) => { ev.stopPropagation(); E.unlockTarget(b.getAttribute('data-unlock')); renderLocked(); };
      });
      box.querySelectorAll('[data-lt]').forEach((el) => {
        el.onclick = () => E.selectEntity(el.getAttribute('data-lt'));
      });
    }
    // Update distances & HP bars in-place
    box.querySelectorAll('[data-lt]').forEach((el) => {
      const e = E.getEntity(el.getAttribute('data-lt'));
      if (!e) return;
      const dEl = el.querySelector('.lt-dist');
      if (dEl) dEl.textContent = E.distKm(E.state.player, e).toFixed(0) + 'km';
      if (e.type === 'pirate') {
        const s = el.querySelector('.hp-fill-s');
        const a = el.querySelector('.hp-fill-a');
        const h = el.querySelector('.hp-fill-h');
        if (s) s.style.width = ((e.shield / e.maxShield) * 100) + '%';
        if (a) a.style.width = ((e.armor / e.maxArmor) * 100) + '%';
        if (h) h.style.width = ((e.hull / e.maxHull) * 100) + '%';
      }
    });
  }

  function openStationModal() {
    const m = $('station-modal');
    if (!m) return;
    const cargoItems = Object.values(E.state.cargo);
    const totalVal = cargoItems.reduce((s, it) => s + it.qty * it.price, 0);

    $('station-cargo-info').innerHTML = cargoItems.length === 0
      ? '<span style="color:#94A3B8">Your cargo hold is empty.</span>'
      : cargoItems.map((it) => `<span style="color:${it.color};margin-right:10px">${it.qty}x ${it.name} (${fmtCr(it.qty * it.price)})</span>`).join('');
    $('btn-sell-all').textContent = totalVal > 0 ? `SELL ALL CARGO (+${fmtCr(totalVal)})` : 'NO CARGO TO SELL';
    $('btn-sell-all').disabled = totalVal <= 0;

    $('station-ships').innerHTML = Object.values(D.SHIPS).map((s) => {
      const owned = E.state.ownedShips.includes(s.id);
      const active = E.state.shipId === s.id;
      const btnLabel = active ? 'ACTIVE SHIP' : owned ? 'BOARD SHIP' : `BUY (${fmtCr(s.price)})`;
      return `<div class="ship-card ${active ? 'active' : ''}">
        <div style="font-weight:700;color:${s.accent}">${s.name} <span style="color:#94A3B8;font-weight:400">(${s.classLabel})</span></div>
        <div style="font-size:11px;color:#cbd5e1">${s.desc}</div>
        <div style="font-size:10.5px;color:#94A3B8">Hold: ${s.oreHold.toLocaleString()} m3 • Shield: ${s.maxShield} • Drones: ${s.drones}</div>
        <button class="btn ${active ? 'btn-green' : owned ? 'btn-primary' : 'btn-orange'}" data-ship="${s.id}" ${active ? 'disabled' : ''}>${btnLabel}</button>
      </div>`;
    }).join('');

    $('station-ships').querySelectorAll('[data-ship]').forEach((b) => {
      b.onclick = () => {
        E.buyOrSelectShip(b.getAttribute('data-ship'));
        openStationModal();
      };
    });

    m.classList.add('open');
  }

  function openGalaxyModal() {
    const m = $('galaxy-modal');
    if (!m) return;
    m.classList.add('open');
    const c = $('galaxy-canvas');
    const ctx = c.getContext('2d');
    const w = c.width = c.clientWidth || 560;
    const h = c.height = 260;
    ctx.clearRect(0, 0, w, h);

    // Draw links
    ctx.strokeStyle = 'rgba(56, 189, 248, 0.25)';
    ctx.lineWidth = 1.5;
    D.GALAXY_PREVIEW.forEach((sys) => {
      sys.links.forEach((li) => {
        const tgt = D.GALAXY_PREVIEW[li];
        if (!tgt) return;
        ctx.beginPath();
        ctx.moveTo((sys.x / 100) * w, (sys.y / 100) * h);
        ctx.lineTo((tgt.x / 100) * w, (tgt.y / 100) * h);
        ctx.stroke();
      });
    });

    // Draw nodes
    D.GALAXY_PREVIEW.forEach((sys) => {
      const sx = (sys.x / 100) * w;
      const sy = (sys.y / 100) * h;
      ctx.beginPath();
      ctx.arc(sx, sy, sys.unlocked ? 7 : 4.5, 0, Math.PI * 2);
      ctx.fillStyle = sys.unlocked ? '#22C55E' : '#475569';
      ctx.fill();
      if (sys.unlocked) {
        ctx.strokeStyle = '#38BDF8';
        ctx.lineWidth = 2;
        ctx.stroke();
      }
      ctx.fillStyle = sys.unlocked ? '#F4F4F5' : '#64748B';
      ctx.font = sys.unlocked ? 'bold 11px Segoe UI' : '10px Segoe UI';
      ctx.fillText(sys.name + (sys.unlocked ? ' [DEMO]' : ''), sx + 9, sy + 4);
    });
  }

  function openDemoModal(reason) {
    if (reason) $('demo-modal-reason').textContent = reason;
    $('demo-modal').classList.add('open');
  }

  function toggleFullscreen() {
    if (!document.fullscreenElement) {
      document.documentElement.requestFullscreen?.().catch(() => {});
    } else {
      document.exitFullscreen?.().catch(() => {});
    }
  }

  function updateHud() {
    const st = E.state;
    const p = st.player;
    const holdUsed = E.getCargoUsedM3();
    const holdPct = Math.min(100, (holdUsed / st.ship.oreHold) * 100);

    $('tl-res').textContent = `${D.SYSTEM.region} | ${window.innerWidth}×${window.innerHeight} @ ${st.fps} FPS`;
    $('tl-ship').innerHTML = `${fmtCr(st.credits)} | ${st.ship.name} (${st.ship.classLabel}) | <span class="${holdPct >= 99 ? 'hold-warn' : ''}">HOLD: ${Math.round(holdUsed)}/${st.ship.oreHold} m3 (${Math.round(holdPct)}%)</span>`;

    // Contract banner in top-left
    const ready = st.contracts.find((c) => !c.claimed && c.progress >= c.target);
    const active = st.contracts.find((c) => !c.claimed);
    const cEl = $('tl-contract');
    if (ready) {
      cEl.textContent = `CONTRACT READY: ${ready.title} (+${fmtCr(ready.reward)}) — Click to Claim!`;
      cEl.style.color = '#22C55E';
      cEl.onclick = () => E.claimContract(ready.id);
    } else if (active) {
      cEl.textContent = `CONTRACT: ${active.title} (${Math.floor(active.progress)}/${active.target})`;
      cEl.style.color = '#FAAD3F';
      cEl.onclick = null;
    } else {
      cEl.textContent = 'ALL DEMO CONTRACTS COMPLETE — Try the Full Game!';
      cEl.style.color = '#38BDF8';
      cEl.onclick = () => openDemoModal();
    }

    // Top-center banner
    const tc = $('top-center');
    if (holdPct >= 99) {
      tc.classList.add('hold-full');
      $('tc-text').textContent = `ORE HOLD FULL (${Math.round(holdUsed)}/${st.ship.oreHold} m3) — RETURN TO STARFORGE TO SELL`;
    } else {
      tc.classList.remove('hold-full');
      $('tc-text').textContent = 'BROWSER DEMO — HELIOS PRIME (1 OF 23 SYSTEMS)';
    }

    // Ship HUD
    drawArcGauge();
    const shdP = Math.round((p.shield / p.maxShield) * 100);
    const armP = Math.round((p.armor / p.maxArmor) * 100);
    const hulP = Math.round((p.hull / p.maxHull) * 100);
    const capP = Math.round((p.cap / p.maxCap) * 100);
    const modeLbl = st.warping ? 'WARPING' : st.docked ? 'DOCKED' : st.navMode.toUpperCase();
    $('ship-hp-line').textContent = `SHD ${shdP}%   ARM ${armP}%   HUL ${hulP}%  |  ${p.speed} m/s • ${modeLbl}`;
    $('cap-pct').textContent = `CAP ${capP}%`;
    $('bar-cap').style.width = capP + '%';
    $('bar-hold').style.width = holdPct + '%';
    $('bar-hold').classList.toggle('full', holdPct >= 99);
    $('btn-orbit').textContent = `ORBIT ${st.orbitRangeKm}km`;
    $('btn-drn').textContent = st.dronesDeployed ? `DRN ON (${st.ship.drones})` : `DRN OFF`;
    $('btn-dock-left').textContent = st.docked ? 'UNDOCK' : 'DOCK PORT';
    $('btn-cargo-left').textContent = `CARGO ${Math.round(holdPct)}%`;
    $('btn-cargo-left').classList.toggle('btn-danger', holdPct >= 95);

    // Open station modal automatically when docked
    if (st.docked && !$('station-modal').classList.contains('open')) {
      openStationModal();
    } else if (!st.docked && $('station-modal').classList.contains('open')) {
      $('station-modal').classList.remove('open');
    }

    // Logs
    const logEl = $('log-lines');
    if (logEl) {
      logEl.innerHTML = st.logs.slice(-14).map((l) => `<div class="log-${l.type}">[${l.ts}] ${l.text}</div>`).join('');
      logEl.scrollTop = logEl.scrollHeight;
    }

    renderLocked();
    renderOverview();
    renderModules();
    renderBrackets();
  }

  function bindUI() {
    // Launch splash button (also unlocks Chrome Audio!)
    $('btn-launch').onclick = () => {
      window.VF_AUDIO.unlock();
      $('splash-modal').classList.remove('open');
      E.start();
    };

    // Overview tabs & filters
    document.querySelectorAll('.ov-tab').forEach((b) => {
      b.onclick = () => {
        ovTab = b.getAttribute('data-tab');
        document.querySelectorAll('.ov-tab').forEach((x) => x.classList.toggle('active', x === b));
      };
    });
    document.querySelectorAll('.ov-flt').forEach((b) => {
      b.onclick = () => {
        ovFilter = b.getAttribute('data-flt');
        document.querySelectorAll('.ov-flt').forEach((x) => x.classList.toggle('active', x === b));
      };
    });

    // Left nav buttons
    $('btn-dock-left').onclick = () => E.state.docked ? E.undock() : E.dockAtStation();
    $('btn-cargo-left').onclick = () => openStationModal();
    $('btn-map-left').onclick = () => openGalaxyModal();
    $('btn-full-game').onclick = () => openDemoModal();
    $('btn-fs-left').onclick = toggleFullscreen;
    $('btn-mute-left').onclick = () => {
      window.VF_AUDIO.unlock();
      const muted = window.VF_AUDIO.toggleMute();
      $('btn-mute-left').textContent = muted ? 'AUDIO: OFF' : 'AUDIO: ON';
    };

    // Bottom nav buttons
    $('btn-stop').onclick = () => E.setNav('idle');
    $('btn-fwd').onclick = () => E.setNav('forward');
    $('btn-orbit').onclick = () => E.setNav('orbit');
    $('btn-orb-minus').onclick = () => E.adjustOrbitRange(-2);
    $('btn-orb-plus').onclick = () => E.adjustOrbitRange(2);
    $('btn-appr').onclick = () => E.setNav('approach');
    $('btn-keep').onclick = () => E.setNav('keep');
    $('btn-drn').onclick = () => E.toggleDrones();
    $('btn-all-off').onclick = () => E.allModulesOff();

    // Station modal buttons
    $('btn-sell-all').onclick = () => { E.sellAllCargo(); openStationModal(); };
    $('btn-undock').onclick = () => { $('station-modal').classList.remove('open'); E.undock(); };

    // Close modals
    document.querySelectorAll('[data-close-modal]').forEach((b) => {
      b.onclick = () => b.closest('.modal-backdrop').classList.remove('open');
    });

    window.addEventListener('click', (e) => {
      const cm = $('ctx-menu');
      if (cm && !cm.contains(e.target)) cm.style.display = 'none';
    });

    window.addEventListener('vf-show-demo-modal', (e) => openDemoModal(e.detail?.reason));

    // Full Keyboard Controls (matching Voidforge Windows!)
    window.addEventListener('keydown', (e) => {
      if (!E.state.started) return;
      const k = e.key.toLowerCase();
      if (k === 'escape') {
        document.querySelectorAll('.modal-backdrop.open').forEach((m) => {
          if (m.id !== 'station-modal') m.classList.remove('open');
        });
        return;
      }
      if (k === 'f11') { e.preventDefault(); toggleFullscreen(); return; }
      if (k === 'l') E.toggleLock();
      else if (k === 'q') E.setNav('approach');
      else if (k === 'w') E.setNav('orbit');
      else if (k === ' ') { e.preventDefault(); E.setNav('idle'); }
      else if (k === 'f') E.setNav('forward');
      else if (k === 'e') E.interactSelected();
      else if (k === 'd') E.toggleDrones();
      else if (k === 'r') window.VF_RENDERER.resetCamera();
      else if (k === 'm') openGalaxyModal();
      else if (k === 'g') E.state.docked ? E.undock() : E.dockAtStation();
      else if (/^f[1-8]$/.test(k)) {
        e.preventDefault();
        E.toggleModule(Number(k.slice(1)) - 1);
      } else if (/^[1-8]$/.test(k)) {
        E.toggleModule(Number(k) - 1);
      }
    });
  }

  return { bindUI, updateHud };
})();
