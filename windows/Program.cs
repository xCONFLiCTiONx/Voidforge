using System;
using System.Runtime.InteropServices;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Voidforge.Audio;
using Voidforge.Engine;
using Voidforge.Model;
using Voidforge.Render;
using Voidforge.UI;

namespace Voidforge;

public sealed class VoidforgeWindow : GameWindow
{
    private readonly GameEngine _engine;
    private readonly SpaceRenderer _renderer;
    private readonly SoundEngine _sound;
    private readonly GameHud _hud;
    private ImGuiController? _imgui;

    private bool _isDraggingCamera;
    private bool _didOrbitDrag;
    private Vector2 _lastMouse;
    private Vector2 _mouseDownPos;
    private Vector2 _rightDownPos;
    private double _lastLeftClickTime;
    private float _fpsSmoothed = 60f;
    private float _belowTargetSeconds;
    private float _recoverySeconds;
    private float _activeRenderScale = 1f;
    private string _gpuName = "GPU";
    private FlightMode _prevFlightMode = FlightMode.Idle;
    private int _prevExplosionCount;
    private int _prevHitSfxCount;
    private int _prevCritSfxCount;
    private int _prevMineSfxCount;
    private IntPtr _hIconBig;
    private IntPtr _hIconSmall;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
    private static extern IntPtr SetClassLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    private const int SW_SHOWNORMAL = 1;
    private const int SW_SHOWMAXIMIZED = 3;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    private unsafe void SaveWin32WindowPlacement()
    {
        try
        {
            IntPtr hwnd = GLFW.GetWin32Window(WindowPtr);
            if (hwnd == IntPtr.Zero) return;
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref wp)) return;
            var cfg = _engine.State.Settings;
            cfg.WindowLeft = wp.rcNormalPosition.Left;
            cfg.WindowTop = wp.rcNormalPosition.Top;
            cfg.WindowWidth = Math.Max(880, wp.rcNormalPosition.Right - wp.rcNormalPosition.Left);
            cfg.WindowHeight = Math.Max(540, wp.rcNormalPosition.Bottom - wp.rcNormalPosition.Top);
            cfg.WindowMaximized = wp.showCmd == SW_SHOWMAXIMIZED;
        }
        catch { }
    }

    private unsafe void RestoreWin32WindowPlacement()
    {
        try
        {
            IntPtr hwnd = GLFW.GetWin32Window(WindowPtr);
            if (hwnd == IntPtr.Zero) return;
            var cfg = _engine.State.Settings;
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref wp)) return;
            int w = Math.Max(880, cfg.WindowWidth);
            int h = Math.Max(540, cfg.WindowHeight);
            wp.rcNormalPosition = new RECT
            {
                Left = cfg.WindowLeft,
                Top = cfg.WindowTop,
                Right = cfg.WindowLeft + w,
                Bottom = cfg.WindowTop + h
            };
            wp.showCmd = cfg.WindowMaximized ? SW_SHOWMAXIMIZED : SW_SHOWNORMAL;
            SetWindowPlacement(hwnd, ref wp);
        }
        catch { }
    }

    public VoidforgeWindow(GameWindowSettings gws, NativeWindowSettings nws, GameEngine engine)
        : base(gws, nws)
    {
        _engine = engine;
        _renderer = new SpaceRenderer();
        _sound = new SoundEngine();
        _hud = new GameHud(_engine, _sound);
        _hud.ToggleFullscreenRequested += ToggleFullscreen;
        _hud.ExitRequested += Close;
        _hud.ZoomRequested += delta => _renderer.ZoomCamera(delta);
        _hud.ResetCameraRequested += () => _renderer.ResetCamera();
    }

    protected override void OnLoad()
    {
        base.OnLoad();
        if (WindowState != WindowState.Fullscreen)
            RestoreWin32WindowPlacement();
        ApplyDarkTitlebar();
        ApplyWindowIcon();
        VSync = _engine.State.Settings.VSync ? VSyncMode.On : VSyncMode.Off;
        _gpuName = GL.GetString(StringName.Renderer) ?? "OpenGL 4.6 GPU";

        _activeRenderScale = Math.Clamp(_engine.State.Settings.RenderScale, 0.50f, 1.0f);
        _renderer.Initialize(FramebufferSize.X, FramebufferSize.Y, _engine.State.Settings.MsaaSamples, _activeRenderScale);
        _imgui = new ImGuiController(FramebufferSize.X, FramebufferSize.Y, _engine.State.Settings.HudScale);
        _sound.Enabled = _engine.State.Settings.AudioEnabled;
        _sound.MasterVolume = _engine.State.Settings.AudioVolume;
        _sound.Initialize();
        _engine.SyncOnStartup();
    }

    private unsafe void ApplyDarkTitlebar()
    {
        try
        {
            IntPtr hwnd = GLFW.GetWin32Window(WindowPtr);
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            int border = 0x00332C2C;
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
            int caption = 0x00181515;
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
            int text = 0x00F5F4F4;
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));
        }
        catch { }
    }

    private unsafe void ApplyWindowIcon()
    {
        try
        {
            IntPtr hwnd = GLFW.GetWin32Window(WindowPtr);
            if (hwnd == IntPtr.Zero) return;

            if (_hIconBig == IntPtr.Zero && _hIconSmall == IntPtr.Zero)
            {
                string baseDir = AppContext.BaseDirectory;
                string? icoPath = null;
                string p1 = System.IO.Path.Combine(baseDir, "Assets", "icon.ico");
                string p2 = System.IO.Path.Combine(baseDir, "icon.ico");
                if (System.IO.File.Exists(p1)) icoPath = p1;
                else if (System.IO.File.Exists(p2)) icoPath = p2;

                const uint IMAGE_ICON = 1;
                const uint LR_LOADFROMFILE = 0x0010;
                if (icoPath != null)
                {
                    _hIconBig = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 128, 128, LR_LOADFROMFILE);
                    _hIconSmall = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
                }

                if (_hIconBig == IntPtr.Zero && !string.IsNullOrEmpty(Environment.ProcessPath))
                {
                    ExtractIconExW(Environment.ProcessPath, 0, out _hIconBig, out _hIconSmall, 1);
                }
            }

            const uint WM_SETICON = 0x0080;
            const int GCLP_HICON = -14;
            const int GCLP_HICONSM = -34;
            if (_hIconBig != IntPtr.Zero)
            {
                SendMessageW(hwnd, WM_SETICON, (IntPtr)1, _hIconBig);
                SetClassLongPtrW(hwnd, GCLP_HICON, _hIconBig);
            }
            if (_hIconSmall != IntPtr.Zero)
            {
                SendMessageW(hwnd, WM_SETICON, IntPtr.Zero, _hIconSmall);
                SetClassLongPtrW(hwnd, GCLP_HICONSM, _hIconSmall);
            }
        }
        catch { }
    }

    private void ToggleFullscreen()
    {
        var cfg = _engine.State.Settings;
        if (WindowState == WindowState.Fullscreen)
        {
            WindowState = WindowState.Normal;
            cfg.Fullscreen = false;
            RestoreWin32WindowPlacement();
            ApplyDarkTitlebar();
        }
        else
        {
            SaveWin32WindowPlacement();
            WindowState = WindowState.Fullscreen;
            cfg.Fullscreen = true;
        }
        _engine.SaveSettings();
    }

    protected override void OnFramebufferResize(FramebufferResizeEventArgs e)
    {
        base.OnFramebufferResize(e);
        if (e.Width > 0 && e.Height > 0)
        {
            _renderer.Resize(e.Width, e.Height, _activeRenderScale);
            _imgui?.Resize(e.Width, e.Height);
        }
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        float dt = (float)args.Time;
        if (dt > 0.0001f) _fpsSmoothed = _fpsSmoothed * 0.92f + (1f / dt) * 0.08f;

        var settings = _engine.State.Settings;
        if (Math.Abs(settings.RenderScale - _activeRenderScale) > 0.001f)
        {
            _activeRenderScale = Math.Clamp(settings.RenderScale, 0.50f, 1.0f);
            _renderer.SetRenderScale(_activeRenderScale);
        }

        if (settings.AdaptivePerformance)
        {
            if (_fpsSmoothed < 34f)
            {
                _belowTargetSeconds += dt;
                _recoverySeconds = 0f;
                if (_belowTargetSeconds >= 2.0f && _activeRenderScale > 0.50f)
                {
                    _activeRenderScale = NextLowerRenderScale(_activeRenderScale);
                    settings.RenderScale = _activeRenderScale;
                    _renderer.SetRenderScale(_activeRenderScale);
                    _belowTargetSeconds = 0f;
                }
            }
            else if (_fpsSmoothed > 50f)
            {
                _belowTargetSeconds = 0f;
                _recoverySeconds += dt;
                if (_recoverySeconds >= 12f && _activeRenderScale < 1.0f)
                {
                    _activeRenderScale = NextHigherRenderScale(_activeRenderScale);
                    settings.RenderScale = _activeRenderScale;
                    _renderer.SetRenderScale(_activeRenderScale);
                    _recoverySeconds = 0f;
                }
            }
            else
            {
                _belowTargetSeconds = 0f;
                _recoverySeconds = 0f;
            }
        }
        else if (Math.Abs(settings.RenderScale - _activeRenderScale) > 0.001f)
        {
            _activeRenderScale = Math.Clamp(settings.RenderScale, 0.50f, 1.0f);
            _renderer.SetRenderScale(_activeRenderScale);
        }

        _engine.Tick(dt);

        // Trigger procedural OpenAL SFX on warp start & explosions
        var s = _engine.State;
        if (s.FlightMode != _prevFlightMode && (s.FlightMode == FlightMode.Warping || s.FlightMode == FlightMode.Jumping))
            _sound.PlayWarp();
        _prevFlightMode = s.FlightMode;

        if (s.Explosions.Count > _prevExplosionCount)
            _sound.PlayExplosion(0.92f + Random.Shared.NextSingle() * 0.2f);
        _prevExplosionCount = s.Explosions.Count;

        if (s.CritSfxCount > _prevCritSfxCount)
            _sound.PlayHit(true, 0.96f + Random.Shared.NextSingle() * 0.12f);
        _prevCritSfxCount = s.CritSfxCount;

        if (s.HitSfxCount > _prevHitSfxCount)
            _sound.PlayHit(false, 0.92f + Random.Shared.NextSingle() * 0.16f);
        _prevHitSfxCount = s.HitSfxCount;

        if (s.MineSfxCount > _prevMineSfxCount)
            _sound.PlayMineChime(0.94f + Random.Shared.NextSingle() * 0.12f);
        _prevMineSfxCount = s.MineSfxCount;

        HandleCameraAndPicking();
    }

    private void HandleCameraAndPicking()
    {
        var io = ImGui.GetIO();
        if (_engine.State.ShowLoginScreen || _engine.State.ShowAlienWarningModal || _engine.State.PendingLoginBonus != null)
        {
            _isDraggingCamera = false;
            return;
        }
        if (io.WantCaptureMouse)
        {
            _isDraggingCamera = false;
            return;
        }

        var ms = MouseState;

        if (ms.IsButtonPressed(MouseButton.Left))
        {
            _mouseDownPos = ms.Position;
            _lastMouse = ms.Position;
            _didOrbitDrag = false;
        }
        if (ms.IsButtonPressed(MouseButton.Right))
        {
            _rightDownPos = ms.Position;
            _lastMouse = ms.Position;
            _didOrbitDrag = false;
        }

        // Left-Drag, Right-Drag, or Middle-Drag on open space smoothly orbits camera 360° around ship!
        bool leftHeld = ms.IsButtonDown(MouseButton.Left);
        bool rightHeld = ms.IsButtonDown(MouseButton.Right);
        bool midHeld = ms.IsButtonDown(MouseButton.Middle);

        if (leftHeld || rightHeld || midHeld)
        {
            if (!_isDraggingCamera)
            {
                _isDraggingCamera = true;
                _lastMouse = ms.Position;
            }
            else
            {
                var delta = ms.Position - _lastMouse;
                _lastMouse = ms.Position;
                bool movedEnough = midHeld
                    || (leftHeld && Vector2.Distance(ms.Position, _mouseDownPos) > 5f)
                    || (rightHeld && Vector2.Distance(ms.Position, _rightDownPos) > 5f);
                if (movedEnough)
                {
                    _didOrbitDrag = true;
                    _renderer.OrbitCamera(delta.X, delta.Y);
                }
            }
        }
        else
        {
            _isDraggingCamera = false;
        }

        // Smooth mouse wheel zoom in/out
        if (ms.ScrollDelta.Y != 0f)
            _renderer.ZoomCamera(ms.ScrollDelta.Y);

        // Clean Left-Click (no drag) = select 3D entity; Double-Click entity = lock/interact; Double-Click space = reset camera
        if (ms.IsButtonReleased(MouseButton.Left) && !_didOrbitDrag && Vector2.Distance(ms.Position, _mouseDownPos) <= 6f)
        {
            double now = GLFW.GetTime();
            bool isDoubleClick = (now - _lastLeftClickTime) < 0.34;
            _lastLeftClickTime = now;

            var hit = _renderer.PickEntityAtScreen(ms.X, ms.Y, _engine.State);
            if (hit != null)
            {
                _engine.SelectEntity(hit);
                _sound.PlayClick(1.1f);
                if (isDoubleClick)
                {
                    var ent = _engine.State.Entities.Find(e => e.Id == hit);
                    if (ent != null)
                    {
                        if (ent.Type is EntityType.Station or EntityType.Stargate or EntityType.Wreck or EntityType.Stash or EntityType.SovBeacon or EntityType.MoonNode or EntityType.RiftExit)
                            _engine.InteractWithEntity(hit);
                        else
                        {
                            if (!_engine.State.LockedEntityIds.Contains(hit))
                                _engine.ToggleLockEntity(hit);
                            _engine.SetFlightMode(FlightMode.Orbit);
                        }
                    }
                }
            }
            else if (isDoubleClick)
            {
                _renderer.ResetCamera();
                _sound.PlayClick(0.9f);
            }
        }

        // Right-Click (no drag) on a 3D entity opens entity context menu; on empty space opens EVE Space Menu
        if (ms.IsButtonReleased(MouseButton.Right) && !_didOrbitDrag && Vector2.Distance(ms.Position, _rightDownPos) <= 6f)
        {
            var hit = _renderer.PickEntityAtScreen(ms.X, ms.Y, _engine.State);
            if (hit != null)
            {
                _engine.SelectEntity(hit);
                _hud.OpenEntityContextMenu(hit);
            }
            else if (_engine.State.FlightMode != FlightMode.Docked && _engine.State.ActiveOverlay == ActiveOverlay.None)
            {
                _hud.OpenSpaceContextMenu();
            }
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        _imgui?.OnTextInput((uint)e.Unicode);
    }

    protected override void OnKeyUp(KeyboardKeyEventArgs e)
    {
        base.OnKeyUp(e);
        _imgui?.OnKey(e.Key, false);
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        _imgui?.OnKey(e.Key, true);
        if (e.Key == Keys.F11 || (e.Key == Keys.Enter && e.Alt))
        {
            ToggleFullscreen();
            return;
        }

        if (_imgui != null && _imgui.WantCaptureKeyboard)
        {
            if (e.Key == Keys.Escape && _engine.State.ActiveOverlay != ActiveOverlay.None)
                _engine.SetOverlay(ActiveOverlay.None);
            return;
        }

        var s = _engine.State;
        if (e.Key == Keys.Escape)
        {
            if (s.ActiveOverlay != ActiveOverlay.None)
                _engine.SetOverlay(ActiveOverlay.None);
            else
                _engine.SetOverlay(ActiveOverlay.Settings);
            return;
        }

        switch (e.Key)
        {
            case Keys.F1: _engine.ToggleModule(0); break;
            case Keys.F2: _engine.ToggleModule(1); break;
            case Keys.F3: _engine.ToggleModule(2); break;
            case Keys.F4: _engine.ToggleModule(3); break;
            case Keys.F5: _engine.ToggleModule(4); break;
            case Keys.F6: _engine.ToggleModule(5); break;
            case Keys.F7: _engine.ToggleModule(6); break;
            case Keys.F8: _engine.ToggleModule(7); break;
            case Keys.Space: _engine.SetFlightMode(FlightMode.Idle); break;
            case Keys.F: _engine.BurnForward(_renderer.CamYaw); break;
            case Keys.B: _engine.BurnOutOfBubble(); break;
            case Keys.W: _engine.SetFlightMode(FlightMode.Orbit); break;
            case Keys.Q: _engine.SetFlightMode(FlightMode.Approach); break;
            case Keys.D: _engine.ToggleDrones(); break;
            case Keys.L: if (s.SelectedEntityId != null) _engine.ToggleLockEntity(s.SelectedEntityId); break;
            case Keys.E: if (s.SelectedEntityId != null) _engine.InteractWithEntity(s.SelectedEntityId); break;
            case Keys.S: _engine.TriggerSystemScan(); break;
            case Keys.R: _renderer.ResetCamera(); break;
            case Keys.M: _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.StarMap ? ActiveOverlay.None : ActiveOverlay.StarMap); break;
            case Keys.K: _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.Skills ? ActiveOverlay.None : ActiveOverlay.Skills); break;
            case Keys.N: _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.Moons ? ActiveOverlay.None : ActiveOverlay.Moons); break;
            case Keys.C: _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.Conquest ? ActiveOverlay.None : ActiveOverlay.Conquest); break;
            case Keys.I: _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.Cargo ? ActiveOverlay.None : ActiveOverlay.Cargo); break;
            case Keys.G: if (s.FlightMode == FlightMode.Docked) _engine.SetOverlay(ActiveOverlay.Station); break;
        }
    }

    private static float NextLowerRenderScale(float scale) =>
        scale > 0.92f ? 0.85f : scale > 0.77f ? 0.70f : scale > 0.62f ? 0.60f : 0.50f;

    private static float NextHigherRenderScale(float scale) =>
        scale < 0.55f ? 0.60f : scale < 0.65f ? 0.70f : scale < 0.80f ? 0.85f : 1.0f;

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        if (FramebufferSize.X <= 0 || FramebufferSize.Y <= 0)
        {
            System.Threading.Thread.Sleep(16);
            return;
        }
        float dt = (float)args.Time;

        _renderer.Render(_engine.State, dt);

        if (_imgui != null)
        {
            _imgui.Update(this, dt);
            _hud.Draw(FramebufferSize.X, FramebufferSize.Y, _imgui.DpiScale, _renderer.ProjectedEntities, _fpsSmoothed, _gpuName, _renderer.ProjectedFloatingTexts);
            _imgui.Render();
        }

        SwapBuffers();
    }

    protected override void OnUnload()
    {
        if (WindowState != WindowState.Fullscreen)
            SaveWin32WindowPlacement();
        _engine.SaveSettings();
        _engine.PushSyncOnExit();
        _sound.Dispose();
        _imgui?.Dispose();
        _renderer.Dispose();
        if (_hIconBig != IntPtr.Zero) { DestroyIcon(_hIconBig); _hIconBig = IntPtr.Zero; }
        if (_hIconSmall != IntPtr.Zero) { DestroyIcon(_hIconSmall); _hIconSmall = IntPtr.Zero; }
        base.OnUnload();
    }
}

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
        {
            try
            {
                string logDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Voidforge");
                System.IO.Directory.CreateDirectory(logDir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(logDir, "crash.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ev.ExceptionObject}\n\n");
            }
            catch { }
        };

        var engine = new GameEngine();
        engine.State.ShowLoginScreen = true;
        var cfg = engine.State.Settings;
        var primary = Monitors.GetPrimaryMonitor();

        bool startFullscreen = cfg.Fullscreen && !Array.Exists(args, a => a.Equals("--windowed", StringComparison.OrdinalIgnoreCase));
        int maxW = Math.Max(880, primary.HorizontalResolution - 32);
        int maxH = Math.Max(540, primary.VerticalResolution - 64);
        int winW = startFullscreen ? primary.HorizontalResolution : Math.Clamp(cfg.WindowWidth, 880, maxW);
        int winH = startFullscreen ? primary.VerticalResolution : Math.Clamp(cfg.WindowHeight, 540, maxH);

        var nws = new NativeWindowSettings
        {
            Title = "Voidforge — Deep Space Sandbox",
            ClientSize = new Vector2i(winW, winH),
            WindowState = startFullscreen ? WindowState.Fullscreen : WindowState.Normal,
            CurrentMonitor = primary.Handle,
            APIVersion = new Version(4, 5),
            Profile = ContextProfile.Core,
            Flags = ContextFlags.ForwardCompatible,
            NumberOfSamples = 4
        };

        using var window = new VoidforgeWindow(GameWindowSettings.Default, nws, engine);
        window.Run();
    }
}
