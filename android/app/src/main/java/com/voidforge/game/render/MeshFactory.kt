package com.voidforge.game.render

import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.FloatBuffer
import kotlin.math.*
import kotlin.random.Random

/**
 * 10 floats per vertex (stride = 40 bytes):
 * (x, y, z, nx, ny, nz, r, g, b, emissive)
 */
data class MeshData(
    val buffer: FloatBuffer,
    val vertexCount: Int,
    var vboId: Int = 0
)

private data class AeroStation(
    val z: Float,
    val halfW: Float,
    val topH: Float,
    val botH: Float,
    val yOff: Float = 0f
)

object MeshFactory {

    private fun toFloatBuffer(data: FloatArray): FloatBuffer {
        val bb = ByteBuffer.allocateDirect(data.size * 4).order(ByteOrder.nativeOrder())
        val fb = bb.asFloatBuffer()
        fb.put(data)
        fb.position(0)
        return fb
    }

    private class MeshBuilder {
        private val data = ArrayList<Float>(16384)

        fun pushVertex(
            x: Float, y: Float, z: Float,
            nx: Float, ny: Float, nz: Float,
            r: Float, g: Float, b: Float, em: Float
        ) {
            data.add(x); data.add(y); data.add(z)
            data.add(nx); data.add(ny); data.add(nz)
            data.add(r); data.add(g); data.add(b); data.add(em)
        }

        fun addTri(
            ax: Float, ay: Float, az: Float,
            bx: Float, by: Float, bz: Float,
            cx: Float, cy: Float, cz: Float,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            val ux = bx - ax; val uy = by - ay; val uz = bz - az
            val vx = cx - ax; val vy = cy - ay; val vz = cz - az
            var nx = uy * vz - uz * vy
            var ny = uz * vx - ux * vz
            var nz = ux * vy - uy * vx
            val len = sqrt(nx * nx + ny * ny + nz * nz).coerceAtLeast(1e-5f)
            nx /= len; ny /= len; nz /= len
            pushVertex(ax, ay, az, nx, ny, nz, r, g, b, em)
            pushVertex(bx, by, bz, nx, ny, nz, r, g, b, em)
            pushVertex(cx, cy, cz, nx, ny, nz, r, g, b, em)
        }

        fun addQuad(
            ax: Float, ay: Float, az: Float,
            bx: Float, by: Float, bz: Float,
            cx: Float, cy: Float, cz: Float,
            dx: Float, dy: Float, dz: Float,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            addTri(ax, ay, az, bx, by, bz, cx, cy, cz, r, g, b, em)
            addTri(ax, ay, az, cx, cy, cz, dx, dy, dz, r, g, b, em)
        }

        fun addQuadV(
            a: Triple<Float, Float, Float>,
            b2: Triple<Float, Float, Float>,
            c: Triple<Float, Float, Float>,
            d: Triple<Float, Float, Float>,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            addQuad(
                a.first, a.second, a.third,
                b2.first, b2.second, b2.third,
                c.first, c.second, c.third,
                d.first, d.second, d.third,
                r, g, b, em
            )
        }

        fun addBox(
            cx: Float, cy: Float, cz: Float,
            sx: Float, sy: Float, sz: Float,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            addRotatedBox(cx, cy, cz, sx, sy, sz, 0f, 0f, 0f, r, g, b, em)
        }

        fun addRotatedBox(
            cx: Float, cy: Float, cz: Float,
            sx: Float, sy: Float, sz: Float,
            rotX: Float = 0f, rotY: Float = 0f, rotZ: Float = 0f,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            fun xf(lx: Float, ly: Float, lz: Float): Triple<Float, Float, Float> {
                var x = lx; var y = ly; var z = lz
                if (rotX != 0f) {
                    val c = cos(rotX); val s = sin(rotX)
                    val ny = y * c - z * s; val nz = y * s + z * c
                    y = ny; z = nz
                }
                if (rotY != 0f) {
                    val c = cos(rotY); val s = sin(rotY)
                    val nx = x * c + z * s; val nz = -x * s + z * c
                    x = nx; z = nz
                }
                if (rotZ != 0f) {
                    val c = cos(rotZ); val s = sin(rotZ)
                    val nx = x * c - y * s; val ny = x * s + y * c
                    x = nx; y = ny
                }
                return Triple(cx + x, cy + y, cz + z)
            }

            val p000 = xf(-sx, -sy, -sz)
            val p100 = xf(sx, -sy, -sz)
            val p110 = xf(sx, sy, -sz)
            val p010 = xf(-sx, sy, -sz)
            val p001 = xf(-sx, -sy, sz)
            val p101 = xf(sx, -sy, sz)
            val p111 = xf(sx, sy, sz)
            val p011 = xf(-sx, sy, sz)

            fun q(a: Triple<Float, Float, Float>, b2: Triple<Float, Float, Float>, c: Triple<Float, Float, Float>, d: Triple<Float, Float, Float>, shade: Float) {
                addQuadV(a, b2, c, d, r * shade, g * shade, b * shade, em)
            }
            q(p001, p101, p111, p011, 1.00f)
            q(p100, p000, p010, p110, 0.90f)
            q(p011, p111, p110, p010, 1.06f)
            q(p000, p100, p101, p001, 0.78f)
            q(p000, p001, p011, p010, 0.92f)
            q(p101, p100, p110, p111, 0.92f)
        }

        /**
         * Smooth 20-segment super-ellipse aerodynamic fuselage lofted across Z stations.
         * Eliminates boxy octagon edges while preserving sleek sci-fi sculpted curves.
         */
        fun addSmoothAeroHull(
            stations: List<AeroStation>,
            r: Float, g: Float, b: Float,
            bellyR: Float = r * 0.76f, bellyG: Float = g * 0.76f, bellyB: Float = b * 0.76f,
            segs: Int = 20,
            sharpness: Float = 0.72f, // < 1.0 = slightly wide chined aero ellipse, 1.0 = pure ellipse
            em: Float = 0f,
            capFront: Boolean = true,
            capBack: Boolean = true
        ) {
            if (stations.size < 2) return
            fun signedPow(v: Float, p: Float): Float = sign(v) * abs(v).pow(p)

            fun ring(st: AeroStation): List<Triple<Float, Float, Float>> {
                val list = ArrayList<Triple<Float, Float, Float>>(segs)
                for (i in 0 until segs) {
                    val a = (2.0 * PI * i / segs).toFloat()
                    val ca = cos(a)
                    val sa = sin(a)
                    val px = signedPow(ca, sharpness) * st.halfW
                    val h = if (sa >= 0f) st.topH else st.botH
                    val py = st.yOff + signedPow(sa, sharpness) * h
                    list.add(Triple(px, py, st.z))
                }
                return list
            }

            val rings = stations.map { ring(it) }
            for (s in 0 until rings.size - 1) {
                val r0 = rings[s]
                val r1 = rings[s + 1]
                for (i in 0 until segs) {
                    val ni = (i + 1) % segs
                    val midY = (r0[i].second + r0[ni].second) * 0.5f - stations[s].yOff
                    val isBottom = midY < -0.02f
                    val shade = if (isBottom) 1.0f else (0.94f + 0.08f * max(0f, midY / stations[s].topH.coerceAtLeast(0.05f)))
                    val cr = (if (isBottom) bellyR else r * shade).coerceAtMost(1f)
                    val cg = (if (isBottom) bellyG else g * shade).coerceAtMost(1f)
                    val cb = (if (isBottom) bellyB else b * shade).coerceAtMost(1f)
                    addQuadV(r0[i], r0[ni], r1[ni], r1[i], cr, cg, cb, em)
                }
            }

            if (capBack) {
                val st = stations.first()
                val back = rings.first()
                for (i in 0 until segs) {
                    val ni = (i + 1) % segs
                    addTri(
                        0f, st.yOff, st.z,
                        back[ni].first, back[ni].second, back[ni].third,
                        back[i].first, back[i].second, back[i].third,
                        r * 0.78f, g * 0.78f, b * 0.78f, em
                    )
                }
            }
            if (capFront) {
                val st = stations.last()
                val front = rings.last()
                for (i in 0 until segs) {
                    val ni = (i + 1) % segs
                    addTri(
                        0f, st.yOff, st.z,
                        front[i].first, front[i].second, front[i].third,
                        front[ni].first, front[ni].second, front[ni].third,
                        r * 0.96f, g * 0.96f, b * 0.96f, em
                    )
                }
            }
        }

        /** Sleek curved glass canopy dome (half-ellipsoid). */
        fun addSmoothCanopy(
            cx: Float, cy: Float, cz: Float,
            rx: Float, ry: Float, rz: Float,
            r: Float, g: Float, b: Float,
            em: Float = 1.6f,
            stacks: Int = 6,
            slices: Int = 14
        ) {
            for (i in 0 until stacks) {
                val lat0 = (PI * 0.5 * i / stacks).toFloat()
                val lat1 = (PI * 0.5 * (i + 1) / stacks).toFloat()
                val cl0 = cos(lat0); val sl0 = sin(lat0)
                val cl1 = cos(lat1); val sl1 = sin(lat1)
                for (j in 0 until slices) {
                    val lon0 = (2.0 * PI * j / slices).toFloat()
                    val lon1 = (2.0 * PI * (j + 1) / slices).toFloat()
                    val p00 = Triple(cx + rx * cl0 * cos(lon0), cy + ry * sl0, cz + rz * cl0 * sin(lon0))
                    val p10 = Triple(cx + rx * cl1 * cos(lon0), cy + ry * sl1, cz + rz * cl1 * sin(lon0))
                    val p11 = Triple(cx + rx * cl1 * cos(lon1), cy + ry * sl1, cz + rz * cl1 * sin(lon1))
                    val p01 = Triple(cx + rx * cl0 * cos(lon1), cy + ry * sl0, cz + rz * cl0 * sin(lon1))
                    addQuadV(p00, p01, p11, p10, r, g, b, em)
                }
            }
        }

