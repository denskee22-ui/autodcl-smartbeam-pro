using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;

namespace SmartBeam.Core.Measurement;

public sealed record AnalyzerSettings
{
    /// <summary>Half width of the per-lamp analysis window, degrees either side of the lamp's V line.</summary>
    public double RoiHalfWidthDeg { get; init; } = 6.0;
    /// <summary>Column must reach this fraction of the beam peak to contribute a cutoff point.</summary>
    public double ColumnMinFraction { get; init; } = 0.15;
    /// <summary>Minimum number of valid cutoff columns before a low-beam result is reported.</summary>
    public int MinCutoffPoints { get; init; } = 20;
    /// <summary>Minimum slope change between segments for an elbow to be accepted (degrees).</summary>
    public double MinElbowAngleDeg { get; init; } = 5.0;
    public double MaxSaturatedFraction { get; init; } = 0.002;
    public double MaxAmbientToPeak { get; init; } = 0.25;
    /// <summary>Minimum peak signal relative to frame clip level for a usable exposure.</summary>
    public double MinPeakOfClip { get; init; } = 0.05;
    /// <summary>High-beam hotspot region: pixels at or above this fraction of the (smoothed) peak.</summary>
    public double HotspotFraction { get; init; } = 0.9;
}

/// <summary>
/// Deterministic beam-pattern analysis on a rectified, ambient-subtracted, LINEAR screen image.
/// All outputs are geometric (positions/angles) or RELATIVE signal ratios — never photometric units.
/// </summary>
public sealed class BeamAnalyzer
{
    private readonly AnalyzerSettings _s;
    public BeamAnalyzer(AnalyzerSettings? settings = null) => _s = settings ?? new AnalyzerSettings();

