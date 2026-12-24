using System;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using Voidforge.Model;

namespace Voidforge.Render;

/// <summary>
/// High-performance 3D GPU particle system (up to 4096 live particles) + dynamic point lights
/// for mining sparks, glowing ore shards, engine exhaust trails, weapon impacts, and explosions.
/// </summary>
public sealed class ParticleSystem : IDisposable
{
    private const int MaxParticles = 4096;

    private struct Particle
    {
        public Vector3 Pos;
        public Vector3 Vel;
        public Vector3 Color;
        public float Size;
        public float Age;
        public float MaxAge;
        public float Drag;
    }

    private readonly Particle[] _particles = new Particle[MaxParticles];
    private readonly float[] _gpuBuffer = new float[MaxParticles * 8]; // pos(3), size(1), color(3), alpha(1)
    private int _aliveCount;
    private int _vao, _vbo;
    private readonly Random _rng = new();

    // Up to 8 real-time dynamic point lights for PBR shaders
    public Vector4[] LightPosRadius { get; } = new Vector4[8]; // xyz=pos, w=radius
    public Vector4[] LightColorIntensity { get; } = new Vector4[8]; // rgb=color, w=intensity
    public int ActiveLightCount { get; private set; }

    public void Initialize()
    {
        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, _gpuBuffer.Length * sizeof(float), IntPtr.Zero, BufferUsageHint.StreamDraw);
        int stride = 8 * sizeof(float);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, stride, 4 * sizeof(float));
        GL.BindVertexArray(0);
    }

    public void Emit(Vector3 pos, Vector3 vel, Vector3 color, float size, float maxAge, float drag = 0.96f)
    {
        if (_aliveCount >= MaxParticles) return;
        _particles[_aliveCount++] = new Particle
        {
            Pos = pos,
            Vel = vel,
            Color = color,
            Size = size,
            Age = 0f,
            MaxAge = maxAge,
            Drag = drag
        };
    }

    public void EmitExplosion(Vector3 pos, float radius, Vector3 tint)
    {
        // Bright arcade flash core + fiery embers + fast shockwave sparks
        for (int i = 0; i < 110; i++)
        {
            var dir = RandomUnitVec();
            bool shockRing = i >= 80;
            if (shockRing) dir = new Vector3(dir.X, dir.Y * 0.12f, dir.Z).Normalized();
            float spd = (shockRing ? 12f + (float)_rng.NextDouble() * 14f : 4.0f + (float)_rng.NextDouble() * 16f) * Math.Clamp(radius * 0.48f, 0.8f, 2.6f);
            bool hotCore = i < 28;
            var col = hotCore
                ? new Vector3(1.0f, 0.95f, 0.75f)
                : (shockRing ? new Vector3(MathF.Min(1f, tint.X + 0.35f), MathF.Min(1f, tint.Y + 0.35f), MathF.Min(1f, tint.Z + 0.35f)) : tint * (0.9f + (float)_rng.NextDouble() * 0.4f));
            Emit(pos + dir * (radius * 0.25f), dir * spd, col,
                hotCore ? 2.1f + (float)_rng.NextDouble() * 1.5f : (shockRing ? 1.1f + (float)_rng.NextDouble() * 0.8f : 0.85f + (float)_rng.NextDouble() * 1.2f),
                0.45f + (float)_rng.NextDouble() * 1.2f, shockRing ? 0.89f : 0.92f);
        }
    }

    public void UpdateAndGatherLights(GameState s, float dt)
    {
        // 1. Engine trail particles behind player ship
        if (s.FlightMode != FlightMode.Docked && s.ShipSpeedMs > 12f)
        {
            var forward = new Vector3(MathF.Sin(s.ShipYaw), 0f, MathF.Cos(s.ShipYaw));
            var tailPos = new Vector3(s.ShipX, s.ShipY, s.ShipZ) - forward * 1.9f;
            int count = s.FlightMode == FlightMode.Warping ? 6 : 2;
            for (int i = 0; i < count; i++)
            {
                var jitter = RandomUnitVec() * 0.28f;
                var col = s.FlightMode == FlightMode.Warping
                    ? new Vector3(0.32f, 0.78f, 1.0f)
                    : new Vector3(1.0f, 0.56f, 0.16f);
                Emit(tailPos + jitter, -forward * (4f + (float)_rng.NextDouble() * 4f) + jitter * 1.5f,
                    col, s.FlightMode == FlightMode.Warping ? 1.3f : 0.75f, 0.38f + (float)_rng.NextDouble() * 0.28f, 0.90f);
            }
        }

        // 2. Mining & weapon impact sparks at beam endpoints
        foreach (var b in s.Beams)
        {
            var hitPos = new Vector3(b.ToX, b.ToY, b.ToZ);
            int sparks = b.IsMining ? 4 : 6;
            for (int i = 0; i < sparks; i++)
            {
                var dir = RandomUnitVec();
                float spd = b.IsMining ? 2.8f + (float)_rng.NextDouble() * 5.5f : 6.5f + (float)_rng.NextDouble() * 11f;
                Emit(hitPos + dir * 0.35f, dir * spd, new Vector3(MathF.Min(1f, b.R * 1.35f), MathF.Min(1f, b.G * 1.25f), MathF.Min(1f, b.B * 1.25f)),
                    b.IsMining ? 0.8f : 1.1f, 0.35f + (float)_rng.NextDouble() * 0.50f, 0.92f);
            }
        }

        // 3. Explosion ember showers for newly created explosions
        foreach (var ex in s.Explosions)
        {
            if (ex.Age < dt * 1.5f)
                EmitExplosion(new Vector3(ex.X, ex.Y, ex.Z), ex.Radius, new Vector3(ex.R, ex.G, ex.B));
        }

        // 4. Integrate all live particles
        int writeIdx = 0;
        for (int i = 0; i < _aliveCount; i++)
        {
            var p = _particles[i];
            p.Age += dt;
            if (p.Age >= p.MaxAge) continue;

            p.Pos += p.Vel * dt;
            float dragFactor = MathF.Pow(p.Drag, dt * 60f);
            p.Vel *= dragFactor;
            _particles[writeIdx] = p;

            float life = 1f - (p.Age / p.MaxAge);
            int b = writeIdx * 8;
            _gpuBuffer[b + 0] = p.Pos.X;
            _gpuBuffer[b + 1] = p.Pos.Y;
            _gpuBuffer[b + 2] = p.Pos.Z;
            _gpuBuffer[b + 3] = p.Size * (0.4f + life * 0.85f);
            _gpuBuffer[b + 4] = p.Color.X;
            _gpuBuffer[b + 5] = p.Color.Y;
            _gpuBuffer[b + 6] = p.Color.Z;
            _gpuBuffer[b + 7] = life * life;
            writeIdx++;
        }
        _aliveCount = writeIdx;

        // 5. Gather up to 8 dynamic point lights for PBR hull & asteroid illumination
        ActiveLightCount = 0;
        void AddLight(Vector3 pos, float radius, Vector3 col, float intensity)
        {
            if (ActiveLightCount >= 8) return;
            LightPosRadius[ActiveLightCount] = new Vector4(pos, radius);
            LightColorIntensity[ActiveLightCount] = new Vector4(col, intensity);
            ActiveLightCount++;
        }

        // Player ship engine warm orange glow
        if (s.FlightMode != FlightMode.Docked)
        {
            var fwd = new Vector3(MathF.Sin(s.ShipYaw), 0f, MathF.Cos(s.ShipYaw));
            AddLight(new Vector3(s.ShipX, s.ShipY, s.ShipZ) - fwd * 2.4f, 18f,
                s.FlightMode == FlightMode.Warping ? new Vector3(0.3f, 0.78f, 1.0f) : new Vector3(1.0f, 0.52f, 0.14f),
                s.FlightMode == FlightMode.Warping ? 5.5f : 2.2f);
        }

        // Active explosions cast massive dynamic point light!
        foreach (var ex in s.Explosions)
        {
            float t = 1f - Math.Clamp(ex.Age / Math.Max(0.1f, ex.MaxAge), 0f, 1f);
            AddLight(new Vector3(ex.X, ex.Y, ex.Z), 38f, new Vector3(ex.R, ex.G, ex.B), t * t * 9.0f);
        }

        // Mining / weapon beam contact points cast local glow onto asteroids & hulls!
        foreach (var b in s.Beams)
        {
            AddLight(new Vector3(b.ToX, b.ToY, b.ToZ), 16f, new Vector3(b.R, b.G, b.B), b.IsMining ? 3.2f : 4.2f);
        }
    }

    public void Render(int shaderProg, ref Matrix4 viewProj)
    {
        if (_aliveCount == 0) return;
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, _aliveCount * 8 * sizeof(float), _gpuBuffer);

        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        GL.DepthMask(false);
        GL.UseProgram(shaderProg);
        GL.UniformMatrix4(GL.GetUniformLocation(shaderProg, "uViewProj"), false, ref viewProj);
        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.Points, 0, _aliveCount);
        GL.DepthMask(true);
        GL.Disable(EnableCap.Blend);
        GL.BindVertexArray(0);
    }

    private Vector3 RandomUnitVec()
    {
        float z = (float)_rng.NextDouble() * 2f - 1f;
        float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
        float r = MathF.Sqrt(Math.Max(0f, 1f - z * z));
        return new Vector3(r * MathF.Cos(a), z, r * MathF.Sin(a));
    }

    public void Dispose()
    {
        if (_vbo != 0) GL.DeleteBuffer(_vbo);
        if (_vao != 0) GL.DeleteVertexArray(_vao);
    }
}
