using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using Voidforge.Model;

namespace Voidforge.Render;

public sealed record ProjectedEntity(string EntityId, float ScreenX, float ScreenY, bool Visible, float DistanceKm, float ScreenRadius = 0f);

public readonly record struct ProjectedFloatingText(string Text, float ScreenX, float ScreenY, float R, float G, float B, float Progress, bool IsCrit, bool IsPlayerHit);

public sealed class SpaceRenderer : IDisposable
{
    private readonly struct GpuMesh
    {
        public readonly int Vao;
        public readonly int Vbo;
        public readonly int VertexCount;
        public GpuMesh(int vao, int vbo, int count) { Vao = vao; Vbo = vbo; VertexCount = count; }
    }

    // Shaders
    private int _skyboxProg, _pbrProg, _shadowProg, _planetProg, _ringProg, _fxProg, _dustProg, _particleProg;
    private int _bloomExtractProg, _blurProg, _compositeProg;

    // Directional Sun Shadow Map (2048x2048 depth-only FBO with 3x3 PCF)
    private const int ShadowMapSize = 2048;
    private int _shadowFbo, _shadowDepthTex;
    private Matrix4 _lightViewProj = Matrix4.Identity;
    private bool _shadowMapActive;

    // Procedural 1K PBR Texture Maps + 3D Particle System & Dynamic Point Lights
    private readonly ProceduralTextureSet _textures = new();
    private readonly ParticleSystem _particles = new();

    // Meshes
    private readonly GpuMesh[] _shipMeshes = new GpuMesh[14];
    private readonly GpuMesh[] _asteroidMeshes = new GpuMesh[8];
    private GpuMesh _citadelMesh, _citadelRingMesh, _dockyardHangarMesh, _stargateMesh, _portalMesh, _finalBossMesh;
    private GpuMesh _sphereMesh, _ringDiskMesh, _sovMesh, _anomRockMesh, _anomCombatMesh, _anomRelicMesh, _stashMesh, _wreckMesh, _sentryMesh, _droneMesh, _thrusterMesh;
    private int _emptyVao, _dustVao, _dustVbo, _dustCount;
    private int _beamVao, _beamVbo;
    private int _ringLoopVao, _ringLoopVbo;
    private const int RingLoopSegments = 72;
    private readonly float[] _beamScratch = new float[12 * 9];

    // HDR MSAA + Bloom FBOs
    private int _msaaFbo, _msaaColorRbo, _msaaDepthRbo;
    private int _hdrFbo, _hdrColorTex, _hdrDepthTex;
    private readonly int[] _bloomFbo = new int[2];
    private readonly int[] _bloomTex = new int[2];
    private int _fbWidth, _fbHeight, _renderWidth, _renderHeight, _msaaSamples = 4;
    private float _renderScale = 1f;

    // Smooth Damped Orbit Camera
    public float CamYaw { get; set; } = 0.52f;
    public float CamPitch { get; set; } = 0.30f;
    public float CamDistance { get; set; } = 34.0f;
    private float _targetYaw = 0.52f, _targetPitch = 0.30f, _targetDist = 34.0f;

    private Matrix4 _view = Matrix4.Identity;
    private Matrix4 _proj = Matrix4.Identity;
    private Matrix4 _viewProj = Matrix4.Identity;
    private readonly List<Vector3> _dronePositions = new();
    private readonly List<Vector3> _wingmanDronePositions = new();
    private int _playerDroneBandwidth;
    private Vector3 _camPos;
    private Vector3 _warpDustOffset;
    private float _time;
    private readonly Vector4[] _shadowSpheres = new Vector4[32];
    private int _shadowSphereCount;

    public List<ProjectedEntity> ProjectedEntities { get; } = new();
    public List<ProjectedFloatingText> ProjectedFloatingTexts { get; } = new();

    public void Initialize(int width, int height, int msaaSamples = 4, float renderScale = 1f)
    {
        _msaaSamples = Math.Clamp(msaaSamples, 1, 8);
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.ProgramPointSize);
        GL.Enable(EnableCap.Multisample);

        _skyboxProg = CreateProgram(Shaders.FullscreenVert, Shaders.SkyboxFrag);
        _pbrProg = CreateProgram(Shaders.PbrVert, Shaders.PbrFrag);
        _shadowProg = CreateProgram(Shaders.ShadowVert, Shaders.ShadowFrag);
        _planetProg = CreateProgram(Shaders.PbrVert, Shaders.PlanetFrag);
        _ringProg = CreateProgram(Shaders.PbrVert, Shaders.RingFrag);
        _fxProg = CreateProgram(Shaders.PbrVert, Shaders.FxFrag);
        _dustProg = CreateProgram(Shaders.DustVert, Shaders.DustFrag);
        _particleProg = CreateProgram(Shaders.ParticleVert, Shaders.ParticleFrag);
        _bloomExtractProg = CreateProgram(Shaders.FullscreenVert, Shaders.BloomExtractFrag);
        _blurProg = CreateProgram(Shaders.FullscreenVert, Shaders.BlurFrag);
        _compositeProg = CreateProgram(Shaders.FullscreenVert, Shaders.CompositeFrag);

        _textures.GenerateAll();
        _particles.Initialize();

        _emptyVao = GL.GenVertexArray();

        for (int i = 0; i < _shipMeshes.Length; i++)
            _shipMeshes[i] = UploadMesh(VfMeshLoader.LoadOrFallback($"ship_{i}", () => MeshFactory.CreateShipMesh(i)));
        for (int i = 0; i < _asteroidMeshes.Length; i++)
            _asteroidMeshes[i] = UploadMesh(VfMeshLoader.LoadOrFallback($"asteroid_{i}", () => MeshFactory.CreateAsteroidVariant(i)));

        _citadelMesh = UploadMesh(VfMeshLoader.LoadOrFallback("citadel", MeshFactory.CreateCitadelMesh));
        _finalBossMesh = UploadMesh(VfMeshLoader.LoadOrFallback("final_boss", MeshFactory.CreateCitadelMesh));
        _citadelRingMesh = UploadMesh(VfMeshLoader.LoadOrFallback("citadel_ring", MeshFactory.CreateCitadelOuterRingMesh));
        _dockyardHangarMesh = UploadMesh(VfMeshLoader.LoadOrFallback("dockyard_hangar", MeshFactory.CreateCitadelMesh));
        _stargateMesh = UploadMesh(VfMeshLoader.LoadOrFallback("stargate", MeshFactory.CreateStargateMesh));
        _portalMesh = UploadMesh(MeshFactory.CreatePortalDiscMesh());
        _sphereMesh = UploadMesh(MeshFactory.CreateSmoothSphereMesh(48, 72));
        _ringDiskMesh = UploadMesh(MeshFactory.CreateRingDiskMesh());
        _sovMesh = UploadMesh(MeshFactory.CreateSimpleStructureMesh("sov"));
        _anomRockMesh = UploadMesh(VfMeshLoader.LoadOrFallback("anom_rock", () => MeshFactory.CreateAsteroidVariant(0)));
        _anomCombatMesh = UploadMesh(VfMeshLoader.LoadOrFallback("anom_combat", () => MeshFactory.CreateSimpleStructureMesh("sov")));
        _anomRelicMesh = UploadMesh(VfMeshLoader.LoadOrFallback("anom_relic", () => MeshFactory.CreateSimpleStructureMesh("sov")));
        _stashMesh = UploadMesh(MeshFactory.CreateSimpleStructureMesh("stash"));
        _wreckMesh = UploadMesh(MeshFactory.CreateSimpleStructureMesh("wreck"));
        _sentryMesh = UploadMesh(MeshFactory.CreateSimpleStructureMesh("sentry"));
        _droneMesh = UploadMesh(MeshFactory.CreateSimpleStructureMesh("drone"));
        _thrusterMesh = UploadMesh(MeshFactory.CreateSimpleStructureMesh("thruster"));

        // Space dust VAO
        var dust = MeshFactory.CreateSpaceDustPoints(1600);
        _dustCount = dust.Length / 4;
        _dustVao = GL.GenVertexArray();
        _dustVbo = GL.GenBuffer();
        GL.BindVertexArray(_dustVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _dustVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, dust.Length * sizeof(float), dust, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, 4 * sizeof(float), 0);

        // Dynamic Beam Quad VAO (2 crossed ribbons = 12 vertices, 9 floats each)
        _beamVao = GL.GenVertexArray();
        _beamVbo = GL.GenBuffer();
        GL.BindVertexArray(_beamVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _beamVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, 12 * 9 * sizeof(float), IntPtr.Zero, BufferUsageHint.DynamicDraw);
        SetupPbrVertexLayout();

        // Tactical Ecliptic / Perimeter Ring Loop VAO
        var ringVerts = new float[RingLoopSegments * 9];
        for (int i = 0; i < RingLoopSegments; i++)
        {
            float a = (i / (float)RingLoopSegments) * MathF.PI * 2f;
            int o = i * 9;
            ringVerts[o] = MathF.Cos(a);
            ringVerts[o + 1] = 0f;
            ringVerts[o + 2] = MathF.Sin(a);
            ringVerts[o + 4] = 1f;
            ringVerts[o + 8] = 4f;
        }
        _ringLoopVao = GL.GenVertexArray();
        _ringLoopVbo = GL.GenBuffer();
        GL.BindVertexArray(_ringLoopVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _ringLoopVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, ringVerts.Length * sizeof(float), ringVerts, BufferUsageHint.StaticDraw);
        SetupPbrVertexLayout();
        GL.BindVertexArray(0);

