using System;
using OpenTK.Graphics.OpenGL4;

namespace Voidforge.Render;

/// <summary>
/// Generates high-resolution (1024x1024) procedural PBR texture sets at startup with mipmaps & 16x anisotropic filtering:
/// - Hull Plating: Albedo, Tangent Normal, Roughness/Metallic/AO (RMA), Emissive Tech Windows/Lights
/// - Asteroid Rock: Albedo, Tangent Normal, Roughness/Cavity/VeinMask
/// - Gas Giant Planet: 1024x512 Storm Band Albedo + Cloud Normal
/// </summary>
public sealed class ProceduralTextureSet : IDisposable
{
    public int HullAlbedo { get; private set; }
    public int HullNormal { get; private set; }
    public int HullRma { get; private set; }
    public int HullEmissive { get; private set; }

    public int RockAlbedo { get; private set; }
    public int RockNormal { get; private set; }
    public int RockRma { get; private set; }

    public int PlanetAlbedo { get; private set; }
    public int PlanetNormal { get; private set; }

    public void GenerateAll()
    {
        GenerateHullTextures(1024);
        GenerateRockTextures(1024);
        GeneratePlanetTextures(1024, 512);
    }

    private void GenerateHullTextures(int size)
    {
        var albedo = new byte[size * size * 4];
        var rma = new byte[size * size * 4];
        var emissive = new byte[size * size * 4];
        var height = new float[size * size];

        // Multi-scale armor plate grid + rivets + recessed vents + glowing window strips
        var rng = new Random(1337);
        int cells = 16;
        int cellPx = size / cells;
        var cellShade = new float[cells * cells];
        var cellStyle = new int[cells * cells]; // 0=armor plate, 1=dark vent, 2=window strip, 3=tech greeble
        for (int i = 0; i < cells * cells; i++)
        {
            cellShade[i] = 0.72f + (float)rng.NextDouble() * 0.28f;
            double r = rng.NextDouble();
            cellStyle[i] = r < 0.62 ? 0 : r < 0.78 ? 1 : r < 0.90 ? 3 : 2;
        }

        for (int y = 0; y < size; y++)
        {
            int cy = (y / cellPx) % cells;
            int ly = y % cellPx;
            float fy = ly / (float)cellPx;

            for (int x = 0; x < size; x++)
            {
                int cx = (x / cellPx) % cells;
                int lx = x % cellPx;
                float fx = lx / (float)cellPx;

                int cIdx = cy * cells + cx;
                float shade = cellShade[cIdx];
                int style = cellStyle[cIdx];

                // Brushed titanium micro-grain
                float brush = 0.96f + 0.04f * MathF.Sin(x * 0.65f + Hash2(x >> 2, y >> 1) * 6.28f);
                float h = 0.55f;
                float rough = 0.34f;
                float metal = 0.84f;
                float ao = 1.0f;
                float emR = 0f, emG = 0f, emB = 0f;

                // Beveled panel seam border
                int border = Math.Min(Math.Min(lx, cellPx - 1 - lx), Math.Min(ly, cellPx - 1 - ly));
                if (border <= 1)
                {
                    h = 0.12f;
                    ao = 0.35f;
                    rough = 0.78f;
                    shade *= 0.45f;
                }
                else if (border <= 3)
                {
                    h = 0.35f + (border - 1) * 0.1f;
                    ao = 0.72f;
                }
                else
                {
                    // Sub-panel split line
                    if ((cx + cy) % 2 == 0 && Math.Abs(lx - cellPx / 2) <= 0)
                    {
                        h = 0.28f;
                        ao = 0.65f;
                    }

                    // Corner rivets
                    bool nearCorner = (lx == 6 || lx == cellPx - 7) && (ly == 6 || ly == cellPx - 7);
                    if (nearCorner)
                    {
                        h = 0.78f;
                        rough = 0.22f;
                        metal = 0.95f;
                    }

                    if (style == 1 && fy > 0.2f && fy < 0.8f && fx > 0.15f && fx < 0.85f)
                    {
                        // Heat-sink louver vents
                        bool slat = (ly % 6) < 3;
                        h = slat ? 0.65f : 0.18f;
                        ao = slat ? 0.85f : 0.38f;
                        shade *= slat ? 0.62f : 0.35f;
                        rough = 0.55f;
                    }
                    else if (style == 2 && fy > 0.38f && fy < 0.62f && fx > 0.14f && fx < 0.86f)
                    {
                        // Illuminated sci-fi viewport window strip
                        bool pane = (lx % 10) < 7;
                        if (pane)
                        {
                            h = 0.25f;
                            rough = 0.08f;
                            metal = 0.1f;
                            emR = 1.0f; emG = 0.76f; emB = 0.42f;
                        }
                    }
                    else if (style == 3 && fx > 0.22f && fx < 0.78f && fy > 0.22f && fy < 0.78f)
                    {
                        // Raised armored tech greeble hatch
                        h = 0.82f;
                        shade *= 1.06f;
                        rough = 0.28f;
                    }
                }

                int idx = y * size + x;
                height[idx] = h;

                float v = Math.Clamp(shade * brush, 0f, 1f);
                int p = idx * 4;
                albedo[p + 0] = (byte)(v * 232f);
                albedo[p + 1] = (byte)(v * 236f);
                albedo[p + 2] = (byte)(v * 244f);
                albedo[p + 3] = 255;

                rma[p + 0] = (byte)(Math.Clamp(rough, 0.05f, 0.98f) * 255f);
                rma[p + 1] = (byte)(Math.Clamp(metal, 0f, 1f) * 255f);
                rma[p + 2] = (byte)(Math.Clamp(ao, 0f, 1f) * 255f);
                rma[p + 3] = 255;

                emissive[p + 0] = (byte)(emR * 255f);
                emissive[p + 1] = (byte)(emG * 255f);
                emissive[p + 2] = (byte)(emB * 255f);
                emissive[p + 3] = 255;
            }
        }

        var normal = HeightToNormal(height, size, size, 3.8f);
        HullAlbedo = UploadTex2D(albedo, size, size, true);
        HullNormal = UploadTex2D(normal, size, size, false);
        HullRma = UploadTex2D(rma, size, size, false);
        HullEmissive = UploadTex2D(emissive, size, size, true);
    }

