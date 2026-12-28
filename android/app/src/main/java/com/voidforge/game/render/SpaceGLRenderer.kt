package com.voidforge.game.render

import android.content.res.AssetManager
import android.opengl.GLES30
import android.opengl.GLSurfaceView
import android.opengl.Matrix
import android.util.Log
import com.voidforge.game.model.*
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.FloatBuffer
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.opengles.GL10
import kotlin.math.*

data class ProjectedEntity(
    val id: String,
    val screenX: Float,
    val screenY: Float,
    val inFront: Boolean,
    val distWorld: Float,
    val screenRadius: Float = 0f
)

data class ProjectedFloatingText(
    val text: String,
    val screenX: Float,
    val screenY: Float,
    val r: Float,
    val g: Float,
    val b: Float,
    val progress: Float,
    val isCrit: Boolean,
    val isPlayerHit: Boolean
)

class SpaceGLRenderer(
    private val stateProvider: () -> GameState,
    private val assets: AssetManager? = null
) : GLSurfaceView.Renderer {

    @Volatile var targetYaw: Float = 0.72f
    @Volatile var targetPitch: Float = 0.22f
    @Volatile var targetDist: Float = 28.0f

    private var cameraYaw: Float = 0.72f
    private var cameraPitch: Float = 0.22f
    private var cameraDist: Float = 28.0f

    @Volatile var projectedEntities: List<ProjectedEntity> = emptyList()
    @Volatile var projectedFloatingTexts: List<ProjectedFloatingText> = emptyList()
    @Volatile var viewportWidth: Int = 1
    @Volatile var viewportHeight: Int = 1

    private var width = 1
    private var height = 1
    private var sceneW = 1
    private var sceneH = 1
    private var currentFov = 52f
    private var startTimeNs = System.nanoTime()
    private var lastFrameNs = System.nanoTime()
    private var lastCamInputNs = System.nanoTime()
    private var prevTargetYaw = 0.72f
    private var prevTargetPitch = 0.22f
    private var prevTargetDist = 9.5f

    // Render-side ship pose smoothing to eliminate scheduler/VSync phase beat
    private var renderShipX = 0f
    private var renderShipY = 0f
    private var renderShipZ = 0f
    private var renderShipYaw = 0f
    private var renderShipRoll = 0f
    private var prevRenderShipYaw = 0f
    private var prevRenderShipX = 0f
    private var prevRenderShipY = 0f
    private var prevRenderShipZ = 0f
    private var renderShipInitialized = false
    private var lastRenderedSiteId: String? = null
    private var lastRenderedSystemId: String? = null

    // Lightweight GPU spark/ember particle pool (zero per-frame allocations)
    private val maxSparks = 1024
    private val sparkPos = FloatArray(maxSparks * 3)
    private val sparkVel = FloatArray(maxSparks * 3)
    private val sparkLife = FloatArray(maxSparks)
    private val sparkMaxLife = FloatArray(maxSparks)
    private var sparkCursor = 0
    private var lastSeenExplosionCount = 0
    private lateinit var sparkRenderBuffer: FloatBuffer

    // Shader programs
    private var bgProgram = 0
    private var pbrProgram = 0
    private var shadowProgram = 0
    private var fxProgram = 0
    private var beamProgram = 0
    private var lineProgram = 0
    private var bloomExtractProgram = 0
    private var blurProgram = 0
    private var compositeProgram = 0

    // Directional Sun Shadow Map (1024x1024 depth-only FBO with 3x3 PCF)
    private val shadowMapSize = 1024
    private var shadowFbo = 0
    private var shadowDepthTex = 0
    private var shadowMapReady = false
    private var shadowMapActive = false
    private val lightViewMatrix = FloatArray(16)
    private val lightProjMatrix = FloatArray(16)
    private val lightVpMatrix = FloatArray(16)

    // Offscreen HDR + Bloom FBOs
    private var sceneFbo = 0
    private var sceneTex = 0
    private var sceneDepthTex = 0
    private var bloomFboA = 0
    private var bloomTexA = 0
    private var bloomFboB = 0
    private var bloomTexB = 0
    private var bloomW = 1
    private var bloomH = 1
    private var postProcessReady = false

    // Geometry
    private lateinit var quadBuffer: FloatBuffer
    private lateinit var beamQuadBuffer: FloatBuffer
    private lateinit var dustStreakBuffer: FloatBuffer
    private lateinit var citadelMesh: MeshData
    private lateinit var finalBossMesh: MeshData
    private lateinit var citadelRingMesh: MeshData
    private lateinit var dockyardHangarMesh: MeshData
    private lateinit var stargateMesh: MeshData
    private lateinit var pirateFrigateMesh: MeshData
    private lateinit var pirateCruiserMesh: MeshData
    private lateinit var pirateDreadMesh: MeshData
    private val shipMeshes = mutableMapOf<Int, MeshData>()
    private lateinit var asteroidMeshes: List<MeshData>
    private lateinit var sphereMesh: MeshData
    private lateinit var flatRingMesh: MeshData
    private lateinit var sovHubMesh: MeshData
    private lateinit var anomRockMesh: MeshData
    private lateinit var anomCombatMesh: MeshData
    private lateinit var anomRelicMesh: MeshData
    private lateinit var stashVaultMesh: MeshData
    private lateinit var wreckMesh: MeshData
    private lateinit var sentryMesh: MeshData
    private lateinit var droneMesh: MeshData
    private lateinit var thrusterMesh: MeshData
    private lateinit var portalDiscMesh: MeshData
    private lateinit var circleBuffer: FloatBuffer
    private var circleVertexCount = 0
    private lateinit var ticksBuffer: FloatBuffer
    private var ticksVertexCount = 0
    private lateinit var dustBuffer: FloatBuffer
    private var dustVertexCount = 0

    // Dynamic point lights (up to 8: engine glow, explosions, mining/weapon beam impacts)
    private val lightPosRadius = FloatArray(8 * 4)
    private val lightColorIntensity = FloatArray(8 * 4)
    private var activeLightCount = 0

    // Cached GLSL uniform & attribute locations (eliminates per-draw JNI string lookups)
    private var pbrUMvp = -1; private var pbrUModel = -1; private var pbrUSunDir = -1
    private var pbrUNebula = -1; private var pbrUEye = -1; private var pbrUTint = -1
    private var pbrUAccent = -1; private var pbrUMatType = -1; private var pbrUAlpha = -1; private var pbrUTime = -1; private var pbrUHitFlash = -1
    private var pbrULightCount = -1; private var pbrULightPosRadius = -1; private var pbrULightColorIntensity = -1
    private var pbrULightVp = -1; private var pbrUShadowMap = -1; private var pbrUShadowEnabled = -1
    private var pbrAPos = -1; private var pbrANorm = -1; private var pbrACol = -1; private var pbrAEm = -1
    private var shadowULightVp = -1; private var shadowUModel = -1; private var shadowAPos = -1

    private var fxUMvp = -1; private var fxUModel = -1; private var fxUColor = -1
    private var fxUMode = -1; private var fxUTime = -1; private var fxUEye = -1
    private var fxUSunDir = -1; private var fxUPlanetCenter = -1; private var fxUPlanetRadius = -1
    private var fxAPos = -1; private var fxANorm = -1

    private var beamUMvp = -1; private var beamUColor = -1; private var beamUTime = -1
    private var beamAPos = -1; private var beamAUv = -1

    private var lineUMvp = -1; private var lineUColor = -1; private var lineUIsPoint = -1
    private var lineAPos = -1

    private fun uploadMeshToVbo(mesh: MeshData): MeshData {
        val ids = IntArray(1)
        GLES30.glGenBuffers(1, ids, 0)
        val vbo = ids[0]
        if (vbo != 0) {
            mesh.buffer.position(0)
            GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, vbo)
            GLES30.glBufferData(
                GLES30.GL_ARRAY_BUFFER,
                mesh.vertexCount * 40,
                mesh.buffer,
                GLES30.GL_STATIC_DRAW
            )
            GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, 0)
            mesh.vboId = vbo
        }
        return mesh
    }

    // Matrices
    private val projMatrix = FloatArray(16)
    private val viewMatrix = FloatArray(16)
    private val vpMatrix = FloatArray(16)
    @Volatile private var lastVpMatrix = FloatArray(16)
    private val modelMatrix = FloatArray(16)
    private val mvpMatrix = FloatArray(16)

    fun resetCamera() {
        targetYaw = 0.72f
        targetPitch = 0.22f
        targetDist = 9.5f
    }

    override fun onSurfaceCreated(gl: GL10?, config: EGLConfig?) {
        GLES30.glClearColor(0.006f, 0.009f, 0.016f, 1f)
        GLES30.glEnable(GLES30.GL_DEPTH_TEST)
        GLES30.glEnable(GLES30.GL_BLEND)
        GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)

        bgProgram = createProgram("BG", BG_VERT, BG_FRAG)
        pbrProgram = createProgram("PBR", PBR_VERT, PBR_FRAG)
        shadowProgram = createProgram("SHADOW", SHADOW_VERT, SHADOW_FRAG)
        fxProgram = createProgram("FX", FX_VERT, FX_FRAG)
        beamProgram = createProgram("BEAM", BEAM_VERT, BEAM_FRAG)
        lineProgram = createProgram("LINE", LINE_VERT, LINE_FRAG)
        bloomExtractProgram = createProgram("BLOOM_EXT", POST_VERT, BLOOM_EXTRACT_FRAG)
        blurProgram = createProgram("BLUR", POST_VERT, BLUR_FRAG)
        compositeProgram = createProgram("COMP", POST_VERT, COMPOSITE_FRAG)

        // Cache hot-path uniform and attribute locations once
        pbrUMvp = GLES30.glGetUniformLocation(pbrProgram, "uMvp")
        pbrUModel = GLES30.glGetUniformLocation(pbrProgram, "uModel")
        pbrUSunDir = GLES30.glGetUniformLocation(pbrProgram, "uSunDir")
        pbrUNebula = GLES30.glGetUniformLocation(pbrProgram, "uNebula")
        pbrUEye = GLES30.glGetUniformLocation(pbrProgram, "uEye")
        pbrUTint = GLES30.glGetUniformLocation(pbrProgram, "uTint")
        pbrUAccent = GLES30.glGetUniformLocation(pbrProgram, "uAccent")
        pbrUMatType = GLES30.glGetUniformLocation(pbrProgram, "uMatType")
        pbrUAlpha = GLES30.glGetUniformLocation(pbrProgram, "uAlpha")
        pbrUTime = GLES30.glGetUniformLocation(pbrProgram, "uTime")
        pbrUHitFlash = GLES30.glGetUniformLocation(pbrProgram, "uHitFlash")
        pbrULightCount = GLES30.glGetUniformLocation(pbrProgram, "uLightCount")
        pbrULightPosRadius = GLES30.glGetUniformLocation(pbrProgram, "uLightPosRadius")
        pbrULightColorIntensity = GLES30.glGetUniformLocation(pbrProgram, "uLightColorIntensity")
        pbrULightVp = GLES30.glGetUniformLocation(pbrProgram, "uLightVp")
        pbrUShadowMap = GLES30.glGetUniformLocation(pbrProgram, "uShadowMap")
        pbrUShadowEnabled = GLES30.glGetUniformLocation(pbrProgram, "uShadowEnabled")
        pbrAPos = GLES30.glGetAttribLocation(pbrProgram, "aPos")
        pbrANorm = GLES30.glGetAttribLocation(pbrProgram, "aNorm")
        pbrACol = GLES30.glGetAttribLocation(pbrProgram, "aColor")
        pbrAEm = GLES30.glGetAttribLocation(pbrProgram, "aEmissive")

        shadowULightVp = GLES30.glGetUniformLocation(shadowProgram, "uLightVp")
        shadowUModel = GLES30.glGetUniformLocation(shadowProgram, "uModel")
        shadowAPos = GLES30.glGetAttribLocation(shadowProgram, "aPos")
        initShadowMapFbo()

        fxUMvp = GLES30.glGetUniformLocation(fxProgram, "uMvp")
        fxUModel = GLES30.glGetUniformLocation(fxProgram, "uModel")
        fxUColor = GLES30.glGetUniformLocation(fxProgram, "uColor")
        fxUMode = GLES30.glGetUniformLocation(fxProgram, "uMode")
        fxUTime = GLES30.glGetUniformLocation(fxProgram, "uTime")
        fxUEye = GLES30.glGetUniformLocation(fxProgram, "uEye")
        fxUSunDir = GLES30.glGetUniformLocation(fxProgram, "uSunDir")
        fxUPlanetCenter = GLES30.glGetUniformLocation(fxProgram, "uPlanetCenter")
        fxUPlanetRadius = GLES30.glGetUniformLocation(fxProgram, "uPlanetRadius")
        fxAPos = GLES30.glGetAttribLocation(fxProgram, "aPos")
        fxANorm = GLES30.glGetAttribLocation(fxProgram, "aNorm")

        beamUMvp = GLES30.glGetUniformLocation(beamProgram, "uMvp")
        beamUColor = GLES30.glGetUniformLocation(beamProgram, "uColor")
        beamUTime = GLES30.glGetUniformLocation(beamProgram, "uTime")
        beamAPos = GLES30.glGetAttribLocation(beamProgram, "aPos")
        beamAUv = GLES30.glGetAttribLocation(beamProgram, "aUv")

        lineUMvp = GLES30.glGetUniformLocation(lineProgram, "uMvp")
        lineUColor = GLES30.glGetUniformLocation(lineProgram, "uColor")
        lineUIsPoint = GLES30.glGetUniformLocation(lineProgram, "uIsPoint")
        lineAPos = GLES30.glGetAttribLocation(lineProgram, "aPos")

        val quad = floatArrayOf(-1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f)
        quadBuffer = ByteBuffer.allocateDirect(quad.size * 4).order(ByteOrder.nativeOrder()).asFloatBuffer().apply {
            put(quad); position(0)
        }
        beamQuadBuffer = ByteBuffer.allocateDirect(4 * 5 * 4).order(ByteOrder.nativeOrder()).asFloatBuffer()

        // Upload Blender-generated .vfmesh models (with procedural fallback) to GPU VBOs
        citadelMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "citadel") { MeshFactory.createCitadelMesh() })
        finalBossMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "final_boss") { MeshFactory.createCitadelMesh() })
        citadelRingMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "citadel_ring") { MeshFactory.createCitadelOuterRingMesh() })
        dockyardHangarMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "dockyard_hangar") { MeshFactory.createCitadelMesh() })
        stargateMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "stargate") { MeshFactory.createStargateMesh() })
        for (id in 0..13) {
            shipMeshes[id] = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "ship_$id") { MeshFactory.createShipMesh(id.coerceAtMost(9)) })
        }
        pirateFrigateMesh = shipMeshes[10] ?: uploadMeshToVbo(MeshFactory.createPirateShipMesh(10))
        pirateCruiserMesh = shipMeshes[11] ?: uploadMeshToVbo(MeshFactory.createPirateShipMesh(11))
        pirateDreadMesh = shipMeshes[12] ?: uploadMeshToVbo(MeshFactory.createPirateShipMesh(12))
        asteroidMeshes = (0 until 8).map { idx ->
            uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "asteroid_$idx") { MeshFactory.createAsteroidVariant(idx % 3) })
        }
        sphereMesh = uploadMeshToVbo(MeshFactory.createSmoothSphereMesh())
        flatRingMesh = uploadMeshToVbo(MeshFactory.createFlatRingDiskMesh())
        sovHubMesh = uploadMeshToVbo(MeshFactory.createSovHubMesh())
        anomRockMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "anom_rock") { MeshFactory.createAsteroidVariant(0) })
        anomCombatMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "anom_combat") { MeshFactory.createSovHubMesh() })
        anomRelicMesh = uploadMeshToVbo(VfMeshLoader.loadOrFallback(assets, "anom_relic") { MeshFactory.createSovHubMesh() })
        stashVaultMesh = uploadMeshToVbo(MeshFactory.createStashVaultMesh())
        wreckMesh = uploadMeshToVbo(MeshFactory.createWreckMesh())
        sentryMesh = uploadMeshToVbo(MeshFactory.createSentryTurretMesh())
        droneMesh = uploadMeshToVbo(MeshFactory.createDroneMesh())
        thrusterMesh = uploadMeshToVbo(MeshFactory.createThrusterConeMesh())
        portalDiscMesh = uploadMeshToVbo(MeshFactory.createPortalDiscMesh())

        val (cb, cv) = MeshFactory.createCircleLineBuffer()
        circleBuffer = cb
        circleVertexCount = cv

        val (tb, tv) = MeshFactory.createTacticalTicksBuffer()
        ticksBuffer = tb
        ticksVertexCount = tv

        val (db, dv) = MeshFactory.createSpaceDustPoints()
        dustBuffer = db
        dustVertexCount = dv
        dustStreakBuffer = ByteBuffer.allocateDirect(dv * 2 * 3 * 4).order(ByteOrder.nativeOrder()).asFloatBuffer()
        sparkRenderBuffer = ByteBuffer.allocateDirect(maxSparks * 3 * 4).order(ByteOrder.nativeOrder()).asFloatBuffer()

        postProcessReady = false
    }

    override fun onSurfaceChanged(gl: GL10?, w: Int, h: Int) {
        width = w.coerceAtLeast(1)
        height = h.coerceAtLeast(1)
        viewportWidth = width
        viewportHeight = height
        GLES30.glViewport(0, 0, width, height)
        updateProjection(52f)
        initPostProcessFbos(width, height)
    }

    private fun releasePostProcessFbos() {
        val fbos = intArrayOf(sceneFbo, bloomFboA, bloomFboB).filter { it != 0 }.toIntArray()
        if (fbos.isNotEmpty()) GLES30.glDeleteFramebuffers(fbos.size, fbos, 0)
        val texs = intArrayOf(sceneTex, sceneDepthTex, bloomTexA, bloomTexB).filter { it != 0 }.toIntArray()
        if (texs.isNotEmpty()) GLES30.glDeleteTextures(texs.size, texs, 0)
        sceneFbo = 0; sceneTex = 0; sceneDepthTex = 0
        bloomFboA = 0; bloomTexA = 0
        bloomFboB = 0; bloomTexB = 0
        postProcessReady = false
    }

    private fun createColorTexture(w: Int, h: Int, internalFmt: Int, type: Int): Int {
        val ids = IntArray(1)
        GLES30.glGenTextures(1, ids, 0)
        val tex = ids[0]
        GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, tex)
        GLES30.glTexImage2D(GLES30.GL_TEXTURE_2D, 0, internalFmt, w, h, 0, GLES30.GL_RGBA, type, null)
        GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_MIN_FILTER, GLES30.GL_LINEAR)
        GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_MAG_FILTER, GLES30.GL_LINEAR)
        GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_WRAP_S, GLES30.GL_CLAMP_TO_EDGE)
        GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_WRAP_T, GLES30.GL_CLAMP_TO_EDGE)
        return tex
    }

    private fun initPostProcessFbos(w: Int, h: Int) {
        releasePostProcessFbos()
        // 0.85x internal scene scale cuts mobile GPU pixel fill by ~28% while keeping crisp GL_LINEAR output
        sceneW = (w * 0.85f).roundToInt().coerceAtLeast(1)
        sceneH = (h * 0.85f).roundToInt().coerceAtLeast(1)
        bloomW = (w / 4).coerceAtLeast(1)
        bloomH = (h / 4).coerceAtLeast(1)

        // Try RGBA16F scene target first for true HDR bloom; fall back cleanly to RGBA8
        val fboIds = IntArray(1)
        val dTexIds = IntArray(1)
        var sceneOk = false

        val formats = listOf(
            GLES30.GL_RGBA16F to GLES30.GL_HALF_FLOAT,
            GLES30.GL_RGBA8 to GLES30.GL_UNSIGNED_BYTE
        )
        val depthFormats = listOf(
            GLES30.GL_DEPTH_COMPONENT24 to GLES30.GL_UNSIGNED_INT,
            GLES30.GL_DEPTH_COMPONENT16 to GLES30.GL_UNSIGNED_SHORT
        )

        outer@ for ((colFmt, colType) in formats) {
            for ((depthInternalFmt, depthType) in depthFormats) {
                GLES30.glGenFramebuffers(1, fboIds, 0)
                val fbo = fboIds[0]
                val tex = createColorTexture(sceneW, sceneH, colFmt, colType)
                GLES30.glGenTextures(1, dTexIds, 0)
                val dTex = dTexIds[0]
                GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, dTex)
                GLES30.glTexImage2D(GLES30.GL_TEXTURE_2D, 0, depthInternalFmt, sceneW, sceneH, 0, GLES30.GL_DEPTH_COMPONENT, depthType, null)
                GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_MIN_FILTER, GLES30.GL_NEAREST)
                GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_MAG_FILTER, GLES30.GL_NEAREST)
                GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_WRAP_S, GLES30.GL_CLAMP_TO_EDGE)
                GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_WRAP_T, GLES30.GL_CLAMP_TO_EDGE)

                GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, fbo)
                GLES30.glFramebufferTexture2D(GLES30.GL_FRAMEBUFFER, GLES30.GL_COLOR_ATTACHMENT0, GLES30.GL_TEXTURE_2D, tex, 0)
                GLES30.glFramebufferTexture2D(GLES30.GL_FRAMEBUFFER, GLES30.GL_DEPTH_ATTACHMENT, GLES30.GL_TEXTURE_2D, dTex, 0)

                val status = GLES30.glCheckFramebufferStatus(GLES30.GL_FRAMEBUFFER)
                if (status == GLES30.GL_FRAMEBUFFER_COMPLETE) {
                    sceneFbo = fbo; sceneTex = tex; sceneDepthTex = dTex
                    sceneOk = true
                    break@outer
                } else {
                    GLES30.glDeleteFramebuffers(1, intArrayOf(fbo), 0)
                    GLES30.glDeleteTextures(2, intArrayOf(tex, dTex), 0)
                }
            }
        }

        if (!sceneOk) {
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, 0)
            Log.w("SpaceGLRenderer", "Scene FBO unavailable, rendering directly to screen")
            return
        }

        fun makeBloomPair(): Pair<Int, Int>? {
            val ids = IntArray(1)
            GLES30.glGenFramebuffers(1, ids, 0)
            val fbo = ids[0]
            val tex = createColorTexture(bloomW, bloomH, GLES30.GL_RGBA8, GLES30.GL_UNSIGNED_BYTE)
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, fbo)
            GLES30.glFramebufferTexture2D(GLES30.GL_FRAMEBUFFER, GLES30.GL_COLOR_ATTACHMENT0, GLES30.GL_TEXTURE_2D, tex, 0)
            if (GLES30.glCheckFramebufferStatus(GLES30.GL_FRAMEBUFFER) == GLES30.GL_FRAMEBUFFER_COMPLETE) {
                return fbo to tex
            }
            GLES30.glDeleteFramebuffers(1, intArrayOf(fbo), 0)
            GLES30.glDeleteTextures(1, intArrayOf(tex), 0)
            return null
        }

        val pairA = makeBloomPair()
        val pairB = makeBloomPair()
        GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, 0)

        if (pairA != null && pairB != null) {
            bloomFboA = pairA.first; bloomTexA = pairA.second
            bloomFboB = pairB.first; bloomTexB = pairB.second
            postProcessReady = true
        } else {
            releasePostProcessFbos()
        }
    }

    private fun updateProjection(fovDeg: Float) {
        currentFov = fovDeg
        val aspect = width.toFloat() / height.toFloat()
        Matrix.perspectiveM(projMatrix, 0, fovDeg, aspect, 0.35f, 380f)
    }

    override fun onDrawFrame(gl: GL10?) {
        val state = stateProvider()

        val nowCamCheckNs = System.nanoTime()
        if (abs(targetYaw - prevTargetYaw) > 0.001f || abs(targetPitch - prevTargetPitch) > 0.001f || abs(targetDist - prevTargetDist) > 0.01f) {
            lastCamInputNs = nowCamCheckNs
            prevTargetYaw = targetYaw
            prevTargetPitch = targetPitch
            prevTargetDist = targetDist
        }
        val camIdle = (nowCamCheckNs - lastCamInputNs) > 2_000_000_000L
        val sceneQuiet = state.flightMode == FlightMode.IDLE &&
            state.beams.isEmpty() &&
            state.explosions.isEmpty() &&
            state.missiles.isEmpty() &&
            state.scanWaveProgress < 0f &&
            camIdle

        val effectiveFps = when {
            state.settings.batterySaver && state.flightMode == FlightMode.DOCKED -> 15
            state.settings.batterySaver && state.activeOverlay != ActiveOverlay.NONE -> 15
            state.settings.batterySaver && sceneQuiet -> min(state.settings.targetFps, 30)
            else -> state.settings.targetFps.coerceIn(24, 60)
        }
        if (effectiveFps < 55) {
            val targetFrameNs = 1_000_000_000L / effectiveFps
            val nowNs = System.nanoTime()
            val elapsedNs = nowNs - lastFrameNs
            if (elapsedNs < targetFrameNs) {
                val sleepMs = (targetFrameNs - elapsedNs) / 1_000_000L
                if (sleepMs > 1L) {
                    try { Thread.sleep(sleepMs) } catch (_: InterruptedException) {}
                }
            }
        }
        val frameDt = ((System.nanoTime() - lastFrameNs) / 1_000_000_000f).coerceIn(0.004f, 0.08f)
        lastFrameNs = System.nanoTime()
        val timeSec = (lastFrameNs - startTimeNs) / 1_000_000_000f

        // Micro-smooth ship kinematics across VSync vs simulation phase
        val shouldSnapShip = !renderShipInitialized ||
            state.currentSiteId != lastRenderedSiteId ||
            state.currentSystemId != lastRenderedSystemId ||
            state.flightMode == FlightMode.DOCKED ||
            hypot(state.shipX - renderShipX, state.shipZ - renderShipZ) > 6f
        prevRenderShipX = renderShipX
        prevRenderShipY = renderShipY
        prevRenderShipZ = renderShipZ
        prevRenderShipYaw = renderShipYaw
        if (shouldSnapShip) {
            renderShipX = state.shipX
            renderShipY = state.shipY
            renderShipZ = state.shipZ
            renderShipYaw = state.shipYaw
            renderShipRoll = 0f
            prevRenderShipYaw = renderShipYaw
            prevRenderShipX = renderShipX
            prevRenderShipY = renderShipY
            prevRenderShipZ = renderShipZ
            renderShipInitialized = true
            lastRenderedSiteId = state.currentSiteId
            lastRenderedSystemId = state.currentSystemId
        } else {
            val shipAlpha = 1f - exp(-frameDt * 26f)
            renderShipX += (state.shipX - renderShipX) * shipAlpha
            renderShipY += (state.shipY - renderShipY) * shipAlpha
            renderShipZ += (state.shipZ - renderShipZ) * shipAlpha
            renderShipYaw = lerpAngle(renderShipYaw, state.shipYaw, shipAlpha)
            var yawDelta = (renderShipYaw - prevRenderShipYaw) % (2f * PI.toFloat())
            if (yawDelta > PI.toFloat()) yawDelta -= 2f * PI.toFloat()
            if (yawDelta < -PI.toFloat()) yawDelta += 2f * PI.toFloat()
            val desiredRoll = (-yawDelta * 14f).coerceIn(-0.48f, 0.48f)
            renderShipRoll += (desiredRoll - renderShipRoll) * (frameDt * 6f).coerceAtMost(1f)
        }

        val usePost = postProcessReady && !state.settings.batterySaver.let {
            it && (state.flightMode == FlightMode.DOCKED || state.activeOverlay != ActiveOverlay.NONE)
        }

        if (usePost) {
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, sceneFbo)
            GLES30.glViewport(0, 0, sceneW, sceneH)
        } else {
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, 0)
            GLES30.glViewport(0, 0, width, height)
        }
        GLES30.glClear(GLES30.GL_COLOR_BUFFER_BIT or GLES30.GL_DEPTH_BUFFER_BIT)

        val sys = state.currentSystem
        val isWarping = state.flightMode == FlightMode.WARPING
        val isJumping = state.flightMode == FlightMode.JUMPING
        val warpAmt = if (isWarping) (0.35f + sin(state.warpProgress * PI.toFloat()) * 0.65f) else 0f
        val jumpAmt = if (isJumping) (0.4f + sin(state.jumpProgress * PI.toFloat()) * 0.8f) else 0f

        val desiredFov = when {
            isJumping -> 68f
            isWarping -> 64f
            state.flightMode == FlightMode.ALIGNING -> 55f
            else -> 52f
        }
        if (abs(desiredFov - currentFov) > 0.1f) {
            updateProjection(currentFov + (desiredFov - currentFov) * (frameDt * 6f).coerceAtMost(1f))
        }

        if (isWarping || isJumping) {
            // Smoothly glide camera behind & slightly above the ship for cinematic warp effects
            val chaseYaw = renderShipYaw + PI.toFloat()
            val chasePitch = 0.20f // Natural ~11.5 deg chase angle behind the ship (not flat behind)
            val glide = (frameDt * 3.8f).coerceAtMost(1f)
            targetYaw = lerpAngle(targetYaw, chaseYaw, glide)
            targetPitch += (chasePitch - targetPitch) * glide
        }

        val damp = (frameDt * 10f).coerceAtMost(1f)
        val isDockedShowcase = state.flightMode == FlightMode.DOCKED
        if (isDockedShowcase) {
            cameraYaw += (-0.42f + sin(timeSec * 0.15f) * 0.14f - cameraYaw) * (frameDt * 3f).coerceAtMost(1f)
            cameraPitch += (0.20f - cameraPitch) * damp
            cameraDist += (13.2f - cameraDist) * damp
        } else {
            cameraYaw += (targetYaw - cameraYaw) * damp
            cameraPitch += (targetPitch.coerceIn(-1.15f, 1.25f) - cameraPitch) * damp
            cameraDist += (targetDist.coerceIn(4.5f, 160f) - cameraDist) * damp
        }

        val focusX = renderShipX + (if (isDockedShowcase) 3.6f else 0f)
        val focusY = renderShipY
        val focusZ = renderShipZ - (if (isDockedShowcase) 4.8f else 0f)
        val eyeX = focusX + cameraDist * cos(cameraPitch) * sin(cameraYaw)
        val eyeY = focusY + cameraDist * sin(cameraPitch)
        val eyeZ = focusZ + cameraDist * cos(cameraPitch) * cos(cameraYaw)

        Matrix.setLookAtM(viewMatrix, 0, eyeX, eyeY, eyeZ, focusX, focusY, focusZ, 0f, 1f, 0f)
        Matrix.multiplyMM(vpMatrix, 0, projMatrix, 0, viewMatrix, 0)
        lastVpMatrix = vpMatrix.copyOf()

        var fx = focusX - eyeX; var fy = focusY - eyeY; var fz = focusZ - eyeZ
        val fl = sqrt(fx * fx + fy * fy + fz * fz).coerceAtLeast(1e-5f)
        fx /= fl; fy /= fl; fz /= fl
        var rx = -fz; var ry = 0f; var rz = fx
        val rl = sqrt(rx * rx + rz * rz).coerceAtLeast(1e-5f)
        rx /= rl; rz /= rl
        val ux = ry * fz - rz * fy
        val uy = rz * fx - rx * fz
        val uz = rx * fy - ry * fx

        val sunA = sys.sunAngleRad
        var sx = cos(sunA) * 0.85f
        var sy = 0.34f + 0.14f * sin(sunA * 1.7f)
        var sz = sin(sunA) * 0.85f
        val sl = sqrt(sx * sx + sy * sy + sz * sz).coerceAtLeast(1e-5f)
        sx /= sl; sy /= sl; sz /= sl

        // Gather up to 8 dynamic point lights (engine glow, explosions, weapon/mining beam impacts)
        activeLightCount = 0
        fun addPointLight(lx: Float, ly: Float, lz: Float, lRad: Float, lr: Float, lg: Float, lb: Float, lInt: Float) {
            if (activeLightCount >= 8) return
            val o = activeLightCount * 4
            lightPosRadius[o] = lx; lightPosRadius[o + 1] = ly; lightPosRadius[o + 2] = lz; lightPosRadius[o + 3] = lRad
            lightColorIntensity[o] = lr; lightColorIntensity[o + 1] = lg; lightColorIntensity[o + 2] = lb; lightColorIntensity[o + 3] = lInt
            activeLightCount++
        }
        if (state.flightMode != FlightMode.DOCKED) {
            val sfX = sin(renderShipYaw); val sfZ = cos(renderShipYaw)
            val isWarp = state.flightMode == FlightMode.WARPING || state.flightMode == FlightMode.JUMPING
            addPointLight(
                renderShipX - sfX * 2.4f, renderShipY, renderShipZ - sfZ * 2.4f, 18f,
                if (isWarp) 0.30f else 1.0f, if (isWarp) 0.78f else 0.52f, if (isWarp) 1.0f else 0.14f,
                if (isWarp) 5.5f else 2.2f
            )
        }
        for (ex in state.explosions) {
            val t = (1f - (ex.age / ex.maxAge.coerceAtLeast(0.1f)).coerceIn(0f, 1f))
            addPointLight(ex.x, ex.y, ex.z, 38f, ex.r, ex.g, ex.b, t * t * 9.0f)
        }
        for (b in state.beams) {
            addPointLight(b.toX, b.toY, b.toZ, 16f, b.r, b.g, b.b, if (b.isMining) 3.2f else 4.2f)
        }

        // 0. Directional Sun Shadow Map (1024x1024)
        renderShadowPass(state, sx, sy, sz, state.flightMode == FlightMode.DOCKED, warpAmt > 0.45f || jumpAmt > 0.42f)

        // Re-bind scene target after shadow pass
        if (usePost) {
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, sceneFbo)
            GLES30.glViewport(0, 0, sceneW, sceneH)
        } else {
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, 0)
            GLES30.glViewport(0, 0, width, height)
        }

        // 1. 3D Spherical Skybox (Deep Obsidian Cosmos, Dust-Rifted Nebula, Pinpoint Stars, Blazing Sun & Warp Tunnel)
        drawSkybox(timeSec, sys.nebulaR, sys.nebulaG, sys.nebulaB, warpAmt, jumpAmt, fx, fy, fz, rx, ry, rz, ux, uy, uz, sx, sy, sz)

        GLES30.glEnable(GLES30.GL_DEPTH_TEST)
        GLES30.glDepthMask(true)
        GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)

        // 2. Hero Ringed Planet & Shadowed Companion Moon framed in scenic upper-left sky
        val planetAngle = -2.06f + 0.12f * sin(sunA)
        val planetDist = 110f
        val planetX = focusX + sin(planetAngle) * planetDist
        val planetY = focusY + 12f
        val planetZ = focusZ + cos(planetAngle) * planetDist
        val planetR = 20.0f
        val pColR = (0.28f + sys.nebulaR * 0.72f).coerceAtMost(0.95f)
        val pColG = (0.30f + sys.nebulaG * 0.72f).coerceAtMost(0.95f)
        val pColB = (0.40f + sys.nebulaB * 0.72f).coerceAtMost(0.95f)
        drawPbrMesh(
            mesh = sphereMesh,
            x = planetX, y = planetY, z = planetZ,
            scaleX = planetR, scaleY = planetR, scaleZ = planetR,
            rotY = timeSec * 0.018f,
            sunX = sx, sunY = sy, sunZ = sz,
            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
            tintR = pColR, tintG = pColG, tintB = pColB,
            accentR = if (sys.security >= 0.5) 0.9f else 0.1f, accentG = 0.55f, accentB = 0.25f,
            matType = 2,
            timeSec = timeSec
        )
        // Companion Moon
        val moonAngle = planetAngle - 0.30f
        val moonX = focusX + sin(moonAngle) * 114f
        val moonY = focusY + 20f
        val moonZ = focusZ + cos(moonAngle) * 114f
        drawPbrMesh(
            mesh = sphereMesh,
            x = moonX, y = moonY, z = moonZ,
            scaleX = 3.6f, scaleY = 3.6f, scaleZ = 3.6f,
            rotY = timeSec * 0.04f,
            sunX = sx, sunY = sy, sunZ = sz,
            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
            tintR = 0.55f, tintG = 0.54f, tintB = 0.56f,
            accentR = 0f, accentG = 0f, accentB = 0f,
            matType = 2,
            timeSec = timeSec
        )

        // 3. Player Ship (or Dockyard Hangar Interior when Docked!)
        val isDocked = state.flightMode == FlightMode.DOCKED
        if (isDocked) {
            // Render 3D Station Dockyard Hangar interior with dedicated architectural indoor lighting (matType = 5)
            drawPbrMesh(
                mesh = dockyardHangarMesh,
                x = renderShipX, y = renderShipY, z = renderShipZ,
                scaleX = 1.0f, scaleY = 1.0f, scaleZ = 1.0f,
                rotY = 0f,
                sunX = 0.25f, sunY = 0.90f, sunZ = 0.35f,
                nr = 0.56f, ng = 0.62f, nb = 0.72f,
                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                tintR = 0.96f, tintG = 0.98f, tintB = 1.02f,
                matType = 5,
                timeSec = timeSec
            )
            if (state.wingmanHired) {
                val wmMesh = shipMeshes[state.activeShip.hullShapeId] ?: shipMeshes[0] ?: pirateCruiserMesh
                drawPbrMesh(
                    mesh = wmMesh,
                    x = renderShipX + 4.6f, y = renderShipY, z = renderShipZ - 2.0f,
                    scaleX = 0.92f, scaleY = 0.92f, scaleZ = 0.92f,
                    rotY = -0.25f,
                    sunX = 0.25f, sunY = 0.90f, sunZ = 0.35f,
                    nr = 0.48f, ng = 0.52f, nb = 0.62f,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                    tintR = 0.38f, tintG = 0.24f, tintB = 0.18f,
                    accentR = 1.00f, accentG = 0.68f, accentB = 0.20f,
                    matType = 0,
                    timeSec = timeSec
                )
                GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                GLES30.glDepthMask(false)
                drawFxMesh(
                    mesh = wmMesh,
                    x = renderShipX + 4.6f, y = renderShipY, z = renderShipZ - 2.0f,
                    scaleX = 0.92f * 1.028f, scaleY = 0.92f * 1.028f, scaleZ = 0.92f * 1.028f,
                    rotY = -0.25f,
                    r = 0.30f, g = 0.76f, b = 1.00f, alpha = 0.12f,
                    mode = 7, timeSec = timeSec,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                )
                GLES30.glDepthMask(true)
            }
        }
        val shipMesh = shipMeshes[state.activeShip.hullShapeId] ?: shipMeshes[0]!!
        val shipScale = when (state.activeShip.hullShapeId) {
            8 -> if (isDocked) 0.68f else 1.0f
            5 -> 1.55f
            4, 2 -> 1.28f
            7 -> 1.35f
            else -> 1.0f
        }
        val hoverY = if (isDocked) sin(timeSec * 1.35f) * 0.14f + 0.15f else 0f
        val isCloaked = !isDocked && state.gateCloakRemainingSec > 0f
        val livery = when (state.activeShip.hullShapeId) {
            0  -> floatArrayOf(0.56f, 0.74f, 1.00f, 1.00f, 0.74f, 0.18f) // Drifter: Cobalt Steel + Solar Gold
            1  -> floatArrayOf(1.00f, 0.78f, 0.26f, 1.00f, 0.82f, 0.24f) // Prospector/Harvester: Industrial Gold
            2  -> floatArrayOf(1.00f, 0.58f, 0.22f, 1.00f, 0.66f, 0.14f) // Mining Barges: Titanium Amber
            3  -> floatArrayOf(1.00f, 0.30f, 0.32f, 1.00f, 0.70f, 0.18f) // Viper/Talon: Crimson Interceptor
            4  -> floatArrayOf(0.38f, 0.62f, 0.96f, 0.24f, 0.88f, 1.00f) // Corsair/Bastion: Royal Navy Slate
            5  -> floatArrayOf(1.00f, 1.00f, 1.04f, 1.00f, 0.78f, 0.20f) // Colossus: Imperial Pearl + Gold
            6  -> floatArrayOf(0.46f, 0.40f, 0.74f, 0.18f, 0.96f, 0.82f) // Specter: Midnight Violet + Teal
            7  -> floatArrayOf(0.72f, 0.80f, 0.54f, 1.00f, 0.56f, 0.12f) // Titan Freighter: Heavy Olive-Brass
            8  -> floatArrayOf(0.54f, 0.52f, 0.58f, 1.00f, 0.80f, 0.22f) // Aegis Sovereign: Obsidian & Gold
            13 -> floatArrayOf(0.62f, 0.92f, 1.08f, 0.35f, 0.95f, 1.00f) // Frostbite Cryo-Barge: Glacier Blue
            else -> floatArrayOf(0.85f, 0.88f, 0.94f, 0.96f, 0.56f, 0.16f)
        }
        drawPbrMesh(
            mesh = shipMesh,
            x = renderShipX, y = renderShipY + hoverY, z = renderShipZ,
            scaleX = shipScale, scaleY = shipScale, scaleZ = shipScale,
            rotY = if (isDocked) 0f else renderShipYaw, rotZ = if (isDocked) sin(timeSec * 0.65f) * 0.025f else renderShipRoll,
            sunX = if (isDocked) 0.32f else sx, sunY = if (isDocked) 0.85f else sy, sunZ = if (isDocked) 0.42f else sz,
            nr = if (isDocked) 0.58f else sys.nebulaR,
            ng = if (isDocked) 0.62f else sys.nebulaG,
            nb = if (isDocked) 0.74f else sys.nebulaB,
            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
            tintR = if (isCloaked) 0.45f else livery[0],
            tintG = if (isCloaked) 0.95f else livery[1],
            tintB = if (isCloaked) 1.15f else livery[2],
            accentR = livery[3], accentG = livery[4], accentB = livery[5],
            matType = if (isDocked) 4 else 0,
            alpha = if (isCloaked) 0.44f else 1.0f,
            timeSec = timeSec
        )

        // Conformal Hexagonal Power-Grid Shield Skin (active in space AND while docked)
        if (isDocked || state.shield > 1f) {
            val shieldBoostActive = !isDocked && state.modules.any { m ->
                m.active && GameCatalog.moduleById[m.moduleId]?.category == ModuleCategory.SHIELD_BOOSTER
            }
            val shAlpha = if (shieldBoostActive) (0.22f + 0.04f * sin(timeSec * 5.0f)) else if (isDocked) 0.12f else 0.10f
            GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
            GLES30.glDepthMask(false)
            drawFxMesh(
                mesh = shipMesh,
                x = renderShipX, y = renderShipY + hoverY, z = renderShipZ,
                scaleX = shipScale * 1.028f, scaleY = shipScale * 1.028f, scaleZ = shipScale * 1.028f,
                rotY = if (isDocked) 0f else renderShipYaw,
                rotZ = if (isDocked) sin(timeSec * 0.65f) * 0.025f else renderShipRoll,
                r = if (shieldBoostActive) 0.45f else 0.30f,
                g = if (shieldBoostActive) 0.88f else 0.76f,
                b = 1.00f,
                alpha = shAlpha,
                mode = 7,
                timeSec = timeSec,
                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
            )
            GLES30.glDepthMask(true)
        }

        // Orbiting combat drones (orbit radius scales cleanly outside each ship's hull)
        val dronePositions = ArrayList<FloatArray>()
        val wingmanDronePositions = ArrayList<FloatArray>()
        if (!isDocked && state.dronesDeployed && state.activeShip.droneBandwidth > 0 && !isWarping && !isJumping) {
            val droneOrbitR = when (state.activeShip.hullShapeId) {
                8 -> 7.2f
                5 -> 5.4f
                2 -> 5.2f
                7 -> 4.5f
                else -> 3.2f
            }
            for (d in 0 until state.activeShip.droneBandwidth) {
                val a = timeSec * 1.45f + d * (2f * PI.toFloat() / state.activeShip.droneBandwidth)
                val r = droneOrbitR + (d % 2) * 0.8f
                val dx = renderShipX + cos(a) * r
                val dy = renderShipY + 0.85f + sin(a * 2f) * 0.45f
                val dz = renderShipZ + sin(a) * r
                dronePositions.add(floatArrayOf(dx, dy, dz))
                drawPbrMesh(
                    mesh = droneMesh,
                    x = dx,
                    y = dy,
                    z = dz,
                    scaleX = 0.44f, scaleY = 0.44f, scaleZ = 0.44f,
                    rotY = -a,
                    sunX = sx, sunY = sy, sunZ = sz,
                    nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                    timeSec = timeSec
                )
            }
        }

        // 4. Space Entities (Solid PBR Pass)
        val projectedList = ArrayList<ProjectedEntity>(state.entities.size)
        if (!isDocked && !isWarping && !isJumping) {
            for (e in state.entities) {
                when (e.type) {
                    EntityType.ASTEROID -> {
                        val ore = e.oreType ?: OreType.VELDITE
                        val variant = abs(e.seed.toInt()) % asteroidMeshes.size
                        val isIce = ore.isIce
                        drawPbrMesh(
                            mesh = asteroidMeshes[variant],
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                            rotY = timeSec * 0.08f + e.seed, rotX = e.seed * 0.25f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            tintR = if (isIce) 0.25f else 0.48f + ore.colorR * 0.30f,
                            tintG = if (isIce) 0.85f else 0.46f + ore.colorG * 0.30f,
                            tintB = if (isIce) 1.00f else 0.48f + ore.colorB * 0.30f,
                            accentR = if (isIce) 0.35f else ore.colorR,
                            accentG = if (isIce) 0.95f else ore.colorG,
                            accentB = if (isIce) 1.00f else ore.colorB,
                            matType = if (isIce) 2 else 1,
                            timeSec = timeSec
                        )
                    }
                    EntityType.PIRATE_RAT -> {
                        if (e.isFinalBossStructure) {
                            val bossPulse = 0.85f + 0.15f * kotlin.math.sin(timeSec * 3.5f)
                            val bScale = e.radius * 0.95f
                            drawPbrMesh(
                                mesh = finalBossMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = bScale, scaleY = bScale, scaleZ = bScale,
                                rotY = timeSec * 0.035f,
                                sunX = sx, sunY = sy, sunZ = sz,
                                nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                tintR = 0.11f, tintG = 0.10f, tintB = 0.13f,
                                accentR = 1.00f * bossPulse, accentG = 0.10f, accentB = 0.14f,
                                matType = 0,
                                timeSec = timeSec
                            )
                            GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                            GLES30.glDepthMask(false)
                            drawFxMesh(
                                mesh = finalBossMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = bScale * 1.028f, scaleY = bScale * 1.028f, scaleZ = bScale * 1.028f,
                                rotY = timeSec * 0.035f,
                                r = 0.30f, g = 0.76f, b = 1.00f, alpha = 0.14f,
                                mode = 7, timeSec = timeSec,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                            )
                            GLES30.glDepthMask(true)
                        } else {
                            val yaw = if (e.headingYaw != 0f) e.headingYaw else atan2(renderShipX - e.x, renderShipZ - e.z)
                            val isDreadnought = e.isDreadnought || e.shipShapeId == 12 || e.name.contains("Dreadnought", ignoreCase = true) || e.name.contains("Abyssal", ignoreCase = true)
                            val pMesh = when {
                                isDreadnought -> pirateDreadMesh
                                e.shipShapeId == 9 -> shipMeshes[9] ?: pirateFrigateMesh
                                e.shipShapeId == 11 || e.shipShapeId == 4 || e.shipShapeId == 5 -> pirateCruiserMesh
                                else -> pirateFrigateMesh
                            }
                            val livery = abs((e.seed * 7f).toInt()) % 3
                            val gankPulse = if (e.isGanker) (0.65f + 0.35f * kotlin.math.sin(timeSec * 10f)) else 1f
                            val npcR = if (e.isGanker) 0.42f else if (isDreadnought) 0.24f else when (livery) { 0 -> 0.26f; 1 -> 0.34f; else -> 0.22f }
                            val npcG = if (e.isGanker) 0.05f else if (isDreadnought) 0.22f else when (livery) { 0 -> 0.26f; 1 -> 0.20f; else -> 0.28f }
                            val npcB = if (e.isGanker) 0.06f else if (isDreadnought) 0.28f else when (livery) { 0 -> 0.32f; 1 -> 0.24f; else -> 0.34f }
                            val ecmStunned = e.ecmJammedTimer > 0f
                            val ecmFlicker = if (ecmStunned) (0.55f + 0.45f * kotlin.math.sin(timeSec * 28f + e.seed * 13f)) else 1f
                            val accR = if (ecmStunned) 0.25f * ecmFlicker else if (e.isGanker) 1.00f * gankPulse else if (isDreadnought) 1.00f else when (livery) { 0 -> 1.00f; 1 -> 1.00f; else -> 0.86f }
                            val accG = if (ecmStunned) 0.90f * ecmFlicker else if (e.isGanker) 0.08f else if (isDreadnought) 0.28f else when (livery) { 0 -> 0.18f; 1 -> 0.48f; else -> 0.22f }
                            val accB = if (ecmStunned) 1.00f * ecmFlicker else if (e.isGanker) 0.08f else if (isDreadnought) 0.10f else when (livery) { 0 -> 0.20f; 1 -> 0.10f; else -> 0.92f }
                            val pScale = if (isDreadnought) e.radius * 0.55f else e.radius * 0.72f
                            drawPbrMesh(
                                mesh = pMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = pScale, scaleY = pScale, scaleZ = pScale,
                                rotY = yaw,
                                sunX = sx, sunY = sy, sunZ = sz,
                                nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                tintR = npcR, tintG = npcG, tintB = npcB,
                                accentR = accR, accentG = accG, accentB = accB,
                                matType = 0,
                                timeSec = timeSec
                            )
                            GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                            GLES30.glDepthMask(false)
                            drawFxMesh(
                                mesh = pMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = pScale * 1.028f, scaleY = pScale * 1.028f, scaleZ = pScale * 1.028f,
                                rotY = yaw,
                                r = 0.30f, g = 0.76f, b = 1.00f, alpha = 0.11f,
                                mode = 7, timeSec = timeSec,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                            )
                            GLES30.glDepthMask(true)
                        }
                    }
                    EntityType.STATION -> {
                        val cScale = e.radius * 0.60f
                        drawPbrMesh(
                            mesh = citadelMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = cScale, scaleY = cScale, scaleZ = cScale,
                            rotY = timeSec * 0.032f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            matType = 3,
                            timeSec = timeSec
                        )
                        drawPbrMesh(
                            mesh = citadelRingMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = cScale, scaleY = cScale, scaleZ = cScale,
                            rotY = -timeSec * 0.08f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            matType = 3,
                            timeSec = timeSec
                        )
                        // Conformal Electrical Micro-Hex Shield completely surrounding the Starport (Core + Outer Ring)
                        GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                        GLES30.glDepthMask(false)
                        drawFxMesh(
                            mesh = citadelMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = cScale * 1.028f, scaleY = cScale * 1.028f, scaleZ = cScale * 1.028f,
                            rotY = timeSec * 0.032f,
                            r = 0.32f, g = 0.80f, b = 1.00f, alpha = 0.14f,
                            mode = 7, timeSec = timeSec,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                        )
                        drawFxMesh(
                            mesh = citadelRingMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = cScale * 1.028f, scaleY = cScale * 1.028f, scaleZ = cScale * 1.028f,
                            rotY = -timeSec * 0.08f,
                            r = 0.32f, g = 0.80f, b = 1.00f, alpha = 0.14f,
                            mode = 7, timeSec = timeSec,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                        )
                        GLES30.glDepthMask(true)
                    }
                    EntityType.STARGATE -> {
                        drawPbrMesh(
                            mesh = stargateMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                            rotY = 0f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            matType = 3,
                            timeSec = timeSec
                        )
                    }
                    EntityType.SENTRY_TURRET -> {
                        val targetRat = state.entities.firstOrNull { it.type == EntityType.PIRATE_RAT }
                        val yaw = if (targetRat != null) atan2(targetRat.x - e.x, targetRat.z - e.z) else 0f
                        drawPbrMesh(
                            mesh = sentryMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                            rotY = yaw,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            timeSec = timeSec
                        )
                    }
                    EntityType.WRECK -> {
                        drawPbrMesh(
                            mesh = wreckMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius * 1.15f, scaleY = e.radius * 1.15f, scaleZ = e.radius * 1.15f,
                            rotY = timeSec * 0.2f + e.seed, rotX = 0.4f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            timeSec = timeSec
                        )
                    }
                    EntityType.STASH -> {
                        drawPbrMesh(
                            mesh = stashVaultMesh,
                            x = e.x, y = e.y + sin(timeSec * 1.8f) * 0.2f, z = e.z,
                            scaleX = 1.1f, scaleY = 1.1f, scaleZ = 1.1f,
                            rotY = timeSec * 0.7f, rotX = 0.35f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            timeSec = timeSec
                        )
                    }
                    EntityType.MOON_NODE -> {
                        drawPbrMesh(
                            mesh = sphereMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                            rotY = timeSec * 0.05f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            tintR = 0.65f, tintG = 0.60f, tintB = 0.56f,
                            accentR = 0f, accentG = 0f, accentB = 0f,
                            matType = 2,
                            timeSec = timeSec
                        )
                        drawPbrMesh(
                            mesh = sovHubMesh,
                            x = e.x, y = e.y + e.radius + 1.1f, z = e.z,
                            scaleX = 0.85f, scaleY = 0.85f, scaleZ = 0.85f,
                            rotY = timeSec * 0.5f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            matType = 3,
                            timeSec = timeSec
                        )
                    }
                    EntityType.NPC_MINER -> {
                        if (e.aiState != 3) {
                            val mMesh = shipMeshes[e.shipShapeId] ?: pirateFrigateMesh
                            val mScale = e.radius * 0.65f
                            drawPbrMesh(
                                mesh = mMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = mScale, scaleY = mScale, scaleZ = mScale,
                                rotY = e.headingYaw,
                                sunX = sx, sunY = sy, sunZ = sz,
                                nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                tintR = 0.34f, tintG = 0.36f, tintB = 0.40f,
                                accentR = 0.95f, accentG = 0.72f, accentB = 0.22f,
                                matType = 0,
                                timeSec = timeSec
                            )
                            GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                            GLES30.glDepthMask(false)
                            drawFxMesh(
                                mesh = mMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = mScale * 1.028f, scaleY = mScale * 1.028f, scaleZ = mScale * 1.028f,
                                rotY = e.headingYaw,
                                r = 0.30f, g = 0.76f, b = 1.00f, alpha = 0.11f,
                                mode = 7, timeSec = timeSec,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                            )
                            GLES30.glDepthMask(true)
                        }
                    }
                    EntityType.NPC_ALLY -> {
                        val aMesh = shipMeshes[e.shipShapeId] ?: shipMeshes[5] ?: pirateCruiserMesh
                        val aScale = e.radius * 0.68f
                        drawPbrMesh(
                            mesh = aMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = aScale, scaleY = aScale, scaleZ = aScale,
                            rotY = e.headingYaw,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            tintR = if (e.isWingman) 0.38f else 0.22f,
                            tintG = if (e.isWingman) 0.24f else 0.34f,
                            tintB = if (e.isWingman) 0.18f else 0.40f,
                            accentR = if (e.isWingman) 1.00f else 0.20f,
                            accentG = if (e.isWingman) 0.68f else 0.96f,
                            accentB = if (e.isWingman) 0.20f else 0.62f,
                            matType = 0,
                            timeSec = timeSec
                        )
                        GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                        GLES30.glDepthMask(false)
                        drawFxMesh(
                            mesh = aMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = aScale * 1.028f, scaleY = aScale * 1.028f, scaleZ = aScale * 1.028f,
                            rotY = e.headingYaw,
                            r = 0.30f, g = 0.76f, b = 1.00f, alpha = 0.11f,
                            mode = 7, timeSec = timeSec,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                        )
                        GLES30.glDepthMask(true)
                        if (e.isWingman && state.activeShip.droneBandwidth > 0 && e.aiState != 4) {
                            val wmDrones = state.activeShip.droneBandwidth
                            val baseR = max(2.8f, e.radius * 1.45f)
                            for (di in 0 until wmDrones) {
                                val a = timeSec * 1.15f + di * ((PI * 2.0).toFloat() / wmDrones) + 0.7f
                                val r = baseR + (di % 2) * 0.75f
                                val ddx = e.x + cos(a) * r
                                val ddy = e.y + sin(a * 1.6f) * 0.8f
                                val ddz = e.z + sin(a) * r
                                wingmanDronePositions.add(floatArrayOf(ddx, ddy, ddz))
                                drawPbrMesh(
                                    mesh = droneMesh,
                                    x = ddx, y = ddy, z = ddz,
                                    scaleX = 0.44f, scaleY = 0.44f, scaleZ = 0.44f,
                                    rotY = -a,
                                    sunX = sx, sunY = sy, sunZ = sz,
                                    nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                    tintR = 0.58f, tintG = 0.56f, tintB = 0.54f,
                                    accentR = 1.00f, accentG = 0.72f, accentB = 0.24f,
                                    matType = 0,
                                    timeSec = timeSec
                                )
                            }
                        }
                    }
                    EntityType.NPC_TRAFFIC -> {
                        if (e.aiState != 3 && !(e.isTitanFreighter && e.riftPhase >= 3.4f)) {
                            val tMesh = shipMeshes[e.shipShapeId] ?: shipMeshes[0]!!
                            val tScale = e.radius * 0.65f
                            val isFreighter = e.shipShapeId == 7
                            drawPbrMesh(
                                mesh = tMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = tScale, scaleY = tScale, scaleZ = tScale,
                                rotY = e.headingYaw,
                                sunX = sx, sunY = sy, sunZ = sz,
                                nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                tintR = if (e.isTitanFreighter) 0.34f else if (isFreighter) 0.30f else 0.36f,
                                tintG = if (e.isTitanFreighter) 0.36f else if (isFreighter) 0.34f else 0.38f,
                                tintB = if (e.isTitanFreighter) 0.42f else if (isFreighter) 0.40f else 0.44f,
                                accentR = if (e.isTitanFreighter) 0.42f else if (isFreighter) 0.24f else 0.95f,
                                accentG = if (e.isTitanFreighter) 0.88f else if (isFreighter) 0.82f else 0.68f,
                                accentB = if (e.isTitanFreighter || isFreighter) 1.0f else 0.24f,
                                matType = 0,
                                timeSec = timeSec
                            )
                            GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                            GLES30.glDepthMask(false)
                            drawFxMesh(
                                mesh = tMesh,
                                x = e.x, y = e.y, z = e.z,
                                scaleX = tScale * 1.028f, scaleY = tScale * 1.028f, scaleZ = tScale * 1.028f,
                                rotY = e.headingYaw,
                                r = 0.30f, g = 0.76f, b = 1.00f, alpha = 0.11f,
                                mode = 7, timeSec = timeSec,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                            )
                            GLES30.glDepthMask(true)
                        }
                    }
                    EntityType.LANDMARK -> {
                        when {
                            e.id.startsWith("anom_relic_") -> {
                                drawPbrMesh(
                                    mesh = anomRelicMesh,
                                    x = e.x, y = e.y, z = e.z,
                                    scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                                    rotY = timeSec * 0.025f,
                                    sunX = sx, sunY = sy, sunZ = sz,
                                    nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                    tintR = 0.38f, tintG = 0.36f, tintB = 0.46f,
                                    accentR = 0.76f, accentG = 0.48f, accentB = 1.0f,
                                    matType = 3,
                                    timeSec = timeSec
                                )
                            }
                            e.id.startsWith("anom_combat_") -> {
                                drawPbrMesh(
                                    mesh = anomCombatMesh,
                                    x = e.x, y = e.y, z = e.z,
                                    scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                                    rotY = timeSec * 0.02f,
                                    sunX = sx, sunY = sy, sunZ = sz,
                                    nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                    tintR = 0.36f, tintG = 0.34f, tintB = 0.36f,
                                    accentR = 0.96f, accentG = 0.50f, accentB = 0.14f,
                                    matType = 3,
                                    timeSec = timeSec
                                )
                            }
                            e.id.startsWith("anom_rock_") -> {
                                drawPbrMesh(
                                    mesh = anomRockMesh,
                                    x = e.x, y = e.y, z = e.z,
                                    scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                                    rotY = timeSec * 0.015f,
                                    sunX = sx, sunY = sy, sunZ = sz,
                                    nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                    tintR = 0.38f, tintG = 0.36f, tintB = 0.34f,
                                    accentR = 0.55f, accentG = 0.62f, accentB = 0.70f,
                                    matType = 1,
                                    timeSec = timeSec
                                )
                                // Distant colossal unapproachable floating rocks in Ore & Ice Anomalies
                                val isIce = e.id.contains("ice_")
                                val rColR = if (isIce) 0.45f else 0.36f
                                val rColG = if (isIce) 0.64f else 0.34f
                                val rColB = if (isIce) 0.78f else 0.32f
                                val rAccR = if (isIce) 0.48f else 0.65f
                                val rAccG = if (isIce) 0.85f else 0.52f
                                val rAccB = if (isIce) 1.0f else 0.38f
                                for (i in 0 until 5) {
                                    val ang = i * 1.28f + 0.45f + sys.sunAngleRad * 0.3f
                                    val dist = 135f + (i % 3) * 38f
                                    val elev = (if (i % 2 == 0) 1f else -1f) * (16f + i * 6f)
                                    val sc = 18f + (i % 3) * 7.5f
                                    drawPbrMesh(
                                        mesh = anomRockMesh,
                                        x = cos(ang) * dist, y = elev, z = sin(ang) * dist,
                                        scaleX = sc, scaleY = sc, scaleZ = sc,
                                        rotY = timeSec * (0.012f + i * 0.003f) + i * 1.3f,
                                        sunX = sx, sunY = sy, sunZ = sz,
                                        nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                        tintR = rColR, tintG = rColG, tintB = rColB,
                                        accentR = rAccR, accentG = rAccG, accentB = rAccB,
                                        matType = 1,
                                        timeSec = timeSec
                                    )
                                }
                            }
                            else -> {
                                drawPbrMesh(
                                    mesh = sovHubMesh,
                                    x = e.x, y = e.y, z = e.z,
                                    scaleX = 2.2f, scaleY = 2.6f, scaleZ = 2.2f,
                                    rotY = timeSec * 0.22f,
                                    sunX = sx, sunY = sy, sunZ = sz,
                                    nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                                    tintR = 0.35f, tintG = 0.42f, tintB = 0.52f,
                                    accentR = 0.22f, accentG = 0.85f, accentB = 1.0f,
                                    matType = 3,
                                    timeSec = timeSec
                                )
                            }
                        }
                    }
                    EntityType.SOV_BEACON -> {
                        drawPbrMesh(
                            mesh = sovHubMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = 1.8f, scaleY = 1.8f, scaleZ = 1.8f,
                            rotY = timeSec * 0.45f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            matType = 3,
                            timeSec = timeSec
                        )
                    }
                    EntityType.WARP_BUBBLE -> {
                        drawPbrMesh(
                            mesh = sovHubMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = 1.35f, scaleY = 1.35f, scaleZ = 1.35f,
                            rotY = timeSec * 0.95f, rotX = 0.30f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            tintR = 0.60f, tintG = 0.45f, tintB = 0.65f,
                            accentR = 0.98f, accentG = 0.24f, accentB = 0.62f,
                            matType = 3,
                            timeSec = timeSec
                        )
                    }
                    EntityType.RIFT_EXIT -> {
                        drawPbrMesh(
                            mesh = stargateMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius, scaleY = e.radius, scaleZ = e.radius,
                            rotY = timeSec * 0.40f,
                            sunX = sx, sunY = sy, sunZ = sz,
                            nr = sys.nebulaR, ng = sys.nebulaG, nb = sys.nebulaB,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                            tintR = 0.60f, tintG = 0.20f, tintB = 0.90f,
                            accentR = 0.85f, accentG = 0.25f, accentB = 0.98f,
                            matType = 3,
                            timeSec = timeSec
                        )
                    }
                }

                projectedList.add(projectEntityToScreen(e, renderShipX, renderShipZ))
            }
        }
        projectedEntities = projectedList
        if (!isDockedShowcase && state.floatingTexts.isNotEmpty()) {
            val ftList = ArrayList<ProjectedFloatingText>(state.floatingTexts.size)
            for (ft in state.floatingTexts) {
                val proj = projectToScreen(ft.x, ft.y, ft.z)
                if (!proj.third) continue
                val progress = (ft.age / ft.maxAge.coerceAtLeast(0.05f)).coerceIn(0f, 1f)
                ftList.add(ProjectedFloatingText(ft.text, proj.first, proj.second, ft.r, ft.g, ft.b, progress, ft.isCrit, ft.isPlayerHit))
            }
            projectedFloatingTexts = ftList
        } else {
            projectedFloatingTexts = emptyList()
        }

        // 5. Refined Tactical Ecliptic & Safe Tether Perimeter Rings (Line pass)
        if (!isWarping && !isJumping) {
            if (state.flightMode != FlightMode.DOCKED) {
                drawCircleRing(renderShipX, renderShipY - 0.55f, renderShipZ, 5.5f, 0.95f, 0.52f, 0.14f, 0.20f, 1.3f)
                drawTacticalTicks(renderShipX, renderShipY - 0.55f, renderShipZ, 5.5f, 0.95f, 0.62f, 0.24f, 0.30f)
                drawCircleRing(renderShipX, renderShipY - 0.55f, renderShipZ, 11.5f, 0.34f, 0.72f, 0.92f, 0.14f, 1.0f)
            }
            if (state.isInCitadelTether) {
                val citadel = state.entities.firstOrNull { it.type == EntityType.STATION }
                if (citadel != null) {
                    val pulse = 0.24f + 0.12f * sin(timeSec * 2.5f)
                    drawCircleRing(citadel.x, citadel.y - 1.2f, citadel.z, 13.5f, 0.14f, 0.88f, 0.64f, pulse, 2.0f)
                    drawCircleRing(citadel.x, citadel.y - 1.2f, citadel.z, 18.5f, 0.22f, 0.80f, 0.95f, pulse * 0.55f, 1.4f)
                }
            }
        }

        // 6. Additive Volumetric FX Pass (Depth Write OFF, Additive Blending)
        GLES30.glDepthMask(false)
        GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE)

        // 6a. Distant Planet Atmosphere Rim + Shadow-Cast Planetary Ring System
        drawFxMesh(
            mesh = sphereMesh,
            x = planetX, y = planetY, z = planetZ,
            scaleX = planetR * 1.045f, scaleY = planetR * 1.045f, scaleZ = planetR * 1.045f,
            r = 0.28f + sys.nebulaR * 0.65f, g = 0.58f + sys.nebulaG * 0.45f, b = 1.00f,
            alpha = 0.42f, mode = 1, timeSec = timeSec,
            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
            sunX = sx, sunY = sy, sunZ = sz
        )
        drawFxMesh(
            mesh = flatRingMesh,
            x = planetX, y = planetY, z = planetZ,
            scaleX = planetR * 1.02f, scaleY = planetR * 1.02f, scaleZ = planetR * 1.02f,
            rotY = timeSec * 0.012f, rotX = 0.40f, rotZ = 0.20f,
            r = 0.94f, g = 0.78f, b = 0.56f,
            alpha = 0.44f, mode = 4, timeSec = timeSec,
            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
            sunX = sx, sunY = sy, sunZ = sz,
            planetX = planetX, planetY = planetY, planetZ = planetZ, planetR = planetR
        )

        // 6b. Player Ship Thruster Plumes (smooth gradient plasma cones aligned to hull nacelles)
        val mwdOn = state.modules.any { it.active && GameCatalog.moduleById[it.moduleId]?.category == ModuleCategory.MICROWARPDRIVE }
        val abOn = state.modules.any { it.active && GameCatalog.moduleById[it.moduleId]?.category == ModuleCategory.AFTERBURNER }
        val thrustLen = when {
            isWarping || isJumping -> 3.0f
            mwdOn -> 2.3f
            abOn -> 1.65f
            state.shipSpeedMs > 30f -> 1.05f
            else -> 0.50f
        } * shipScale
        val plumeFlicker = 0.90f + 0.10f * sin(timeSec * 38f)
        val pR = if (mwdOn) 0.70f else if (isWarping) 0.35f else 0.22f
        val pG = if (mwdOn) 0.48f else 0.88f
        val pB = 1.0f
        val nacelleOffsets = when (state.activeShip.hullShapeId) {
            0, 1, 3, 7 -> listOf(-0.19f, 0.19f)
            4 -> listOf(-0.26f, 0f, 0.26f)
            2, 5 -> listOf(-0.38f, -0.14f, 0.14f, 0.38f)
            else -> listOf(0f)
        }
        val nozzleZBack = when (state.activeShip.hullShapeId) {
            5 -> -1.44f
            7 -> -1.38f
            4 -> -1.22f
            2 -> -1.14f
            3 -> -1.10f
            1 -> -1.06f
            else -> -1.02f
        }
        val cosY = cos(renderShipYaw)
        val sinY = sin(renderShipYaw)
        for (nxOff in nacelleOffsets) {
            val localX = nxOff * shipScale
            val localZ = nozzleZBack * shipScale
            val wx = renderShipX + localX * cosY + localZ * sinY
            val wz = renderShipZ - localX * sinY + localZ * cosY
            drawFxMesh(
                mesh = thrusterMesh,
                x = wx, y = renderShipY, z = wz,
                scaleX = 0.36f * shipScale, scaleY = 0.36f * shipScale, scaleZ = thrustLen * plumeFlicker,
                rotY = renderShipYaw,
                r = pR, g = pG, b = pB,
                alpha = 0.88f, mode = 6, timeSec = timeSec,
                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
            )
        }

        if (!isDocked && !isWarping && !isJumping) {
            for (e in state.entities) {
                when (e.type) {
                    EntityType.STARGATE -> {
                        drawFxMesh(
                            mesh = portalDiscMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.radius * 0.86f, scaleY = e.radius * 0.86f, scaleZ = 1f,
                            r = 0.22f, g = 0.88f, b = 1.00f,
                            alpha = 0.82f, mode = 2, timeSec = timeSec,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                        )
                    }
                    EntityType.WARP_BUBBLE -> {
                        drawCircleRing(e.x, e.y, e.z, e.bubbleRadius, 0.98f, 0.28f, 0.64f, 0.58f, 2.0f)
                        drawFxMesh(
                            mesh = sphereMesh,
                            x = e.x, y = e.y, z = e.z,
                            scaleX = e.bubbleRadius, scaleY = e.bubbleRadius * 0.85f, scaleZ = e.bubbleRadius,
                            r = 0.95f, g = 0.24f, b = 0.60f,
                            alpha = 0.36f, mode = 5, timeSec = timeSec,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                        )
                    }
                    EntityType.NPC_TRAFFIC, EntityType.NPC_MINER -> {
                        if (e.aiState != 3) {
                            // Tether beam for tethered NPCs
                            if (e.type == EntityType.NPC_TRAFFIC && e.isTethered && !(e.isTitanFreighter && e.riftPhase >= 3.4f)) {
                                val cit = state.entities.firstOrNull { it.type == EntityType.STATION }
                                if (cit != null) {
                                    drawBillboardBeam(
                                        cit.x, cit.y, cit.z,
                                        e.x, e.y, e.z,
                                        0.18f, 0.95f, 0.52f,
                                        halfWidth = if (e.isTitanFreighter) 0.26f else 0.14f,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ, timeSec = timeSec
                                    )
                                }
                            }
                            // Warp streak for NPCs warping in/out
                            if (e.warpVisualProgress > 0.01f) {
                                val wp = e.warpVisualProgress
                                val fx = sin(e.headingYaw)
                                val fz = cos(e.headingYaw)
                                val streakLen = 14f + wp * 34f
                                drawBillboardBeam(
                                    e.x - fx * streakLen, e.y, e.z - fz * streakLen,
                                    e.x + fx * (e.radius * 1.4f), e.y, e.z + fz * (e.radius * 1.4f),
                                    0.45f, 0.88f, 1.0f,
                                    halfWidth = 0.16f + wp * (e.radius * 0.26f),
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ, timeSec = timeSec
                                )
                                drawFxMesh(
                                    mesh = sphereMesh,
                                    x = e.x, y = e.y, z = e.z,
                                    scaleX = e.radius * (0.6f + wp * 0.8f),
                                    scaleY = e.radius * (0.6f + wp * 0.8f),
                                    scaleZ = e.radius * (0.6f + wp * 0.8f),
                                    r = 0.68f, g = 0.94f, b = 1.0f,
                                    alpha = wp * 0.52f, mode = 2, timeSec = timeSec,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                )
                            }
                            // Titan Freighter Space-Time Fabric Rift Jump VFX
                            if (e.isTitanFreighter && e.riftPhase > 0f) {
                                val fx = sin(e.headingYaw); val fz = cos(e.headingYaw)
                                val rx = cos(e.headingYaw); val rz = -sin(e.headingYaw)
                                val riftDist = e.radius * 1.85f + 4.8f
                                val riftX = e.x + fx * riftDist
                                val riftY = e.y
                                val riftZ = e.z + fz * riftDist

                                val openRaw = (e.riftPhase / 1.05f).coerceIn(0f, 1f)
                                val openT = openRaw * openRaw * (3f - 2f * openRaw)
                                val collapseT = if (e.riftPhase < 3.4f) 1f else (1f - (e.riftPhase - 3.4f) / 0.8f).coerceIn(0f, 1f)
                                val holeR = (e.radius * 1.42f) * openT * collapseT

                                if (holeR > 0.08f) {
                                    // Deep void space-time hole core (alpha blend)
                                    GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
                                    drawFxMesh(
                                        mesh = sphereMesh,
                                        x = riftX, y = riftY, z = riftZ,
                                        scaleX = holeR * 0.94f, scaleY = holeR * 0.94f, scaleZ = holeR * 0.14f,
                                        rotY = e.headingYaw,
                                        r = 0.02f, g = 0.01f, b = 0.07f,
                                        alpha = 0.94f * collapseT, mode = 0, timeSec = timeSec,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                    )
                                    GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE)

                                    val wobble = 1.0f + 0.045f * sin(timeSec * 18f)
                                    drawFxMesh(
                                        mesh = sphereMesh,
                                        x = riftX, y = riftY, z = riftZ,
                                        scaleX = holeR * 1.05f * wobble, scaleY = holeR * 1.05f / wobble, scaleZ = holeR * 0.18f,
                                        rotY = e.headingYaw,
                                        r = 0.32f, g = 0.86f, b = 1.0f,
                                        alpha = 0.42f * collapseT, mode = 2, timeSec = timeSec,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                    )
                                    drawFxMesh(
                                        mesh = sphereMesh,
                                        x = riftX, y = riftY, z = riftZ,
                                        scaleX = holeR * 1.18f, scaleY = holeR * 1.18f, scaleZ = holeR * 0.24f,
                                        rotY = e.headingYaw,
                                        r = 0.54f, g = 0.22f, b = 0.98f,
                                        alpha = 0.34f * collapseT, mode = 2, timeSec = timeSec,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                    )

                                    // Tightly hugging swirling space-time filaments around the hole
                                    val filCount = 10
                                    for (k in 0 until filCount) {
                                        val a0 = timeSec * (2.6f + (k % 3) * 0.7f) + k * ((PI * 2.0).toFloat() / filCount)
                                        val a1 = a0 + 0.58f
                                        val r0 = holeR * (1.01f + 0.07f * sin(timeSec * 9f + k))
                                        val r1 = holeR * (1.08f + 0.08f * cos(timeSec * 11f + k * 1.7f))
                                        val p0x = riftX + rx * cos(a0) * r0
                                        val p0y = riftY + sin(a0) * r0
                                        val p0z = riftZ + rz * cos(a0) * r0
                                        val p1x = riftX + rx * cos(a1) * r1
                                        val p1y = riftY + sin(a1) * r1
                                        val p1z = riftZ + rz * cos(a1) * r1
                                        val cyan = (k % 2) == 0
                                        drawBillboardBeam(
                                            p0x, p0y, p0z, p1x, p1y, p1z,
                                            if (cyan) 0.38f else 0.62f,
                                            if (cyan) 0.92f else 0.28f,
                                            1.0f,
                                            halfWidth = 0.14f * collapseT,
                                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ, timeSec = timeSec
                                        )
                                    }
                                }

                                // Bright light growing outward from center of ship flashing as it jumps
                                if (e.riftPhase >= 2.2f && e.riftPhase < 3.65f) {
                                    val flashT = ((e.riftPhase - 2.2f) / 1.25f).coerceIn(0f, 1f)
                                    val intensity = if (flashT < 0.74f) (flashT / 0.74f) else (1f - (flashT - 0.74f) / 0.26f).coerceIn(0f, 1f)
                                    val lightR = 0.45f + flashT * flashT * (e.radius * 3.9f)
                                    if (e.riftPhase < 3.4f) {
                                        drawBillboardBeam(
                                            e.x, e.y, e.z, riftX, riftY, riftZ,
                                            0.65f, 0.94f, 1.0f,
                                            halfWidth = 0.35f + intensity * 0.9f,
                                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ, timeSec = timeSec
                                        )
                                    }
                                    drawFxMesh(
                                        mesh = sphereMesh,
                                        x = e.x, y = e.y, z = e.z,
                                        scaleX = lightR * 0.68f, scaleY = lightR * 0.68f, scaleZ = lightR * 0.68f,
                                        r = 1.0f, g = 0.98f, b = 0.92f,
                                        alpha = (intensity * 1.15f).coerceIn(0f, 1f), mode = 2, timeSec = timeSec,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                    )
                                    drawFxMesh(
                                        mesh = sphereMesh,
                                        x = e.x, y = e.y, z = e.z,
                                        scaleX = lightR, scaleY = lightR, scaleZ = lightR,
                                        r = 0.45f, g = 0.90f, b = 1.0f,
                                        alpha = intensity * 0.72f, mode = 2, timeSec = timeSec,
                                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                    )
                                }
                            }
                        }
                    }
                    else -> {}
                }
            }

            // 6c. Volumetric Camera-Billboarded Beams
            for (b in state.beams) {
                var bx1 = if (b.id.startsWith("mine_") || b.id.startsWith("claim_")) renderShipX else b.fromX
                var by1 = if (b.id.startsWith("mine_") || b.id.startsWith("claim_")) renderShipY else b.fromY
                var bz1 = if (b.id.startsWith("mine_") || b.id.startsWith("claim_")) renderShipZ else b.fromZ
                if (dronePositions.isNotEmpty() && (b.id.startsWith("drone_atk_") || b.id.startsWith("drone_mine_"))) {
                    val parts = b.id.split("_")
                    val dIdx = parts.getOrNull(2)?.toIntOrNull() ?: 0
                    val dp = dronePositions[dIdx % dronePositions.size]
                    bx1 = dp[0]; by1 = dp[1]; bz1 = dp[2]
                } else if (wingmanDronePositions.isNotEmpty() && (b.id.startsWith("wm_drone_atk_") || b.id.startsWith("wm_drone_mine_"))) {
                    val parts = b.id.split("_")
                    val dIdx = parts.getOrNull(3)?.toIntOrNull() ?: 0
                    val dp = wingmanDronePositions[dIdx % wingmanDronePositions.size]
                    bx1 = dp[0]; by1 = dp[1]; bz1 = dp[2]
                }
                val bx2 = if (b.id == "tether") renderShipX else b.toX
                val by2 = if (b.id == "tether") renderShipY else b.toY
                val bz2 = if (b.id == "tether") renderShipZ else b.toZ
                if (b.isElectric) {
                    // Crackling multi-segment electric lightning stream (Shield Siphon)
                    val dx = bx2 - bx1; val dy = by2 - by1; val dz = bz2 - bz1
                    val len = kotlin.math.sqrt(dx * dx + dy * dy + dz * dz).coerceAtLeast(0.01f)
                    val segs = 10
                    for (strand in 0..1) {
                        var px = bx1; var py = by1; var pz = bz1
                        for (si in 1..segs) {
                            val t = si.toFloat() / segs
                            var nx = bx1 + dx * t
                            var ny = by1 + dy * t
                            var nz = bz1 + dz * t
                            if (si < segs) {
                                val amp = kotlin.math.sin(t * kotlin.math.PI.toFloat()) * minOf(1.6f, len * 0.08f)
                                val ph = timeSec * 32f + si * 3.7f + strand * 5.1f
                                nx += kotlin.math.sin(ph) * amp
                                ny += kotlin.math.cos(ph * 1.3f) * amp
                                nz += kotlin.math.sin(ph * 0.9f) * amp * 0.6f
                            }
                            drawBillboardBeam(
                                px, py, pz, nx, ny, nz,
                                if (strand == 0) b.r else 0.75f,
                                if (strand == 0) b.g else 0.96f,
                                if (strand == 0) b.b else 1.0f,
                                halfWidth = if (strand == 0) 0.16f else 0.09f,
                                timeSec = timeSec,
                                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                            )
                            px = nx; py = ny; pz = nz
                        }
                    }
                } else if (b.isSwirl) {
                    val mainHalfW = if (b.isMining) 0.16f else (b.width * 0.08f).coerceIn(0.08f, 0.42f)
                    // Main yellow-orange energy stream
                    drawBillboardBeam(
                        bx1, by1, bz1,
                        bx2, by2, bz2,
                        b.r, b.g, b.b,
                        halfWidth = mainHalfW,
                        timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                    // Smaller swirling pink helical streams wrapping around the main stream
                    val dx = bx2 - bx1; val dy = by2 - by1; val dz = bz2 - bz1
                    val len = kotlin.math.sqrt(dx * dx + dy * dy + dz * dz)
                    if (len > 0.05f) {
                        val fx = dx / len; val fy = dy / len; val fz = dz / len
                        val upX = if (kotlin.math.abs(fy) < 0.9f) 0f else 1f
                        val upY = if (kotlin.math.abs(fy) < 0.9f) 1f else 0f
                        val upZ = 0f
                        // right = normalize(cross(fwd, up))
                        var rx = fy * upZ - fz * upY
                        var ry = fz * upX - fx * upZ
                        var rz = fx * upY - fy * upX
                        val rLen = kotlin.math.sqrt(rx * rx + ry * ry + rz * rz).coerceAtLeast(0.001f)
                        rx /= rLen; ry /= rLen; rz /= rLen
                        // ortho = cross(right, fwd)
                        val ox = ry * fz - rz * fy
                        val oy = rz * fx - rx * fz
                        val oz = rx * fy - ry * fx

                        val maxAmp = (len * 0.035f).coerceIn(0.22f, 0.75f)
                        val swirlHalfW = mainHalfW * 0.45f
                        val segs = 18
                        for (strand in 0..1) {
                            val sr = 1.0f
                            val sg = if (strand == 0) 0.28f else 0.45f
                            val sb = if (strand == 0) 0.72f else 0.84f
                            var px = bx1; var py = by1; var pz = bz1
                            for (si in 1..segs) {
                                val t = si.toFloat() / segs
                                var nx = bx1 + dx * t
                                var ny = by1 + dy * t
                                var nz = bz1 + dz * t
                                if (si < segs) {
                                    val amp = kotlin.math.sin(t * kotlin.math.PI.toFloat()) * maxAmp
                                    val angle = t * kotlin.math.PI.toFloat() * 6.0f - timeSec * 8.5f + strand * kotlin.math.PI.toFloat()
                                    val ca = kotlin.math.cos(angle) * amp
                                    val sa = kotlin.math.sin(angle) * amp
                                    nx += rx * ca + ox * sa
                                    ny += ry * ca + oy * sa
                                    nz += rz * ca + oz * sa
                                }
                                drawBillboardBeam(
                                    px, py, pz, nx, ny, nz,
                                    sr, sg, sb,
                                    halfWidth = swirlHalfW,
                                    timeSec = timeSec,
                                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                                )
                                px = nx; py = ny; pz = nz
                            }
                        }
                    }
                } else {
                    drawBillboardBeam(
                        bx1, by1, bz1,
                        bx2, by2, bz2,
                        b.r, b.g, b.b,
                        halfWidth = if (b.isMining) 0.15f else (b.width * 0.08f).coerceIn(0.06f, 0.42f),
                        timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                }
            }

            // 6c1. ECM Stunned Enemy Electric Arcs + Final Boss Arena Web/Tackle Beam
            for (e in state.entities) {
                if (e.type == EntityType.PIRATE_RAT && e.ecmJammedTimer > 0f && !e.isFinalBossStructure) {
                    val r = e.radius * 1.15f
                    for (a in 0..2) {
                        val ang1 = timeSec * 9f + a * 2.1f + e.seed
                        val ang2 = ang1 + 1.4f
                        val p1x = e.x + kotlin.math.cos(ang1) * r
                        val p1y = e.y + kotlin.math.sin(ang1 * 1.7f) * r * 0.6f
                        val p1z = e.z + kotlin.math.sin(ang1) * r
                        val p2x = e.x + kotlin.math.cos(ang2) * r
                        val p2y = e.y + kotlin.math.sin(ang2 * 1.3f) * r * 0.6f
                        val p2z = e.z + kotlin.math.sin(ang2) * r
                        val mx = (p1x + p2x) * 0.5f + kotlin.math.sin(timeSec * 40f + a) * 0.45f
                        val my = (p1y + p2y) * 0.5f + kotlin.math.cos(timeSec * 35f + a) * 0.45f
                        val mz = (p1z + p2z) * 0.5f
                        drawBillboardBeam(p1x, p1y, p1z, mx, my, mz, 0.35f, 0.90f, 1.0f, 0.08f, timeSec, eyeX, eyeY, eyeZ)
                        drawBillboardBeam(mx, my, mz, p2x, p2y, p2z, 0.35f, 0.90f, 1.0f, 0.08f, timeSec, eyeX, eyeY, eyeZ)
                    }
                }
            }
            if (state.finalBossArenaActive) {
                drawBillboardBeam(
                    state.finalBossCenterX, state.finalBossCenterY, state.finalBossCenterZ,
                    renderShipX, renderShipY, renderShipZ,
                    1.0f, 0.22f, 0.18f, 0.16f, timeSec, eyeX, eyeY, eyeZ
                )
            }

            // 6c2. Guided Missile Salvos with Curving Exhaust Trails
            for (ms in state.missiles) {
                val tHead = (ms.age / ms.flightDuration.coerceAtLeast(0.05f)).coerceIn(0f, 1f)
                val tTail = (tHead - 0.36f).coerceAtLeast(0f)
                val segs = 5
                var u0 = 1f - tTail
                var px = u0 * u0 * ms.startX + 2f * u0 * tTail * ms.ctrlX + tTail * tTail * ms.endX
                var py = u0 * u0 * ms.startY + 2f * u0 * tTail * ms.ctrlY + tTail * tTail * ms.endY
                var pz = u0 * u0 * ms.startZ + 2f * u0 * tTail * ms.ctrlZ + tTail * tTail * ms.endZ
                for (k in 1..segs) {
                    val frac = k / segs.toFloat()
                    val tk = tTail + (tHead - tTail) * frac
                    val uk = 1f - tk
                    val cx = uk * uk * ms.startX + 2f * uk * tk * ms.ctrlX + tk * tk * ms.endX
                    val cy = uk * uk * ms.startY + 2f * uk * tk * ms.ctrlY + tk * tk * ms.endY
                    val cz = uk * uk * ms.startZ + 2f * uk * tk * ms.ctrlZ + tk * tk * ms.endZ
                    val hw = 0.04f + frac * 0.09f
                    drawBillboardBeam(
                        px, py, pz, cx, cy, cz,
                        ms.r * (0.45f + 0.55f * frac),
                        ms.g * (0.45f + 0.55f * frac),
                        ms.b * (0.45f + 0.55f * frac),
                        halfWidth = hw,
                        timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                    px = cx; py = cy; pz = cz
                }
                drawFxMesh(
                    mesh = sphereMesh,
                    x = px, y = py, z = pz,
                    scaleX = 0.22f, scaleY = 0.22f, scaleZ = 0.22f,
                    r = 1.0f, g = 0.92f, b = 0.72f,
                    alpha = 0.95f, mode = 0, timeSec = timeSec,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                )
            }

            // 6d. 3D Explosions (Fireball + Shockwave Ring)
            for (ex in state.explosions) {
                val p = (ex.age / ex.maxAge).coerceIn(0f, 1f)
                val fade = (1f - p) * (1f - p)
                val coreR = ex.radius * (0.35f + p * 1.45f)
                drawFxMesh(
                    mesh = sphereMesh,
                    x = ex.x, y = ex.y, z = ex.z,
                    scaleX = coreR, scaleY = coreR, scaleZ = coreR,
                    r = ex.r, g = ex.g, b = ex.b,
                    alpha = fade * 0.90f, mode = 0, timeSec = timeSec,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                )
                drawFxMesh(
                    mesh = flatRingMesh,
                    x = ex.x, y = ex.y, z = ex.z,
                    scaleX = coreR * 1.15f, scaleY = coreR * 1.15f, scaleZ = coreR * 1.15f,
                    rotX = 0.45f, rotZ = 0.2f,
                    r = 1.0f, g = 0.78f, b = 0.38f,
                    alpha = fade * 0.78f, mode = 0, timeSec = timeSec,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                )
            }

            // 6d1. Double-Tap Move-To-Point Effect (immediate burst ping + active destination marker)
            if (state.movePingAge >= 0f || state.flightMode == FlightMode.MOVE_TO_POINT) {
                val wx = state.moveTargetX
                val wy = renderShipY
                val wz = state.moveTargetZ
                if (state.movePingAge >= 0f) {
                    val t = (state.movePingAge / 1.25f).coerceIn(0f, 1f)
                    val a = (1f - t) * (1f - t)
                    val rOuter = 0.6f + t * 5.8f
                    drawFxMesh(
                        mesh = flatRingMesh,
                        x = wx, y = wy, z = wz,
                        scaleX = rOuter, scaleY = rOuter, scaleZ = rOuter,
                        r = 0.24f, g = 0.86f, b = 1.0f,
                        alpha = a * 0.95f, mode = 0, timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                    val rInner = 0.3f + t * 3.4f
                    drawFxMesh(
                        mesh = flatRingMesh,
                        x = wx, y = wy, z = wz,
                        scaleX = rInner, scaleY = rInner, scaleZ = rInner,
                        r = 0.98f, g = 0.62f, b = 0.18f,
                        alpha = a * 0.85f, mode = 0, timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                    if (t < 0.45f) {
                        val coreA = 1f - t / 0.45f
                        val coreS = 0.45f + t * 1.1f
                        drawFxMesh(
                            mesh = sphereMesh,
                            x = wx, y = wy, z = wz,
                            scaleX = coreS, scaleY = coreS, scaleZ = coreS,
                            r = 0.45f, g = 0.94f, b = 1.0f,
                            alpha = coreA * 0.90f, mode = 0, timeSec = timeSec,
                            eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                        )
                    }
                }
                if (state.flightMode == FlightMode.MOVE_TO_POINT) {
                    val pulse = 0.85f + 0.15f * sin(timeSec * 6f)
                    val rDest = 1.35f * pulse
                    drawFxMesh(
                        mesh = flatRingMesh,
                        x = wx, y = wy, z = wz,
                        scaleX = rDest, scaleY = rDest, scaleZ = rDest,
                        r = 0.24f, g = 0.86f, b = 1.0f,
                        alpha = 0.72f, mode = 0, timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                    val pipS = 0.28f * pulse
                    drawFxMesh(
                        mesh = sphereMesh,
                        x = wx, y = wy, z = wz,
                        scaleX = pipS, scaleY = pipS, scaleZ = pipS,
                        r = 0.98f, g = 0.65f, b = 0.20f,
                        alpha = 0.90f, mode = 0, timeSec = timeSec,
                        eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                    )
                }
            }

            // 6d2. GPU Explosion & Impact Ember Bursts
            updateAndDrawSparks(state, frameDt)

            // 6e. Expanding System Scanner Wave Dome
            if (state.scanWaveProgress >= 0f) {
                val r = 2f + state.scanWaveProgress * 34f
                drawFxMesh(
                    mesh = sphereMesh,
                    x = renderShipX, y = renderShipY, z = renderShipZ,
                    scaleX = r, scaleY = r * 0.35f, scaleZ = r,
                    r = 0.22f, g = 0.88f, b = 1.0f,
                    alpha = (1f - state.scanWaveProgress) * 0.50f,
                    mode = 3, timeSec = timeSec,
                    eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ
                )
            }
        }

        // 6f. Ambient & Velocity-Stretched 3D Space Dust
        drawSpaceDust(
            focusX, focusY, focusZ,
            velX = (renderShipX - prevRenderShipX) / frameDt,
            velY = (renderShipY - prevRenderShipY) / frameDt,
            velZ = (renderShipZ - prevRenderShipZ) / frameDt,
            isWarping = isWarping || isJumping,
            fx = fx, fy = fy, fz = fz
        )

        // 7. AAA Post-Processing Pipeline (Bloom, CA, Vignette, Grain, Grading, SSAO, Motion Blur, Lens Flare, DoF, God Rays)
        if (usePost) {
            runPostProcess(
                state = state,
                timeSec = timeSec,
                warpFactor = max(warpAmt, jumpAmt),
                eyeX = eyeX, eyeY = eyeY, eyeZ = eyeZ,
                sunX = sx, sunY = sy, sunZ = sz
            )
        }

        // Restore default blending & depth state
        GLES30.glEnable(GLES30.GL_DEPTH_TEST)
        GLES30.glEnable(GLES30.GL_BLEND)
        GLES30.glBlendFunc(GLES30.GL_SRC_ALPHA, GLES30.GL_ONE_MINUS_SRC_ALPHA)
        GLES30.glDepthMask(true)
    }

    private fun runPostProcess(
        state: GameState,
        timeSec: Float,
        warpFactor: Float,
        eyeX: Float, eyeY: Float, eyeZ: Float,
        sunX: Float, sunY: Float, sunZ: Float
    ) {
        GLES30.glDisable(GLES30.GL_DEPTH_TEST)
        GLES30.glDisable(GLES30.GL_BLEND)

        val cfg = state.settings
        val ppQuality = cfg.postProcessQuality.coerceIn(0, 4)
        val needBloomTex = ppQuality > 0 && (cfg.bloomEnabled || cfg.godRaysEnabled || cfg.lensFlareEnabled)

        if (needBloomTex) {
            // Pass 1: Extract bright HDR emissives into quarter-res bloomFboA
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, bloomFboA)
            GLES30.glViewport(0, 0, bloomW, bloomH)
            GLES30.glUseProgram(bloomExtractProgram)
            GLES30.glActiveTexture(GLES30.GL_TEXTURE0)
            GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, sceneTex)
            GLES30.glUniform1i(GLES30.glGetUniformLocation(bloomExtractProgram, "uTex"), 0)
            drawFullscreenQuad(bloomExtractProgram)

            // Pass 2: Separable Gaussian Blur (scaled by quality & battery saver)
            GLES30.glUseProgram(blurProgram)
            GLES30.glUniform1i(GLES30.glGetUniformLocation(blurProgram, "uTex"), 0)
            val dirLoc = GLES30.glGetUniformLocation(blurProgram, "uDir")
            val tx = 1f / bloomW.toFloat()
            val ty = 1f / bloomH.toFloat()

            val passCount = when {
                cfg.batterySaver -> 1
                ppQuality <= 1 -> 1
                ppQuality == 2 -> 2
                ppQuality == 3 -> 3
                else -> 4
            }
            for (pass in 0 until passCount) {
                val stepScale = 1.0f + pass * 0.55f
                GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, bloomFboB)
                GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, bloomTexA)
                GLES30.glUniform2f(dirLoc, tx * stepScale, 0f)
                drawFullscreenQuad(blurProgram)

                GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, bloomFboA)
                GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, bloomTexB)
                GLES30.glUniform2f(dirLoc, 0f, ty * stepScale)
                drawFullscreenQuad(blurProgram)
            }
        }

        // Project sun into screen space for God Rays & Lens Flare
        val sunWorldX = eyeX + sunX * 300f
        val sunWorldY = eyeY + sunY * 300f
        val sunWorldZ = eyeZ + sunZ * 300f
        val clipX = vpMatrix[0] * sunWorldX + vpMatrix[4] * sunWorldY + vpMatrix[8] * sunWorldZ + vpMatrix[12]
        val clipY = vpMatrix[1] * sunWorldX + vpMatrix[5] * sunWorldY + vpMatrix[9] * sunWorldZ + vpMatrix[13]
        val clipW = vpMatrix[3] * sunWorldX + vpMatrix[7] * sunWorldY + vpMatrix[11] * sunWorldZ + vpMatrix[15]
        var sunScreenX = 0.5f
        var sunScreenY = 0.5f
        var sunVisible = 0f
        if (clipW > 0.01f) {
            sunScreenX = (clipX / clipW) * 0.5f + 0.5f
            sunScreenY = (clipY / clipW) * 0.5f + 0.5f
            val edgeDist = max(abs(sunScreenX - 0.5f), abs(sunScreenY - 0.5f))
            sunVisible = (1.35f - edgeDist * 1.15f).coerceIn(0f, 1f)
        }

        // Pass 4: AAA Post-Processing & ACES Filmic Composite to Screen (FBO 0)
        GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, 0)
        GLES30.glViewport(0, 0, width, height)
        GLES30.glUseProgram(compositeProgram)
        GLES30.glActiveTexture(GLES30.GL_TEXTURE0)
        GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, sceneTex)
        GLES30.glUniform1i(GLES30.glGetUniformLocation(compositeProgram, "uScene"), 0)
        GLES30.glActiveTexture(GLES30.GL_TEXTURE1)
        GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, bloomTexA)
        GLES30.glUniform1i(GLES30.glGetUniformLocation(compositeProgram, "uBloom"), 1)
        GLES30.glActiveTexture(GLES30.GL_TEXTURE2)
        GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, sceneDepthTex)
        GLES30.glUniform1i(GLES30.glGetUniformLocation(compositeProgram, "uDepth"), 2)

        GLES30.glUniform1i(GLES30.glGetUniformLocation(compositeProgram, "uQuality"), ppQuality)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uTime"), timeSec)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uWarpFactor"), warpFactor)
        GLES30.glUniform2f(GLES30.glGetUniformLocation(compositeProgram, "uTexelSize"), 1f / sceneW.toFloat(), 1f / sceneH.toFloat())
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uNear"), 0.35f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uFar"), 380f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uFocusDist"), cameraDist)

        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uBloomIntensity"), if (ppQuality > 0 && cfg.bloomEnabled) cfg.bloomIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uChromaticIntensity"), if (ppQuality > 0 && cfg.chromaticAberrationEnabled) cfg.chromaticAberrationIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uVignetteIntensity"), if (ppQuality > 0 && cfg.vignetteEnabled) cfg.vignetteIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uFilmGrainIntensity"), if (ppQuality > 0 && cfg.filmGrainEnabled) cfg.filmGrainIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uColorGradingIntensity"), if (ppQuality > 0 && cfg.colorGradingEnabled) cfg.colorGradingIntensity else 0f)
        GLES30.glUniform1i(GLES30.glGetUniformLocation(compositeProgram, "uColorGradingPreset"), cfg.colorGradingPreset.coerceIn(0, 4))
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uSsaoIntensity"), if (ppQuality > 0 && cfg.ssaoEnabled) cfg.ssaoIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uLensFlareIntensity"), if (ppQuality > 0 && cfg.lensFlareEnabled) cfg.lensFlareIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uDofIntensity"), if (ppQuality > 0 && cfg.depthOfFieldEnabled) cfg.depthOfFieldIntensity else 0f)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uGodRaysIntensity"), if (ppQuality > 0 && cfg.godRaysEnabled) cfg.godRaysIntensity else 0f)
        GLES30.glUniform2f(GLES30.glGetUniformLocation(compositeProgram, "uSunScreenPos"), sunScreenX, sunScreenY)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(compositeProgram, "uSunVisible"), sunVisible)

        drawFullscreenQuad(compositeProgram)
        GLES30.glActiveTexture(GLES30.GL_TEXTURE0)
    }

    private fun drawFullscreenQuad(program: Int) {
        val posLoc = GLES30.glGetAttribLocation(program, "aPos")
        GLES30.glEnableVertexAttribArray(posLoc)
        quadBuffer.position(0)
        GLES30.glVertexAttribPointer(posLoc, 2, GLES30.GL_FLOAT, false, 0, quadBuffer)
        GLES30.glDrawArrays(GLES30.GL_TRIANGLE_STRIP, 0, 4)
        GLES30.glDisableVertexAttribArray(posLoc)
    }

    private fun lerpAngle(a: Float, b: Float, t: Float): Float {
        var diff = (b - a) % (2f * PI.toFloat())
        if (diff > PI.toFloat()) diff -= 2f * PI.toFloat()
        if (diff < -PI.toFloat()) diff += 2f * PI.toFloat()
        return a + diff * t.coerceIn(0f, 1f)
    }

    fun screenToWorldOnShipPlane(screenX: Float, screenY: Float, shipX: Float, shipY: Float, shipZ: Float): Pair<Float, Float>? {
        if (width <= 0 || height <= 0) return null
        val vp = lastVpMatrix
        val invVp = FloatArray(16)
        if (!Matrix.invertM(invVp, 0, vp, 0)) return null

        val ndcX = (2f * screenX / width) - 1f
        val ndcY = 1f - (2f * screenY / height)

        val nearClip = FloatArray(4)
        val farClip = FloatArray(4)
        Matrix.multiplyMV(nearClip, 0, invVp, 0, floatArrayOf(ndcX, ndcY, -1f, 1f), 0)
        Matrix.multiplyMV(farClip, 0, invVp, 0, floatArrayOf(ndcX, ndcY, 1f, 1f), 0)
        if (abs(nearClip[3]) < 1e-6f || abs(farClip[3]) < 1e-6f) return null

        val nx = nearClip[0] / nearClip[3]
        val ny = nearClip[1] / nearClip[3]
        val nz = nearClip[2] / nearClip[3]
        val fx = farClip[0] / farClip[3]
        val fy = farClip[1] / farClip[3]
        val fz = farClip[2] / farClip[3]

        val dx = fx - nx
        val dy = fy - ny
        val dz = fz - nz
        val len = sqrt(dx * dx + dy * dy + dz * dz)
        if (len < 1e-6f) return null
        val rx = dx / len
        val ry = dy / len
        val rz = dz / len

        if (abs(ry) > 1e-4f) {
            val t = (shipY - ny) / ry
            if (t > 0.5f && t < 400f) {
                return Pair(nx + rx * t, nz + rz * t)
            }
        }

        val flatLen = hypot(rx, rz)
        if (flatLen < 1e-6f) return null
        return Pair(shipX + (rx / flatLen) * 60f, shipZ + (rz / flatLen) * 60f)
    }

    private fun projectEntityToScreen(e: SpaceEntity, renderShipX: Float, renderShipZ: Float): ProjectedEntity {
        val vec = floatArrayOf(e.x, e.y, e.z, 1f)
        val out = FloatArray(4)
        Matrix.multiplyMV(out, 0, vpMatrix, 0, vec, 0)
        val w = out[3]
        val distWorld = hypot(e.x - renderShipX, e.z - renderShipZ)
        if (w <= 0.1f) return ProjectedEntity(e.id, -1000f, -1000f, false, distWorld, 0f)
        val ndcX = out[0] / w
        val ndcY = out[1] / w
        val sx = (ndcX * 0.5f + 0.5f) * width
        val sy = (1f - (ndcY * 0.5f + 0.5f)) * height
        val onScreen = ndcX in -1.15f..1.15f && ndcY in -1.15f..1.15f
        val worldRadius = max(1.0f, e.radius)
        val screenRadius = (worldRadius * projMatrix[5] * (height * 0.5f)) / w
        return ProjectedEntity(e.id, sx, sy, onScreen, distWorld, screenRadius)
    }

    private fun projectToScreen(wx: Float, wy: Float, wz: Float): Triple<Float, Float, Boolean> {
        val vec = floatArrayOf(wx, wy, wz, 1f)
        val out = FloatArray(4)
        Matrix.multiplyMV(out, 0, vpMatrix, 0, vec, 0)
        val w = out[3]
        if (w <= 0.1f) return Triple(-1000f, -1000f, false)
        val ndcX = out[0] / w
        val ndcY = out[1] / w
        val sx = (ndcX * 0.5f + 0.5f) * width
        val sy = (1f - (ndcY * 0.5f + 0.5f)) * height
        val onScreen = ndcX in -1.15f..1.15f && ndcY in -1.15f..1.15f
        return Triple(sx, sy, onScreen)
    }

    private fun drawSkybox(
        timeSec: Float, nr: Float, ng: Float, nb: Float,
        warpAmt: Float, jumpAmt: Float,
        fx: Float, fy: Float, fz: Float,
        rx: Float, ry: Float, rz: Float,
        ux: Float, uy: Float, uz: Float,
        sx: Float, sy: Float, sz: Float
    ) {
        GLES30.glDisable(GLES30.GL_DEPTH_TEST)
        GLES30.glUseProgram(bgProgram)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(bgProgram, "uTime"), timeSec)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(bgProgram, "uAspect"), width.toFloat() / height.toFloat())
        GLES30.glUniform1f(GLES30.glGetUniformLocation(bgProgram, "uTanHalfFov"), tan(Math.toRadians(currentFov * 0.5)).toFloat())
        GLES30.glUniform3f(GLES30.glGetUniformLocation(bgProgram, "uNebula"), nr, ng, nb)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(bgProgram, "uWarp"), warpAmt)
        GLES30.glUniform1f(GLES30.glGetUniformLocation(bgProgram, "uJump"), jumpAmt)
        GLES30.glUniform3f(GLES30.glGetUniformLocation(bgProgram, "uCamFwd"), fx, fy, fz)
        GLES30.glUniform3f(GLES30.glGetUniformLocation(bgProgram, "uCamRight"), rx, ry, rz)
        GLES30.glUniform3f(GLES30.glGetUniformLocation(bgProgram, "uCamUp"), ux, uy, uz)
        GLES30.glUniform3f(GLES30.glGetUniformLocation(bgProgram, "uSunDir"), sx, sy, sz)
        drawFullscreenQuad(bgProgram)
    }

    private fun initShadowMapFbo() {
        shadowMapReady = false
        val fboIds = IntArray(1)
        val texIds = IntArray(1)
        val depthFormats = listOf(
            GLES30.GL_DEPTH_COMPONENT24 to GLES30.GL_UNSIGNED_INT,
            GLES30.GL_DEPTH_COMPONENT16 to GLES30.GL_UNSIGNED_SHORT
        )
        for ((internalFmt, type) in depthFormats) {
            GLES30.glGenFramebuffers(1, fboIds, 0)
            GLES30.glGenTextures(1, texIds, 0)
            val fbo = fboIds[0]; val tex = texIds[0]
            GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, tex)
            GLES30.glTexImage2D(GLES30.GL_TEXTURE_2D, 0, internalFmt, shadowMapSize, shadowMapSize, 0, GLES30.GL_DEPTH_COMPONENT, type, null)
            GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_MIN_FILTER, GLES30.GL_NEAREST)
            GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_MAG_FILTER, GLES30.GL_NEAREST)
            GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_WRAP_S, GLES30.GL_CLAMP_TO_EDGE)
            GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, GLES30.GL_TEXTURE_WRAP_T, GLES30.GL_CLAMP_TO_EDGE)
            GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, fbo)
            GLES30.glFramebufferTexture2D(GLES30.GL_FRAMEBUFFER, GLES30.GL_DEPTH_ATTACHMENT, GLES30.GL_TEXTURE_2D, tex, 0)
            val status = GLES30.glCheckFramebufferStatus(GLES30.GL_FRAMEBUFFER)
            if (status == GLES30.GL_FRAMEBUFFER_COMPLETE) {
                shadowFbo = fbo; shadowDepthTex = tex; shadowMapReady = true
                break
            } else {
                GLES30.glDeleteFramebuffers(1, intArrayOf(fbo), 0)
                GLES30.glDeleteTextures(1, intArrayOf(tex), 0)
            }
        }
        GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, 0)
    }

    private fun renderShadowPass(state: GameState, sx: Float, sy: Float, sz: Float, inDockyard: Boolean, inHyperspace: Boolean) {
        if (!shadowMapReady || inDockyard || inHyperspace || shadowProgram == 0) {
            shadowMapActive = false
            return
        }
        shadowMapActive = true

        val lpx = renderShipX + sx * 96f
        val lpy = renderShipY + sy * 96f
        val lpz = renderShipZ + sz * 96f
        val upY = if (abs(sy) > 0.92f) 0f else 1f
        val upZ = if (abs(sy) > 0.92f) 1f else 0f
        Matrix.setLookAtM(lightViewMatrix, 0, lpx, lpy, lpz, renderShipX, renderShipY, renderShipZ, 0f, upY, upZ)
        Matrix.orthoM(lightProjMatrix, 0, -48f, 48f, -48f, 48f, 1f, 200f)
        Matrix.multiplyMM(lightVpMatrix, 0, lightProjMatrix, 0, lightViewMatrix, 0)

        GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, shadowFbo)
        GLES30.glViewport(0, 0, shadowMapSize, shadowMapSize)
        GLES30.glClear(GLES30.GL_DEPTH_BUFFER_BIT)
        GLES30.glEnable(GLES30.GL_DEPTH_TEST)
        GLES30.glDepthMask(true)
        GLES30.glUseProgram(shadowProgram)
        GLES30.glUniformMatrix4fv(shadowULightVp, 1, false, lightVpMatrix, 0)
        GLES30.glEnableVertexAttribArray(shadowAPos)

        fun drawCaster(mesh: MeshData, x: Float, y: Float, z: Float, sc: Float, rotY: Float, rotZ: Float = 0f) {
            Matrix.setIdentityM(modelMatrix, 0)
            Matrix.translateM(modelMatrix, 0, x, y, z)
            if (rotY != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotY.toDouble()).toFloat(), 0f, 1f, 0f)
            if (rotZ != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotZ.toDouble()).toFloat(), 0f, 0f, 1f)
            Matrix.scaleM(modelMatrix, 0, sc, sc, sc)
            GLES30.glUniformMatrix4fv(shadowUModel, 1, false, modelMatrix, 0)
            if (mesh.vboId != 0) {
                GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, mesh.vboId)
                GLES30.glVertexAttribPointer(shadowAPos, 3, GLES30.GL_FLOAT, false, 40, 0)
                GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, mesh.vertexCount)
                GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, 0)
            } else {
                mesh.buffer.position(0)
                GLES30.glVertexAttribPointer(shadowAPos, 3, GLES30.GL_FLOAT, false, 40, mesh.buffer)
                GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, mesh.vertexCount)
            }
        }

        // Player ship
        val pShape = state.activeShip.hullShapeId
        val pMesh = shipMeshes[pShape] ?: shipMeshes[0]!!
        val pScale = when (pShape) { 0 -> 0.95f; 1 -> 1.05f; 2 -> 1.25f; 3 -> 1.35f; 4 -> 1.55f; 5 -> 1.75f; 6 -> 1.95f; 7 -> 2.15f; 8 -> 2.45f; else -> 2.85f }
        drawCaster(pMesh, renderShipX, renderShipY, renderShipZ, pScale, renderShipYaw, renderShipRoll)

        // Nearby entities within shadow frustum
        for (e in state.entities) {
            val dx = e.x - renderShipX; val dy = e.y - renderShipY; val dz = e.z - renderShipZ
            if (dx * dx + dy * dy + dz * dz > 62f * 62f) continue
            when (e.type) {
                EntityType.ASTEROID, EntityType.MOON_NODE -> {
                    val v = abs((e.seed * 13f).toInt()) % asteroidMeshes.size
                    drawCaster(asteroidMeshes[v], e.x, e.y, e.z, e.radius, e.seed)
                }
                EntityType.STATION -> drawCaster(citadelMesh, e.x, e.y, e.z, e.radius * 0.85f, 0f)
                EntityType.STARGATE -> drawCaster(stargateMesh, e.x, e.y, e.z, e.radius * 0.92f, 0f)
                EntityType.PIRATE_RAT, EntityType.NPC_MINER, EntityType.NPC_ALLY, EntityType.NPC_TRAFFIC -> {
                    val m = shipMeshes[e.shipShapeId] ?: pirateFrigateMesh
                    drawCaster(m, e.x, e.y, e.z, e.radius * 0.62f, 0f)
                }
                else -> {}
            }
        }
        GLES30.glDisableVertexAttribArray(shadowAPos)
    }

    private fun drawPbrMesh(
        mesh: MeshData,
        x: Float, y: Float, z: Float,
        scaleX: Float, scaleY: Float, scaleZ: Float,
        rotY: Float = 0f, rotX: Float = 0f, rotZ: Float = 0f,
        sunX: Float, sunY: Float, sunZ: Float,
        nr: Float, ng: Float, nb: Float,
        eyeX: Float, eyeY: Float, eyeZ: Float,
        tintR: Float = 1f, tintG: Float = 1f, tintB: Float = 1f,
        accentR: Float = 1f, accentG: Float = 0.6f, accentB: Float = 0.2f,
        matType: Int = 0,
        alpha: Float = 1f,
        timeSec: Float = 0f,
        hitFlash: Float = 0f
    ) {
        Matrix.setIdentityM(modelMatrix, 0)
        Matrix.translateM(modelMatrix, 0, x, y, z)
        if (rotY != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotY.toDouble()).toFloat(), 0f, 1f, 0f)
        if (rotX != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotX.toDouble()).toFloat(), 1f, 0f, 0f)
        if (rotZ != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotZ.toDouble()).toFloat(), 0f, 0f, 1f)
        Matrix.scaleM(modelMatrix, 0, scaleX, scaleY, scaleZ)
        Matrix.multiplyMM(mvpMatrix, 0, vpMatrix, 0, modelMatrix, 0)

        GLES30.glUseProgram(pbrProgram)
        GLES30.glUniformMatrix4fv(pbrUMvp, 1, false, mvpMatrix, 0)
        GLES30.glUniformMatrix4fv(pbrUModel, 1, false, modelMatrix, 0)
        GLES30.glUniform3f(pbrUSunDir, sunX, sunY, sunZ)
        GLES30.glUniform3f(pbrUNebula, nr, ng, nb)
        GLES30.glUniform3f(pbrUEye, eyeX, eyeY, eyeZ)
        GLES30.glUniform3f(pbrUTint, tintR, tintG, tintB)
        GLES30.glUniform3f(pbrUAccent, accentR, accentG, accentB)
        GLES30.glUniform1i(pbrUMatType, matType)
        GLES30.glUniform1f(pbrUAlpha, alpha)
        GLES30.glUniform1f(pbrUTime, timeSec)
        GLES30.glUniform1f(pbrUHitFlash, hitFlash)
        if (pbrULightCount >= 0) {
            GLES30.glUniform1i(pbrULightCount, activeLightCount)
            if (activeLightCount > 0) {
                GLES30.glUniform4fv(pbrULightPosRadius, activeLightCount, lightPosRadius, 0)
                GLES30.glUniform4fv(pbrULightColorIntensity, activeLightCount, lightColorIntensity, 0)
            }
        }
        if (pbrUShadowEnabled >= 0) {
            GLES30.glUniform1i(pbrUShadowEnabled, if (shadowMapActive) 1 else 0)
            if (shadowMapActive) {
                GLES30.glUniformMatrix4fv(pbrULightVp, 1, false, lightVpMatrix, 0)
                GLES30.glActiveTexture(GLES30.GL_TEXTURE4)
                GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, shadowDepthTex)
                GLES30.glUniform1i(pbrUShadowMap, 4)
                GLES30.glActiveTexture(GLES30.GL_TEXTURE0)
            }
        }

        GLES30.glEnableVertexAttribArray(pbrAPos)
        GLES30.glEnableVertexAttribArray(pbrANorm)
        GLES30.glEnableVertexAttribArray(pbrACol)
        GLES30.glEnableVertexAttribArray(pbrAEm)

        if (mesh.vboId != 0) {
            GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, mesh.vboId)
            GLES30.glVertexAttribPointer(pbrAPos, 3, GLES30.GL_FLOAT, false, 40, 0)
            GLES30.glVertexAttribPointer(pbrANorm, 3, GLES30.GL_FLOAT, false, 40, 12)
            GLES30.glVertexAttribPointer(pbrACol, 3, GLES30.GL_FLOAT, false, 40, 24)
            GLES30.glVertexAttribPointer(pbrAEm, 1, GLES30.GL_FLOAT, false, 40, 36)
            GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, mesh.vertexCount)
            GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, 0)
        } else {
            mesh.buffer.position(0)
            GLES30.glVertexAttribPointer(pbrAPos, 3, GLES30.GL_FLOAT, false, 40, mesh.buffer)
            mesh.buffer.position(3)
            GLES30.glVertexAttribPointer(pbrANorm, 3, GLES30.GL_FLOAT, false, 40, mesh.buffer)
            mesh.buffer.position(6)
            GLES30.glVertexAttribPointer(pbrACol, 3, GLES30.GL_FLOAT, false, 40, mesh.buffer)
            mesh.buffer.position(9)
            GLES30.glVertexAttribPointer(pbrAEm, 1, GLES30.GL_FLOAT, false, 40, mesh.buffer)
            GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, mesh.vertexCount)
        }

        GLES30.glDisableVertexAttribArray(pbrAPos)
        GLES30.glDisableVertexAttribArray(pbrANorm)
        GLES30.glDisableVertexAttribArray(pbrACol)
        GLES30.glDisableVertexAttribArray(pbrAEm)
    }

    private fun drawFxMesh(
        mesh: MeshData,
        x: Float, y: Float, z: Float,
        scaleX: Float, scaleY: Float, scaleZ: Float,
        rotY: Float = 0f, rotX: Float = 0f, rotZ: Float = 0f,
        r: Float, g: Float, b: Float, alpha: Float,
        mode: Int, timeSec: Float,
        eyeX: Float, eyeY: Float, eyeZ: Float,
        sunX: Float = 0.7f, sunY: Float = 0.4f, sunZ: Float = 0.5f,
        planetX: Float = 0f, planetY: Float = 0f, planetZ: Float = 0f, planetR: Float = 1f
    ) {
        Matrix.setIdentityM(modelMatrix, 0)
        Matrix.translateM(modelMatrix, 0, x, y, z)
        if (rotY != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotY.toDouble()).toFloat(), 0f, 1f, 0f)
        if (rotX != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotX.toDouble()).toFloat(), 1f, 0f, 0f)
        if (rotZ != 0f) Matrix.rotateM(modelMatrix, 0, Math.toDegrees(rotZ.toDouble()).toFloat(), 0f, 0f, 1f)
        Matrix.scaleM(modelMatrix, 0, scaleX, scaleY, scaleZ)
        Matrix.multiplyMM(mvpMatrix, 0, vpMatrix, 0, modelMatrix, 0)

        GLES30.glUseProgram(fxProgram)
        GLES30.glUniformMatrix4fv(fxUMvp, 1, false, mvpMatrix, 0)
        GLES30.glUniformMatrix4fv(fxUModel, 1, false, modelMatrix, 0)
        GLES30.glUniform4f(fxUColor, r, g, b, alpha)
        GLES30.glUniform1i(fxUMode, mode)
        GLES30.glUniform1f(fxUTime, timeSec)
        GLES30.glUniform3f(fxUEye, eyeX, eyeY, eyeZ)
        GLES30.glUniform3f(fxUSunDir, sunX, sunY, sunZ)
        GLES30.glUniform3f(fxUPlanetCenter, planetX, planetY, planetZ)
        GLES30.glUniform1f(fxUPlanetRadius, planetR)

        GLES30.glEnableVertexAttribArray(fxAPos)
        GLES30.glEnableVertexAttribArray(fxANorm)
        if (mesh.vboId != 0) {
            GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, mesh.vboId)
            GLES30.glVertexAttribPointer(fxAPos, 3, GLES30.GL_FLOAT, false, 40, 0)
            GLES30.glVertexAttribPointer(fxANorm, 3, GLES30.GL_FLOAT, false, 40, 12)
            GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, mesh.vertexCount)
            GLES30.glBindBuffer(GLES30.GL_ARRAY_BUFFER, 0)
        } else {
            mesh.buffer.position(0)
            GLES30.glVertexAttribPointer(fxAPos, 3, GLES30.GL_FLOAT, false, 40, mesh.buffer)
            mesh.buffer.position(3)
            GLES30.glVertexAttribPointer(fxANorm, 3, GLES30.GL_FLOAT, false, 40, mesh.buffer)
            GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, mesh.vertexCount)
        }
        GLES30.glDisableVertexAttribArray(fxAPos)
        GLES30.glDisableVertexAttribArray(fxANorm)
    }

    private fun drawBillboardBeam(
        x0: Float, y0: Float, z0: Float,
        x1: Float, y1: Float, z1: Float,
        r: Float, g: Float, b: Float,
        halfWidth: Float, timeSec: Float,
        eyeX: Float, eyeY: Float, eyeZ: Float
    ) {
        val dx = x1 - x0; val dy = y1 - y0; val dz = z1 - z0
        val mx = (x0 + x1) * 0.5f; val my = (y0 + y1) * 0.5f; val mz = (z0 + z1) * 0.5f
        val vx = eyeX - mx; val vy = eyeY - my; val vz = eyeZ - mz
        var sx = dy * vz - dz * vy
        var sy = dz * vx - dx * vz
        var sz = dx * vy - dy * vx
        val sl = sqrt(sx * sx + sy * sy + sz * sz).coerceAtLeast(1e-5f)
        sx = (sx / sl) * halfWidth
        sy = (sy / sl) * halfWidth
        sz = (sz / sl) * halfWidth

        beamQuadBuffer.position(0)
        beamQuadBuffer.put(x0 - sx); beamQuadBuffer.put(y0 - sy); beamQuadBuffer.put(z0 - sz); beamQuadBuffer.put(0f); beamQuadBuffer.put(0f)
        beamQuadBuffer.put(x0 + sx); beamQuadBuffer.put(y0 + sy); beamQuadBuffer.put(z0 + sz); beamQuadBuffer.put(0f); beamQuadBuffer.put(1f)
        beamQuadBuffer.put(x1 - sx); beamQuadBuffer.put(y1 - sy); beamQuadBuffer.put(z1 - sz); beamQuadBuffer.put(1f); beamQuadBuffer.put(0f)
        beamQuadBuffer.put(x1 + sx); beamQuadBuffer.put(y1 + sy); beamQuadBuffer.put(z1 + sz); beamQuadBuffer.put(1f); beamQuadBuffer.put(1f)
        beamQuadBuffer.position(0)

        GLES30.glUseProgram(beamProgram)
        GLES30.glUniformMatrix4fv(beamUMvp, 1, false, vpMatrix, 0)
        GLES30.glUniform3f(beamUColor, r, g, b)
        GLES30.glUniform1f(beamUTime, timeSec)

        beamQuadBuffer.position(0)
        GLES30.glEnableVertexAttribArray(beamAPos)
        GLES30.glVertexAttribPointer(beamAPos, 3, GLES30.GL_FLOAT, false, 20, beamQuadBuffer)
        beamQuadBuffer.position(3)
        GLES30.glEnableVertexAttribArray(beamAUv)
        GLES30.glVertexAttribPointer(beamAUv, 2, GLES30.GL_FLOAT, false, 20, beamQuadBuffer)

        GLES30.glDrawArrays(GLES30.GL_TRIANGLE_STRIP, 0, 4)
        GLES30.glDisableVertexAttribArray(beamAPos)
        GLES30.glDisableVertexAttribArray(beamAUv)
    }

    private fun spawnSparkBurst(x: Float, y: Float, z: Float, count: Int, speed: Float, planarRing: Boolean = false) {
        for (k in 0 until count) {
            val i = sparkCursor
            sparkCursor = (sparkCursor + 1) % maxSparks
            val a = ((i * 1.6180339f) % 1f) * 2f * PI.toFloat()
            val u = if (planarRing) ((((i * 0.7548777f) % 1f) * 2f - 1f) * 0.08f) else (((i * 0.7548777f) % 1f) * 2f - 1f)
            val r = sqrt((1f - u * u).coerceAtLeast(0f))
            val spd = speed * (0.45f + ((k * 0.37f) % 1f) * 0.85f)
            sparkPos[i * 3] = x
            sparkPos[i * 3 + 1] = y
            sparkPos[i * 3 + 2] = z
            sparkVel[i * 3] = cos(a) * r * spd
            sparkVel[i * 3 + 1] = u * spd
            sparkVel[i * 3 + 2] = sin(a) * r * spd
            sparkMaxLife[i] = if (planarRing) (0.45f + ((k * 0.17f) % 0.35f)) else (0.75f + ((k * 0.23f) % 0.65f))
            sparkLife[i] = sparkMaxLife[i]
        }
    }

    private fun updateAndDrawSparks(state: GameState, dt: Float) {
        if (state.explosions.size > lastSeenExplosionCount) {
            for (k in lastSeenExplosionCount until state.explosions.size) {
                val ex = state.explosions[k]
                val baseSpd = (ex.radius * 2.6f).coerceIn(2.8f, 12f)
                // Layered explosion: fiery debris sphere + fast equatorial shockwave ring
                spawnSparkBurst(ex.x, ex.y, ex.z, count = 48, speed = baseSpd, planarRing = false)
                spawnSparkBurst(ex.x, ex.y, ex.z, count = 32, speed = baseSpd * 1.45f, planarRing = true)
            }
        }
        lastSeenExplosionCount = state.explosions.size

        // Mining & weapon beam contact sparks
        for (b in state.beams) {
            spawnSparkBurst(b.toX, b.toY, b.toZ, count = if (b.isMining) 2 else 3, speed = if (b.isMining) 3.2f else 5.8f)
        }

        var activeCount = 0
        sparkRenderBuffer.position(0)
        for (i in 0 until maxSparks) {
            if (sparkLife[i] <= 0f) continue
            sparkLife[i] -= dt
            if (sparkLife[i] <= 0f) continue
            sparkPos[i * 3] += sparkVel[i * 3] * dt
            sparkPos[i * 3 + 1] += sparkVel[i * 3 + 1] * dt
            sparkPos[i * 3 + 2] += sparkVel[i * 3 + 2] * dt
            sparkVel[i * 3] *= 0.96f
            sparkVel[i * 3 + 1] *= 0.96f
            sparkVel[i * 3 + 2] *= 0.96f
            sparkRenderBuffer.put(sparkPos[i * 3])
            sparkRenderBuffer.put(sparkPos[i * 3 + 1])
            sparkRenderBuffer.put(sparkPos[i * 3 + 2])
            activeCount++
        }
        if (activeCount <= 0) return

        sparkRenderBuffer.position(0)
        GLES30.glUseProgram(lineProgram)
        GLES30.glUniformMatrix4fv(lineUMvp, 1, false, vpMatrix, 0)
        GLES30.glUniform4f(lineUColor, 1.0f, 0.72f, 0.26f, 0.90f)
        GLES30.glUniform1i(lineUIsPoint, 1)
        GLES30.glEnableVertexAttribArray(lineAPos)
        GLES30.glVertexAttribPointer(lineAPos, 3, GLES30.GL_FLOAT, false, 0, sparkRenderBuffer)
        GLES30.glDrawArrays(GLES30.GL_POINTS, 0, activeCount)
        GLES30.glDisableVertexAttribArray(lineAPos)
    }

    private fun drawCircleRing(x: Float, y: Float, z: Float, radius: Float, r: Float, g: Float, b: Float, a: Float, widthPx: Float) {
        Matrix.setIdentityM(modelMatrix, 0)
        Matrix.translateM(modelMatrix, 0, x, y, z)
        Matrix.scaleM(modelMatrix, 0, radius, 1f, radius)
        Matrix.multiplyMM(mvpMatrix, 0, vpMatrix, 0, modelMatrix, 0)

        GLES30.glUseProgram(lineProgram)
        GLES30.glLineWidth(widthPx)
        GLES30.glUniformMatrix4fv(lineUMvp, 1, false, mvpMatrix, 0)
        GLES30.glUniform4f(lineUColor, r, g, b, a)
        GLES30.glUniform1i(lineUIsPoint, 0)

        circleBuffer.position(0)
        GLES30.glEnableVertexAttribArray(lineAPos)
        GLES30.glVertexAttribPointer(lineAPos, 3, GLES30.GL_FLOAT, false, 0, circleBuffer)
        GLES30.glDrawArrays(GLES30.GL_LINE_LOOP, 0, circleVertexCount)
        GLES30.glDisableVertexAttribArray(lineAPos)
    }

    private fun drawTacticalTicks(x: Float, y: Float, z: Float, radius: Float, r: Float, g: Float, b: Float, a: Float) {
        Matrix.setIdentityM(modelMatrix, 0)
        Matrix.translateM(modelMatrix, 0, x, y, z)
        Matrix.scaleM(modelMatrix, 0, radius, 1f, radius)
        Matrix.multiplyMM(mvpMatrix, 0, vpMatrix, 0, modelMatrix, 0)

        GLES30.glUseProgram(lineProgram)
        GLES30.glLineWidth(1.4f)
        GLES30.glUniformMatrix4fv(lineUMvp, 1, false, mvpMatrix, 0)
        GLES30.glUniform4f(lineUColor, r, g, b, a)
        GLES30.glUniform1i(lineUIsPoint, 0)

        ticksBuffer.position(0)
        GLES30.glEnableVertexAttribArray(lineAPos)
        GLES30.glVertexAttribPointer(lineAPos, 3, GLES30.GL_FLOAT, false, 0, ticksBuffer)
        GLES30.glDrawArrays(GLES30.GL_LINES, 0, ticksVertexCount)
        GLES30.glDisableVertexAttribArray(lineAPos)
    }

    private fun drawSpaceDust(
        cx: Float, cy: Float, cz: Float,
        velX: Float, velY: Float, velZ: Float,
        isWarping: Boolean,
        fx: Float, fy: Float, fz: Float
    ) {
        val gx = floor(cx / 20f) * 20f
        val gy = floor(cy / 16f) * 16f
        val gz = floor(cz / 20f) * 20f
        Matrix.setIdentityM(modelMatrix, 0)
        Matrix.translateM(modelMatrix, 0, gx, gy, gz)
        Matrix.multiplyMM(mvpMatrix, 0, vpMatrix, 0, modelMatrix, 0)

        GLES30.glUseProgram(lineProgram)
        GLES30.glUniformMatrix4fv(lineUMvp, 1, false, mvpMatrix, 0)

        val speed = sqrt(velX * velX + velY * velY + velZ * velZ)

        if (isWarping || speed > 0.6f) {
            val sx = if (isWarping) fx * 1.9f else (velX / speed) * (speed * 0.14f).coerceIn(0.18f, 1.4f)
            val sy = if (isWarping) fy * 1.9f else (velY / speed) * (speed * 0.14f).coerceIn(0.18f, 1.4f)
            val sz = if (isWarping) fz * 1.9f else (velZ / speed) * (speed * 0.14f).coerceIn(0.18f, 1.4f)

            dustBuffer.position(0)
            dustStreakBuffer.position(0)
            for (i in 0 until dustVertexCount) {
                val px = dustBuffer.get()
                val py = dustBuffer.get()
                val pz = dustBuffer.get()
                dustStreakBuffer.put(px); dustStreakBuffer.put(py); dustStreakBuffer.put(pz)
                dustStreakBuffer.put(px - sx); dustStreakBuffer.put(py - sy); dustStreakBuffer.put(pz - sz)
            }
            dustStreakBuffer.position(0)
            GLES30.glLineWidth(1.5f)
            GLES30.glUniform1i(lineUIsPoint, 0)
            GLES30.glUniform4f(lineUColor, 0.72f, 0.88f, 1.0f, if (isWarping) 0.45f else 0.24f)
            GLES30.glEnableVertexAttribArray(lineAPos)
            GLES30.glVertexAttribPointer(lineAPos, 3, GLES30.GL_FLOAT, false, 0, dustStreakBuffer)
            GLES30.glDrawArrays(GLES30.GL_LINES, 0, dustVertexCount * 2)
            GLES30.glDisableVertexAttribArray(lineAPos)
        } else {
            GLES30.glUniform1i(lineUIsPoint, 1)
            GLES30.glUniform4f(lineUColor, 0.78f, 0.89f, 1.0f, 0.34f)
            dustBuffer.position(0)
            GLES30.glEnableVertexAttribArray(lineAPos)
            GLES30.glVertexAttribPointer(lineAPos, 3, GLES30.GL_FLOAT, false, 0, dustBuffer)
            GLES30.glDrawArrays(GLES30.GL_POINTS, 0, dustVertexCount)
            GLES30.glDisableVertexAttribArray(lineAPos)
        }
    }

    private fun createProgram(label: String, vs: String, fs: String): Int {
        val v = compileShader(label, GLES30.GL_VERTEX_SHADER, vs)
        val f = compileShader(label, GLES30.GL_FRAGMENT_SHADER, fs)
        val p = GLES30.glCreateProgram()
        GLES30.glAttachShader(p, v)
        GLES30.glAttachShader(p, f)
        GLES30.glLinkProgram(p)
        val linkStatus = IntArray(1)
        GLES30.glGetProgramiv(p, GLES30.GL_LINK_STATUS, linkStatus, 0)
        if (linkStatus[0] == 0) {
            Log.e("SpaceGLRenderer", "$label link error: ${GLES30.glGetProgramInfoLog(p)}")
        }
        return p
    }

    private fun compileShader(label: String, type: Int, src: String): Int {
        val s = GLES30.glCreateShader(type)
        GLES30.glShaderSource(s, src)
        GLES30.glCompileShader(s)
        val compiled = IntArray(1)
        GLES30.glGetShaderiv(s, GLES30.GL_COMPILE_STATUS, compiled, 0)
        if (compiled[0] == 0) {
            Log.e("SpaceGLRenderer", "$label compile error: ${GLES30.glGetShaderInfoLog(s)}")
        }
        return s
    }

    companion object {
        private const val BG_VERT = """#version 300 es
            in vec2 aPos;
            out vec2 vNdc;
            void main() {
                vNdc = aPos;
                gl_Position = vec4(aPos, 0.9999, 1.0);
            }
        """

        private const val BG_FRAG = """#version 300 es
            precision highp float;
            in vec2 vNdc;
            uniform float uTime;
            uniform float uAspect;
            uniform float uTanHalfFov;
            uniform vec3 uNebula;
            uniform float uWarp;
            uniform float uJump;
            uniform vec3 uCamFwd;
            uniform vec3 uCamRight;
            uniform vec3 uCamUp;
            uniform vec3 uSunDir;
            out vec4 fragColor;

            float hash3(vec3 p) {
                p = fract(p * vec3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return fract((p.x + p.y) * p.z);
            }

            float noise3(vec3 x) {
                vec3 i = floor(x);
                vec3 f = fract(x);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = hash3(i + vec3(0.0,0.0,0.0));
                float n100 = hash3(i + vec3(1.0,0.0,0.0));
                float n010 = hash3(i + vec3(0.0,1.0,0.0));
                float n110 = hash3(i + vec3(1.0,1.0,0.0));
                float n001 = hash3(i + vec3(0.0,0.0,1.0));
                float n101 = hash3(i + vec3(1.0,0.0,1.0));
                float n011 = hash3(i + vec3(0.0,1.0,1.0));
                float n111 = hash3(i + vec3(1.0,1.0,1.0));
                float nx00 = mix(n000, n100, f.x);
                float nx10 = mix(n010, n110, f.x);
                float nx01 = mix(n001, n101, f.x);
                float nx11 = mix(n011, n111, f.x);
                float nxy0 = mix(nx00, nx10, f.y);
                float nxy1 = mix(nx01, nx11, f.y);
                return mix(nxy0, nxy1, f.z);
            }

            float fbm3(vec3 p) {
                float v = 0.0;
                float a = 0.54;
                for (int i = 0; i < 3; i++) {
                    v += a * noise3(p);
                    p = p * 2.05 + vec3(1.7, 9.2, 4.3);
                    a *= 0.48;
                }
                return v;
            }

            float fbm2(vec3 p) {
                return 0.62 * noise3(p) + 0.38 * noise3(p * 2.13 + vec3(3.1, 7.4, 2.2));
            }

            vec3 starLayer(vec3 rd, float scale, float density, float coreRadius, float flareStrength) {
                vec3 a = abs(rd);
                vec2 uv;
                float faceId;
                if (a.x >= a.y && a.x >= a.z) {
                    uv = rd.yz / a.x;
                    faceId = rd.x > 0.0 ? 1.0 : 2.0;
                } else if (a.y >= a.x && a.y >= a.z) {
                    uv = rd.xz / a.y;
                    faceId = rd.y > 0.0 ? 3.0 : 4.0;
                } else {
                    uv = rd.xy / a.z;
                    faceId = rd.z > 0.0 ? 5.0 : 6.0;
                }
                vec2 g = floor(uv * scale);
                vec2 f = fract(uv * scale) - 0.5;
                float h = hash3(vec3(g, faceId * 13.7));
                if (h < density) return vec3(0.0);
                vec2 jitter = (vec2(fract(h * 41.3), fract(h * 117.9)) - 0.5) * 0.62;
                vec2 delta = f - jitter;
                float d = length(delta);
                float mag = fract(h * 313.7);
                float twinkle = 0.85 + 0.15 * sin(uTime * (1.8 + fract(h * 19.0) * 2.5) + h * 120.0);
                float core = smoothstep(coreRadius, coreRadius * 0.12, d) * (0.55 + 0.9 * mag) * twinkle;
                float halo = exp(-d * (24.0 - mag * 8.0)) * (0.20 + 0.25 * mag) * twinkle;
                float crossFlare = 0.0;
                if (flareStrength > 0.0 && mag > 0.86) {
                    float fx = exp(-abs(delta.x) * 42.0) * exp(-abs(delta.y) * 9.0);
                    float fy = exp(-abs(delta.y) * 42.0) * exp(-abs(delta.x) * 9.0);
                    crossFlare = (fx + fy) * flareStrength * twinkle;
                }
                vec3 starTint = mix(vec3(0.70, 0.86, 1.0), mix(vec3(1.0, 0.97, 0.92), vec3(1.0, 0.76, 0.48), fract(h * 59.3)), fract(h * 27.1));
                return starTint * (core + halo + crossFlare);
            }

            void main() {
                vec3 rd = normalize(uCamFwd + vNdc.x * uAspect * uTanHalfFov * uCamRight + vNdc.y * uTanHalfFov * uCamUp);

                // Deep obsidian-navy cosmos + tilted Milky Way + ridged ionized nebula filaments & dark molecular dust rifts
                float band = exp(-pow((rd.y * 0.78 - rd.x * 0.48 + rd.z * 0.22) * 2.8, 2.0));
                float n1 = fbm3(rd * 2.4 + vec3(0.0, uTime * 0.0022, 0.0));
                float n2 = fbm2(rd * 5.2 + vec3(n1 * 0.92, -2.1, -uTime * 0.0035));
                float ridge = 1.0 - abs(n2 * 2.0 - 1.0);
                float filament = pow(clamp(ridge, 0.0, 1.0), 3.4) * smoothstep(0.28, 0.78, n1 + band * 0.35);
                float dustRift = smoothstep(0.45, 0.78, n2);

                vec3 col = vec3(0.004, 0.007, 0.014);
                vec3 nebColorA = uNebula * 0.95;
                vec3 nebColorB = mix(vec3(0.08, 0.38, 0.72), vec3(0.92, 0.46, 0.20), smoothstep(0.32, 0.76, n1));
                vec3 ionColor = mix(vec3(0.26, 0.74, 0.96), vec3(1.0, 0.62, 0.30), smoothstep(0.4, 0.8, n1));
                float cloud = smoothstep(0.30, 0.84, n1 * 0.68 + band * 0.52);
                col += mix(nebColorA, nebColorB, n2 * 0.85) * cloud * (1.05 - dustRift * 0.82);
                col += ionColor * filament * (0.42 + band * 0.38);
                col += vec3(0.055, 0.088, 0.155) * band * (0.62 - dustRift * 0.48);

                // 3-tier crisp pinpoint starfield (hero, medium, fine dust)
                col += starLayer(rd, 48.0, 0.980, 0.070, 0.65) * 1.45;
                col += starLayer(rd, 96.0, 0.972, 0.055, 0.0) * 0.85;
                col += starLayer(rd, 175.0, 0.964, 0.042, 0.0) * 0.42;

                // Blazing Local Sun + Limb-Darkened Photosphere + Volumetric Corona + Subtle Anamorphic Flare
                vec3 sunN = normalize(uSunDir);
                float sDot = max(dot(rd, sunN), 0.0);
                float sunDisc = smoothstep(0.9970, 0.9988, sDot);
                float limbDark = smoothstep(0.9970, 0.9996, sDot);
                float corona = pow(sDot, 96.0) * 1.35 + pow(sDot, 16.0) * 0.28 + pow(sDot, 4.5) * 0.085;
                float flareLine = exp(-abs(dot(rd - sunN, uCamUp)) * 48.0) * pow(sDot, 10.0) * 0.52;
                vec3 sunCol = mix(vec3(1.0, 0.66, 0.34), vec3(1.0, 0.94, 0.84), limbDark);
                col += vec3(1.0, 0.78, 0.48) * corona + sunCol * sunDisc * 2.9 + vec3(0.36, 0.76, 1.0) * flareLine;

                // Massive distant shooting star / bolide streaking across the deep-space skybox every ~16s
                {
                    float cycleLen = 16.0;
                    float streakDur = 2.6;
                    float cycleIdx = floor(uTime / cycleLen);
                    float localT = mod(uTime, cycleLen);
                    if (localT < streakDur) {
                        float prog = localT / streakDur;
                        float fade = smoothstep(0.0, 0.14, prog) * (1.0 - smoothstep(0.72, 1.0, prog));
                        float az = fract(sin(cycleIdx * 127.1 + 1.7) * 43758.5453) * 6.28318;
                        float elev = 0.26 + fract(sin(cycleIdx * 269.5 + 5.1) * 43758.5453) * 0.42;
                        vec3 startDir = normalize(vec3(cos(az) * cos(elev), sin(elev), sin(az) * cos(elev)));
                        vec3 tangent = normalize(cross(vec3(0.0, 1.0, 0.0), startDir) + vec3(0.0, -0.32, 0.0));
                        vec3 headDir = normalize(startDir + tangent * ((prog - 0.5) * 1.15));
                        vec3 tailDir = normalize(startDir + tangent * ((prog - 0.5) * 1.15 - 0.22));
                        vec3 seg = headDir - tailDir;
                        float segLenSq = max(dot(seg, seg), 0.0001);
                        float u = clamp(dot(rd - tailDir, seg) / segLenSq, 0.0, 1.0);
                        vec3 closest = normalize(tailDir + seg * u);
                        float angDist = length(rd - closest);
                        float headGlow = exp(-length(rd - headDir) * 140.0) * 4.5 + exp(-length(rd - headDir) * 32.0) * 0.95;
                        float tailWidth = mix(0.0032, 0.0105, u);
                        float tailGlow = exp(-angDist / tailWidth) * pow(u, 1.85) * 2.2;
                        vec3 starCol = mix(vec3(0.32, 0.78, 1.0), vec3(1.0, 0.96, 0.85), u);
                        col += starCol * (headGlow + tailGlow) * fade;
                    }
                }

                // Warp / Stargate Jump Hyperspace Tunnel
                float tunnelAmt = max(uWarp, uJump);
                if (tunnelAmt > 0.02) {
                    vec2 p = vNdc * vec2(uAspect, 1.0);
                    float rad = length(p);
                    float ang = atan(p.y, p.x);
                    float streaks = pow(max(0.0, sin(ang * 28.0 + sin(ang * 9.0) * 2.5)), 5.0);
                    float wave = 0.55 + 0.45 * sin(rad * 19.0 - uTime * 24.0);
                    float centerMask = smoothstep(0.05, 0.52, rad);
                    vec3 warpTint = mix(vec3(0.22, 0.80, 1.0), vec3(1.0, 0.74, 0.26), uJump);
                    col += warpTint * (streaks * wave * centerMask * 1.1 + exp(-rad * 4.2) * 0.55) * tunnelAmt;
                }

                fragColor = vec4(col, 1.0);
            }
        """

        private const val SHADOW_VERT = """#version 300 es
            in vec3 aPos;
            uniform mat4 uModel;
            uniform mat4 uLightVp;
            void main() {
                gl_Position = uLightVp * uModel * vec4(aPos, 1.0);
            }
        """

        private const val SHADOW_FRAG = """#version 300 es
            precision mediump float;
            void main() { }
        """

        private const val PBR_VERT = """#version 300 es
            in vec3 aPos;
            in vec3 aNorm;
            in vec3 aColor;
            in float aEmissive;
            uniform mat4 uMvp;
            uniform mat4 uModel;
            uniform mat4 uLightVp;
            out vec3 vNorm;
            out vec3 vWorldPos;
            out vec3 vLocalPos;
            out vec3 vColor;
            out float vEmissive;
            out vec4 vLightSpacePos;
            void main() {
                vLocalPos = aPos;
                vec4 wp = uModel * vec4(aPos, 1.0);
                vWorldPos = wp.xyz;
                vNorm = normalize(mat3(uModel) * aNorm);
                vColor = aColor;
                vEmissive = aEmissive;
                vLightSpacePos = uLightVp * wp;
                gl_Position = uMvp * vec4(aPos, 1.0);
            }
        """

        private const val PBR_FRAG = """#version 300 es
            precision highp float;
            in vec3 vNorm;
            in vec3 vWorldPos;
            in vec3 vLocalPos;
            in vec3 vColor;
            in float vEmissive;
            in vec4 vLightSpacePos;
            uniform vec3 uSunDir;
            uniform vec3 uNebula;
            uniform vec3 uEye;
            uniform vec3 uTint;
            uniform vec3 uAccent;
            uniform int uMatType;
            uniform float uAlpha;
            uniform float uTime;
            uniform float uHitFlash;
            uniform int uLightCount;
            uniform vec4 uLightPosRadius[8];
            uniform vec4 uLightColorIntensity[8];
            uniform sampler2D uShadowMap;
            uniform int uShadowEnabled;
            out vec4 fragColor;

            float sampleShadowMap(vec4 lightSpacePos, vec3 N, vec3 L) {
                if (uShadowEnabled == 0) return 1.0;
                vec3 proj = lightSpacePos.xyz / max(lightSpacePos.w, 0.0001);
                proj = proj * 0.5 + 0.5;
                if (proj.z > 1.0 || proj.x < 0.01 || proj.x > 0.99 || proj.y < 0.01 || proj.y > 0.99)
                    return 1.0;
                float bias = max(0.0032 * (1.0 - max(dot(N, L), 0.0)), 0.0010);
                vec2 texel = vec2(1.0 / 1024.0);
                float shadow = 0.0;
                for (int x = -1; x <= 1; ++x) {
                    for (int y = -1; y <= 1; ++y) {
                        float pcfDepth = texture(uShadowMap, proj.xy + vec2(float(x), float(y)) * texel * 1.35).r;
                        shadow += (proj.z - bias > pcfDepth) ? 1.0 : 0.0;
                    }
                }
                shadow /= 9.0;
                float edgeFade = smoothstep(0.01, 0.08, proj.x) * smoothstep(0.99, 0.92, proj.x)
                               * smoothstep(0.01, 0.08, proj.y) * smoothstep(0.99, 0.92, proj.y);
                return 1.0 - shadow * edgeFade * 0.86;
            }

            float ggxSpec(vec3 N, vec3 H, float rough) {
                float a = rough * rough;
                float a2 = a * a;
                float ndh = max(dot(N, H), 0.0);
                float denom = (ndh * ndh * (a2 - 1.0) + 1.0);
                return a2 / max(3.14159 * denom * denom, 0.001);
            }

            float geometrySchlickGGX(float NdotV, float rough) {
                float r = rough + 1.0;
                float k = (r * r) / 8.0;
                return NdotV / max(NdotV * (1.0 - k) + k, 0.001);
            }

            float geometrySmith(vec3 N, vec3 V, vec3 L, float rough) {
                return geometrySchlickGGX(max(dot(N, V), 0.0), rough) *
                       geometrySchlickGGX(max(dot(N, L), 0.0), rough);
            }

            vec3 fresnelSchlick(float cosTheta, vec3 F0) {
                return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
            }

            vec3 fresnelSchlickRoughness(float cosTheta, vec3 F0, float rough) {
                return F0 + (max(vec3(1.0 - rough), F0) - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
            }

            vec3 sampleSpaceIBL(vec3 R, vec3 Lsun, vec3 nebulaCol, float rough) {
                float bandSharpness = mix(5.2, 1.3, rough);
                float galPlane = exp(-abs(R.y * 0.80 + R.x * 0.36 - R.z * 0.24) * bandSharpness);
                vec3 coolNeb = vec3(nebulaCol.b * 0.34, nebulaCol.r * 0.20 + 0.018, nebulaCol.g * 0.42 + 0.035);
                vec3 nebEnv = mix(coolNeb, nebulaCol * 0.72, 0.45 + 0.55 * galPlane);
                vec3 env = mix(vec3(0.012, 0.016, 0.026), nebEnv * (0.38 + 0.85 * galPlane), 0.78);
                float sDot = max(dot(R, Lsun), 0.0);
                float sunExp = mix(110.0, 5.0, rough * rough);
                float sunSpec = pow(sDot, sunExp) * mix(2.4, 0.28, rough);
                float corona = pow(sDot, mix(14.0, 3.0, rough)) * 0.24;
                env += mix(vec3(1.0, 0.56, 0.24), vec3(1.0, 0.94, 0.84), pow(sDot, 8.0)) * (sunSpec + corona);
                return env;
            }

            vec3 evalPointLights(vec3 N, vec3 V, vec3 worldPos, vec3 albedo, float metallic, float rough) {
                vec3 acc = vec3(0.0);
                vec3 F0 = mix(vec3(0.04), albedo, metallic);
                for (int i = 0; i < 8; i++) {
                    if (i >= uLightCount) break;
                    vec3 toL = uLightPosRadius[i].xyz - worldPos;
                    float d = length(toL);
                    float lRad = uLightPosRadius[i].w;
                    if (d < lRad) {
                        float atten = clamp(1.0 - d / lRad, 0.0, 1.0);
                        atten = atten * atten;
                        vec3 Lp = toL / max(d, 0.001);
                        vec3 Hp = normalize(V + Lp);
                        float ndl = max(dot(N, Lp), 0.0);
                        vec3 Fp = fresnelSchlick(max(dot(Hp, V), 0.0), F0);
                        float Dp = ggxSpec(N, Hp, rough);
                        float Gp = geometrySmith(N, V, Lp, rough);
                        vec3 kDp = (vec3(1.0) - Fp) * (1.0 - metallic);
                        vec3 spec = (Dp * Gp * Fp) / max(4.0 * max(dot(N, V), 0.0) * ndl, 0.001);
                        vec3 rad = uLightColorIntensity[i].rgb * uLightColorIntensity[i].w * atten;
                        acc += (kDp * albedo / 3.14159 + spec) * rad * ndl;
                    }
                }
                return acc;
            }

            vec3 perturbNormal(vec3 N, vec3 pos, float height, float strength) {
                vec3 dPosX = dFdx(pos);
                vec3 dPosY = dFdy(pos);
                float dHx = dFdx(height);
                float dHy = dFdy(height);
                vec3 r1 = cross(dPosY, N);
                vec3 r2 = cross(N, dPosX);
                float det = dot(dPosX, r1);
                if (abs(det) < 1e-6) return N;
                vec3 grad = sign(det) * (dHx * r1 + dHy * r2);
                return normalize(abs(det) * N - grad * strength);
            }

            vec3 applySpaceHaze(vec3 lit, vec3 V, vec3 L, float dist) {
                // Subtle volumetric nebula depth fog + sunward Mie scattering for cinematic scale
                float fogAmt = 1.0 - exp(-max(dist - 12.0, 0.0) * 0.0115);
                float mie = pow(max(dot(-V, L), 0.0), 6.0);
                vec3 fogCol = mix(uNebula * 0.24 + vec3(0.012, 0.018, 0.032), vec3(0.85, 0.58, 0.34) * 0.28 + uNebula * 0.35, mie * 0.55);
                return mix(lit, fogCol, clamp(fogAmt * 0.58, 0.0, 0.52));
            }

            void main() {
                vec3 N = normalize(vNorm);
                vec3 L = normalize(uSunDir);
                vec3 toEye = uEye - vWorldPos;
                float camDist = length(toEye);
                vec3 V = toEye / max(camDist, 1e-4);
                vec3 H = normalize(L + V);
                vec3 rimFillDir = normalize(-L + vec3(0.0, 0.35, 0.0));

                vec3 baseCol = vColor * uTint;

                if (uMatType == 1) {
                    // Asteroid craggy rock strata, screen-space normal bump, crevice AO & glistening ore veins
                    float crag = sin(vLocalPos.x * 7.5 + sin(vLocalPos.z * 5.2)) * cos(vLocalPos.y * 8.4 - vLocalPos.x * 4.1);
                    float microRock = sin(vLocalPos.x * 21.0 + vLocalPos.z * 18.0) * cos(vLocalPos.y * 19.0);
                    float rockH = crag * 0.65 + microRock * 0.35;
                    N = perturbNormal(N, vWorldPos, rockH, 0.16);
                    float creviceAO = smoothstep(-0.85, 0.55, rockH);
                    float vein = sin(vLocalPos.x * 11.5 + vLocalPos.y * 9.2) * cos(vLocalPos.z * 10.5 - vLocalPos.x * 6.5);
                    float oreSpark = smoothstep(0.42, 0.84, vein);
                    baseCol = mix(baseCol * (0.62 + 0.42 * creviceAO), uAccent * 1.18, oreSpark * 0.86);
                    float ndl = dot(N, L);
                    float diff = max(ndl, 0.0);
                    float sunSide = smoothstep(-0.18, 0.28, ndl);
                    float spec = ggxSpec(N, H, mix(0.76, 0.18, oreSpark)) * 0.62 * sunSide;
                    float rim = pow(1.0 - max(dot(N, V), 0.0), 3.4);
                    // Sun as directional light source: bright sunlit face, deep shadowed dark-side with subtle dimmed artificial fill
                    vec3 darkFill = vec3(0.028, 0.034, 0.048) + uNebula * 0.085;
                    vec3 lit = baseCol * (darkFill + diff * vec3(1.58, 1.40, 1.18));
                    lit += uAccent * oreSpark * mix(0.10, 0.42, sunSide) + uAccent * spec * oreSpark;
                    lit += mix(uNebula, vec3(0.32, 0.72, 1.0), 0.35) * rim * mix(0.08, 0.32, sunSide);
                    lit = applySpaceHaze(lit, V, L, camDist);
                    fragColor = vec4(lit, uAlpha);
                    return;
                }

                if (uMatType == 2) {
                    // Planet / Moon surface + sweeping cloud bands + Rayleigh atmospheric terminator + night city lights
                    float swirl = sin(vLocalPos.x * 3.1 + vLocalPos.z * 2.7) + 0.55 * cos(vLocalPos.y * 4.3 - vLocalPos.x * 2.2);
                    float bands = 0.5 + 0.5 * sin(vLocalPos.y * 12.0 + swirl * 2.1);
                    float cont = sin(vLocalPos.x * 2.7 + swirl * 0.9) * cos(vLocalPos.z * 2.4 + vLocalPos.y * 1.8);
                    float detail = 0.5 + 0.5 * sin(vLocalPos.x * 14.0 + vLocalPos.z * 13.0) * cos(vLocalPos.y * 15.0);
                    baseCol = mix(baseCol * 0.54, baseCol * (1.24 + 0.16 * detail), smoothstep(-0.22, 0.42, cont));
                    baseCol = mix(baseCol, vec3(0.92, 0.96, 1.0), bands * 0.26);

                    float ndl = dot(N, L);
                    float diff = smoothstep(-0.14, 0.85, ndl);
                    float terminator = exp(-pow((ndl + 0.02) * 5.2, 2.0));
                    float rim = pow(1.0 - max(dot(N, V), 0.0), 3.4);

                    vec3 lit = baseCol * (vec3(0.020, 0.026, 0.046) + diff * 1.15);
                    lit += vec3(0.95, 0.45, 0.18) * terminator * 0.24;
                    if (uAccent.r > 0.5 && ndl < 0.10) {
                        float cities = smoothstep(0.66, 0.92, sin(vLocalPos.x * 26.0 + swirl) * cos(vLocalPos.z * 26.0) * sin(vLocalPos.y * 18.0));
                        lit += vec3(1.0, 0.72, 0.28) * cities * smoothstep(0.10, -0.25, ndl) * 0.95;
                    }
                    lit += mix(uNebula, vec3(0.32, 0.72, 1.0), 0.62) * rim * (0.45 + 0.55 * max(ndl + 0.3, 0.0));
                    fragColor = vec4(lit, uAlpha);
                    return;
                }

                // MatType 0 (Metallic Aerospace Starships), MatType 3 (Citadels / Stargates),
                // MatType 4 (Docked Starship), MatType 5 (Dockyard Hangar Architecture)
                float panelShade = 1.0;
                float pHash = 0.5;
                float panelHeight = 0.0;
                float metallic = 0.74;
                if (uMatType == 5) {
                    // Large-scale architectural hangar plating (matte industrial steel/concrete, zero micro-noise aliasing)
                    vec3 hScale = vec3(0.32, 0.42, 0.32);
                    vec3 hCell = floor(vLocalPos * hScale);
                    pHash = fract(sin(dot(hCell, vec3(12.9898, 78.233, 45.164))) * 43758.5453);
                    vec3 hFrac = abs(fract(vLocalPos * hScale) - 0.5);
                    float hSeam = smoothstep(0.465, 0.496, max(hFrac.x, max(hFrac.y, hFrac.z)));
                    panelHeight = (1.0 - hSeam) * (0.5 + 0.5 * pHash);
                    panelShade = mix(0.90, 1.10, pHash) * (1.0 - hSeam * 0.22);
                    metallic = 0.22;
                    N = perturbNormal(N, vWorldPos, panelHeight, 0.05);
                } else if (uMatType == 3) {
                    vec3 pScale = vec3(7.0, 18.0, 7.0);
                    vec3 pCell = floor(vLocalPos * pScale);
                    pHash = fract(sin(dot(pCell, vec3(12.9898, 78.233, 45.164))) * 43758.5453);
                    vec3 pFrac = abs(fract(vLocalPos * pScale) - 0.5);
                    float seam = smoothstep(0.45, 0.495, max(pFrac.x, max(pFrac.y, pFrac.z)));
                    panelHeight = (1.0 - seam) * (0.5 + 0.5 * pHash);
                    panelShade = mix(0.84, 1.08, pHash) * (1.0 - seam * 0.26);
                    metallic = 0.68;
                    N = perturbNormal(N, vWorldPos, panelHeight, 0.12);
                } else {
                    // Multi-scale machined aerospace hull plating: macro armor plates + staggered sub-panels + micro-fasteners + brushed titanium
                    vec3 macroScale = vec3(3.4, 4.2, 2.4);
                    vec3 mCell = floor(vLocalPos * macroScale);
                    float mHash = fract(sin(dot(mCell, vec3(19.19, 73.13, 37.71))) * 43758.5453);
                    vec3 mFrac = abs(fract(vLocalPos * macroScale) - 0.5);
                    float mSeam = smoothstep(0.455, 0.494, max(mFrac.z, max(mFrac.x * 0.96, mFrac.y * 0.90)));

                    // Staggered secondary sub-panel grid for fine mechanical greeble breakup
                    vec3 subPos = vLocalPos * vec3(10.5, 12.0, 7.8) + vec3(mHash * 2.7, 0.0, mHash * 1.9);
                    vec3 sCell = floor(subPos);
                    float sHash = fract(sin(dot(sCell, vec3(41.7, 17.3, 89.1))) * 43758.5453);
                    vec3 sFrac = abs(fract(subPos) - 0.5);
                    float sSeam = smoothstep(0.450, 0.495, max(sFrac.z, sFrac.x * 0.95));

                    // Micro-rivets / recessed fastener dots near sub-panel corners + brushed titanium anisotropy
                    float rivetMask = smoothstep(0.38, 0.44, sFrac.x) * smoothstep(0.38, 0.44, sFrac.z) * (1.0 - sSeam);
                    float brushed = 0.95 + 0.05 * sin(vLocalPos.z * 58.0 + vLocalPos.x * 22.0 + mHash * 6.28);

                    pHash = mix(mHash, sHash, 0.42);
                    float combinedSeam = max(mSeam, sSeam * 0.65);
                    panelHeight = (1.0 - combinedSeam) * (0.55 + 0.30 * mHash + 0.15 * sHash) - rivetMask * 0.22;
                    float plateAO = 1.0 - mSeam * 0.34 - sSeam * 0.18 - rivetMask * 0.14;
                    panelShade = mix(0.80, 1.14, pHash) * brushed * plateAO;
                    metallic = mix(0.70, 0.86, mHash);
                    N = perturbNormal(N, vWorldPos, panelHeight, 0.24);
                }
                baseCol *= panelShade;

                float ndl = max(dot(N, L), 0.0);
                float ndv = max(dot(N, V), 0.0);
                float rimFill = max(dot(N, rimFillDir), 0.0) * 0.06;
                float rough = (uMatType == 5) ? mix(0.58, 0.76, pHash) : mix(0.20, 0.46, pHash);
                vec3 F0 = mix(vec3(0.04), baseCol, metallic);
                vec3 F = fresnelSchlick(max(dot(H, V), 0.0), F0);
                float D = ggxSpec(N, H, rough);
                float G = geometrySmith(N, V, L, rough);
                vec3 kD = (1.0 - F) * (1.0 - metallic);

                // Physically based roughness-aware Deep-Space IBL
                vec3 R = reflect(-V, N);
                vec3 F_ibl = fresnelSchlickRoughness(ndv, F0, rough);
                vec3 envCol = sampleSpaceIBL(R, L, uNebula, rough);
                float brdfScale = 1.0 - rough * 0.58;

                float shipBoost = (uMatType == 5) ? 4.2 : ((uMatType == 4) ? 3.2 : (uMatType == 0 ? 1.0 : 0.45));
                vec3 ambient = (vec3(0.055, 0.065, 0.085) + uNebula * 0.18) * shipBoost * (0.78 + 0.22 * N.y);
                float hangarKey = (uMatType == 4 || uMatType == 5) ? (max(dot(N, normalize(vec3(-0.35, 0.65, 0.65))), 0.0) * 0.55) : 0.0;
                vec3 hangarFill = vec3(0.0);
                if (uMatType == 5) {
                    // Overhead industrial bay lights + side wall fill + deck bounce
                    float overhead = max(dot(N, vec3(0.0, 1.0, 0.0)), 0.0) * 0.45;
                    float wallFillA = max(dot(N, normalize(vec3(0.75, 0.35, 0.55))), 0.0) * 0.38;
                    float wallFillB = max(dot(N, normalize(vec3(-0.75, 0.25, -0.55))), 0.0) * 0.32;
                    float deckBounce = max(dot(N, vec3(0.0, -1.0, 0.0)), 0.0) * 0.28;
                    hangarFill = vec3(1.00, 0.94, 0.84) * overhead
                               + vec3(0.76, 0.86, 1.00) * (wallFillA + wallFillB)
                               + vec3(0.95, 0.80, 0.48) * deckBounce;
                }
                float shadowVis = (uMatType == 4 || uMatType == 5) ? 1.0 : sampleShadowMap(vLightSpacePos, normalize(vNorm), L);
                vec3 lit = baseCol * kD * (ambient + (ndl * shadowVis + hangarKey) * vec3(1.05, 0.98, 0.90) + hangarFill + rimFill * mix(uNebula, vec3(0.28, 0.56, 0.92), 0.5));
                vec3 directSpec = (D * G * F) / max(4.0 * ndv * ndl, 0.001);
                lit += directSpec * ndl * shadowVis * vec3(1.05, 0.98, 0.90) * 0.68;
                lit += F_ibl * envCol * brdfScale * (uMatType == 4 ? 0.92 : (uMatType == 0 ? 0.72 : 0.38));
                lit += evalPointLights(N, V, vWorldPos, baseCol, metallic, rough);

                // Fine architectural micro-window strips along central Citadel decks (giant sense of scale)
                float radialR = length(vLocalPos.xz);
                if (uMatType == 3 && vEmissive < 0.1 && abs(N.y) < 0.50 && radialR < 0.72 && vLocalPos.y > -0.75 && vLocalPos.y < 0.95) {
                    float bandY = abs(fract(vLocalPos.y * 42.0) - 0.5);
                    float angCoord = atan(vLocalPos.z, vLocalPos.x) * 14.0;
                    float winU = fract(angCoord);
                    float wHash = fract(sin(floor(angCoord) * 41.0 + floor(vLocalPos.y * 42.0) * 97.0) * 43758.5);
                    if (bandY < 0.13 && winU > 0.24 && winU < 0.76 && wHash > 0.52) {
                        vec3 winCol = (wHash > 0.80) ? vec3(0.28, 0.90, 1.0) : vec3(1.0, 0.74, 0.32);
                        lit += winCol * 0.95;
                    }
                }

                // HDR Emissive elements (bridge slits, nav lights, hangar apertures, engine cores)
                lit += vColor * vEmissive * 1.65;
                lit += vec3(1.6, 0.55, 0.20) * uHitFlash;
                lit = applySpaceHaze(lit, V, L, camDist);

                fragColor = vec4(lit, uAlpha);
            }
        """

        private const val FX_VERT = """#version 300 es
            in vec3 aPos;
            in vec3 aNorm;
            uniform mat4 uMvp;
            uniform mat4 uModel;
            out vec3 vLocalPos;
            out vec3 vNorm;
            out vec3 vWorldPos;
            void main() {
                vLocalPos = aPos;
                vec4 wp = uModel * vec4(aPos, 1.0);
                vWorldPos = wp.xyz;
                vNorm = normalize(mat3(uModel) * aNorm);
                gl_Position = uMvp * vec4(aPos, 1.0);
            }
        """

        private const val FX_FRAG = """#version 300 es
            precision highp float;
            in vec3 vLocalPos;
            in vec3 vNorm;
            in vec3 vWorldPos;
            uniform vec4 uColor;
            uniform int uMode;
            uniform float uTime;
            uniform vec3 uEye;
            uniform vec3 uSunDir;
            uniform vec3 uPlanetCenter;
            uniform float uPlanetRadius;
            out vec4 fragColor;

            float hexDist(vec2 p) {
                p = abs(p);
                return max(dot(p, normalize(vec2(1.0, 1.73205))), p.x);
            }

            void main() {
                vec3 N = normalize(vNorm);
                vec3 V = normalize(uEye - vWorldPos);
                float ndv = abs(dot(N, V));
                float fresnel = pow(1.0 - ndv, 2.5);

                if (uMode == 1) {
                    // Rayleigh Planet Atmosphere Rim Halo (brighter on sun-lit crescent)
                    float sunSide = smoothstep(-0.35, 0.65, dot(N, normalize(uSunDir)));
                    vec3 rimCol = mix(uColor.rgb, vec3(0.55, 0.85, 1.0), sunSide * 0.45);
                    fragColor = vec4(rimCol, uColor.a * fresnel * (0.35 + 1.35 * sunSide));
                    return;
                }
                if (uMode == 2) {
                    // Stargate swirling hyperspace plasma vortex
                    float r = length(vLocalPos.xy);
                    float a = atan(vLocalPos.y, vLocalPos.x);
                    float swirl = 0.55 + 0.45 * sin(a * 6.0 + r * 10.0 - uTime * 4.8);
                    float swirl2 = 0.5 + 0.5 * cos(a * 11.0 - r * 7.0 + uTime * 3.2);
                    float edge = smoothstep(1.0, 0.62, r) * (0.28 + 0.72 * r);
                    vec3 c = mix(uColor.rgb, vec3(1.0, 0.94, 0.78), smoothstep(0.45, 0.0, r) * swirl2);
                    fragColor = vec4(c * 1.25, uColor.a * (0.7 * swirl + 0.3 * swirl2) * edge);
                    return;
                }
                if (uMode == 3) {
                    // Scan Dome / Grid Sphere
                    float latGrid = pow(abs(sin(vLocalPos.y * 16.0 - uTime * 2.5)), 8.0);
                    float lonGrid = pow(abs(sin(atan(vLocalPos.z, vLocalPos.x) * 10.0 + uTime)), 8.0);
                    float intensity = fresnel * 0.85 + (latGrid + lonGrid) * 0.25;
                    fragColor = vec4(uColor.rgb, uColor.a * clamp(intensity, 0.04, 1.0));
                    return;
                }
                if (uMode == 4) {
                    // Planetary Ring Disk with fine radial ringlets & analytical planet shadow
                    float r = length(vLocalPos.xz);
                    float ringlet = 0.75 + 0.25 * sin(r * 68.0) * cos(r * 23.0);
                    vec3 toFrag = vWorldPos - uPlanetCenter;
                    vec3 L = normalize(uSunDir);
                    float proj = dot(toFrag, L);
                    float perpDist = length(toFrag - L * proj);
                    float shadow = (proj < 0.0) ? smoothstep(uPlanetRadius * 0.90, uPlanetRadius * 1.05, perpDist) : 1.0;
                    fragColor = vec4(uColor.rgb * ringlet * (0.12 + 0.88 * shadow), uColor.a * (0.25 + 0.75 * shadow));
                    return;
                }
                if (uMode == 7) {
                    // Conformal Ship Power-Grid Micro-Hex Electrical Shield: fine detailed electrical mesh with surging current arcs
                    vec3 an = abs(N);
                    vec2 uv = (an.y >= an.x && an.y >= an.z) ? vLocalPos.xz * 9.5
                            : (an.x >= an.y && an.x >= an.z) ? vLocalPos.zy * 9.5
                            : vLocalPos.xy * 9.5;
                    vec2 r = vec2(1.0, 1.73205);
                    vec2 h = r * 0.5;
                    vec2 a = mod(uv, r) - h;
                    vec2 b = mod(uv - h, r) - h;
                    vec2 gv = dot(a, a) < dot(b, b) ? a : b;
                    float d = hexDist(gv);
                    float meshLine = smoothstep(0.43, 0.485, d);
                    float nodeDot = smoothstep(0.47, 0.496, d);
                    float flowWave = pow(0.5 + 0.5 * sin(vLocalPos.z * 6.5 - uTime * 4.2 + vLocalPos.x * 3.1), 5.0);
                    float sparkWave = pow(0.5 + 0.5 * sin(vLocalPos.z * 11.0 - uTime * 6.8 + vLocalPos.x * 7.4 + vLocalPos.y * 5.2), 10.0);
                    vec3 innerBlue = vec3(0.24, 0.72, 1.00);
                    vec3 meshDarkBlue = vec3(0.06, 0.28, 0.82);
                    vec3 pulseCyan = vec3(0.82, 0.98, 1.00);
                    vec3 col = mix(innerBlue * 0.72, meshDarkBlue, meshLine);
                    col = mix(col, pulseCyan, meshLine * flowWave * 0.78 + nodeDot * sparkWave * 0.98);
                    col += vec3(0.14, 0.45, 0.85) * fresnel * 0.55;
                    fragColor = vec4(col, uColor.a * (0.55 + meshLine * 0.45 + fresnel * 0.25));
                    return;
                }
                if (uMode == 5) {
                    // Hexagonal Energy Shield / Interdiction Bubble Shell
                    vec2 uv = vec2(atan(vLocalPos.z, vLocalPos.x) * 3.8, vLocalPos.y * 6.0);
                    vec2 r = vec2(1.0, 1.73205);
                    vec2 h = r * 0.5;
                    vec2 a = mod(uv, r) - h;
                    vec2 b = mod(uv - h, r) - h;
                    vec2 gv = dot(a, a) < dot(b, b) ? a : b;
                    float hexEdge = smoothstep(0.40, 0.49, hexDist(gv));
                    float ripple = 0.65 + 0.35 * sin(vLocalPos.y * 10.0 - uTime * 3.6);
                    float intensity = fresnel * 0.85 + hexEdge * (0.20 + 0.55 * fresnel) * ripple;
                    fragColor = vec4(uColor.rgb * 1.25, uColor.a * clamp(intensity, 0.02, 1.0));
                    return;
                }
                if (uMode == 6) {
                    // Volumetric Plasma Thruster Plume (z: 0 = nozzle, -1 = tail; cubic tail dissolve + radial softness)
                    float axial = smoothstep(-0.96, -0.04, vLocalPos.z);
                    float tipFade = axial * axial * axial;
                    float edgeSoft = pow(clamp(abs(dot(N, V)), 0.0, 1.0), 1.45);
                    float hotCore = smoothstep(-0.55, 0.0, vLocalPos.z);
                    float pulse = 0.86 + 0.14 * sin(vLocalPos.z * 28.0 + uTime * 36.0);
                    vec3 col = mix(uColor.rgb, vec3(0.96, 0.98, 1.0), hotCore * 0.78);
                    fragColor = vec4(col * (1.45 + hotCore * 0.65), uColor.a * tipFade * edgeSoft * pulse);
                    return;
                }
                fragColor = uColor;
            }
        """

        private const val BEAM_VERT = """#version 300 es
            in vec3 aPos;
            in vec2 aUv;
            uniform mat4 uMvp;
            out vec2 vUv;
            void main() {
                vUv = aUv;
                gl_Position = uMvp * vec4(aPos, 1.0);
            }
        """

        private const val BEAM_FRAG = """#version 300 es
            precision mediump float;
            in vec2 vUv;
            uniform vec3 uColor;
            uniform float uTime;
            out vec4 fragColor;
            void main() {
                float distFromCenter = abs(vUv.y - 0.5) * 2.0;
                float core = exp(-distFromCenter * 5.2);
                float halo = exp(-distFromCenter * 2.0) * 0.68;
                float pulse = 0.80 + 0.20 * sin(vUv.x * 28.0 - uTime * 20.0);
                float endFlare = exp(-vUv.x * 18.0) * 0.45 + exp(-(1.0 - vUv.x) * 14.0) * 0.55;
                vec3 col = mix(uColor, vec3(1.0), core * 0.85) * 1.35;
                fragColor = vec4(col, clamp((core + halo) * pulse + endFlare * (1.0 - distFromCenter), 0.0, 1.0));
            }
        """

        private const val LINE_VERT = """#version 300 es
            in vec3 aPos;
            uniform mat4 uMvp;
            void main() {
                gl_Position = uMvp * vec4(aPos, 1.0);
                gl_PointSize = 4.2;
            }
        """

        private const val LINE_FRAG = """#version 300 es
            precision mediump float;
            uniform vec4 uColor;
            uniform int uIsPoint;
            out vec4 fragColor;
            void main() {
                if (uIsPoint == 1) {
                    vec2 p = gl_PointCoord - 0.5;
                    float r = length(p) * 2.0;
                    float soft = exp(-r * r * 3.8);
                    fragColor = vec4(uColor.rgb, uColor.a * soft);
                    return;
                }
                fragColor = uColor;
            }
        """

        private const val POST_VERT = """#version 300 es
            in vec2 aPos;
            out vec2 vUv;
            void main() {
                vUv = aPos * 0.5 + 0.5;
                gl_Position = vec4(aPos, 0.0, 1.0);
            }
        """

        private const val BLOOM_EXTRACT_FRAG = """#version 300 es
            precision highp float;
            in vec2 vUv;
            uniform sampler2D uTex;
            out vec4 fragColor;
            void main() {
                vec3 c = texture(uTex, vUv).rgb;
                float luma = dot(c, vec3(0.2126, 0.7152, 0.0722));
                float soft = smoothstep(0.68, 1.25, luma);
                fragColor = vec4(c * soft, 1.0);
            }
        """

        private const val BLUR_FRAG = """#version 300 es
            precision mediump float;
            in vec2 vUv;
            uniform sampler2D uTex;
            uniform vec2 uDir;
            out vec4 fragColor;
            void main() {
                vec3 sum = texture(uTex, vUv).rgb * 0.227027;
                sum += texture(uTex, vUv + uDir * 1.3846).rgb * 0.316216;
                sum += texture(uTex, vUv - uDir * 1.3846).rgb * 0.316216;
                sum += texture(uTex, vUv + uDir * 3.2308).rgb * 0.070270;
                sum += texture(uTex, vUv - uDir * 3.2308).rgb * 0.070270;
                fragColor = vec4(sum, 1.0);
            }
        """

        private const val COMPOSITE_FRAG = """#version 300 es
            precision highp float;
            in vec2 vUv;
            uniform sampler2D uScene;
            uniform sampler2D uBloom;
            uniform sampler2D uDepth;

            uniform int uQuality;
            uniform float uTime;
            uniform float uWarpFactor;
            uniform vec2 uTexelSize;
            uniform float uNear;
            uniform float uFar;
            uniform float uFocusDist;

            uniform float uBloomIntensity;
            uniform float uChromaticIntensity;
            uniform float uVignetteIntensity;
            uniform float uFilmGrainIntensity;
            uniform float uColorGradingIntensity;
            uniform int uColorGradingPreset;
            uniform float uSsaoIntensity;
            uniform float uLensFlareIntensity;
            uniform float uDofIntensity;
            uniform float uGodRaysIntensity;
            uniform vec2 uSunScreenPos;
            uniform float uSunVisible;

            out vec4 fragColor;

            float linearizeDepth(float d) {
                float z = d * 2.0 - 1.0;
                return (2.0 * uNear * uFar) / max(uFar + uNear - z * (uFar - uNear), 0.0001);
            }

            float hash12(vec2 p) {
                vec3 p3 = fract(vec3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return fract((p3.x + p3.y) * p3.z);
            }

            vec3 acesFilmic(vec3 x) {
                float a = 2.51;
                float b = 0.03;
                float c = 2.43;
                float d = 0.59;
                float e = 0.14;
                return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
            }

            vec3 applyColorGrading(vec3 col, int preset, float intensity) {
                float luma = dot(col, vec3(0.2126, 0.7152, 0.0722));
                vec3 graded = col;
                if (preset == 0) {
                    vec3 shadowTint = vec3(0.84, 0.93, 1.12);
                    vec3 highlightTint = vec3(1.10, 0.97, 0.86);
                    graded *= mix(shadowTint, highlightTint, smoothstep(0.15, 0.85, luma));
                    graded = mix(vec3(luma), graded, 1.12);
                    graded = pow(max(graded, vec3(0.0)), vec3(1.04));
                } else if (preset == 1) {
                    vec3 shadowTint = vec3(0.76, 0.90, 1.18);
                    vec3 highlightTint = vec3(0.95, 1.03, 1.10);
                    graded *= mix(shadowTint, highlightTint, smoothstep(0.15, 0.85, luma));
                    graded = mix(vec3(luma), graded, 1.08);
                } else if (preset == 2) {
                    vec3 shadowTint = vec3(0.96, 0.88, 0.82);
                    vec3 highlightTint = vec3(1.18, 1.02, 0.78);
                    graded *= mix(shadowTint, highlightTint, smoothstep(0.12, 0.82, luma));
                    graded = mix(vec3(luma), graded, 1.14);
                } else if (preset == 3) {
                    vec3 shadowTint = vec3(1.06, 0.84, 1.18);
                    vec3 highlightTint = vec3(0.86, 1.08, 1.16);
                    graded *= mix(shadowTint, highlightTint, smoothstep(0.18, 0.85, luma));
                    graded = mix(vec3(luma), graded, 1.22);
                }
                return clamp(mix(col, graded, intensity), 0.0, 1.0);
            }

            void main() {
                vec2 center = vUv - 0.5;
                float dist = length(center);
                float rawDepth = texture(uDepth, vUv).r;
                float linDepth = linearizeDepth(rawDepth);

                // 1) Base scene + Chromatic Aberration
                vec3 scene;
                float caAmount = uChromaticIntensity * 0.0055 * smoothstep(0.10, 0.75, dist) + uWarpFactor * 0.016;
                if (caAmount > 0.0001) {
                    vec2 ca = center * caAmount;
                    scene.r = texture(uScene, clamp(vUv + ca, 0.001, 0.999)).r;
                    scene.g = texture(uScene, vUv).g;
                    scene.b = texture(uScene, clamp(vUv - ca, 0.001, 0.999)).b;
                } else {
                    scene = texture(uScene, vUv).rgb;
                }

                // 2) Depth of Field
                if (uDofIntensity > 0.001 && uQuality > 0) {
                    float focusDist = max(uFocusDist, 2.0);
                    float coc = clamp(abs(linDepth - focusDist) / (focusDist * 2.8 + 18.0), 0.0, 1.0);
                    if (rawDepth > 0.9995) coc *= 0.45;
                    float radius = coc * uDofIntensity * 5.0;
                    if (radius > 0.35) {
                        int taps = (uQuality >= 4) ? 12 : (uQuality == 3 ? 8 : 6);
                        vec3 acc = scene;
                        float wSum = 1.0;
                        float angle = hash12(gl_FragCoord.xy) * 6.28318;
                        for (int i = 1; i <= 12; i++) {
                            if (i > taps) break;
                            float r = sqrt(float(i) / float(taps)) * radius;
                            angle += 2.3999632;
                            vec2 off = vec2(cos(angle), sin(angle)) * uTexelSize * r;
                            acc += texture(uScene, clamp(vUv + off, 0.001, 0.999)).rgb;
                            wSum += 1.0;
                        }
                        scene = acc / wSum;
                    }
                }

                // 3) SSAO + 1-Bounce SSGI (Contact Shadows + Colored Bounce Light on 3D geometry; skip skybox)
                if (uSsaoIntensity > 0.001 && uQuality > 0 && rawDepth < 0.9994) {
                    int taps = (uQuality >= 4) ? 12 : (uQuality == 3 ? 8 : (uQuality == 2 ? 6 : 4));
                    float occ = 0.0;
                    vec3 giBounce = vec3(0.0);
                    float giWeight = 0.0;
                    float radiusPx = clamp(200.0 / max(linDepth, 4.0), 3.0, 20.0);
                    float rot = hash12(gl_FragCoord.xy) * 6.28318;
                    float bias = max(0.08, linDepth * 0.015);
                    float range = max(2.0, linDepth * 0.14);
                    float giRange = max(8.0, linDepth * 0.35);
                    for (int i = 0; i < 12; i++) {
                        if (i >= taps) break;
                        float a = rot + float(i) * (6.28318 / float(taps));
                        float rFrac = 0.35 + 0.65 * fract(float(i) * 0.6180339);
                        float r = rFrac * radiusPx;
                        vec2 suv = clamp(vUv + vec2(cos(a), sin(a)) * uTexelSize * r, 0.001, 0.999);
                        float sRaw = texture(uDepth, suv).r;
                        float sDepth = linearizeDepth(sRaw);
                        float diff = linDepth - sDepth;
                        if (diff > bias && diff < range) {
                            occ += smoothstep(range, bias, diff);
                        }
                        if (sRaw < 0.9994 && abs(diff) < giRange) {
                            vec3 sCol = texture(uScene, suv).rgb;
                            float sLuma = dot(sCol, vec3(0.2126, 0.7152, 0.0722));
                            if (sLuma > 0.45) {
                                float w = (1.0 - rFrac * 0.65) * (1.0 - abs(diff) / giRange);
                                giBounce += min(sCol, vec3(4.0)) * w;
                                giWeight += w;
                            }
                        }
                    }
                    float ao = 1.0 - clamp((occ / float(taps)) * uSsaoIntensity * 1.45, 0.0, 0.78);
                    scene *= ao;
                    if (giWeight > 0.001) {
                        float giStrength = clamp(uSsaoIntensity * 0.22, 0.0, 0.32);
                        scene += (giBounce / float(taps)) * giStrength;
                    }
                }

                // 5) HDR Bloom
                vec3 bloom = texture(uBloom, vUv).rgb;
                vec3 hdr = max(scene, vec3(0.0)) + max(bloom, vec3(0.0)) * uBloomIntensity;

                // 6) God Rays
                if (uGodRaysIntensity > 0.001 && uSunVisible > 0.001 && uQuality > 0) {
                    int steps = (uQuality >= 4) ? 28 : (uQuality == 3 ? 20 : (uQuality == 2 ? 14 : 10));
                    vec2 delta = (uSunScreenPos - vUv) * (0.90 / float(steps));
                    vec2 rayUv = vUv;
                    float decay = 0.93;
                    float illum = 1.0;
                    vec3 shaft = vec3(0.0);
                    for (int i = 0; i < 28; i++) {
                        if (i >= steps) break;
                        rayUv += delta;
                        if (rayUv.x < 0.0 || rayUv.x > 1.0 || rayUv.y < 0.0 || rayUv.y > 1.0) break;
                        float d = texture(uDepth, rayUv).r;
                        if (d > 0.999) {
                            shaft += texture(uBloom, rayUv).rgb * illum;
                        }
                        illum *= decay;
                    }
                    float sunDist = length(vUv - uSunScreenPos);
                    float falloff = exp(-sunDist * 1.35);
                    hdr += (shaft / float(steps)) * vec3(1.0, 0.78, 0.52) * uGodRaysIntensity * uSunVisible * falloff * 1.85;
                }

                // 7) Lens Flare
                if (uLensFlareIntensity > 0.001 && uQuality > 0) {
                    vec3 flare = vec3(0.0);
                    vec2 ghostVec = (vec2(0.5) - vUv) * 0.42;
                    for (int g = 1; g <= 3; g++) {
                        vec2 guv = vUv + ghostVec * float(g);
                        if (guv.x > 0.0 && guv.x < 1.0 && guv.y > 0.0 && guv.y < 1.0) {
                            float w = pow(max(0.0, 1.0 - length(guv - 0.5) * 1.6), 2.5);
                            vec3 gs = texture(uBloom, guv).rgb;
                            vec3 tint = (g == 1) ? vec3(0.45, 0.75, 1.0) : (g == 2 ? vec3(1.0, 0.65, 0.30) : vec3(0.70, 0.55, 1.0));
                            flare += gs * tint * w * 0.24;
                        }
                    }
                    if (uSunVisible > 0.001) {
                        vec2 dSun = vUv - uSunScreenPos;
                        float hStreak = exp(-abs(dSun.y) * 95.0) * exp(-abs(dSun.x) * 3.8);
                        float halo = exp(-abs(length(vUv - (vec2(1.0) - uSunScreenPos)) - 0.16) * 28.0) * 0.35;
                        flare += (vec3(1.0, 0.68, 0.32) * hStreak * 0.95 + vec3(0.35, 0.72, 1.0) * halo) * uSunVisible;
                    }
                    hdr += flare * uLensFlareIntensity;
                }

                // 8) ACES Filmic Tone Mapping + Color Grading
                vec3 mapped = acesFilmic(hdr * 1.05);
                if (uColorGradingIntensity > 0.001 && uColorGradingPreset != 4) {
                    mapped = applyColorGrading(mapped, uColorGradingPreset, uColorGradingIntensity);
                }

                // 9) Vignette + Animated Film Grain
                if (uVignetteIntensity > 0.001) {
                    float vig = smoothstep(0.95, 0.25, dist);
                    mapped *= mix(1.0 - uVignetteIntensity * 0.68, 1.0, vig);
                }

                if (uFilmGrainIntensity > 0.001) {
                    float g = hash12(gl_FragCoord.xy + fract(uTime * 17.31) * 400.0) - 0.5;
                    float luma = dot(mapped, vec3(0.2126, 0.7152, 0.0722));
                    float grainMask = 1.0 - smoothstep(0.65, 1.0, luma) * 0.6;
                    mapped += g * uFilmGrainIntensity * 0.085 * grainMask;
                } else {
                    float dither = hash12(gl_FragCoord.xy) - 0.5;
                    mapped += dither / 255.0;
                }

                fragColor = vec4(clamp(mapped, 0.0, 1.0), 1.0);
            }
        """
    }
}
