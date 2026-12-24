package com.voidforge.game.render

import android.annotation.SuppressLint
import android.content.Context
import android.opengl.GLSurfaceView
import android.view.GestureDetector
import android.view.InputDevice
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import com.voidforge.game.model.GameState
import javax.microedition.khronos.egl.EGL10
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.egl.EGLDisplay
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.pow

@SuppressLint("ViewConstructor")
class SpaceSurfaceView(
    context: Context,
    stateProvider: () -> GameState,
    private val onTapEntity: (String) -> Unit
) : GLSurfaceView(context) {

    val spaceRenderer = SpaceGLRenderer(stateProvider, context.assets)

    private var prevX = 0f
    private var prevY = 0f
    private var downTimeMs = 0L
    private var isWheelSwipeGesture = false
    private var lastScrollEventMs = 0L
    private var isScaling = false

    private val scaleDetector = ScaleGestureDetector(
        context,
        object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
            override fun onScaleBegin(detector: ScaleGestureDetector): Boolean {
                isScaling = true
                return true
            }

            override fun onScale(detector: ScaleGestureDetector): Boolean {
                zoomCameraByFactor(detector.scaleFactor)
                return true
            }

            override fun onScaleEnd(detector: ScaleGestureDetector) {
                isScaling = false
            }
        }
    )

    private val gestureDetector = GestureDetector(
        context,
        object : GestureDetector.SimpleOnGestureListener() {
            override fun onDoubleTap(e: MotionEvent): Boolean {
                spaceRenderer.resetCamera()
                return true
            }

            override fun onSingleTapConfirmed(e: MotionEvent): Boolean {
                val hit = spaceRenderer.projectedEntities
                    .filter { it.inFront }
                    .minByOrNull { hypot(it.screenX - e.x, it.screenY - e.y) }
                if (hit != null && hypot(hit.screenX - e.x, hit.screenY - e.y) < 92f) {
                    onTapEntity(hit.id)
                    return true
                }
                return false
            }
        }
    )

    init {
        setEGLContextClientVersion(3)
        setEGLConfigChooser(MsaaConfigChooser())
        setRenderer(spaceRenderer)
        renderMode = RENDERMODE_CONTINUOUSLY
        isFocusable = true
        isFocusableInTouchMode = true
    }

    fun zoomCameraByStep(vScroll: Float) {
        // vScroll > 0: Scroll Up -> Zoom IN (reduce camera distance targetDist)
        // vScroll < 0: Scroll Down -> Zoom OUT (increase camera distance targetDist)
        if (vScroll == 0f) return
        val factor = 0.86.pow(vScroll.toDouble()).toFloat()
        spaceRenderer.targetDist = (spaceRenderer.targetDist * factor).coerceIn(4.5f, 48.0f)
    }

    fun zoomCameraByFactor(factor: Float) {
        if (factor > 0f) {
            spaceRenderer.targetDist = (spaceRenderer.targetDist / factor).coerceIn(4.5f, 48.0f)
        }
    }

    override fun onGenericMotionEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_SCROLL) {
            val vScroll = event.getAxisValue(MotionEvent.AXIS_VSCROLL)
            if (vScroll != 0f) {
                lastScrollEventMs = System.currentTimeMillis()
                zoomCameraByStep(vScroll)
                return true
            }
        }
        return super.onGenericMotionEvent(event)
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        val now = System.currentTimeMillis()
        val vScroll = event.getAxisValue(MotionEvent.AXIS_VSCROLL)
        if (vScroll != 0f) {
            lastScrollEventMs = now
            zoomCameraByStep(vScroll)
            return true
        }

        if (event.actionMasked == MotionEvent.ACTION_SCROLL) {
            lastScrollEventMs = now
            val v = event.getAxisValue(MotionEvent.AXIS_VSCROLL)
            zoomCameraByStep(if (v != 0f) v else 1.0f)
            return true
        }

        // Ignore synthetic touch events emitted immediately after a real mouse scroll event
        if (now - lastScrollEventMs < 150L) {
            return true
        }

        scaleDetector.onTouchEvent(event)
        gestureDetector.onTouchEvent(event)

        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                prevX = event.x
                prevY = event.y
                downTimeMs = now
                isWheelSwipeGesture = false
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                isWheelSwipeGesture = false
            }
            MotionEvent.ACTION_MOVE -> {
                if (!isScaling && event.pointerCount == 1) {
                    val dx = event.x - prevX
                    val dy = event.y - prevY
                    val dt = now - downTimeMs

                    // Detect emulator/desktop mouse wheel strokes:
                    // 1. Mouse tool with no button held down (buttonState == 0)
                    // 2. Or a fast vertical burst (dt < 120ms, abs(dy) > 10f, abs(dx) < 8f)
                    // Once latched, ALL remaining MOVE events in this gesture ONLY zoom and never tilt pitch.
                    val isUnpressedMouseWheel = event.getToolType(0) == MotionEvent.TOOL_TYPE_MOUSE && event.buttonState == 0
                    if (!isWheelSwipeGesture && (isUnpressedMouseWheel || (dt < 120L && abs(dy) > 10f && abs(dx) < 8f))) {
                        isWheelSwipeGesture = true
                    }

                    if (isWheelSwipeGesture) {
                        if (abs(dy) > 1f) {
                            val wheelStep = (-dy / 40f).coerceIn(-1.6f, 1.6f)
                            zoomCameraByStep(wheelStep)
                        }
                        prevX = event.x
                        prevY = event.y
                        return true
                    }

                    spaceRenderer.targetYaw -= dx * 0.0065f
                    spaceRenderer.targetPitch = (spaceRenderer.targetPitch + dy * 0.0055f).coerceIn(-1.15f, 1.25f)
                    prevX = event.x
                    prevY = event.y
                }
            }
        }
        return true
    }

    private class MsaaConfigChooser : EGLConfigChooser {
        override fun chooseConfig(egl: EGL10, display: EGLDisplay): EGLConfig {
            val attempts = listOf(
                // Battery-friendly 2x MSAA RGBA8888 + 24-bit depth
                intArrayOf(
                    EGL10.EGL_RED_SIZE, 8, EGL10.EGL_GREEN_SIZE, 8, EGL10.EGL_BLUE_SIZE, 8, EGL10.EGL_ALPHA_SIZE, 8,
                    EGL10.EGL_DEPTH_SIZE, 24, EGL10.EGL_RENDERABLE_TYPE, 0x0040,
                    EGL10.EGL_SAMPLE_BUFFERS, 1, EGL10.EGL_SAMPLES, 2,
                    EGL10.EGL_NONE
                ),
                // 2x MSAA 16-bit depth fallback
                intArrayOf(
                    EGL10.EGL_RED_SIZE, 8, EGL10.EGL_GREEN_SIZE, 8, EGL10.EGL_BLUE_SIZE, 8, EGL10.EGL_ALPHA_SIZE, 8,
                    EGL10.EGL_DEPTH_SIZE, 16, EGL10.EGL_RENDERABLE_TYPE, 0x0040,
                    EGL10.EGL_SAMPLE_BUFFERS, 1, EGL10.EGL_SAMPLES, 2,
                    EGL10.EGL_NONE
                ),
                // Standard RGBA8888 fallback
                intArrayOf(
                    EGL10.EGL_RED_SIZE, 8, EGL10.EGL_GREEN_SIZE, 8, EGL10.EGL_BLUE_SIZE, 8, EGL10.EGL_ALPHA_SIZE, 8,
                    EGL10.EGL_DEPTH_SIZE, 16, EGL10.EGL_RENDERABLE_TYPE, 0x0040,
                    EGL10.EGL_NONE
                )
            )
            val numConfig = IntArray(1)
            for (spec in attempts) {
                if (egl.eglChooseConfig(display, spec, null, 0, numConfig) && numConfig[0] > 0) {
                    val configs = arrayOfNulls<EGLConfig>(numConfig[0])
                    if (egl.eglChooseConfig(display, spec, configs, numConfig[0], numConfig)) {
                        configs[0]?.let { return it }
                    }
                }
            }
            throw IllegalStateException("No suitable EGLConfig found for OpenGL ES 3")
        }
    }
}