    private void GenerateRockTextures(int size)
    {
        var albedo = new byte[size * size * 4];
        var rma = new byte[size * size * 4];
        var height = new float[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = y / (float)size;
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                // Tileable multi-octave volcanic basalt + fractured mineral cracks
                float n1 = TileableFbm(u, v, 6f, 4);
                float n2 = TileableFbm(u + 0.37f, v + 0.61f, 14f, 4);
                float ridge = 1f - MathF.Abs(TileableFbm(u + 0.13f, v + 0.29f, 9f, 3) * 2f - 1f);
                float crack = MathF.Pow(Math.Clamp(ridge, 0f, 1f), 5.0f);

                float h = Math.Clamp(n1 * 0.58f + n2 * 0.28f - crack * 0.42f + 0.18f, 0f, 1f);
                int idx = y * size + x;
                height[idx] = h;

                float rockCol = Math.Clamp(0.24f + n1 * 0.36f + n2 * 0.16f - crack * 0.18f, 0.08f, 0.85f);
                float veinMask = Math.Clamp((crack - 0.38f) * 3.4f, 0f, 1f);
                float ao = Math.Clamp(0.45f + h * 0.55f - crack * 0.3f, 0.2f, 1f);
                float rough = Math.Clamp(0.88f - veinMask * 0.55f - n2 * 0.15f, 0.2f, 0.96f);

                int p = idx * 4;
                albedo[p + 0] = (byte)(rockCol * 235f);
                albedo[p + 1] = (byte)(rockCol * 226f);
                albedo[p + 2] = (byte)(rockCol * 220f);
                albedo[p + 3] = 255;

                rma[p + 0] = (byte)(rough * 255f);      // R = roughness
                rma[p + 1] = (byte)(veinMask * 255f);   // G = glowing ore vein mask
                rma[p + 2] = (byte)(ao * 255f);         // B = cavity AO
                rma[p + 3] = 255;
            }
        }

