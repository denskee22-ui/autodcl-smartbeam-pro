namespace SmartBeam.Core.Imaging;

/// <summary>
/// Single-channel floating-point image. Values are expected to be LINEAR relative signal
/// (proportional to sensor exposure) once <see cref="IsLinear"/> is true.
/// Pixel (0,0) is the top-left corner; x grows right, y grows down.
/// </summary>
public sealed class GrayImage
{
    public int Width { get; }
    public int Height { get; }
    public float[] Data { get; }

    /// <summary>True when values are proportional to scene radiance (no tone curve applied).</summary>
    public bool IsLinear { get; set; } = true;

    public GrayImage(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        Data = new float[width * height];
    }

    public GrayImage(int width, int height, float[] data)
    {
        if (data.Length != width * height) throw new ArgumentException("Data length mismatch.");
        Width = width;
        Height = height;
        Data = data;
    }

    public float this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    public GrayImage Clone() => new(Width, Height, (float[])Data.Clone()) { IsLinear = IsLinear };

    /// <summary>Bilinear sample; returns NaN outside the image.</summary>
    public float SampleBilinear(double x, double y)
    {
        if (x < 0 || y < 0 || x > Width - 1 || y > Height - 1) return float.NaN;
        int x0 = (int)x, y0 = (int)y;
        int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        double fx = x - x0, fy = y - y0;
        double a = Data[y0 * Width + x0], b = Data[y0 * Width + x1];
        double c = Data[y1 * Width + x0], d = Data[y1 * Width + x1];
        return (float)((a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy);
    }

    public (float min, float max) MinMax()
    {
        float mn = float.MaxValue, mx = float.MinValue;
        foreach (var v in Data)
        {
            if (float.IsNaN(v)) continue;
            if (v < mn) mn = v;
            if (v > mx) mx = v;
        }
        return (mn, mx);
    }

    /// <summary>Converts 8-bit grayscale bytes with the sRGB transfer function into linear values in [0,1].</summary>
    public static GrayImage FromSrgb8(int width, int height, ReadOnlySpan<byte> pixels)
    {
        var img = new GrayImage(width, height);
        Span<float> lut = stackalloc float[256];
        for (int i = 0; i < 256; i++) lut[i] = (float)Tone.SrgbToLinear(i / 255.0);
        for (int i = 0; i < img.Data.Length; i++) img.Data[i] = lut[pixels[i]];
        img.IsLinear = true;
        return img;
    }

    /// <summary>Encodes to 8-bit sRGB for display (values clipped to [0, whiteLevel]).</summary>
    public byte[] ToSrgb8(float whiteLevel = 1f)
    {
        var bytes = new byte[Data.Length];
        float inv = whiteLevel > 0 ? 1f / whiteLevel : 1f;
        for (int i = 0; i < Data.Length; i++)
        {
            double v = Data[i] * inv;
            if (double.IsNaN(v)) v = 0;
            v = Math.Clamp(v, 0, 1);
            bytes[i] = (byte)Math.Round(Tone.LinearToSrgb(v) * 255);
        }
        return bytes;
    }
}

public static class Tone
{
    public static double SrgbToLinear(double c) =>
        c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    public static double LinearToSrgb(double l) =>
        l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
}
