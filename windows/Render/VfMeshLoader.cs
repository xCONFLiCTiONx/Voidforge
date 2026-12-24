using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Voidforge.Render;

/// <summary>
/// Loads compact binary .vfmesh assets exported from Blender (VFM1 header + float32[N*9]).
/// Vertex layout: pos(3), normal(3), uv(2), matId(1).
/// </summary>
public static class VfMeshLoader
{
    private static readonly string ModelsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Models");

    public static MeshData LoadOrFallback(string name, Func<MeshData> fallback)
    {
        var loaded = TryLoad(name);
        return loaded ?? fallback();
    }

    public static MeshData? TryLoad(string name)
    {
        try
        {
            string path = Path.Combine(ModelsDir, name + ".vfmesh");
            if (!File.Exists(path)) return null;

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 8) return null;
            if (bytes[0] != (byte)'V' || bytes[1] != (byte)'F' || bytes[2] != (byte)'M' || bytes[3] != (byte)'1')
                return null;

            uint vertCount = BitConverter.ToUInt32(bytes, 4);
            int expectedBytes = checked((int)vertCount * 9 * sizeof(float));
            if (bytes.Length < 8 + expectedBytes) return null;

            var floats = new float[vertCount * 9];
            Buffer.BlockCopy(bytes, 8, floats, 0, expectedBytes);
            return new MeshData(floats);
        }
        catch
        {
            return null;
        }
    }
}
