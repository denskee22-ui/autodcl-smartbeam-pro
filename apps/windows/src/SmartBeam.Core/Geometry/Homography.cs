namespace SmartBeam.Core.Geometry;

public readonly record struct Point2(double X, double Y)
{
    public static Point2 operator +(Point2 a, Point2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Point2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public override string ToString() => $"({X:F2}, {Y:F2})";
}

/// <summary>
/// 3x3 planar projective transform, row-major, mapping source (x,y) to destination.
/// Estimated with the normalized Direct Linear Transform (Hartley &amp; Zisserman, "Multiple View Geometry", Alg. 4.2).
/// </summary>
public sealed class Homography
{
    public double[] M { get; }

    public Homography(double[] m)
    {
        if (m.Length != 9) throw new ArgumentException("Homography needs 9 elements.");
        M = m;
    }

    public static Homography Identity => new([1, 0, 0, 0, 1, 0, 0, 0, 1]);

    public Point2 Apply(Point2 p)
    {
        double w = M[6] * p.X + M[7] * p.Y + M[8];
        return new((M[0] * p.X + M[1] * p.Y + M[2]) / w, (M[3] * p.X + M[4] * p.Y + M[5]) / w);
    }

    public Homography Inverse()
    {
        var m = M;
        double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
        double A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
        double det = a * A + b * B + c * C;
        if (Math.Abs(det) < 1e-18) throw new InvalidOperationException("Singular homography.");
        double[] inv =
        [
            A / det, -(b * i - c * h) / det, (b * f - c * e) / det,
            B / det, (a * i - c * g) / det, -(a * f - c * d) / det,
            C / det, -(a * h - b * g) / det, (a * e - b * d) / det,
        ];
        return new Homography(inv);
    }

    public static Homography Multiply(Homography p, Homography q)
    {
        var r = new double[9];
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
            r[row * 3 + col] = p.M[row * 3] * q.M[col] + p.M[row * 3 + 1] * q.M[3 + col] + p.M[row * 3 + 2] * q.M[6 + col];
        return new Homography(r);
    }

    /// <summary>Least-squares homography from at least 4 correspondences (src → dst), with point normalization.</summary>
    public static Homography Estimate(IReadOnlyList<Point2> src, IReadOnlyList<Point2> dst)
    {
        if (src.Count != dst.Count || src.Count < 4) throw new ArgumentException("Need >= 4 point correspondences.");
        var (ts, ns) = Normalize(src);
        var (td, nd) = Normalize(dst);

        // Solve with h33 = 1 : A h = b, 2n x 8, via normal equations (well-conditioned after normalization).
        int n = src.Count;
        var ata = new double[8, 8];
        var atb = new double[8];
        Span<double> row = stackalloc double[8];
        for (int k = 0; k < n; k++)
        {
            double x = ns[k].X, y = ns[k].Y, u = nd[k].X, v = nd[k].Y;
            // u = (h0 x + h1 y + h2) / (h6 x + h7 y + 1)
            row[0] = x; row[1] = y; row[2] = 1; row[3] = 0; row[4] = 0; row[5] = 0; row[6] = -u * x; row[7] = -u * y;
            Accumulate(ata, atb, row, u);
            row[0] = 0; row[1] = 0; row[2] = 0; row[3] = x; row[4] = y; row[5] = 1; row[6] = -v * x; row[7] = -v * y;
            Accumulate(ata, atb, row, v);
        }
        var h = LinearAlgebra.Solve(ata, atb);
        var hn = new Homography([h[0], h[1], h[2], h[3], h[4], h[5], h[6], h[7], 1]);
        // Denormalize: H = Td^-1 * Hn * Ts
        var result = Multiply(Multiply(td.Inverse(), hn), ts);
        double s = result.M[8];
        return new Homography(result.M.Select(v => v / s).ToArray());
    }

    private static void Accumulate(double[,] ata, double[] atb, ReadOnlySpan<double> row, double rhs)
    {
        for (int i = 0; i < 8; i++)
        {
            atb[i] += row[i] * rhs;
            for (int j = 0; j < 8; j++) ata[i, j] += row[i] * row[j];
        }
    }

    private static (Homography T, Point2[] pts) Normalize(IReadOnlyList<Point2> p)
    {
        double cx = p.Average(q => q.X), cy = p.Average(q => q.Y);
        double meanDist = p.Average(q => Math.Sqrt((q.X - cx) * (q.X - cx) + (q.Y - cy) * (q.Y - cy)));
        double s = meanDist > 1e-12 ? Math.Sqrt(2) / meanDist : 1;
        var t = new Homography([s, 0, -s * cx, 0, s, -s * cy, 0, 0, 1]);
        return (t, p.Select(t.Apply).ToArray());
    }

    /// <summary>RMS of |H(src) - dst| (units of dst).</summary>
    public double RmsResidual(IReadOnlyList<Point2> src, IReadOnlyList<Point2> dst)
    {
        double s = 0;
        for (int i = 0; i < src.Count; i++) s += Math.Pow((Apply(src[i]) - dst[i]).Length, 2);
        return Math.Sqrt(s / src.Count);
    }
}

public static class LinearAlgebra
{
    /// <summary>Gaussian elimination with partial pivoting. Returns x for A x = b.</summary>
    public static double[] Solve(double[,] a, double[] b)
    {
        int n = b.Length;
        var m = (double[,])a.Clone();
        var x = (double[])b.Clone();
        for (int col = 0; col < n; col++)
        {
            int piv = col;
            for (int r = col + 1; r < n; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[piv, col])) piv = r;
            if (Math.Abs(m[piv, col]) < 1e-14) throw new InvalidOperationException("Singular system (degenerate point layout?).");
            if (piv != col)
            {
                for (int k = 0; k < n; k++) (m[col, k], m[piv, k]) = (m[piv, k], m[col, k]);
                (x[col], x[piv]) = (x[piv], x[col]);
            }
            for (int r = col + 1; r < n; r++)
            {
                double f = m[r, col] / m[col, col];
                if (f == 0) continue;
                for (int k = col; k < n; k++) m[r, k] -= f * m[col, k];
                x[r] -= f * x[col];
            }
        }
        for (int r = n - 1; r >= 0; r--)
        {
            double s = x[r];
            for (int k = r + 1; k < n; k++) s -= m[r, k] * x[k];
            x[r] = s / m[r, r];
        }
        return x;
    }
}
