// Voidforge Browser Demo — 3D WebGL Space Renderer (Three.js)
// Matches Voidforge's Helios Prime aesthetic: ringed gas giant, procedural ships,
// textured craggy asteroids, volumetric beams, tactical range ring, warp streaks.

window.VF_RENDERER = (() => {
  let container = null;
  let renderer = null;
  let canvas2d = null;
  let ctx2d = null;
  let use2dFallback = false;
  let scene = null;
  let camera = null;
  const fallbackStars = [];

  // Camera orbit state
  const camState = {
    yaw: 0.65,
    pitch: 0.42,
    distance: 42,
    targetYaw: 0.65,
    targetPitch: 0.42,
    targetDistance: 42,
    dragging: false,
    dragMoved: false,
    lastX: 0,
    lastY: 0,
  };

  let playerGroup = null;
  let playerShieldMesh = null;
  let playerShieldFlash = 0;
  let tacticalRing = null;
  let planetGroup = null;
  let starField = null;
  let warpLines = null;
  let warpAlpha = 0;

  const entityMeshes = new Map(); // entityId -> THREE.Group
  const beamMeshes = [];
  const particleBursts = [];
  const droneMeshes = [];

  const raycaster = new THREE.Raycaster();
  const mouseNdc = new THREE.Vector2();

  // Cached procedural textures
  let asteroidTexCache = {};

  function makePlanetTexture() {
    const c = document.createElement('canvas');
    c.width = 512;
    c.height = 256;
    const g = c.getContext('2d');
    const bands = [
      '#3a4d7a', '#6c7ba8', '#c89b62', '#8c6947', '#4a6196',
      '#d9b580', '#5a73a6', '#b88854', '#384b75', '#8796bf',
      '#c99d66', '#465885', '#2a3759'
    ];
    for (let y = 0; y < 256; y++) {
      const t = (y / 256) * (bands.length - 1);
      const idx = Math.floor(t);
      g.fillStyle = bands[idx];
      g.fillRect(0, y, 512, 2);
    }
    // Add wispy storms
    for (let i = 0; i < 65; i++) {
      g.fillStyle = i % 2 === 0 ? 'rgba(240, 220, 185, 0.16)' : 'rgba(40, 60, 110, 0.2)';
      g.beginPath();
      g.ellipse(Math.random() * 512, Math.random() * 256, 18 + Math.random() * 50, 3 + Math.random() * 8, 0, 0, Math.PI * 2);
      g.fill();
    }
    const tex = new THREE.CanvasTexture(c);
    tex.wrapS = THREE.RepeatWrapping;
    return tex;
  }

  function makeRingTexture() {
    const c = document.createElement('canvas');
    c.width = 256;
    c.height = 16;
    const g = c.getContext('2d');
    for (let x = 0; x < 256; x++) {
      const u = x / 256;
      const alpha = Math.sin(u * Math.PI) * (0.35 + 0.35 * Math.sin(u * 42)) * (u > 0.15 && u < 0.92 ? 1 : 0);
      g.fillStyle = `rgba(195, 208, 228, ${Math.max(0, alpha * 0.72).toFixed(3)})`;
      g.fillRect(x, 0, 1, 16);
    }
    return new THREE.CanvasTexture(c);
  }

  function makeAsteroidTexture(key, baseHex, veinHex) {
    if (asteroidTexCache[key]) return asteroidTexCache[key];
    const c = document.createElement('canvas');
    c.width = 256;
    c.height = 256;
    const g = c.getContext('2d');
    g.fillStyle = baseHex;
    g.fillRect(0, 0, 256, 256);
    for (let i = 0; i < 240; i++) {
      const r = 3 + Math.random() * 16;
      g.fillStyle = i % 3 === 0 ? 'rgba(0,0,0,0.28)' : 'rgba(255,255,255,0.08)';
      g.beginPath();
      g.arc(Math.random() * 256, Math.random() * 256, r, 0, Math.PI * 2);
      g.fill();
    }
    // Glowing ore veins
    g.strokeStyle = veinHex;
    g.lineWidth = 2.5;
    for (let i = 0; i < 22; i++) {
      g.beginPath();
      let x = Math.random() * 256;
      let y = Math.random() * 256;
      g.moveTo(x, y);
      for (let s = 0; s < 4; s++) {
        x += (Math.random() - 0.5) * 40;
        y += (Math.random() - 0.5) * 40;
        g.lineTo(x, y);
      }
      g.stroke();
    }
    const tex = new THREE.CanvasTexture(c);
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
    asteroidTexCache[key] = tex;
    return tex;
  }

  function buildShipMesh(style) {
    const group = new THREE.Group();
    const hullColors = {
      drifter:   { main: 0x3b6ea5, trim: 0x1e293b, glow: 0x38bdf8 },
      sifter:    { main: 0xb4782a, trim: 0x26262b, glow: 0xfbbf24 },
      viper:     { main: 0x8b2e35, trim: 0x1e2028, glow: 0xf38020 },
      frostbite: { main: 0x5ba8c8, trim: 0x1a2c3d, glow: 0x4de0ff },
      pirate:    { main: 0x6b1f29, trim: 0x18181b, glow: 0xef4444 },
      npc_miner: { main: 0x8a7d58, trim: 0x24262b, glow: 0xf59e0b },
    };
    const pal = hullColors[style] || hullColors.drifter;
    const matMain = new THREE.MeshStandardMaterial({ color: pal.main, metalness: 0.65, roughness: 0.32 });
    const matTrim = new THREE.MeshStandardMaterial({ color: pal.trim, metalness: 0.75, roughness: 0.4 });
    const matGlow = new THREE.MeshBasicMaterial({ color: pal.glow });

    if (style === 'frostbite') {
      // Wide industrial cryo-barge
      const core = new THREE.Mesh(new THREE.BoxGeometry(3.4, 1.3, 6.4), matMain);
      group.add(core);
      const podL = new THREE.Mesh(new THREE.BoxGeometry(1.2, 1.0, 5.2), matTrim);
      podL.position.set(-2.3, 0, 0.3);
      group.add(podL);
      const podR = podL.clone();
      podR.position.x = 2.3;
      group.add(podR);
      const cryoL = new THREE.Mesh(new THREE.CylinderGeometry(0.45, 0.45, 4.4, 8), matGlow);
      cryoL.rotation.x = Math.PI / 2;
      cryoL.position.set(-2.3, 0.65, 0.5);
      group.add(cryoL);
      const cryoR = cryoL.clone();
      cryoR.position.x = 2.3;
      group.add(cryoR);
    } else if (style === 'sifter') {
      // Industrial mining frigate with twin forward prongs
      const body = new THREE.Mesh(new THREE.BoxGeometry(2.4, 1.1, 4.8), matMain);
      group.add(body);
      const prongL = new THREE.Mesh(new THREE.BoxGeometry(0.55, 0.6, 2.8), matTrim);
      prongL.position.set(-1.1, 0, -3.2);
      group.add(prongL);
      const prongR = prongL.clone();
      prongR.position.x = 1.1;
      group.add(prongR);
      const bridge = new THREE.Mesh(new THREE.BoxGeometry(1.4, 0.7, 1.8), matTrim);
      bridge.position.set(0, 0.75, 0.6);
      group.add(bridge);
    } else if (style === 'viper' || style === 'pirate') {
      // Aggressive swept-wing combat frigate
      const nose = new THREE.Mesh(new THREE.ConeGeometry(1.25, 5.4, 6), matMain);
      nose.rotation.x = -Math.PI / 2;
      group.add(nose);
      const wing = new THREE.Mesh(new THREE.BoxGeometry(5.6, 0.25, 1.9), matTrim);
      wing.position.set(0, 0, 1.0);
      group.add(wing);
      const fin = new THREE.Mesh(new THREE.BoxGeometry(0.25, 1.4, 1.8), matMain);
      fin.position.set(0, 0.6, 1.3);
      group.add(fin);
    } else {
      // Drifter Mk I / default sleek scout
      const hull = new THREE.Mesh(new THREE.ConeGeometry(1.3, 4.8, 5), matMain);
      hull.rotation.x = -Math.PI / 2;
      group.add(hull);
      const wings = new THREE.Mesh(new THREE.BoxGeometry(4.4, 0.24, 1.6), matTrim);
      wings.position.set(0, -0.1, 0.9);
      group.add(wings);
      const canopy = new THREE.Mesh(new THREE.BoxGeometry(0.85, 0.55, 1.5), matGlow);
      canopy.position.set(0, 0.45, -0.2);
      group.add(canopy);
    }

    // Engine thruster glow at rear (+Z)
    const thrL = new THREE.Mesh(new THREE.SphereGeometry(0.42, 8, 8), matGlow);
    thrL.position.set(-0.65, 0, 2.6);
    group.add(thrL);
    const thrR = thrL.clone();
    thrR.position.x = 0.65;
    group.add(thrR);

    return group;
  }

  function buildStationMesh() {
    const g = new THREE.Group();
    const matDark = new THREE.MeshStandardMaterial({ color: 0x2a3444, metalness: 0.75, roughness: 0.35 });
    const matLight = new THREE.MeshStandardMaterial({ color: 0x4b5c78, metalness: 0.6, roughness: 0.3 });
    const matGlow = new THREE.MeshBasicMaterial({ color: 0x38bdf8 });
    const matOrange = new THREE.MeshBasicMaterial({ color: 0xf38020 });

    const spire = new THREE.Mesh(new THREE.CylinderGeometry(3.2, 5.5, 28, 8), matDark);
    g.add(spire);
    const ring = new THREE.Mesh(new THREE.TorusGeometry(13, 1.6, 10, 32), matLight);
    ring.rotation.x = Math.PI / 2;
    g.add(ring);
    const glowRing = new THREE.Mesh(new THREE.TorusGeometry(13, 0.32, 8, 32), matGlow);
    glowRing.rotation.x = Math.PI / 2;
    glowRing.position.y = 1.65;
    g.add(glowRing);
    const bay = new THREE.Mesh(new THREE.BoxGeometry(7, 3.2, 10), matDark);
    bay.position.set(0, -4, 6);
    g.add(bay);
    const beacon = new THREE.Mesh(new THREE.SphereGeometry(1.1, 10, 10), matOrange);
    beacon.position.set(0, 15, 0);
    g.add(beacon);

    g.userData.spinRing = ring;
    return g;
  }

  function buildGateMesh() {
    const g = new THREE.Group();
    const mat = new THREE.MeshStandardMaterial({ color: 0x334155, metalness: 0.8, roughness: 0.3 });
    const ring = new THREE.Mesh(new THREE.TorusGeometry(9, 1.1, 10, 28), mat);
    g.add(ring);
    const portal = new THREE.Mesh(
      new THREE.CircleGeometry(7.8, 28),
      new THREE.MeshBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.25, side: THREE.DoubleSide })
    );
    g.add(portal);
    return g;
  }

  function buildAsteroidMesh(oreId, radius) {
    const geo = new THREE.IcosahedronGeometry(radius, 2);
    const pos = geo.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      const n = 0.78 + 0.38 * Math.abs(Math.sin(vx * 1.9 + vy * 2.3) * Math.cos(vz * 2.1));
      pos.setXYZ(i, vx * n, vy * n, vz * n);
    }
    geo.computeVertexNormals();

    let mat;
    if (oreId === 'ice_glacier') {
      mat = new THREE.MeshStandardMaterial({
        color: 0x7ce8ff,
        emissive: 0x0b3a4a,
        metalness: 0.2,
        roughness: 0.15,
        transparent: true,
        opacity: 0.88,
      });
    } else if (oreId === 'scoriam') {
      mat = new THREE.MeshStandardMaterial({
        map: makeAsteroidTexture('scoriam', '#4f3a2b', '#e08b46'),
        roughness: 0.85,
        metalness: 0.15,
      });
    } else {
      mat = new THREE.MeshStandardMaterial({
        map: makeAsteroidTexture('veldite', '#5b4b38', '#e8b964'),
        roughness: 0.85,
        metalness: 0.15,
      });
    }
    const mesh = new THREE.Mesh(geo, mat);
    const g = new THREE.Group();
    g.add(mesh);
    return g;
  }

  function buildWreckMesh() {
    const g = new THREE.Group();
    const mat = new THREE.MeshStandardMaterial({ color: 0x475569, metalness: 0.7, roughness: 0.6 });
    const box = new THREE.Mesh(new THREE.BoxGeometry(2.2, 1.0, 3.0), mat);
    box.rotation.set(0.5, 0.3, 0.8);
    g.add(box);
    const beacon = new THREE.Mesh(new THREE.SphereGeometry(0.35, 8, 8), new THREE.MeshBasicMaterial({ color: 0x22c55e }));
    beacon.position.y = 1.1;
    g.add(beacon);
    return g;
  }

  function tryCreateWebGLRenderer(w, h) {
    const attempts = [
      () => new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' }),
      () => new THREE.WebGLRenderer({ antialias: false, failIfMajorPerformanceCaveat: false }),
      () => {
        const c = document.createElement('canvas');
        const gl = c.getContext('webgl2', { antialias: false }) ||
                   c.getContext('webgl', { antialias: false }) ||
                   c.getContext('experimental-webgl', { antialias: false });
        if (!gl) throw new Error('No WebGL context');
        return new THREE.WebGLRenderer({ canvas: c, context: gl, antialias: false });
      }
    ];
    for (const fn of attempts) {
      try {
        const r = fn();
        r.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
        r.setSize(w, h);
        return r;
      } catch (_) {}
    }
    return null;
  }

  function init(el) {
    container = el;
    const w = container.clientWidth || window.innerWidth;
    const h = container.clientHeight || window.innerHeight;
    camera = new THREE.PerspectiveCamera(58, w / h, 0.5, 4000);

    renderer = tryCreateWebGLRenderer(w, h);
    if (!renderer) {
      use2dFallback = true;
      canvas2d = document.createElement('canvas');
      canvas2d.width = w;
      canvas2d.height = h;
      canvas2d.style.width = '100%';
      canvas2d.style.height = '100%';
      canvas2d.style.display = 'block';
      ctx2d = canvas2d.getContext('2d');
      container.appendChild(canvas2d);
      for (let i = 0; i < 320; i++) {
        fallbackStars.push({
          x: Math.random(),
          y: Math.random(),
          s: 0.7 + Math.random() * 1.8,
          a: 0.35 + Math.random() * 0.65,
        });
      }
      bindInputEvents(canvas2d);
      window.addEventListener('resize', resize);
      return;
    }

    scene = new THREE.Scene();
    scene.background = new THREE.Color(0x050811);
    scene.fog = new THREE.FogExp2(0x070d1c, 0.00055);
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.15;
    container.appendChild(renderer.domElement);

    // Lighting
    const hemi = new THREE.HemisphereLight(0x6b93d6, 0x101828, 0.85);
    scene.add(hemi);
    const sunLight = new THREE.DirectionalLight(0xfff4df, 1.7);
    sunLight.position.set(-220, 180, -260);
    scene.add(sunLight);
    const rimLight = new THREE.DirectionalLight(0x38bdf8, 0.65);
    rimLight.position.set(160, -80, 180);
    scene.add(rimLight);

    // Starfield
    const starCount = 2200;
    const starPos = new Float32Array(starCount * 3);
    const starCol = new Float32Array(starCount * 3);
    for (let i = 0; i < starCount; i++) {
      const r = 900 + Math.random() * 1400;
      const theta = Math.random() * Math.PI * 2;
      const phi = Math.acos(2 * Math.random() - 1);
      starPos[i * 3] = r * Math.sin(phi) * Math.cos(theta);
      starPos[i * 3 + 1] = r * Math.cos(phi);
      starPos[i * 3 + 2] = r * Math.sin(phi) * Math.sin(theta);
      const tint = Math.random();
      starCol[i * 3] = tint < 0.2 ? 0.75 : 1.0;
      starCol[i * 3 + 1] = tint < 0.2 ? 0.88 : 0.96;
      starCol[i * 3 + 2] = tint > 0.8 ? 0.78 : 1.0;
    }
    const starGeo = new THREE.BufferGeometry();
    starGeo.setAttribute('position', new THREE.BufferAttribute(starPos, 3));
    starGeo.setAttribute('color', new THREE.BufferAttribute(starCol, 3));
    starField = new THREE.Points(
      starGeo,
      new THREE.PointsMaterial({ size: 2.2, vertexColors: true, transparent: true, opacity: 0.9 })
    );
    scene.add(starField);

    // Ringed Gas Giant Planet (Helios Prime signature backdrop!)
    planetGroup = new THREE.Group();
    const planetMesh = new THREE.Mesh(
      new THREE.SphereGeometry(145, 36, 28),
      new THREE.MeshStandardMaterial({ map: makePlanetTexture(), roughness: 0.85, metalness: 0.05 })
    );
    planetGroup.add(planetMesh);
    const ringGeo = new THREE.RingGeometry(185, 290, 64);
    const ringMat = new THREE.MeshBasicMaterial({
      map: makeRingTexture(),
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0.75,
    });
    const ringMesh = new THREE.Mesh(ringGeo, ringMat);
    ringMesh.rotation.x = Math.PI / 2.35;
    ringMesh.rotation.y = 0.22;
    planetGroup.add(ringMesh);
    planetGroup.position.set(-220, 210, -680);
    scene.add(planetGroup);

    // Tactical range ring around player
    const ringPts = [];
    for (let i = 0; i <= 64; i++) {
      const a = (i / 64) * Math.PI * 2;
      ringPts.push(new THREE.Vector3(Math.cos(a) * 26, 0, Math.sin(a) * 26));
    }
    tacticalRing = new THREE.Line(
      new THREE.BufferGeometry().setFromPoints(ringPts),
      new THREE.LineBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.28 })
    );
    scene.add(tacticalRing);

    // Warp streaks
    const warpGeo = new THREE.BufferGeometry();
    const warpVerts = [];
    for (let i = 0; i < 160; i++) {
      const a = Math.random() * Math.PI * 2;
      const rad = 8 + Math.random() * 65;
      const z = (Math.random() - 0.5) * 220;
      warpVerts.push(Math.cos(a) * rad, Math.sin(a) * rad, z);
      warpVerts.push(Math.cos(a) * rad, Math.sin(a) * rad, z - 28);
    }
    warpGeo.setAttribute('position', new THREE.Float32BufferAttribute(warpVerts, 3));
    warpLines = new THREE.LineSegments(
      warpGeo,
      new THREE.LineBasicMaterial({ color: 0x7dd3fc, transparent: true, opacity: 0 })
    );
    scene.add(warpLines);

    setPlayerShip('drifter');
    bindInputEvents(renderer.domElement);
    window.addEventListener('resize', resize);
  }

  function setPlayerShip(style) {
    if (use2dFallback || !scene) return;
    if (playerGroup) scene.remove(playerGroup);
    playerGroup = buildShipMesh(style);
    playerShieldMesh = new THREE.Mesh(
      new THREE.SphereGeometry(style === 'frostbite' ? 4.4 : 3.2, 20, 16),
      new THREE.MeshBasicMaterial({
        color: 0x38bdf8,
        transparent: true,
        opacity: 0.0,
        wireframe: true,
      })
    );
    playerGroup.add(playerShieldMesh);
    scene.add(playerGroup);
  }

  function flashPlayerShield() {
    playerShieldFlash = 0.55;
  }

  function resize() {
    if (!container || !camera) return;
    const w = Math.max(320, container.clientWidth);
    const h = Math.max(240, container.clientHeight);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
    if (use2dFallback && canvas2d) {
      canvas2d.width = w;
      canvas2d.height = h;
    } else if (renderer) {
      renderer.setSize(w, h);
    }
  }

  function resetCamera() {
    camState.targetYaw = 0.65;
    camState.targetPitch = 0.42;
    camState.targetDistance = 42;
  }

  function bindInputEvents(dom) {
    dom.addEventListener('contextmenu', (e) => e.preventDefault());

    dom.addEventListener('pointerdown', (e) => {
      camState.dragging = true;
      camState.dragMoved = false;
      camState.lastX = e.clientX;
      camState.lastY = e.clientY;
    });

    window.addEventListener('pointermove', (e) => {
      if (!camState.dragging) return;
      const dx = e.clientX - camState.lastX;
      const dy = e.clientY - camState.lastY;
      if (Math.abs(dx) + Math.abs(dy) > 3) camState.dragMoved = true;
      camState.lastX = e.clientX;
      camState.lastY = e.clientY;
      camState.targetYaw -= dx * 0.006;
      camState.targetPitch = Math.max(-1.2, Math.min(1.35, camState.targetPitch + dy * 0.006));
    });

    window.addEventListener('pointerup', (e) => {
      if (camState.dragging && !camState.dragMoved && e.target === dom) {
        pickEntityAt(e.clientX, e.clientY);
      }
      camState.dragging = false;
    });

    dom.addEventListener('wheel', (e) => {
      e.preventDefault();
      camState.targetDistance = Math.max(14, Math.min(165, camState.targetDistance * (1 + e.deltaY * 0.001)));
    }, { passive: false });
  }

  function pickEntityAt(clientX, clientY) {
    if (!camera || !window.VF_ENGINE) return;
    if (use2dFallback && canvas2d) {
      const rect = canvas2d.getBoundingClientRect();
      const mx = clientX - rect.left;
      const my = clientY - rect.top;
      let best = null, bestD = 36;
      for (const ent of window.VF_ENGINE.state.entities) {
        const pt = projectToScreen(ent);
        if (!pt) continue;
        const d = Math.hypot(pt.x - mx, pt.y - my);
        if (d < bestD) { bestD = d; best = ent.id; }
      }
      if (best) window.VF_ENGINE.selectEntity(best);
      return;
    }
    if (!renderer) return;
    const rect = renderer.domElement.getBoundingClientRect();
    mouseNdc.x = ((clientX - rect.left) / rect.width) * 2 - 1;
    mouseNdc.y = -((clientY - rect.top) / rect.height) * 2 + 1;
    raycaster.setFromCamera(mouseNdc, camera);
    const meshes = Array.from(entityMeshes.values());
    const hits = raycaster.intersectObjects(meshes, true);
    if (hits.length > 0) {
      let obj = hits[0].object;
      while (obj && !obj.userData.entityId) obj = obj.parent;
      if (obj && obj.userData.entityId) {
        window.VF_ENGINE.selectEntity(obj.userData.entityId);
      }
    }
  }

  function syncEntities(entities) {
    const activeIds = new Set();
    for (const ent of entities) {
      activeIds.add(ent.id);
      let mesh = entityMeshes.get(ent.id);
      if (!mesh) {
        if (ent.type === 'station') mesh = buildStationMesh();
        else if (ent.type === 'gate') mesh = buildGateMesh();
        else if (ent.type === 'asteroid') mesh = buildAsteroidMesh(ent.oreId, ent.radius || 4.5);
        else if (ent.type === 'pirate') mesh = buildShipMesh('pirate');
        else if (ent.type === 'npc_miner') mesh = buildShipMesh('npc_miner');
        else if (ent.type === 'wreck') mesh = buildWreckMesh();
        else mesh = buildAsteroidMesh('veldite', 3);
        mesh.userData.entityId = ent.id;
        scene.add(mesh);
        entityMeshes.set(ent.id, mesh);
      }
      mesh.position.set(ent.x, ent.y, ent.z);
      if (ent.yaw !== undefined) mesh.rotation.y = ent.yaw;
      if (ent.type === 'asteroid') {
        mesh.rotation.x += 0.0015;
        mesh.rotation.y += 0.0022;
      } else if (ent.type === 'station' && mesh.userData.spinRing) {
        mesh.userData.spinRing.rotation.z += 0.004;
      }
    }
    for (const [id, mesh] of entityMeshes.entries()) {
      if (!activeIds.has(id)) {
        scene.remove(mesh);
        entityMeshes.delete(id);
      }
    }
  }

  function spawnBeam(from, to, colorHex, duration = 0.55) {
    if (use2dFallback) {
      beamMeshes.push({ from: { ...from }, to: { ...to }, colorHex, life: duration, maxLife: duration });
      return;
    }
    const start = new THREE.Vector3(from.x, from.y, from.z);
    const end = new THREE.Vector3(to.x, to.y, to.z);
    const dir = new THREE.Vector3().subVectors(end, start);
    const len = dir.length();
    if (len < 0.1) return;
    const geo = new THREE.CylinderGeometry(0.18, 0.18, len, 6);
    geo.translate(0, len / 2, 0);
    geo.rotateX(Math.PI / 2);
    const mat = new THREE.MeshBasicMaterial({
      color: colorHex,
      transparent: true,
      opacity: 0.9,
      blending: THREE.AdditiveBlending,
    });
    const mesh = new THREE.Mesh(geo, mat);
    mesh.position.copy(start);
    mesh.lookAt(end);
    scene.add(mesh);
    beamMeshes.push({ mesh, life: duration, maxLife: duration });
  }

  function spawnExplosion(pos, colorHex = 0xf38020, count = 28) {
    if (use2dFallback) {
      particleBursts.push({ pos: { ...pos }, colorHex, life: 0.75, maxLife: 0.75 });
      return;
    }
    const geo = new THREE.BufferGeometry();
    const positions = new Float32Array(count * 3);
    const vels = [];
    for (let i = 0; i < count; i++) {
      positions[i * 3] = pos.x;
      positions[i * 3 + 1] = pos.y;
      positions[i * 3 + 2] = pos.z;
      vels.push(new THREE.Vector3((Math.random() - 0.5) * 18, (Math.random() - 0.5) * 18, (Math.random() - 0.5) * 18));
    }
    geo.setAttribute('position', new THREE.BufferAttribute(positions, 3));
    const mat = new THREE.PointsMaterial({
      color: colorHex,
      size: 1.8,
      transparent: true,
      opacity: 1,
      blending: THREE.AdditiveBlending,
    });
    const pts = new THREE.Points(geo, mat);
    scene.add(pts);
    particleBursts.push({ pts, vels, life: 0.95, maxLife: 0.95 });
  }

  function projectToScreen(pos) {
    if (!camera) return null;
    const v = new THREE.Vector3(pos.x, pos.y, pos.z).project(camera);
    if (v.z > 1) return null;
    const dom = use2dFallback ? canvas2d : renderer?.domElement;
    if (!dom) return null;
    const w = dom.clientWidth || dom.width;
    const h = dom.clientHeight || dom.height;
    return {
      x: (v.x * 0.5 + 0.5) * w,
      y: (-v.y * 0.5 + 0.5) * h,
    };
  }

  function render2dFallback(state, dt) {
    if (!ctx2d || !canvas2d) return;
    const w = canvas2d.width, h = canvas2d.height;
    const p = state.player;

    camState.yaw += (camState.targetYaw - camState.yaw) * Math.min(1, dt * 10);
    camState.pitch += (camState.targetPitch - camState.pitch) * Math.min(1, dt * 10);
    camState.distance += (camState.targetDistance - camState.distance) * Math.min(1, dt * 10);

    const cx = p.x + Math.cos(camState.pitch) * Math.sin(camState.yaw) * camState.distance;
    const cy = p.y + Math.sin(camState.pitch) * camState.distance;
    const cz = p.z + Math.cos(camState.pitch) * Math.cos(camState.yaw) * camState.distance;
    camera.position.set(cx, cy, cz);
    camera.lookAt(p.x, p.y, p.z);
    camera.updateMatrixWorld();

    // Deep space background
    const grad = ctx2d.createRadialGradient(w * 0.35, h * 0.25, 40, w * 0.5, h * 0.5, Math.max(w, h));
    grad.addColorStop(0, '#0f1c38');
    grad.addColorStop(0.55, '#070c19');
    grad.addColorStop(1, '#04060d');
    ctx2d.fillStyle = grad;
    ctx2d.fillRect(0, 0, w, h);

    // Stars
    for (const s of fallbackStars) {
      ctx2d.fillStyle = `rgba(220,235,255,${s.a})`;
      ctx2d.fillRect(s.x * w, s.y * h, s.s, s.s);
    }

    // Ringed planet backdrop
    ctx2d.save();
    const px = w * 0.36, py = h * 0.22;
    const pGrad = ctx2d.createRadialGradient(px - 28, py - 24, 12, px, py, 78);
    pGrad.addColorStop(0, '#d9b580');
    pGrad.addColorStop(0.5, '#5a73a6');
    pGrad.addColorStop(1, '#1e2942');
    ctx2d.beginPath();
    ctx2d.arc(px, py, 74, 0, Math.PI * 2);
    ctx2d.fillStyle = pGrad;
    ctx2d.fill();
    ctx2d.strokeStyle = 'rgba(205,218,238,0.45)';
    ctx2d.lineWidth = 10;
    ctx2d.beginPath();
    ctx2d.ellipse(px, py, 138, 28, -0.18, 0, Math.PI * 2);
    ctx2d.stroke();
    ctx2d.restore();

    // Entities sorted back-to-front
    const drawList = state.entities.map((e) => ({
      e,
      pt: projectToScreen(e),
      dist: Math.hypot(e.x - cx, e.y - cy, e.z - cz),
    })).filter((o) => o.pt).sort((a, b) => b.dist - a.dist);

    for (const { e, pt, dist } of drawList) {
      const r = Math.max(5, Math.min(48, ((e.radius || 4) * 320) / Math.max(10, dist)));
      ctx2d.save();
      if (e.type === 'station') {
        ctx2d.strokeStyle = '#38bdf8';
        ctx2d.lineWidth = 3;
        ctx2d.beginPath();
        ctx2d.ellipse(pt.x, pt.y, r * 1.4, r * 0.55, 0, 0, Math.PI * 2);
        ctx2d.stroke();
        ctx2d.fillStyle = '#334155';
        ctx2d.fillRect(pt.x - r * 0.35, pt.y - r, r * 0.7, r * 2);
      } else if (e.type === 'pirate') {
        ctx2d.fillStyle = '#ef4444';
        ctx2d.beginPath();
        ctx2d.moveTo(pt.x, pt.y - r);
        ctx2d.lineTo(pt.x + r * 0.85, pt.y + r * 0.7);
        ctx2d.lineTo(pt.x - r * 0.85, pt.y + r * 0.7);
        ctx2d.closePath();
        ctx2d.fill();
      } else if (e.type === 'asteroid') {
        ctx2d.fillStyle = e.oreId === 'ice_glacier' ? '#4de0ff' : e.oreId === 'scoriam' ? '#8c5a38' : '#9a7b4f';
        ctx2d.beginPath();
        ctx2d.arc(pt.x, pt.y, r, 0, Math.PI * 2);
        ctx2d.fill();
        ctx2d.strokeStyle = 'rgba(255,220,150,0.45)';
        ctx2d.lineWidth = 1.5;
        ctx2d.stroke();
      } else {
        ctx2d.fillStyle = e.type === 'npc_miner' ? '#22c55e' : '#94a3b8';
        ctx2d.beginPath();
        ctx2d.arc(pt.x, pt.y, Math.max(5, r * 0.65), 0, Math.PI * 2);
        ctx2d.fill();
      }
      ctx2d.restore();
    }

    // Player ship
    if (!state.docked) {
      const pp = projectToScreen(p);
      if (pp) {
        ctx2d.save();
        ctx2d.strokeStyle = 'rgba(56,189,248,0.25)';
        ctx2d.lineWidth = 1.5;
        ctx2d.beginPath();
        ctx2d.ellipse(pp.x, pp.y, 110, 42, 0, 0, Math.PI * 2);
        ctx2d.stroke();

        ctx2d.fillStyle = '#38bdf8';
        ctx2d.beginPath();
        ctx2d.moveTo(pp.x, pp.y - 12);
        ctx2d.lineTo(pp.x + 11, pp.y + 9);
        ctx2d.lineTo(pp.x, pp.y + 5);
        ctx2d.lineTo(pp.x - 11, pp.y + 9);
        ctx2d.closePath();
        ctx2d.fill();
        ctx2d.restore();
      }
    }

    // Beams
    for (let i = beamMeshes.length - 1; i >= 0; i--) {
      const b = beamMeshes[i];
      b.life -= dt;
      if (b.life <= 0) { beamMeshes.splice(i, 1); continue; }
      const p1 = projectToScreen(b.from), p2 = projectToScreen(b.to);
      if (p1 && p2) {
        ctx2d.save();
        ctx2d.strokeStyle = '#' + b.colorHex.toString(16).padStart(6, '0');
        ctx2d.globalAlpha = b.life / b.maxLife;
        ctx2d.lineWidth = 3;
        ctx2d.beginPath();
        ctx2d.moveTo(p1.x, p1.y);
        ctx2d.lineTo(p2.x, p2.y);
        ctx2d.stroke();
        ctx2d.restore();
      }
    }

    // Explosions
    for (let i = particleBursts.length - 1; i >= 0; i--) {
      const pb = particleBursts[i];
      pb.life -= dt;
      if (pb.life <= 0) { particleBursts.splice(i, 1); continue; }
      const pt = projectToScreen(pb.pos);
      if (pt) {
        const t = 1 - pb.life / pb.maxLife;
        ctx2d.save();
        ctx2d.strokeStyle = '#f38020';
        ctx2d.globalAlpha = pb.life / pb.maxLife;
        ctx2d.lineWidth = 3;
        ctx2d.beginPath();
        ctx2d.arc(pt.x, pt.y, 10 + t * 42, 0, Math.PI * 2);
        ctx2d.stroke();
        ctx2d.restore();
      }
    }
  }

  function render(state, dt) {
    if (use2dFallback) {
      render2dFallback(state, dt);
      return;
    }
    if (!renderer || !scene || !camera) return;

    // Smooth camera orbit
    camState.yaw += (camState.targetYaw - camState.yaw) * Math.min(1, dt * 10);
    camState.pitch += (camState.targetPitch - camState.pitch) * Math.min(1, dt * 10);
    camState.distance += (camState.targetDistance - camState.distance) * Math.min(1, dt * 10);

    const p = state.player;
    if (playerGroup) {
      playerGroup.visible = !state.docked;
      playerGroup.position.set(p.x, p.y, p.z);
      playerGroup.rotation.y = p.yaw;
      if (playerShieldMesh) {
        if (playerShieldFlash > 0) {
          playerShieldFlash = Math.max(0, playerShieldFlash - dt * 1.4);
          playerShieldMesh.material.opacity = playerShieldFlash;
        } else {
          playerShieldMesh.material.opacity = 0;
        }
      }
    }

    if (tacticalRing) {
      tacticalRing.visible = !state.docked && !state.warping;
      tacticalRing.position.set(p.x, p.y - 0.5, p.z);
    }

    // Update drones
    const desiredDrones = (!state.docked && state.dronesDeployed) ? state.ship.drones : 0;
    while (droneMeshes.length < desiredDrones) {
      const dm = new THREE.Mesh(
        new THREE.OctahedronGeometry(0.55, 0),
        new THREE.MeshBasicMaterial({ color: 0x38bdf8 })
      );
      scene.add(dm);
      droneMeshes.push(dm);
    }
    while (droneMeshes.length > desiredDrones) {
      scene.remove(droneMeshes.pop());
    }
    const now = performance.now() * 0.001;
    droneMeshes.forEach((dm, idx) => {
      const ang = now * 1.6 + idx * (Math.PI * 2 / Math.max(1, droneMeshes.length));
      dm.position.set(p.x + Math.cos(ang) * 7.5, p.y + Math.sin(ang * 1.3) * 1.8, p.z + Math.sin(ang) * 7.5);
    });

    // Camera position around player
    const cx = p.x + Math.cos(camState.pitch) * Math.sin(camState.yaw) * camState.distance;
    const cy = p.y + Math.sin(camState.pitch) * camState.distance;
    const cz = p.z + Math.cos(camState.pitch) * Math.cos(camState.yaw) * camState.distance;
    camera.position.set(cx, cy, cz);
    camera.lookAt(p.x, p.y, p.z);

    // Keep skybox & planet relative to player
    if (starField) starField.position.set(p.x, p.y, p.z);
    if (planetGroup) {
      planetGroup.position.set(p.x - 220, p.y + 210, p.z - 680);
      planetGroup.rotation.y += dt * 0.008;
    }

    // Warp tunnel effect
    warpAlpha += ((state.warping ? 0.78 : 0) - warpAlpha) * Math.min(1, dt * 6);
    if (warpLines) {
      warpLines.material.opacity = warpAlpha;
      warpLines.position.set(p.x, p.y, p.z);
      warpLines.rotation.y = p.yaw;
    }

    // Sync world entities
    syncEntities(state.entities);

    // Update beams
    for (let i = beamMeshes.length - 1; i >= 0; i--) {
      const b = beamMeshes[i];
      b.life -= dt;
      if (b.life <= 0) {
        scene.remove(b.mesh);
        b.mesh.geometry.dispose();
        b.mesh.material.dispose();
        beamMeshes.splice(i, 1);
      } else {
        b.mesh.material.opacity = (b.life / b.maxLife) * 0.9;
      }
    }

    // Update particles
    for (let i = particleBursts.length - 1; i >= 0; i--) {
      const pb = particleBursts[i];
      pb.life -= dt;
      if (pb.life <= 0) {
        scene.remove(pb.pts);
        pb.pts.geometry.dispose();
        pb.pts.material.dispose();
        particleBursts.splice(i, 1);
      } else {
        const pos = pb.pts.geometry.attributes.position;
        for (let j = 0; j < pb.vels.length; j++) {
          pos.setXYZ(
            j,
            pos.getX(j) + pb.vels[j].x * dt,
            pos.getY(j) + pb.vels[j].y * dt,
            pos.getZ(j) + pb.vels[j].z * dt
          );
        }
        pos.needsUpdate = true;
        pb.pts.material.opacity = pb.life / pb.maxLife;
      }
    }

    renderer.render(scene, camera);
  }

  return {
    init,
    resize,
    resetCamera,
    setPlayerShip,
    flashPlayerShield,
    spawnBeam,
    spawnExplosion,
    projectToScreen,
    render,
  };
})();
