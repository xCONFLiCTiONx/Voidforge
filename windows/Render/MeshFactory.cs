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

        public void AddSmoothLoft(List<(float z, float rx, float ry, float yOff, float chine)> keys,
            int radialSegs = 28, float matId = 0f, bool closeNose = true, bool closeTail = true, int subSteps = 3)
        {
            if (keys.Count < 2) return;
            var stations = new List<(float z, float rx, float ry, float yOff, float chine)>();
            for (int i = 0; i < keys.Count - 1; i++)
            {
                var p0 = keys[Math.Max(0, i - 1)];
                var p1 = keys[i];
                var p2 = keys[i + 1];
                var p3 = keys[Math.Min(keys.Count - 1, i + 2)];
                int steps = i == keys.Count - 2 ? subSteps + 1 : subSteps;
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)subSteps;
                    if (t > 1f) t = 1f;
                    float t2 = t * t, t3 = t2 * t;
                    float Cat(float a, float b, float c, float d) =>
                        0.5f * ((2f * b) + (-a + c) * t + (2f * a - 5f * b + 4f * c - d) * t2 + (-a + 3f * b - 3f * c + d) * t3);
                    stations.Add((
                        Cat(p0.z, p1.z, p2.z, p3.z),
                        Math.Max(0.015f, Cat(p0.rx, p1.rx, p2.rx, p3.rx)),
                        Math.Max(0.015f, Cat(p0.ry, p1.ry, p2.ry, p3.ry)),
                        Cat(p0.yOff, p1.yOff, p2.yOff, p3.yOff),
                        Math.Clamp(Cat(p0.chine, p1.chine, p2.chine, p3.chine), 0.55f, 1.35f)
                    ));
                }
            }

            Vector3 EvalRing(int stIdx, int segIdx)
            {
                var st = stations[stIdx];
                float a = (segIdx / (float)radialSegs) * MathF.PI * 2f;
                float c = MathF.Cos(a), sn = MathF.Sin(a);
                float sx = MathF.Sign(c) * MathF.Pow(MathF.Abs(c), st.chine);
                float sy = MathF.Sign(sn) * MathF.Pow(MathF.Abs(sn), st.chine);
                return new Vector3(sx * st.rx, st.yOff + sy * st.ry, st.z);
            }

            Vector3 EvalNorm(int stIdx, int segIdx)
            {
                var st = stations[stIdx];
                float a = (segIdx / (float)radialSegs) * MathF.PI * 2f;
                float c = MathF.Cos(a), sn = MathF.Sin(a);
                float dzSlope = 0f;
                if (stIdx > 0 && stIdx < stations.Count - 1)
                {
                    float dr = (stations[stIdx + 1].rx - stations[stIdx - 1].rx) * MathF.Abs(c)
                             + (stations[stIdx + 1].ry - stations[stIdx - 1].ry) * MathF.Abs(sn);
                    float dz = Math.Max(0.01f, stations[stIdx + 1].z - stations[stIdx - 1].z);
                    dzSlope = -dr / dz;
                }
                return new Vector3(c / Math.Max(0.05f, st.rx), sn / Math.Max(0.05f, st.ry), dzSlope * 0.65f).Normalized();
            }

            for (int i = 0; i < stations.Count - 1; i++)
            {
                float v0 = i / (float)(stations.Count - 1);
                float v1 = (i + 1) / (float)(stations.Count - 1);
                for (int j = 0; j < radialSegs; j++)
                {
                    float u0 = j / (float)radialSegs;
                    float u1 = (j + 1) / (float)radialSegs;
                    var p00 = EvalRing(i, j);     var n00 = EvalNorm(i, j);
                    var p10 = EvalRing(i, j + 1); var n10 = EvalNorm(i, j + 1);
                    var p11 = EvalRing(i + 1, j + 1); var n11 = EvalNorm(i + 1, j + 1);
                    var p01 = EvalRing(i + 1, j); var n01 = EvalNorm(i + 1, j);

                    AddTriSmooth(p00, n00, p10, n10, p11, n11, matId, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1));
                    AddTriSmooth(p00, n00, p11, n11, p01, n01, matId, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u0, v1));
                }
            }

            if (closeTail)
            {
                var st0 = stations[0];
                var capCenter = new Vector3(0f, st0.yOff, st0.z - 0.03f);
                var nz = new Vector3(0f, 0f, -1f);
                for (int j = 0; j < radialSegs; j++)
                    AddTriSmooth(capCenter, nz, EvalRing(0, j + 1), nz, EvalRing(0, j), nz, 1f);
            }
            if (closeNose)
            {
                int last = stations.Count - 1;
                var stL = stations[last];
                var tipCenter = new Vector3(0f, stL.yOff, stL.z + 0.05f);
                var pz = new Vector3(0f, 0f, 1f);
                for (int j = 0; j < radialSegs; j++)
                    AddTriSmooth(tipCenter, pz, EvalRing(last, j), pz, EvalRing(last, j + 1), pz, matId);
            }
        }

        public void AddSmoothEllipsoid(Vector3 center, Vector3 radii, float matId = 2f, int stacks = 12, int slices = 22)
        {
            for (int i = 0; i < stacks; i++)
            {
                float p0 = -MathF.PI * 0.5f + (i / (float)stacks) * MathF.PI;
                float p1 = -MathF.PI * 0.5f + ((i + 1) / (float)stacks) * MathF.PI;
                for (int j = 0; j < slices; j++)
                {
                    float t0 = (j / (float)slices) * MathF.PI * 2f;
                    float t1 = ((j + 1) / (float)slices) * MathF.PI * 2f;

                    Vector3 Pt(float ph, float th) => center + new Vector3(
                        MathF.Cos(ph) * MathF.Cos(th) * radii.X,
                        MathF.Sin(ph) * radii.Y,
                        MathF.Cos(ph) * MathF.Sin(th) * radii.Z);
                    Vector3 Nm(float ph, float th) => new Vector3(
                        MathF.Cos(ph) * MathF.Cos(th) / Math.Max(0.04f, radii.X),
                        MathF.Sin(ph) / Math.Max(0.04f, radii.Y),
                        MathF.Cos(ph) * MathF.Sin(th) / Math.Max(0.04f, radii.Z)).Normalized();

                    var v00 = Pt(p0, t0); var n00 = Nm(p0, t0);
                    var v10 = Pt(p0, t1); var n10 = Nm(p0, t1);
                    var v11 = Pt(p1, t1); var n11 = Nm(p1, t1);
                    var v01 = Pt(p1, t0); var n01 = Nm(p1, t0);
                    AddTriSmooth(v00, n00, v10, n10, v11, n11, matId);
                    AddTriSmooth(v00, n00, v11, n11, v01, n01, matId);
                }
            }
        }

        public void AddAirfoilWing(float side, float rootX, float tipX, float rootZFront, float rootZBack,
            float tipZFront, float tipZBack, float rootY, float tipY, float rootThick, float tipThick, float matId = 0f, int chordSegs = 8)
        {
            const int spanSegs = 6;
            for (int s = 0; s < spanSegs; s++)
            {
                float u0 = s / (float)spanSegs;
                float u1 = (s + 1) / (float)spanSegs;

                void SpanSection(float u, out float x, out float yC, out float zF, out float zB, out float th)
                {
                    float curve = MathF.Sin(u * MathF.PI * 0.5f);
                    x = side * (rootX + (tipX - rootX) * u);
                    yC = rootY + (tipY - rootY) * (u * 0.65f + curve * 0.35f);
                    zF = rootZFront + (tipZFront - rootZFront) * curve;
                    zB = rootZBack + (tipZBack - rootZBack) * u;
                    th = rootThick + (tipThick - rootThick) * u;
                }

                SpanSection(u0, out float x0, out float y0, out float zF0, out float zB0, out float th0);
                SpanSection(u1, out float x1, out float y1, out float zF1, out float zB1, out float th1);

                for (int c = 0; c < chordSegs; c++)
                {
                    float a0 = (c / (float)chordSegs) * MathF.PI * 2f;
                    float a1 = ((c + 1) / (float)chordSegs) * MathF.PI * 2f;

                    Vector3 FoilPt(float x, float y, float zF, float zB, float th, float ang)
                    {
                        float chord = MathF.Max(0.15f, zF - zB);
                        float t = 0.5f + 0.5f * MathF.Cos(ang); // 1 at nose, 0 at trailing edge
                        float bulge = MathF.Sin(ang) * MathF.Sqrt(Math.Max(0.02f, t)) * th;
                        return new Vector3(x, y + bulge, zB + t * chord);
                    }

                    Vector3 FoilNm(float ang) => new Vector3(side * 0.08f, MathF.Sin(ang), MathF.Cos(ang) * 0.35f).Normalized();

                    var p00 = FoilPt(x0, y0, zF0, zB0, th0, a0);
                    var p10 = FoilPt(x0, y0, zF0, zB0, th0, a1);
                    var p11 = FoilPt(x1, y1, zF1, zB1, th1, a1);
                    var p01 = FoilPt(x1, y1, zF1, zB1, th1, a0);
                    var n0 = FoilNm(a0);
                    var n1 = FoilNm(a1);
                    float m = (c == 0 || c == chordSegs - 1) ? 1f : matId;
                    if (side > 0)
                    {
                        AddTriSmooth(p00, n0, p01, n0, p11, n1, m);
                        AddTriSmooth(p00, n0, p11, n1, p10, n1, m);
                    }
                    else
                    {
                        AddTriSmooth(p00, n0, p11, n1, p01, n0, m);
                        AddTriSmooth(p00, n0, p10, n1, p11, n1, m);
                    }
                }
            }
            AddSmoothEllipsoid(new Vector3(side * tipX, tipY, (tipZFront + tipZBack) * 0.5f),
                new Vector3(0.06f, Math.Max(0.04f, tipThick * 0.9f), Math.Max(0.18f, (tipZFront - tipZBack) * 0.45f)), 2f, 6, 12);
        }

        public void AddSculptedNacelle(Vector3 pos, float rx, float ry, float length, float matId = 1f)
        {
            float half = length * 0.5f;
            AddSmoothLoft(new()
            {
                (pos.Z - half,         rx * 0.78f, ry * 0.78f, pos.Y, 0.98f),
                (pos.Z - half * 0.35f, rx * 1.02f, ry * 1.02f, pos.Y, 0.96f),
                (pos.Z + half * 0.35f, rx * 0.96f, ry * 0.96f, pos.Y, 0.96f),
                (pos.Z + half,         rx * 0.38f, ry * 0.38f, pos.Y, 1.00f)
            }, 22, matId, closeNose: true, closeTail: false, subSteps: 2);
            AddSmoothEllipsoid(new Vector3(pos.X, pos.Y, pos.Z - half - 0.01f),
                new Vector3(rx * 0.70f, ry * 0.70f, 0.08f), 3f, 6, 16);
        }

        public void AddSmoothTurret(Vector3 pos, float scale = 1f)
        {
            AddSmoothEllipsoid(pos + new Vector3(0f, 0.05f * scale, 0f),
                new Vector3(0.15f, 0.11f, 0.16f) * scale, 1f, 8, 14);
            AddSmoothLoft(new()
            {
                (pos.Z + 0.08f * scale, 0.028f * scale, 0.028f * scale, pos.Y + 0.08f * scale, 1f),
                (pos.Z + 0.32f * scale, 0.018f * scale, 0.018f * scale, pos.Y + 0.08f * scale, 1f)
            }, 10, 0f, true, true, 1);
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

        public void AddTurretMount(Vector3 pos, float scale = 1f) => AddSmoothTurret(pos, scale);

        public void AddDorsalSpine(float zBack, float zFront, float yBase, float height, float width)
        {
            AddSmoothLoft(new()
            {
                (zBack,                   width * 0.45f, height * 0.40f, yBase + height * 0.25f, 0.85f),
                (zBack + (zFront - zBack) * 0.35f, width, height * 0.75f, yBase + height * 0.55f, 0.80f),
                (zFront - (zFront - zBack) * 0.25f, width * 0.85f, height * 0.65f, yBase + height * 0.45f, 0.82f),
                (zFront,                  width * 0.25f, height * 0.20f, yBase + height * 0.15f, 0.90f)
            }, 16, 1f, true, true, 2);
            AddSmoothEllipsoid(new Vector3(0f, yBase + height * 0.88f, (zBack + zFront) * 0.5f),
                new Vector3(width * 0.34f, 0.045f, MathF.Abs(zFront - zBack) * 0.34f), 2f, 6, 14);
        }

        public void AddAntennaMast(Vector3 pos, float height)
        {
            AddCylinderY(pos + new Vector3(0, height * 0.5f, 0), 0.032f, 0.010f, height, 12, 1f);
            AddSmoothEllipsoid(pos + new Vector3(0, height, 0), new Vector3(0.05f, 0.05f, 0.05f), 2f, 6, 10);
        }

        public void AddBeveledArmorPlate(Vector3 center, Vector3 size, float bevel = 0.03f, float matId = 0f, float yaw = 0f, float pitch = 0f, float roll = 0f)
        {
            var rot = Matrix3.CreateRotationY(yaw) * Matrix3.CreateRotationX(pitch) * Matrix3.CreateRotationZ(roll);
            float hx = size.X * 0.5f, hy = size.Y * 0.5f, hz = size.Z * 0.5f;
            float bx = Math.Min(bevel, hx * 0.4f), by = Math.Min(bevel, hy * 0.4f), bz = Math.Min(bevel, hz * 0.4f);

            Vector3 P(float x, float y, float z) => center + rot * new Vector3(x, y, z);

            var t0 = P(-hx + bx, hy, -hz + bz);
            var t1 = P( hx - bx, hy, -hz + bz);
            var t2 = P( hx - bx, hy,  hz - bz);
            var t3 = P(-hx + bx, hy,  hz - bz);
            AddQuad(t0, t1, t2, t3, matId);

            var b0 = P(-hx, hy - by, -hz);
            var b1 = P( hx, hy - by, -hz);
            var b2 = P( hx, hy - by,  hz);
            var b3 = P(-hx, hy - by,  hz);
            AddQuad(t0, t1, b1, b0, 1f);
            AddQuad(t1, t2, b2, b1, 1f);
            AddQuad(t2, t3, b3, b2, 1f);
            AddQuad(t3, t0, b0, b3, 1f);

            var d0 = P(-hx, -hy, -hz);
            var d1 = P( hx, -hy, -hz);
            var d2 = P( hx, -hy,  hz);
            var d3 = P(-hx, -hy,  hz);
            AddQuad(b0, b1, d1, d0, matId);
            AddQuad(b1, b2, d2, d1, matId);
            AddQuad(b2, b3, d3, d2, matId);
            AddQuad(b3, b0, d0, d3, matId);
            AddQuad(d0, d3, d2, d1, 1f);
        }

        public void AddDetailedEngine(Vector3 pos, float radius, float length, float matId = 0f, float glowMat = 3f)
        {
            float halfL = length * 0.5f;
            float zFront = pos.Z + halfL;
            float zBack = pos.Z - halfL;

            AddSmoothLoft(new()
            {
                (zBack,                radius * 0.85f, radius * 0.85f, pos.Y, 0.95f),
                (zBack + length * 0.2f, radius * 1.05f, radius * 1.05f, pos.Y, 0.92f),
                (zFront - length * 0.1f, radius * 1.00f, radius * 1.00f, pos.Y, 0.94f),
                (zFront,                radius * 0.75f, radius * 0.75f, pos.Y, 0.98f)
            }, 24, matId, closeNose: true, closeTail: false);

            AddCylinderY(pos + new Vector3(0f, 0f, -halfL * 0.2f), radius * 0.78f, radius * 0.70f, length * 0.6f, 20, 1f);
            AddTorusXY(new Vector3(pos.X, pos.Y, zBack + 0.08f), radius * 0.55f, radius * 0.08f, 20, 8, 2f);
            AddSmoothEllipsoid(new Vector3(pos.X, pos.Y, zBack + 0.02f), new Vector3(radius * 0.68f, radius * 0.68f, 0.05f), glowMat, 8, 18);
        }

        public void AddDetailedTurret(Vector3 pos, float scale = 1f, float turretMat = 0f)
        {
            AddCylinderY(pos + new Vector3(0f, 0.02f * scale, 0f), 0.22f * scale, 0.20f * scale, 0.04f * scale, 12, 1f);
            AddSmoothEllipsoid(pos + new Vector3(0f, 0.09f * scale, 0f), new Vector3(0.18f, 0.10f, 0.20f) * scale, turretMat, 10, 16);
            AddSmoothEllipsoid(pos + new Vector3(0f, 0.15f * scale, 0.08f * scale), new Vector3(0.06f, 0.03f, 0.04f) * scale, 2f, 6, 12);
            for (float side = -1f; side <= 1f; side += 2f)
            {
                var bPos = pos + new Vector3(side * 0.06f * scale, 0.09f * scale, 0.18f * scale);
                AddCylinderY(bPos + new Vector3(0f, 0f, 0.15f * scale), 0.024f * scale, 0.020f * scale, 0.32f * scale, 10, 4f);
                AddTorusXY(bPos + new Vector3(0f, 0f, 0.30f * scale), 0.028f * scale, 0.008f * scale, 10, 6, 2f);
            }
        }

        public void AddStructuralTruss(Vector3 start, Vector3 end, float width = 0.04f, float matId = 1f)
        {
            var dir = end - start;
            float len = dir.Length;
            if (len < 1e-4f) return;
            var mid = (start + end) * 0.5f;
            float yaw = MathF.Atan2(dir.X, dir.Z);
            float pitch = -MathF.Asin(Math.Clamp(dir.Y / len, -1f, 1f));
            AddBox(mid, new Vector3(width, width, len * 0.5f), matId, yaw, pitch, 0f);
        }

        public void AddPressurizedOreTank(Vector3 pos, float radius, float length, float matId = 1f, float accentMat = 2f)
        {
            float halfL = length * 0.5f;
            AddCylinderY(pos, radius, radius, length, 20, matId);
            AddSmoothEllipsoid(pos + new Vector3(0f, 0f,  halfL), new Vector3(radius, radius, radius * 0.45f), matId, 8, 16);
            AddSmoothEllipsoid(pos + new Vector3(0f, 0f, -halfL), new Vector3(radius, radius, radius * 0.45f), matId, 8, 16);
            for (float z = -halfL * 0.6f; z <= halfL * 0.65f; z += halfL * 0.6f)
            {
                AddTorusXY(pos + new Vector3(0f, 0f, z), radius * 1.02f, 0.025f, 20, 8, 0f);
            }
            AddBox(pos + new Vector3(0f, radius * 0.98f, 0f), new Vector3(radius * 0.15f, 0.015f, halfL * 0.8f), accentMat);
        }
    }

    public static MeshData CreateShipMesh(int hullShapeId)
    {
        var b = new MeshBuilder();
        switch (hullShapeId)
        {
            case 0: // Corvette (Drifter Mk I) - sleek aerospace starfighter
                b.AddSmoothLoft(new()
                {
                    (-1.45f, 0.30f, 0.18f, 0.00f, 0.94f),
                    (-0.60f, 0.52f, 0.28f, 0.04f, 0.90f),
                    ( 0.40f, 0.38f, 0.20f, 0.02f, 0.94f),
                    ( 1.35f, 0.13f, 0.08f, -0.02f, 0.98f),
                    ( 1.80f, 0.02f, 0.02f, -0.03f, 1.00f)
                }, 28, 0f);
                b.AddDorsalSpine(-1.10f, 0.10f, 0.22f, 0.14f, 0.14f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.22f, 0.35f), new Vector3(0.20f, 0.09f, 0.44f), 2f); // Cockpit visor
                b.AddAirfoilWing( 1f, 0.38f, 1.65f,  0.34f, -0.92f, -0.22f, -1.24f, 0.00f, -0.08f, 0.08f, 0.03f, 0f);
                b.AddAirfoilWing(-1f, 0.38f, 1.65f,  0.34f, -0.92f, -0.22f, -1.24f, 0.00f, -0.08f, 0.08f, 0.03f, 0f);
                b.AddDetailedEngine(new Vector3(-0.36f, -0.02f, -1.25f), 0.20f, 0.85f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.36f, -0.02f, -1.25f), 0.20f, 0.85f, 0f, 3f);
                b.AddDetailedTurret(new Vector3(-0.34f, 0.18f, -0.15f), 0.70f, 0f);
                b.AddDetailedTurret(new Vector3( 0.34f, 0.18f, -0.15f), 0.70f, 0f);
                break;

            case 1: // Mining Frigate (Prospector / Harvester Mk II) - catamaran extraction rig
                b.AddSmoothLoft(new()
                {
                    (-1.48f, 0.56f, 0.34f, 0.00f, 0.92f),
                    (-0.35f, 0.74f, 0.44f, 0.04f, 0.90f),
                    ( 0.68f, 0.58f, 0.34f, 0.02f, 0.92f),
                    ( 1.24f, 0.24f, 0.16f, 0.00f, 0.98f)
                }, 28, 0f);
                b.AddStructuralTruss(new Vector3(-0.45f, 0f, 0.50f), new Vector3(-0.85f, 0f, 1.40f), 0.05f, 0f);
                b.AddStructuralTruss(new Vector3( 0.45f, 0f, 0.50f), new Vector3( 0.85f, 0f, 1.40f), 0.05f, 0f);
                b.AddSmoothLoft(new()
                {
                    (0.35f, 0.14f, 0.13f, 0.02f, 1f),
                    (1.25f, 0.17f, 0.15f, 0.02f, 1f),
                    (2.12f, 0.11f, 0.11f, 0.02f, 1f)
                }, 18, 0f);
                b.AddTorusXY(new Vector3(-0.78f, 0.02f, 1.92f), 0.20f, 0.04f, 24, 10, 2f);
                b.AddTorusXY(new Vector3( 0.78f, 0.02f, 1.92f), 0.20f, 0.04f, 24, 10, 2f);
                b.AddPressurizedOreTank(new Vector3(-0.88f, -0.04f, -0.45f), 0.26f, 1.05f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3( 0.88f, -0.04f, -0.45f), 0.26f, 1.05f, 0f, 2f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.38f, 0.20f), new Vector3(0.26f, 0.12f, 0.42f), 2f);
                b.AddDetailedEngine(new Vector3(-0.46f, 0f, -1.42f), 0.24f, 0.90f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.46f, 0f, -1.42f), 0.24f, 0.90f, 0f, 3f);
                break;

            case 2: // Mining Barge / Exhumer (Excavator / Vanguard / Sovereign Bore) - heavy strip-miner
                b.AddSmoothLoft(new()
                {
                    (-2.05f, 0.92f, 0.54f, 0.00f, 0.88f),
                    (-0.50f, 1.18f, 0.64f, 0.05f, 0.86f),
                    ( 0.95f, 0.94f, 0.52f, 0.02f, 0.90f),
                    ( 1.90f, 0.52f, 0.30f, 0.00f, 0.96f)
                }, 30, 0f);
                b.AddDorsalSpine(-1.65f, 0.85f, 0.58f, 0.18f, 0.30f);
                b.AddStructuralTruss(new Vector3(-0.80f, 0f, 0.80f), new Vector3(-1.42f, 0f, 2.30f), 0.06f, 0f);
                b.AddStructuralTruss(new Vector3( 0.80f, 0f, 0.80f), new Vector3( 1.42f, 0f, 2.30f), 0.06f, 0f);
                b.AddTorusXY(new Vector3(-1.42f, 0.04f, 2.48f), 0.30f, 0.06f, 28, 12, 2f);
                b.AddTorusXY(new Vector3( 1.42f, 0.04f, 2.48f), 0.30f, 0.06f, 28, 12, 2f);
                b.AddPressurizedOreTank(new Vector3(-0.52f, 0.40f, 0.20f), 0.30f, 1.15f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3( 0.52f, 0.40f, 0.20f), 0.30f, 1.15f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3(-0.52f, 0.40f, -1.05f), 0.30f, 1.15f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3( 0.52f, 0.40f, -1.05f), 0.30f, 1.15f, 0f, 2f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.60f, -0.35f), new Vector3(0.42f, 0.18f, 0.62f), 2f);
                b.AddAntennaMast(new Vector3(0.40f, 0.78f, -0.72f), 0.60f);
                b.AddDetailedEngine(new Vector3(-0.70f, 0f, -1.96f), 0.32f, 1.10f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.00f, 0f, -2.04f), 0.34f, 1.15f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.70f, 0f, -1.96f), 0.32f, 1.10f, 0f, 3f);
                break;

            case 3: // Combat Frigate / Destroyer (Viper / Talon) - sleek railgun gunship
                b.AddSmoothLoft(new()
                {
                    (-1.66f, 0.44f, 0.26f, 0.00f, 0.94f),
                    (-0.55f, 0.64f, 0.36f, 0.04f, 0.90f),
                    ( 0.68f, 0.46f, 0.26f, 0.02f, 0.92f),
                    ( 1.72f, 0.16f, 0.10f, 0.00f, 0.98f),
                    ( 2.24f, 0.02f, 0.02f, 0.00f, 1.00f)
                }, 28, 0f);
                b.AddDorsalSpine(-1.35f, 0.40f, 0.32f, 0.14f, 0.16f);
                b.AddAirfoilWing( 1f, 0.44f, 1.96f,  0.54f, -0.88f, 0.92f, -0.56f, 0.00f, 0.18f, 0.10f, 0.03f, 0f);
                b.AddAirfoilWing(-1f, 0.44f, 1.96f,  0.54f, -0.88f, 0.92f, -0.56f, 0.00f, 0.18f, 0.10f, 0.03f, 0f);
                b.AddDetailedTurret(new Vector3(-0.40f, 0.24f,  0.18f), 0.85f, 0f);
                b.AddDetailedTurret(new Vector3( 0.40f, 0.24f,  0.18f), 0.85f, 0f);
                b.AddDetailedTurret(new Vector3( 0.00f, 0.36f, -0.45f), 0.90f, 0f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.26f, 0.45f), new Vector3(0.20f, 0.10f, 0.44f), 2f);
                b.AddDetailedEngine(new Vector3(-0.40f, 0f, -1.52f), 0.22f, 0.90f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.40f, 0f, -1.52f), 0.22f, 0.90f, 0f, 3f);
                break;

            case 4: // Cruiser / Battlecruiser (Corsair / Bastion) - sleek trident warship (NO blocky boxes!)
                b.AddSmoothLoft(new()
                {
                    (-2.45f, 0.78f, 0.44f, 0.00f, 0.92f),
                    (-0.85f, 1.10f, 0.60f, 0.06f, 0.88f),
                    ( 0.90f, 0.88f, 0.46f, 0.02f, 0.90f),
                    ( 2.15f, 0.42f, 0.20f, 0.00f, 0.96f),
                    ( 2.85f, 0.05f, 0.04f, 0.00f, 1.00f)
                }, 32, 0f);
                b.AddDorsalSpine(-2.0f, 1.25f, 0.52f, 0.18f, 0.26f);
                b.AddAirfoilWing( 1f, 0.80f, 2.55f,  0.72f, -1.25f, -0.25f, -1.78f, 0.00f, -0.14f, 0.15f, 0.04f, 0f);
                b.AddAirfoilWing(-1f, 0.80f, 2.55f,  0.72f, -1.25f, -0.25f, -1.78f, 0.00f, -0.14f, 0.15f, 0.04f, 0f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.65f,  0.14f), new Vector3(0.28f, 0.10f, 0.42f), 2f); // Integrated bridge visor
                b.AddDetailedTurret(new Vector3(-0.66f, 0.38f,  0.65f), 1.10f, 0f);
                b.AddDetailedTurret(new Vector3( 0.66f, 0.38f,  0.65f), 1.10f, 0f);
                b.AddDetailedTurret(new Vector3(-0.76f, 0.42f, -0.55f), 1.10f, 0f);
                b.AddDetailedTurret(new Vector3( 0.76f, 0.42f, -0.55f), 1.10f, 0f);
                b.AddAntennaMast(new Vector3(0f, 0.78f, -0.68f), 0.70f);
                b.AddDetailedEngine(new Vector3(-0.64f, 0.00f, -2.22f), 0.32f, 1.15f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.00f, 0.12f, -2.28f), 0.36f, 1.22f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.64f, 0.00f, -2.22f), 0.32f, 1.15f, 0f, 3f);
                break;

            case 5: // Battleship (Colossus) - cathedral flagship warship
                b.AddSmoothLoft(new()
                {
                    (-3.18f, 1.16f, 0.68f, 0.00f, 0.90f),
                    (-1.20f, 1.54f, 0.86f, 0.08f, 0.86f),
                    ( 1.15f, 1.30f, 0.72f, 0.04f, 0.88f),
                    ( 2.75f, 0.74f, 0.40f, 0.00f, 0.94f),
                    ( 3.60f, 0.14f, 0.10f, 0.00f, 0.98f)
                }, 32, 0f);
                b.AddDorsalSpine(-2.65f, 2.25f, 0.78f, 0.24f, 0.36f);
                b.AddSmoothEllipsoid(new Vector3(-1.38f, 0.04f, 0.48f), new Vector3(0.46f, 0.36f, 1.95f), 0f);
                b.AddSmoothEllipsoid(new Vector3( 1.38f, 0.04f, 0.48f), new Vector3(0.46f, 0.36f, 1.95f), 0f);
                b.AddSmoothEllipsoid(new Vector3(0f, 1.10f, -0.10f), new Vector3(0.40f, 0.12f, 0.42f), 2f);
                b.AddDetailedTurret(new Vector3(-1.05f, 0.54f,  1.25f), 1.40f, 0f);
                b.AddDetailedTurret(new Vector3( 1.05f, 0.54f,  1.25f), 1.40f, 0f);
                b.AddDetailedTurret(new Vector3(-1.20f, 0.58f, -0.35f), 1.40f, 0f);
                b.AddDetailedTurret(new Vector3( 1.20f, 0.58f, -0.35f), 1.40f, 0f);
                b.AddDetailedTurret(new Vector3( 0.00f, 1.25f, -0.85f), 1.50f, 0f);
                b.AddAirfoilWing( 1f, 1.25f, 3.05f, 0.62f, -1.68f, -0.68f, -2.42f, 0f, 0.14f, 0.22f, 0.06f, 0f);
                b.AddAirfoilWing(-1f, 1.25f, 3.05f, 0.62f, -1.68f, -0.68f, -2.42f, 0f, 0.14f, 0.22f, 0.06f, 0f);
                b.AddAntennaMast(new Vector3(-0.35f, 1.25f, -1.10f), 0.90f);
                b.AddAntennaMast(new Vector3( 0.35f, 1.25f, -1.10f), 0.90f);
                b.AddDetailedEngine(new Vector3(-0.98f,  0.10f, -3.00f), 0.38f, 1.40f, 0f, 3f);
                b.AddDetailedEngine(new Vector3(-0.34f, -0.06f, -3.10f), 0.42f, 1.45f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.34f, -0.06f, -3.10f), 0.42f, 1.45f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.98f,  0.10f, -3.00f), 0.38f, 1.40f, 0f, 3f);
                break;

            case 6: // Explorer (Specter) - covert stealth exploration frigate
                b.AddSmoothLoft(new()
                {
                    (-1.35f, 0.35f, 0.20f, 0.00f, 0.94f),
                    (-0.45f, 0.44f, 0.24f, 0.04f, 0.90f),
                    ( 0.45f, 0.32f, 0.16f, 0.02f, 0.94f),
                    ( 1.45f, 0.08f, 0.04f, -0.02f, 0.98f)
                }, 28, 0f);
                b.AddDorsalSpine(-1.05f, 0.12f, 0.20f, 0.12f, 0.12f);
                b.AddTorusXZ(new Vector3(0f, 0.08f, 0.20f), 0.95f, 0.05f, 32, 10, 2f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.18f, 0.45f), new Vector3(0.18f, 0.08f, 0.35f), 2f);
                b.AddAirfoilWing( 1f, 0.34f, 1.45f, 0.25f, -0.75f, -0.18f, -1.05f, 0f, -0.06f, 0.06f, 0.02f, 0f);
                b.AddAirfoilWing(-1f, 0.34f, 1.45f, 0.25f, -0.75f, -0.18f, -1.05f, 0f, -0.06f, 0.06f, 0.02f, 0f);
                b.AddDetailedEngine(new Vector3(0f, 0f, -1.15f), 0.22f, 0.85f, 0f, 3f);
                break;

            case 7: // Hauler (Titan Freighter) - heavy industrial container vessel
                b.AddCylinderY(new Vector3(0f, 0f, -0.20f), 0.65f, 0.65f, 3.20f, 16, 0f);
                b.AddPressurizedOreTank(new Vector3(-0.55f, 0f, -0.45f), 0.38f, 1.45f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3( 0.55f, 0f, -0.45f), 0.38f, 1.45f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3(-0.55f, 0f,  0.45f), 0.38f, 1.45f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3( 0.55f, 0f,  0.45f), 0.38f, 1.45f, 0f, 2f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.45f, 1.35f), new Vector3(0.35f, 0.16f, 0.45f), 2f);
                b.AddDetailedEngine(new Vector3(-0.48f, 0f, -1.85f), 0.32f, 1.05f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.48f, 0f, -1.85f), 0.32f, 1.05f, 0f, 3f);
                break;

            case 8: // Capital Dreadnought (Aegis Sovereign) - heavy siege flagship
                b.AddSmoothLoft(new()
                {
                    (-3.50f, 1.35f, 0.75f, 0.00f, 0.88f),
                    (-1.45f, 1.75f, 0.95f, 0.08f, 0.85f),
                    ( 1.35f, 1.45f, 0.80f, 0.05f, 0.88f),
                    ( 3.10f, 0.85f, 0.48f, 0.00f, 0.94f)
                }, 32, 0f);
                b.AddDorsalSpine(-2.85f, 2.45f, 0.85f, 0.28f, 0.42f);
                b.AddBeveledArmorPlate(new Vector3(-1.85f, 0.10f, 0.40f), new Vector3(1.25f, 0.90f, 5.10f), 0.10f, 0f);
                b.AddBeveledArmorPlate(new Vector3( 1.85f, 0.10f, 0.40f), new Vector3(1.25f, 0.90f, 5.10f), 0.10f, 0f);
                b.AddTorusXZ(new Vector3(0f, 0.20f, -0.10f), 2.20f, 0.08f, 48, 12, 2f);
                b.AddDetailedTurret(new Vector3(-1.25f, 0.65f,  1.45f), 1.65f, 0f);
                b.AddDetailedTurret(new Vector3( 1.25f, 0.65f,  1.45f), 1.65f, 0f);
                b.AddDetailedTurret(new Vector3(-1.35f, 0.70f, -0.45f), 1.65f, 0f);
                b.AddDetailedTurret(new Vector3( 1.35f, 0.70f, -0.45f), 1.65f, 0f);
                b.AddDetailedTurret(new Vector3( 0.00f, 1.55f, -1.05f), 1.80f, 0f);
                b.AddDetailedEngine(new Vector3(-1.10f,  0.10f, -3.40f), 0.44f, 1.55f, 0f, 3f);
                b.AddDetailedEngine(new Vector3(-0.36f, -0.06f, -3.52f), 0.48f, 1.60f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.36f, -0.06f, -3.52f), 0.48f, 1.60f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 1.10f,  0.10f, -3.40f), 0.44f, 1.55f, 0f, 3f);
                break;

            case 9: // Alien Xenorift Biomechanical Vessel - organic mantis & bio-core halo
                b.AddSmoothLoft(new()
                {
                    (-2.15f, 0.24f, 0.20f, 0.05f, 1.00f),
                    (-0.85f, 0.86f, 0.52f, 0.14f, 0.96f),
                    ( 0.45f, 0.96f, 0.58f, 0.10f, 0.94f),
                    ( 1.65f, 0.42f, 0.26f, -0.04f, 0.98f),
                    ( 2.40f, 0.04f, 0.04f, -0.10f, 1.00f)
                }, 30, 0f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.22f, 0.35f), new Vector3(0.42f, 0.36f, 0.54f), 2f);
                b.AddTorusXZ(new Vector3(0f, 0.08f, 0.10f), 1.48f, 0.09f, 44, 14, 2f);
                b.AddAirfoilWing( 1f, 0.52f, 2.38f, 1.05f, -0.45f,  1.88f,  0.12f, 0.04f,  0.34f, 0.12f, 0.04f, 1f);
                b.AddAirfoilWing(-1f, 0.52f, 2.38f, 1.05f, -0.45f,  1.88f,  0.12f, 0.04f,  0.34f, 0.12f, 0.04f, 1f);
                b.AddAirfoilWing( 1f, 0.45f, 1.75f, -0.60f, -1.75f, -1.15f, -2.05f, 0f, -0.26f, 0.09f, 0.03f, 0f);
                b.AddAirfoilWing(-1f, 0.45f, 1.75f, -0.60f, -1.75f, -1.15f, -2.05f, 0f, -0.26f, 0.09f, 0.03f, 0f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.06f, -2.18f), new Vector3(0.32f, 0.28f, 0.36f), 3f);
                break;

            case 10: // Pirate Raider / Frigate - aggressive obsidian double-pronged warship
                b.AddSmoothLoft(new()
                {
                    (-1.35f, 0.44f, 0.22f, 0.00f, 0.90f),
                    (-0.35f, 0.52f, 0.28f, 0.04f, 0.88f),
                    ( 0.55f, 0.32f, 0.18f, 0.02f, 0.92f),
                    ( 1.60f, 0.08f, 0.05f, 0.00f, 1.00f)
                }, 28, 1f);
                b.AddSmoothLoft(new()
                {
                    (0.40f, 0.08f, 0.08f, 0.00f, 1f),
                    (1.45f, 0.14f, 0.10f, 0.02f, 1f),
                    (2.25f, 0.02f, 0.02f, 0.04f, 1f)
                }, 16, 0f);
                b.AddAirfoilWing( 1f, 0.35f, 1.85f,  0.42f, -0.85f, 1.15f, -0.45f, 0.00f, 0.15f, 0.09f, 0.02f, 1f);
                b.AddAirfoilWing(-1f, 0.35f, 1.85f,  0.42f, -0.85f, 1.15f, -0.45f, 0.00f, 0.15f, 0.09f, 0.02f, 1f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.24f, 0.32f), new Vector3(0.18f, 0.10f, 0.42f), 2f);
                b.AddDetailedEngine(new Vector3(-0.32f, 0f, -1.35f), 0.24f, 0.90f, 1f, 3f);
                b.AddDetailedEngine(new Vector3( 0.32f, 0f, -1.35f), 0.24f, 0.90f, 1f, 3f);
                break;

            case 11: // Pirate Ravager / Cruiser - brutalist battle-cruiser with exposed reactor
                b.AddSmoothLoft(new()
                {
                    (-2.15f, 0.82f, 0.48f, 0.00f, 0.88f),
                    (-0.65f, 1.12f, 0.58f, 0.05f, 0.86f),
                    ( 0.85f, 0.88f, 0.44f, 0.02f, 0.90f),
                    ( 2.05f, 0.35f, 0.20f, 0.00f, 0.96f)
                }, 30, 1f);
                b.AddDorsalSpine(-1.8f, 1.1f, 0.52f, 0.16f, 0.24f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.15f, 0.10f), new Vector3(0.52f, 0.32f, 0.65f), 3f); // Exposed reactor
                b.AddAirfoilWing( 1f, 0.75f, 2.35f,  0.65f, -1.15f, -0.35f, -1.65f, 0.00f, -0.12f, 0.14f, 0.03f, 1f);
                b.AddAirfoilWing(-1f, 0.75f, 2.35f,  0.65f, -1.15f, -0.35f, -1.65f, 0.00f, -0.12f, 0.14f, 0.03f, 1f);
                b.AddDetailedTurret(new Vector3(-0.55f, 0.44f,  0.55f), 1.15f, 1f);
                b.AddDetailedTurret(new Vector3( 0.55f, 0.44f,  0.55f), 1.15f, 1f);
                b.AddDetailedEngine(new Vector3(-0.58f, 0.00f, -2.10f), 0.32f, 1.15f, 1f, 3f);
                b.AddDetailedEngine(new Vector3( 0.00f, 0.12f, -2.15f), 0.36f, 1.20f, 1f, 3f);
                b.AddDetailedEngine(new Vector3( 0.58f, 0.00f, -2.10f), 0.32f, 1.15f, 1f, 3f);
                break;

            default: // case 12: Pirate Abyssal Dreadnought / Boss - spiked battle-fortress
                b.AddSmoothLoft(new()
                {
                    (-3.85f, 1.48f, 0.82f, 0.00f, 0.86f),
                    (-1.75f, 1.95f, 1.02f, 0.08f, 0.84f),
                    ( 0.75f, 1.68f, 0.90f, 0.06f, 0.86f),
                    ( 2.95f, 1.05f, 0.58f, 0.02f, 0.92f),
                    ( 4.15f, 0.28f, 0.20f, -0.02f, 0.98f)
                }, 32, 1f);
                b.AddSmoothLoft(new()
                {
                    (-2.50f, 0.42f, 0.38f, 0.10f, 0.88f),
                    ( 0.40f, 0.55f, 0.48f, 0.12f, 0.88f),
                    ( 4.35f, 0.16f, 0.18f, 0.04f, 0.96f)
                }, 22, 0f);
                b.AddTorusXY(new Vector3(-0.45f, 0.05f, 4.10f), 0.24f, 0.06f, 24, 10, 2f);
                b.AddTorusXY(new Vector3( 0.45f, 0.05f, 4.10f), 0.24f, 0.06f, 24, 10, 2f);
                b.AddAirfoilWing( 1f, 1.55f, 3.65f,  1.10f, -2.25f, -0.85f, -3.10f, 0.05f, 0.20f, 0.25f, 0.07f, 1f);
                b.AddAirfoilWing(-1f, 1.55f, 3.65f,  1.10f, -2.25f, -0.85f, -3.10f, 0.05f, 0.20f, 0.25f, 0.07f, 1f);
                b.AddBeveledArmorPlate(new Vector3(-1.65f, 0.08f, 0.50f), new Vector3(1.18f, 0.84f, 4.80f), 0.08f, 1f);
                b.AddBeveledArmorPlate(new Vector3( 1.65f, 0.08f, 0.50f), new Vector3(1.18f, 0.84f, 4.80f), 0.08f, 1f);
                b.AddDetailedTurret(new Vector3(-1.35f, 0.68f,  1.55f), 1.60f, 1f);
                b.AddDetailedTurret(new Vector3( 1.35f, 0.68f,  1.55f), 1.60f, 1f);
                b.AddDetailedTurret(new Vector3(-1.45f, 0.72f, -0.50f), 1.60f, 1f);
                b.AddDetailedTurret(new Vector3( 1.45f, 0.72f, -0.50f), 1.60f, 1f);
                b.AddDetailedTurret(new Vector3( 0.00f, 1.62f, -1.15f), 1.75f, 1f);
                b.AddDetailedEngine(new Vector3(-1.18f,  0.10f, -3.75f), 0.46f, 1.68f, 1f, 3f);
                b.AddDetailedEngine(new Vector3(-0.40f, -0.06f, -3.88f), 0.50f, 1.72f, 1f, 3f);
                b.AddDetailedEngine(new Vector3( 0.40f, -0.06f, -3.88f), 0.50f, 1.72f, 1f, 3f);
                b.AddDetailedEngine(new Vector3( 1.18f,  0.10f, -3.75f), 0.46f, 1.68f, 1f, 3f);
                break;

            case 13: // Frostbite Cryo-Barge - specialized industrial ice mining vessel
                b.AddSmoothLoft(new()
                {
                    (-2.15f, 0.95f, 0.52f, 0.00f, 0.90f),
                    (-0.55f, 1.20f, 0.62f, 0.04f, 0.88f),
                    ( 0.90f, 0.96f, 0.48f, 0.02f, 0.92f),
                    ( 1.95f, 0.50f, 0.28f, 0.00f, 0.96f)
                }, 30, 0f);
                b.AddDorsalSpine(-1.75f, 0.88f, 0.55f, 0.16f, 0.28f);
                b.AddStructuralTruss(new Vector3(-0.85f, 0f, 0.70f), new Vector3(-1.50f, 0f, 2.45f), 0.06f, 0f);
                b.AddStructuralTruss(new Vector3( 0.85f, 0f, 0.70f), new Vector3( 1.50f, 0f, 2.45f), 0.06f, 0f);
                b.AddTorusXY(new Vector3(-1.50f, 0.04f, 2.60f), 0.34f, 0.06f, 28, 12, 2f);
                b.AddTorusXY(new Vector3( 1.50f, 0.04f, 2.60f), 0.34f, 0.06f, 28, 12, 2f);
                b.AddPressurizedOreTank(new Vector3(-0.55f, 0.42f, 0.25f), 0.34f, 1.25f, 0f, 2f);
                b.AddPressurizedOreTank(new Vector3( 0.55f, 0.42f, 0.25f), 0.34f, 1.25f, 0f, 2f);
                b.AddSmoothEllipsoid(new Vector3(0f, 0.62f, -0.30f), new Vector3(0.44f, 0.18f, 0.65f), 2f);
                b.AddDetailedEngine(new Vector3(-0.72f, 0f, -2.00f), 0.34f, 1.15f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.00f, 0.10f, -2.08f), 0.38f, 1.22f, 0f, 3f);
                b.AddDetailedEngine(new Vector3( 0.72f, 0f, -2.00f), 0.34f, 1.15f, 0f, 3f);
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
