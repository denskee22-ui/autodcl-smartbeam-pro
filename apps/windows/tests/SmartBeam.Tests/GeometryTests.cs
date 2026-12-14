using SmartBeam.Core.Geometry;
using SmartBeam.Core.Measurement;
using Xunit;

namespace SmartBeam.Tests;

public class GeometryTests
{
    [Theory]
    [InlineData(-100, 10000, -1.0)]
    [InlineData(-275, 10000, -2.75)]
    [InlineData(50, 5000, 1.0)]
    [InlineData(-30, 3000, -1.0)]
    public void InclinationPercent_IsHundredTimesDisplacementOverDistance(double dy, double d, double expected)
        => Assert.Equal(expected, AimMath.InclinationPercent(dy, d), 9);

    [Fact]
    public void OnePercent_Is_0_573_Degrees()
    {
        Assert.Equal(0.5729, AimMath.PercentToDeg(1.0), 3);
        Assert.Equal(-0.5729, AimMath.AngleDeg(-100, 10000), 3);
        Assert.Equal(1.0, AimMath.DegToPercent(AimMath.PercentToDeg(1.0)), 12);
    }

    [Fact]
    public void Distance_MustBePositive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AimMath.InclinationPercent(10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AimMath.AngleDeg(10, -5));
    }

    [Fact]
    public void HeadlampDistance_NotCameraDistance_DrivesInclination()
    {
        // Same 100 mm drop: 1 % at 10 m headlamp distance, regardless of camera at 3 m.
        Assert.Equal(-1.0, AimMath.InclinationPercent(-100, 10000), 9);
        Assert.NotEqual(AimMath.InclinationPercent(-100, 3000), AimMath.InclinationPercent(-100, 10000));
    }

    [Fact]
    public void Homography_RecoversKnownProjective()
    {
        var truth = new Homography([0.8, 0.05, 640, -0.02, -0.75, 900, 0.00002, -0.00001, 1]);
        var src = new List<Point2>();
        for (int i = -2; i <= 2; i++) for (int j = 0; j <= 2; j++) src.Add(new Point2(i * 500, j * 600));
        var dst = src.Select(truth.Apply).ToList();
        var est = Homography.Estimate(src, dst);
        Assert.True(est.RmsResidual(src, dst) < 1e-6);
        var p = new Point2(123, 456);
        Assert.True((est.Inverse().Apply(est.Apply(p)) - p).Length < 1e-6);
    }

    [Fact]
    public void Lens_UndistortInvertsDistort()
    {
        var k = CameraIntrinsics.FromHorizontalFov(1280, 960, 70) with { K1 = -0.08, K2 = 0.01, P1 = 0.0005 };
        var p = new Point2(100, 80);
        var back = k.Undistort(k.Distort(p));
        Assert.True((back - p).Length < 1e-3, $"Round trip error {(back - p).Length}");
    }

    [Fact]
    public void Hinge_FindsElbow()
    {
        var pts = new List<Point2>();
        for (double x = -1000; x <= 600; x += 10)
            pts.Add(new Point2(x, x < 0 ? 600 : 600 + x * Math.Tan(15 * Math.PI / 180)));
        var h = RobustFit.Hinge(pts)!;
        Assert.InRange(h.Xb, -15, 15);
        Assert.InRange(h.A, 598, 602);
        Assert.InRange(h.LeftSlope, -0.01, 0.01);
    }

    [Fact]
    public void Ransac_IgnoresOutliers()
    {
        var pts = Enumerable.Range(0, 100).Select(i => new Point2(i, 2 + 0.1 * i)).ToList();
        pts.Add(new Point2(50, 500)); pts.Add(new Point2(60, -300));
        var (fit, inl) = RobustFit.Ransac(pts, 0.5);
        Assert.Equal(100, inl.Count);
        Assert.Equal(0.1, fit.Slope, 6);
    }
}