        var normal = HeightToNormal(height, size, size, 6.2f);
        RockAlbedo = UploadTex2D(albedo, size, size, true);
        RockNormal = UploadTex2D(normal, size, size, false);
        RockRma = UploadTex2D(rma, size, size, false);
    }

    private void GeneratePlanetTextures(int w, int h)
    {
        var albedo = new byte[w * h * 4];
        var height = new float[w * h];

        for (int y = 0; y < h; y++)
        {
            float v = y / (float)h;
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w;
                float turb = TileableFbm(u, v, 5f, 4) * 0.14f + TileableFbm(u * 2f, v * 2f, 8f, 3) * 0.05f;
                float bandCoord = v * 12f + turb * 6.5f;
                float band = MathF.Sin(bandCoord * MathF.PI) * 0.5f + 0.5f;
                float fine = MathF.Sin(bandCoord * 3.7f * MathF.PI + turb * 12f) * 0.5f + 0.5f;

                // Great storm vortex
                float dx = (u - 0.62f) * 2.2f;
                float dy = (v - 0.58f) * 4.5f;
                float storm = MathF.Exp(-(dx * dx + dy * dy) * 7.5f);

                float mix = Math.Clamp(band * 0.65f + fine * 0.25f + storm * 0.45f, 0f, 1f);
                int idx = y * w + x;
                height[idx] = mix;

                float r = 0.22f + mix * 0.68f + storm * 0.18f;
                float g = 0.24f + mix * 0.48f - storm * 0.05f;
                float b = 0.34f + (1f - mix) * 0.36f;

                int p = idx * 4;
                albedo[p + 0] = (byte)(Math.Clamp(r, 0f, 1f) * 255f);
                albedo[p + 1] = (byte)(Math.Clamp(g, 0f, 1f) * 255f);
                albedo[p + 2] = (byte)(Math.Clamp(b, 0f, 1f) * 255f);
                albedo[p + 3] = 255;
            }
        }

        var normal = HeightToNormal(height, w, h, 2.2f);
        PlanetAlbedo = UploadTex2D(albedo, w, h, true);
        PlanetNormal = UploadTex2D(normal, w, h, false);
    }

    private static byte[] HeightToNormal(float[] h, int w, int ht, float strength)
    {
        var outBytes = new byte[w * ht * 4];
        for (int y = 0; y < ht; y++)
        {
            int ym = (y - 1 + ht) % ht;
            int yp = (y + 1) % ht;
            for (int x = 0; x < w; x++)
            {
                int xm = (x - 1 + w) % w;
                int xp = (x + 1) % w;

                float hl = h[y * w + xm];
                float hr = h[y * w + xp];
                float hd = h[ym * w + x];
                float hu = h[yp * w + x];

                float nx = (hl - hr) * strength;
                float ny = (hd - hu) * strength;
                float nz = 1.0f;
                float inv = 1.0f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                nx *= inv; ny *= inv; nz *= inv;

                int p = (y * w + x) * 4;
                outBytes[p + 0] = (byte)((nx * 0.5f + 0.5f) * 255f);
                outBytes[p + 1] = (byte)((ny * 0.5f + 0.5f) * 255f);
                outBytes[p + 2] = (byte)((nz * 0.5f + 0.5f) * 255f);
                outBytes[p + 3] = 255;
            }
        }
        return outBytes;
    }

    private static float Hash2(int x, int y)
    {
        int n = x * 374761393 + y * 668265263;
        n = (n ^ (n >> 13)) * 1274126177;
        return ((n ^ (n >> 16)) & 0x7FFFFFFF) / (float)0x7FFFFFFF;
    }

    private static float TileableValueNoise(float u, float v, int period)
    {
        float gx = u * period;
        float gy = v * period;
        int x0 = ((int)MathF.Floor(gx) % period + period) % period;
        int y0 = ((int)MathF.Floor(gy) % period + period) % period;
        int x1 = (x0 + 1) % period;
        int y1 = (y0 + 1) % period;
        float fx = gx - MathF.Floor(gx);
        float fy = gy - MathF.Floor(gy);
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);

        float a = Hash2(x0, y0);
        float b = Hash2(x1, y0);
        float c = Hash2(x0, y1);
        float d = Hash2(x1, y1);
        return (a + (b - a) * fx) * (1f - fy) + (c + (d - c) * fx) * fy;
    }

    private static float TileableFbm(float u, float v, float basePeriod, int octaves)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        int p = Math.Max(2, (int)basePeriod);
        for (int i = 0; i < octaves; i++)
        {
            sum += TileableValueNoise(u, v, p) * amp;
            norm += amp;
            p *= 2;
            amp *= 0.5f;
        }
        return sum / Math.Max(0.001f, norm);
    }

    private static int UploadTex2D(byte[] rgba, int w, int h, bool srgb)
    {
        int tex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, tex);
        GL.TexImage2D(TextureTarget.Texture2D, 0,
            srgb ? PixelInternalFormat.Srgb8Alpha8 : PixelInternalFormat.Rgba8,
            w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, rgba);
        GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        // 16x Anisotropic Filtering on RTX 3050 for razor-sharp oblique hull & asteroid detail!
        GL.TexParameter(TextureTarget.Texture2D, (TextureParameterName)0x84FE /* GL_TEXTURE_MAX_ANISOTROPY */, 16.0f);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        return tex;
    }

    public void Dispose()
    {
        int[] ids = { HullAlbedo, HullNormal, HullRma, HullEmissive, RockAlbedo, RockNormal, RockRma, PlanetAlbedo, PlanetNormal };
        foreach (int id in ids) if (id != 0) GL.DeleteTexture(id);
    }
}
