using SmartBeam.Core.Geometry;

namespace SmartBeam.Core.Measurement;

public sealed record LineFit(double Intercept, double Slope, double InterceptStd, double SlopeStd, double ResidualStd, int N)
{
    public double Y(double x) => Intercept + Slope * x;
}

/// <summary>Continuous two-segment ("hinge") fit: y = a + b·(x−xb) for x &lt; xb, a + c·(x−xb) for x ≥ xb.</summary>
public sealed record HingeFit(double Xb, double A, double LeftSlope, double RightSlope, double AStd, double ResidualStd, int N)
{
    public double Y(double x) => x < Xb ? A + LeftSlope * (x - Xb) : A + RightSlope * (x - Xb);
}

public static class RobustFit
{
    /// <summary>Ordinary least squares y = a + b x with parameter standard errors.</summary>
    public static LineFit Ols(IReadOnlyList<Point2> p)
    {
        int n = p.Count;
        if (n < 3) throw new ArgumentException("Need >= 3 points.");
        double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
        double sxx = 0, sxy = 0;
        foreach (var q in p) { sxx += (q.X - mx) * (q.X - mx); sxy += (q.X - mx) * (q.Y - my); }
        double b = sxx > 1e-12 ? sxy / sxx : 0;
        double a = my - b * mx;
        double sse = p.Sum(q => Math.Pow(q.Y - a - b * q.X, 2));
        double s = Math.Sqrt(sse / Math.Max(1, n - 2));
        double sb = sxx > 1e-12 ? s / Math.Sqrt(sxx) : double.PositiveInfinity;
        double sa = s * Math.Sqrt(1.0 / n + mx * mx / Math.Max(sxx, 1e-12));
        return new LineFit(a, b, sa, sb, s, n);
    }

    /// <summary>RANSAC line fit followed by OLS refinement on inliers.</summary>
    public static (LineFit Fit, List<Point2> Inliers) Ransac(IReadOnlyList<Point2> p, double inlierTol, int iterations = 300, int seed = 12345)
    {
        if (p.Count < 3) throw new ArgumentException("Need >= 3 points.");
        var rng = new Random(seed);   // deterministic: identical input → identical output
        List<Point2> best = [];
        for (int it = 0; it < iterations; it++)
        {
            var a = p[rng.Next(p.Count)];
            var b = p[rng.Next(p.Count)];
            if (Math.Abs(a.X - b.X) < 1e-9) continue;
            double slope = (b.Y - a.Y) / (b.X - a.X);
            double icpt = a.Y - slope * a.X;
            double norm = Math.Sqrt(1 + slope * slope);
            var inl = p.Where(q => Math.Abs(q.Y - icpt - slope * q.X) / norm <= inlierTol).ToList();
            if (inl.Count > best.Count) best = inl;
        }
        if (best.Count < 3) best = p.ToList();
        return (Ols(best), best);
    }

    /// <summary>Removes points deviating from a running median by more than k·MAD (robust pre-filter).</summary>
    public static List<Point2> MedianFilterOutliers(IReadOnlyList<Point2> sortedByX, int halfWindow = 4, double k = 4, double minTol = 1.0)
    {
        var res = new List<Point2>();
        int n = sortedByX.Count;
        for (int i = 0; i < n; i++)
        {
            int lo = Math.Max(0, i - halfWindow), hi = Math.Min(n - 1, i + halfWindow);
            var win = new List<double>();
            for (int j = lo; j <= hi; j++) win.Add(sortedByX[j].Y);
            double med = Median(win);
            double mad = Median(win.Select(v => Math.Abs(v - med)).ToList()) * 1.4826;
            if (Math.Abs(sortedByX[i].Y - med) <= Math.Max(minTol, k * mad)) res.Add(sortedByX[i]);
        }
        return res;
    }

    public static double Median(List<double> v)
    {
        if (v.Count == 0) return double.NaN;
        v.Sort();
        int m = v.Count / 2;
        return v.Count % 2 == 1 ? v[m] : 0.5 * (v[m - 1] + v[m]);
    }

    /// <summary>Exhaustive breakpoint search for the continuous hinge model (3-parameter LS for each candidate).</summary>
    public static HingeFit? Hinge(IReadOnlyList<Point2> p, int minPointsPerSide = 6)
    {
        var s = p.OrderBy(q => q.X).ToList();
        int n = s.Count;
        if (n < 2 * minPointsPerSide) return null;
        HingeFit? best = null; double bestSse = double.MaxValue;
        int step = Math.Max(1, n / 200);
        for (int k = minPointsPerSide; k <= n - minPointsPerSide; k += step)
        {
            double xb = s[k].X;
            var fit = FitHingeAt(s, xb, out double sse);
            if (fit is not null && sse < bestSse) { bestSse = sse; best = fit; }
        }
        if (best is null) return null;
        // Refine breakpoint locally with a finer 1-D search between neighbours.
        double lo = best.Xb - 2 * AvgSpacing(s), hi = best.Xb + 2 * AvgSpacing(s);
        for (int i = 0; i <= 20; i++)
        {
            double xb = lo + (hi - lo) * i / 20.0;
            var fit = FitHingeAt(s, xb, out double sse);
            if (fit is not null && sse < bestSse) { bestSse = sse; best = fit; }
        }
        return best;
    }

    private static double AvgSpacing(List<Point2> s) => s.Count > 1 ? (s[^1].X - s[0].X) / (s.Count - 1) : 1;

    private static HingeFit? FitHingeAt(List<Point2> s, double xb, out double sse)
    {
        // Columns: [1, min(x-xb,0), max(x-xb,0)]
        var ata = new double[3, 3];
        var atb = new double[3];
        int nl = 0, nr = 0;
        foreach (var q in s)
        {
            double u = q.X - xb;
            double[] r = [1, Math.Min(u, 0), Math.Max(u, 0)];
            if (u < 0) nl++; else nr++;
            for (int i = 0; i < 3; i++) { atb[i] += r[i] * q.Y; for (int j = 0; j < 3; j++) ata[i, j] += r[i] * r[j]; }
        }
        sse = double.MaxValue;
        if (nl < 3 || nr < 3) return null;
        double[] x;
        try { x = LinearAlgebra.Solve(ata, atb); } catch (InvalidOperationException) { return null; }
        double e = 0;
        foreach (var q in s)
        {
            double u = q.X - xb;
            double pred = x[0] + x[1] * Math.Min(u, 0) + x[2] * Math.Max(u, 0);
            e += (q.Y - pred) * (q.Y - pred);
        }
        sse = e;
        int n = s.Count;
        double sigma = Math.Sqrt(e / Math.Max(1, n - 3));
        double aStd = sigma * Math.Sqrt(Math.Max(0, Inverse3(ata)[0, 0]));
        return new HingeFit(xb, x[0], x[1], x[2], aStd, sigma, n);
    }

    private static double[,] Inverse3(double[,] m)
    {
        double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
        double A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
        double det = a * A + b * B + c * C;
        if (Math.Abs(det) < 1e-18) return new double[3, 3];
        return new double[,]
        {
            { A / det, -(b * i - c * h) / det, (b * f - c * e) / det },
            { B / det, (a * i - c * g) / det, -(a * f - c * d) / det },
            { C / det, -(a * h - b * g) / det, (a * e - b * d) / det },
        };
    }
}
