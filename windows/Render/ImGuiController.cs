using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Keys = OpenTK.Windowing.GraphicsLibraryFramework.Keys;

namespace Voidforge.Render;

public sealed class ImGuiController : IDisposable
{
    private int _vao, _vbo, _ebo, _shader, _fontTex;
    private int _vboSize = 65536, _eboSize = 32768;
    private int _width, _height;
    private float _hudScale = 1.0f;
    private float _dpiScale = 1.0f;
    private bool _fontRebuildPending;

    private const string VertSrc = @"#version 450 core
layout(location = 0) in vec2 aPos;
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec4 aCol;
uniform mat4 uProj;
out vec2 vUv;
out vec4 vCol;
void main() {
    vUv = aUv;
    vCol = aCol;
    gl_Position = uProj * vec4(aPos, 0.0, 1.0);
}";

    private const string FragSrc = @"#version 450 core
in vec2 vUv;
in vec4 vCol;
uniform sampler2D uTex;
out vec4 FragColor;
void main() {
    FragColor = vCol * texture(uTex, vUv);
}";

    public ImGuiController(int width, int height, float hudScale = 1.0f)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        _hudScale = Math.Clamp(hudScale, 0.5f, 2.5f);
        // Scale proportionally to both width & height (1920x1080 = 1.0x, 3840x2160 = 2.0x, 1280x720 = 0.67x)
        // so the layout looks identical across 720p, 1080p, 1440p, 4K, ultrawide, and narrow/4:3 windows without overlapping.
        _dpiScale = ComputeScale(_width, _height, _hudScale);

        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;