    public BeamAnalysis Analyze(GrayImage rect, Rectifier geo, BeamType type, TrafficSide side, LampReference lamp,
        StationGeometry station, DataOrigin origin, float clipLevelOfSource = float.NaN, GrayImage? rectifiedRawForSaturation = null,
        UncertaintyModel.Context? uncertaintyContext = null)
    {
        if (!rect.IsLinear) throw new InvalidOperationException("Beam analysis requires a linearised image.");
        var res = new BeamAnalysis { BeamType = type, Lamp = lamp.Side, Origin = origin };
        double D = station.HeadlampToScreenMm;
        double mm = geo.Layout.MmPerPixel;
        double refY = AimMath.ReferenceCentreScreenY(lamp.HeightMm, station.FloorOffsetMm);
        var refPt = new Point2(lamp.LateralOffsetMm, refY);

        // ROI in rectified pixels.
        double halfMm = AimMath.DisplacementMm(_s.RoiHalfWidthDeg, D);
        var (c0, _) = geo.ToPixel(new Point2(refPt.X - halfMm, 0));
        var (c1, _) = geo.ToPixel(new Point2(refPt.X + halfMm, 0));
        int colMin = Math.Clamp((int)Math.Floor(c0), 0, rect.Width - 1);
        int colMax = Math.Clamp((int)Math.Ceiling(c1), 0, rect.Width - 1);
        if (colMax - colMin < 10) { res.Issues.Add(new("ROI", "Lamp reference centre lies outside the calibrated screen window.", true)); return res; }

        // Pixel-scale smoothing: about 0.05° vertically, never below 1 px.
        int blurR = Math.Max(1, (int)Math.Round(AimMath.DisplacementMm(0.05, D) / mm));
        var sm = ImageOps.Blur(rect, blurR, 2);

        double peak = 0; int peakC = -1, peakR = -1;
        for (int r = 0; r < rect.Height; r++)
        for (int c = colMin; c <= colMax; c++)
        {
            float v = sm[c, r];
            if (!float.IsNaN(v) && v > peak) { peak = v; peakC = c; peakR = r; }
        }
        res.PeakSignal = peak;
        if (peakC < 0 || peak <= 0)
        {
            res.Issues.Add(new("NO_BEAM", "No beam signal detected in the lamp window.", true));
            return res;
        }
        if (!float.IsNaN(clipLevelOfSource) && peak < _s.MinPeakOfClip * clipLevelOfSource)
            res.Issues.Add(new("UNDEREXPOSED", "Beam signal is very weak relative to the sensor range; increase exposure.", true));

        if (rectifiedRawForSaturation is not null && !float.IsNaN(clipLevelOfSource))
        {
            int sat = 0, tot = 0;
            for (int r = 0; r < rect.Height; r++)
            for (int c = colMin; c <= colMax; c++)
            {
                float v = rectifiedRawForSaturation[c, r];
                if (float.IsNaN(v)) continue;
                tot++;
                if (v >= 0.995f * clipLevelOfSource) sat++;
            }
            res.SaturatedFraction = tot == 0 ? 0 : (double)sat / tot;
            if (res.SaturatedFraction > _s.MaxSaturatedFraction)
                res.Issues.Add(new("SATURATED", $"Camera overexposure: {res.SaturatedFraction:P1} of beam pixels clipped. Reduce exposure.", true));
        }

        // Relative map, normalised to the peak (labelled RELATIVE everywhere downstream).
        var rel = new GrayImage(rect.Width, rect.Height);
        for (int i = 0; i < rel.Data.Length; i++) rel.Data[i] = float.IsNaN(sm.Data[i]) ? float.NaN : (float)(sm.Data[i] / peak);
        res.RelativeMap = rel;

        // Hotspot: centroid of the region at or above HotspotFraction of a heavier-smoothed peak (≈0.25°).
        int hsR = Math.Max(1, (int)Math.Round(AimMath.DisplacementMm(0.25, D) / mm));
        var hs = ImageOps.Blur(rect, hsR, 2);
        double hsPeak = 0;
        for (int r = 0; r < rect.Height; r++) for (int c = colMin; c <= colMax; c++) { float v = hs[c, r]; if (!float.IsNaN(v) && v > hsPeak) hsPeak = v; }
        double sw = 0, sx = 0, sy = 0;
        for (int r = 0; r < rect.Height; r++)
        for (int c = colMin; c <= colMax; c++)
        {
            float v = hs[c, r];
            if (float.IsNaN(v) || v < _s.HotspotFraction * hsPeak) continue;
            double w = v - _s.HotspotFraction * hsPeak;
            sw += w; sx += w * c; sy += w * r;
        }
        if (sw > 0)
        {
            var hp = geo.ToScreen(sx / sw, sy / sw);
            res.HotspotScreenMm = hp;
            res.HotspotHorizontalDeg = AimMath.AngleDeg(hp.X - refPt.X, D);
            res.HotspotVerticalDeg = AimMath.AngleDeg(hp.Y - refPt.Y, D);
        }

        double fitStdMm;
        if (type == BeamType.LowBeam)
        {
            if (!AnalyzeCutoff(sm, rect, geo, colMin, colMax, peak, refPt, D, side, res, out fitStdMm)) return res;
        }
        else
        {
            if (res.HotspotScreenMm is null) { res.Issues.Add(new("NO_HOTSPOT", "High-beam centre could not be located.", true)); return res; }
            res.VerticalDisplacementMm = res.HotspotScreenMm.Value.Y - refPt.Y;
            res.HorizontalDisplacementMm = res.HotspotScreenMm.Value.X - refPt.X;
            res.HorizontalAngleDeg = res.HotspotHorizontalDeg;
            // Spread of centroid between 85 % and 95 % thresholds as a shape-sensitivity estimate.
            fitStdMm = Math.Max(mm / Math.Sqrt(12), CentroidSpread(hs, geo, colMin, colMax, hsPeak));
        }

        res.InclinationPercent = AimMath.InclinationPercent(res.VerticalDisplacementMm, D);
        res.VerticalAngleDeg = AimMath.AngleDeg(res.VerticalDisplacementMm, D);
        UncertaintyModel.Apply(res, fitStdMm, mm, station, lamp, uncertaintyContext);
        return res;
    }

