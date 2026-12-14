namespace SmartBeam.Core.Geometry;

/// <summary>
/// Pinhole camera intrinsics plus Brown–Conrady distortion (k1, k2, k3 radial; p1, p2 tangential),
/// the same model used by OpenCV's calibrateCamera. Pixel coordinates: origin at the top-left pixel centre.
/// </summary>
public sealed record CameraIntrinsics(
    int Width, int Height,
    double Fx, double Fy, double Cx, double Cy,
    double K1 = 0, double K2 = 0, double K3 = 0, double P1 = 0, double P2 = 0)
{
    public bool HasDistortion => K1 != 0 || K2 != 0 || K3 != 0 || P1 != 0 || P2 != 0;

    /// <summary>Approximate intrinsics from a horizontal field of view; for simulation and UNCALIBRATED fallback only.</summary>
    public static CameraIntrinsics FromHorizontalFov(int width, int height, double hfovDeg)
    {
        double f = width / 2.0 / Math.Tan(hfovDeg * Math.PI / 360.0);
        return new CameraIntrinsics(width, height, f, f, (width - 1) / 2.0, (height - 1) / 2.0);
    }

    /// <summary>Ideal (undistorted) pixel → distorted pixel (forward model).</summary>
    public Point2 Distort(Point2 ideal)
    {
        if (!HasDistortion) return ideal;
        double x = (ideal.X - Cx) / Fx, y = (ideal.Y - Cy) / Fy;
        var (xd, yd) = DistortNormalized(x, y);
        return new Point2(xd * Fx + Cx, yd * Fy + Cy);
    }

    /// <summary>Distorted pixel → ideal pixel (iterative inverse, converges for moderate distortion).</summary>
    public Point2 Undistort(Point2 distorted, int iterations = 8)
    {
        if (!HasDistortion) return distorted;
        double xd = (distorted.X - Cx) / Fx, yd = (distorted.Y - Cy) / Fy;
        double x = xd, y = yd;
        for (int i = 0; i < iterations; i++)
        {
            var (fx, fy) = DistortNormalized(x, y);
            x -= fx - xd;
            y -= fy - yd;
        }
        return new Point2(x * Fx + Cx, y * Fy + Cy);
    }

    private (double, double) DistortNormalized(double x, double y)
    {
        double r2 = x * x + y * y;
        double radial = 1 + K1 * r2 + K2 * r2 * r2 + K3 * r2 * r2 * r2;
        double xd = x * radial + 2 * P1 * x * y + P2 * (r2 + 2 * x * x);
        double yd = y * radial + P1 * (r2 + 2 * y * y) + 2 * P2 * x * y;
        return (xd, yd);
    }
}