        /** Smooth cambered swept airfoil wing with rounded leading edge and tapered trailing edge. */
        fun addAirfoilWing(
            side: Float, // -1f = port, +1f = starboard
            rootX: Float, rootZFront: Float, rootZBack: Float, rootY: Float, rootThick: Float,
            tipX: Float, tipZFront: Float, tipZBack: Float, tipY: Float, tipThick: Float,
            r: Float, g: Float, b: Float, em: Float = 0f,
            chordSegs: Int = 8
        ) {
            fun profileRing(x: Float, zF: Float, zB: Float, y: Float, thick: Float): List<Triple<Float, Float, Float>> {
                val chord = (zF - zB).coerceAtLeast(0.05f)
                val pts = ArrayList<Triple<Float, Float, Float>>(chordSegs * 2)
                // Upper surface from leading edge (u=0) to trailing edge (u=1)
                for (i in 0..chordSegs) {
                    val u = i.toFloat() / chordSegs
                    val z = zF - u * chord
                    val t = sin(sqrt(u) * PI.toFloat()).coerceAtLeast(0.04f)
                    val camber = sin(u * PI.toFloat()) * thick * 0.22f
                    pts.add(Triple(x, y + thick * t + camber, z))
                }
                // Lower surface back from trailing edge to leading edge
                for (i in chordSegs - 1 downTo 1) {
                    val u = i.toFloat() / chordSegs
                    val z = zF - u * chord
                    val t = sin(sqrt(u) * PI.toFloat()).coerceAtLeast(0.04f)
                    val camber = sin(u * PI.toFloat()) * thick * 0.22f
                    pts.add(Triple(x, y - thick * 0.55f * t + camber, z))
                }
                return pts
            }

            val rootRing = profileRing(side * rootX, rootZFront, rootZBack, rootY, rootThick)
            val tipRing = profileRing(side * tipX, tipZFront, tipZBack, tipY, tipThick)
            val n = rootRing.size
            for (i in 0 until n) {
                val ni = (i + 1) % n
                if (side > 0f) {
                    addQuadV(rootRing[i], rootRing[ni], tipRing[ni], tipRing[i], r, g, b, em)
                } else {
                    addQuadV(rootRing[ni], rootRing[i], tipRing[i], tipRing[ni], r, g, b, em)
                }
            }
            // Cap wingtip cleanly
            val tipCenter = Triple(side * tipX, tipY, (tipZFront + tipZBack) * 0.5f)
            for (i in 0 until n) {
                val ni = (i + 1) % n
                if (side > 0f) {
                    addTri(
                        tipCenter.first, tipCenter.second, tipCenter.third,
                        tipRing[i].first, tipRing[i].second, tipRing[i].third,
                        tipRing[ni].first, tipRing[ni].second, tipRing[ni].third,
                        r * 0.92f, g * 0.92f, b * 0.92f, em
                    )
                } else {
                    addTri(
                        tipCenter.first, tipCenter.second, tipCenter.third,
                        tipRing[ni].first, tipRing[ni].second, tipRing[ni].third,
                        tipRing[i].first, tipRing[i].second, tipRing[i].third,
                        r * 0.92f, g * 0.92f, b * 0.92f, em
                    )
                }
            }
        }

        /** Smooth multi-tier lathe surface along Y axis from profile (radius, y). */
        fun addSmoothLatheY(
            profile: List<Pair<Float, Float>>,
            segs: Int = 32,
            r: Float, g: Float, b: Float, em: Float = 0f,
            capTop: Boolean = true, capBot: Boolean = true
        ) {
            if (profile.size < 2) return
            for (k in 0 until profile.size - 1) {
                val (r0, y0) = profile[k]
                val (r1, y1) = profile[k + 1]
                for (i in 0 until segs) {
                    val a0 = (2.0 * PI * i / segs).toFloat()
                    val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
                    val c0 = cos(a0); val s0 = sin(a0)
                    val c1 = cos(a1); val s1 = sin(a1)
                    addQuad(
                        r0 * c0, y0, r0 * s0,
                        r0 * c1, y0, r0 * s1,
                        r1 * c1, y1, r1 * s1,
                        r1 * c0, y1, r1 * s0,
                        r, g, b, em
                    )
                }
            }
            val (rBot, yBot) = profile.first()
            if (capBot && rBot > 0.002f) {
                for (i in 0 until segs) {
                    val a0 = (2.0 * PI * i / segs).toFloat()
                    val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
                    addTri(0f, yBot, 0f, rBot * cos(a0), yBot, rBot * sin(a0), rBot * cos(a1), yBot, rBot * sin(a1), r * 0.8f, g * 0.8f, b * 0.8f, em)
                }
            }
            val (rTop, yTop) = profile.last()
            if (capTop && rTop > 0.002f) {
                for (i in 0 until segs) {
                    val a0 = (2.0 * PI * i / segs).toFloat()
                    val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
                    addTri(0f, yTop, 0f, rTop * cos(a1), yTop, rTop * sin(a1), rTop * cos(a0), yTop, rTop * sin(a0), r * 1.04f, g * 1.04f, b * 1.04f, em)
                }
            }
        }

        /** Smooth curved torus in XZ plane (for Citadel rings, Explorer halo, Sov Hub). */
        fun addSmoothTorusXZ(
            cy: Float, majorR: Float, tubeRX: Float, tubeRY: Float,
            majorSegs: Int = 44, minorSegs: Int = 12,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            for (i in 0 until majorSegs) {
                val u0 = (2.0 * PI * i / majorSegs).toFloat()
                val u1 = (2.0 * PI * (i + 1) / majorSegs).toFloat()
                val cu0 = cos(u0); val su0 = sin(u0)
                val cu1 = cos(u1); val su1 = sin(u1)
                for (j in 0 until minorSegs) {
                    val v0 = (2.0 * PI * j / minorSegs).toFloat()
                    val v1 = (2.0 * PI * (j + 1) / minorSegs).toFloat()
                    fun pt(cu: Float, su: Float, v: Float): Triple<Float, Float, Float> {
                        val rad = majorR + tubeRX * cos(v)
                        return Triple(rad * cu, cy + tubeRY * sin(v), rad * su)
                    }
                    addQuadV(pt(cu0, su0, v0), pt(cu1, su1, v0), pt(cu1, su1, v1), pt(cu0, su0, v1), r, g, b, em)
                }
            }
        }

        /** Smooth curved torus in XY plane (for Stargates). */
        fun addSmoothTorusXY(
            cz: Float, majorR: Float, tubeRXY: Float, tubeRZ: Float,
            majorSegs: Int = 48, minorSegs: Int = 14,
            r: Float, g: Float, b: Float, em: Float = 0f
        ) {
            for (i in 0 until majorSegs) {
                val u0 = (2.0 * PI * i / majorSegs).toFloat()
                val u1 = (2.0 * PI * (i + 1) / majorSegs).toFloat()
                val cu0 = cos(u0); val su0 = sin(u0)
                val cu1 = cos(u1); val su1 = sin(u1)
                for (j in 0 until minorSegs) {
                    val v0 = (2.0 * PI * j / minorSegs).toFloat()
                    val v1 = (2.0 * PI * (j + 1) / minorSegs).toFloat()
                    fun pt(cu: Float, su: Float, v: Float): Triple<Float, Float, Float> {
                        val rad = majorR + tubeRXY * cos(v)
                        return Triple(rad * cu, rad * su, cz + tubeRZ * sin(v))
                    }
                    addQuadV(pt(cu0, su0, v0), pt(cu0, su0, v1), pt(cu1, su1, v1), pt(cu1, su1, v0), r, g, b, em)
                }
            }
        }

        fun addCylinderY(
            cx: Float, y0: Float, y1: Float, cz: Float,
            r0: Float, r1: Float, segs: Int,
            r: Float, g: Float, b: Float, em: Float = 0f,
            capTop: Boolean = true, capBot: Boolean = true
        ) {
            for (i in 0 until segs) {
                val a0 = (2.0 * PI * i / segs).toFloat()
                val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
                val c0 = cos(a0); val s0 = sin(a0)
                val c1 = cos(a1); val s1 = sin(a1)
                addQuad(
                    cx + r0 * c0, y0, cz + r0 * s0,
                    cx + r0 * c1, y0, cz + r0 * s1,
                    cx + r1 * c1, y1, cz + r1 * s1,
                    cx + r1 * c0, y1, cz + r1 * s0,
                    r, g, b, em
                )
                if (capTop && r1 > 0.001f) {
                    addTri(cx, y1, cz, cx + r1 * c1, y1, cz + r1 * s1, cx + r1 * c0, y1, cz + r1 * s0, r * 1.04f, g * 1.04f, b * 1.04f, em)
                }
                if (capBot && r0 > 0.001f) {
                    addTri(cx, y0, cz, cx + r0 * c0, y0, cz + r0 * s0, cx + r0 * c1, y0, cz + r0 * s1, r * 0.82f, g * 0.82f, b * 0.82f, em)
                }
            }
        }

        fun addCylinderZ(
            cx: Float, cy: Float, z0: Float, z1: Float,
            r0: Float, r1: Float, segs: Int,
            r: Float, g: Float, b: Float, em: Float = 0f,
            capFront: Boolean = true, capBack: Boolean = true
        ) {
            for (i in 0 until segs) {
                val a0 = (2.0 * PI * i / segs).toFloat()
                val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
                val c0 = cos(a0); val s0 = sin(a0)
                val c1 = cos(a1); val s1 = sin(a1)
                addQuad(
                    cx + r0 * c0, cy + r0 * s0, z0,
                    cx + r1 * c0, cy + r1 * s0, z1,
                    cx + r1 * c1, cy + r1 * s1, z1,
                    cx + r0 * c1, cy + r0 * s1, z0,
                    r, g, b, em
                )
                if (capFront && r1 > 0.001f) {
                    addTri(cx, cy, z1, cx + r1 * c0, cy + r1 * s0, z1, cx + r1 * c1, cy + r1 * s1, z1, r, g, b, em)
                }
                if (capBack && r0 > 0.001f) {
                    addTri(cx, cy, z0, cx + r0 * c1, cy + r0 * s1, z0, cx + r0 * c0, cy + r0 * s0, z0, r * 0.75f, g * 0.75f, b * 0.75f, em)
                }
            }
        }

        /** Smooth armored thruster nacelle with recessed dark inner shroud and glowing plasma turbine core. */
        fun addEngineNacelle(
            cx: Float, cy: Float, zBack: Float, zFront: Float,
            radius: Float,
            cowlingColor: Triple<Float, Float, Float>,
            glowColor: Triple<Float, Float, Float>,
            em: Float = 1.65f
        ) {
            addCylinderZ(
                cx, cy, zBack, zFront,
                radius * 0.90f, radius, 16,
                cowlingColor.first, cowlingColor.second, cowlingColor.third,
                capBack = false
            )
            addCylinderZ(
                cx, cy, zBack - 0.035f, zBack + 0.02f,
                radius * 0.74f, radius * 0.88f, 16,
                0.10f, 0.12f, 0.16f,
                capBack = false, capFront = false
            )
            addCylinderZ(
                cx, cy, zBack + 0.01f, zBack + 0.05f,
                radius * 0.64f, radius * 0.64f, 16,
                glowColor.first, glowColor.second, glowColor.third,
                em = em, capFront = false, capBack = true
            )
        }

