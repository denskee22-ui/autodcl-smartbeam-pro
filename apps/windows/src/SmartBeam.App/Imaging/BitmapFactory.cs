using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SmartBeam.Core.Imaging;
using SmartBeam.Core.Measurement;

namespace SmartBeam.App.Imaging;

public static class BitmapFactory
{
    public static BitmapSource Gray(GrayImage img, float white = 1f)
    {
        var bytes = img.IsLinear ? img.ToSrgb8(white) : img.Data.Select(v => (byte)Math.Clamp(v * 255, 0, 255)).ToArray();
        var bmp = BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Gray8, null, bytes, img.Width);
        bmp.Freeze();
        return bmp;
    }

    public static BitmapSource Rgb(int w, int h, byte[] rgb)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb24, null, rgb, w * 3);
        bmp.Freeze();
        return bmp;
    }

    public static BitmapSource? FromPng(string path)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.UriSource = new Uri(path);
        b.EndInit();
        b.Freeze();
        return b;
    }

    public static BitmapSource? FromPngBytes(byte[] png)
    {
        using var ms = new System.IO.MemoryStream(png);
        var dec = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var f = dec.Frames[0];
        f.Freeze();
        return f;
    }
}

/// <summary>Draws measurement overlays into an RGB24 heat map (used for saved images and the PDF report).</summary>
public static class OverlayPainter
{
    public static byte[] Paint(BeamAnalysis a, Rectifier geo, LampReference lamp, StationGeometry st, TargetRule? rule)
    {
        var rel = a.RelativeMap!;
        var rgb = Heatmap.ToRgb(rel);
        int w = rel.Width, h = rel.Height;
        double refY = lamp.HeightMm + st.FloorOffsetMm;
        void Px(int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int i = (y * w + x) * 3; rgb[i] = r; rgb[i + 1] = g; rgb[i + 2] = b;
        }
        void HLine(double yMm, byte r, byte g, byte b, int dash)
        {
            var (_, row) = geo.ToPixel(new Core.Geometry.Point2(0, yMm));
            int y = (int)Math.Round(row);
            for (int x = 0; x < w; x++) if (dash == 0 || (x / dash) % 2 == 0) Px(x, y, r, g, b);
        }
        void Line(Core.Geometry.Point2 p, Core.Geometry.Point2 q, byte r, byte g, byte b)
        {
            var (x0, y0) = geo.ToPixel(p); var (x1, y1) = geo.ToPixel(q);
            int n = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                int x = (int)Math.Round(x0 + (x1 - x0) * t), y = (int)Math.Round(y0 + (y1 - y0) * t);
                Px(x, y, r, g, b); Px(x, y + 1, r, g, b);
            }
        }
        if (rule is not null)
        {
            HLine(refY + rule.LowerPercent / 100 * st.HeadlampToScreenMm, 53, 208, 127, 6);
            HLine(refY + rule.UpperPercent / 100 * st.HeadlampToScreenMm, 53, 208, 127, 6);
        }
        HLine(refY, 200, 200, 200, 3);
        var (cx, cy) = geo.ToPixel(new Core.Geometry.Point2(lamp.LateralOffsetMm, refY));
        for (int d = -8; d <= 8; d++) { Px((int)cx + d, (int)cy, 255, 255, 255); Px((int)cx, (int)cy + d, 255, 255, 255); }
        if (a.FlatSegmentMm is { } f) Line(f.A, f.B, 25, 211, 242);
        if (a.KickSegmentMm is { } k) Line(k.A, k.B, 25, 211, 242);
        if (a.HotspotScreenMm is { } hs)
        {
            var (hx, hy) = geo.ToPixel(hs);
            for (int d = -5; d <= 5; d++) { Px((int)hx + d, (int)hy + d, 255, 77, 79); Px((int)hx + d, (int)hy - d, 255, 77, 79); }
        }
        return rgb;
    }
}
