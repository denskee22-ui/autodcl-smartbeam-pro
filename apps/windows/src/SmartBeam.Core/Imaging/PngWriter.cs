using System.Buffers.Binary;
using System.IO.Compression;

namespace SmartBeam.Core.Imaging;

/// <summary>Minimal dependency-free PNG encoder (8-bit grayscale or RGB) for reports and exports.</summary>
public static class PngWriter
{
    public static byte[] EncodeGray(int w, int h, ReadOnlySpan<byte> gray) => Encode(w, h, gray, 0, 1);
    public static byte[] EncodeRgb(int w, int h, ReadOnlySpan<byte> rgb) => Encode(w, h, rgb, 2, 3);

    private static byte[] Encode(int w, int h, ReadOnlySpan<byte> px, byte colorType, int bpp)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 8; ihdr[9] = colorType;
        Chunk(ms, "IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
        {
            var row = new byte[w * bpp + 1];
            for (int y = 0; y < h; y++)
            {
                row[0] = 0;
                px.Slice(y * w * bpp, w * bpp).CopyTo(row.AsSpan(1));
                z.Write(row);
            }
        }
        Chunk(ms, "IDAT", raw.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint crc = Crc32(t, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] a, byte[] b)
    {
        uint c = 0xFFFFFFFF;
        foreach (var x in a) c = Table[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (var x in b) c = Table[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }
}

/// <summary>Perceptually ordered colour map for RELATIVE signal maps (dark → cyan → yellow → white).</summary>
public static class Heatmap
{
    private static readonly (double t, byte r, byte g, byte b)[] Stops =
    [
        (0.00, 10, 12, 18), (0.05, 20, 30, 70), (0.20, 0, 110, 160), (0.40, 0, 200, 220),
        (0.60, 120, 230, 120), (0.80, 250, 220, 60), (0.95, 255, 120, 40), (1.00, 255, 255, 255),
    ];

    public static (byte R, byte G, byte B) Map(double v)
    {
        if (double.IsNaN(v)) return (0, 0, 0);
        v = Math.Clamp(v, 0, 1);
        for (int i = 1; i < Stops.Length; i++)
        {
            if (v > Stops[i].t) continue;
            var a = Stops[i - 1]; var b = Stops[i];
            double f = (v - a.t) / (b.t - a.t);
            return ((byte)(a.r + (b.r - a.r) * f), (byte)(a.g + (b.g - a.g) * f), (byte)(a.b + (b.b - a.b) * f));
        }
        return (255, 255, 255);
    }

    /// <summary>RGB24 rendering of a relative map (values 0..1). log=true compresses dynamic range for display only.</summary>
    public static byte[] ToRgb(GrayImage rel, bool log = true)
    {
        var rgb = new byte[rel.Width * rel.Height * 3];
        for (int i = 0; i < rel.Data.Length; i++)
        {
            double v = rel.Data[i];
            if (log && !double.IsNaN(v)) v = v <= 1e-3 ? 0 : 1 + Math.Log10(v) / 3.0;
            var (r, g, b) = Map(v);
            rgb[3 * i] = r; rgb[3 * i + 1] = g; rgb[3 * i + 2] = b;
        }
        return rgb;
    }
}