    private bool AnalyzeCutoff(GrayImage sm, GrayImage rect, Rectifier geo, int colMin, int colMax, double peak, Point2 refPt,
        double D, TrafficSide side, BeamAnalysis res, out double fitStdMm)
    {
        fitStdMm = double.NaN;
        double mm = geo.Layout.MmPerPixel;
        int step01 = Math.Max(1, (int)Math.Round(AimMath.DisplacementMm(0.1, D) / mm)); // 0.1° vertical step in rows
        var pts = new List<Point2>();
        var sharp = new List<double>();
        for (int c = colMin; c <= colMax; c++)
        {
            double colMax_ = 0;
            for (int r = 0; r < sm.Height; r++) { float v = sm[c, r]; if (!float.IsNaN(v) && v > colMax_) colMax_ = v; }
            if (colMax_ < _s.ColumnMinFraction * peak) continue;

            // Cutoff = strongest bright-below / dark-above transition (rows grow downward = screen Y decreases).
            double bestG = 0; int bestR = -1;
            for (int r = 1; r < sm.Height - 1; r++)
            {
                float a = sm[c, r - 1], b = sm[c, r + 1];
                if (float.IsNaN(a) || float.IsNaN(b)) continue;
                double g = b - a;
                if (g > bestG) { bestG = g; bestR = r; }
            }
            if (bestR < 2 || bestR > sm.Height - 3 || bestG < 0.08 * colMax_) continue;
            // Sub-pixel parabolic peak of gradient.
            double gm = sm[c, bestR] - sm[c, bestR - 2], gp = sm[c, bestR + 2] - sm[c, bestR];
            double denom = gm - 2 * bestG + gp;
            double off = Math.Abs(denom) > 1e-12 ? 0.5 * (gm - gp) / denom : 0;
            off = Math.Clamp(off, -1, 1);
            pts.Add(geo.ToScreen(c, bestR + off));

            // Relative sharpness index: max over rows of log10(S(row+Δ)/S(row)) around the cutoff (Δ = 0.1°).
            double gmax = double.NaN;
            int win = 5 * step01;
            for (int r = Math.Max(0, bestR - win); r <= Math.Min(rect.Height - 1 - step01, bestR + win); r++)
            {
                double above = sm[c, r], below = sm[c, r + step01];
                if (double.IsNaN(above) || double.IsNaN(below)) continue;
                double floor = 1e-4 * peak;
                double gi = Math.Log10(Math.Max(below, floor) / Math.Max(above, floor));
                if (double.IsNaN(gmax) || gi > gmax) gmax = gi;
            }
            if (!double.IsNaN(gmax)) sharp.Add(gmax);
        }

        if (pts.Count < _s.MinCutoffPoints)
        {
            res.Issues.Add(new("NO_CUTOFF", $"Cut-off not detected ({pts.Count} valid columns, need {_s.MinCutoffPoints}). Check beam type and lamp selection.", true));
            return false;
        }

        var clean = RobustFit.MedianFilterOutliers(pts.OrderBy(p => p.X).ToList(), 4, 4, 2 * mm);
        res.CutoffPointsMm = clean;
        res.CutoffSharpnessIndex = sharp.Count > 0 ? RobustFit.Median(sharp) : null;

        // 1) Horizontal part = largest straight consensus set (RANSAC). It spans the widest angle of an asymmetric cut-off.
        double tolMm = Math.Max(2 * mm, AimMath.DisplacementMm(0.03, D));
        var (flat, flatInl) = RobustFit.Ransac(clean, tolMm);
        var elbowFit = LocateElbow(clean, flat, tolMm, D, out bool kickRight);
        double minDiff = Math.Tan(_s.MinElbowAngleDeg * Math.PI / 180);
        bool elbow = elbowFit is not null && Math.Abs(elbowFit.RightSlope - elbowFit.LeftSlope) >= minDiff;

        if (elbow)
        {
            var h = elbowFit!;
            // Refit the horizontal part using only points clearly on the flat side (≥ 0.25° from the elbow), removing kick-up bias.
            double margin = AimMath.DisplacementMm(0.25, D);
            var flatSide = flatInl.Where(p => kickRight ? p.X < h.Xb - margin : p.X > h.Xb + margin).ToList();
            if (flatSide.Count >= 10) { flat = RobustFit.Ols(flatSide); flatInl = flatSide; }
            if (kickRight != (side == TrafficSide.RightHand))
                res.Issues.Add(new("PATTERN_SIDE", "Elbow orientation does not match the selected traffic side. Verify LHT/RHT setting or lamp configuration.", false));
            // Cut-off height is read on the horizontal part at the elbow abscissa (uses all flat points; lower variance than the hinge apex).
            double yCut = flat.Y(h.Xb);
            double mx = flatInl.Average(p => p.X);
            res.CutoffFound = true;
            res.ElbowScreenMm = new Point2(h.Xb, yCut);
            res.VerticalDisplacementMm = yCut - refPt.Y;
            res.HorizontalDisplacementMm = h.Xb - refPt.X;
            res.HorizontalAngleDeg = AimMath.AngleDeg(h.Xb - refPt.X, D);
            res.CutoffTiltDeg = Math.Atan(flat.Slope) * 180 / Math.PI;
            double fx = kickRight ? flatInl.Min(p => p.X) : flatInl.Max(p => p.X);
            res.FlatSegmentMm = (new Point2(fx, flat.Y(fx)), new Point2(h.Xb, yCut));
            // Kick-up drawn with the locally fitted slope over the range actually used for the fit (≈1°).
            double kickSlope = kickRight ? h.RightSlope : h.LeftSlope;
            double dxKick = (kickRight ? 1 : -1) * AimMath.DisplacementMm(1.0, D);
            res.KickSegmentMm = (new Point2(h.Xb, yCut), new Point2(h.Xb + dxKick, yCut + kickSlope * dxKick));
            fitStdMm = Math.Sqrt(Math.Pow(flat.ResidualStd, 2) / flat.N + Math.Pow((h.Xb - mx) * flat.SlopeStd, 2));
        }
        else
        {
            // Flat cut-off without a detectable elbow (e.g. symmetric/flat-top patterns): evaluate the line at the V line.
            var (line, inl) = (flat, flatInl);
            res.CutoffFound = true;
            double yAtV = line.Y(refPt.X);
            res.VerticalDisplacementMm = yAtV - refPt.Y;
            res.CutoffTiltDeg = Math.Atan(line.Slope) * 180 / Math.PI;
            double xMin = inl.Min(p => p.X), xMax = inl.Max(p => p.X);
            res.FlatSegmentMm = (new Point2(xMin, line.Y(xMin)), new Point2(xMax, line.Y(xMax)));
            double dx = refPt.X - inl.Average(p => p.X);
            fitStdMm = Math.Sqrt(Math.Pow(line.ResidualStd, 2) / inl.Count + Math.Pow(dx * line.SlopeStd, 2));
            res.Issues.Add(new("NO_ELBOW", "No elbow detected; horizontal aim not evaluated from the cut-off.", false));
        }

        // Smoothing correlates neighbouring columns: inflate the statistical fit error (conservative).
        fitStdMm *= Math.Sqrt(2 * Math.Max(1, (int)Math.Round(AimMath.DisplacementMm(0.05, D) / mm)) + 1);
        return true;
    }