        fun addBeveledArmorPlate(
            cx: Float, cy: Float, cz: Float,
            sx: Float, sy: Float, sz: Float,
            bevel: Float = 0.03f,
            r: Float, g: Float, b: Float, em: Float = 0f,
            rotX: Float = 0f, rotY: Float = 0f, rotZ: Float = 0f
        ) {
            val hx = sx * 0.5f; val hy = sy * 0.5f; val hz = sz * 0.5f
            val bx = bevel.coerceAtMost(hx * 0.4f); val by = bevel.coerceAtMost(hy * 0.4f); val bz = bevel.coerceAtMost(hz * 0.4f)
            fun xf(lx: Float, ly: Float, lz: Float): Triple<Float, Float, Float> {
                var x = lx; var y = ly; var z = lz
                if (rotX != 0f) { val c = cos(rotX); val s = sin(rotX); val ny = y * c - z * s; val nz = y * s + z * c; y = ny; z = nz }
                if (rotY != 0f) { val c = cos(rotY); val s = sin(rotY); val nx = x * c + z * s; val nz = -x * s + z * c; x = nx; z = nz }
                if (rotZ != 0f) { val c = cos(rotZ); val s = sin(rotZ); val nx = x * c - y * s; val ny = x * s + y * c; x = nx; y = ny }
                return Triple(cx + x, cy + y, cz + z)
            }
            val t0 = xf(-hx + bx, hy, -hz + bz)
            val t1 = xf( hx - bx, hy, -hz + bz)
            val t2 = xf( hx - bx, hy,  hz - bz)
            val t3 = xf(-hx + bx, hy,  hz - bz)
            addQuadV(t0, t1, t2, t3, r, g, b, em)
            val b0 = xf(-hx, hy - by, -hz); val b1 = xf( hx, hy - by, -hz)
            val b2 = xf( hx, hy - by,  hz); val b3 = xf(-hx, hy - by,  hz)
            addQuadV(t0, t1, b1, b0, r * 0.7f, g * 0.7f, b * 0.7f, em)
            addQuadV(t1, t2, b2, b1, r * 0.7f, g * 0.7f, b * 0.7f, em)
            addQuadV(t2, t3, b3, b2, r * 0.7f, g * 0.7f, b * 0.7f, em)
            addQuadV(t3, t0, b0, b3, r * 0.7f, g * 0.7f, b * 0.7f, em)
            val d0 = xf(-hx, -hy, -hz); val d1 = xf( hx, -hy, -hz)
            val d2 = xf( hx, -hy,  hz); val d3 = xf(-hx, -hy,  hz)
            addQuadV(b0, b1, d1, d0, r, g, b, em)
            addQuadV(b1, b2, d2, d1, r, g, b, em)
            addQuadV(b2, b3, d3, d2, r, g, b, em)
            addQuadV(b3, b0, d0, d3, r, g, b, em)
            addQuadV(d0, d3, d2, d1, r * 0.6f, g * 0.6f, b * 0.6f, em)
        }

        fun addDetailedEngine(
            cx: Float, cy: Float, cz: Float,
            radius: Float, length: Float,
            hullR: Float, hullG: Float, hullB: Float,
            glowR: Float, glowG: Float, glowB: Float, glowEm: Float = 1.85f
        ) {
            val halfL = length * 0.5f
            val zBack = cz - halfL
            addSmoothAeroHull(
                listOf(
                    AeroStation(zBack, radius * 0.85f, radius * 0.85f, cy),
                    AeroStation(zBack + length * 0.2f, radius * 1.05f, radius * 1.05f, cy),
                    AeroStation(cz + halfL - length * 0.1f, radius * 1.00f, radius * 1.00f, cy),
                    AeroStation(cz + halfL, radius * 0.75f, radius * 0.75f, cy)
                ),
                hullR, hullG, hullB, segs = 24
            )
            addCylinderZ(cx, cy, zBack, zBack + length * 0.6f, radius * 0.78f, radius * 0.70f, 20, hullR * 0.4f, hullG * 0.4f, hullB * 0.4f)
            addSmoothTorusXZ(cy, radius * 0.55f, radius * 0.08f, radius * 0.08f, 20, 8, glowR, glowG, glowB, em = 1.4f)
            addSmoothCanopy(cx, cy, zBack + 0.02f, radius * 0.68f, radius * 0.68f, 0.05f, glowR, glowG, glowB, glowEm, stacks = 8, slices = 18)
        }

        fun addDetailedTurret(
            cx: Float, cy: Float, cz: Float,
            scale: Float = 1f,
            r: Float, g: Float, b: Float
        ) {
            addCylinderY(cx, cy + 0.02f * scale, cy + 0.06f * scale, cz, 0.22f * scale, 0.20f * scale, 12, r * 0.6f, g * 0.6f, b * 0.6f)
            addSmoothCanopy(cx, cy + 0.09f * scale, cz, 0.18f * scale, 0.10f * scale, 0.20f * scale, r, g, b, 0f, stacks = 10, slices = 16)
            addSmoothCanopy(cx, cy + 0.15f * scale, cz + 0.08f * scale, 0.06f * scale, 0.03f * scale, 0.04f * scale, 0.24f, 0.90f, 1.00f, 1.6f, stacks = 6, slices = 12)
            for (side in listOf(-1f, 1f)) {
                val bx = cx + side * 0.06f * scale
                val by = cy + 0.09f * scale
                val bz = cz + 0.18f * scale
                addCylinderZ(bx, by, bz, bz + 0.32f * scale, 0.024f * scale, 0.020f * scale, 10, r * 0.4f, g * 0.4f, b * 0.4f)
                addSmoothTorusXZ(by, 0.028f * scale, 0.008f * scale, 0.008f * scale, 10, 6, 0.24f, 0.90f, 1.00f, em = 1.3f)
            }
        }

        fun addStructuralTruss(
            sx: Float, sy: Float, sz: Float,
            ex: Float, ey: Float, ez: Float,
            width: Float = 0.04f,
            r: Float, g: Float, b: Float
        ) {
            val dx = ex - sx; val dy = ey - sy; val dz = ez - sz
            val len = sqrt(dx * dx + dy * dy + dz * dz)
            if (len < 1e-4f) return
            val mx = (sx + ex) * 0.5f; val my = (sy + ey) * 0.5f; val mz = (sz + ez) * 0.5f
            val yaw = atan2(dx, dz)
            val pitch = -asin((dy / len).coerceIn(-1f, 1f))
            addRotatedBox(mx, my, mz, width, width, len * 0.5f, pitch, yaw, 0f, r, g, b)
        }

        fun addPressurizedOreTank(
            cx: Float, cy: Float, cz: Float,
            radius: Float, length: Float,
            hullR: Float, hullG: Float, hullB: Float,
            glowR: Float = 1.00f, glowG: Float = 0.68f, glowB: Float = 0.16f
        ) {
            val halfL = length * 0.5f
            addCylinderZ(cx, cy, cz - halfL, cz + halfL, radius, radius, 20, hullR, hullG, hullB)
            addSmoothCanopy(cx, cy, cz + halfL, radius, radius, radius * 0.45f, hullR, hullG, hullB, 0f, stacks = 8, slices = 16)
            addSmoothCanopy(cx, cy, cz - halfL, radius, radius, radius * 0.45f, hullR, hullG, hullB, 0f, stacks = 8, slices = 16)
            for (z in listOf(-halfL * 0.6f, 0f, halfL * 0.6f)) {
                addSmoothTorusXZ(cy, radius * 1.02f, 0.025f, 0.025f, 20, 8, hullR * 0.6f, hullG * 0.6f, hullB * 0.6f)
            }
            addRotatedBox(cx, cy + radius * 0.98f, cz, radius * 0.15f, 0.015f, halfL * 0.8f, 0f, 0f, 0f, glowR, glowG, glowB, 1.6f)
        }

        /**
         * Builds the mesh while computing crease-angle-aware smooth vertex normals
         * across shared positions so curved surfaces shade without polygonal facets.
         */
        fun build(smoothCreaseDeg: Float = 66f): MeshData {
            val arr = FloatArray(data.size) { data[it] }
            val vertCount = arr.size / 10
            if (smoothCreaseDeg > 0f && vertCount >= 3) {
                val triCount = vertCount / 3
                val cosThresh = cos(Math.toRadians(smoothCreaseDeg.toDouble())).toFloat()
                val faceX = FloatArray(triCount)
                val faceY = FloatArray(triCount)
                val faceZ = FloatArray(triCount)
                val areaX = FloatArray(triCount)
                val areaY = FloatArray(triCount)
                val areaZ = FloatArray(triCount)

                // Map quantized position -> list of vertex indices sharing that point
                data class PosKey(val x: Int, val y: Int, val z: Int)
                val posBuckets = HashMap<PosKey, ArrayList<Int>>(vertCount)

                for (t in 0 until triCount) {
                    val i0 = t * 30
                    val i1 = i0 + 10
                    val i2 = i0 + 20
                    val ax = arr[i0]; val ay = arr[i0 + 1]; val az = arr[i0 + 2]
                    val bx = arr[i1]; val by = arr[i1 + 1]; val bz = arr[i1 + 2]
                    val cx = arr[i2]; val cy = arr[i2 + 1]; val cz = arr[i2 + 2]

                    val ux = bx - ax; val uy = by - ay; val uz = bz - az
                    val vx = cx - ax; val vy = cy - ay; val vz = cz - az
                    val nx = uy * vz - uz * vy
                    val ny = uz * vx - ux * vz
                    val nz = ux * vy - uy * vx
                    areaX[t] = nx; areaY[t] = ny; areaZ[t] = nz
                    val len = sqrt(nx * nx + ny * ny + nz * nz).coerceAtLeast(1e-6f)
                    faceX[t] = nx / len; faceY[t] = ny / len; faceZ[t] = nz / len

                    for (k in 0..2) {
                        val vi = t * 3 + k
                        val off = vi * 10
                        val key = PosKey(
                            (arr[off] * 5000f).roundToInt(),
                            (arr[off + 1] * 5000f).roundToInt(),
                            (arr[off + 2] * 5000f).roundToInt()
                        )
                        posBuckets.getOrPut(key) { ArrayList(4) }.add(vi)
                    }
                }

                val outNx = FloatArray(vertCount)
                val outNy = FloatArray(vertCount)
                val outNz = FloatArray(vertCount)

                for ((_, group) in posBuckets) {
                    for (vi in group) {
                        val t0 = vi / 3
                        val f0x = faceX[t0]; val f0y = faceY[t0]; val f0z = faceZ[t0]
                        var sx = 0f; var sy = 0f; var sz = 0f
                        for (vj in group) {
                            val t1 = vj / 3
                            val dot = f0x * faceX[t1] + f0y * faceY[t1] + f0z * faceZ[t1]
                            if (dot >= cosThresh) {
                                sx += areaX[t1]; sy += areaY[t1]; sz += areaZ[t1]
                            }
                        }
                        val len = sqrt(sx * sx + sy * sy + sz * sz).coerceAtLeast(1e-6f)
                        outNx[vi] = sx / len
                        outNy[vi] = sy / len
                        outNz[vi] = sz / len
                    }
                }

                for (vi in 0 until vertCount) {
                    val off = vi * 10
                    arr[off + 3] = outNx[vi]
                    arr[off + 4] = outNy[vi]
                    arr[off + 5] = outNz[vi]
                }
            }
            return MeshData(toFloatBuffer(arr), vertCount)
        }
    }

