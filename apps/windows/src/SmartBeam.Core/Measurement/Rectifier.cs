using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;

namespace SmartBeam.Core.Measurement;

/// <summary>
/// Resamples a camera frame onto a metric grid on the screen plane.
/// Rectified pixel (0,0) is at (WindowXMin, WindowYMax); columns go +X, rows go −Y.
/// Each output sample: screen mm → H → undistorted px → lens forward model → distorted px → bilinear sample.
/// </summary>
public sealed class Rectifier
{
    private readonly int[] _idx0;
    private readonly float[] _fx, _fy;
    private readonly bool[] _valid;
    private readonly int _srcW, _srcH;

    public ScreenLayout Layout { get; }
    public int Width { get; }
    public int Height { get; }

    public Rectifier(StationCalibration cal)
    {
        Layout = cal.Layout;
        var l = cal.Layout;
        Width = (int)Math.Round((l.WindowXMaxMm - l.WindowXMinMm) / l.MmPerPixel) + 1;
        Height = (int)Math.Round((l.WindowYMaxMm - l.WindowYMinMm) / l.MmPerPixel) + 1;
        _srcW = cal.Intrinsics.Width;
        _srcH = cal.Intrinsics.Height;
        int n = Width * Height;
        _idx0 = new int[n]; _fx = new float[n]; _fy = new float[n]; _valid = new bool[n];
        for (int r = 0; r < Height; r++)
        for (int c = 0; c < Width; c++)
        {
            var s = ToScreen(c, r);
            var ideal = cal.ScreenToImage.Apply(s);
            var d = cal.Intrinsics.Distort(ideal);
            int i = r * Width + c;
            if (d.X < 0 || d.Y < 0 || d.X >= _srcW - 1 || d.Y >= _srcH - 1 || double.IsNaN(d.X)) continue;
            int x0 = (int)d.X, y0 = (int)d.Y;
            _idx0[i] = y0 * _srcW + x0;
            _fx[i] = (float)(d.X - x0);
            _fy[i] = (float)(d.Y - y0);
            _valid[i] = true;
        }
    }

    public Point2 ToScreen(double col, double row) =>
        new(Layout.WindowXMinMm + col * Layout.MmPerPixel, Layout.WindowYMaxMm - row * Layout.MmPerPixel);

    public (double Col, double Row) ToPixel(Point2 screenMm) =>
        ((screenMm.X - Layout.WindowXMinMm) / Layout.MmPerPixel, (Layout.WindowYMaxMm - screenMm.Y) / Layout.MmPerPixel);

    public GrayImage Rectify(GrayImage src)
    {
        if (src.Width != _srcW || src.Height != _srcH)
            throw new ArgumentException($"Frame size {src.Width}x{src.Height} does not match calibration {_srcW}x{_srcH}.");
        var dst = new GrayImage(Width, Height) { IsLinear = src.IsLinear };
        var d = src.Data;
        Parallel.For(0, Height, r =>
        {
            for (int c = 0; c < Width; c++)
            {
                int i = r * Width + c;
                if (!_valid[i]) { dst.Data[i] = float.NaN; continue; }
                int p = _idx0[i];
                float fx = _fx[i], fy = _fy[i];
                float top = d[p] * (1 - fx) + d[p + 1] * fx;
                float bot = d[p + _srcW] * (1 - fx) + d[p + _srcW + 1] * fx;
                dst.Data[i] = top * (1 - fy) + bot * fy;
            }
        });
        return dst;
    }
}
