namespace SmartBeam.Core.Imaging;

public static class ImageOps
{
    /// <summary>Separable box blur repeated <paramref name="passes"/> times (approximates a Gaussian).</summary>
    public static GrayImage Blur(GrayImage src, int radius, int passes = 2)
    {
        if (radius <= 0) return src.Clone();
        var a = src.Clone();
        var tmp = new float[src.Data.Length];
        int w = src.Width, h = src.Height;
        for (int p = 0; p < passes; p++)
        {
            // horizontal
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                double sum = 0; int count = 0;
                for (int x = -radius; x <= radius; x++)
                {
                    if (x >= 0 && x < w) { sum += Val(a.Data[row + x]); count++; }
                }
                for (int x = 0; x < w; x++)
                {
                    tmp[row + x] = (float)(sum / Math.Max(1, count));
                    int xo = x - radius, xi = x + radius + 1;
                    if (xo >= 0) { sum -= Val(a.Data[row + xo]); count--; }
                    if (xi < w) { sum += Val(a.Data[row + xi]); count++; }
                }
            }
            // vertical
            for (int x = 0; x < w; x++)
            {
                double sum = 0; int count = 0;
                for (int y = -radius; y <= radius; y++)
                {
                    if (y >= 0 && y < h) { sum += tmp[y * w + x]; count++; }
                }
                for (int y = 0; y < h; y++)
                {
                    a.Data[y * w + x] = (float)(sum / Math.Max(1, count));
                    int yo = y - radius, yi = y + radius + 1;
                    if (yo >= 0) { sum -= tmp[yo * w + x]; count--; }
                    if (yi < h) { sum += tmp[yi * w + x]; count++; }
                }
            }
        }
        return a;
    }

    private static double Val(float v) => float.IsNaN(v) ? 0 : v;

    /// <summary>Pixel-wise a - b, clamped at 0 (used for ambient subtraction on linear data).</summary>
    public static GrayImage SubtractClamped(GrayImage a, GrayImage b)
    {
        if (a.Width != b.Width || a.Height != b.Height) throw new ArgumentException("Size mismatch.");
        if (!a.IsLinear || !b.IsLinear) throw new InvalidOperationException("Ambient subtraction requires linear images.");
        var r = new GrayImage(a.Width, a.Height);
        for (int i = 0; i < r.Data.Length; i++)
        {
            float v = a.Data[i] - b.Data[i];
            r.Data[i] = float.IsNaN(v) ? float.NaN : Math.Max(0, v);
        }
        return r;
    }

    /// <summary>Average of several frames of equal size (temporal averaging; reduces noise and LED PWM beating).</summary>
    public static GrayImage Average(IReadOnlyList<GrayImage> frames)
    {
        if (frames.Count == 0) throw new ArgumentException("No frames.");
        var r = new GrayImage(frames[0].Width, frames[0].Height) { IsLinear = frames.All(f => f.IsLinear) };
        foreach (var f in frames)
        {
            if (f.Width != r.Width || f.Height != r.Height) throw new ArgumentException("Size mismatch.");
            for (int i = 0; i < r.Data.Length; i++) r.Data[i] += f.Data[i];
        }
        float inv = 1f / frames.Count;
        for (int i = 0; i < r.Data.Length; i++) r.Data[i] *= inv;
        return r;
    }

    /// <summary>Fraction of pixels at or above <paramref name="clipLevel"/> (sensor saturation indicator).</summary>
    public static double SaturatedFraction(GrayImage img, float clipLevel)
    {
        int n = 0, total = 0;
        foreach (var v in img.Data)
        {
            if (float.IsNaN(v)) continue;
            total++;
            if (v >= clipLevel) n++;
        }
        return total == 0 ? 0 : (double)n / total;
    }

    /// <summary>Variance of a discrete Laplacian: a standard focus / sharpness proxy (higher = sharper).</summary>
    public static double LaplacianVariance(GrayImage img)
    {
        int w = img.Width, h = img.Height;
        double sum = 0, sum2 = 0; long n = 0;
        for (int y = 1; y < h - 1; y++)
        for (int x = 1; x < w - 1; x++)
        {
            double l = 4 * img[x, y] - img[x - 1, y] - img[x + 1, y] - img[x, y - 1] - img[x, y + 1];
            if (double.IsNaN(l)) continue;
            sum += l; sum2 += l * l; n++;
        }
        if (n == 0) return 0;
        double mean = sum / n;
        return sum2 / n - mean * mean;
    }

    /// <summary>Percentile of non-NaN values (0..100).</summary>
    public static double Percentile(GrayImage img, double p)
    {
        var vals = img.Data.Where(v => !float.IsNaN(v)).ToArray();
        if (vals.Length == 0) return 0;
        Array.Sort(vals);
        int idx = (int)Math.Clamp(Math.Round(p / 100.0 * (vals.Length - 1)), 0, vals.Length - 1);
        return vals[idx];
    }

    /// <summary>Downsample by an integer factor using block averaging.</summary>
    public static GrayImage Downsample(GrayImage src, int factor)
    {
        if (factor <= 1) return src.Clone();
        int w = src.Width / factor, h = src.Height / factor;
        var r = new GrayImage(w, h) { IsLinear = src.IsLinear };
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double s = 0; int c = 0;
            for (int j = 0; j < factor; j++)
            for (int i = 0; i < factor; i++)
            {
                float v = src[x * factor + i, y * factor + j];
                if (!float.IsNaN(v)) { s += v; c++; }
            }
            r[x, y] = c == 0 ? float.NaN : (float)(s / c);
        }
        return r;
    }
}
