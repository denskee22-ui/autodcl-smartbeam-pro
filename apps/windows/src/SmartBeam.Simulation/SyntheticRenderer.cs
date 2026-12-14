using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;
using SmartBeam.Core.Measurement;

namespace SmartBeam.Simulation;

/// <summary>
/// Physically-motivated (not photometrically calibrated) renderer: analytic beam pattern on the screen plane,
/// viewed through a pinhole camera with optional radial distortion, noise and clipping.
/// </summary>
public sealed class SyntheticRenderer
{
    private readonly Random _rng;
    public SyntheticRenderer(int seed = 1) => _rng = new Random(seed);

    public CameraIntrinsics Intrinsics(SimulationParameters p) =>
        CameraIntrinsics.FromHorizontalFov(p.ImageWidth, p.ImageHeight, p.CameraHfovDeg) with { K1 = p.LensK1 };

    /// <summary>Screen (mm, Y up) → ideal image pixel homography from the simulated camera pose.</summary>
    public Homography ScreenToImage(SimulationParameters p)
    {
        var k = Intrinsics(p);
        // Base: camera x = screen X, camera y = −screen Y, camera z = −screen Z (looking at the screen).
        double[,] r0 = { { 1, 0, 0 }, { 0, -1, 0 }, { 0, 0, -1 } };
        var r = Mul(Mul(Mul(Rz(p.CameraRollDeg), Rx(p.CameraPitchDeg)), Ry(p.CameraYawDeg)), r0);
        double[] c = [p.CameraXMm, p.CameraYMm, p.CameraToScreenMm];
        double[] t = [-(r[0, 0] * c[0] + r[0, 1] * c[1] + r[0, 2] * c[2]), -(r[1, 0] * c[0] + r[1, 1] * c[1] + r[1, 2] * c[2]), -(r[2, 0] * c[0] + r[2, 1] * c[1] + r[2, 2] * c[2])];
        // H = K [r1 r2 t]
        double[,] m = { { r[0, 0], r[0, 1], t[0] }, { r[1, 0], r[1, 1], t[1] }, { r[2, 0], r[2, 1], t[2] } };
        double[,] kk = { { k.Fx, 0, k.Cx }, { 0, k.Fy, k.Cy }, { 0, 0, 1 } };
        var h = Mul(kk, m);
        return new Homography([h[0, 0], h[0, 1], h[0, 2], h[1, 0], h[1, 1], h[1, 2], h[2, 0], h[2, 1], h[2, 2]]).Normalised();
    }

    /// <summary>Relative illuminance of the beam on the screen at (X, Y) mm (1.0 ≈ peak).</summary>
    public static double BeamSignal(SimulationParameters p, double xMm, double yMm)
    {
        double D = p.HeadlampToScreenMm;
        double h = Math.Atan2(xMm - p.LampLateralOffsetMm, D) * 180 / Math.PI - p.HorizontalAimDeg;
        double v = Math.Atan2(yMm - p.LampHeightMm, D) * 180 / Math.PI;
        double hs = p.Traffic == TrafficSide.RightHand ? h : -h; // mirror for left-hand traffic
        // cos^3 falloff on a flat screen
        double cosA = D / Math.Sqrt(D * D + Math.Pow(xMm - p.LampLateralOffsetMm, 2) + Math.Pow(yMm - p.LampHeightMm, 2));
        double fall = cosA * cosA * cosA;

        if (p.Beam == BeamType.HighBeam)
        {
            double dv = v - p.VerticalAimDeg;
            double core = Math.Exp(-(h * h) / (2 * 3.5 * 3.5) - dv * dv / (2 * 1.6 * 1.6));
            double wide = 0.25 * Math.Exp(-(h * h) / (2 * 15 * 15) - dv * dv / (2 * 4 * 4));
            return (core + wide) / 1.25 * fall;
        }

        double tilt = Math.Tan(p.CutoffTiltDeg * Math.PI / 180) * hs;
        double vc = p.VerticalAimDeg + tilt;
        if (hs > 0) vc += Math.Min(hs * Math.Tan(15 * Math.PI / 180), 1.0); // 15° kick-up, rising 1° then flat
        double below = vc - v; // > 0 under the cut-off
        double transition = Phi(below / Math.Max(1e-3, p.CutoffSharpnessDeg));
        double vrel = v - (p.VerticalAimDeg - 1.0);
        double coreL = Math.Exp(-Math.Pow(hs - 1.5, 2) / (2 * 4.5 * 4.5) - vrel * vrel / (2 * 1.1 * 1.1));
        double wideL = 0.35 * Math.Exp(-hs * hs / (2 * 18 * 18) - Math.Pow(v - (p.VerticalAimDeg - 2), 2) / (2 * 3.0 * 3.0));
        double beam = (coreL + wideL) / 1.2;
        return beam * (transition + p.GlareFraction * (1 - transition)) * fall;
    }