        // Directional Shadow Map FBO (2048x2048 depth texture)
        _shadowFbo = GL.GenFramebuffer();
        _shadowDepthTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _shadowDepthTex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.DepthComponent24, ShadowMapSize, ShadowMapSize, 0, PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
        float[] borderColor = { 1f, 1f, 1f, 1f };
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureBorderColor, borderColor);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFbo);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, _shadowDepthTex, 0);
        GL.DrawBuffer(DrawBufferMode.None);
        GL.ReadBuffer(ReadBufferMode.None);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

        Resize(width, height, renderScale);
    }

    public void SetRenderScale(float scale) => Resize(_fbWidth, _fbHeight, scale);

    public void Resize(int width, int height) => Resize(width, height, _renderScale);

    public void Resize(int width, int height, float renderScale)
    {
        width = Math.Max(64, width);
        height = Math.Max(64, height);
        renderScale = Math.Clamp(renderScale, 0.50f, 1.0f);
        int renderWidth = Math.Max(64, (int)MathF.Round(width * renderScale));
        int renderHeight = Math.Max(64, (int)MathF.Round(height * renderScale));
        if (width == _fbWidth && height == _fbHeight && renderWidth == _renderWidth && renderHeight == _renderHeight && _hdrFbo != 0) return;

        ReleaseFbos();
        _fbWidth = width;
        _fbHeight = height;
        _renderScale = renderScale;
        _renderWidth = renderWidth;
        _renderHeight = renderHeight;

        // 1. 4x MSAA HDR FBO
        _msaaFbo = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
        _msaaColorRbo = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaColorRbo);
        GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, _msaaSamples, RenderbufferStorage.Rgba16f, renderWidth, renderHeight);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _msaaColorRbo);

        _msaaDepthRbo = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaDepthRbo);
        GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, _msaaSamples, RenderbufferStorage.Depth24Stencil8, renderWidth, renderHeight);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, _msaaDepthRbo);

        // 2. Resolved HDR Texture FBO (Color + Depth for SSAO, DoF, God Rays)
        _hdrFbo = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _hdrFbo);
        _hdrColorTex = CreateHdrTex(renderWidth, renderHeight);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _hdrColorTex, 0);
        _hdrDepthTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _hdrDepthTex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Depth24Stencil8, renderWidth, renderHeight, 0, PixelFormat.DepthStencil, PixelType.UnsignedInt248, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, TextureTarget.Texture2D, _hdrDepthTex, 0);

        // 3. Half-Res Ping-Pong Bloom FBOs
        int bw = Math.Max(32, renderWidth / 2);
        int bh = Math.Max(32, renderHeight / 2);
        for (int i = 0; i < 2; i++)
        {
            _bloomFbo[i] = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _bloomFbo[i]);
            _bloomTex[i] = CreateHdrTex(bw, bh);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _bloomTex[i], 0);
        }

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    public void OrbitCamera(float deltaX, float deltaY)
    {
        _targetYaw -= deltaX * 0.0055f;
        _targetPitch = Math.Clamp(_targetPitch + deltaY * 0.0050f, -1.45f, 1.45f);
    }

    public void ZoomCamera(float scrollDelta)
    {
        _targetDist = Math.Clamp(_targetDist * MathF.Pow(0.86f, scrollDelta), 4.5f, 160.0f);
    }

    public void ResetCamera()
    {
        _targetYaw = 0.52f;
        _targetPitch = 0.30f;
        _targetDist = 34.0f;
    }

    public Vector3? ScreenToWorldOnShipPlane(float mouseX, float mouseY, GameState s)
    {
        if (_fbWidth <= 0 || _fbHeight <= 0) return null;
        float ndcX = (2f * mouseX / _fbWidth) - 1f;
        float ndcY = 1f - (2f * mouseY / _fbHeight);

        Matrix4.Invert(_viewProj, out var invVp);
        var nearClip = new Vector4(ndcX, ndcY, -1f, 1f) * invVp;
        var farClip = new Vector4(ndcX, ndcY, 1f, 1f) * invVp;
        if (MathF.Abs(nearClip.W) < 1e-6f || MathF.Abs(farClip.W) < 1e-6f) return null;

        var nearPos = nearClip.Xyz / nearClip.W;
        var farPos = farClip.Xyz / farClip.W;
        var dir = farPos - nearPos;
        if (dir.LengthSquared < 1e-6f) return null;
        dir = Vector3.Normalize(dir);

        if (MathF.Abs(dir.Y) > 1e-4f)
        {
            float t = (s.ShipY - nearPos.Y) / dir.Y;
            if (t > 0.5f && t < 400f)
                return nearPos + dir * t;
        }

        // Fallback when clicking near or above the horizon: fly 60 units in ray's XZ direction
        var flatDir = new Vector3(dir.X, 0f, dir.Z);
        if (flatDir.LengthSquared < 1e-6f) return null;
        flatDir = Vector3.Normalize(flatDir);
        return new Vector3(s.ShipX + flatDir.X * 60f, s.ShipY, s.ShipZ + flatDir.Z * 60f);
    }

    public string? PickEntityAtScreen(float mouseX, float mouseY, GameState s)
    {
        string? bestId = null;
        float bestDistSq = float.MaxValue;
        foreach (var p in ProjectedEntities)
        {
            if (!p.Visible) continue;
            float dx = p.ScreenX - mouseX;
            float dy = p.ScreenY - mouseY;
            float d2 = dx * dx + dy * dy;
            float hitRadius = MathF.Max(36f, p.ScreenRadius * 1.15f + 8f);
            if (d2 <= hitRadius * hitRadius && d2 < bestDistSq)
            {
                bestDistSq = d2;
                bestId = p.EntityId;
            }
        }
        return bestId;
    }

    public void Render(GameState s, float dt)
    {
        _time += dt;

        // Smooth camera damping (gentle showcase orbit when docked or on login screen)
        if (s.FlightMode == FlightMode.Docked || s.ShowLoginScreen)
            _targetYaw += dt * (s.ShowLoginScreen ? 0.14f : 0.09f);

        float damp = 1f - MathF.Exp(-dt * 11f);
        CamYaw += (_targetYaw - CamYaw) * damp;
        CamPitch += (_targetPitch - CamPitch) * damp;
        CamDistance += (_targetDist - CamDistance) * damp;

        var shipPos = new Vector3(s.ShipX, s.ShipY, s.ShipZ);
        bool inDockyard = s.FlightMode == FlightMode.Docked && !s.ShowLoginScreen;
        float effPitch = inDockyard ? Math.Clamp(CamPitch, -0.10f, 0.52f) : CamPitch;
        float effDist = inDockyard ? Math.Clamp(CamDistance, 6.2f, 11.5f) : CamDistance;
        float cp = MathF.Cos(effPitch);
        _camPos = shipPos + new Vector3(
            MathF.Sin(CamYaw) * cp * effDist,
            MathF.Sin(effPitch) * effDist + (inDockyard ? 0.6f : 0f),
            MathF.Cos(CamYaw) * cp * effDist);

        float warpFactor = s.FlightMode switch
        {
            FlightMode.Warping => Math.Clamp(s.WarpCurrentSpeedAu / Math.Max(1.5f, s.ActiveShip.WarpSpeedAu), 0.12f, 1.0f),
            FlightMode.Jumping => s.JumpDestinationLoaded
                ? Math.Clamp((1f - (s.JumpProgress - 0.78f) / 0.22f) * 0.85f, 0f, 0.85f)
                : (s.JumpProgress < 0.42f ? Math.Clamp((s.JumpProgress / 0.42f) * 0.35f, 0.05f, 0.35f) : 1.25f),
            FlightMode.Aligning => s.AlignProgress * 0.28f,
            _ => 0f
        };

        float fovDeg = 52f + warpFactor * 18f;
        _view = Matrix4.LookAt(_camPos, shipPos, Vector3.UnitY);
        _proj = Matrix4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(fovDeg), _fbWidth / (float)_fbHeight, 0.25f, 1400f);
        _viewProj = _view * _proj;

        var sys = s.CurrentSystem;
        var nebulaCol = s.InAlienSpace
            ? new Vector3(0.10f + 0.04f * MathF.Sin(_time * 1.4f), 0.42f, 0.30f + 0.08f * MathF.Cos(_time * 1.1f))
            : new Vector3(sys.NebulaR, sys.NebulaG, sys.NebulaB);
        var sunDir = new Vector3(MathF.Cos(sys.SunAngleRad) * 0.85f, 0.38f, MathF.Sin(sys.SunAngleRad) * 0.85f).Normalized();

        // Compute warp/jump world offset so departure assets rocket behind and destination assets rush in ahead
        bool hideEntitiesInHyperspace = false;
        var entityOffset = Vector3.Zero;
        var shipFwd = new Vector3(MathF.Sin(s.ShipYaw), 0f, MathF.Cos(s.ShipYaw));
        if (s.FlightMode is FlightMode.Warping or FlightMode.Jumping)
        {
            _warpDustOffset += shipFwd * (warpFactor * 165f * dt);
            _warpDustOffset = new Vector3(
                _warpDustOffset.X % 140f,
                _warpDustOffset.Y % 140f,
                _warpDustOffset.Z % 140f);
        }
        if (s.FlightMode == FlightMode.Warping)
        {
            if (!s.WarpDestinationLoaded)
            {
                if (s.WarpDepartureOffset > 650f)
                    hideEntitiesInHyperspace = true;
                else
                    entityOffset = -shipFwd * s.WarpDepartureOffset;
            }
            else
            {
                entityOffset = shipFwd * s.WarpArrivalOffset;
            }
        }
        else if (s.FlightMode == FlightMode.Jumping)
        {
            if (!s.JumpDestinationLoaded && s.JumpProgress >= 0.42f)
                hideEntitiesInHyperspace = true;
        }

        // Nearby solid bodies occlude direct sunlight on other rendered objects.
        _shadowSphereCount = 0;
        foreach (var body in s.Entities)
        {
            if (body.Type is not (EntityType.Asteroid or EntityType.MoonNode or EntityType.Station or EntityType.Stargate))
                continue;
            if (_shadowSphereCount >= _shadowSpheres.Length) break;
            _shadowSpheres[_shadowSphereCount++] = new Vector4(
                body.X + entityOffset.X, body.Y + entityOffset.Y, body.Z + entityOffset.Z,
                body.Radius * (body.Type == EntityType.Stargate ? 0.72f : 0.92f));
        }

        // Update 3D particles (mining sparks, engine trails, explosions) & gather up to 8 dynamic point lights
        _particles.UpdateAndGatherLights(s, dt);

        // ===== PASS 0: DIRECTIONAL SUN SHADOW MAP (2048x2048) =====
        RenderShadowPass(s, shipPos, sunDir, entityOffset, inDockyard, hideEntitiesInHyperspace);

        // ===== PASS 1: 4x MSAA HDR SCENE =====
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
        GL.Viewport(0, 0, _renderWidth, _renderHeight);
        GL.ClearColor(0.002f, 0.002f, 0.004f, 1f);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        // 1. 4K Volumetric Deep-Space Skybox
        GL.DepthMask(false);
        GL.UseProgram(_skyboxProg);
        var viewNoTrans = new Matrix4(new Matrix3(_view));
        var invVp = (viewNoTrans * _proj).Inverted();
        GL.UniformMatrix4(GL.GetUniformLocation(_skyboxProg, "uInvViewProj"), false, ref invVp);
        GL.Uniform3(GL.GetUniformLocation(_skyboxProg, "uNebulaColor"), nebulaCol);
        GL.Uniform3(GL.GetUniformLocation(_skyboxProg, "uSunDir"), sunDir);
        GL.Uniform3(GL.GetUniformLocation(_skyboxProg, "uWarpDir"), shipFwd);
        GL.Uniform1(GL.GetUniformLocation(_skyboxProg, "uTime"), _time);
        GL.Uniform1(GL.GetUniformLocation(_skyboxProg, "uWarpFactor"), warpFactor);
        GL.BindVertexArray(_emptyVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        GL.DepthMask(true);

        // 2. Monumental Background Ringed Gas Giant Planet (hidden when inside dockyard hangar)
        if (!inDockyard)
        {
            RenderBackgroundPlanet(shipPos, shipFwd, s, nebulaCol, sunDir, sys.SunAngleRad, warpFactor);
        }

        // 3. Space Entities OR Dockyard Hangar Interior
        ProjectedEntities.Clear();
        ProjectedFloatingTexts.Clear();
        if (inDockyard)
        {
            RenderDockyardHangar(s, shipPos, nebulaCol);
        }
        else
        {
            if (!s.ShowLoginScreen)
            {
                foreach (var ft in s.FloatingTexts)
                {
                    var clip = new Vector4(ft.X, ft.Y, ft.Z, 1f) * _viewProj;
                    if (clip.W <= 0.1f) continue;
                    float ndcX = clip.X / clip.W;
                    float ndcY = clip.Y / clip.W;
                    if (ndcX < -1.05f || ndcX > 1.05f || ndcY < -1.05f || ndcY > 1.05f) continue;
                    float sx = (ndcX * 0.5f + 0.5f) * _fbWidth;
                    float sy = (1f - (ndcY * 0.5f + 0.5f)) * _fbHeight;
                    float progress = Math.Clamp(ft.Age / Math.Max(0.05f, ft.MaxAge), 0f, 1f);
                    ProjectedFloatingTexts.Add(new ProjectedFloatingText(ft.Text, sx, sy, ft.R, ft.G, ft.B, progress, ft.IsCrit, ft.IsPlayerHit));
                }
            }
            if (!hideEntitiesInHyperspace)
            {
                // Distant colossal unapproachable floating rocks in Ore & Ice Anomalies
                if (s.CurrentSiteId.StartsWith("belt_") || s.CurrentSiteId.StartsWith("ice_"))
                {
                    bool isIce = s.CurrentSiteId.StartsWith("ice_");
                    Vector3 rockCol = isIce ? new Vector3(0.45f, 0.64f, 0.78f) : new Vector3(0.36f, 0.34f, 0.32f);
                    Vector3 rockAcc = isIce ? new Vector3(0.48f, 0.85f, 1.0f) : new Vector3(0.65f, 0.52f, 0.38f);
                    for (int i = 0; i < 5; i++)
                    {
                        float ang = i * 1.28f + 0.45f + sys.SunAngleRad * 0.3f;
                        float dist = 155f + (i % 3) * 44f;
                        float elev = (i % 2 == 0 ? 1f : -1f) * (18f + i * 7f);
                        float sc = 22f + (i % 3) * 8.5f;
                        var rockPos = new Vector3(MathF.Cos(ang) * dist, elev, MathF.Sin(ang) * dist) + entityOffset;
                        var rockModel = Matrix4.CreateScale(sc)
                            * Matrix4.CreateRotationY(_time * (0.012f + i * 0.003f) + i * 1.3f)
                            * Matrix4.CreateRotationX(0.35f * i + _time * 0.005f)
                            * Matrix4.CreateTranslation(rockPos);
                        DrawPbr(_anomRockMesh, rockModel, rockCol, rockAcc, 0.14f, 0.86f, true, 0f, 1f, nebulaCol, sunDir);
                    }
                }

                bool showBrackets = s.FlightMode is not (FlightMode.Warping or FlightMode.Jumping) ||
                                    (s.FlightMode == FlightMode.Warping && s.WarpDestinationLoaded && s.WarpArrivalOffset < 120f);
                foreach (var e in s.Entities)
                {
                    if (showBrackets)
                        ProjectEntity(e, s, entityOffset);
                    RenderEntity(e, entityOffset, nebulaCol, sunDir);
                }
            }

            // 4. Player Ship + Thruster Plumes + Drones + 3D Hex Fresnel Shield
            if (s.FlightMode != FlightMode.Docked)
            {
                RenderPlayerShip(s, nebulaCol, sunDir, warpFactor);
            }
            else if (s.WingmanHired && !s.ShowLoginScreen)
            {
                // Wingman ship parked in adjacent Dockyard Hangar Bay (matching player's hull in crimson/gold livery)
                var wmMesh = _shipMeshes[Math.Clamp(s.ActiveShip.HullShapeId, 0, _shipMeshes.Length - 1)];
                var wmModel = Matrix4.CreateScale(0.92f)
                            * Matrix4.CreateRotationY(-0.25f)
                            * Matrix4.CreateTranslation(shipPos + new Vector3(4.6f, 0f, -2.0f));
                DrawPbr(wmMesh, wmModel, new Vector3(0.38f, 0.24f, 0.18f), new Vector3(1.00f, 0.68f, 0.20f),
                    0.85f, 0.28f, false, 0f, 1f, nebulaCol, sunDir);
                DrawFx(wmMesh, Matrix4.CreateScale(1.028f) * wmModel, new Vector4(0.30f, 0.76f, 1.0f, 0.12f), 0f, additive: false);
            }

            // 5. Additive VFX (Beams, Citadel Safe Tether, Explosions, Scan Wave, Warp Bubbles, Space Dust)
            RenderVfx(s, shipPos, warpFactor, hideEntitiesInHyperspace, entityOffset);
        }

        // ===== PASS 2: RESOLVE MSAA -> HDR COLOR + DEPTH TEXTURES =====
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _msaaFbo);
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _hdrFbo);
        GL.BlitFramebuffer(0, 0, _renderWidth, _renderHeight, 0, 0, _renderWidth, _renderHeight, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);
        GL.BlitFramebuffer(0, 0, _renderWidth, _renderHeight, 0, 0, _renderWidth, _renderHeight, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);

        // ===== PASS 3: HDR BLOOM PYRAMID =====
        int bw = Math.Max(32, _renderWidth / 2);
        int bh = Math.Max(32, _renderHeight / 2);
        GL.Disable(EnableCap.DepthTest);

        var cfg = s.Settings;
        int ppQuality = Math.Clamp(cfg.PostProcessQuality, 0, 4);
        bool needBloomTex = ppQuality > 0 && (cfg.BloomEnabled || cfg.GodRaysEnabled || cfg.LensFlareEnabled);

        if (needBloomTex)
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _bloomFbo[0]);
            GL.Viewport(0, 0, bw, bh);
            GL.UseProgram(_bloomExtractProg);
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, _hdrColorTex);
            GL.Uniform1(GL.GetUniformLocation(_bloomExtractProg, "uSceneTex"), 0);
            GL.Uniform1(GL.GetUniformLocation(_bloomExtractProg, "uThreshold"), 1.08f);
            GL.BindVertexArray(_emptyVao);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

            int blurPasses = ppQuality switch { 1 => 1, 2 => 2, 3 => 3, _ => 4 };
            GL.UseProgram(_blurProg);
            GL.Uniform1(GL.GetUniformLocation(_blurProg, "uImage"), 0);
            for (int pass = 0; pass < blurPasses; pass++)
            {
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, _bloomFbo[1]);
                GL.BindTexture(TextureTarget.Texture2D, _bloomTex[0]);
                GL.Uniform2(GL.GetUniformLocation(_blurProg, "uDirection"), new Vector2(1f, 0f));
                GL.DrawArrays(PrimitiveType.Triangles, 0, 3);

                GL.BindFramebuffer(FramebufferTarget.Framebuffer, _bloomFbo[0]);
                GL.BindTexture(TextureTarget.Texture2D, _bloomTex[1]);
                GL.Uniform2(GL.GetUniformLocation(_blurProg, "uDirection"), new Vector2(0f, 1f));
                GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
            }
        }

        // Compute sun screen position & visibility for God Rays + Lens Flare
        var sunWorld = _camPos + sunDir * 500f;
        var sunClip = new Vector4(sunWorld, 1f) * _viewProj;
        Vector2 sunScreenPos = new Vector2(0.5f, 0.5f);
        float sunVisible = 0f;
        if (sunClip.W > 0.01f)
        {
            float sx = (sunClip.X / sunClip.W) * 0.5f + 0.5f;
            float sy = (sunClip.Y / sunClip.W) * 0.5f + 0.5f;
            sunScreenPos = new Vector2(sx, sy);
            float edgeDist = MathF.Max(MathF.Abs(sx - 0.5f), MathF.Abs(sy - 0.5f));
            sunVisible = Math.Clamp(1.35f - edgeDist * 1.15f, 0f, 1f);
        }

        // ===== PASS 4: AAA POST-PROCESSING & ACES FILMIC COMPOSITE =====
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, _fbWidth, _fbHeight);
        GL.UseProgram(_compositeProg);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _hdrColorTex);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uSceneTex"), 0);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, _bloomTex[0]);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uBloomTex"), 1);
        GL.ActiveTexture(TextureUnit.Texture2);
        GL.BindTexture(TextureTarget.Texture2D, _hdrDepthTex);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uDepthTex"), 2);

        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uQuality"), ppQuality);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uTime"), _time);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uWarpFactor"), warpFactor);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uEdgeSharpening"), cfg.EdgeSharpening);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uNear"), 0.25f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uFar"), 1400f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uFocusDist"), CamDistance);

        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uBloomIntensity"), (ppQuality > 0 && cfg.BloomEnabled) ? cfg.BloomIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uChromaticIntensity"), (ppQuality > 0 && cfg.ChromaticAberrationEnabled) ? cfg.ChromaticAberrationIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uVignetteIntensity"), (ppQuality > 0 && cfg.VignetteEnabled) ? cfg.VignetteIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uFilmGrainIntensity"), (ppQuality > 0 && cfg.FilmGrainEnabled) ? cfg.FilmGrainIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uColorGradingIntensity"), (ppQuality > 0 && cfg.ColorGradingEnabled) ? cfg.ColorGradingIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uColorGradingPreset"), Math.Clamp(cfg.ColorGradingPreset, 0, 4));
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uSsaoIntensity"), (ppQuality > 0 && cfg.SsaoEnabled) ? cfg.SsaoIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uLensFlareIntensity"), (ppQuality > 0 && cfg.LensFlareEnabled) ? cfg.LensFlareIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uDofIntensity"), (ppQuality > 0 && cfg.DepthOfFieldEnabled) ? cfg.DepthOfFieldIntensity : 0f);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uGodRaysIntensity"), (ppQuality > 0 && cfg.GodRaysEnabled) ? cfg.GodRaysIntensity : 0f);
        GL.Uniform2(GL.GetUniformLocation(_compositeProg, "uSunScreenPos"), sunScreenPos);
        GL.Uniform1(GL.GetUniformLocation(_compositeProg, "uSunVisible"), sunVisible);

        GL.BindVertexArray(_emptyVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        GL.ActiveTexture(TextureUnit.Texture0);

        GL.Enable(EnableCap.DepthTest);
        GL.BindVertexArray(0);
    }

    private void RenderBackgroundPlanet(Vector3 shipPos, Vector3 shipFwd, GameState s, Vector3 nebulaCol, Vector3 sunDir, float seedAngle, float warpFactor)
    {
        // Shift background planet subtly per site so every warp destination has a distinct orbital vista
        float warpShift = warpFactor * 140f;
        var planetPos = shipPos + new Vector3(
            MathF.Cos(seedAngle + 2.1f) * 290f + s.SitePlanetOffsetX,
            -58f - warpShift * 0.25f,
            MathF.Sin(seedAngle + 2.1f) * 290f + s.SitePlanetOffsetZ) - shipFwd * warpShift;
        const float planetRadius = 56f;
        var model = Matrix4.CreateScale(planetRadius) * Matrix4.CreateRotationY(_time * 0.012f) * Matrix4.CreateTranslation(planetPos);

        GL.UseProgram(_planetProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_planetProg, "uModel"), false, ref model);
        GL.UniformMatrix4(GL.GetUniformLocation(_planetProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_planetProg, "uCamPos"), _camPos);
        GL.Uniform3(GL.GetUniformLocation(_planetProg, "uSunDir"), sunDir);
        GL.Uniform3(GL.GetUniformLocation(_planetProg, "uNebulaColor"), nebulaCol);
        GL.Uniform1(GL.GetUniformLocation(_planetProg, "uTime"), _time);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _textures.PlanetAlbedo);
        GL.Uniform1(GL.GetUniformLocation(_planetProg, "uAlbedoTex"), 0);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, _textures.PlanetNormal);
        GL.Uniform1(GL.GetUniformLocation(_planetProg, "uNormalTex"), 1);
        DrawMesh(_sphereMesh);

        // Planetary Rings with real ray-sphere shadow cast by the gas giant
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.DepthMask(false);
        var ringModel = Matrix4.CreateScale(planetRadius) * Matrix4.CreateRotationZ(0.32f) * Matrix4.CreateRotationX(0.24f) * Matrix4.CreateTranslation(planetPos);
        GL.UseProgram(_ringProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_ringProg, "uModel"), false, ref ringModel);
        GL.UniformMatrix4(GL.GetUniformLocation(_ringProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_ringProg, "uNebulaColor"), nebulaCol);
        GL.Uniform3(GL.GetUniformLocation(_ringProg, "uSunDir"), sunDir);
        GL.Uniform3(GL.GetUniformLocation(_ringProg, "uPlanetCenter"), planetPos);
        GL.Uniform1(GL.GetUniformLocation(_ringProg, "uPlanetRadius"), planetRadius);
        DrawMesh(_ringDiskMesh);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);
    }

    private static (Vector3 Hull, Vector3 Accent) GetPlayerShipLivery(int hullShapeId) => hullShapeId switch
    {
        0  => (new Vector3(0.36f, 0.50f, 0.72f), new Vector3(1.00f, 0.74f, 0.18f)), // Drifter: Cobalt Steel + Solar Gold
        1  => (new Vector3(0.78f, 0.58f, 0.16f), new Vector3(1.00f, 0.82f, 0.24f)), // Prospector/Harvester: Industrial Gold + Amber
        2  => (new Vector3(0.84f, 0.44f, 0.14f), new Vector3(1.00f, 0.66f, 0.14f)), // Mining Barges/Exhumer: Titanium Amber + Molten Orange
        3  => (new Vector3(0.74f, 0.18f, 0.20f), new Vector3(1.00f, 0.70f, 0.18f)), // Viper/Talon: Crimson Interceptor + Hot Gold
        4  => (new Vector3(0.24f, 0.40f, 0.66f), new Vector3(0.24f, 0.88f, 1.00f)), // Corsair/Bastion: Royal Navy Slate + Electric Cyan
        5  => (new Vector3(0.80f, 0.82f, 0.86f), new Vector3(1.00f, 0.78f, 0.20f)), // Colossus Battleship: Imperial Pearl + Championship Gold
        6  => (new Vector3(0.28f, 0.24f, 0.48f), new Vector3(0.18f, 0.96f, 0.82f)), // Specter Explorer: Midnight Violet + Neon Teal
        7  => (new Vector3(0.48f, 0.54f, 0.36f), new Vector3(1.00f, 0.56f, 0.12f)), // Titan Freighter: Heavy Olive-Brass + Safety Orange
        8  => (new Vector3(0.34f, 0.32f, 0.36f), new Vector3(1.00f, 0.80f, 0.22f)), // Aegis Sovereign: Obsidian & Gold Flagship
        13 => (new Vector3(0.42f, 0.70f, 0.88f), new Vector3(0.35f, 0.95f, 1.00f)), // Frostbite Cryo-Barge: Glacier Blue + Frost Cyan
        _  => (new Vector3(0.52f, 0.56f, 0.62f), new Vector3(0.96f, 0.56f, 0.16f)),
    };

    private void RenderDockyardHangar(GameState s, Vector3 shipPos, Vector3 nebulaCol)
    {
        // Overhead warm industrial hangar lighting
        var hangarLightDir = new Vector3(0.28f, 0.88f, 0.38f).Normalized();
        var hangarAmbient = Vector3.Lerp(nebulaCol, new Vector3(0.24f, 0.28f, 0.36f), 0.65f);

        // 1. Render the 3D Station Dockyard Hangar interior centered on the docking pad
        var hangarModel = Matrix4.CreateTranslation(shipPos);
        DrawPbr(_dockyardHangarMesh, hangarModel,
            new Vector3(0.56f, 0.60f, 0.66f),
            new Vector3(0.96f, 0.56f, 0.16f),
            0.24f, 0.66f, false, 0f, 1f, hangarAmbient, hangarLightDir);

        // 2. Render the player's docked ship floating gently over the illuminated docking pad
        int shape = Math.Clamp(s.ActiveShip.HullShapeId, 0, _shipMeshes.Length - 1);
        float hoverY = MathF.Sin(_time * 1.35f) * 0.14f + 0.15f;
        float dockScale = shape == 8 ? 0.68f : 1.0f; // Fit colossal Dreadnought cleanly inside the bay
        var shipModel = Matrix4.CreateScale(dockScale)
                      * Matrix4.CreateRotationZ(MathF.Sin(_time * 0.65f) * 0.025f)
                      * Matrix4.CreateTranslation(shipPos.X, shipPos.Y + hoverY, shipPos.Z);

        var (hullTint, accentTint) = GetPlayerShipLivery(shape);
        DrawPbr(_shipMeshes[shape], shipModel, hullTint, accentTint,
            0.84f, 0.26f, false, 0f, 1f, hangarAmbient, hangarLightDir);
        // Conformal Hexagonal Power-Grid Shield Skin active even while docked
        DrawFx(_shipMeshes[shape], Matrix4.CreateScale(1.028f) * shipModel, new Vector4(0.30f, 0.76f, 1.0f, 0.12f), 0f, additive: false);

        // Soft idle thruster glow while docked
        float plumeDist = shape == 8 ? -4.35f : -1.85f;
        float plumeScale = shape == 8 ? 0.85f : 0.48f;
        var plumeModel = Matrix4.CreateScale(plumeScale, 0.42f + 0.08f * MathF.Sin(_time * 5f), plumeScale)
                       * Matrix4.CreateRotationX(-MathF.PI * 0.5f)
                       * Matrix4.CreateTranslation(0f, 0f, plumeDist - 0.15f)
                       * shipModel;
        DrawFx(_thrusterMesh, plumeModel, new Vector4(0.35f, 0.78f, 1.0f, 0.45f), 5f, additive: true);
    }

    private void RenderPlayerShip(GameState s, Vector3 nebulaCol, Vector3 sunDir, float warpFactor)
    {
        int shape = Math.Clamp(s.ActiveShip.HullShapeId, 0, _shipMeshes.Length - 1);
        var model = Matrix4.CreateRotationZ(s.ShipRoll)
                  * Matrix4.CreateRotationX(s.ShipPitch)
                  * Matrix4.CreateRotationY(s.ShipYaw)
                  * Matrix4.CreateTranslation(s.ShipX, s.ShipY, s.ShipZ);

        float cloakAlpha = s.GateCloakRemainingSec > 0f ? 0.35f : 1.0f;
        if (cloakAlpha < 0.99f)
        {
            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        }

        var (hullTint, accentTint) = GetPlayerShipLivery(shape);
        DrawPbr(_shipMeshes[shape], model, hullTint, accentTint,
            0.84f, 0.26f, false, s.ShieldHitFlash * 0.4f, cloakAlpha, nebulaCol, sunDir);

        if (cloakAlpha < 0.99f) GL.Disable(EnableCap.Blend);

        // Engine thruster plume when moving or warping
        float plumeDist = shape == 8 ? -4.35f : -1.85f;
        float plumeScale = shape == 8 ? 1.15f : 0.65f;
        float thrust = Math.Clamp(s.ShipSpeedMs / Math.Max(100f, s.ActiveShip.MaxSpeedMs), 0.18f, 1.4f) + warpFactor * 2.5f;
        var plumeModel = Matrix4.CreateScale(plumeScale, thrust * 1.45f, plumeScale)
                       * Matrix4.CreateRotationX(-MathF.PI * 0.5f)
                       * Matrix4.CreateTranslation(0f, 0f, plumeDist - thrust * 0.6f)
                       * model;
        DrawFx(_thrusterMesh, plumeModel, new Vector4(1.0f, 0.58f, 0.16f, 0.75f), 5f, additive: true);

        // Deployed Drones orbiting player ship (orbit radius scales cleanly outside each ship's hull)
        _playerDroneBandwidth = s.ActiveShip.DroneBandwidth;
        _dronePositions.Clear();
        _wingmanDronePositions.Clear();
        if (s.DronesDeployed && s.ActiveShip.DroneBandwidth > 0 && s.FlightMode is not (FlightMode.Warping or FlightMode.Jumping))
        {
            int count = s.ActiveShip.DroneBandwidth;
            float baseR = shape switch
            {
                8 => 7.2f,
                5 => 5.4f,
                2 => 5.2f,
                7 => 4.5f,
                _ => 3.4f
            };
            for (int i = 0; i < count; i++)
            {
                float a = _time * 1.35f + (i / (float)count) * MathF.PI * 2f;
                float r = baseR + (i % 2) * 0.9f;
                var dPos = new Vector3(s.ShipX + MathF.Cos(a) * r, s.ShipY + MathF.Sin(a * 1.6f) * 0.9f, s.ShipZ + MathF.Sin(a) * r);
                _dronePositions.Add(dPos);
                var dModel = Matrix4.CreateScale(0.55f) * Matrix4.CreateRotationY(-a) * Matrix4.CreateTranslation(dPos);
                DrawPbr(_droneMesh, dModel, new Vector3(0.62f, 0.68f, 0.75f), new Vector3(0.24f, 0.85f, 1.0f),
                    0.7f, 0.3f, false, 0f, 1f, nebulaCol, sunDir);
            }
        }

        // Conformal Hexagonal Power-Grid Shield Skin (glows brighter when Shield Booster module is active)
        if (s.Shield > 1f)
        {
            bool shieldBoostActive = s.Modules.Any(m => m.Active && GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var md) && md.Category == ModuleCategory.ShieldBooster);
            float shAlpha = shieldBoostActive ? (0.22f + 0.04f * MathF.Sin(_time * 5.0f)) : 0.10f;
            var shColor = shieldBoostActive ? new Vector4(0.45f, 0.88f, 1.0f, shAlpha) : new Vector4(0.30f, 0.76f, 1.0f, shAlpha);
            var shModel = Matrix4.CreateScale(1.028f) * model;
            DrawFx(_shipMeshes[shape], shModel, shColor, 0f, additive: false);
        }
    }

    private void RenderEntity(SpaceEntity e, Vector3 offset, Vector3 nebulaCol, Vector3 sunDir)
    {
        var pos = new Vector3(e.X, e.Y, e.Z) + offset;
        switch (e.Type)
        {
            case EntityType.Asteroid:
            {
                int variant = Math.Abs((int)(e.Seed * 13f)) % 8;
                var ore = e.OreType.HasValue ? ResourceCatalog.Ore(e.OreType.Value) : ResourceCatalog.Ore(OreType.Veldite);
                bool isIce = e.OreType.HasValue && e.OreType.Value.ToString().StartsWith("Ice");
                var baseCol = isIce ? new Vector3(0.12f, 0.35f, 0.48f) : new Vector3(0.18f, 0.17f, 0.19f);
                var glowCol = isIce ? new Vector3(0.35f, 0.92f, 1.00f) : new Vector3(ore.R, ore.G, ore.B);
                float roughness = isIce ? 0.10f : 0.86f;
                float metallic = isIce ? 0.45f : 0.18f;

                var model = Matrix4.CreateScale(e.Radius)
                          * Matrix4.CreateRotationY(_time * 0.08f + e.Seed)
                          * Matrix4.CreateRotationX(e.Seed * 0.7f + _time * 0.03f)
                          * Matrix4.CreateTranslation(pos);
                DrawPbr(_asteroidMeshes[variant], model, baseCol, glowCol,
                    metallic, roughness, true, e.HitFlash, 1f, nebulaCol, sunDir);
                break;
            }

            case EntityType.PirateRat:
            {
                if (e.IsFinalBossStructure)
                {
                    var bossModel = Matrix4.CreateScale(e.Radius * 0.95f)
                                  * Matrix4.CreateRotationY(_time * 0.035f)
                                  * Matrix4.CreateTranslation(pos);
                    float bossPulse = 0.85f + 0.15f * MathF.Sin(_time * 3.5f);
                    DrawPbr(_finalBossMesh, bossModel,
                        new Vector3(0.11f, 0.10f, 0.13f),
                        new Vector3(1.00f * bossPulse, 0.10f, 0.14f),
                        0.86f, 0.24f, false, e.HitFlash, 1f, nebulaCol, sunDir);
                    DrawFx(_finalBossMesh, Matrix4.CreateScale(1.028f) * bossModel, new Vector4(0.30f, 0.76f, 1.0f, 0.14f), 0f, additive: false);
                    break;
                }
                // Distinct enemy warship silhouettes: ship_9 (Mantis), ship_10 (Fang), ship_11 (Ravager), ship_12 (Dreadnought)
                int shape = e.IsDreadnought ? 12 : e.ShipShapeId switch
                {
                    9  => 9,
                    10 => 10,
                    11 => 11,
                    12 => 12,
                    >= 4 => 11,
                    _  => 10
                };
                float yaw = e.HeadingYaw != 0f
                    ? e.HeadingYaw
                    : MathF.Atan2(-e.X, -e.Z) + MathF.Sin(_time * 0.7f + e.Radius) * 0.2f;
                float scale = e.IsDreadnought ? e.Radius * 0.68f : e.Radius * 0.65f;
                var model = Matrix4.CreateScale(scale)
                          * Matrix4.CreateRotationZ(e.BankRoll)
                          * Matrix4.CreateRotationY(yaw)
                          * Matrix4.CreateTranslation(pos);
                int liveryVariant = Math.Abs((int)(e.Seed * 7f)) % 3;
                var baseCol = e.IsGanker
                    ? new Vector3(0.35f, 0.05f, 0.06f) // Blood-Red Ganker Hull
                    : e.IsDreadnought
                    ? new Vector3(0.14f, 0.13f, 0.16f) // Matte Obsidian Dreadnought
                    : liveryVariant switch
                    {
                        0 => new Vector3(0.15f, 0.15f, 0.18f), // Dark Gunmetal
                        1 => new Vector3(0.20f, 0.12f, 0.14f), // Dark Blood-Iron
                        _ => new Vector3(0.13f, 0.16f, 0.19f), // Stealth Charcoal
                    };
                float gankPulse = e.IsGanker ? (0.65f + 0.35f * MathF.Sin(_time * 10f)) : 1f;
                var glowCol = e.IsGanker
                    ? new Vector3(1.00f * gankPulse, 0.08f, 0.08f) // Flashing Red Enemy Glow
                    : e.IsDreadnought
                    ? new Vector3(1.00f, 0.28f, 0.10f) // Molten Crimson-Orange
                    : liveryVariant switch
                    {
                        0 => new Vector3(1.00f, 0.18f, 0.20f), // Crimson
                        1 => new Vector3(0.48f * 2f, 0.48f, 0.10f), // Ember Orange
                        _ => new Vector3(0.86f, 0.22f, 0.92f), // Dark Violet-Magenta
                    };
                DrawPbr(_shipMeshes[shape], model, baseCol, glowCol,
                    0.82f, 0.30f, false, e.HitFlash, 1f, nebulaCol, sunDir);
                DrawFx(_shipMeshes[shape], Matrix4.CreateScale(1.028f) * model, new Vector4(0.30f, 0.76f, 1.0f, 0.11f), 0f, additive: false);
                // ECM Stunned Visual Effect on the stunned enemy ship (crackling electric cyan/violet disruption shell)
                if (e.EcmJammedTimer > 0f)
                {
                    float ecmFlicker = 0.55f + 0.45f * MathF.Sin(_time * 28f + e.Seed * 13f);
                    var ecmCol = new Vector4(0.30f, 0.88f, 1.00f, 0.36f * ecmFlicker);
                    DrawFx(_shipMeshes[shape], Matrix4.CreateScale(1.10f) * model, ecmCol, 0f, additive: true);
                }
                break;
            }

            case EntityType.NpcMiner:
            {
                if (e.AiState == 3) break; // Off-grid waiting to warp back in
                int shape = e.ShipShapeId == 2 ? 2 : 1;
                var model = Matrix4.CreateScale(e.Radius * 0.65f)
                          * Matrix4.CreateRotationY(e.HeadingYaw)
                          * Matrix4.CreateTranslation(pos);
                DrawPbr(_shipMeshes[shape], model, new Vector3(0.34f, 0.36f, 0.40f), new Vector3(0.95f, 0.72f, 0.22f),
                    0.78f, 0.32f, false, e.HitFlash, 1f, nebulaCol, sunDir);
                DrawFx(_shipMeshes[shape], Matrix4.CreateScale(1.028f) * model, new Vector4(0.30f, 0.76f, 1.0f, 0.11f), 0f, additive: false);
                break;
            }

            case EntityType.NpcAlly:
            {
                var model = Matrix4.CreateScale(e.Radius * 0.68f)
                          * Matrix4.CreateRotationY(e.HeadingYaw)
                          * Matrix4.CreateTranslation(pos);
                var mesh = _shipMeshes[Math.Clamp(e.ShipShapeId, 0, _shipMeshes.Length - 1)];
                var tint = e.IsWingman ? new Vector3(0.38f, 0.24f, 0.18f) : new Vector3(0.22f, 0.34f, 0.40f);
                var accent = e.IsWingman ? new Vector3(1.00f, 0.68f, 0.20f) : new Vector3(0.20f, 0.96f, 0.62f);
                DrawPbr(mesh, model, tint, accent,
                    0.85f, 0.28f, false, e.HitFlash, 1f, nebulaCol, sunDir);
                DrawFx(mesh, Matrix4.CreateScale(1.028f) * model, new Vector4(0.30f, 0.76f, 1.0f, 0.11f), 0f, additive: false);
                if (e.IsWingman && _playerDroneBandwidth > 0 && e.AiState != 4)
                {
                    int wmDrones = _playerDroneBandwidth;
                    float baseR = MathF.Max(2.8f, e.Radius * 1.45f);
                    for (int di = 0; di < wmDrones; di++)
                    {
                        float a = _time * 1.15f + di * (MathF.Tau / wmDrones) + 0.7f;
                        float r = baseR + (di % 2) * 0.75f;
                        var dPos = new Vector3(pos.X + MathF.Cos(a) * r, pos.Y + MathF.Sin(a * 1.6f) * 0.8f, pos.Z + MathF.Sin(a) * r);
                        _wingmanDronePositions.Add(dPos);
                        var dModel = Matrix4.CreateScale(0.50f) * Matrix4.CreateRotationY(-a) * Matrix4.CreateTranslation(dPos);
                        DrawPbr(_droneMesh, dModel, new Vector3(0.58f, 0.56f, 0.54f), new Vector3(1.00f, 0.72f, 0.24f),
                            0.75f, 0.28f, false, 0f, 1f, nebulaCol, sunDir);
                    }
                }
                break;
            }

            case EntityType.NpcTraffic:
            {
                if (e.AiState == 3) break; // Off-grid while waiting to warp in
                if (e.IsTitanFreighter && e.RiftPhase >= 3.4f) break; // Vanished through space-time rift
                int shape = Math.Clamp(e.ShipShapeId, 0, _shipMeshes.Length - 1);
                bool isFreighter = shape == 7;
                var model = Matrix4.CreateScale(e.Radius * 0.65f)
                          * Matrix4.CreateRotationY(e.HeadingYaw)
                          * Matrix4.CreateTranslation(pos);
                var hullCol = e.IsTitanFreighter ? new Vector3(0.34f, 0.36f, 0.42f) : (isFreighter ? new Vector3(0.30f, 0.34f, 0.40f) : new Vector3(0.36f, 0.38f, 0.44f));
                var accentCol = e.IsTitanFreighter ? new Vector3(0.42f, 0.88f, 1.0f) : (isFreighter ? new Vector3(0.24f, 0.82f, 1.0f) : new Vector3(0.95f, 0.68f, 0.24f));
                DrawPbr(_shipMeshes[shape], model, hullCol, accentCol,
                    0.82f, 0.30f, false, e.HitFlash, 1f, nebulaCol, sunDir);
                DrawFx(_shipMeshes[shape], Matrix4.CreateScale(1.028f) * model, new Vector4(0.30f, 0.76f, 1.0f, 0.11f), 0f, additive: false);
                break;
            }

            case EntityType.Station:
            {
                float scale = e.Radius / 2.5f;
                var coreModel = Matrix4.CreateScale(scale) * Matrix4.CreateRotationY(_time * 0.05f) * Matrix4.CreateTranslation(pos);
                var ringModel = Matrix4.CreateScale(scale) * Matrix4.CreateRotationY(-_time * 0.14f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_citadelMesh, coreModel, new Vector3(0.38f, 0.41f, 0.47f), new Vector3(0.96f, 0.56f, 0.16f),
                    0.85f, 0.28f, false, 0f, 1f, nebulaCol, sunDir);
                DrawPbr(_citadelRingMesh, ringModel, new Vector3(0.30f, 0.34f, 0.40f), new Vector3(0.24f, 0.82f, 1.0f),
                    0.85f, 0.30f, false, 0f, 1f, nebulaCol, sunDir);
                // Conformal Electrical Micro-Hex Shield completely surrounding the Starport (Core + Outer Ring)
                var stShieldCol = new Vector4(0.32f, 0.80f, 1.0f, 0.14f);
                DrawFx(_citadelMesh, Matrix4.CreateScale(1.028f) * coreModel, stShieldCol, 0f, additive: false);
                DrawFx(_citadelRingMesh, Matrix4.CreateScale(1.028f) * ringModel, stShieldCol, 0f, additive: false);
                break;
            }

            case EntityType.Stargate:
            {
                var model = Matrix4.CreateScale(e.Radius / 5.2f) * Matrix4.CreateRotationZ(_time * 0.18f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_stargateMesh, model, new Vector3(0.36f, 0.40f, 0.48f), new Vector3(0.28f, 0.78f, 1.0f),
                    0.86f, 0.26f, false, 0f, 1f, nebulaCol, sunDir);
                DrawFx(_portalMesh, model, new Vector4(0.22f, 0.68f, 1.0f, 0.85f), 1f, additive: true);
                break;
            }

            case EntityType.Landmark:
            {
                if (e.Id.StartsWith("anom_relic_"))
                {
                    var model = Matrix4.CreateScale(e.Radius) * Matrix4.CreateRotationY(_time * 0.025f) * Matrix4.CreateTranslation(pos);
                    DrawPbr(_anomRelicMesh, model, new Vector3(0.38f, 0.36f, 0.46f), new Vector3(0.76f, 0.48f, 1.0f),
                        0.72f, 0.36f, false, 0f, 1f, nebulaCol, sunDir);
                }
                else if (e.Id.StartsWith("anom_combat_"))
                {
                    var model = Matrix4.CreateScale(e.Radius) * Matrix4.CreateRotationY(_time * 0.02f) * Matrix4.CreateTranslation(pos);
                    DrawPbr(_anomCombatMesh, model, new Vector3(0.36f, 0.34f, 0.36f), new Vector3(0.96f, 0.50f, 0.14f),
                        0.55f, 0.58f, false, 0f, 1f, nebulaCol, sunDir);
                }
                else if (e.Id.StartsWith("anom_rock_"))
                {
                    var model = Matrix4.CreateScale(e.Radius) * Matrix4.CreateRotationY(_time * 0.015f) * Matrix4.CreateTranslation(pos);
                    DrawPbr(_anomRockMesh, model, new Vector3(0.38f, 0.36f, 0.34f), new Vector3(0.55f, 0.62f, 0.70f),
                        0.16f, 0.84f, true, 0f, 1f, nebulaCol, sunDir);
                }
                else
                {
                    var model = Matrix4.CreateScale(e.Radius * 0.65f) * Matrix4.CreateRotationY(_time * 0.18f) * Matrix4.CreateTranslation(pos);
                    DrawPbr(_sovMesh, model, new Vector3(0.32f, 0.36f, 0.44f), new Vector3(0.22f, 0.85f, 1.0f),
                        0.85f, 0.22f, false, 0f, 1f, nebulaCol, sunDir);
                }
                break;
            }

            case EntityType.SovBeacon:
            {
                var model = Matrix4.CreateScale(e.Radius * 0.45f) * Matrix4.CreateRotationY(_time * 0.3f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_sovMesh, model, new Vector3(0.65f, 0.58f, 0.48f), new Vector3(0.98f, 0.55f, 0.12f),
                    0.8f, 0.25f, false, 0f, 1f, nebulaCol, sunDir);
                break;
            }

            case EntityType.Stash:
            {
                var model = Matrix4.CreateScale(e.Radius * 0.6f) * Matrix4.CreateRotationY(_time * 0.55f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_stashMesh, model, new Vector3(0.42f, 0.36f, 0.55f), new Vector3(0.76f, 0.48f, 1.0f),
                    0.75f, 0.3f, false, 0f, 1f, nebulaCol, sunDir);
                break;
            }

            case EntityType.Wreck:
            {
                var model = Matrix4.CreateScale(e.Radius * 0.8f) * Matrix4.CreateRotationY(_time * 0.22f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_wreckMesh, model, new Vector3(0.32f, 0.32f, 0.34f), new Vector3(0.9f, 0.45f, 0.15f),
                    0.5f, 0.65f, false, 0f, 1f, nebulaCol, sunDir);
                break;
            }

            case EntityType.SentryTurret:
            {
                var model = Matrix4.CreateScale(e.Radius * 0.7f) * Matrix4.CreateRotationY(_time * 0.35f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_sentryMesh, model, new Vector3(0.55f, 0.62f, 0.64f), new Vector3(0.18f, 0.92f, 0.48f),
                    0.8f, 0.28f, false, 0f, 1f, nebulaCol, sunDir);
                break;
            }

            case EntityType.MoonNode:
            {
                var model = Matrix4.CreateScale(e.Radius) * Matrix4.CreateRotationY(_time * 0.04f) * Matrix4.CreateTranslation(pos);
                GL.UseProgram(_planetProg);
                GL.UniformMatrix4(GL.GetUniformLocation(_planetProg, "uModel"), false, ref model);
                GL.UniformMatrix4(GL.GetUniformLocation(_planetProg, "uViewProj"), false, ref _viewProj);
                GL.Uniform3(GL.GetUniformLocation(_planetProg, "uCamPos"), _camPos);
                GL.Uniform3(GL.GetUniformLocation(_planetProg, "uSunDir"), sunDir);
                GL.Uniform3(GL.GetUniformLocation(_planetProg, "uNebulaColor"), nebulaCol);
                GL.Uniform1(GL.GetUniformLocation(_planetProg, "uTime"), _time);
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, _textures.RockAlbedo);
                GL.Uniform1(GL.GetUniformLocation(_planetProg, "uAlbedoTex"), 0);
                GL.ActiveTexture(TextureUnit.Texture1);
                GL.BindTexture(TextureTarget.Texture2D, _textures.RockNormal);
                GL.Uniform1(GL.GetUniformLocation(_planetProg, "uNormalTex"), 1);
                DrawMesh(_sphereMesh);
                break;
            }

            case EntityType.WarpBubble:
            {
                // Sleek, small central generator orb instead of a huge block!
                var coreModel = Matrix4.CreateScale(0.62f)
                    * Matrix4.CreateRotationY(_time * 1.4f)
                    * Matrix4.CreateTranslation(pos);
                DrawPbr(_sphereMesh, coreModel, new Vector3(0.26f, 0.16f, 0.34f), new Vector3(0.98f, 0.26f, 0.66f),
                    0.88f, 0.16f, false, e.HitFlash, 1f, nebulaCol, sunDir);
                DrawTacticalRing(pos, 0.95f, new Vector4(0.98f, 0.32f, 0.68f, 0.78f), 1.6f);
                break;
            }

            case EntityType.RiftExit:
            {
                var model = Matrix4.CreateScale(e.Radius / 4.2f) * Matrix4.CreateRotationZ(_time * 0.45f) * Matrix4.CreateTranslation(pos);
                DrawPbr(_stargateMesh, model, new Vector3(0.16f, 0.42f, 0.36f), new Vector3(0.20f, 0.98f, 0.64f),
                    0.80f, 0.22f, false, 0f, 1f, nebulaCol, sunDir);
                DrawFx(_portalMesh, model, new Vector4(0.18f, 0.96f, 0.62f, 0.90f), 1.2f, additive: true);
                break;
            }
        }
    }

    private void RenderVfx(GameState s, Vector3 shipPos, float warpFactor, bool hideEntitiesInHyperspace, Vector3 entityOffset)
    {
        // Space Dust / Warp Streaks
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        GL.DepthMask(false);
        GL.UseProgram(_dustProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_dustProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_dustProg, "uShipPos"), shipPos);
        GL.Uniform3(GL.GetUniformLocation(_dustProg, "uDustOffset"), _warpDustOffset);
        GL.Uniform1(GL.GetUniformLocation(_dustProg, "uWarpFactor"), warpFactor);
        GL.BindVertexArray(_dustVao);
        GL.DrawArrays(PrimitiveType.Points, 0, _dustCount);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);

        // Tactical Ecliptic & Safe Tether Perimeter Rings
        if (!hideEntitiesInHyperspace && s.FlightMode is not (FlightMode.Warping or FlightMode.Jumping))
        {
            if (s.FlightMode != FlightMode.Docked)
            {
                DrawTacticalRing(new Vector3(shipPos.X, shipPos.Y - 0.65f, shipPos.Z), 9.5f, new Vector4(0.95f, 0.52f, 0.14f, 0.22f), 1.4f);
                DrawTacticalRing(new Vector3(shipPos.X, shipPos.Y - 0.65f, shipPos.Z), 19.0f, new Vector4(0.24f, 0.78f, 0.98f, 0.14f), 1.0f);
            }
            if (s.IsInCitadelTether)
            {
                var citadel = s.Entities.Find(e => e.Type == EntityType.Station);
                if (citadel != null)
                {
                    float pulse = 0.22f + 0.10f * MathF.Sin(_time * 2.4f);
                    DrawTacticalRing(new Vector3(citadel.X, citadel.Y - 1.5f, citadel.Z) + entityOffset,
                        citadel.Radius + 62f, new Vector4(0.16f, 0.92f, 0.58f, pulse), 1.8f);
                }
            }
        }

        // Interdiction Warp Bubbles (Hex Shell + Hazard Perimeter Ring)
        if (!hideEntitiesInHyperspace)
        {
            foreach (var e in s.Entities)
            {
                if (e.Type != EntityType.WarpBubble) continue;
                var bubblePos = new Vector3(e.X + entityOffset.X, e.Y + entityOffset.Y, e.Z + entityOffset.Z);
                var model = Matrix4.CreateScale(e.BubbleRadius) * Matrix4.CreateTranslation(bubblePos);
                DrawFx(_sphereMesh, model, new Vector4(0.95f, 0.24f, 0.60f, 0.34f), 0f, additive: true);
                DrawTacticalRing(bubblePos, e.BubbleRadius, new Vector4(0.98f, 0.28f, 0.64f, 0.52f), 2.0f);
            }
        }

        // System Scan Expanding Wave
        if (s.ScanWaveProgress >= 0f)
        {
            float r = 2f + s.ScanWaveProgress * 95f;
            float a = (1f - s.ScanWaveProgress) * 0.55f;
            var model = Matrix4.CreateScale(r) * Matrix4.CreateTranslation(shipPos);
            DrawFx(_sphereMesh, model, new Vector4(0.24f, 0.80f, 1.0f, a), 0f, additive: true);
        }

        // Citadel Safe Tether Beam (Player + Tethered NPCs)
        var tetherCitadel = s.Entities.Find(e => e.Type == EntityType.Station);
        if (s.IsInCitadelTether && s.FlightMode != FlightMode.Docked && tetherCitadel != null)
        {
            DrawVolumetricBeam(new Vector3(tetherCitadel.X, tetherCitadel.Y, tetherCitadel.Z), shipPos, 0.24f,
                new Vector4(0.18f, 0.95f, 0.52f, 0.65f));
        }

        // NPC Tether Beams, Warp Streaks, and Titan Space-Time Fabric Rift VFX
        if (!hideEntitiesInHyperspace)
        {
            foreach (var e in s.Entities)
            {
                if (e.AiState == 3) continue;
                var ePos = new Vector3(e.X, e.Y, e.Z) + entityOffset;

                if (e.Type == EntityType.NpcTraffic && e.IsTethered && tetherCitadel != null && !(e.IsTitanFreighter && e.RiftPhase >= 3.4f))
                {
                    var cPos = new Vector3(tetherCitadel.X, tetherCitadel.Y, tetherCitadel.Z) + entityOffset;
                    DrawVolumetricBeam(cPos, ePos, e.IsTitanFreighter ? 0.32f : 0.16f,
                        new Vector4(0.18f, 0.95f, 0.52f, 0.42f));
                }

                if ((e.Type == EntityType.NpcTraffic || e.Type == EntityType.NpcMiner) && e.WarpVisualProgress > 0.01f)
                {
                    float wp = e.WarpVisualProgress;
                    var fwd = new Vector3(MathF.Sin(e.HeadingYaw), 0f, MathF.Cos(e.HeadingYaw));
                    float streakLen = 14f + wp * 34f;
                    DrawVolumetricBeam(ePos - fwd * streakLen, ePos + fwd * (e.Radius * 1.4f),
                        0.18f + wp * (e.Radius * 0.28f),
                        new Vector4(0.45f, 0.88f, 1.0f, wp * 0.78f));
                    var noseModel = Matrix4.CreateScale(e.Radius * (0.6f + wp * 0.8f)) * Matrix4.CreateTranslation(ePos);
                    DrawFx(_sphereMesh, noseModel, new Vector4(0.68f, 0.94f, 1.0f, wp * 0.52f), 2f, additive: true);
                }

                // Titan Freighter Space-Time Fabric Rift Jump VFX
                if (e.IsTitanFreighter && e.RiftPhase > 0f)
                {
                    var fwd = new Vector3(MathF.Sin(e.HeadingYaw), 0f, MathF.Cos(e.HeadingYaw));
                    var right = new Vector3(MathF.Cos(e.HeadingYaw), 0f, -MathF.Sin(e.HeadingYaw));
                    var up = Vector3.UnitY;
                    var riftPos = ePos + fwd * (e.Radius * 1.85f + 4.8f);

                    float openT = Math.Clamp(e.RiftPhase / 1.05f, 0f, 1f);
                    openT = openT * openT * (3f - 2f * openT);
                    float collapseT = e.RiftPhase < 3.4f ? 1f : Math.Clamp(1f - (e.RiftPhase - 3.4f) / 0.8f, 0f, 1f);
                    float holeR = (e.Radius * 1.42f) * openT * collapseT;

                    if (holeR > 0.08f)
                    {
                        var rotY = Matrix4.CreateRotationY(e.HeadingYaw);
                        // 1. Deep space-time fabric void core (flattened portal lens facing the ship)
                        var coreMat = Matrix4.CreateScale(holeR * 0.94f, holeR * 0.94f, holeR * 0.14f) * rotY * Matrix4.CreateTranslation(riftPos);
                        DrawFx(_sphereMesh, coreMat, new Vector4(0.02f, 0.01f, 0.07f, 0.94f * collapseT), 0f, additive: false);

                        // 2. Tightly hugging distorted space-time fabric rim glow
                        float wobble = 1.0f + 0.045f * MathF.Sin(_time * 18f);
                        var rimInner = Matrix4.CreateScale(holeR * 1.05f * wobble, holeR * 1.05f / wobble, holeR * 0.18f) * rotY * Matrix4.CreateTranslation(riftPos);
                        DrawFx(_sphereMesh, rimInner, new Vector4(0.32f, 0.86f, 1.0f, 0.42f * collapseT), 2f, additive: true);

                        var rimOuter = Matrix4.CreateScale(holeR * 1.18f, holeR * 1.18f, holeR * 0.24f) * rotY * Matrix4.CreateTranslation(riftPos);
                        DrawFx(_sphereMesh, rimOuter, new Vector4(0.54f, 0.22f, 0.98f, 0.34f * collapseT), 2f, additive: true);

                        // 3. Tightly hugging swirling space-time filaments around the perimeter of the hole
                        const int filCount = 10;
                        for (int k = 0; k < filCount; k++)
                        {
                            float a0 = _time * (2.6f + (k % 3) * 0.7f) + k * (MathF.PI * 2f / filCount);
                            float a1 = a0 + 0.58f;
                            float r0 = holeR * (1.01f + 0.07f * MathF.Sin(_time * 9f + k));
                            float r1 = holeR * (1.08f + 0.08f * MathF.Cos(_time * 11f + k * 1.7f));
                            var p0 = riftPos + (right * MathF.Cos(a0) + up * MathF.Sin(a0)) * r0;
                            var p1 = riftPos + (right * MathF.Cos(a1) + up * MathF.Sin(a1)) * r1;
                            bool cyan = (k % 2) == 0;
                            DrawVolumetricBeam(p0, p1, 0.16f * collapseT,
                                cyan ? new Vector4(0.38f, 0.92f, 1.0f, 0.85f * collapseT)
                                     : new Vector4(0.62f, 0.28f, 1.0f, 0.78f * collapseT));
                        }
                    }

                    // 4. Bright light starting from the center of the ship growing outward flashing as it jumps
                    if (e.RiftPhase >= 2.2f && e.RiftPhase < 3.65f)
                    {
                        float flashT = Math.Clamp((e.RiftPhase - 2.2f) / 1.25f, 0f, 1f);
                        float intensity = flashT < 0.74f ? (flashT / 0.74f) : Math.Clamp(1f - (flashT - 0.74f) / 0.26f, 0f, 1f);
                        float lightR = 0.45f + flashT * flashT * (e.Radius * 3.9f);

                        // Conduit pulling ship into rift
                        if (e.RiftPhase < 3.4f)
                        {
                            DrawVolumetricBeam(ePos, riftPos, 0.45f + intensity * 1.1f,
                                new Vector4(0.65f, 0.94f, 1.0f, intensity * 0.85f));
                        }

                        var flashCore = Matrix4.CreateScale(lightR * 0.68f) * Matrix4.CreateTranslation(ePos);
                        DrawFx(_sphereMesh, flashCore, new Vector4(1.0f, 0.98f, 0.92f, Math.Clamp(intensity * 1.15f, 0f, 1f)), 2f, additive: true);

                        var flashBloom = Matrix4.CreateScale(lightR) * Matrix4.CreateTranslation(ePos);
                        DrawFx(_sphereMesh, flashBloom, new Vector4(0.45f, 0.90f, 1.0f, intensity * 0.72f), 2f, additive: true);
                    }
                }
            }
        }

        // Mining / Weapon / Drone / Sentry Beams
        foreach (var b in s.Beams)
        {
            var fromPos = new Vector3(b.FromX, b.FromY, b.FromZ);
            if (_dronePositions.Count > 0 && (b.Id.StartsWith("drone_atk_") || b.Id.StartsWith("drone_mine_")))
            {
                int lastUnderscore = b.Id.LastIndexOf('_');
                if (lastUnderscore >= 0 && int.TryParse(b.Id[(lastUnderscore + 1)..], out int dIdx))
                    fromPos = _dronePositions[dIdx % _dronePositions.Count];
                else
                    fromPos = _dronePositions[0];
            }
            else if (_wingmanDronePositions.Count > 0 && (b.Id.StartsWith("wm_drone_atk_") || b.Id.StartsWith("wm_drone_mine_")))
            {
                int lastUnderscore = b.Id.LastIndexOf('_');
                if (lastUnderscore >= 0 && int.TryParse(b.Id[(lastUnderscore + 1)..], out int dIdx))
                    fromPos = _wingmanDronePositions[dIdx % _wingmanDronePositions.Count];
                else
                    fromPos = _wingmanDronePositions[0];
            }
            if (b.IsElectric)
            {
                // Crackling multi-segment electric lightning stream (Shield Siphon)
                var toPos = new Vector3(b.ToX, b.ToY, b.ToZ);
                var dir = toPos - fromPos;
                float len = dir.Length;
                if (len > 0.01f)
                {
                    var fwd = dir / len;
                    var up = MathF.Abs(fwd.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                    var right = Vector3.Normalize(Vector3.Cross(fwd, up));
                    var ortho = Vector3.Cross(right, fwd);
                    float alpha = Math.Clamp(b.Ttl * 2.5f, 0.45f, 0.98f);
                    for (int strand = 0; strand < 2; strand++)
                    {
                        const int segs = 10;
                        Vector3 prev = fromPos;
                        for (int si = 1; si <= segs; si++)
                        {
                            float t = si / (float)segs;
                            Vector3 pt = Vector3.Lerp(fromPos, toPos, t);
                            if (si < segs)
                            {
                                float amp = MathF.Sin(t * MathF.PI) * Math.Min(1.6f, len * 0.08f);
                                float phase = _time * 32f + si * 3.7f + strand * 5.1f;
                                pt += right * (MathF.Sin(phase) * amp) + ortho * (MathF.Cos(phase * 1.3f) * amp);
                            }
                            DrawVolumetricBeam(prev, pt, strand == 0 ? b.Width : b.Width * 0.55f,
                                strand == 0 ? new Vector4(b.R, b.G, b.B, alpha) : new Vector4(0.75f, 0.96f, 1.0f, alpha * 0.85f));
                            prev = pt;
                        }
                    }
                }
            }
            else if (b.IsSwirl)
            {
                var toPos = new Vector3(b.ToX, b.ToY, b.ToZ);
                float alpha = Math.Clamp(b.Ttl * 2.5f, 0.45f, 0.96f);
                // Main yellow-orange energy stream
                DrawVolumetricBeam(fromPos, toPos, b.Width, new Vector4(b.R, b.G, b.B, alpha));

                // Smaller swirling pink helical streams wrapping around the main stream
                var dir = toPos - fromPos;
                float len = dir.Length;
                if (len > 0.05f)
                {
                    var fwd = dir / len;
                    var up = MathF.Abs(fwd.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                    var right = Vector3.Normalize(Vector3.Cross(fwd, up));
                    var ortho = Vector3.Cross(right, fwd);
                    float maxAmp = Math.Clamp(len * 0.035f, 0.22f, 0.75f);
                    float swirlW = b.Width * 0.42f;
                    const int segs = 18;
                    for (int strand = 0; strand < 2; strand++)
                    {
                        var swirlCol = strand == 0
                            ? new Vector4(1.0f, 0.28f, 0.72f, alpha * 0.92f)
                            : new Vector4(1.0f, 0.45f, 0.84f, alpha * 0.80f);
                        Vector3 prev = fromPos;
                        for (int si = 1; si <= segs; si++)
                        {
                            float t = si / (float)segs;
                            Vector3 pt = Vector3.Lerp(fromPos, toPos, t);
                            if (si < segs)
                            {
                                float amp = MathF.Sin(t * MathF.PI) * maxAmp;
                                float angle = t * MathF.PI * 6.0f - _time * 8.5f + strand * MathF.PI;
                                pt += right * (MathF.Cos(angle) * amp) + ortho * (MathF.Sin(angle) * amp);
                            }
                            DrawVolumetricBeam(prev, pt, swirlW, swirlCol);
                            prev = pt;
                        }
                    }
                }
            }
            else
            {
                DrawVolumetricBeam(fromPos, new Vector3(b.ToX, b.ToY, b.ToZ),
                    b.Width, new Vector4(b.R, b.G, b.B, Math.Clamp(b.Ttl * 2.5f, 0.35f, 0.95f)));
            }
        }

        // ECM Stunned Enemy Electric Arcs (visual arcs snapping around stunned enemy hulls)
        foreach (var e in s.Entities)
        {
            if (e.Type == EntityType.PirateRat && e.EcmJammedTimer > 0f && !e.IsFinalBossStructure)
            {
                var c = new Vector3(e.X, e.Y, e.Z);
                float r = e.Radius * 1.15f;
                for (int a = 0; a < 3; a++)
                {
                    float ang1 = _time * 9f + a * 2.1f + e.Seed;
                    float ang2 = ang1 + 1.4f;
                    var p1 = c + new Vector3(MathF.Cos(ang1) * r, MathF.Sin(ang1 * 1.7f) * r * 0.6f, MathF.Sin(ang1) * r);
                    var p2 = c + new Vector3(MathF.Cos(ang2) * r, MathF.Sin(ang2 * 1.3f) * r * 0.6f, MathF.Sin(ang2) * r);
                    var mid = (p1 + p2) * 0.5f + new Vector3(MathF.Sin(_time * 40f + a) * 0.45f, MathF.Cos(_time * 35f + a) * 0.45f, 0f);
                    var col = new Vector4(0.35f, 0.90f, 1.0f, 0.85f);
                    DrawVolumetricBeam(p1, mid, 0.09f, col);
                    DrawVolumetricBeam(mid, p2, 0.09f, col);
                }
            }
        }

        // Final Boss Arena: Massive Inescapable Forcefield Dome + Permanent Web/Tackle Tether
        if (s.FinalBossArenaActive)
        {
            var arenaCenter = new Vector3(s.FinalBossCenterX, s.FinalBossCenterY, s.FinalBossCenterZ);
            float distToEdge = Math.Max(0f, s.FinalBossForcefieldRadius - (shipPos - arenaCenter).Length);
            float edgeGlow = distToEdge < 25f ? (1f - distToEdge / 25f) * 0.18f : 0f;
            float ffPulse = 0.08f + 0.03f * MathF.Sin(_time * 2.5f) + edgeGlow;
            DrawFx(_sphereMesh, Matrix4.CreateScale(s.FinalBossForcefieldRadius) * Matrix4.CreateTranslation(arenaCenter),
                new Vector4(0.95f, 0.14f, 0.24f, ffPulse), 0f, additive: true);
            // Web/Tackle beam from Final Boss Structure to player
            DrawVolumetricBeam(arenaCenter, shipPos, 0.20f, new Vector4(1.0f, 0.22f, 0.18f, 0.35f + 0.12f * MathF.Sin(_time * 8f)));
        }

        // Guided Missile Salvos with Curving Exhaust Trails
        foreach (var ms in s.Missiles)
        {
            float tHead = Math.Clamp(ms.Age / Math.Max(0.05f, ms.FlightDuration), 0f, 1f);
            float tTail = Math.Max(0f, tHead - 0.36f);
            var p0 = new Vector3(ms.StartX, ms.StartY, ms.StartZ);
            var p1 = new Vector3(ms.CtrlX, ms.CtrlY, ms.CtrlZ);
            var p2 = new Vector3(ms.EndX, ms.EndY, ms.EndZ);
            const int segs = 5;
            Vector3 prev = EvalQuadBezier(p0, p1, p2, tTail);
            for (int k = 1; k <= segs; k++)
            {
                float frac = k / (float)segs;
                float tk = tTail + (tHead - tTail) * frac;
                Vector3 cur = EvalQuadBezier(p0, p1, p2, tk);
                float segAlpha = frac * frac * 0.85f;
                float segWidth = 0.05f + frac * 0.13f;
                DrawVolumetricBeam(prev, cur, segWidth, new Vector4(ms.R, ms.G, ms.B, segAlpha));
                prev = cur;
            }
            // Bright warhead core at missile tip
            var tipModel = Matrix4.CreateScale(0.24f) * Matrix4.CreateTranslation(prev);
            DrawFx(_sphereMesh, tipModel, new Vector4(1.0f, 0.92f, 0.72f, 0.95f), 2f, additive: true);
        }

        // Arcade Explosions (hot flash core + fireball + dual expanding shockwave rings)
        foreach (var ex in s.Explosions)
        {
            float t = Math.Clamp(ex.Age / Math.Max(0.1f, ex.MaxAge), 0f, 1f);
            float r = ex.Radius * (0.28f + t * 1.55f);
            float a = (1f - t) * (1f - t);
            var pos = new Vector3(ex.X, ex.Y, ex.Z);

            // Outer glowing fireball
            var model = Matrix4.CreateScale(r) * Matrix4.CreateTranslation(pos);
            DrawFx(_sphereMesh, model, new Vector4(ex.R, ex.G, ex.B, a * 0.95f), 2f, additive: true);

            // White-hot arcade core flash in early frames
            if (t < 0.35f)
            {
                float coreT = 1f - t / 0.35f;
                var coreModel = Matrix4.CreateScale(ex.Radius * (0.45f + t * 1.2f)) * Matrix4.CreateTranslation(pos);
                DrawFx(_sphereMesh, coreModel, new Vector4(1.0f, 0.96f, 0.82f, coreT), 2f, additive: true);
            }

            // Dual expanding neon shockwave rings
            float ringR1 = ex.Radius * (0.4f + t * 3.4f);
            DrawTacticalRing(pos, ringR1, new Vector4(MathF.Min(1f, ex.R + 0.35f), MathF.Min(1f, ex.G + 0.25f), MathF.Min(1f, ex.B + 0.2f), a * 0.95f), 2.8f);
            float ringR2 = ex.Radius * (0.2f + t * 2.2f);
            DrawTacticalRing(pos, ringR2, new Vector4(1.0f, 0.92f, 0.65f, a * 0.75f), 1.8f);
        }

        // Arcade Beam Muzzle & Impact Flashes
        if (!hideEntitiesInHyperspace)
        {
            foreach (var b in s.Beams)
            {
                float pulse = 0.75f + 0.25f * MathF.Sin(_time * 42f + b.ToX);
                float hitScale = (b.IsMining ? 0.55f : 0.72f) * pulse;
                var hitPos = new Vector3(b.ToX, b.ToY, b.ToZ) + entityOffset;
                var hitModel = Matrix4.CreateScale(hitScale) * Matrix4.CreateTranslation(hitPos);
                DrawFx(_sphereMesh, hitModel, new Vector4(MathF.Min(1f, b.R + 0.35f), MathF.Min(1f, b.G + 0.35f), MathF.Min(1f, b.B + 0.35f), 0.85f), 2f, additive: true);

                if (!b.IsMining)
                {
                    var muzzlePos = new Vector3(b.FromX, b.FromY, b.FromZ) + entityOffset;
                    var muzzleModel = Matrix4.CreateScale(0.36f * pulse) * Matrix4.CreateTranslation(muzzlePos);
                    DrawFx(_sphereMesh, muzzleModel, new Vector4(1.0f, 0.95f, 0.78f, 0.80f), 2f, additive: true);
                }
            }
        }

        // Double-Click Move-To-Point Effect (immediate burst ping + active destination marker)
        if (!hideEntitiesInHyperspace && (s.MovePingAge >= 0f || s.FlightMode == FlightMode.MoveToPoint))
        {
            var wpPos = new Vector3(s.MoveTargetX, s.ShipY, s.MoveTargetZ) + entityOffset;
            if (s.MovePingAge >= 0f)
            {
                float t = Math.Clamp(s.MovePingAge / 1.25f, 0f, 1f);
                float a = (1f - t) * (1f - t);
                // Fast expanding outer cyan ping ring
                DrawTacticalRing(wpPos, 0.6f + t * 5.8f, new Vector4(0.24f, 0.86f, 1.0f, a * 0.95f), 2.6f);
                // Secondary warm-orange inner ring
                DrawTacticalRing(wpPos, 0.3f + t * 3.4f, new Vector4(0.98f, 0.62f, 0.18f, a * 0.85f), 2.0f);
                // Immediate bright core flash on click
                if (t < 0.45f)
                {
                    float coreA = 1f - t / 0.45f;
                    var flashModel = Matrix4.CreateScale(0.45f + t * 1.1f) * Matrix4.CreateTranslation(wpPos);
                    DrawFx(_sphereMesh, flashModel, new Vector4(0.45f, 0.94f, 1.0f, coreA * 0.90f), 2f, additive: true);
                }
            }
            if (s.FlightMode == FlightMode.MoveToPoint)
            {
                float pulse = 0.85f + 0.15f * MathF.Sin(_time * 6f);
                DrawTacticalRing(wpPos, 1.35f * pulse, new Vector4(0.24f, 0.86f, 1.0f, 0.72f), 2.0f);
                var pipModel = Matrix4.CreateScale(0.28f * pulse) * Matrix4.CreateTranslation(wpPos);
                DrawFx(_sphereMesh, pipModel, new Vector4(0.98f, 0.65f, 0.20f, 0.90f), 2f, additive: true);
            }
        }

        // 3D GPU Particles (mining sparks, glowing ore shards, engine exhaust trails, explosion embers)
        _particles.Render(_particleProg, ref _viewProj);
    }

    private static Vector3 EvalQuadBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
    {
        float u = 1f - t;
        return u * u * p0 + 2f * u * t * p1 + t * t * p2;
    }

    private void DrawTacticalRing(Vector3 center, float radius, Vector4 color, float lineWidth)
    {
        var model = Matrix4.CreateScale(radius, 1f, radius) * Matrix4.CreateTranslation(center);
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        GL.DepthMask(false);
        GL.LineWidth(lineWidth);
        GL.UseProgram(_fxProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_fxProg, "uModel"), false, ref model);
        GL.UniformMatrix4(GL.GetUniformLocation(_fxProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_fxProg, "uCamPos"), _camPos);
        GL.Uniform4(GL.GetUniformLocation(_fxProg, "uFxColor"), color);
        GL.Uniform1(GL.GetUniformLocation(_fxProg, "uTime"), _time);
        GL.Uniform1(GL.GetUniformLocation(_fxProg, "uMode"), 4f);
        GL.BindVertexArray(_ringLoopVao);
        GL.DrawArrays(PrimitiveType.LineLoop, 0, RingLoopSegments);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);
    }

    private void DrawVolumetricBeam(Vector3 from, Vector3 to, float width, Vector4 color)
    {
        var dir = to - from;
        float len = dir.Length;
        if (len < 0.05f) return;
        dir /= len;

        var up = MathF.Abs(dir.Y) < 0.92f ? Vector3.UnitY : Vector3.UnitX;
        var sideA = Vector3.Cross(dir, up).Normalized() * width;
        var sideB = Vector3.Cross(dir, sideA).Normalized() * width;

        var v = _beamScratch;
        int idx = 0;
        void Put(Vector3 p, Vector2 uv)
        {
            v[idx++] = p.X; v[idx++] = p.Y; v[idx++] = p.Z;
            v[idx++] = 0f; v[idx++] = 1f; v[idx++] = 0f;
            v[idx++] = uv.X; v[idx++] = uv.Y;
            v[idx++] = 3f;
        }
        void Ribbon(Vector3 s)
        {
            Put(from - s, new Vector2(0, 0)); Put(from + s, new Vector2(1, 0)); Put(to + s, new Vector2(1, 1));
            Put(from - s, new Vector2(0, 0)); Put(to + s, new Vector2(1, 1));   Put(to - s, new Vector2(0, 1));
        }
        Ribbon(sideA);
        Ribbon(sideB);

        GL.BindBuffer(BufferTarget.ArrayBuffer, _beamVbo);
        GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, v.Length * sizeof(float), v);

        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        GL.DepthMask(false);
        var identity = Matrix4.Identity;
        GL.UseProgram(_fxProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_fxProg, "uModel"), false, ref identity);
        GL.UniformMatrix4(GL.GetUniformLocation(_fxProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_fxProg, "uCamPos"), _camPos);
        GL.Uniform4(GL.GetUniformLocation(_fxProg, "uFxColor"), color);
        GL.Uniform1(GL.GetUniformLocation(_fxProg, "uTime"), _time);
        GL.Uniform1(GL.GetUniformLocation(_fxProg, "uMode"), 3f);
        GL.BindVertexArray(_beamVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 12);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);
    }

    private void DrawPbr(GpuMesh mesh, Matrix4 model, Vector3 baseCol, Vector3 accentCol, float metallic, float roughness,
        bool isAsteroid, float hitFlash, float cloakAlpha, Vector3 nebulaCol, Vector3 sunDir)
    {
        GL.UseProgram(_pbrProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_pbrProg, "uModel"), false, ref model);
        GL.UniformMatrix4(GL.GetUniformLocation(_pbrProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_pbrProg, "uCamPos"), _camPos);
        GL.Uniform3(GL.GetUniformLocation(_pbrProg, "uSunDir"), sunDir);
        GL.Uniform3(GL.GetUniformLocation(_pbrProg, "uNebulaColor"), nebulaCol);
        GL.Uniform3(GL.GetUniformLocation(_pbrProg, "uBaseColor"), baseCol);
        GL.Uniform3(GL.GetUniformLocation(_pbrProg, "uAccentColor"), accentCol);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uMetallic"), metallic);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uRoughness"), roughness);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uIsAsteroid"), isAsteroid ? 1f : 0f);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uHitFlash"), hitFlash);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uCloakAlpha"), cloakAlpha);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uTime"), _time);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uShadowCount"), _shadowSphereCount);
        for (int i = 0; i < _shadowSphereCount; i++)
            GL.Uniform4(GL.GetUniformLocation(_pbrProg, $"uShadowSpheres[{i}]"), _shadowSpheres[i]);

        // Bind 1024x1024 procedural PBR texture set (16x anisotropic filtering)
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, isAsteroid ? _textures.RockAlbedo : _textures.HullAlbedo);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uAlbedoTex"), 0);

        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, isAsteroid ? _textures.RockNormal : _textures.HullNormal);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uNormalTex"), 1);

        GL.ActiveTexture(TextureUnit.Texture2);
        GL.BindTexture(TextureTarget.Texture2D, isAsteroid ? _textures.RockRma : _textures.HullRma);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uRmaTex"), 2);

        GL.ActiveTexture(TextureUnit.Texture3);
        GL.BindTexture(TextureTarget.Texture2D, _textures.HullEmissive);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uEmissiveTex"), 3);

        GL.ActiveTexture(TextureUnit.Texture4);
        GL.BindTexture(TextureTarget.Texture2D, _shadowDepthTex);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uShadowMap"), 4);
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uShadowMapEnabled"), _shadowMapActive ? 1 : 0);
        GL.UniformMatrix4(GL.GetUniformLocation(_pbrProg, "uLightViewProj"), false, ref _lightViewProj);

        // Upload up to 8 real-time dynamic point lights
        int lc = _particles.ActiveLightCount;
        GL.Uniform1(GL.GetUniformLocation(_pbrProg, "uLightCount"), lc);
        for (int i = 0; i < lc; i++)
        {
            GL.Uniform4(GL.GetUniformLocation(_pbrProg, $"uLightPosRadius[{i}]"), _particles.LightPosRadius[i]);
            GL.Uniform4(GL.GetUniformLocation(_pbrProg, $"uLightColorIntensity[{i}]"), _particles.LightColorIntensity[i]);
        }

        DrawMesh(mesh);
    }

    private void DrawFx(GpuMesh mesh, Matrix4 model, Vector4 color, float mode, bool additive)
    {
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, additive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha);
        GL.DepthMask(false);
        GL.UseProgram(_fxProg);
        GL.UniformMatrix4(GL.GetUniformLocation(_fxProg, "uModel"), false, ref model);
        GL.UniformMatrix4(GL.GetUniformLocation(_fxProg, "uViewProj"), false, ref _viewProj);
        GL.Uniform3(GL.GetUniformLocation(_fxProg, "uCamPos"), _camPos);
        GL.Uniform4(GL.GetUniformLocation(_fxProg, "uFxColor"), color);
        GL.Uniform1(GL.GetUniformLocation(_fxProg, "uTime"), _time);
        GL.Uniform1(GL.GetUniformLocation(_fxProg, "uMode"), mode);
        DrawMesh(mesh);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);
    }

    private void ProjectEntity(SpaceEntity e, GameState s, Vector3 offset)
    {
        float ex = e.X + offset.X, ey = e.Y + offset.Y, ez = e.Z + offset.Z;
        var clip = new Vector4(ex, ey, ez, 1f) * _viewProj;
        bool visible = clip.W > 0.1f;
        float sx = 0f, sy = 0f, screenRadius = 0f;
        if (visible)
        {
            float ndcX = clip.X / clip.W;
            float ndcY = clip.Y / clip.W;
            visible = ndcX >= -1.1f && ndcX <= 1.1f && ndcY >= -1.1f && ndcY <= 1.1f;
            sx = (ndcX * 0.5f + 0.5f) * _fbWidth;
            sy = (1f - (ndcY * 0.5f + 0.5f)) * _fbHeight;
            float worldR = MathF.Max(1.0f, e.Radius);
            screenRadius = (worldR * _proj.M22 * (_fbHeight * 0.5f)) / clip.W;
        }
        float dist = Voidforge.Engine.GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, ex, ey, ez);
        ProjectedEntities.Add(new ProjectedEntity(e.Id, sx, sy, visible, dist, screenRadius));
    }

    private static void DrawMesh(GpuMesh m)
    {
        GL.BindVertexArray(m.Vao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, m.VertexCount);
    }

    private static GpuMesh UploadMesh(MeshData data)
    {
        int vao = GL.GenVertexArray();
        int vbo = GL.GenBuffer();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, data.Vertices.Length * sizeof(float), data.Vertices, BufferUsageHint.StaticDraw);
        SetupPbrVertexLayout();
        GL.BindVertexArray(0);
        return new GpuMesh(vao, vbo, data.VertexCount);
    }

    private static void SetupPbrVertexLayout()
    {
        int stride = 9 * sizeof(float);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, 6 * sizeof(float));
        GL.EnableVertexAttribArray(3);
        GL.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, 8 * sizeof(float));
    }

    private static int CreateHdrTex(int w, int h)
    {
        int tex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, tex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba16f, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return tex;
    }

    private static int CreateProgram(string vsSrc, string fsSrc)
    {
        int vs = CompileShader(ShaderType.VertexShader, vsSrc);
        int fs = CompileShader(ShaderType.FragmentShader, fsSrc);
        int prog = GL.CreateProgram();
        GL.AttachShader(prog, vs);
        GL.AttachShader(prog, fs);
        GL.LinkProgram(prog);
        GL.GetProgram(prog, GetProgramParameterName.LinkStatus, out int ok);
        if (ok == 0) throw new Exception("Shader link failed: " + GL.GetProgramInfoLog(prog));
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        return prog;
    }

    private static int CompileShader(ShaderType type, string src)
    {
        int s = GL.CreateShader(type);
        GL.ShaderSource(s, src);
        GL.CompileShader(s);
        GL.GetShader(s, ShaderParameter.CompileStatus, out int ok);
        if (ok == 0) throw new Exception($"{type} compile failed: " + GL.GetShaderInfoLog(s));
        return s;
    }

    private void ReleaseFbos()
    {
        if (_msaaFbo != 0) { GL.DeleteFramebuffer(_msaaFbo); _msaaFbo = 0; }
        if (_msaaColorRbo != 0) { GL.DeleteRenderbuffer(_msaaColorRbo); _msaaColorRbo = 0; }
        if (_msaaDepthRbo != 0) { GL.DeleteRenderbuffer(_msaaDepthRbo); _msaaDepthRbo = 0; }
        if (_hdrFbo != 0) { GL.DeleteFramebuffer(_hdrFbo); _hdrFbo = 0; }
        if (_hdrColorTex != 0) { GL.DeleteTexture(_hdrColorTex); _hdrColorTex = 0; }
        if (_hdrDepthTex != 0) { GL.DeleteTexture(_hdrDepthTex); _hdrDepthTex = 0; }
        for (int i = 0; i < 2; i++)
        {
            if (_bloomFbo[i] != 0) { GL.DeleteFramebuffer(_bloomFbo[i]); _bloomFbo[i] = 0; }
            if (_bloomTex[i] != 0) { GL.DeleteTexture(_bloomTex[i]); _bloomTex[i] = 0; }
        }
    }

    private void RenderShadowPass(GameState s, Vector3 shipPos, Vector3 sunDir, Vector3 entityOffset, bool inDockyard, bool hideEntities)
    {
        if (inDockyard || hideEntities || _shadowFbo == 0)
        {
            _shadowMapActive = false;
            return;
        }
        _shadowMapActive = true;

        var lightPos = shipPos + sunDir * 110f;
        var lightUp = MathF.Abs(sunDir.Y) > 0.92f ? Vector3.UnitZ : Vector3.UnitY;
        var lightView = Matrix4.LookAt(lightPos, shipPos, lightUp);
        var lightProj = Matrix4.CreateOrthographicOffCenter(-58f, 58f, -58f, 58f, 1f, 230f);
        _lightViewProj = lightView * lightProj;

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFbo);
        GL.Viewport(0, 0, ShadowMapSize, ShadowMapSize);
        GL.Clear(ClearBufferMask.DepthBufferBit);
        GL.Enable(EnableCap.DepthTest);
        GL.DepthMask(true);
        GL.UseProgram(_shadowProg);
        int uLvp = GL.GetUniformLocation(_shadowProg, "uLightViewProj");
        int uMod = GL.GetUniformLocation(_shadowProg, "uModel");
        GL.UniformMatrix4(uLvp, false, ref _lightViewProj);

        void DrawShadowCaster(GpuMesh mesh, Matrix4 model)
        {
            GL.UniformMatrix4(uMod, false, ref model);
            DrawMesh(mesh);
        }

        // Player ship
        int shipIdx = Math.Clamp(s.ActiveShip.HullShapeId, 0, _shipMeshes.Length - 1);
        float shipScale = shipIdx switch { 0 => 0.95f, 1 => 1.05f, 2 => 1.25f, 3 => 1.35f, 4 => 1.55f, 5 => 1.75f, 6 => 1.95f, 7 => 2.15f, 8 => 2.45f, _ => 2.85f };
        var playerMat = Matrix4.CreateScale(shipScale) * Matrix4.CreateRotationZ(s.ShipRoll) * Matrix4.CreateRotationY(s.ShipYaw) * Matrix4.CreateTranslation(shipPos);
        DrawShadowCaster(_shipMeshes[shipIdx], playerMat);

        // Nearby entities within shadow frustum
        foreach (var e in s.Entities)
        {
            var pos = new Vector3(e.X, e.Y, e.Z) + entityOffset;
            if ((pos - shipPos).LengthSquared > 75f * 75f) continue;
            if (e.Type is EntityType.Asteroid or EntityType.MoonNode)
            {
                int v = Math.Abs((int)(e.Seed * 13f)) % _asteroidMeshes.Length;
                var m = Matrix4.CreateScale(e.Radius) * Matrix4.CreateRotationY(_time * 0.08f + e.Seed) * Matrix4.CreateTranslation(pos);
                DrawShadowCaster(_asteroidMeshes[v], m);
            }
            else if (e.Type == EntityType.Station)
            {
                var m = Matrix4.CreateScale(e.Radius * 0.85f) * Matrix4.CreateTranslation(pos);
                DrawShadowCaster(_citadelMesh, m);
            }
            else if (e.Type == EntityType.Stargate)
            {
                var m = Matrix4.CreateScale(e.Radius * 0.92f) * Matrix4.CreateTranslation(pos);
                DrawShadowCaster(_stargateMesh, m);
            }
            else if (e.Type is EntityType.PirateRat or EntityType.NpcMiner or EntityType.NpcAlly or EntityType.NpcTraffic)
            {
                int mIdx = Math.Clamp(e.ShipShapeId, 0, _shipMeshes.Length - 1);
                var m = Matrix4.CreateScale(e.Radius * 0.62f) * Matrix4.CreateTranslation(pos);
                DrawShadowCaster(_shipMeshes[mIdx], m);
            }
        }

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    public void Dispose()
    {
        ReleaseFbos();
        if (_shadowFbo != 0) { GL.DeleteFramebuffer(_shadowFbo); _shadowFbo = 0; }
        if (_shadowDepthTex != 0) { GL.DeleteTexture(_shadowDepthTex); _shadowDepthTex = 0; }
        _textures.Dispose();
        _particles.Dispose();
        if (_ringLoopVao != 0) { GL.DeleteVertexArray(_ringLoopVao); _ringLoopVao = 0; }
        if (_ringLoopVbo != 0) { GL.DeleteBuffer(_ringLoopVbo); _ringLoopVbo = 0; }
        GL.DeleteProgram(_skyboxProg);
        GL.DeleteProgram(_pbrProg);
        GL.DeleteProgram(_shadowProg);
        GL.DeleteProgram(_planetProg);
        GL.DeleteProgram(_ringProg);
        GL.DeleteProgram(_fxProg);
        GL.DeleteProgram(_dustProg);
        GL.DeleteProgram(_particleProg);
        GL.DeleteProgram(_bloomExtractProg);
        GL.DeleteProgram(_blurProg);
        GL.DeleteProgram(_compositeProg);
    }
}
