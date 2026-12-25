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
    private int _resolveFbo, _resolveTex, _resolveW, _resolveH;
    private int _blurFboA, _blurTexA, _blurFboB, _blurTexB;
    private int _blurW, _blurH;
    private int _blurShader, _blurQuadVao, _blurQuadVbo;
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

    private const string BlurVertSrc = @"#version 450 core
layout(location = 0) in vec2 aPos;
layout(location = 1) in vec2 aUv;
out vec2 vUv;
void main() {
    vUv = aUv;
    gl_Position = vec4(aPos, 0.0, 1.0);
}";

    private const string BlurFragSrc = @"#version 450 core
in vec2 vUv;
uniform sampler2D uTex;
uniform vec2 uDir;
out vec4 FragColor;
void main() {
    vec3 col = texture(uTex, vUv).rgb * 0.227027;
    col += texture(uTex, vUv + uDir * 1.384615).rgb * 0.316216;
    col += texture(uTex, vUv - uDir * 1.384615).rgb * 0.316216;
    col += texture(uTex, vUv + uDir * 3.230769).rgb * 0.070270;
    col += texture(uTex, vUv - uDir * 3.230769).rgb * 0.070270;
    FragColor = vec4(col, 1.0);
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
        style.ChildBorderSize = 1f;
        style.PopupBorderSize = 1f;
        style.FrameBorderSize = 1f;
        style.WindowPadding = new System.Numerics.Vector2(12f * scale, 10f * scale);
        style.FramePadding = new System.Numerics.Vector2(8f * scale, 5f * scale);
        style.ItemSpacing = new System.Numerics.Vector2(8f * scale, 6f * scale);
        style.ScrollbarSize = 10f * scale;

        var c = style.Colors;
        // Voidforge Frosted Glass (#181818) + Primary Accent (#0078D4) Design System
        c[(int)ImGuiCol.Text]                 = new(0.957f, 0.957f, 0.961f, 1.00f); // #F4F4F5
        c[(int)ImGuiCol.TextDisabled]         = new(0.631f, 0.651f, 0.706f, 1.00f); // cool slate muted
        c[(int)ImGuiCol.WindowBg]             = new(0.094f, 0.094f, 0.094f, 0.82f); // #181818 Frosted Glass
        c[(int)ImGuiCol.ChildBg]              = new(0.094f, 0.094f, 0.094f, 0.86f); // #181818 Panel Glass
        c[(int)ImGuiCol.PopupBg]              = new(0.094f, 0.094f, 0.094f, 0.86f); // #181818 Popup Glass
        c[(int)ImGuiCol.Border]               = new(0.000f, 0.471f, 0.831f, 1.00f); // #0078D4 1px crisp border
        c[(int)ImGuiCol.FrameBg]              = new(0.125f, 0.125f, 0.135f, 0.92f);
        c[(int)ImGuiCol.FrameBgHovered]       = new(0.055f, 0.141f, 0.220f, 1.00f); // #0E2438
        c[(int)ImGuiCol.FrameBgActive]        = new(0.000f, 0.471f, 0.831f, 0.52f); // #0078D4
        c[(int)ImGuiCol.TitleBg]              = new(0.094f, 0.094f, 0.094f, 0.96f);
        c[(int)ImGuiCol.TitleBgActive]        = new(0.055f, 0.141f, 0.220f, 0.98f);
        c[(int)ImGuiCol.Button]               = new(0.145f, 0.145f, 0.155f, 0.94f);
        c[(int)ImGuiCol.ButtonHovered]        = new(0.000f, 0.471f, 0.831f, 0.88f); // #0078D4
        c[(int)ImGuiCol.ButtonActive]         = new(0.169f, 0.584f, 0.910f, 1.00f); // #2B95E8
        c[(int)ImGuiCol.Header]               = new(0.055f, 0.141f, 0.220f, 0.92f);
        c[(int)ImGuiCol.HeaderHovered]        = new(0.000f, 0.471f, 0.831f, 0.55f);
        c[(int)ImGuiCol.HeaderActive]         = new(0.000f, 0.471f, 0.831f, 0.85f);
        c[(int)ImGuiCol.Tab]                  = new(0.118f, 0.118f, 0.128f, 1.00f);
        c[(int)ImGuiCol.TabHovered]           = new(0.000f, 0.471f, 0.831f, 0.78f);
        c[(int)ImGuiCol.TabSelected]          = new(0.000f, 0.471f, 0.831f, 1.00f);
        c[(int)ImGuiCol.CheckMark]            = new(0.000f, 0.471f, 0.831f, 1.00f); // #0078D4
        c[(int)ImGuiCol.SliderGrab]           = new(0.000f, 0.471f, 0.831f, 1.00f);
        c[(int)ImGuiCol.SliderGrabActive]     = new(0.169f, 0.584f, 0.910f, 1.00f);
        c[(int)ImGuiCol.PlotHistogram]        = new(0.000f, 0.471f, 0.831f, 1.00f);
        c[(int)ImGuiCol.ScrollbarBg]          = new(0.094f, 0.094f, 0.094f, 0.70f);
        c[(int)ImGuiCol.ScrollbarGrab]        = new(0.220f, 0.235f, 0.265f, 1.00f);
        c[(int)ImGuiCol.ScrollbarGrabHovered] = new(0.000f, 0.471f, 0.831f, 0.80f);
        c[(int)ImGuiCol.ScrollbarGrabActive]  = new(0.000f, 0.471f, 0.831f, 1.00f);
        c[(int)ImGuiCol.Separator]            = new(0.000f, 0.471f, 0.831f, 0.55f);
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

    public unsafe void Render()
    {
        var bgPtr = ImGui.GetBackgroundDrawList().NativePtr;
        var fgPtr = ImGui.GetForegroundDrawList().NativePtr;

        ImGui.Render();
        var drawData = ImGui.GetDrawData();
        if (drawData.CmdListsCount == 0) return;

        // Capture & blur the 3D scene behind UI windows for a frosted glass effect
        bool hasBlur = CaptureAndBlurBackdrop();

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
            if (hasBlur && cmdList.VtxBuffer.Size > 0 && cmdList.NativePtr != bgPtr && cmdList.NativePtr != fgPtr)
            {
                DrawBackdropBlurForCmdList(cmdList);
            }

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

    private void EnsureBlurBuffers()
    {
        int rw = Math.Max(1, _width);
        int rh = Math.Max(1, _height);
        int bw = Math.Max(1, _width / 4);
        int bh = Math.Max(1, _height / 4);
        if (_blurFboA != 0 && _blurW == bw && _blurH == bh && _resolveW == rw && _resolveH == rh) return;

        if (_resolveFbo != 0)
        {
            GL.DeleteFramebuffer(_resolveFbo);
            GL.DeleteTexture(_resolveTex);
        }
        if (_blurFboA != 0)
        {
            GL.DeleteFramebuffer(_blurFboA);
            GL.DeleteTexture(_blurTexA);
            GL.DeleteFramebuffer(_blurFboB);
            GL.DeleteTexture(_blurTexB);
        }

        _resolveW = rw;
        _resolveH = rh;
        _blurW = bw;
        _blurH = bh;

        void MakeFbo(int w, int h, out int fbo, out int tex)
        {
            fbo = GL.GenFramebuffer();
            tex = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, tex);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, tex, 0);
        }

        MakeFbo(rw, rh, out _resolveFbo, out _resolveTex);
        MakeFbo(bw, bh, out _blurFboA, out _blurTexA);
        MakeFbo(bw, bh, out _blurFboB, out _blurTexB);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private bool CaptureAndBlurBackdrop()
    {
        if (_blurShader == 0 || _width < 4 || _height < 4) return false;
        EnsureBlurBuffers();

        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.Blend);

        // 1) Resolve default (potentially MSAA) framebuffer 1:1 with Nearest into _resolveFbo
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _resolveFbo);
        GL.BlitFramebuffer(0, 0, _width, _height, 0, 0, _resolveW, _resolveH, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);

        // 2) Downsample resolved non-MSAA framebuffer into quarter-res _blurFboA with Linear
        GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _resolveFbo);
        GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _blurFboA);
        GL.BlitFramebuffer(0, 0, _resolveW, _resolveH, 0, 0, _blurW, _blurH, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);

        GL.Viewport(0, 0, _blurW, _blurH);
        GL.UseProgram(_blurShader);
        GL.Uniform1(GL.GetUniformLocation(_blurShader, "uTex"), 0);
        int dirLoc = GL.GetUniformLocation(_blurShader, "uDir");
        GL.BindVertexArray(_blurQuadVao);
        GL.ActiveTexture(TextureUnit.Texture0);

        for (int pass = 0; pass < 2; pass++)
        {
            // Horizontal pass: A -> B
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboB);
            GL.BindTexture(TextureTarget.Texture2D, _blurTexA);
            GL.Uniform2(dirLoc, 1.5f / _blurW, 0f);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 6);

            // Vertical pass: B -> A
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboA);
            GL.BindTexture(TextureTarget.Texture2D, _blurTexB);
            GL.Uniform2(dirLoc, 0f, 1.5f / _blurH);
            GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
        }

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.BindVertexArray(0);
        return true;
    }

    private unsafe void DrawBackdropBlurForCmdList(ImDrawListPtr cmdList)
    {
        if (cmdList.CmdBuffer.Size == 0) return;

        // Compute visible screen-space bounding box from clipped draw commands (never extends past window/scroll bounds)
        float clipMinX = float.MaxValue, clipMinY = float.MaxValue;
        float clipMaxX = float.MinValue, clipMaxY = float.MinValue;
        for (int c = 0; c < cmdList.CmdBuffer.Size; c++)
        {
            var cr = cmdList.CmdBuffer[c].ClipRect;
            if (cr.Z <= cr.X || cr.W <= cr.Y) continue;
            if (cr.X < clipMinX) clipMinX = cr.X;
            if (cr.Y < clipMinY) clipMinY = cr.Y;
            if (cr.Z > clipMaxX) clipMaxX = cr.Z;
            if (cr.W > clipMaxY) clipMaxY = cr.W;
        }
        if (clipMaxX <= clipMinX || clipMaxY <= clipMinY) return;

        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;
        var verts = (ImDrawVert*)cmdList.VtxBuffer.Data;
        int count = cmdList.VtxBuffer.Size;
        for (int i = 0; i < count; i++)
        {
            var p = verts[i].pos;
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        minX = Math.Max(minX, clipMinX);
        minY = Math.Max(minY, clipMinY);
        maxX = Math.Min(maxX, clipMaxX);
        maxY = Math.Min(maxY, clipMaxY);
        if (maxX - minX < 8f || maxY - minY < 8f) return;
        // Skip fullscreen draw lists
        if (maxX - minX > _width * 0.96f && maxY - minY > _height * 0.96f) return;

        float u0 = Math.Clamp(minX / _width, 0f, 1f);
        float u1 = Math.Clamp(maxX / _width, 0f, 1f);
        float v0 = Math.Clamp(1f - minY / _height, 0f, 1f);
        float v1 = Math.Clamp(1f - maxY / _height, 0f, 1f);

        Span<ImDrawVert> qv = stackalloc ImDrawVert[4];
        // Tint blurred backdrop down to dark frosted glass so child scroll areas stay dark and readable
        const uint blurTint = 0xFF383838;
        qv[0] = new ImDrawVert { pos = new System.Numerics.Vector2(minX, minY), uv = new System.Numerics.Vector2(u0, v0), col = blurTint };
        qv[1] = new ImDrawVert { pos = new System.Numerics.Vector2(maxX, minY), uv = new System.Numerics.Vector2(u1, v0), col = blurTint };
        qv[2] = new ImDrawVert { pos = new System.Numerics.Vector2(maxX, maxY), uv = new System.Numerics.Vector2(u1, v1), col = blurTint };
        qv[3] = new ImDrawVert { pos = new System.Numerics.Vector2(minX, maxY), uv = new System.Numerics.Vector2(u0, v1), col = blurTint };
        Span<ushort> qi = stackalloc ushort[6] { 0, 1, 2, 0, 2, 3 };

        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        fixed (ImDrawVert* pQv = qv)
            GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, 4 * Unsafe.SizeOf<ImDrawVert>(), (IntPtr)pQv);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
        fixed (ushort* pQi = qi)
            GL.BufferSubData(BufferTarget.ElementArrayBuffer, IntPtr.Zero, 6 * sizeof(ushort), (IntPtr)pQi);

        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _blurTexA);
        GL.Scissor((int)minX, _height - (int)maxY, (int)(maxX - minX), (int)(maxY - minY));
        GL.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedShort, IntPtr.Zero);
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

        // Frosted-glass backdrop blur shader + fullscreen quad
        int bvs = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(bvs, BlurVertSrc);
        GL.CompileShader(bvs);
        int bfs = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(bfs, BlurFragSrc);
        GL.CompileShader(bfs);
        _blurShader = GL.CreateProgram();
        GL.AttachShader(_blurShader, bvs);
        GL.AttachShader(_blurShader, bfs);
        GL.LinkProgram(_blurShader);
        GL.DeleteShader(bvs);
        GL.DeleteShader(bfs);

        float[] quad = {
            -1f, -1f, 0f, 0f,
             1f, -1f, 1f, 0f,
             1f,  1f, 1f, 1f,
            -1f, -1f, 0f, 0f,
             1f,  1f, 1f, 1f,
            -1f,  1f, 0f, 1f
        };
        _blurQuadVao = GL.GenVertexArray();
        _blurQuadVbo = GL.GenBuffer();
        GL.BindVertexArray(_blurQuadVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _blurQuadVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, quad.Length * sizeof(float), quad, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 4 * sizeof(float), 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 4 * sizeof(float), 2 * sizeof(float));
        GL.BindVertexArray(0);
    }

    public void Dispose()
    {
        if (_resolveFbo != 0)
        {
            GL.DeleteFramebuffer(_resolveFbo);
            GL.DeleteTexture(_resolveTex);
        }
        if (_blurFboA != 0)
        {
            GL.DeleteFramebuffer(_blurFboA);
            GL.DeleteTexture(_blurTexA);
            GL.DeleteFramebuffer(_blurFboB);
            GL.DeleteTexture(_blurTexB);
        }
        if (_blurQuadVao != 0) GL.DeleteVertexArray(_blurQuadVao);
        if (_blurQuadVbo != 0) GL.DeleteBuffer(_blurQuadVbo);
        if (_blurShader != 0) GL.DeleteProgram(_blurShader);
        GL.DeleteTexture(_fontTex);
        GL.DeleteBuffer(_vbo);
        GL.DeleteBuffer(_ebo);
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_shader);
        ImGui.DestroyContext();
    }
}
