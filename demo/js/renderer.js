// Voidforge Browser Demo — 3D WebGL Space Renderer (Three.js + Native .vfmesh Loader)
// Loads the ACTUAL Blender .vfmesh 3D models from Voidforge (ships, citadel, stargate, asteroids)
// with Helios Prime nebula skybox, ringed gas giant, volumetric beams, and tactical ring.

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
    yaw: 0.55,
    pitch: 0.34,
    distance: 34,
    targetYaw: 0.55,
    targetPitch: 0.34,
    targetDistance: 34,
    dragging: false,
    dragMoved: false,
    lastX: 0,
    lastY: 0,
  };

  let playerGroup = null;
  let playerStyle = 'drifter';
  let playerShieldMesh = null;
  let playerShieldFlash = 0;
  let tacticalRing = null;
  let skyboxMesh = null;
  let planetGroup = null;
  let sunGroup = null;
  let starField = null;
  let warpLines = null;
  let warpAlpha = 0;

  const entityMeshes = new Map(); // entityId -> THREE.Group
  const beamMeshes = [];
  const particleBursts = [];
  const droneMeshes = [];
  const vfMeshCache = new Map(); // name -> Promise<THREE.BufferGeometry|null>
  const asteroidTexCache = {};

  const raycaster = new THREE.Raycaster();
  const mouseNdc = new THREE.Vector2();

  // --- Native Voidforge .vfmesh Binary Loader (VFM1 + uint32 count + float32[N*9]) ---
  function loadVfMesh(name) {
    if (vfMeshCache.has(name)) return vfMeshCache.get(name);
    const p = (async () => {
      try {
        const res = await fetch(`assets/models/${name}.vfmesh`);
        if (!res.ok) return null;
        const buf = await res.arrayBuffer();
        if (buf.byteLength < 8) return null;
        const u8 = new Uint8Array(buf, 0, 4);
        if (u8[0] !== 86 || u8[1] !== 70 || u8[2] !== 77 || u8[3] !== 49) return null; // 'VFM1'
        const dv = new DataView(buf);
        const vertCount = dv.getUint32(4, true);
        if (buf.byteLength < 8 + vertCount * 9 * 4) return null;

        const floats = new Float32Array(buf, 8, vertCount * 9);
        const positions = new Float32Array(vertCount * 3);
        const normals = new Float32Array(vertCount * 3);
        const uvs = new Float32Array(vertCount * 2);
        const colors = new Float32Array(vertCount * 3);

        for (let i = 0; i < vertCount; i++) {
          const b = i * 9;
          positions[i * 3]     = floats[b];
          positions[i * 3 + 1] = floats[b + 1];
          positions[i * 3 + 2] = floats[b + 2];
          normals[i * 3]       = floats[b + 3];
          normals[i * 3 + 1]   = floats[b + 4];
          normals[i * 3 + 2]   = floats[b + 5];
          uvs[i * 2]           = floats[b + 6];
          uvs[i * 2 + 1]       = floats[b + 7];

          const matId = Math.round(floats[b + 8]);
          // Map Voidforge matId palette (hull, armor trim, glowing engine/windows, accent)
          if (matId === 2 || matId === 5) {
            colors[i * 3] = 0.25; colors[i * 3 + 1] = 0.85; colors[i * 3 + 2] = 1.0; // cyan glow
          } else if (matId === 3 || matId === 6) {
            colors[i * 3] = 1.0; colors[i * 3 + 1] = 0.58; colors[i * 3 + 2] = 0.16; // orange accent
          } else if (matId === 1) {
            colors[i * 3] = 0.22; colors[i * 3 + 1] = 0.26; colors[i * 3 + 2] = 0.34; // dark trim
          } else {
            colors[i * 3] = 0.72; colors[i * 3 + 1] = 0.78; colors[i * 3 + 2] = 0.86; // primary hull
          }
        }

        const geo = new THREE.BufferGeometry();
        geo.setAttribute('position', new THREE.BufferAttribute(positions, 3));
        geo.setAttribute('normal', new THREE.BufferAttribute(normals, 3));
        geo.setAttribute('uv', new THREE.BufferAttribute(uvs, 2));
        geo.setAttribute('color', new THREE.BufferAttribute(colors, 3));
        geo.computeBoundingSphere();
        return geo;
      } catch (_) {
        return null;
      }
    })();
    vfMeshCache.set(name, p);
    return p;
  }

  function makeSkyboxTexture() {
    const c = document.createElement('canvas');
    c.width = 2048;
    c.height = 1024;
    const g = c.getContext('2d');
    const bg = g.createLinearGradient(0, 0, 0, 1024);
    bg.addColorStop(0, '#02040a');
    bg.addColorStop(0.35, '#071126');
    bg.addColorStop(0.5, '#12264d');
    bg.addColorStop(0.65, '#09152e');
    bg.addColorStop(1, '#02040a');
    g.fillStyle = bg;
    g.fillRect(0, 0, 2048, 1024);

    // Rich Milky Way diagonal dust band & Helios Prime nebula clouds
    for (let i = 0; i < 85; i++) {
      const t = i / 85;
      const x = t * 2048 + (Math.random() - 0.5) * 260;
      const y = 320 + Math.sin(t * Math.PI * 2) * 160 + (Math.random() - 0.5) * 240;
      const r = 80 + Math.random() * 220;
      const rad = g.createRadialGradient(x, y, 4, x, y, r);
      const pick = i % 6;
      const col = pick === 0 ? 'rgba(243, 128, 32, 0.14)'
                : pick === 1 ? 'rgba(56, 189, 248, 0.18)'
                : pick === 2 ? 'rgba(139, 92, 246, 0.13)'
                : 'rgba(37, 99, 235, 0.16)';
      rad.addColorStop(0, col);
      rad.addColorStop(1, 'rgba(0,0,0,0)');
      g.fillStyle = rad;
      g.beginPath();
      g.arc(x, y, r, 0, Math.PI * 2);
      g.fill();
    }

    // Crisp background stars baked into skybox
    for (let i = 0; i < 2400; i++) {
      const x = Math.random() * 2048;
      const y = Math.random() * 1024;
      const s = Math.random() < 0.85 ? 1.1 : 2.2;
      g.fillStyle = Math.random() < 0.2 ? 'rgba(180,220,255,0.85)' : Math.random() < 0.15 ? 'rgba(255,215,165,0.85)' : 'rgba(255,255,255,0.8)';
      g.fillRect(x, y, s, s);
    }

    const tex = new THREE.CanvasTexture(c);
    tex.mapping = THREE.EquirectangularReflectionMapping;
    return tex;
  }

  function makeSunFlareTexture() {
    const c = document.createElement('canvas');
    c.width = 512;
    c.height = 512;
    const g = c.getContext('2d');
    const cx = 256, cy = 256;

    // Outer blazing corona
    const corona = g.createRadialGradient(cx, cy, 12, cx, cy, 250);
    corona.addColorStop(0, 'rgba(255, 255, 250, 1.0)');
    corona.addColorStop(0.14, 'rgba(255, 232, 165, 0.95)');
    corona.addColorStop(0.32, 'rgba(255, 145, 40, 0.55)');
    corona.addColorStop(0.65, 'rgba(220, 75, 20, 0.14)');
    corona.addColorStop(1, 'rgba(0, 0, 0, 0)');
    g.fillStyle = corona;
    g.fillRect(0, 0, 512, 512);

    // Solar flare prominence rays
    g.save();
    g.translate(cx, cy);
    for (let i = 0; i < 18; i++) {
      const ang = (i / 18) * Math.PI * 2 + (Math.random() - 0.5) * 0.2;
      const len = 135 + Math.random() * 110;
      const w = 8 + Math.random() * 18;
      g.save();
      g.rotate(ang);
      const rg = g.createLinearGradient(0, 0, len, 0);
      rg.addColorStop(0, 'rgba(255, 240, 190, 0.75)');
      rg.addColorStop(0.45, 'rgba(255, 130, 30, 0.35)');
      rg.addColorStop(1, 'rgba(255, 80, 10, 0)');
      g.fillStyle = rg;
      g.beginPath();
      g.moveTo(0, -w * 0.5);
      g.lineTo(len, 0);
      g.lineTo(0, w * 0.5);
      g.closePath();
      g.fill();
      g.restore();
    }
    // Horizontal anamorphic lens flare streak
    const streak = g.createLinearGradient(-256, 0, 256, 0);
    streak.addColorStop(0, 'rgba(56,189,248,0)');
    streak.addColorStop(0.35, 'rgba(255,210,130,0.28)');
    streak.addColorStop(0.5, 'rgba(255,255,255,0.85)');
    streak.addColorStop(0.65, 'rgba(255,210,130,0.28)');
    streak.addColorStop(1, 'rgba(56,189,248,0)');
    g.fillStyle = streak;
    g.fillRect(-256, -6, 512, 12);
    g.restore();

    return new THREE.CanvasTexture(c);
  }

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
      const idx = Math.floor((y / 256) * (bands.length - 1));
      g.fillStyle = bands[idx];
      g.fillRect(0, y, 512, 2);
    }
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
    g.strokeStyle = veinHex;
    g.lineWidth = 2.5;
    for (let i = 0; i < 22; i++) {
      g.beginPath();
      let x = Math.random() * 256, y = Math.random() * 256;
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

  function attachVfMeshToGroup(group, modelName, targetRadius, tintHex, emissiveHex = 0x000000, mapTex = null, rotY = 0, addConformalShield = false) {
    loadVfMesh(modelName).then((geo) => {
      if (!geo) return;
      const matOpts = {
        color: tintHex,
        vertexColors: !mapTex,
        metalness: mapTex ? 0.18 : 0.62,
        roughness: mapTex ? 0.82 : 0.34,
        emissive: emissiveHex,
        emissiveIntensity: 0.25,
      };
      if (mapTex) matOpts.map = mapTex;
      const mesh = new THREE.Mesh(geo, new THREE.MeshStandardMaterial(matOpts));
      const r = geo.boundingSphere?.radius || 1;
      const s = targetRadius / r;
      mesh.scale.setScalar(s);
      if (rotY) mesh.rotation.y = rotY;
      // Remove any temporary loading placeholder
      if (group.userData.placeholder) {
        group.remove(group.userData.placeholder);
        group.userData.placeholder = null;
      }
      group.add(mesh);

      if (addConformalShield) {
        const shieldMat = new THREE.MeshBasicMaterial({
          color: 0x38bdf8,
          transparent: true,
          opacity: 0.0,
          wireframe: true,
          blending: THREE.AdditiveBlending,
          depthWrite: false,
        });
        const shieldMesh = new THREE.Mesh(geo, shieldMat);
        shieldMesh.scale.setScalar(s * 1.06);
        if (rotY) shieldMesh.rotation.y = rotY;
        group.add(shieldMesh);
        playerShieldMesh = shieldMesh;
      }
    });
  }

  function buildShipMesh(style, isPlayer = false) {
    const group = new THREE.Group();
    const map = {
      drifter:   { file: 'ship_0',  rad: 3.4, tint: 0xd8ecff, glow: 0x38bdf8 },
      sifter:    { file: 'ship_1',  rad: 4.0, tint: 0xffe4b5, glow: 0xfbbf24 },
      viper:     { file: 'ship_3',  rad: 3.8, tint: 0xffd0d0, glow: 0xf38020 },
      frostbite: { file: 'ship_13', rad: 5.2, tint: 0xcff4ff, glow: 0x4de0ff },
      pirate:    { file: 'ship_9',  rad: 3.8, tint: 0xff9e9e, glow: 0xef4444 },
      npc_miner: { file: 'ship_1',  rad: 4.2, tint: 0xf5deb3, glow: 0xf59e0b },
    };
    const cfg = map[style] || map.drifter;
    attachVfMeshToGroup(group, cfg.file, cfg.rad, cfg.tint, cfg.glow, null, Math.PI, isPlayer);
    return group;
  }

  function buildStationMesh() {
    const g = new THREE.Group();
    attachVfMeshToGroup(g, 'citadel', 22, 0xcbd5e1, 0x1e3a5f);
    const ringHolder = new THREE.Group();
    attachVfMeshToGroup(ringHolder, 'citadel_ring', 24, 0x94a3b8, 0x38bdf8);
    g.add(ringHolder);
    g.userData.spinRing = ringHolder;
    return g;
  }

  function buildGateMesh() {
    const g = new THREE.Group();
    attachVfMeshToGroup(g, 'stargate', 13, 0x94a3b8, 0x38bdf8);
    const portal = new THREE.Mesh(
      new THREE.CircleGeometry(7.2, 28),
      new THREE.MeshBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.28, side: THREE.DoubleSide })
    );
    g.add(portal);
    return g;
  }

  function buildAsteroidMesh(oreId, radius, seedIdx = 0) {
    const g = new THREE.Group();
    const modelName = `asteroid_${seedIdx % 3}`;
    if (oreId === 'ice_glacier') {
      attachVfMeshToGroup(g, modelName, radius, 0x7ce8ff, 0x0ea5e9, null);
    } else if (oreId === 'scoriam') {
      const tex = makeAsteroidTexture('scoriam', '#543c2b', '#e08b46');
      attachVfMeshToGroup(g, modelName, radius, 0xffffff, 0x1a0d05, tex);
    } else {
      const tex = makeAsteroidTexture('veldite', '#5b4b38', '#e8b964');
      attachVfMeshToGroup(g, modelName, radius, 0xffffff, 0x1a1408, tex);
    }
    return g;
  }

  function buildWreckMesh() {
    const g = new THREE.Group();
    const mat = new THREE.MeshStandardMaterial({ color: 0x475569, metalness: 0.7, roughness: 0.6 });
    const box = new THREE.Mesh(new THREE.BoxGeometry(2.2, 1.0, 3.0), mat);
    box.rotation.set(0.5, 0.3, 0.8);
    g.add(box);
    const beacon = new THREE.Mesh(new THREE.SphereGeometry(0.4, 8, 8), new THREE.MeshBasicMaterial({ color: 0x22c55e }));
    beacon.position.y = 1.2;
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
    camera = new THREE.PerspectiveCamera(58, w / h, 0.5, 4500);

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
        fallbackStars.push({ x: Math.random(), y: Math.random(), s: 0.7 + Math.random() * 1.8, a: 0.35 + Math.random() * 0.65 });
      }
      // Show clear notice if an extension like xPrivacyGuard blocked WebGL
      const notice = document.createElement('div');
      notice.style.cssText = 'position:fixed;bottom:135px;left:50%;transform:translateX(-50%);z-index:80;background:rgba(120,30,20,0.92);border:1px solid #f97316;color:#fff;padding:6px 12px;border-radius:6px;font-size:11.5px;pointer-events:auto;';
      notice.innerHTML = '<strong>WebGL Blocked by Browser/Extension</strong> (e.g. xPrivacyGuard) — Pause WebGL blocking &amp; refresh for full 3D Voidforge models!';
      document.body.appendChild(notice);

      bindInputEvents(canvas2d);
      window.addEventListener('resize', resize);
      return;
    }

    scene = new THREE.Scene();
    scene.background = new THREE.Color(0x050811);
    scene.fog = new THREE.FogExp2(0x070d1c, 0.00045);
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.2;
    container.appendChild(renderer.domElement);

    // Lighting
    scene.add(new THREE.HemisphereLight(0x7aa4e8, 0x101828, 1.0));
    const sunLight = new THREE.DirectionalLight(0xfff4df, 2.0);
    sunLight.position.set(-220, 180, -260);
    scene.add(sunLight);
    const rimLight = new THREE.DirectionalLight(0x38bdf8, 0.85);
    rimLight.position.set(160, -80, 180);
    scene.add(rimLight);

    // Helios Prime Nebula Skybox Sphere + PMREM Environment Map (gives metallic ships rich reflections!)
    const skyTex = makeSkyboxTexture();
    skyboxMesh = new THREE.Mesh(
      new THREE.SphereGeometry(2800, 36, 24),
      new THREE.MeshBasicMaterial({ map: skyTex, side: THREE.BackSide, depthWrite: false })
    );
    scene.add(skyboxMesh);
    try {
      const pmrem = new THREE.PMREMGenerator(renderer);
      scene.environment = pmrem.fromEquirectangular(skyTex).texture;
      pmrem.dispose();
    } catch (_) {}

    // Blazing Helios Sun with Animated Solar Flares & Corona Rays
    sunGroup = new THREE.Group();
    const sunCore = new THREE.Mesh(
      new THREE.SphereGeometry(48, 24, 20),
      new THREE.MeshBasicMaterial({ color: 0xfff8dc })
    );
    sunGroup.add(sunCore);
    const flareMat = new THREE.SpriteMaterial({
      map: makeSunFlareTexture(),
      color: 0xffffff,
      transparent: true,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
    });
    const flare1 = new THREE.Sprite(flareMat);
    flare1.scale.set(520, 520, 1);
    sunGroup.add(flare1);
    const flare2 = new THREE.Sprite(flareMat.clone());
    flare2.scale.set(360, 360, 1);
    sunGroup.add(flare2);
    sunGroup.userData.flares = [flare1, flare2];
    sunGroup.position.set(420, 260, -980);
    scene.add(sunGroup);

    // Starfield
    const starCount = 2400;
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
      new THREE.PointsMaterial({ size: 2.3, vertexColors: true, transparent: true, opacity: 0.92 })
    );
    scene.add(starField);

    // Ringed Gas Giant Planet (Helios Prime signature backdrop with atmospheric halo)
    planetGroup = new THREE.Group();
    const planetMesh = new THREE.Mesh(
      new THREE.SphereGeometry(155, 40, 32),
      new THREE.MeshStandardMaterial({ map: makePlanetTexture(), roughness: 0.72, metalness: 0.08 })
    );
    planetGroup.add(planetMesh);
    const atmoMesh = new THREE.Mesh(
      new THREE.SphereGeometry(164, 32, 24),
      new THREE.MeshBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.14, side: THREE.BackSide, blending: THREE.AdditiveBlending })
    );
    planetGroup.add(atmoMesh);
    const ringMesh = new THREE.Mesh(
      new THREE.RingGeometry(195, 315, 72),
      new THREE.MeshBasicMaterial({ map: makeRingTexture(), side: THREE.DoubleSide, transparent: true, opacity: 0.85 })
    );
    ringMesh.rotation.x = Math.PI / 2.3;
    ringMesh.rotation.y = 0.25;
    planetGroup.add(ringMesh);
    planetGroup.position.set(-190, 195, -620);
    scene.add(planetGroup);

    // Tactical range ring around player
    const ringPts = [];
    for (let i = 0; i <= 64; i++) {
      const a = (i / 64) * Math.PI * 2;
      ringPts.push(new THREE.Vector3(Math.cos(a) * 26, 0, Math.sin(a) * 26));
    }
    tacticalRing = new THREE.Line(
      new THREE.BufferGeometry().setFromPoints(ringPts),
      new THREE.LineBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.3 })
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
    playerStyle = style;
    if (use2dFallback || !scene) return;
    if (playerGroup) scene.remove(playerGroup);
    playerShieldMesh = null;
    playerGroup = buildShipMesh(style, true);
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
    camState.targetYaw = 0.55;
    camState.targetPitch = 0.34;
    camState.targetDistance = 34;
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
      camState.targetDistance = Math.max(12, Math.min(165, camState.targetDistance * (1 + e.deltaY * 0.001)));
    }, { passive: false });

    // Double-click in 3D space: if on an entity -> engage (lock + mine/shoot/dock), else fly to that spot!
    dom.addEventListener('dblclick', (e) => {
      if (!camera || !window.VF_ENGINE || window.VF_ENGINE.state.docked) return;
      const rect = dom.getBoundingClientRect();
      mouseNdc.x = ((e.clientX - rect.left) / rect.width) * 2 - 1;
      mouseNdc.y = -((e.clientY - rect.top) / rect.height) * 2 + 1;
      raycaster.setFromCamera(mouseNdc, camera);

      if (!use2dFallback) {
        const hits = raycaster.intersectObjects(Array.from(entityMeshes.values()), true);
        if (hits.length > 0) {
          let obj = hits[0].object;
          while (obj && !obj.userData.entityId) obj = obj.parent;
          if (obj && obj.userData.entityId) {
            window.VF_ENGINE.engageEntity(obj.userData.entityId);
            return;
          }
        }
      }

      const p = window.VF_ENGINE.state.player;
      const plane = new THREE.Plane(new THREE.Vector3(0, 1, 0), -p.y);
      const hitPt = new THREE.Vector3();
      if (raycaster.ray.intersectPlane(plane, hitPt) && hitPt.distanceTo(new THREE.Vector3(p.x, p.y, p.z)) < 600) {
        window.VF_ENGINE.flyToPoint(hitPt.x, p.y, hitPt.z);
      } else {
        const pt = raycaster.ray.origin.clone().add(raycaster.ray.direction.clone().multiplyScalar(140));
        window.VF_ENGINE.flyToPoint(pt.x, pt.y, pt.z);
      }
    });
  }

  function pickEntityAt(clientX, clientY) {
    if (!camera || !window.VF_ENGINE) return;
    if (use2dFallback && canvas2d) {
      const rect = canvas2d.getBoundingClientRect();
      const mx = clientX - rect.left, my = clientY - rect.top;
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
    const hits = raycaster.intersectObjects(Array.from(entityMeshes.values()), true);
    if (hits.length > 0) {
      let obj = hits[0].object;
      while (obj && !obj.userData.entityId) obj = obj.parent;
      if (obj && obj.userData.entityId) {
        window.VF_ENGINE.selectEntity(obj.userData.entityId);
        if (!window.VF_ENGINE.state.lockedIds.includes(obj.userData.entityId)) {
          window.VF_ENGINE.toggleLock(obj.userData.entityId);
        }
      }
    }
  }

  function syncEntities(entities) {
    const activeIds = new Set();
    let idx = 0;
    for (const ent of entities) {
      idx++;
      activeIds.add(ent.id);
      let mesh = entityMeshes.get(ent.id);
      if (!mesh) {
        if (ent.type === 'station') mesh = buildStationMesh();
        else if (ent.type === 'gate') mesh = buildGateMesh();
        else if (ent.type === 'asteroid') mesh = buildAsteroidMesh(ent.oreId, ent.radius || 4.8, idx);
        else if (ent.type === 'pirate') mesh = buildShipMesh('pirate');
        else if (ent.type === 'npc_miner') mesh = buildShipMesh('npc_miner');
        else if (ent.type === 'wreck') mesh = buildWreckMesh();
        else mesh = buildAsteroidMesh('veldite', 3.5, idx);
        mesh.userData.entityId = ent.id;
        scene.add(mesh);
        entityMeshes.set(ent.id, mesh);
      }
      mesh.position.set(ent.x, ent.y, ent.z);
      if (ent.yaw !== undefined) mesh.rotation.y = ent.yaw;
      if (ent.type === 'asteroid') {
        mesh.rotation.x += 0.0012;
        mesh.rotation.y += 0.0018;
      } else if (ent.type === 'station' && mesh.userData.spinRing) {
        mesh.userData.spinRing.rotation.y += 0.004;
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
    const len = start.distanceTo(end);
    if (len < 0.1) return;
    const geo = new THREE.CylinderGeometry(0.18, 0.18, len, 6);
    geo.translate(0, len / 2, 0);
    geo.rotateX(Math.PI / 2);
    const mesh = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({
      color: colorHex, transparent: true, opacity: 0.9, blending: THREE.AdditiveBlending,
    }));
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
    const pts = new THREE.Points(geo, new THREE.PointsMaterial({
      color: colorHex, size: 1.8, transparent: true, opacity: 1, blending: THREE.AdditiveBlending,
    }));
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
    return { x: (v.x * 0.5 + 0.5) * w, y: (-v.y * 0.5 + 0.5) * h };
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

    const grad = ctx2d.createRadialGradient(w * 0.35, h * 0.25, 40, w * 0.5, h * 0.5, Math.max(w, h));
    grad.addColorStop(0, '#0f1c38');
    grad.addColorStop(0.55, '#070c19');
    grad.addColorStop(1, '#04060d');
    ctx2d.fillStyle = grad;
    ctx2d.fillRect(0, 0, w, h);

    for (const s of fallbackStars) {
      ctx2d.fillStyle = `rgba(220,235,255,${s.a})`;
      ctx2d.fillRect(s.x * w, s.y * h, s.s, s.s);
    }
    const drawList = state.entities.map((e) => ({
      e, pt: projectToScreen(e), dist: Math.hypot(e.x - cx, e.y - cy, e.z - cz),
    })).filter((o) => o.pt).sort((a, b) => b.dist - a.dist);

    for (const { e, pt, dist } of drawList) {
      const r = Math.max(5, Math.min(48, ((e.radius || 4) * 320) / Math.max(10, dist)));
      ctx2d.fillStyle = e.type === 'pirate' ? '#ef4444' : e.type === 'station' ? '#38bdf8' : e.oreId === 'ice_glacier' ? '#4de0ff' : '#9a7b4f';
      ctx2d.beginPath();
      ctx2d.arc(pt.x, pt.y, r, 0, Math.PI * 2);
      ctx2d.fill();
    }
  }

  function render(state, dt) {
    if (use2dFallback) { render2dFallback(state, dt); return; }
    if (!renderer || !scene || !camera) return;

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

    const desiredDrones = (!state.docked && state.dronesDeployed) ? state.ship.drones : 0;
    while (droneMeshes.length < desiredDrones) {
      const dm = new THREE.Mesh(new THREE.OctahedronGeometry(0.55, 0), new THREE.MeshBasicMaterial({ color: 0x38bdf8 }));
      scene.add(dm);
      droneMeshes.push(dm);
    }
    while (droneMeshes.length > desiredDrones) scene.remove(droneMeshes.pop());
    const now = performance.now() * 0.001;
    droneMeshes.forEach((dm, idx) => {
      const ang = now * 1.6 + idx * (Math.PI * 2 / Math.max(1, droneMeshes.length));
      dm.position.set(p.x + Math.cos(ang) * 7.5, p.y + Math.sin(ang * 1.3) * 1.8, p.z + Math.sin(ang) * 7.5);
    });

    const cx = p.x + Math.cos(camState.pitch) * Math.sin(camState.yaw) * camState.distance;
    const cy = p.y + Math.sin(camState.pitch) * camState.distance;
    const cz = p.z + Math.cos(camState.pitch) * Math.cos(camState.yaw) * camState.distance;
    camera.position.set(cx, cy, cz);
    camera.lookAt(p.x, p.y, p.z);

    if (skyboxMesh) skyboxMesh.position.set(p.x, p.y, p.z);
    if (starField) starField.position.set(p.x, p.y, p.z);
    if (planetGroup) {
      planetGroup.position.set(p.x - 190, p.y + 195, p.z - 620);
      planetGroup.rotation.y += dt * 0.008;
    }
    if (sunGroup) {
      sunGroup.position.set(p.x + 420, p.y + 260, p.z - 980);
      const fl = sunGroup.userData.flares;
      if (fl) {
        fl[0].material.rotation += dt * 0.08;
        fl[1].material.rotation -= dt * 0.14;
        const pulse = 1 + Math.sin(now * 2.4) * 0.06;
        fl[0].scale.set(520 * pulse, 520 * pulse, 1);
      }
    }

    warpAlpha += ((state.warping ? 0.78 : 0) - warpAlpha) * Math.min(1, dt * 6);
    if (warpLines) {
      warpLines.material.opacity = warpAlpha;
      warpLines.position.set(p.x, p.y, p.z);
      warpLines.rotation.y = p.yaw;
    }

    syncEntities(state.entities);

    for (let i = beamMeshes.length - 1; i >= 0; i--) {
      const b = beamMeshes[i];
      b.life -= dt;
      if (b.life <= 0) {
        scene.remove(b.mesh); b.mesh.geometry.dispose(); b.mesh.material.dispose();
        beamMeshes.splice(i, 1);
      } else {
        b.mesh.material.opacity = (b.life / b.maxLife) * 0.9;
      }
    }

    for (let i = particleBursts.length - 1; i >= 0; i--) {
      const pb = particleBursts[i];
      pb.life -= dt;
      if (pb.life <= 0) {
        scene.remove(pb.pts); pb.pts.geometry.dispose(); pb.pts.material.dispose();
        particleBursts.splice(i, 1);
      } else {
        const pos = pb.pts.geometry.attributes.position;
        for (let j = 0; j < pb.vels.length; j++) {
          pos.setXYZ(j, pos.getX(j) + pb.vels[j].x * dt, pos.getY(j) + pb.vels[j].y * dt, pos.getZ(j) + pb.vels[j].z * dt);
        }
        pos.needsUpdate = true;
        pb.pts.material.opacity = pb.life / pb.maxLife;
      }
    }

    renderer.render(scene, camera);
  }

  return { init, resize, resetCamera, setPlayerShip, flashPlayerShield, spawnBeam, spawnExplosion, projectToScreen, render };
})();