    /// <summary>
    /// 2) The elbow is where the cut-off leaves the horizontal part upward. Find the first run of points persistently above
    /// the flat line on the rising side, then fit a local hinge over [departure − 3°, departure + 1°] (excludes any upper shoulder).
    /// </summary>
    private static HingeFit? LocateElbow(List<Point2> pts, LineFit flat, double tolMm, double D, out bool kickRight)
    {
        kickRight = true;
        var above = pts.Where(p => p.Y - flat.Y(p.X) > 2 * tolMm).ToList();
        var inl = pts.Where(p => Math.Abs(p.Y - flat.Y(p.X)) <= tolMm).ToList();
        if (above.Count < 6 || inl.Count < 6) return null;
        double medInl = RobustFit.Median(inl.Select(p => p.X).ToList());
        kickRight = above.Count(p => p.X > medInl) >= above.Count(p => p.X < medInl);
        bool kr = kickRight;

        var ordered = (kickRight ? pts.OrderBy(p => p.X) : pts.OrderByDescending(p => p.X)).ToList();
        const int run = 5;
        double? dep = null;
        for (int i = 0; i + run <= ordered.Count; i++)
        {
            if (kr ? ordered[i].X < medInl : ordered[i].X > medInl) continue;
            bool allAbove = true;
            for (int j = i; j < i + run; j++) if (ordered[j].Y - flat.Y(ordered[j].X) <= tolMm) { allAbove = false; break; }
            if (allAbove) { dep = ordered[i].X; break; }
        }
        if (dep is null) return null;
        double back = AimMath.DisplacementMm(3.0, D), fwd = AimMath.DisplacementMm(1.0, D);
        var sub = pts.Where(p => kr ? (p.X >= dep - back && p.X <= dep + fwd) : (p.X <= dep + back && p.X >= dep - fwd)).ToList();
        return RobustFit.Hinge(sub, 4);
    }

    private double CentroidSpread(GrayImage hs, Rectifier geo, int colMin, int colMax, double peak)
    {
        Point2? C(double f)
        {
            double sw = 0, sx = 0, sy = 0;
            for (int r = 0; r < hs.Height; r++)
            for (int c = colMin; c <= colMax; c++)
            {
                float v = hs[c, r];
                if (float.IsNaN(v) || v < f * peak) continue;
                sw += v; sx += v * c; sy += v * r;
            }
            return sw > 0 ? geo.ToScreen(sx / sw, sy / sw) : null;
        }
        var a = C(0.85); var b = C(0.95);
        return a is null || b is null ? geo.Layout.MmPerPixel : Math.Abs(a.Value.Y - b.Value.Y) / 2;
    }
}
