using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;

namespace SmartBeam.Core.Measurement;

public sealed record MarkerBlob(Point2 CentroidPx, int AreaPx, double FillRatio);

public sealed record MarkerMatch(ScreenMarker Marker, Point2 ImagePx);

/// <summary>
/// Detects dark circular fiducials on a bright matte screen (reference frame captured with ambient lighting, headlamps off).
/// Deterministic: adaptive threshold → connected components → shape filter → layout matching.
/// Known limitation: the centroid of a circle's perspective image is biased by a fraction of a pixel; acceptable for
/// small dots and quantified in the calibration residual.
/// </summary>
public static class MarkerDetector
{
    public static List<MarkerBlob> FindBlobs(GrayImage img, int minArea = 12, int maxArea = 40000)
    {
        int w = img.Width, h = img.Height;
        int radius = Math.Max(8, Math.Min(w, h) / 20);
        var local = ImageOps.Blur(img, radius, 2);
        var mask = new bool[w * h];
        for (int i = 0; i < mask.Length; i++)
        {
            float v = img.Data[i], m = local.Data[i];
            mask[i] = !float.IsNaN(v) && m > 1e-4 && v < 0.55f * m;
        }

        var visited = new bool[w * h];
        var blobs = new List<MarkerBlob>();
        var stack = new Stack<int>();
        for (int start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || visited[start]) continue;
            visited[start] = true;
            stack.Push(start);
            double sw = 0, sx = 0, sy = 0;
            int area = 0, minX = int.MaxValue, maxX = 0, minY = int.MaxValue, maxY = 0;
            bool touchesBorder = false;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int x = p % w, y = p / w;
                area++;
                double weight = Math.Max(1e-6, local.Data[p] - img.Data[p]);
                sw += weight; sx += weight * x; sy += weight * y;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                if (x == 0 || y == 0 || x == w - 1 || y == h - 1) touchesBorder = true;
                if (x > 0) Visit(p - 1);
                if (x < w - 1) Visit(p + 1);
                if (y > 0) Visit(p - w);
                if (y < h - 1) Visit(p + w);
            }
            if (touchesBorder || area < minArea || area > maxArea) continue;
            int bw = maxX - minX + 1, bh = maxY - minY + 1;
            double aspect = (double)bw / bh;
            double fill = (double)area / (bw * bh);
            if (aspect < 0.4 || aspect > 2.5 || fill < 0.55 || fill > 0.95) continue;
            blobs.Add(new MarkerBlob(new Point2(sx / sw, sy / sw), area, fill));

            void Visit(int q)
            {
                if (mask[q] && !visited[q]) { visited[q] = true; stack.Push(q); }
            }
        }
        return blobs;
    }

    /// <summary>
    /// Matches blobs to the layout. The four extreme layout markers are paired with the four extreme blobs
    /// (camera roll must be within ±30°, verified by the IMU), then remaining markers are assigned by reprojection.
    /// </summary>
    public static List<MarkerMatch>? Match(IReadOnlyList<MarkerBlob> blobs, ScreenLayout layout, CameraIntrinsics intr, double maxReprojPx = 12)
    {
        if (blobs.Count < 4 || layout.Markers.Count < 4) return null;
        var pts = blobs.Select(b => intr.Undistort(b.CentroidPx)).ToList();

        // Image y is down, screen Y is up → top-left in image is (min x+y); in screen it is (min X - Y).
        Point2 PickImg(Func<Point2, double> key) => pts.MaxBy(key);
        ScreenMarker PickScr(Func<ScreenMarker, double> key) => layout.Markers.MaxBy(key)!;

        var imgCorners = new[] { PickImg(p => -p.X - p.Y), PickImg(p => p.X - p.Y), PickImg(p => p.X + p.Y), PickImg(p => -p.X + p.Y) };
        var scrCorners = new[] { PickScr(m => -m.XMm + m.YMm), PickScr(m => m.XMm + m.YMm), PickScr(m => m.XMm - m.YMm), PickScr(m => -m.XMm - m.YMm) };
        if (imgCorners.Distinct().Count() < 4 || scrCorners.Distinct().Count() < 4) return null;

        Homography h0;
        try { h0 = Homography.Estimate(scrCorners.Select(m => new Point2(m.XMm, m.YMm)).ToList(), imgCorners); }
        catch (InvalidOperationException) { return null; }

        var matches = new List<MarkerMatch>();
        var used = new HashSet<int>();
        foreach (var m in layout.Markers)
        {
            var proj = h0.Apply(new Point2(m.XMm, m.YMm));
            int best = -1; double bestD = double.MaxValue;
            for (int i = 0; i < pts.Count; i++)
            {
                if (used.Contains(i)) continue;
                double d = (pts[i] - proj).Length;
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best >= 0 && bestD <= maxReprojPx)
            {
                used.Add(best);
                matches.Add(new MarkerMatch(m, pts[best]));
            }
        }
        return matches.Count >= 4 ? matches : null;
    }

    public sealed record CalibrationSolve(Homography ScreenToImage, double ResidualRmsMm, int MarkersUsed, IReadOnlyList<MarkerMatch> Matches);

    /// <summary>Full screen registration from a reference frame. Returns null with a reason when it fails.</summary>
    public static (CalibrationSolve? Solve, string? Error) Solve(GrayImage referenceFrame, ScreenLayout layout, CameraIntrinsics intr)
    {
        var blobs = FindBlobs(referenceFrame);
        if (blobs.Count < 4) return (null, $"Only {blobs.Count} marker candidates found; need at least 4. Check screen lighting and marker visibility.");
        var matches = Match(blobs, layout, intr);
        if (matches is null) return (null, "Markers could not be matched to the screen layout. Check that all markers are in view and the device roll is small.");
        var scr = matches.Select(m => new Point2(m.Marker.XMm, m.Marker.YMm)).ToList();
        var img = matches.Select(m => m.ImagePx).ToList();
        var h = Homography.Estimate(scr, img);
        // Residual in screen millimetres (inverse mapping of detected points).
        var inv = h.Inverse();
        double residual = matches.Count > 4 ? inv.RmsResidual(img, scr) : double.NaN;
        return (new CalibrationSolve(h, residual, matches.Count, matches), null);
    }
}