    /// <summary>Normal CDF (Abramowitz–Stegun 7.1.26 erf approximation, |error| &lt; 1.5e-7).</summary>
    public static double Phi(double z)
    {
        double x = Math.Abs(z) / Math.Sqrt(2);
        double t = 1 / (1 + 0.3275911 * x);
        double erf = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return z >= 0 ? 0.5 * (1 + erf) : 0.5 * (1 - erf);
    }

    public static bool IsMarker(ScreenLayout layout, double x, double y)
    {
        foreach (var m in layout.Markers)
        {
            double dx = x - m.XMm, dy = y - m.YMm, r = m.DiameterMm / 2;
            if (dx * dx + dy * dy <= r * r) return true;
        }
        return false;
    }

    public GrayImage Render(SimulationParameters p, ScreenLayout layout, double flickerPhase = 0)
    {
        var k = Intrinsics(p);
        var inv = ScreenToImage(p).Inverse();
        var img = new GrayImage(p.ImageWidth, p.ImageHeight) { IsLinear = !p.EncodeSrgb };
        double ambient = p.CalibrationLighting ? 0.55 : p.AmbientLevel;
        double beamGain = p.AmbientOnly ? 0 : p.BeamBrightness * (1 + p.FlickerAmplitude * Math.Sin(flickerPhase));
        int w = p.ImageWidth, hgt = p.ImageHeight;
        double cx = (w - 1) / 2.0, cy = (hgt - 1) / 2.0, rmax2 = cx * cx + cy * cy;
        int seedBase = _rng.Next();
        Parallel.For(0, hgt, row =>
        {
            var rng = new Random(seedBase + row);
            for (int col = 0; col < w; col++)
            {
                var ideal = k.Undistort(new Point2(col, row), 4);
                var s = inv.Apply(ideal);
                double reflect = IsMarker(layout, s.X, s.Y) ? 0.06 : 0.9;
                double e = beamGain * BeamSignal(p, s.X, s.Y) + ambient;
                double vign = 1 - 0.25 * ((col - cx) * (col - cx) + (row - cy) * (row - cy)) / rmax2;
                double val = e * reflect * vign;
                double noise = p.ReadNoise * Gauss(rng) + p.ShotNoise * Math.Sqrt(Math.Max(val, 0)) * Gauss(rng);
                val = Math.Clamp(val + noise, 0, 1.0);
                img.Data[row * w + col] = (float)(p.EncodeSrgb ? Tone.LinearToSrgb(val) : val);
            }
        });
        return img;
    }

    private static double Gauss(Random r)
    {
        double u1 = 1 - r.NextDouble(), u2 = r.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static double[,] Rx(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { 1, 0, 0 }, { 0, c, -s }, { 0, s, c } }; }
    private static double[,] Ry(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { c, 0, s }, { 0, 1, 0 }, { -s, 0, c } }; }
    private static double[,] Rz(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new double[,] { { c, -s, 0 }, { s, c, 0 }, { 0, 0, 1 } }; }
    private static double[,] Mul(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int q = 0; q < 3; q++) r[i, j] += a[i, q] * b[q, j];
        return r;
    }
}

internal static class HomographyExt
{
    public static Homography Normalised(this Homography h) => new(h.M.Select(v => v / h.M[8]).ToArray());
}
