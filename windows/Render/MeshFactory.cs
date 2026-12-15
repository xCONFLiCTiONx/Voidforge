using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace Voidforge.Render;

/// <summary>
/// Interleaved vertex format: pos(3), normal(3), uv(2), matId(1) = 9 floats per vertex.
/// matId: 0=primary hull, 1=dark armor/trim, 2=emissive accent/windows, 3=engine glow, 4=ore vein
/// </summary>
public sealed class MeshData
{
    public float[] Vertices { get; }
    public int VertexCount => Vertices.Length / 9;

    public MeshData(float[] vertices)
    {
        Vertices = vertices;
    }
}

public static class MeshFactory
{
    private sealed class MeshBuilder
    {
        private readonly List<float> _verts = new();

        public void AddTri(Vector3 a, Vector3 b, Vector3 c, float matId = 0f, Vector2? uva = null, Vector2? uvb = null, Vector2? uvc = null)
        {
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared < 1e-10f) return;
            n.Normalize();
            Push(a, n, uva ?? new Vector2(a.X, a.Z), matId);
            Push(b, n, uvb ?? new Vector2(b.X, b.Z), matId);
            Push(c, n, uvc ?? new Vector2(c.X, c.Z), matId);
        }

        public void AddTriSmooth(Vector3 a, Vector3 na, Vector3 b, Vector3 nb, Vector3 c, Vector3 nc, float matId = 0f,
            Vector2? uva = null, Vector2? uvb = null, Vector2? uvc = null)
        {
            Push(a, na.Normalized(), uva ?? new Vector2(a.X, a.Z), matId);
            Push(b, nb.Normalized(), uvb ?? new Vector2(b.X, b.Z), matId);
            Push(c, nc.Normalized(), uvc ?? new Vector2(c.X, c.Z), matId);
        }

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float matId = 0f)
        {
            AddTri(a, b, c, matId, new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1));
            AddTri(a, c, d, matId, new Vector2(0, 0), new Vector2(1, 1), new Vector2(0, 1));
        }

        public void Push(Vector3 p, Vector3 n, Vector2 uv, float matId)
        {
            _verts.Add(p.X); _verts.Add(p.Y); _verts.Add(p.Z);
            _verts.Add(n.X); _verts.Add(n.Y); _verts.Add(n.Z);
            _verts.Add(uv.X); _verts.Add(uv.Y);
            _verts.Add(matId);
        }

        public void AddBox(Vector3 center, Vector3 half, float matId = 0f, float yaw = 0f, float pitch = 0f, float roll = 0f)
        {
            var rot = Matrix3.CreateRotationY(yaw) * Matrix3.CreateRotationX(pitch) * Matrix3.CreateRotationZ(roll);
            Vector3 P(float x, float y, float z) => center + rot * new Vector3(x * half.X, y * half.Y, z * half.Z);

            var v000 = P(-1, -1, -1); var v100 = P(1, -1, -1);
            var v110 = P(1, 1, -1);   var v010 = P(-1, 1, -1);
            var v001 = P(-1, -1, 1);  var v101 = P(1, -1, 1);
            var v111 = P(1, 1, 1);    var v011 = P(-1, 1, 1);

            AddQuad(v001, v101, v111, v011, matId); // +Z
            AddQuad(v100, v000, v010, v110, matId); // -Z
            AddQuad(v011, v111, v110, v010, matId); // +Y
            AddQuad(v000, v100, v101, v001, matId); // -Y
            AddQuad(v101, v100, v110, v111, matId); // +X
            AddQuad(v000, v001, v011, v010, matId); // -X
        }

        public void AddTaperedFuselage(List<(float z, float rx, float ry, float yOff)> stations, int radialSegs = 20, float matId = 0f)
        {
            for (int i = 0; i < stations.Count - 1; i++)
            {
                var s0 = stations[i];
                var s1 = stations[i + 1];
                for (int j = 0; j < radialSegs; j++)
                {
                    float a0 = (j / (float)radialSegs) * MathF.PI * 2f;
                    float a1 = ((j + 1) / (float)radialSegs) * MathF.PI * 2f;
                    float c0 = MathF.Cos(a0), sn0 = MathF.Sin(a0);
                    float c1 = MathF.Cos(a1), sn1 = MathF.Sin(a1);

                    // Superellipse shaping for crisp faceted sci-fi hull cross-section
                    float sx0 = MathF.Sign(c0) * MathF.Pow(MathF.Abs(c0), 0.78f);
                    float sy0 = MathF.Sign(sn0) * MathF.Pow(MathF.Abs(sn0), 0.78f);
                    float sx1 = MathF.Sign(c1) * MathF.Pow(MathF.Abs(c1), 0.78f);
                    float sy1 = MathF.Sign(sn1) * MathF.Pow(MathF.Abs(sn1), 0.78f);

                    var p00 = new Vector3(sx0 * s0.rx, s0.yOff + sy0 * s0.ry, s0.z);
                    var p10 = new Vector3(sx1 * s0.rx, s0.yOff + sy1 * s0.ry, s0.z);
                    var p11 = new Vector3(sx1 * s1.rx, s1.yOff + sy1 * s1.ry, s1.z);
                    var p01 = new Vector3(sx0 * s1.rx, s1.yOff + sy0 * s1.ry, s1.z);

                    var n00 = new Vector3(c0 / Math.Max(0.1f, s0.rx), sn0 / Math.Max(0.1f, s0.ry), 0.08f).Normalized();
                    var n10 = new Vector3(c1 / Math.Max(0.1f, s0.rx), sn1 / Math.Max(0.1f, s0.ry), 0.08f).Normalized();
                    var n11 = new Vector3(c1 / Math.Max(0.1f, s1.rx), sn1 / Math.Max(0.1f, s1.ry), 0.08f).Normalized();
                    var n01 = new Vector3(c0 / Math.Max(0.1f, s1.rx), sn0 / Math.Max(0.1f, s1.ry), 0.08f).Normalized();

                    float u0 = j / (float)radialSegs;
                    float u1 = (j + 1) / (float)radialSegs;
                    float v0 = i / (float)(stations.Count - 1);
                    float v1 = (i + 1) / (float)(stations.Count - 1);

                    AddTriSmooth(p00, n00, p10, n10, p11, n11, matId, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1));
                    AddTriSmooth(p00, n00, p11, n11, p01, n01, matId, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u0, v1));
                }
            }
        }

        public void AddWing(float side, float rootX, float tipX, float rootZFront, float rootZBack, float tipZFront, float tipZBack,
            float rootY, float tipY, float rootThick, float tipThick, float matId = 0f)
        {
            float rx = side * rootX, tx = side * tipX;
            var rtf = new Vector3(rx, rootY + rootThick, rootZFront);
            var rtb = new Vector3(rx, rootY + rootThick * 0.6f, rootZBack);
            var rbf = new Vector3(rx, rootY - rootThick, rootZFront);
            var rbb = new Vector3(rx, rootY - rootThick * 0.6f, rootZBack);

            var ttf = new Vector3(tx, tipY + tipThick, tipZFront);
            var ttb = new Vector3(tx, tipY + tipThick * 0.5f, tipZBack);
            var tbf = new Vector3(tx, tipY - tipThick, tipZFront);
            var tbb = new Vector3(tx, tipY - tipThick * 0.5f, tipZBack);

            if (side > 0)
            {
                AddQuad(rtf, ttf, ttb, rtb, matId);
                AddQuad(rbb, tbb, tbf, rbf, matId);
                AddQuad(rbf, tbf, ttf, rtf, 1f);
                AddQuad(rtb, ttb, tbb, rbb, 1f);
                AddQuad(ttf, tbf, tbb, ttb, 2f); // wingtip nav accent
            }
            else
            {
                AddQuad(rtb, ttb, ttf, rtf, matId);
                AddQuad(rbf, tbf, tbb, rbb, matId);
                AddQuad(rtf, ttf, tbf, rbf, 1f);
                AddQuad(rbb, tbb, ttb, rtb, 1f);
                AddQuad(ttb, tbb, tbf, ttf, 2f);
            }
        }

        public void AddEngineNacelle(Vector3 pos, float radius, float length, int segs = 16)
        {
            float zFront = pos.Z + length * 0.5f;
            float zBack = pos.Z - length * 0.5f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * MathF.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * MathF.PI * 2f;
                var n0 = new Vector3(MathF.Cos(a0), MathF.Sin(a0), 0f);
                var n1 = new Vector3(MathF.Cos(a1), MathF.Sin(a1), 0f);
                var f0 = new Vector3(pos.X + n0.X * radius * 0.85f, pos.Y + n0.Y * radius * 0.85f, zFront);
                var f1 = new Vector3(pos.X + n1.X * radius * 0.85f, pos.Y + n1.Y * radius * 0.85f, zFront);
                var b0 = new Vector3(pos.X + n0.X * radius, pos.Y + n0.Y * radius, zBack);
                var b1 = new Vector3(pos.X + n1.X * radius, pos.Y + n1.Y * radius, zBack);
                AddTriSmooth(b0, n0, b1, n1, f1, n1, 1f);
                AddTriSmooth(b0, n0, f1, n1, f0, n0, 1f);
                // Glowing thruster nozzle disc
                var centerBack = new Vector3(pos.X, pos.Y, zBack - 0.02f);
                AddTri(centerBack, b1, b0, 3f);
            }
        }

        public void AddTorusXZ(Vector3 center, float majorR, float minorR, int majorSegs = 48, int minorSegs = 14, float matId = 0f)
        {
            for (int i = 0; i < majorSegs; i++)
            {
                float u0 = (i / (float)majorSegs) * MathF.PI * 2f;
                float u1 = ((i + 1) / (float)majorSegs) * MathF.PI * 2f;
                for (int j = 0; j < minorSegs; j++)
                {
                    float v0 = (j / (float)minorSegs) * MathF.PI * 2f;
                    float v1 = ((j + 1) / (float)minorSegs) * MathF.PI * 2f;
                    var (p00, n00) = TorusPt(center, majorR, minorR, u0, v0, false);
                    var (p10, n10) = TorusPt(center, majorR, minorR, u1, v0, false);
                    var (p11, n11) = TorusPt(center, majorR, minorR, u1, v1, false);
                    var (p01, n01) = TorusPt(center, majorR, minorR, u0, v1, false);
                    AddTriSmooth(p00, n00, p10, n10, p11, n11, matId);
                    AddTriSmooth(p00, n00, p11, n11, p01, n01, matId);
                }
            }
        }

        public void AddTorusXY(Vector3 center, float majorR, float minorR, int majorSegs = 48, int minorSegs = 14, float matId = 0f)
        {
            for (int i = 0; i < majorSegs; i++)
            {
                float u0 = (i / (float)majorSegs) * MathF.PI * 2f;
                float u1 = ((i + 1) / (float)majorSegs) * MathF.PI * 2f;
                for (int j = 0; j < minorSegs; j++)
                {
                    float v0 = (j / (float)minorSegs) * MathF.PI * 2f;
                    float v1 = ((j + 1) / (float)minorSegs) * MathF.PI * 2f;
                    var (p00, n00) = TorusPt(center, majorR, minorR, u0, v0, true);
                    var (p10, n10) = TorusPt(center, majorR, minorR, u1, v0, true);
                    var (p11, n11) = TorusPt(center, majorR, minorR, u1, v1, true);
                    var (p01, n01) = TorusPt(center, majorR, minorR, u0, v1, true);
                    AddTriSmooth(p00, n00, p10, n10, p11, n11, matId);
                    AddTriSmooth(p00, n00, p11, n11, p01, n01, matId);
                }
            }
        }

        private static (Vector3 p, Vector3 n) TorusPt(Vector3 c, float R, float r, float u, float v, bool xyPlane)
        {
            float cu = MathF.Cos(u), su = MathF.Sin(u);
            float cv = MathF.Cos(v), sv = MathF.Sin(v);
            float d = R + r * cv;
            if (xyPlane)
                return (c + new Vector3(d * cu, d * su, r * sv), new Vector3(cv * cu, cv * su, sv));
            return (c + new Vector3(d * cu, r * sv, d * su), new Vector3(cv * cu, sv, cv * su));
        }

        public void AddCylinderY(Vector3 center, float rBottom, float rTop, float height, int segs = 24, float matId = 0f)
        {
            float y0 = center.Y - height * 0.5f;
            float y1 = center.Y + height * 0.5f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * MathF.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * MathF.PI * 2f;
                var n0 = new Vector3(MathF.Cos(a0), 0f, MathF.Sin(a0));
                var n1 = new Vector3(MathF.Cos(a1), 0f, MathF.Sin(a1));
                var b0 = new Vector3(center.X + n0.X * rBottom, y0, center.Z + n0.Z * rBottom);
                var b1 = new Vector3(center.X + n1.X * rBottom, y0, center.Z + n1.Z * rBottom);
                var t0 = new Vector3(center.X + n0.X * rTop, y1, center.Z + n0.Z * rTop);
                var t1 = new Vector3(center.X + n1.X * rTop, y1, center.Z + n1.Z * rTop);
                AddTriSmooth(b0, n0, b1, n1, t1, n1, matId);
                AddTriSmooth(b0, n0, t1, n1, t0, n0, matId);
            }
        }

        public MeshData Build() => new(_verts.ToArray());

        public void AddTurretMount(Vector3 pos, float scale = 1f)
        {
            AddCylinderY(pos, 0.16f * scale, 0.13f * scale, 0.12f * scale, 10, 1f);
            AddBox(pos + new Vector3(0f, 0.08f * scale, 0.04f * scale), new Vector3(0.11f, 0.07f, 0.14f) * scale, 0f);
            AddBox(pos + new Vector3(-0.05f * scale, 0.08f * scale, 0.24f * scale), new Vector3(0.025f, 0.025f, 0.16f) * scale, 1f);
            AddBox(pos + new Vector3(0.05f * scale, 0.08f * scale, 0.24f * scale), new Vector3(0.025f, 0.025f, 0.16f) * scale, 1f);
        }

        public void AddDorsalSpine(float zBack, float zFront, float yBase, float height, float width)
        {
            float zMid = (zBack + zFront) * 0.5f;
            float len = MathF.Abs(zFront - zBack) * 0.5f;
            AddBox(new Vector3(0f, yBase + height * 0.5f, zMid), new Vector3(width, height * 0.5f, len), 1f);
            // Glowing radiator accent strip along spine
            AddBox(new Vector3(0f, yBase + height + 0.02f, zMid), new Vector3(width * 0.35f, 0.025f, len * 0.75f), 2f);
        }

        public void AddAntennaMast(Vector3 pos, float height)
        {
            AddCylinderY(pos + new Vector3(0, height * 0.5f, 0), 0.035f, 0.012f, height, 8, 1f);
            AddBox(pos + new Vector3(0, height, 0), new Vector3(0.04f, 0.04f, 0.04f), 2f);
        }
    }

    public static MeshData CreateShipMesh(int hullShapeId)
    {
        var b = new MeshBuilder();
        switch (hullShapeId)
        {
            case 0: // Corvette (Drifter Mk I) - multi-layered twin-wing dart with dorsal spine, turrets & nacelles
                b.AddTaperedFuselage(new()
                {
                    (-1.45f, 0.36f, 0.22f, 0f),
                    (-0.6f,  0.56f, 0.34f, 0.04f),
                    (0.45f,  0.44f, 0.26f, 0.02f),
                    (1.35f,  0.15f, 0.10f, -0.02f),
                    (1.78f,  0.03f, 0.03f, -0.03f)
                }, 24, 0f);
                b.AddDorsalSpine(-1.15f, 0.05f, 0.26f, 0.12f, 0.14f);
                b.AddBox(new Vector3(0f, 0.25f, 0.38f), new Vector3(0.22f, 0.11f, 0.42f), 2f); // glowing cockpit canopy
                b.AddBox(new Vector3(0f, -0.22f, -0.20f), new Vector3(0.18f, 0.10f, 0.72f), 1f); // ventral keel
                b.AddWing(1f,  0.42f, 1.62f, 0.28f, -0.95f, -0.32f, -1.28f, 0f, -0.10f, 0.09f, 0.03f, 0f);
                b.AddWing(-1f, 0.42f, 1.62f, 0.28f, -0.95f, -0.32f, -1.28f, 0f, -0.10f, 0.09f, 0.03f, 0f);
                b.AddBox(new Vector3(1.58f, -0.10f, -0.78f), new Vector3(0.06f, 0.06f, 0.45f), 1f); // wingtip pod
                b.AddBox(new Vector3(-1.58f, -0.10f, -0.78f), new Vector3(0.06f, 0.06f, 0.45f), 1f);
                b.AddTurretMount(new Vector3(-0.36f, 0.26f, -0.15f), 0.75f);
                b.AddTurretMount(new Vector3(0.36f, 0.26f, -0.15f), 0.75f);
                b.AddEngineNacelle(new Vector3(-0.36f, -0.02f, -1.28f), 0.20f, 0.76f);
                b.AddEngineNacelle(new Vector3(0.36f, -0.02f, -1.28f), 0.20f, 0.76f);
                b.AddAntennaMast(new Vector3(0f, 0.36f, -0.95f), 0.32f);
                break;

            case 1: // Mining Frigate (Prospector / Harvester) - twin industrial laser booms + ore drums
                b.AddTaperedFuselage(new()
                {
                    (-1.55f, 0.58f, 0.38f, 0f),
                    (-0.4f,  0.74f, 0.48f, 0.04f),
                    (0.65f,  0.62f, 0.38f, 0.02f),
                    (1.18f,  0.36f, 0.22f, 0f)
                }, 24, 0f);
                b.AddDorsalSpine(-1.25f, 0.45f, 0.42f, 0.14f, 0.22f);
                b.AddBox(new Vector3(-0.54f, 0.02f, 1.38f), new Vector3(0.16f, 0.18f, 0.98f), 1f);
                b.AddBox(new Vector3(0.54f, 0.02f, 1.38f),  new Vector3(0.16f, 0.18f, 0.98f), 1f);
                b.AddTorusXY(new Vector3(-0.54f, 0.02f, 2.22f), 0.16f, 0.04f, 20, 8, 2f); // mining emitter ring
                b.AddTorusXY(new Vector3(0.54f, 0.02f, 2.22f),  0.16f, 0.04f, 20, 8, 2f);
                b.AddBox(new Vector3(0f, 0.46f, 0.18f), new Vector3(0.34f, 0.14f, 0.46f), 2f);
                b.AddCylinderY(new Vector3(-0.92f, -0.06f, -0.35f), 0.26f, 0.26f, 0.65f, 14, 1f); // ore silo drums
                b.AddCylinderY(new Vector3(0.92f, -0.06f, -0.35f),  0.26f, 0.26f, 0.65f, 14, 1f);
                b.AddEngineNacelle(new Vector3(-0.48f, 0f, -1.45f), 0.25f, 0.88f);
                b.AddEngineNacelle(new Vector3(0.48f, 0f, -1.45f), 0.25f, 0.88f);
                break;

            case 2: // Mining Barge / Exhumer (Excavator / Covetor-X / Sovereign Exhumer)
                b.AddTaperedFuselage(new()
                {
                    (-2.05f, 0.98f, 0.60f, 0f),
                    (-0.5f,  1.18f, 0.70f, 0.05f),
                    (0.95f,  0.98f, 0.58f, 0.02f),
                    (1.80f,  0.64f, 0.38f, 0f)
                }, 28, 0f);
                b.AddDorsalSpine(-1.7f, 0.85f, 0.62f, 0.18f, 0.34f);
                b.AddBox(new Vector3(-1.18f, 0.08f, 1.38f), new Vector3(0.28f, 0.26f, 1.38f), 1f);
                b.AddBox(new Vector3(1.18f, 0.08f, 1.38f),  new Vector3(0.28f, 0.26f, 1.38f), 1f);
                b.AddTorusXY(new Vector3(-1.18f, 0.08f, 2.74f), 0.26f, 0.06f, 24, 10, 2f);
                b.AddTorusXY(new Vector3(1.18f, 0.08f, 2.74f),  0.26f, 0.06f, 24, 10, 2f);
                b.AddBox(new Vector3(0f, 0.76f, -0.45f), new Vector3(0.58f, 0.22f, 0.72f), 2f);
                b.AddAntennaMast(new Vector3(0.45f, 0.94f, -0.75f), 0.55f);
                b.AddEngineNacelle(new Vector3(-0.70f, 0f, -1.96f), 0.34f, 1.08f);
                b.AddEngineNacelle(new Vector3(0f, 0f, -2.02f), 0.36f, 1.08f);
                b.AddEngineNacelle(new Vector3(0.70f, 0f, -1.96f), 0.34f, 1.08f);
                break;

            case 3: // Combat Frigate / Destroyer (Viper / Talon)
                b.AddTaperedFuselage(new()
                {
                    (-1.68f, 0.44f, 0.28f, 0f),
                    (-0.55f, 0.64f, 0.38f, 0.04f),
                    (0.65f,  0.48f, 0.28f, 0.02f),
                    (1.68f,  0.16f, 0.10f, 0f),
                    (2.16f,  0.03f, 0.03f, 0f)
                }, 24, 0f);
                b.AddDorsalSpine(-1.35f, 0.35f, 0.34f, 0.14f, 0.16f);
                b.AddWing(1f,  0.45f, 1.92f, 0.48f, -0.85f, -0.45f, -1.48f, 0f, 0.18f, 0.10f, 0.03f, 0f);
                b.AddWing(-1f, 0.45f, 1.92f, 0.48f, -0.85f, -0.45f, -1.48f, 0f, 0.18f, 0.10f, 0.03f, 0f);
                b.AddTurretMount(new Vector3(-0.42f, 0.32f, 0.15f), 0.9f);
                b.AddTurretMount(new Vector3(0.42f, 0.32f, 0.15f), 0.9f);
                b.AddTurretMount(new Vector3(0f, 0.42f, -0.45f), 0.95f);
                b.AddBox(new Vector3(0f, 0.32f, 0.42f), new Vector3(0.24f, 0.12f, 0.48f), 2f);
                b.AddEngineNacelle(new Vector3(-0.40f, 0f, -1.52f), 0.22f, 0.88f);
                b.AddEngineNacelle(new Vector3(0.40f, 0f, -1.52f), 0.22f, 0.88f);
                break;

            case 4: // Cruiser / Battlecruiser (Valkyrie / Bastion)
                b.AddTaperedFuselage(new()
                {
                    (-2.38f, 0.74f, 0.50f, 0f),
                    (-0.85f, 1.08f, 0.66f, 0.06f),
                    (0.85f,  0.88f, 0.52f, 0.02f),
                    (2.08f,  0.44f, 0.25f, 0f),
                    (2.72f,  0.08f, 0.06f, 0f)
                }, 28, 0f);
                b.AddDorsalSpine(-2.0f, 1.25f, 0.58f, 0.18f, 0.26f);
                b.AddWing(1f,  0.84f, 2.45f, 0.68f, -1.25f, -0.35f, -1.78f, 0f, -0.16f, 0.16f, 0.05f, 1f);
                b.AddWing(-1f, 0.84f, 2.45f, 0.68f, -1.25f, -0.35f, -1.78f, 0f, -0.16f, 0.16f, 0.05f, 1f);
                b.AddBox(new Vector3(0f, 0.66f, -0.25f), new Vector3(0.44f, 0.26f, 0.88f), 1f);
                b.AddBox(new Vector3(0f, 0.80f, 0.12f),  new Vector3(0.36f, 0.10f, 0.34f), 2f);
                b.AddTurretMount(new Vector3(-0.68f, 0.45f, 0.65f), 1.15f);
                b.AddTurretMount(new Vector3(0.68f, 0.45f, 0.65f), 1.15f);
                b.AddTurretMount(new Vector3(-0.78f, 0.48f, -0.55f), 1.15f);
                b.AddTurretMount(new Vector3(0.78f, 0.48f, -0.55f), 1.15f);
                b.AddAntennaMast(new Vector3(0f, 0.92f, -0.68f), 0.65f);
                b.AddEngineNacelle(new Vector3(-0.64f, 0f, -2.22f), 0.32f, 1.14f);
                b.AddEngineNacelle(new Vector3(0f, 0.14f, -2.28f),  0.36f, 1.18f);
                b.AddEngineNacelle(new Vector3(0.64f, 0f, -2.22f),  0.32f, 1.14f);
                break;

            case 5: // Battleship (Leviathan) - monumental dreadnought flagship
                b.AddTaperedFuselage(new()
                {
                    (-3.15f, 1.18f, 0.74f, 0f),
                    (-1.2f,  1.52f, 0.90f, 0.08f),
                    (1.1f,   1.32f, 0.78f, 0.04f),
                    (2.65f,  0.80f, 0.44f, 0f),
                    (3.48f,  0.22f, 0.14f, 0f)
                }, 32, 0f);
                b.AddDorsalSpine(-2.65f, 2.25f, 0.82f, 0.24f, 0.38f);
                b.AddBox(new Vector3(-1.38f, 0.05f, 0.48f), new Vector3(0.44f, 0.38f, 1.90f), 1f);
                b.AddBox(new Vector3(1.38f, 0.05f, 0.48f),  new Vector3(0.44f, 0.38f, 1.90f), 1f);
                b.AddBox(new Vector3(0f, 0.98f, -0.55f),    new Vector3(0.66f, 0.42f, 1.30f), 1f);
                b.AddBox(new Vector3(0f, 1.24f, -0.12f),    new Vector3(0.54f, 0.14f, 0.48f), 2f);
                b.AddTurretMount(new Vector3(-1.05f, 0.65f, 1.25f), 1.45f);
                b.AddTurretMount(new Vector3(1.05f, 0.65f, 1.25f), 1.45f);
                b.AddTurretMount(new Vector3(-1.22f, 0.68f, -0.35f), 1.45f);
                b.AddTurretMount(new Vector3(1.22f, 0.68f, -0.35f), 1.45f);
                b.AddTurretMount(new Vector3(0f, 1.42f, -0.85f), 1.55f);
                b.AddWing(1f,  1.28f, 2.95f, 0.58f, -1.68f, -0.75f, -2.40f, 0f, 0.12f, 0.24f, 0.06f, 0f);
                b.AddWing(-1f, 1.28f, 2.95f, 0.58f, -1.68f, -0.75f, -2.40f, 0f, 0.12f, 0.24f, 0.06f, 0f);
                b.AddAntennaMast(new Vector3(-0.35f, 1.38f, -1.10f), 0.85f);
                b.AddAntennaMast(new Vector3(0.35f, 1.38f, -1.10f), 0.85f);
                b.AddEngineNacelle(new Vector3(-0.98f, 0.10f, -3.00f), 0.38f, 1.40f);
                b.AddEngineNacelle(new Vector3(-0.34f, -0.06f, -3.10f), 0.42f, 1.45f);
                b.AddEngineNacelle(new Vector3(0.34f, -0.06f, -3.10f),  0.42f, 1.45f);
                b.AddEngineNacelle(new Vector3(0.98f, 0.10f, -3.00f),  0.38f, 1.40f);
                break;

            case 6: // Covert Explorer (Specter) - razor stealth delta
                b.AddTaperedFuselage(new()
                {
                    (-1.48f, 0.46f, 0.18f, 0f),
                    (-0.25f, 0.56f, 0.25f, 0.03f),
                    (1.15f,  0.22f, 0.12f, 0f),
                    (2.02f,  0.02f, 0.02f, 0f)
                }, 24, 1f);
                b.AddDorsalSpine(-1.15f, 0.35f, 0.22f, 0.08f, 0.12f);
                b.AddWing(1f,  0.35f, 2.18f, 0.78f, -1.15f, -0.85f, -1.48f, 0f, 0.05f, 0.07f, 0.02f, 0f);
                b.AddWing(-1f, 0.35f, 2.18f, 0.78f, -1.15f, -0.85f, -1.48f, 0f, 0.05f, 0.07f, 0.02f, 0f);
                b.AddBox(new Vector3(0f, 0.22f, 0.48f), new Vector3(0.18f, 0.08f, 0.44f), 2f);
                b.AddEngineNacelle(new Vector3(0f, 0f, -1.42f), 0.25f, 0.74f);
                break;

            default: // Industrial Hauler (Titan Hauler)
                b.AddTaperedFuselage(new()
                {
                    (-2.55f, 0.90f, 0.74f, 0f),
                    (0.0f,   0.98f, 0.80f, 0f),
                    (2.25f,  0.84f, 0.70f, 0f),
                    (2.75f,  0.48f, 0.42f, 0f)
                }, 24, 1f);
                b.AddDorsalSpine(-2.1f, 1.4f, 0.76f, 0.16f, 0.32f);
                for (int i = -1; i <= 1; i++)
                {
                    b.AddBox(new Vector3(-1.15f, 0f, i * 1.35f), new Vector3(0.38f, 0.50f, 0.56f), 0f);
                    b.AddBox(new Vector3(1.15f, 0f, i * 1.35f),  new Vector3(0.38f, 0.50f, 0.56f), 0f);
                }
                b.AddBox(new Vector3(0f, 0.82f, 1.58f), new Vector3(0.44f, 0.20f, 0.48f), 2f);
                b.AddEngineNacelle(new Vector3(-0.56f, 0f, -2.48f), 0.36f, 1.05f);
                b.AddEngineNacelle(new Vector3(0.56f, 0f, -2.48f),  0.36f, 1.05f);
                break;
        }
        return b.Build();
    }

    public static MeshData CreateCitadelMesh()
    {
        var b = new MeshBuilder();
        // Central octagonal monolith spire
        b.AddCylinderY(new Vector3(0, 0, 0), 2.4f, 1.6f, 6.2f, 16, 0f);
        b.AddCylinderY(new Vector3(0, 4.4f, 0), 1.4f, 0.35f, 3.2f, 12, 1f);
        b.AddCylinderY(new Vector3(0, -4.4f, 0), 0.35f, 1.4f, 3.2f, 12, 1f);
        // Illuminated docking bay deck
        b.AddCylinderY(new Vector3(0, 0.4f, 0), 3.6f, 3.4f, 1.2f, 16, 1f);
        b.AddTorusXZ(new Vector3(0, 0.4f, 0), 3.65f, 0.22f, 32, 10, 2f);
        // Radial superstructure arms
        for (int i = 0; i < 6; i++)
        {
            float a = i * MathF.PI / 3f;
            b.AddBox(new Vector3(MathF.Cos(a) * 3.8f, 0f, MathF.Sin(a) * 3.8f),
                new Vector3(1.8f, 0.42f, 0.52f), 0f, -a);
            b.AddBox(new Vector3(MathF.Cos(a) * 5.6f, 0.25f, MathF.Sin(a) * 5.6f),
                new Vector3(0.32f, 0.85f, 0.32f), 2f, -a);
        }
        return b.Build();
    }

    public static MeshData CreateCitadelOuterRingMesh()
    {
        var b = new MeshBuilder();
        b.AddTorusXZ(Vector3.Zero, 6.8f, 0.42f, 64, 16, 0f);
        b.AddTorusXZ(new Vector3(0, 0.46f, 0), 6.8f, 0.12f, 64, 10, 2f);
        b.AddTorusXZ(new Vector3(0, -0.46f, 0), 6.8f, 0.12f, 64, 10, 2f);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI * 0.25f;
            b.AddBox(new Vector3(MathF.Cos(a) * 6.8f, 0f, MathF.Sin(a) * 6.8f),
                new Vector3(0.55f, 0.72f, 0.45f), 1f, -a);
        }
        return b.Build();
    }

    public static MeshData CreateStargateMesh()
    {
        var b = new MeshBuilder();
        b.AddTorusXY(Vector3.Zero, 5.2f, 0.56f, 64, 16, 0f);
        b.AddTorusXY(Vector3.Zero, 4.55f, 0.18f, 64, 10, 2f);
        for (int i = 0; i < 4; i++)
        {
            float a = i * MathF.PI * 0.5f + MathF.PI * 0.25f;
            b.AddBox(new Vector3(MathF.Cos(a) * 5.8f, MathF.Sin(a) * 5.8f, 0f),
                new Vector3(1.1f, 0.55f, 0.95f), 1f, 0f, 0f, a);
        }
        return b.Build();
    }

    public static MeshData CreatePortalDiscMesh(int segs = 64)
    {
        var b = new MeshBuilder();
        for (int i = 0; i < segs; i++)
        {
            float a0 = (i / (float)segs) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)segs) * MathF.PI * 2f;
            var p0 = new Vector3(MathF.Cos(a0) * 4.4f, MathF.Sin(a0) * 4.4f, 0f);
            var p1 = new Vector3(MathF.Cos(a1) * 4.4f, MathF.Sin(a1) * 4.4f, 0f);
            b.AddTri(Vector3.Zero, p0, p1, 3f, new Vector2(0.5f, 0.5f),
                new Vector2(0.5f + MathF.Cos(a0) * 0.5f, 0.5f + MathF.Sin(a0) * 0.5f),
                new Vector2(0.5f + MathF.Cos(a1) * 0.5f, 0.5f + MathF.Sin(a1) * 0.5f));
        }
        return b.Build();
    }

    public static MeshData CreateAsteroidVariant(int variant)
    {
        var b = new MeshBuilder();
        int stacks = 18;
        int slices = 26;
        float s1 = 1.7f + variant * 0.63f;
        float s2 = 2.9f + variant * 1.17f;
        float s3 = 4.3f + variant * 0.41f;

        Vector3 RockPt(float lat, float lon, out float veinMask)
        {
            float cl = MathF.Cos(lat);
            float x = cl * MathF.Cos(lon);
            float y = MathF.Sin(lat);
            float z = cl * MathF.Sin(lon);

            float n1 = MathF.Sin(x * 2.4f + s1) * MathF.Cos(y * 2.1f + s2) * MathF.Sin(z * 2.6f + s3);
            float n2 = MathF.Sin(x * 5.2f - s2) * MathF.Sin(y * 4.8f + s3) * MathF.Cos(z * 5.5f + s1);
            float ridge = 1f - MathF.Abs(MathF.Sin(x * 3.8f + y * 2.9f - z * 3.1f + s1));
            float r = 0.86f + n1 * 0.24f + n2 * 0.11f + ridge * 0.12f;
            veinMask = (ridge > 0.82f && n2 > 0.05f) ? 4f : 0f;
            return new Vector3(x * r * 1.12f, y * r * 0.88f, z * r);
        }

        for (int i = 0; i < stacks; i++)
        {
            float lat0 = -MathF.PI * 0.5f + (i / (float)stacks) * MathF.PI;
            float lat1 = -MathF.PI * 0.5f + ((i + 1) / (float)stacks) * MathF.PI;
            for (int j = 0; j < slices; j++)
            {
                float lon0 = (j / (float)slices) * MathF.PI * 2f;
                float lon1 = ((j + 1) / (float)slices) * MathF.PI * 2f;
                var p00 = RockPt(lat0, lon0, out float m00);
                var p10 = RockPt(lat0, lon1, out float m10);
                var p11 = RockPt(lat1, lon1, out float m11);
                var p01 = RockPt(lat1, lon0, out float m01);
                float mat = (m00 + m10 + m11 + m01) > 4f ? 4f : 0f;
                b.AddTri(p00, p10, p11, mat);
                b.AddTri(p00, p11, p01, mat);
            }
        }
        return b.Build();
    }

    public static MeshData CreateSmoothSphereMesh(int stacks = 48, int slices = 72)
    {
        var b = new MeshBuilder();
        for (int i = 0; i < stacks; i++)
        {
            float v0 = i / (float)stacks;
            float v1 = (i + 1) / (float)stacks;
            float lat0 = -MathF.PI * 0.5f + v0 * MathF.PI;
            float lat1 = -MathF.PI * 0.5f + v1 * MathF.PI;
            for (int j = 0; j < slices; j++)
            {
                float u0 = j / (float)slices;
                float u1 = (j + 1) / (float)slices;
                float lon0 = u0 * MathF.PI * 2f;
                float lon1 = u1 * MathF.PI * 2f;
                var n00 = new Vector3(MathF.Cos(lat0) * MathF.Cos(lon0), MathF.Sin(lat0), MathF.Cos(lat0) * MathF.Sin(lon0));
                var n10 = new Vector3(MathF.Cos(lat0) * MathF.Cos(lon1), MathF.Sin(lat0), MathF.Cos(lat0) * MathF.Sin(lon1));
                var n11 = new Vector3(MathF.Cos(lat1) * MathF.Cos(lon1), MathF.Sin(lat1), MathF.Cos(lat1) * MathF.Sin(lon1));
                var n01 = new Vector3(MathF.Cos(lat1) * MathF.Cos(lon0), MathF.Sin(lat1), MathF.Cos(lat1) * MathF.Sin(lon0));
                b.AddTriSmooth(n00, n00, n10, n10, n11, n11, 0f, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1));
                b.AddTriSmooth(n00, n00, n11, n11, n01, n01, 0f, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u0, v1));
            }
        }
        return b.Build();
    }

    public static MeshData CreateRingDiskMesh(float innerR = 1.38f, float outerR = 2.48f, int segs = 128)
    {
        var b = new MeshBuilder();
        var up = Vector3.UnitY;
        for (int i = 0; i < segs; i++)
        {
            float a0 = (i / (float)segs) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)segs) * MathF.PI * 2f;
            var i0 = new Vector3(MathF.Cos(a0) * innerR, 0f, MathF.Sin(a0) * innerR);
            var o0 = new Vector3(MathF.Cos(a0) * outerR, 0f, MathF.Sin(a0) * outerR);
            var o1 = new Vector3(MathF.Cos(a1) * outerR, 0f, MathF.Sin(a1) * outerR);
            var i1 = new Vector3(MathF.Cos(a1) * innerR, 0f, MathF.Sin(a1) * innerR);
            b.AddTriSmooth(i0, up, o0, up, o1, up, 0f, new Vector2(0f, i / (float)segs), new Vector2(1f, i / (float)segs), new Vector2(1f, (i + 1) / (float)segs));
            b.AddTriSmooth(i0, up, o1, up, i1, up, 0f, new Vector2(0f, i / (float)segs), new Vector2(1f, (i + 1) / (float)segs), new Vector2(0f, (i + 1) / (float)segs));
        }
        return b.Build();
    }

    public static MeshData CreateSimpleStructureMesh(string kind)
    {
        var b = new MeshBuilder();
        switch (kind)
        {
            case "sov":
                b.AddCylinderY(Vector3.Zero, 1.4f, 0.8f, 4.8f, 12, 0f);
                b.AddTorusXZ(new Vector3(0, 0.6f, 0), 2.4f, 0.24f, 32, 10, 2f);
                b.AddTorusXZ(new Vector3(0, -0.6f, 0), 2.0f, 0.18f, 32, 10, 1f);
                break;
            case "stash":
                b.AddBox(Vector3.Zero, new Vector3(1.1f, 0.75f, 1.1f), 1f);
                b.AddBox(Vector3.Zero, new Vector3(1.22f, 0.22f, 1.22f), 2f);
                break;
            case "wreck":
                b.AddBox(Vector3.Zero, new Vector3(0.85f, 0.35f, 1.2f), 1f, 0.4f, 0.2f, 0.3f);
                b.AddBox(new Vector3(0.45f, 0.2f, -0.3f), new Vector3(0.4f, 0.2f, 0.6f), 0f, -0.5f, 0.3f, 0f);
                break;
            case "sentry":
                b.AddCylinderY(Vector3.Zero, 0.65f, 0.45f, 2.2f, 12, 1f);
                b.AddBox(new Vector3(0, 0.8f, 0.6f), new Vector3(0.28f, 0.25f, 0.9f), 0f);
                b.AddBox(new Vector3(0, 1.0f, 0.2f), new Vector3(0.22f, 0.12f, 0.22f), 2f);
                break;
            case "drone":
                b.AddBox(Vector3.Zero, new Vector3(0.32f, 0.14f, 0.45f), 0f);
                b.AddWing(1f, 0.28f, 0.75f, 0.1f, -0.3f, -0.1f, -0.4f, 0f, 0f, 0.05f, 0.02f, 1f);
                b.AddWing(-1f, 0.28f, 0.75f, 0.1f, -0.3f, -0.1f, -0.4f, 0f, 0f, 0.05f, 0.02f, 1f);
                b.AddBox(new Vector3(0, 0, -0.48f), new Vector3(0.14f, 0.08f, 0.08f), 3f);
                break;
            case "thruster":
                b.AddCylinderY(Vector3.Zero, 0.02f, 0.35f, 1.8f, 14, 3f);
                break;
        }
        return b.Build();
    }

    public static float[] CreateSpaceDustPoints(int count = 1600)
    {
        var r = new Random(4242);
        var pts = new float[count * 4]; // x, y, z, size
        for (int i = 0; i < count; i++)
        {
            pts[i * 4 + 0] = ((float)r.NextDouble() - 0.5f) * 140f;
            pts[i * 4 + 1] = ((float)r.NextDouble() - 0.5f) * 70f;
            pts[i * 4 + 2] = ((float)r.NextDouble() - 0.5f) * 140f;
            pts[i * 4 + 3] = 0.6f + (float)r.NextDouble() * 1.8f;
        }
        return pts;
    }
}