    /**
     * Monumental Voidforge space cathedral Citadel:
     * 32-segment smooth curved S-profile core tiers, smooth curved docking wings,
     * lower glowing plasma reactor keel, and soaring antenna command spire.
     */
    fun createCitadelMesh(): MeshData {
        val mb = MeshBuilder()
        val obsidian = Triple(0.11f, 0.13f, 0.18f)
        val armor = Triple(0.25f, 0.30f, 0.38f)
        val titanium = Triple(0.44f, 0.50f, 0.60f)
        val cyanGlow = Triple(0.22f, 0.90f, 1.00f)
        val goldGlow = Triple(1.00f, 0.68f, 0.22f)

        // Smooth curved central cathedral profile (32 segments around)
        mb.addSmoothLatheY(
            listOf(0.01f to -1.30f, 0.14f to -1.04f),
            segs = 24, r = goldGlow.first, g = goldGlow.second, b = goldGlow.third, em = 1.6f, capBot = false, capTop = false
        )
        mb.addSmoothLatheY(
            listOf(
                0.14f to -1.04f,
                0.28f to -0.78f,
                0.42f to -0.52f,
                0.56f to -0.26f
            ),
            segs = 32, r = armor.first, g = armor.second, b = armor.third, capBot = false, capTop = false
        )
        mb.addSmoothLatheY(
            listOf(
                0.60f to -0.26f,
                0.61f to 0.00f,
                0.53f to 0.24f,
                0.44f to 0.44f,
                0.34f to 0.60f
            ),
            segs = 32, r = titanium.first, g = titanium.second, b = titanium.third, capBot = true, capTop = false
        )
        mb.addSmoothLatheY(
            listOf(
                0.32f to 0.60f,
                0.22f to 0.80f,
                0.12f to 1.02f,
                0.04f to 1.48f
            ),
            segs = 28, r = obsidian.first, g = obsidian.second, b = obsidian.third, capBot = false, capTop = false
        )
        mb.addSmoothLatheY(
            listOf(0.03f to 1.48f, 0.008f to 1.74f),
            segs = 16, r = cyanGlow.first, g = cyanGlow.second, b = cyanGlow.third, em = 1.8f, capBot = false, capTop = true
        )

        // Smooth curved glowing torus containment collars
        mb.addSmoothTorusXZ(-0.68f, 0.30f, 0.025f, 0.018f, 40, 10, goldGlow.first, goldGlow.second, goldGlow.third, 1.3f)
        mb.addSmoothTorusXZ(-0.04f, 0.61f, 0.028f, 0.020f, 44, 10, cyanGlow.first, cyanGlow.second, cyanGlow.third, 1.4f)
        mb.addSmoothTorusXZ(0.38f, 0.46f, 0.024f, 0.018f, 40, 10, goldGlow.first, goldGlow.second, goldGlow.third, 1.3f)
        mb.addSmoothTorusXZ(0.76f, 0.24f, 0.020f, 0.014f, 36, 10, cyanGlow.first, cyanGlow.second, cyanGlow.third, 1.35f)

        // 6 smooth curved radial buttress ribs
        for (b in 0 until 6) {
            val ang = (b * PI / 3.0).toFloat()
            val ca = cos(ang); val sa = sin(ang)
            mb.addRotatedBox(ca * 0.55f, 0.02f, sa * 0.55f, 0.055f, 0.50f, 0.045f, rotY = -ang, r = obsidian.first, g = obsidian.second, b = obsidian.third)
            mb.addRotatedBox(ca * 0.44f, 0.56f, sa * 0.44f, 0.11f, 0.14f, 0.028f, rotY = -ang, rotZ = 0.40f, r = titanium.first, g = titanium.second, b = titanium.third)
            mb.addSmoothCanopy(ca * 0.58f, 0.58f, sa * 0.58f, 0.022f, 0.028f, 0.022f, goldGlow.first, goldGlow.second, goldGlow.third, 1.55f, stacks = 4, slices = 8)
        }

        // 3 sweeping curved cantilevered docking wings (120 degrees apart)
        for (k in 0 until 3) {
            val ang = (k * 2.0 * PI / 3.0).toFloat()
            val ca = cos(ang); val sa = sin(ang)
            // Tapered smooth wing deck via 4 rotated curved segments along radial arm
            mb.addRotatedBox(ca * 0.94f, 0.01f, sa * 0.94f, 0.60f, 0.068f, 0.19f, rotY = -ang, r = armor.first, g = armor.second, b = armor.third)
            mb.addRotatedBox(ca * 0.80f, 0.15f, sa * 0.80f, 0.40f, 0.045f, 0.08f, rotY = -ang, rotZ = -0.16f, r = obsidian.first, g = obsidian.second, b = obsidian.third)
            mb.addRotatedBox(ca * 0.78f, -0.12f, sa * 0.78f, 0.36f, 0.040f, 0.07f, rotY = -ang, rotZ = 0.16f, r = obsidian.first, g = obsidian.second, b = obsidian.third)
            // Wingtip tapered stabilizers
            mb.addRotatedBox(ca * 1.44f - sa * 0.19f, 0.03f, sa * 1.44f + ca * 0.19f, 0.15f, 0.11f, 0.022f, rotY = -ang, r = titanium.first, g = titanium.second, b = titanium.third)
            mb.addRotatedBox(ca * 1.44f + sa * 0.19f, 0.03f, sa * 1.44f - ca * 0.19f, 0.15f, 0.11f, 0.022f, rotY = -ang, r = titanium.first, g = titanium.second, b = titanium.third)
            // Recessed bright cyan hangar aperture & approach strips
            mb.addRotatedBox(ca * 1.52f, 0.01f, sa * 1.52f, 0.032f, 0.042f, 0.13f, rotY = -ang, r = cyanGlow.first, g = cyanGlow.second, b = cyanGlow.third, em = 1.7f)
            mb.addRotatedBox(ca * 1.06f, 0.082f, sa * 1.06f, 0.44f, 0.009f, 0.020f, rotY = -ang, r = goldGlow.first, g = goldGlow.second, b = goldGlow.third, em = 1.35f)
        }
        return mb.build(smoothCreaseDeg = 68f)
    }

    /** Smooth curved counter-rotating orbital defense torus around Citadels. */
    fun createCitadelOuterRingMesh(): MeshData {
        val mb = MeshBuilder()
        val dark = Triple(0.16f, 0.19f, 0.25f)
        val trim = Triple(0.45f, 0.50f, 0.58f)
        val cyan = Triple(0.22f, 0.88f, 1.00f)
        val gold = Triple(1.00f, 0.66f, 0.20f)

        mb.addSmoothTorusXZ(-0.08f, 1.24f, 0.068f, 0.038f, 48, 12, dark.first, dark.second, dark.third)
        mb.addSmoothTorusXZ(-0.08f, 1.15f, 0.022f, 0.016f, 48, 10, cyan.first, cyan.second, cyan.third, 1.35f)

        for (i in 0 until 8) {
            val a = (i * PI / 4.0).toFloat()
            val ca = cos(a); val sa = sin(a)
            mb.addRotatedBox(ca * 1.24f, -0.08f, sa * 1.24f, 0.09f, 0.055f, 0.07f, rotY = -a, r = trim.first, g = trim.second, b = trim.third)
            if (i % 2 == 0) {
                mb.addSmoothCanopy(ca * 1.33f, -0.08f, sa * 1.33f, 0.026f, 0.030f, 0.026f, gold.first, gold.second, gold.third, 1.6f, stacks = 4, slices = 8)
            }
        }
        return mb.build(smoothCreaseDeg = 75f)
    }

    /** Smooth curved double-torus Stargate with 4 sculpted radial accelerator pylons. */
    fun createStargateMesh(): MeshData {
        val mb = MeshBuilder()
        val steel = Triple(0.36f, 0.42f, 0.50f)
        val dark = Triple(0.14f, 0.17f, 0.22f)
        val cyan = Triple(0.22f, 0.88f, 1.00f)
        val amber = Triple(1.00f, 0.64f, 0.18f)

        mb.addSmoothTorusXY(0f, 1.08f, 0.11f, 0.16f, 48, 14, steel.first, steel.second, steel.third)
        mb.addSmoothTorusXY(0f, 0.94f, 0.04f, 0.11f, 48, 12, dark.first, dark.second, dark.third)
        mb.addSmoothTorusXY(0f, 0.88f, 0.026f, 0.05f, 48, 10, cyan.first, cyan.second, cyan.third, 1.55f)

        for (p in 0 until 4) {
            val a = (p * PI / 2.0 + PI / 4.0).toFloat()
            val ca = cos(a); val sa = sin(a)
            mb.addRotatedBox(ca * 1.32f, sa * 1.32f, 0f, 0.28f, 0.09f, 0.30f, rotZ = a, r = dark.first, g = dark.second, b = dark.third)
            mb.addRotatedBox(ca * 1.12f, sa * 1.12f, 0f, 0.18f, 0.036f, 0.34f, rotZ = a, r = cyan.first, g = cyan.second, b = cyan.third, em = 1.55f)
            mb.addSmoothCanopy(ca * 1.60f, sa * 1.60f, 0f, 0.04f, 0.04f, 0.04f, amber.first, amber.second, amber.third, 1.6f, stacks = 4, slices = 8)
        }
        return mb.build(smoothCreaseDeg = 75f)
    }

