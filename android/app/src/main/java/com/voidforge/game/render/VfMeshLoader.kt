package com.voidforge.game.render

import android.content.res.AssetManager
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * Loads compact binary .vfmesh assets exported from Blender (VFM1 header + float32[N*9])
 * and converts them into Android's 10-float PBR vertex layout:
 * (x, y, z, nx, ny, nz, r, g, b, emissive).
 */
object VfMeshLoader {

    fun loadOrFallback(assets: AssetManager?, name: String, fallback: () -> MeshData): MeshData {
        if (assets == null) return fallback()
        return tryLoad(assets, name) ?: fallback()
    }

    fun tryLoad(assets: AssetManager, name: String): MeshData? {
        return try {
            val bytes = assets.open("models/$name.vfmesh").use { it.readBytes() }
            if (bytes.size < 8) return null
            if (bytes[0] != 'V'.code.toByte() ||
                bytes[1] != 'F'.code.toByte() ||
                bytes[2] != 'M'.code.toByte() ||
                bytes[3] != '1'.code.toByte()
            ) return null

            val srcBuf = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
            srcBuf.position(4)
            val vertCount = srcBuf.int
            val expectedBytes = vertCount * 9 * 4
            if (bytes.size < 8 + expectedBytes) return null

            val dstBuf = ByteBuffer.allocateDirect(vertCount * 10 * 4)
                .order(ByteOrder.nativeOrder())
                .asFloatBuffer()

            for (i in 0 until vertCount) {
                val x = srcBuf.float
                val y = srcBuf.float
                val z = srcBuf.float
                val nx = srcBuf.float
                val ny = srcBuf.float
                val nz = srcBuf.float
                srcBuf.float // u
                srcBuf.float // v
                val matId = srcBuf.float.toInt()

                val r: Float
                val g: Float
                val b: Float
                val em: Float
                when (matId) {
                    1 -> { r = 0.20f; g = 0.22f; b = 0.26f; em = 0.0f }
                    2 -> { r = 0.96f; g = 0.56f; b = 0.16f; em = 1.4f }
                    3 -> { r = 0.24f; g = 0.80f; b = 1.00f; em = 1.8f }
                    4 -> { r = 1.00f; g = 0.90f; b = 0.70f; em = 1.15f }
                    else -> { r = 0.62f; g = 0.66f; b = 0.72f; em = 0.0f }
                }
                dstBuf.put(x); dstBuf.put(y); dstBuf.put(z)
                dstBuf.put(nx); dstBuf.put(ny); dstBuf.put(nz)
                dstBuf.put(r); dstBuf.put(g); dstBuf.put(b); dstBuf.put(em)
            }
            dstBuf.position(0)
            MeshData(dstBuf, vertCount)
        } catch (_: Exception) {
            null
        }
    }
}
