// Voidforge Browser Demo — First-System Game Engine (Helios Prime)

window.VF_ENGINE = (() => {
  const D = window.VF_DATA;
  let nextEntId = 1;

  const state = {
    started: false,
    docked: false,
    warping: false,
    warpTimer: 0,
    warpTargetSite: null,
    currentSiteId: 'belt_1',
    credits: 25000,
    ownedShips: ['corvette_drifter', 'barge_frostbite'],
    shipId: 'corvette_drifter',
    ship: D.SHIPS.corvette_drifter,
    player: {
      x: 0, y: 0, z: 0,
      vx: 0, vy: 0, vz: 0,
      yaw: 0,
      speed: 0,
      shield: 220, maxShield: 220,
      armor: 180, maxArmor: 180,
      hull: 160, maxHull: 160,
      cap: 220, maxCap: 220,
    },
    navMode: 'idle', // idle | approach | orbit | keep | forward | point
    navTargetId: null,
    navPoint: null,
    orbitRangeKm: 10,
    selectedId: null,
    lockedIds: [],
    dronesDeployed: true,
    droneFireTimer: 0,
    modules: [], // { def, active, timer }
    cargo: {}, // oreId/lootId -> { name, qty, volPerUnit, price, color, isLoot }
    entities: [],
    logs: [],
    contracts: D.CONTRACTS.map((c) => ({ ...c, progress: 0, claimed: false })),
    fps: 60,
  };

  function addLog(text, type = 'info') {
    const now = new Date();
    const ts = now.toTimeString().slice(0, 8);
    state.logs.push({ ts, text, type });
    if (state.logs.length > 40) state.logs.shift();
  }

  function distKm(a, b) {
    const dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
    // 1 world unit = 0.5 km for comfortable 3D scale
    return Math.sqrt(dx * dx + dy * dy + dz * dz) * 0.5;
  }

  function getEntity(id) {
    return state.entities.find((e) => e.id === id) || null;
  }

  function getCargoUsedM3() {
    let total = 0;
    for (const item of Object.values(state.cargo)) {
      total += item.qty * item.volPerUnit;
    }
    return total;
  }

  function addCargo(id, name, qty, volPerUnit, price, color, isLoot = false) {
    const maxHold = state.ship.oreHold;
    const used = getCargoUsedM3();
    const space = Math.max(0, maxHold - used);
    const maxAdd = volPerUnit > 0 ? Math.floor(space / volPerUnit) : qty;
    const actual = Math.min(qty, maxAdd);
    if (actual <= 0) return 0;
    if (!state.cargo[id]) {
      state.cargo[id] = { id, name, qty: 0, volPerUnit, price, color, isLoot };
    }
    state.cargo[id].qty += actual;
    return actual;
  }

  function loadShip(shipId) {
    const s = D.SHIPS[shipId];
    if (!s) return;
    state.shipId = shipId;
    state.ship = s;
    state.player.maxShield = s.maxShield;
    state.player.shield = s.maxShield;
    state.player.maxArmor = s.maxArmor;
    state.player.armor = s.maxArmor;
    state.player.maxHull = s.maxHull;
    state.player.hull = s.maxHull;
    state.player.maxCap = s.maxCap;
    state.player.cap = s.maxCap;
    state.modules = s.defaultModules.map((mid) => ({
      def: D.MODULES[mid],
      active: false,
      timer: 0,
    }));
    if (window.VF_RENDERER) window.VF_RENDERER.setPlayerShip(s.hullStyle);
  }

  function populateSite(siteId) {
    state.currentSiteId = siteId;
    state.entities = [];
    state.selectedId = null;
    state.lockedIds = [];
    state.navMode = 'idle';
    state.navTargetId = null;
    state.player.x = 0;
    state.player.y = 0;
    state.player.z = 0;
    state.player.vx = 0;
    state.player.vy = 0;
    state.player.vz = 0;
    state.player.speed = 0;

    if (siteId === 'station') {
      state.entities.push({
        id: 'ent_' + nextEntId++,
        type: 'station',
        name: D.SYSTEM.stationName,
        x: 0, y: 2, z: -48,
        radius: 16,
      });
      // Friendly patrol NPC
      state.entities.push({
        id: 'ent_' + nextEntId++,
        type: 'npc_miner',
        name: 'AEGIS Patrol Frigate',
        x: 24, y: 4, z: -22,
        yaw: 0.4,
      });
      addLog('Arrived at Helios Prime Starforge. Press [E] or click DOCK PORT to enter hangar.', 'nav');
    } else if (siteId === 'belt_1' || siteId === 'belt_2') {
      const count = siteId === 'belt_1' ? 14 : 16;
      for (let i = 0; i < count; i++) {
        const ang = (i / count) * Math.PI * 1.4 - Math.PI * 0.7;
        const rad = 26 + (i % 4) * 14 + Math.random() * 8;
        const oreId = (siteId === 'belt_2' && i % 3 !== 0) || (i % 2 === 1) ? 'scoriam' : 'veldite';
        const ore = D.ORES[oreId];
        state.entities.push({
          id: 'ent_' + nextEntId++,
          type: 'asteroid',
          oreId,
          name: `${ore.name} Asteroid (${100000 + Math.floor(Math.random() * 140000)})`,
          x: Math.sin(ang) * rad,
          y: (Math.random() - 0.5) * 12,
          z: -Math.cos(ang) * rad - 8,
          radius: 3.6 + Math.random() * 3.0,
          remainingM3: 450 + Math.floor(Math.random() * 600),
        });
      }
      // Friendly NPC miner
      state.entities.push({
        id: 'ent_' + nextEntId++,
        type: 'npc_miner',
        name: 'Miner Dax (Harvester)',
        x: -18, y: 3, z: -26,
        yaw: 0.8,
        mineTimer: 1.5,
      });
      if (siteId === 'belt_2') {
        spawnPirate('Core-Sec Raider Scout', 26, 2, -46, 160, 120, 100, 14, 18000);
      }
      addLog(`Arrived at ${siteId === 'belt_1' ? 'Asteroid Belt I' : 'Asteroid Belt II'}. Select an asteroid, press [L] to lock, and [F1] to mine.`, 'nav');
    } else if (siteId === 'cryo_1') {
      for (let i = 0; i < 12; i++) {
        const ang = (i / 12) * Math.PI * 1.5 - Math.PI * 0.75;
        const rad = 28 + (i % 3) * 15;
        state.entities.push({
          id: 'ent_' + nextEntId++,
          type: 'asteroid',
          oreId: 'ice_glacier',
          name: `Glacial Ice Chunk (${200000 + i * 1337})`,
          x: Math.sin(ang) * rad,
          y: (Math.random() - 0.5) * 10,
          z: -Math.cos(ang) * rad - 6,
          radius: 4.5 + Math.random() * 2.5,
          remainingM3: 1200,
        });
      }
      addLog('Arrived at Subzero Cryo Field. Swap to the Frostbite Cryo-Barge at Starforge to harvest Glacial Ice!', 'nav');
    } else if (siteId === 'anomaly_1') {
      spawnPirate('Void Raider Scout', -22, 2, -38, 180, 130, 110, 15, 22000);
      spawnPirate('Void Raider Interceptor', 18, -3, -44, 210, 150, 120, 18, 26000);
      spawnPirate('Void Raider Lieutenant', 2, 5, -56, 320, 240, 180, 24, 42000);
      addLog('Entered Pirate Hideout [Anomaly]! Lock hostiles [L] and activate weapons [F2] + Drones [D].', 'combat');
    } else if (siteId === 'gate_solaris') {
      state.entities.push({
        id: 'ent_' + nextEntId++,
        type: 'gate',
        name: 'Jump Gate: Solaris Gate (+0.9)',
        x: 0, y: 0, z: -42,
        radius: 10,
        locked: true,
      });
      addLog('Arrived at Solaris Gate. Inter-system jumps are locked in the Browser Demo.', 'warn');
    }

    // Auto-select nearest entity for immediate convenience
    if (state.entities.length > 0) {
      state.selectedId = state.entities[0].id;
    }
  }

  function spawnPirate(name, x, y, z, shd, arm, hul, dps, bounty) {
    state.entities.push({
      id: 'ent_' + nextEntId++,
      type: 'pirate',
      name,
      x, y, z,
      yaw: 0,
      shield: shd, maxShield: shd,
      armor: arm, maxArmor: arm,
      hull: hul, maxHull: hul,
      dps,
      bounty,
      fireTimer: 1.5 + Math.random() * 1.5,
      orbitAngle: Math.random() * Math.PI * 2,
    });
  }

  function selectEntity(id) {
    state.selectedId = id;
  }

  function toggleLock(id) {
    const targetId = id || state.selectedId;
    if (!targetId) return;
    const idx = state.lockedIds.indexOf(targetId);
    if (idx >= 0) {
      state.lockedIds.splice(idx, 1);
      return;
    }
    const ent = getEntity(targetId);
    if (!ent) return;
    if (state.lockedIds.length >= state.ship.maxTargets) {
      addLog(`Max target locks reached (${state.ship.maxTargets}/${state.ship.maxTargets}). Unlock a target first.`, 'warn');
      return;
    }
    state.lockedIds.push(targetId);
    addLog(`Target locked: ${ent.name}`, 'info');
  }

  function unlockTarget(id) {
    const idx = state.lockedIds.indexOf(id);
    if (idx >= 0) state.lockedIds.splice(idx, 1);
  }

  function setNav(mode, targetId = null) {
    if (state.docked || state.warping) return;
    state.navPoint = null;
    if (mode === 'idle') {
      state.navMode = 'idle';
      state.navTargetId = null;
      return;
    }
    if (mode === 'forward') {
      state.navMode = 'forward';
      state.navTargetId = null;
      return;
    }
    const tid = targetId || state.selectedId || state.lockedIds[0];
    if (!tid) {
      addLog('Select a target first to navigate.', 'warn');
      return;
    }
    state.navMode = mode;
    state.navTargetId = tid;
  }

  function flyToPoint(x, y, z) {
    if (state.docked || state.warping) return;
    state.navMode = 'point';
    state.navTargetId = null;
    state.navPoint = { x, y, z };
  }

  function adjustOrbitRange(delta) {
    state.orbitRangeKm = Math.max(4, Math.min(30, state.orbitRangeKm + delta));
  }

  function toggleModule(index) {
    if (state.docked || state.warping) return;
    const slot = state.modules[index];
    if (!slot) return;
    slot.active = !slot.active;
    if (slot.active) {
      slot.timer = 0.05; // trigger almost immediately on activation
    }
  }

  function allModulesOff() {
    state.modules.forEach((m) => { m.active = false; });
  }

  function toggleDrones() {
    state.dronesDeployed = !state.dronesDeployed;
    addLog(state.dronesDeployed ? `Deployed ${state.ship.drones} defense drones.` : 'Recalled defense drones.', 'info');
  }

  function warpToSite(siteId) {
    if (state.warping) return;
    if (state.docked) {
      state.docked = false;
    }
    const site = D.WARP_SITES.find((s) => s.id === siteId);
    if (!site) return;
    allModulesOff();
    state.warping = true;
    state.warpTimer = 2.4;
    state.warpTargetSite = siteId;
    state.navMode = 'idle';
    if (window.VF_AUDIO) window.VF_AUDIO.playSfx('warp', 0.85, 0.02);
    addLog(`Initiating warp drive to ${site.name}...`, 'nav');
  }

  function dockAtStation() {
    if (state.warping) return;
    if (state.currentSiteId !== 'station') {
      // Quick warp & auto-dock just like clicking DOCK PORT in Voidforge
      warpToSite('station');
      state.autoDockAfterWarp = true;
      return;
    }
    allModulesOff();
    state.docked = true;
    state.player.speed = 0;
    state.player.shield = state.player.maxShield;
    state.player.armor = state.player.maxArmor;
    state.player.hull = state.player.maxHull;
    state.player.cap = state.player.maxCap;
    addLog('Docked at Helios Prime Starforge. Hull & shields restored.', 'nav');
  }

  function undock() {
    state.docked = false;
    addLog('Undocked from Helios Prime Starforge.', 'nav');
  }

  function engageEntity(entId) {
    const ent = getEntity(entId);
    if (!ent || state.docked || state.warping) return;
    state.selectedId = ent.id;
    if (ent.type === 'station') {
      dockAtStation();
      return;
    }
    if (ent.type === 'gate') {
      window.dispatchEvent(new CustomEvent('vf-show-demo-modal', {
        detail: { reason: 'Inter-system Jump Gates are locked in the Browser Demo. Download the full game for all 23 systems across 4 regions!' }
      }));
      return;
    }
    if (ent.type === 'wreck') {
      lootWreck(ent);
      return;
    }
    // Lock if not already locked (and move it to primary target index 0)
    const idx = state.lockedIds.indexOf(ent.id);
    if (idx < 0) {
      if (state.lockedIds.length >= state.ship.maxTargets) {
        state.lockedIds.pop();
      }
      state.lockedIds.unshift(ent.id);
      addLog(`Target locked: ${ent.name}`, 'info');
    } else if (idx > 0) {
      state.lockedIds.splice(idx, 1);
      state.lockedIds.unshift(ent.id);
    }
    setNav('orbit', ent.id);

    // Activate matching modules (mining/ice for asteroids, turrets for pirates)
    if (ent.type === 'asteroid') {
      const wantCat = ent.oreId === 'ice_glacier' ? 'ice' : 'mining';
      state.modules.forEach((m) => {
        if (m.def.category === wantCat && !m.active) {
          m.active = true;
          m.timer = 0.05;
        }
      });
    } else if (ent.type === 'pirate') {
      state.modules.forEach((m) => {
        if (m.def.category === 'turret' && !m.active) {
          m.active = true;
          m.timer = 0.05;
        }
      });
    }
  }

  function interactSelected() {
    if (state.docked) {
      undock();
      return;
    }
    if (state.selectedId) engageEntity(state.selectedId);
  }

  function lootWreck(wreck) {
    if (distKm(state.player, wreck) > 20) {
      setNav('approach', wreck.id);
      addLog('Approaching wreck to loot...', 'info');
      return;
    }
    let lootedAny = false;
    for (const item of wreck.loot) {
      const added = addCargo(item.id, item.name, item.qty, 1.0, item.price, item.color, true);
      if (added > 0) {
        addLog(`Looted ${added}x ${item.name}`, 'loot');
        lootedAny = true;
      }
    }
    if (lootedAny) {
      state.entities = state.entities.filter((e) => e.id !== wreck.id);
      unlockTarget(wreck.id);
      if (state.selectedId === wreck.id) state.selectedId = null;
    } else {
      addLog('Cargo hold full! Dock at Starforge to sell.', 'warn');
    }
  }

  function sellAllCargo() {
    let totalCr = 0;
    let count = 0;
    for (const item of Object.values(state.cargo)) {
      totalCr += item.qty * item.price;
      count += item.qty;
    }
    if (totalCr <= 0) {
      addLog('No cargo to sell.', 'warn');
      return 0;
    }
    state.credits += totalCr;
    state.cargo = {};
    progressContract('sell', 1);
    addLog(`Sold cargo for +${totalCr.toLocaleString()} CR!`, 'loot');
    return totalCr;
  }

  function buyOrSelectShip(shipId) {
    const s = D.SHIPS[shipId];
    if (!s) return false;
    if (state.ownedShips.includes(shipId)) {
      loadShip(shipId);
      addLog(`Boarded ${s.name} (${s.classLabel}).`, 'nav');
      return true;
    }
    if (state.credits < s.price) {
      addLog(`Insufficient credits for ${s.name} (need ${s.price.toLocaleString()} CR).`, 'warn');
      return false;
    }
    state.credits -= s.price;
    state.ownedShips.push(shipId);
    loadShip(shipId);
    addLog(`Purchased & boarded ${s.name}!`, 'loot');
    return true;
  }

  function progressContract(type, amount) {
    for (const c of state.contracts) {
      if (c.type === type && !c.claimed) {
        c.progress = Math.min(c.target, c.progress + amount);
      }
    }
  }

  function claimContract(id) {
    const c = state.contracts.find((x) => x.id === id);
    if (!c || c.claimed || c.progress < c.target) return;
    c.claimed = true;
    state.credits += c.reward;
    addLog(`Contract completed: ${c.title} (+${c.reward.toLocaleString()} CR)!`, 'loot');
  }

  function damageEntity(ent, dmg) {
    let rem = dmg;
    if (ent.shield > 0) {
      const s = Math.min(ent.shield, rem);
      ent.shield -= s;
      rem -= s;
    }
    if (rem > 0 && ent.armor > 0) {
      const a = Math.min(ent.armor, rem);
      ent.armor -= a;
      rem -= a;
    }
    if (rem > 0) {
      ent.hull = Math.max(0, ent.hull - rem);
    }
    if (ent.hull <= 0) {
      // Destroyed!
      if (window.VF_RENDERER) window.VF_RENDERER.spawnExplosion(ent, 0xf38020, 34);
      if (window.VF_AUDIO) window.VF_AUDIO.playSfx(Math.random() < 0.5 ? 'explosion1' : 'explosion2', 0.9);
      state.credits += ent.bounty || 15000;
      progressContract('kill', 1);
      addLog(`Destroyed ${ent.name}! Bounty: +${(ent.bounty || 15000).toLocaleString()} CR`, 'combat');

      // Spawn lootable wreck
      const lootPool = [D.LOOT.salvage_alloy, D.LOOT.optical_circuit, D.LOOT.pirate_tag];
      const pick = lootPool[Math.floor(Math.random() * lootPool.length)];
      state.entities.push({
        id: 'ent_' + nextEntId++,
        type: 'wreck',
        name: `${ent.name} Wreck`,
        x: ent.x, y: ent.y, z: ent.z,
        loot: [{ ...pick, qty: 1 + Math.floor(Math.random() * 2) }],
      });

      state.entities = state.entities.filter((e) => e.id !== ent.id);
      unlockTarget(ent.id);
      if (state.selectedId === ent.id) state.selectedId = null;
    }
  }

  function damagePlayer(dmg) {
    const p = state.player;
    let rem = dmg;
    if (p.shield > 0) {
      const s = Math.min(p.shield, rem);
      p.shield -= s;
      rem -= s;
      if (window.VF_RENDERER) window.VF_RENDERER.flashPlayerShield();
    }
    if (rem > 0 && p.armor > 0) {
      const a = Math.min(p.armor, rem);
      p.armor -= a;
      rem -= a;
    }
    if (rem > 0) {
      p.hull = Math.max(0, p.hull - rem);
    }
    if (window.VF_AUDIO) window.VF_AUDIO.playSfx('impact', 0.55);
    if (p.hull <= 0) {
      addLog('Ship hull breached! Emergency escape pod returned you to Helios Prime Starforge.', 'warn');
      populateSite('station');
      dockAtStation();
    }
  }

  function update(dt) {
    if (!state.started) return;

    // Warp sequence
    if (state.warping) {
      state.warpTimer -= dt;
      state.player.speed = 9999;
      if (state.warpTimer <= 0) {
        state.warping = false;
        if (window.VF_AUDIO) window.VF_AUDIO.playSfx('warp_in', 0.85, 0.02);
        populateSite(state.warpTargetSite);
        if (state.autoDockAfterWarp && state.warpTargetSite === 'station') {
          state.autoDockAfterWarp = false;
          dockAtStation();
        }
      }
      return;
    }

    if (state.docked) return;

    const p = state.player;
    // Passive regen
    p.cap = Math.min(p.maxCap, p.cap + state.ship.capRegen * dt);
    p.shield = Math.min(p.maxShield, p.shield + state.ship.maxShield * 0.012 * dt);

    // Speed multiplier from active Afterburner
    let speedMult = 1.0;
    for (const m of state.modules) {
      if (m.active && m.def.category === 'prop') speedMult = Math.max(speedMult, m.def.power);
    }
    const maxWorldSpeed = (state.ship.maxSpeed / 22) * speedMult; // scaled for 3D scene

    // Navigation physics
    let desiredVx = 0, desiredVy = 0, desiredVz = 0;
    const navTarget = state.navTargetId ? getEntity(state.navTargetId) : null;
    if (state.navMode === 'forward') {
      desiredVx = -Math.sin(p.yaw) * maxWorldSpeed;
      desiredVz = -Math.cos(p.yaw) * maxWorldSpeed;
    } else if (state.navMode === 'point' && state.navPoint) {
      const dx = state.navPoint.x - p.x;
      const dy = state.navPoint.y - p.y;
      const dz = state.navPoint.z - p.z;
      const d = Math.sqrt(dx * dx + dy * dy + dz * dz);
      if (d > 2.0) {
        desiredVx = (dx / d) * maxWorldSpeed;
        desiredVy = (dy / d) * maxWorldSpeed;
        desiredVz = (dz / d) * maxWorldSpeed;
      } else {
        state.navMode = 'idle';
        state.navPoint = null;
      }
    } else if (navTarget) {
      const dx = navTarget.x - p.x;
      const dy = navTarget.y - p.y;
      const dz = navTarget.z - p.z;
      const d = Math.sqrt(dx * dx + dy * dy + dz * dz) || 1;
      const dKm = d * 0.5;
      if (state.navMode === 'approach') {
        if (dKm > 2.5) {
          desiredVx = (dx / d) * maxWorldSpeed;
          desiredVy = (dy / d) * maxWorldSpeed;
          desiredVz = (dz / d) * maxWorldSpeed;
        }
      } else if (state.navMode === 'orbit') {
        const desiredD = state.orbitRangeKm * 2;
        const radial = Math.max(-1, Math.min(1, (d - desiredD) / 8));
        const tx = -dz / d;
        const tz = dx / d;
        const rx = dx / d;
        const rz = dz / d;
        desiredVx = (tx * 0.85 + rx * radial * 0.6) * maxWorldSpeed;
        desiredVy = (dy / d) * maxWorldSpeed * 0.35;
        desiredVz = (tz * 0.85 + rz * radial * 0.6) * maxWorldSpeed;
      } else if (state.navMode === 'keep') {
        const desiredD = state.orbitRangeKm * 2;
        if (Math.abs(d - desiredD) > 2) {
          const sign = d > desiredD ? 1 : -1;
          desiredVx = (dx / d) * sign * maxWorldSpeed;
          desiredVy = (dy / d) * sign * maxWorldSpeed;
          desiredVz = (dz / d) * sign * maxWorldSpeed;
        }
      }
    }

    p.vx += (desiredVx - p.vx) * Math.min(1, dt * 2.5);
    p.vy += (desiredVy - p.vy) * Math.min(1, dt * 2.5);
    p.vz += (desiredVz - p.vz) * Math.min(1, dt * 2.5);
    p.x += p.vx * dt;
    p.y += p.vy * dt;
    p.z += p.vz * dt;
    const vMag = Math.sqrt(p.vx * p.vx + p.vy * p.vy + p.vz * p.vz);
    p.speed = Math.round(vMag * 22);
    if (vMag > 0.3) {
      p.yaw = Math.atan2(-p.vx, -p.vz);
    }

    // Active Modules
    const primaryTarget = state.lockedIds.length > 0 ? getEntity(state.lockedIds[0]) : null;
    for (const m of state.modules) {
      if (!m.active) {
        m.timer = 0;
        continue;
      }
      m.timer -= dt;
      if (m.timer <= 0) {
        const def = m.def;
        if (p.cap < def.capCost) {
          addLog(`Capacitor low — ${def.name} paused.`, 'warn');
          m.active = false;
          continue;
        }
        if (def.category === 'mining' || def.category === 'ice') {
          if (!primaryTarget || primaryTarget.type !== 'asteroid') {
            addLog(`${def.name}: Lock an ${def.category === 'ice' ? 'ice chunk' : 'asteroid'} first [L].`, 'warn');
            m.active = false;
            continue;
          }
          if (def.category === 'ice' && primaryTarget.oreId !== 'ice_glacier') {
            addLog('Cryo Harvester only works on Glacial Ice Chunks (Subzero Cryo Field).', 'warn');
            m.active = false;
            continue;
          }
          if (def.category === 'mining' && primaryTarget.oreId === 'ice_glacier') {
            addLog('Use the Frostbite Cryo-Barge to harvest Glacial Ice Chunks!', 'warn');
            m.active = false;
            continue;
          }
          const d = distKm(p, primaryTarget);
          if (d > def.rangeKm) {
            setNav('orbit', primaryTarget.id);
            m.timer = 0.8;
            continue;
          }
          p.cap -= def.capCost;
          m.timer = def.cycleSec;
          const ore = D.ORES[primaryTarget.oreId];
          const units = Math.max(1, Math.floor(def.power / ore.volumeM3));
          const added = addCargo(ore.id, ore.name, units, ore.volumeM3, ore.price, ore.color, false);
          if (window.VF_RENDERER) {
            window.VF_RENDERER.spawnBeam(p, primaryTarget, def.category === 'ice' ? 0x38bdf8 : 0xfbbf24, Math.min(2.2, def.cycleSec * 0.85));
          }
          if (added > 0) {
            const addedM3 = added * ore.volumeM3;
            progressContract('mine', addedM3);
            addLog(`Mined ${added}x ${ore.name} (+${addedM3.toFixed(1)} m3)`, 'mine');
          } else {
            addLog('Ore hold full! Dock at Helios Prime Starforge to sell.', 'warn');
            m.active = false;
          }
        } else if (def.category === 'turret') {
          if (!primaryTarget || primaryTarget.type !== 'pirate') {
            addLog(`${def.name}: Lock a hostile target first [L].`, 'warn');
            m.active = false;
            continue;
          }
          const d = distKm(p, primaryTarget);
          if (d > def.rangeKm) {
            setNav('orbit', primaryTarget.id);
            m.timer = 0.6;
            continue;
          }
          p.cap -= def.capCost;
          m.timer = def.cycleSec;
          if (window.VF_RENDERER) {
            window.VF_RENDERER.spawnBeam(p, primaryTarget, def.sfx === 'railgun' ? 0xf38020 : 0x38bdf8, 0.45);
          }
          if (window.VF_AUDIO) window.VF_AUDIO.playSfx(def.sfx || 'laser', 0.72);
          damageEntity(primaryTarget, def.power);
        } else if (def.category === 'shield') {
          p.cap -= def.capCost;
          m.timer = def.cycleSec;
          p.shield = Math.min(p.maxShield, p.shield + def.power);
          if (window.VF_RENDERER) window.VF_RENDERER.flashPlayerShield();
        } else if (def.category === 'armor') {
          p.cap -= def.capCost;
          m.timer = def.cycleSec;
          p.armor = Math.min(p.maxArmor, p.armor + def.power);
        } else if (def.category === 'prop') {
          p.cap -= def.capCost;
          m.timer = def.cycleSec;
        }
      }
    }

    // Defense & Mining Drones (prioritize hostiles if present, otherwise mine locked/selected ore!)
    if (state.dronesDeployed && state.ship.drones > 0) {
      state.droneFireTimer -= dt;
      if (state.droneFireTimer <= 0) {
        const hostile = (primaryTarget && primaryTarget.type === 'pirate' && distKm(p, primaryTarget) <= 32)
          ? primaryTarget
          : state.entities.find((e) => e.type === 'pirate' && distKm(p, e) <= 32);
        if (hostile) {
          state.droneFireTimer = 1.8;
          const dmg = state.ship.drones * 10;
          if (window.VF_RENDERER) window.VF_RENDERER.spawnBeam(p, hostile, 0x22c55e, 0.35);
          damageEntity(hostile, dmg);
        } else {
          const rock = (primaryTarget && primaryTarget.type === 'asteroid' && distKm(p, primaryTarget) <= 25)
            ? primaryTarget
            : (state.selectedId ? getEntity(state.selectedId) : null);
          if (rock && rock.type === 'asteroid' && distKm(p, rock) <= 25) {
            state.droneFireTimer = 3.0;
            const ore = D.ORES[rock.oreId];
            if (ore) {
              const m3 = state.ship.drones * 4.5;
              const units = Math.max(1, Math.floor(m3 / ore.volumeM3));
              const added = addCargo(ore.id, ore.name, units, ore.volumeM3, ore.price, ore.color, false);
              if (window.VF_RENDERER) {
                window.VF_RENDERER.spawnBeam(p, rock, rock.oreId === 'ice_glacier' ? 0x38bdf8 : 0xfbbf24, 1.4);
              }
              if (added > 0) {
                progressContract('mine', added * ore.volumeM3);
              }
            }
          }
        }
      }
    }

    // NPC & Pirate AI
    for (const ent of [...state.entities]) {
      if (ent.type === 'pirate') {
        ent.orbitAngle += dt * 0.45;
        const desiredX = p.x + Math.cos(ent.orbitAngle) * 26;
        const desiredZ = p.z + Math.sin(ent.orbitAngle) * 26;
        const dx = desiredX - ent.x;
        const dz = desiredZ - ent.z;
        const d = Math.sqrt(dx * dx + dz * dz) || 1;
        ent.x += (dx / d) * 6.5 * dt;
        ent.z += (dz / d) * 6.5 * dt;
        ent.yaw = Math.atan2(-dx, -dz);

        ent.fireTimer -= dt;
        if (ent.fireTimer <= 0 && distKm(p, ent) <= 28) {
          ent.fireTimer = 2.4 + Math.random() * 0.8;
          if (window.VF_RENDERER) window.VF_RENDERER.spawnBeam(ent, p, 0xef4444, 0.35);
          if (window.VF_AUDIO) window.VF_AUDIO.playSfx('laser', 0.4, 0.15);
          damagePlayer(ent.dps);
        }
      } else if (ent.type === 'npc_miner') {
        ent.mineTimer = (ent.mineTimer || 2) - dt;
        if (ent.mineTimer <= 0) {
          ent.mineTimer = 3.8;
          const rock = state.entities.find((e) => e.type === 'asteroid');
          if (rock && window.VF_RENDERER) {
            window.VF_RENDERER.spawnBeam(ent, rock, 0xf59e0b, 2.2);
          }
        }
      }
    }
  }

  function start() {
    state.started = true;
    loadShip('corvette_drifter');
    populateSite('belt_1');
    addLog('Welcome to Voidforge Browser Demo (Helios Prime — Core-Sec +1.0).', 'nav');
  }

  return {
    state,
    start,
    update,
    distKm,
    getEntity,
    getCargoUsedM3,
    selectEntity,
    toggleLock,
    unlockTarget,
    setNav,
    flyToPoint,
    adjustOrbitRange,
    toggleModule,
    allModulesOff,
    toggleDrones,
    warpToSite,
    dockAtStation,
    undock,
    engageEntity,
    interactSelected,
    sellAllCargo,
    buyOrSelectShip,
    claimContract,
  };
})();