    /** Player ship meshes by hullShapeId (0..9) pointing along +Z with smooth curved aero hulls & airfoils. */
    fun createShipMesh(hullShapeId: Int): MeshData {
        val mb = MeshBuilder()
        // Realistic weathered aerospace gunmetal / tungsten / anodized industrial palette (zero plastic/Lego primaries)
        val hullDark = Triple(0.11f, 0.13f, 0.17f)
        val hullMid = Triple(0.24f, 0.28f, 0.34f)
        val hullLight = Triple(0.45f, 0.50f, 0.57f)
        val indOrange = Triple(0.56f, 0.30f, 0.10f)
        val indGold = Triple(0.70f, 0.45f, 0.14f)
        val cyan = Triple(0.24f, 0.90f, 1.00f)
        val amber = Triple(1.00f, 0.58f, 0.16f)
        val portRed = Triple(1.00f, 0.22f, 0.22f)
        val stbdGreen = Triple(0.20f, 0.95f, 0.48f)

        when (hullShapeId) {
            0 -> {
                // Starter Corvette (Drifter Mk I) - sleek aerospace starfighter
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.45f, 0.30f, 0.18f, 0.14f),
                        AeroStation(-0.60f, 0.52f, 0.28f, 0.22f),
                        AeroStation(0.40f, 0.38f, 0.20f, 0.16f),
                        AeroStation(1.35f, 0.13f, 0.08f, 0.06f)
                    ),
                    hullMid.first, hullMid.second, hullMid.third,
                    bellyR = hullDark.first, bellyG = hullDark.second, bellyB = hullDark.third,
                    sharpness = 0.85f
                )
                mb.addAirfoilWing(1f, 0.38f, 0.14f, -0.92f, -0.02f, 0.08f, 1.24f, -0.15f, -1.05f, -0.04f, 0.025f, hullLight.first, hullLight.second, hullLight.third)
                mb.addAirfoilWing(-1f, 0.38f, 0.14f, -0.92f, -0.02f, 0.08f, 1.24f, -0.15f, -1.05f, -0.04f, 0.025f, hullLight.first, hullLight.second, hullLight.third)
                mb.addSmoothCanopy(0f, 0.22f, 0.35f, 0.20f, 0.09f, 0.44f, cyan.first, cyan.second, cyan.third, 1.7f)
                mb.addEngineNacelle(-0.36f, -0.02f, -1.25f, -0.95f, 0.15f, hullDark, cyan, 1.8f)
                mb.addEngineNacelle(0.36f, -0.02f, -1.25f, -0.95f, 0.15f, hullDark, cyan, 1.8f)
            }
            1 -> {
                // Mining Frigate (Prospector / Harvester) - twin-boom industrial hull with armored spine & radiator slits
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-0.98f, 0.30f, 0.18f, 0.15f),
                        AeroStation(-0.40f, 0.41f, 0.24f, 0.20f),
                        AeroStation(0.22f, 0.32f, 0.19f, 0.16f),
                        AeroStation(0.68f, 0.14f, 0.09f, 0.08f)
                    ),
                    hullMid.first, hullMid.second, hullMid.third,
                    bellyR = hullDark.first, bellyG = hullDark.second, bellyB = hullDark.third,
                    sharpness = 0.76f
                )
                // Industrial ochre armor collar & dorsal ore canister
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-0.52f, 0.44f, 0.15f, 0.12f, 0.02f),
                        AeroStation(0.06f, 0.38f, 0.13f, 0.10f, 0.02f)
                    ),
                    indOrange.first, indOrange.second, indOrange.third, segs = 16, sharpness = 0.72f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addCylinderZ(side * 0.46f, -0.02f, -0.14f, 1.28f, 0.10f, 0.065f, 14, hullDark.first, hullDark.second, hullDark.third)
                    mb.addCylinderZ(side * 0.46f, -0.02f, 0.18f, 0.92f, 0.112f, 0.095f, 12, indGold.first, indGold.second, indGold.third)
                    mb.addSmoothCanopy(side * 0.46f, -0.02f, 1.30f, 0.065f, 0.065f, 0.05f, cyan.first, cyan.second, cyan.third, 1.65f)
                    mb.addAirfoilWing(side, 0.30f, -0.22f, -0.84f, -0.02f, 0.03f, 0.66f, -0.52f, -0.92f, -0.05f, 0.012f, hullDark.first, hullDark.second, hullDark.third)
                }
                mb.addCylinderZ(0f, 0.25f, -0.76f, 0.06f, 0.15f, 0.14f, 16, hullDark.first, hullDark.second, hullDark.third)
                mb.addSmoothCanopy(0f, 0.21f, 0.24f, 0.15f, 0.07f, 0.18f, cyan.first, cyan.second, cyan.third, 1.55f)
                mb.addEngineNacelle(-0.24f, 0f, -1.10f, -0.78f, 0.135f, hullDark, amber, 1.75f)
                mb.addEngineNacelle(0.24f, 0f, -1.10f, -0.78f, 0.135f, hullDark, amber, 1.75f)
            }
            2 -> {
                // Mining Barge / Exhumer - heavy industrial strip-miner fortress with ore silos, armored ribs & sensor array
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.10f, 0.44f, 0.26f, 0.21f),
                        AeroStation(-0.32f, 0.56f, 0.31f, 0.24f),
                        AeroStation(0.46f, 0.44f, 0.24f, 0.19f),
                        AeroStation(0.92f, 0.20f, 0.11f, 0.10f)
                    ),
                    hullMid.first, hullMid.second, hullMid.third,
                    bellyR = hullDark.first, bellyG = hullDark.second, bellyB = hullDark.third,
                    sharpness = 0.72f
                )
                // Weathered ochre industrial armor belt + ribbed ore storage bays
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-0.76f, 0.59f, 0.20f, 0.15f, 0.01f),
                        AeroStation(0.28f, 0.50f, 0.17f, 0.13f, 0.01f)
                    ),
                    indOrange.first, indOrange.second, indOrange.third, segs = 18, sharpness = 0.68f
                )
                for (side in listOf(-1f, 1f)) {
                    // Heavy forward strip-miner booms with bronze power coils
                    mb.addCylinderZ(side * 0.66f, -0.02f, -0.18f, 1.50f, 0.13f, 0.085f, 16, hullDark.first, hullDark.second, hullDark.third)
                    mb.addCylinderZ(side * 0.66f, -0.02f, 0.22f, 1.12f, 0.145f, 0.12f, 14, indGold.first, indGold.second, indGold.third)
                    mb.addSmoothCanopy(side * 0.66f, -0.02f, 1.52f, 0.085f, 0.085f, 0.06f, cyan.first, cyan.second, cyan.third, 1.7f)
                    // Twin pressurized dorsal ore silos + stabilizer fins
                    mb.addCylinderZ(side * 0.24f, 0.31f, -0.84f, 0.20f, 0.145f, 0.145f, 16, hullLight.first, hullLight.second, hullLight.third)
                    mb.addCylinderZ(side * 0.24f, 0.31f, -0.34f, -0.14f, 0.155f, 0.155f, 14, indOrange.first, indOrange.second, indOrange.third)
                    mb.addAirfoilWing(side, 0.44f, 0.04f, -0.90f, -0.03f, 0.045f, 0.96f, -0.38f, -1.00f, -0.08f, 0.016f, hullDark.first, hullDark.second, hullDark.third)
                    // Nav lights
                    val nl = if (side < 0f) portRed else stbdGreen
                    mb.addSmoothCanopy(side * 0.95f, -0.07f, -0.68f, 0.024f, 0.022f, 0.035f, nl.first, nl.second, nl.third, 1.75f, stacks = 4, slices = 8)
                }
                mb.addSmoothCanopy(0f, 0.33f, -0.30f, 0.19f, 0.085f, 0.24f, cyan.first, cyan.second, cyan.third, 1.6f)
                for (tx in listOf(-0.38f, -0.14f, 0.14f, 0.38f)) {
                    mb.addEngineNacelle(tx, -0.02f, -1.20f, -0.92f, 0.105f, hullDark, amber, 1.75f)
                }
            }
            3 -> {
                // Combat Frigate / Destroyer - sleek railgun interceptor
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.04f, 0.28f, 0.18f, 0.14f),
                        AeroStation(-0.25f, 0.38f, 0.21f, 0.16f),
                        AeroStation(0.55f, 0.19f, 0.12f, 0.10f),
                        AeroStation(1.42f, 0.045f, 0.038f, 0.035f)
                    ),
                    hullLight.first, hullLight.second, hullLight.third, sharpness = 0.74f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addCylinderZ(side * 0.22f, 0f, 0.25f, 1.38f, 0.06f, 0.038f, 12, hullDark.first, hullDark.second, hullDark.third)
                    mb.addAirfoilWing(side, 0.28f, 0.08f, -0.72f, -0.02f, 0.042f, 1.00f, -0.45f, -0.94f, -0.06f, 0.014f, hullMid.first, hullMid.second, hullMid.third)
                }
                mb.addSmoothCanopy(0f, 0.16f, 0.24f, 0.10f, 0.06f, 0.22f, cyan.first, cyan.second, cyan.third, 1.65f)
                mb.addEngineNacelle(-0.18f, 0f, -1.12f, -0.88f, 0.115f, hullDark, cyan, 1.75f)
                mb.addEngineNacelle(0.18f, 0f, -1.12f, -0.88f, 0.115f, hullDark, cyan, 1.75f)
            }
            4 -> {
                // Cruiser / Battlecruiser (Corsair / Bastion) - sleek trident battlecruiser
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.20f, 0.38f, 0.22f, 0.18f),
                        AeroStation(-0.40f, 0.52f, 0.28f, 0.22f),
                        AeroStation(0.45f, 0.40f, 0.21f, 0.16f),
                        AeroStation(1.40f, 0.10f, 0.06f, 0.05f, -0.02f)
                    ),
                    hullMid.first, hullMid.second, hullMid.third, sharpness = 0.72f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addAirfoilWing(side, 0.36f, 0.24f, -0.80f, 0f, 0.06f, 1.18f, -0.26f, -0.98f, -0.04f, 0.018f, hullDark.first, hullDark.second, hullDark.third)
                    mb.addDetailedTurret(side * 0.28f, 0.18f, 0.30f, 0.85f, hullLight.first, hullLight.second, hullLight.third)
                }
                mb.addSmoothCanopy(0f, 0.28f, -0.10f, 0.15f, 0.08f, 0.26f, cyan.first, cyan.second, cyan.third, 1.65f)
                for (tx in listOf(-0.26f, 0f, 0.26f)) {
                    mb.addDetailedEngine(tx, 0f, -1.15f, 0.15f, 0.55f, hullDark.first, hullDark.second, hullDark.third, cyan.first, cyan.second, cyan.third, 1.8f)
                }
            }
            5 -> {
                // Battleship (Leviathan) - colossal sculpted dread-cruiser
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.34f, 0.46f, 0.32f, 0.25f),
                        AeroStation(-0.42f, 0.62f, 0.37f, 0.29f),
                        AeroStation(0.62f, 0.46f, 0.28f, 0.22f),
                        AeroStation(1.76f, 0.12f, 0.10f, 0.09f)
                    ),
                    hullDark.first, hullDark.second, hullDark.third, sharpness = 0.70f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addCylinderZ(side * 0.24f, 0.04f, 0.40f, 1.82f, 0.075f, 0.055f, 14, hullMid.first, hullMid.second, hullMid.third)
                    mb.addSmoothCanopy(side * 0.24f, 0.04f, 1.83f, 0.048f, 0.048f, 0.05f, amber.first, amber.second, amber.third, 1.65f)
                    mb.addAirfoilWing(side, 0.44f, 0.30f, -0.94f, -0.02f, 0.08f, 1.44f, -0.20f, -1.10f, -0.05f, 0.022f, hullLight.first, hullLight.second, hullLight.third)
                }
                mb.addSmoothCanopy(0f, 0.36f, -0.30f, 0.21f, 0.12f, 0.38f, cyan.first, cyan.second, cyan.third, 1.7f)
                for (tx in listOf(-0.38f, -0.14f, 0.14f, 0.38f)) {
                    mb.addEngineNacelle(tx, 0f, -1.46f, -1.18f, 0.125f, hullDark, cyan, 1.8f)
                }
            }
            6 -> {
                // Covert Explorer (Specter) - razor-smooth stealth dart + curved astrometric halo
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-0.92f, 0.26f, 0.14f, 0.12f),
                        AeroStation(-0.10f, 0.34f, 0.16f, 0.13f),
                        AeroStation(1.42f, 0.04f, 0.035f, 0.035f)
                    ),
                    0.20f, 0.26f, 0.34f, sharpness = 0.72f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addAirfoilWing(side, 0.24f, 0.14f, -0.66f, 0f, 0.028f, 0.98f, -0.46f, -0.88f, 0f, 0.010f, 0.32f, 0.42f, 0.55f)
                }
                mb.addSmoothTorusXZ(0f, 0.60f, 0.028f, 0.020f, 44, 10, cyan.first, cyan.second, cyan.third, 1.55f)
                mb.addSmoothCanopy(0f, 0.13f, 0.32f, 0.085f, 0.045f, 0.18f, cyan.first, cyan.second, cyan.third, 1.6f)
                mb.addEngineNacelle(0f, 0f, -0.98f, -0.82f, 0.11f, hullDark, cyan, 1.8f)
            }
            7 -> {
                // Industrial Hauler (Titan Hauler) - cylindrical heavy spine + rounded cargo drums
                mb.addCylinderZ(0f, 0f, -1.26f, 1.24f, 0.18f, 0.18f, 16, hullDark.first, hullDark.second, hullDark.third)
                for (zPos in listOf(-0.48f, 0.08f, 0.64f)) {
                    for (side in listOf(-1f, 1f)) {
                        mb.addCylinderZ(side * 0.36f, 0f, zPos - 0.20f, zPos + 0.20f, 0.18f, 0.18f, 14, indOrange.first, indOrange.second, indOrange.third)
                        mb.addSmoothCanopy(side * 0.36f, 0.17f, zPos, 0.09f, 0.03f, 0.12f, amber.first, amber.second, amber.third, 1.3f)
                    }
                }
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(0.84f, 0.22f, 0.16f, 0.10f, 0.20f),
                        AeroStation(1.32f, 0.14f, 0.10f, 0.08f, 0.18f)
                    ),
                    hullLight.first, hullLight.second, hullLight.third, segs = 16
                )
                mb.addSmoothCanopy(0f, 0.26f, 1.18f, 0.14f, 0.06f, 0.14f, cyan.first, cyan.second, cyan.third, 1.6f)
                mb.addEngineNacelle(-0.22f, 0f, -1.40f, -1.16f, 0.15f, hullDark, amber, 1.75f)
                mb.addEngineNacelle(0.22f, 0f, -1.40f, -1.16f, 0.15f, hullDark, amber, 1.75f)
            }
            8 -> {
                // Capital Dreadnought (Aegis Sovereign) - massive siege juggernaut
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.65f, 0.55f, 0.38f, 0.30f),
                        AeroStation(-0.55f, 0.72f, 0.44f, 0.35f),
                        AeroStation(0.65f, 0.54f, 0.34f, 0.28f),
                        AeroStation(1.85f, 0.15f, 0.12f, 0.10f)
                    ),
                    hullMid.first, hullMid.second, hullMid.third, sharpness = 0.68f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addCylinderZ(side * 0.48f, 0.03f, -0.40f, 1.95f, 0.14f, 0.07f, 16, hullDark.first, hullDark.second, hullDark.third)
                    mb.addAirfoilWing(side, 0.52f, 0.35f, -1.15f, -0.02f, 0.09f, 1.68f, -0.25f, -1.32f, -0.06f, 0.026f, hullLight.first, hullLight.second, hullLight.third)
                }
                mb.addSmoothCanopy(0f, 0.42f, -0.38f, 0.24f, 0.14f, 0.44f, cyan.first, cyan.second, cyan.third, 1.75f)
                mb.addSmoothTorusXZ(0f, 1.85f, 0.045f, 0.030f, 48, 12, cyan.first, cyan.second, cyan.third, 1.6f)
                for (tx in listOf(-0.45f, -0.15f, 0.15f, 0.45f)) {
                    mb.addEngineNacelle(tx, 0f, -1.72f, -1.38f, 0.14f, hullDark, amber, 1.85f)
                }
            }
            9 -> {
                // Alien Xenorift Biomechanical Vessel - organic mantis & bio-core halo
                val bioGreen = Triple(0.18f, 0.96f, 0.58f)
                val bioDark = Triple(0.12f, 0.22f, 0.18f)
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.10f, 0.18f, 0.12f, 0.10f),
                        AeroStation(-0.35f, 0.42f, 0.26f, 0.22f),
                        AeroStation(0.40f, 0.45f, 0.28f, 0.24f),
                        AeroStation(1.15f, 0.06f, 0.04f, 0.04f)
                    ),
                    bioDark.first, bioDark.second, bioDark.third, sharpness = 0.88f
                )
                mb.addSmoothCanopy(0f, 0.12f, 0.18f, 0.22f, 0.18f, 0.26f, bioGreen.first, bioGreen.second, bioGreen.third, 1.85f)
                mb.addSmoothTorusXZ(0f, 0.10f, 0.65f, 0.032f, 44, 10, bioGreen.first, bioGreen.second, bioGreen.third, 1.65f)
                for (side in listOf(-1f, 1f)) {
                    mb.addAirfoilWing(side, 0.28f, 1.15f, 0.55f, -0.22f, 0.88f, 0.08f, 0.02f, 0.16f, 0.06f, 0.02f, bioDark.first, bioDark.second, bioDark.third)
                }
            }
            13 -> {
                // Frostbite Cryo-Barge - specialized industrial ice mining vessel
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.15f, 0.42f, 0.24f, 0.20f),
                        AeroStation(-0.35f, 0.54f, 0.29f, 0.23f),
                        AeroStation(0.45f, 0.42f, 0.22f, 0.18f),
                        AeroStation(0.95f, 0.18f, 0.10f, 0.08f)
                    ),
                    hullMid.first, hullMid.second, hullMid.third, sharpness = 0.72f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addSmoothCanopy(side * 0.42f, -0.02f, 0.85f, 0.12f, 0.08f, 0.22f, cyan.first, cyan.second, cyan.third, 1.75f)
                    mb.addAirfoilWing(side, 0.32f, -0.15f, -0.75f, -0.02f, 0.03f, 0.62f, -0.48f, -0.88f, -0.05f, 0.012f, hullDark.first, hullDark.second, hullDark.third)
                }
                mb.addSmoothCanopy(0f, 0.25f, -0.12f, 0.16f, 0.08f, 0.28f, cyan.first, cyan.second, cyan.third, 1.65f)
                for (tx in listOf(-0.25f, 0.25f)) {
                    mb.addEngineNacelle(tx, 0f, -1.15f, -0.82f, 0.125f, hullDark, cyan, 1.8f)
                }
            }
            else -> {
                // 0: Corvette (Drifter Mk I) - ultra-sleek sculpted arrow starfighter
                mb.addSmoothAeroHull(
                    stations = listOf(
                        AeroStation(-0.96f, 0.30f, 0.17f, 0.14f, 0f),
                        AeroStation(-0.48f, 0.41f, 0.21f, 0.17f, 0f),
                        AeroStation(0.18f, 0.32f, 0.17f, 0.14f, 0.01f),
                        AeroStation(0.82f, 0.16f, 0.10f, 0.08f, 0.0f),
                        AeroStation(1.42f, 0.038f, 0.034f, 0.032f, -0.015f)
                    ),
                    r = hullLight.first, g = hullLight.second, b = hullLight.third,
                    bellyR = hullDark.first, bellyG = hullDark.second, bellyB = hullDark.third,
                    segs = 24, sharpness = 0.74f
                )
                // Curved upper fuselage spine fairing + curved cyan canopy visor
                mb.addSmoothAeroHull(
                    stations = listOf(
                        AeroStation(-0.54f, 0.16f, 0.08f, 0.02f, 0.17f),
                        AeroStation(0.02f, 0.14f, 0.09f, 0.02f, 0.16f),
                        AeroStation(0.58f, 0.07f, 0.04f, 0.01f, 0.11f)
                    ),
                    r = hullDark.first, g = hullDark.second, b = hullDark.third,
                    segs = 18, sharpness = 0.85f
                )
                mb.addSmoothCanopy(0f, 0.19f, 0.28f, 0.082f, 0.048f, 0.18f, cyan.first, cyan.second, cyan.third, 1.75f)
                // Sleek swept dorsal stabilizer fin
                mb.addAirfoilWing(
                    side = 1f,
                    rootX = 0f, rootZFront = -0.34f, rootZBack = -0.82f, rootY = 0.18f, rootThick = 0.018f,
                    tipX = 0.01f, tipZFront = -0.68f, tipZBack = -0.96f, tipY = 0.38f, tipThick = 0.008f,
                    r = hullMid.first, g = hullMid.second, b = hullMid.third, chordSegs = 6
                )
                // Twin curved orange trim runners
                mb.addCylinderZ(-0.14f, 0.19f, -0.62f, 0.02f, 0.015f, 0.012f, 8, amber.first, amber.second, amber.third, 1.45f)
                mb.addCylinderZ(0.14f, 0.19f, -0.62f, 0.02f, 0.015f, 0.012f, 8, amber.first, amber.second, amber.third, 1.45f)
                // Cambered swept delta airfoil wings + winglets + port/starboard nav lights
                mb.addAirfoilWing(-1f, 0.30f, 0.12f, -0.78f, -0.01f, 0.040f, 1.06f, -0.44f, -0.94f, -0.05f, 0.013f, hullMid.first, hullMid.second, hullMid.third)
                mb.addAirfoilWing(1f, 0.30f, 0.12f, -0.78f, -0.01f, 0.040f, 1.06f, -0.44f, -0.94f, -0.05f, 0.013f, hullMid.first, hullMid.second, hullMid.third)
                mb.addSmoothCanopy(-1.05f, -0.04f, -0.58f, 0.022f, 0.020f, 0.032f, portRed.first, portRed.second, portRed.third, 1.75f, stacks = 4, slices = 8)
                mb.addSmoothCanopy(1.05f, -0.04f, -0.58f, 0.022f, 0.020f, 0.032f, stbdGreen.first, stbdGreen.second, stbdGreen.third, 1.75f, stacks = 4, slices = 8)
                // Twin smooth ion engine nacelles
                mb.addEngineNacelle(-0.19f, 0.01f, -1.04f, -0.78f, 0.125f, hullDark, cyan, 1.85f)
                mb.addEngineNacelle(0.19f, 0.01f, -1.04f, -0.78f, 0.125f, hullDark, cyan, 1.85f)
            }
        }
        return mb.build(smoothCreaseDeg = 68f)
    }

    /** Aggressive smooth-curved obsidian & crimson pirate warship hull pointing along +Z. */
    fun createPirateShipMesh(shapeId: Int): MeshData {
        val mb = MeshBuilder()
        val obsidian = Triple(0.14f, 0.15f, 0.20f)
        val crimsonArmor = Triple(0.58f, 0.13f, 0.16f)
        val redGlow = Triple(1.00f, 0.20f, 0.20f)

        when (shapeId) {
            5, 12 -> {
                // Spiked Pirate Dreadnought / Boss
                val scale = 1.35f
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.20f * scale, 0.46f * scale, 0.26f * scale, 0.20f * scale),
                        AeroStation(-0.40f * scale, 0.60f * scale, 0.32f * scale, 0.24f * scale),
                        AeroStation(0.40f * scale, 0.48f * scale, 0.26f * scale, 0.20f * scale),
                        AeroStation(1.20f * scale, 0.12f * scale, 0.08f * scale, 0.06f * scale)
                    ),
                    obsidian.first, obsidian.second, obsidian.third, segs = 24, sharpness = 0.70f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addCylinderZ(side * 0.45f * scale, 0.02f, -0.30f * scale, 1.45f * scale, 0.11f * scale, 0.05f * scale, 14, crimsonArmor.first, crimsonArmor.second, crimsonArmor.third)
                    mb.addAirfoilWing(side, 0.40f * scale, 0.25f * scale, -0.65f * scale, 0.02f, 0.05f, 1.25f * scale, 0.65f * scale, -0.15f * scale, 0.16f, 0.015f, crimsonArmor.first, crimsonArmor.second, crimsonArmor.third)
                }
                mb.addSmoothCanopy(0f, 0.28f * scale, 0.15f * scale, 0.18f * scale, 0.09f * scale, 0.36f * scale, redGlow.first, redGlow.second, redGlow.third, 1.8f)
                for (tx in listOf(-0.35f, -0.12f, 0.12f, 0.35f)) {
                    mb.addEngineNacelle(tx * scale, 0f, -1.35f * scale, -1.05f * scale, 0.13f * scale, obsidian, redGlow, 1.85f)
                }
            }
            4, 11 -> {
                // Asymmetrical Pirate Cruiser / Ravager
                val scale = 1.15f
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-1.00f * scale, 0.38f * scale, 0.22f * scale, 0.18f * scale),
                        AeroStation(-0.30f * scale, 0.50f * scale, 0.26f * scale, 0.21f * scale),
                        AeroStation(0.40f * scale, 0.38f * scale, 0.20f * scale, 0.15f * scale),
                        AeroStation(1.00f * scale, 0.10f * scale, 0.06f * scale, 0.05f * scale)
                    ),
                    crimsonArmor.first, crimsonArmor.second, crimsonArmor.third, segs = 20, sharpness = 0.72f
                )
                mb.addSmoothCanopy(0f, 0.08f, 0.05f, 0.24f, 0.14f, 0.30f, redGlow.first, redGlow.second, redGlow.third, 1.85f)
                for (side in listOf(-1f, 1f)) {
                    mb.addAirfoilWing(side, 0.34f * scale, 0.20f * scale, -0.55f * scale, 0.02f, 0.04f, 1.05f * scale, 0.45f * scale, -0.12f * scale, 0.12f, 0.012f, obsidian.first, obsidian.second, obsidian.third)
                }
                for (tx in listOf(-0.25f, 0f, 0.25f)) {
                    mb.addEngineNacelle(tx * scale, 0f, -1.15f * scale, -0.90f * scale, 0.12f * scale, obsidian, redGlow, 1.8f)
                }
            }
            else -> {
                // 3, 10 or default: Pirate Raider / Frigate - Double-Pronged Raider
                val scale = 1.0f
                mb.addSmoothAeroHull(
                    listOf(
                        AeroStation(-0.96f * scale, 0.34f * scale, 0.20f * scale, 0.16f * scale),
                        AeroStation(-0.20f * scale, 0.36f * scale, 0.21f * scale, 0.16f * scale),
                        AeroStation(0.45f * scale, 0.19f * scale, 0.12f * scale, 0.10f * scale),
                        AeroStation(1.08f * scale, 0.04f * scale, 0.035f * scale, 0.035f * scale)
                    ),
                    obsidian.first, obsidian.second, obsidian.third, segs = 20, sharpness = 0.72f
                )
                for (side in listOf(-1f, 1f)) {
                    mb.addCylinderZ(side * 0.24f * scale, 0f, 0.18f * scale, 1.24f * scale, 0.07f * scale, 0.025f * scale, 12, crimsonArmor.first, crimsonArmor.second, crimsonArmor.third)
                    mb.addAirfoilWing(side, 0.26f * scale, 0.18f * scale, -0.45f * scale, 0.03f, 0.038f, 0.98f * scale, 0.45f * scale, 0.02f * scale, 0.12f, 0.012f, crimsonArmor.first, crimsonArmor.second, crimsonArmor.third)
                }
                mb.addSmoothCanopy(0f, 0.16f * scale, 0.14f * scale, 0.08f * scale, 0.045f, 0.24f * scale, redGlow.first, redGlow.second, redGlow.third, 1.7f)
                mb.addEngineNacelle(-0.18f * scale, 0f, -1.06f * scale, -0.84f * scale, 0.115f * scale, obsidian, redGlow, 1.8f)
                mb.addEngineNacelle(0.18f * scale, 0f, -1.06f * scale, -0.84f * scale, 0.115f * scale, obsidian, redGlow, 1.8f)
            }
        }
        return mb.build(smoothCreaseDeg = 68f)
    }

    /** High-res smooth organic craggy asteroid variant (variants 0..2) with full smooth vertex normals. */
    fun createAsteroidVariant(variant: Int): MeshData {
        val mb = MeshBuilder()
        val stacks = 20
        val slices = 28
        val phase = variant * 2.17f

        fun rockPos(lat: Float, lon: Float): Triple<Float, Float, Float> {
            val cl = cos(lat); val sl = sin(lat)
            val cn = cos(lon); val sn = sin(lon)
            val x = cl * cn; val y = sl; val z = cl * sn
            val n1 = sin(x * 3.3f + phase) * cos(y * 2.9f - phase) * sin(z * 3.7f + phase)
            val n2 = sin(y * 6.2f - z * 5.0f + phase) * 0.36f
            val n3 = cos(x * 9.5f + z * 8.2f - y * 6.4f) * 0.16f
            val crater = max(0f, 0.44f - hypot(x - 0.50f, y - 0.36f)) * 0.34f
            val r = (0.82f + 0.25f * n1 + 0.10f * n2 - 0.08f * n3 - crater).coerceIn(0.46f, 1.22f)
            val squashY = if (variant == 1) 0.74f else if (variant == 2) 1.06f else 0.86f
            return Triple(x * r, y * r * squashY, z * r)
        }

        for (i in 0 until stacks) {
            val lat0 = (-PI / 2.0 + PI * i / stacks).toFloat()
            val lat1 = (-PI / 2.0 + PI * (i + 1) / stacks).toFloat()
            for (j in 0 until slices) {
                val lon0 = (2.0 * PI * j / slices).toFloat()
                val lon1 = (2.0 * PI * (j + 1) / slices).toFloat()
                val p00 = rockPos(lat0, lon0)
                val p10 = rockPos(lat1, lon0)
                val p11 = rockPos(lat1, lon1)
                val p01 = rockPos(lat0, lon1)
                val radAvg = (sqrt(p00.first * p00.first + p00.second * p00.second + p00.third * p00.third) +
                    sqrt(p11.first * p11.first + p11.second * p11.second + p11.third * p11.third)) * 0.5f
                val shade = (0.56f + (radAvg - 0.46f) * 0.85f).coerceIn(0.42f, 1.06f)
                mb.addQuadV(p00, p10, p11, p01, shade, shade, shade, 0f)
            }
        }
        return mb.build(smoothCreaseDeg = 180f)
    }

    /** High-res smooth sphere for planets, moons, atmosphere shells, bubbles, and fireballs. */
    fun createSmoothSphereMesh(stacks: Int = 32, slices: Int = 48): MeshData {
        val mb = MeshBuilder()
        for (i in 0 until stacks) {
            val lat0 = (-PI / 2.0 + PI * i / stacks).toFloat()
            val lat1 = (-PI / 2.0 + PI * (i + 1) / stacks).toFloat()
            val cl0 = cos(lat0); val sl0 = sin(lat0)
            val cl1 = cos(lat1); val sl1 = sin(lat1)
            for (j in 0 until slices) {
                val lon0 = (2.0 * PI * j / slices).toFloat()
                val lon1 = (2.0 * PI * (j + 1) / slices).toFloat()
                val cn0 = cos(lon0); val sn0 = sin(lon0)
                val cn1 = cos(lon1); val sn1 = sin(lon1)

                fun pushSmooth(x: Float, y: Float, z: Float) {
                    mb.pushVertex(x, y, z, x, y, z, 1f, 1f, 1f, 0f)
                }
                val x00 = cl0 * cn0; val z00 = cl0 * sn0
                val x10 = cl1 * cn0; val z10 = cl1 * sn0
                val x11 = cl1 * cn1; val z11 = cl1 * sn1
                val x01 = cl0 * cn1; val z01 = cl0 * sn1

                pushSmooth(x00, sl0, z00); pushSmooth(x10, sl1, z10); pushSmooth(x11, sl1, z11)
                pushSmooth(x00, sl0, z00); pushSmooth(x11, sl1, z11); pushSmooth(x01, sl0, z01)
            }
        }
        return mb.build(smoothCreaseDeg = 0f)
    }

    /** Thin flat Saturn-style planetary ring disk with concentric density bands and Cassini gap. */
    fun createFlatRingDiskMesh(segs: Int = 72): MeshData {
        val mb = MeshBuilder()
        val bands = listOf(
            Triple(1.30f, 1.54f, 0.72f),
            Triple(1.57f, 1.84f, 1.00f),
            Triple(1.94f, 2.24f, 0.58f),
            Triple(2.26f, 2.38f, 0.28f)
        )
        for ((rIn, rOut, bright) in bands) {
            for (i in 0 until segs) {
                val a0 = (2.0 * PI * i / segs).toFloat()
                val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
                val c0 = cos(a0); val s0 = sin(a0)
                val c1 = cos(a1); val s1 = sin(a1)
                mb.pushVertex(rIn * c0, 0f, rIn * s0, 0f, 1f, 0f, bright, bright * 0.94f, bright * 0.84f, 0.16f)
                mb.pushVertex(rOut * c0, 0f, rOut * s0, 0f, 1f, 0f, bright, bright * 0.94f, bright * 0.84f, 0.16f)
                mb.pushVertex(rOut * c1, 0f, rOut * s1, 0f, 1f, 0f, bright, bright * 0.94f, bright * 0.84f, 0.16f)
                mb.pushVertex(rIn * c0, 0f, rIn * s0, 0f, 1f, 0f, bright, bright * 0.94f, bright * 0.84f, 0.16f)
                mb.pushVertex(rOut * c1, 0f, rOut * s1, 0f, 1f, 0f, bright, bright * 0.94f, bright * 0.84f, 0.16f)
                mb.pushVertex(rIn * c1, 0f, rIn * s1, 0f, 1f, 0f, bright, bright * 0.94f, bright * 0.84f, 0.16f)
            }
        }
        return mb.build(smoothCreaseDeg = 0f)
    }

    /** Sovereignty Command Hub spire with smooth torus rings & faction beacon core. */
    fun createSovHubMesh(): MeshData {
        val mb = MeshBuilder()
        val dark = Triple(0.18f, 0.21f, 0.28f)
        val gold = Triple(0.98f, 0.62f, 0.18f)
        val cyan = Triple(0.22f, 0.88f, 1.00f)
        mb.addSmoothLatheY(
            listOf(0.34f to -1.15f, 0.26f to 0f, 0.14f to 1.15f, 0.015f to 1.52f),
            segs = 24, r = dark.first, g = dark.second, b = dark.third
        )
        mb.addSmoothTorusXZ(0f, 0.82f, 0.08f, 0.055f, 40, 12, dark.first, dark.second, dark.third)
        mb.addSmoothTorusXZ(0.18f, 0.60f, 0.035f, 0.024f, 40, 10, gold.first, gold.second, gold.third, 1.4f)
        mb.addSmoothTorusXZ(-0.22f, 0.47f, 0.028f, 0.020f, 36, 10, cyan.first, cyan.second, cyan.third, 1.3f)
        mb.addSmoothCanopy(0f, 1.45f, 0f, 0.05f, 0.10f, 0.05f, gold.first, gold.second, gold.third, 1.65f)
        return mb.build(smoothCreaseDeg = 75f)
    }

    /** Data/Relic Stash vault capsule with smooth core & glowing holographic rings. */
    fun createStashVaultMesh(): MeshData {
        val mb = MeshBuilder()
        mb.addSmoothLatheY(
            listOf(0.22f to -0.44f, 0.42f to -0.20f, 0.42f to 0.20f, 0.22f to 0.44f),
            segs = 20, r = 0.20f, g = 0.26f, b = 0.36f
        )
        mb.addSmoothTorusXZ(0f, 0.43f, 0.035f, 0.035f, 32, 10, 0.22f, 0.90f, 1.00f, 1.55f)
        mb.addSmoothTorusXY(0f, 0.43f, 0.032f, 0.032f, 32, 10, 0.95f, 0.62f, 0.18f, 1.35f)
        return mb.build(smoothCreaseDeg = 75f)
    }

    /** Twisted broken hull wreckage with glowing smoldering core. */
    fun createWreckMesh(): MeshData {
        val mb = MeshBuilder()
        mb.addRotatedBox(-0.18f, 0f, 0.10f, 0.48f, 0.11f, 0.24f, rotX = 0.35f, rotY = 0.5f, r = 0.30f, g = 0.33f, b = 0.38f)
        mb.addRotatedBox(0.24f, 0.10f, -0.15f, 0.34f, 0.07f, 0.18f, rotZ = -0.45f, r = 0.42f, g = 0.30f, b = 0.24f)
        mb.addRotatedBox(-0.08f, -0.12f, -0.22f, 0.26f, 0.04f, 0.14f, rotY = -0.6f, rotZ = 0.3f, r = 0.24f, g = 0.26f, b = 0.30f)
        mb.addSmoothCanopy(0f, 0f, 0f, 0.10f, 0.10f, 0.10f, 1.00f, 0.48f, 0.14f, 1.5f)
        return mb.build(smoothCreaseDeg = 45f)
    }

    /** Sleek automated Sentry Gun platform with dual smooth rail barrels. */
    fun createSentryTurretMesh(): MeshData {
        val mb = MeshBuilder()
        mb.addSmoothLatheY(
            listOf(0.46f to -0.58f, 0.36f to -0.10f, 0.30f to 0.20f),
            segs = 20, r = 0.22f, g = 0.26f, b = 0.33f
        )
        mb.addSmoothTorusXZ(0.18f, 0.34f, 0.032f, 0.025f, 28, 10, 0.22f, 0.86f, 1.0f, 1.25f)
        mb.addSmoothAeroHull(
            listOf(
                AeroStation(-0.40f, 0.26f, 0.15f, 0.12f, 0.34f),
                AeroStation(0.38f, 0.22f, 0.13f, 0.10f, 0.34f)
            ),
            0.42f, 0.48f, 0.58f, segs = 16
        )
        mb.addCylinderZ(-0.14f, 0.34f, 0.32f, 1.12f, 0.055f, 0.042f, 12, 0.24f, 0.86f, 1.0f, 1.25f)
        mb.addCylinderZ(0.14f, 0.34f, 0.32f, 1.12f, 0.055f, 0.042f, 12, 0.24f, 0.86f, 1.0f, 1.25f)
        return mb.build(smoothCreaseDeg = 72f)
    }

    /** Sleek smooth combat drone dart with airfoil wings and bright core. */
    fun createDroneMesh(): MeshData {
        val mb = MeshBuilder()
        mb.addSmoothAeroHull(
            listOf(
                AeroStation(-0.62f, 0.26f, 0.13f, 0.10f),
                AeroStation(0.05f, 0.25f, 0.13f, 0.10f),
                AeroStation(0.84f, 0.045f, 0.035f, 0.035f)
            ),
            0.34f, 0.40f, 0.48f, segs = 16
        )
        mb.addAirfoilWing(-1f, 0.20f, 0.05f, -0.35f, 0f, 0.024f, 0.68f, -0.25f, -0.52f, 0f, 0.010f, 0.20f, 0.88f, 1.0f, 1.35f)
        mb.addAirfoilWing(1f, 0.20f, 0.05f, -0.35f, 0f, 0.024f, 0.68f, -0.25f, -0.52f, 0f, 0.010f, 0.20f, 0.88f, 1.0f, 1.35f)
        mb.addCylinderZ(0f, 0f, -0.66f, -0.58f, 0.08f, 0.08f, 12, 0.24f, 0.90f, 1.0f, 1.6f)
        return mb.build(smoothCreaseDeg = 75f)
    }

    /**
     * Tapered exhaust cone pointing toward -Z for additive gradient thruster plumes.
     * Local z goes from 0.0 (nozzle) to -1.0 (tail) so FX_FRAG can smoothly fade out.
     */
    fun createThrusterConeMesh(): MeshData {
        val mb = MeshBuilder()
        mb.addCylinderZ(0f, 0f, -1.0f, 0.0f, 0.02f, 0.34f, 18, 1f, 1f, 1f, 1f, capFront = false, capBack = false)
        mb.addCylinderZ(0f, 0f, -0.58f, 0.0f, 0.01f, 0.20f, 14, 1f, 1f, 1f, 1.4f, capFront = false, capBack = false)
        return mb.build(smoothCreaseDeg = 180f)
    }

    /** Flat disc in XY plane for Stargate portal vortex. */
    fun createPortalDiscMesh(segs: Int = 48): MeshData {
        val mb = MeshBuilder()
        for (i in 0 until segs) {
            val a0 = (2.0 * PI * i / segs).toFloat()
            val a1 = (2.0 * PI * (i + 1) / segs).toFloat()
            mb.pushVertex(0f, 0f, 0f, 0f, 0f, 1f, 1f, 1f, 1f, 1f)
            mb.pushVertex(cos(a0), sin(a0), 0f, 0f, 0f, 1f, 0.2f, 0.8f, 1f, 0.4f)
            mb.pushVertex(cos(a1), sin(a1), 0f, 0f, 0f, 1f, 0.2f, 0.8f, 1f, 0.4f)
        }
        return mb.build(smoothCreaseDeg = 0f)
    }

    /** Line-loop circle on XZ plane for tactical range rings. */
    fun createCircleLineBuffer(segments: Int = 96): Pair<FloatBuffer, Int> {
        val arr = FloatArray(segments * 3)
        for (i in 0 until segments) {
            val a = (2.0 * PI * i / segments).toFloat()
            arr[i * 3] = cos(a)
            arr[i * 3 + 1] = 0f
            arr[i * 3 + 2] = sin(a)
        }
        return toFloatBuffer(arr) to segments
    }

    /** Cardinal and intercardinal tick marks for the ship's tactical ecliptic ring. */
    fun createTacticalTicksBuffer(): Pair<FloatBuffer, Int> {
        val verts = ArrayList<Float>()
        for (i in 0 until 16) {
            val a = (2.0 * PI * i / 16.0).toFloat()
            val ca = cos(a); val sa = sin(a)
            val rIn = if (i % 4 == 0) 0.86f else 0.94f
            val rOut = 1.04f
            verts.add(ca * rIn); verts.add(0f); verts.add(sa * rIn)
            verts.add(ca * rOut); verts.add(0f); verts.add(sa * rOut)
        }
        val arr = FloatArray(verts.size) { verts[it] }
        return toFloatBuffer(arr) to (arr.size / 3)
    }

    /** 3D space dust motes (positions in [-22..22] x [-13..13] x [-22..22]) for parallax feel. */
    fun createSpaceDustPoints(count: Int = 260): Pair<FloatBuffer, Int> {
        val rng = Random(4242)
        val arr = FloatArray(count * 3)
        for (i in 0 until count) {
            arr[i * 3] = (rng.nextFloat() - 0.5f) * 44f
            arr[i * 3 + 1] = (rng.nextFloat() - 0.5f) * 26f
            arr[i * 3 + 2] = (rng.nextFloat() - 0.5f) * 44f
        }
        return toFloatBuffer(arr) to count
    }
}