        LoadFonts(io, _dpiScale);
        ApplyVoidforgeTheme(_dpiScale);
        CreateDeviceObjects();
    }

    private static float ComputeScale(int width, int height, float hudScale) =>
        Math.Clamp(MathF.Min(width / 1920f, height / 1080f) * hudScale, 0.55f, 3.0f);

    private static readonly ushort[] BaseGlyphRanges =
    {
        0x0020, 0x00FF, // Basic Latin + Latin-1 Supplement
        0x2010, 0x2026, // General Punctuation (–, —, •, …, quotes)
        0x2190, 0x2193, // Arrows (←, ↑, →, ↓)
        0
    };

    private static readonly ushort[] SymbolGlyphRanges =
    {
        0x25A0, 0x25FF, // Geometric Shapes (▲, ▼, ◆)
        0x2600, 0x26FF, // Miscellaneous Symbols (★, ☆, ⚡)
        0x2700, 0x27BF, // Dingbats (✓, ✕)
        0
    };

    private static readonly GCHandle BaseGlyphRangesHandle = GCHandle.Alloc(BaseGlyphRanges, GCHandleType.Pinned);
    private static readonly GCHandle SymbolGlyphRangesHandle = GCHandle.Alloc(SymbolGlyphRanges, GCHandleType.Pinned);

    private static unsafe void LoadFonts(ImGuiIOPtr io, float scale)
    {
        io.Fonts.Clear();
        string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        string segoe = Path.Combine(fontsDir, "segoeui.ttf");
        string segoeSym = Path.Combine(fontsDir, "seguisym.ttf");
        float pxSize = MathF.Round(17f * scale);
        if (File.Exists(segoe))
        {
            io.Fonts.AddFontFromFileTTF(segoe, pxSize, null, BaseGlyphRangesHandle.AddrOfPinnedObject());
            if (File.Exists(segoeSym))
            {
                var mergeCfg = ImGuiNative.ImFontConfig_ImFontConfig();
                mergeCfg->MergeMode = 1;
                io.Fonts.AddFontFromFileTTF(segoeSym, pxSize, mergeCfg, SymbolGlyphRangesHandle.AddrOfPinnedObject());
                ImGuiNative.ImFontConfig_destroy(mergeCfg);
            }
        }
        else
        {
            io.Fonts.AddFontDefault();
        }
        io.Fonts.Build();
    }

    private void RebuildFontTexture()
    {
        var io = ImGui.GetIO();
        LoadFonts(io, _dpiScale);
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int w, out int h, out _);
        if (_fontTex == 0)
            _fontTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _fontTex);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        io.Fonts.SetTexID((IntPtr)_fontTex);
        io.Fonts.ClearTexData();
    }

    public static void ApplyVoidforgeTheme(float scale)
    {
        var style = ImGui.GetStyle();
        style.WindowRounding = 10f * scale;
        style.ChildRounding = 8f * scale;
        style.FrameRounding = 6f * scale;
        style.PopupRounding = 8f * scale;
        style.ScrollbarRounding = 6f * scale;
        style.GrabRounding = 6f * scale;
        style.TabRounding = 6f * scale;
        style.WindowBorderSize = 1f;
        style.FrameBorderSize = 1f;
        style.WindowPadding = new System.Numerics.Vector2(12f * scale, 10f * scale);
        style.FramePadding = new System.Numerics.Vector2(8f * scale, 5f * scale);
        style.ItemSpacing = new System.Numerics.Vector2(8f * scale, 6f * scale);
        style.ScrollbarSize = 10f * scale;

        var c = style.Colors;
        // Voidforge Deep Void Glass + Forge Orange Unified Design System
        c[(int)ImGuiCol.Text]                 = new(0.957f, 0.957f, 0.961f, 1.00f); // #F4F4F5
        c[(int)ImGuiCol.TextDisabled]         = new(0.631f, 0.651f, 0.706f, 1.00f); // cool slate muted
        c[(int)ImGuiCol.WindowBg]             = new(0.035f, 0.051f, 0.086f, 0.90f); // Deep Void Glass (#090D16)
        c[(int)ImGuiCol.ChildBg]              = new(0.055f, 0.078f, 0.129f, 0.88f); // Deep Panel Glass (#0E1421)
        c[(int)ImGuiCol.PopupBg]              = new(0.043f, 0.063f, 0.106f, 0.96f);
        c[(int)ImGuiCol.Border]               = new(0.145f, 0.212f, 0.302f, 0.88f); // #25364D subtle glass border
        c[(int)ImGuiCol.FrameBg]              = new(0.098f, 0.129f, 0.192f, 0.95f); // #192131
        c[(int)ImGuiCol.FrameBgHovered]       = new(0.169f, 0.106f, 0.055f, 1.00f); // #2B1B0E
        c[(int)ImGuiCol.FrameBgActive]        = new(0.953f, 0.502f, 0.125f, 0.48f); // #F38020
        c[(int)ImGuiCol.TitleBg]              = new(0.051f, 0.075f, 0.122f, 1.00f);
        c[(int)ImGuiCol.TitleBgActive]        = new(0.059f, 0.090f, 0.149f, 1.00f);
        c[(int)ImGuiCol.Button]               = new(0.102f, 0.137f, 0.204f, 0.96f);
        c[(int)ImGuiCol.ButtonHovered]        = new(0.953f, 0.502f, 0.125f, 0.86f); // #F38020
        c[(int)ImGuiCol.ButtonActive]         = new(0.980f, 0.678f, 0.247f, 1.00f); // #FAAD3F
        c[(int)ImGuiCol.Header]               = new(0.169f, 0.106f, 0.055f, 0.92f);
        c[(int)ImGuiCol.HeaderHovered]        = new(0.953f, 0.502f, 0.125f, 0.55f);
        c[(int)ImGuiCol.HeaderActive]         = new(0.953f, 0.502f, 0.125f, 0.85f);
        c[(int)ImGuiCol.Tab]                  = new(0.075f, 0.102f, 0.161f, 1.00f);
        c[(int)ImGuiCol.TabHovered]           = new(0.953f, 0.502f, 0.125f, 0.78f);
        c[(int)ImGuiCol.TabSelected]          = new(0.953f, 0.502f, 0.125f, 1.00f);
        c[(int)ImGuiCol.CheckMark]            = new(0.220f, 0.741f, 0.973f, 1.00f); // #38BDF8 cyan check
        c[(int)ImGuiCol.SliderGrab]           = new(0.953f, 0.502f, 0.125f, 1.00f);
        c[(int)ImGuiCol.SliderGrabActive]     = new(0.980f, 0.678f, 0.247f, 1.00f);
        c[(int)ImGuiCol.PlotHistogram]        = new(0.953f, 0.502f, 0.125f, 1.00f);
        c[(int)ImGuiCol.ScrollbarBg]          = new(0.047f, 0.067f, 0.106f, 0.70f);
        c[(int)ImGuiCol.ScrollbarGrab]        = new(0.165f, 0.224f, 0.314f, 1.00f);
        c[(int)ImGuiCol.ScrollbarGrabHovered] = new(0.282f, 0.365f, 0.478f, 1.00f);
        c[(int)ImGuiCol.ScrollbarGrabActive]  = new(0.953f, 0.502f, 0.125f, 1.00f);
        c[(int)ImGuiCol.Separator]            = new(0.145f, 0.212f, 0.302f, 0.85f);
    }

    public float DpiScale => _dpiScale;

    public void Resize(int width, int height)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        float newScale = ComputeScale(_width, _height, _hudScale);
        if (Math.Abs(newScale - _dpiScale) > 0.02f)
        {
            _dpiScale = newScale;
            _fontRebuildPending = true;
        }
    }

    public bool WantCaptureKeyboard => ImGui.GetIO().WantCaptureKeyboard || ImGui.GetIO().WantTextInput;

    public void OnTextInput(uint unicode)
    {
        ImGui.GetIO().AddInputCharacter(unicode);
    }

    public void OnKey(Keys key, bool down)
    {
        var io = ImGui.GetIO();
        io.AddKeyEvent(ImGuiKey.ModCtrl,
            key is Keys.LeftControl or Keys.RightControl ? down : io.KeyCtrl);
        io.AddKeyEvent(ImGuiKey.ModShift,
            key is Keys.LeftShift or Keys.RightShift ? down : io.KeyShift);
        io.AddKeyEvent(ImGuiKey.ModAlt,
            key is Keys.LeftAlt or Keys.RightAlt ? down : io.KeyAlt);

        var mapped = key switch
        {
            Keys.Tab => ImGuiKey.Tab,
            Keys.Left => ImGuiKey.LeftArrow,
            Keys.Right => ImGuiKey.RightArrow,
            Keys.Up => ImGuiKey.UpArrow,
            Keys.Down => ImGuiKey.DownArrow,
            Keys.PageUp => ImGuiKey.PageUp,
            Keys.PageDown => ImGuiKey.PageDown,
            Keys.Home => ImGuiKey.Home,
            Keys.End => ImGuiKey.End,
            Keys.Insert => ImGuiKey.Insert,
            Keys.Delete => ImGuiKey.Delete,
            Keys.Backspace => ImGuiKey.Backspace,
            Keys.Space => ImGuiKey.Space,
            Keys.Enter => ImGuiKey.Enter,
            Keys.KeyPadEnter => ImGuiKey.KeypadEnter,
            Keys.Escape => ImGuiKey.Escape,
            Keys.A => ImGuiKey.A,
            Keys.C => ImGuiKey.C,
            Keys.V => ImGuiKey.V,
            Keys.X => ImGuiKey.X,
            Keys.Y => ImGuiKey.Y,
            Keys.Z => ImGuiKey.Z,
            _ => ImGuiKey.None
        };
        if (mapped != ImGuiKey.None)
            io.AddKeyEvent(mapped, down);
    }

    public void OnMouseDown(MouseButton btn)
    {
        int idx = btn switch { MouseButton.Left => 0, MouseButton.Right => 1, MouseButton.Middle => 2, _ => -1 };
        if (idx >= 0) ImGui.GetIO().AddMouseButtonEvent(idx, true);
    }

    public void OnMouseUp(MouseButton btn)
    {
        int idx = btn switch { MouseButton.Left => 0, MouseButton.Right => 1, MouseButton.Middle => 2, _ => -1 };
        if (idx >= 0) ImGui.GetIO().AddMouseButtonEvent(idx, false);
    }

    public void Update(GameWindow wnd, float dt)
    {
        if (wnd.FramebufferSize.X > 0 && wnd.FramebufferSize.Y > 0 &&
            (wnd.FramebufferSize.X != _width || wnd.FramebufferSize.Y != _height))
        {
            Resize(wnd.FramebufferSize.X, wnd.FramebufferSize.Y);
        }

        if (_fontRebuildPending)
        {
            _fontRebuildPending = false;
            RebuildFontTexture();
            ApplyVoidforgeTheme(_dpiScale);
        }

        var io = ImGui.GetIO();
        io.DisplaySize = new System.Numerics.Vector2(_width, _height);
        io.DisplayFramebufferScale = new System.Numerics.Vector2(1f, 1f);
        io.DeltaTime = Math.Clamp(dt, 0.0001f, 0.1f);

        var mouse = wnd.MouseState;
        float sx = wnd.ClientSize.X > 0 ? _width / (float)wnd.ClientSize.X : 1f;
        float sy = wnd.ClientSize.Y > 0 ? _height / (float)wnd.ClientSize.Y : 1f;
        io.AddMousePosEvent(mouse.X * sx, mouse.Y * sy);
        if (mouse.ScrollDelta.Y != 0f || mouse.ScrollDelta.X != 0f)
            io.AddMouseWheelEvent(mouse.ScrollDelta.X, mouse.ScrollDelta.Y);

        ImGui.NewFrame();
    }

    public void Render()
    {
        ImGui.Render();
        var drawData = ImGui.GetDrawData();
        if (drawData.CmdListsCount == 0) return;

        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Disable(EnableCap.CullFace);
        GL.Disable(EnableCap.DepthTest);
        GL.Enable(EnableCap.ScissorTest);

        GL.Viewport(0, 0, _width, _height);
        var ortho = Matrix4.CreateOrthographicOffCenter(0f, _width, _height, 0f, -1f, 1f);
        GL.UseProgram(_shader);
        GL.UniformMatrix4(GL.GetUniformLocation(_shader, "uProj"), false, ref ortho);
        GL.Uniform1(GL.GetUniformLocation(_shader, "uTex"), 0);
        GL.BindVertexArray(_vao);

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];
            int vtxBytes = cmdList.VtxBuffer.Size * Unsafe.SizeOf<ImDrawVert>();
            int idxBytes = cmdList.IdxBuffer.Size * sizeof(ushort);

            GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            if (vtxBytes > _vboSize)
            {
                _vboSize = vtxBytes * 2;
                GL.BufferData(BufferTarget.ArrayBuffer, _vboSize, IntPtr.Zero, BufferUsageHint.StreamDraw);
            }
            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, vtxBytes, cmdList.VtxBuffer.Data);

            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            if (idxBytes > _eboSize)
            {
                _eboSize = idxBytes * 2;
                GL.BufferData(BufferTarget.ElementArrayBuffer, _eboSize, IntPtr.Zero, BufferUsageHint.StreamDraw);
            }
            GL.BufferSubData(BufferTarget.ElementArrayBuffer, IntPtr.Zero, idxBytes, cmdList.IdxBuffer.Data);

            for (int c = 0; c < cmdList.CmdBuffer.Size; c++)
            {
                var pcmd = cmdList.CmdBuffer[c];
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, (int)pcmd.TextureId);
                var clip = pcmd.ClipRect;
                GL.Scissor((int)clip.X, _height - (int)clip.W, (int)(clip.Z - clip.X), (int)(clip.W - clip.Y));
                GL.DrawElementsBaseVertex(
                    PrimitiveType.Triangles,
                    (int)pcmd.ElemCount,
                    DrawElementsType.UnsignedShort,
                    (IntPtr)(pcmd.IdxOffset * sizeof(ushort)),
                    (int)pcmd.VtxOffset);
            }
        }

        GL.Disable(EnableCap.ScissorTest);
        GL.Enable(EnableCap.DepthTest);
        GL.Disable(EnableCap.Blend);
        GL.BindVertexArray(0);
    }

    private void CreateDeviceObjects()
    {
        int vs = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(vs, VertSrc);
        GL.CompileShader(vs);
        int fs = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(fs, FragSrc);
        GL.CompileShader(fs);
        _shader = GL.CreateProgram();
        GL.AttachShader(_shader, vs);
        GL.AttachShader(_shader, fs);
        GL.LinkProgram(_shader);
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);

        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        _ebo = GL.GenBuffer();

        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, _vboSize, IntPtr.Zero, BufferUsageHint.StreamDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, _eboSize, IntPtr.Zero, BufferUsageHint.StreamDraw);

        int stride = Unsafe.SizeOf<ImDrawVert>();
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 8);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, 16);
        GL.BindVertexArray(0);

        var io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int w, out int h, out _);
        _fontTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _fontTex);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        io.Fonts.SetTexID((IntPtr)_fontTex);
        io.Fonts.ClearTexData();
    }

    public void Dispose()
    {
        GL.DeleteTexture(_fontTex);
        GL.DeleteBuffer(_vbo);
        GL.DeleteBuffer(_ebo);
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_shader);
        ImGui.DestroyContext();
    }
}
