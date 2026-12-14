"""Metric computation for the SmartBeam assist model (numpy only, no torch).

Shared by evaluate.py (model inference path and the --predictions path) and convert_coreml.py (deployment gate).
All numbers produced here describe the data they were computed on. Metrics on synthetic data are
plumbing checks, NOT validation evidence; `summarise()` marks them accordingly.
"""
from __future__ import annotations

import math
from collections import defaultdict

import numpy as np

from sb_common import mm_to_px, px_to_mm

BEAM_CLASSES = ["low", "high", "none"]
TRAFFIC_CLASSES = ["RHT", "LHT"]
FLAG_NAMES = ["saturated", "invalid_frame", "irregular_shape", "excess_scatter"]
EVAL_BAND_MM = (20.0, 120.0)  # columns used on the horizontal side of the elbow, distance from the elbow abscissa


# ----------------------------------------------------------------------------------------------
# Geometry extraction from dense model outputs
# ----------------------------------------------------------------------------------------------
def cutoff_rows(p_above: np.ndarray) -> np.ndarray:
    """Sub-pixel cut-off boundary row per column, from P(above cut-off) (H, W).

    Assumes the dark side is on top: boundary = sum_r P(above) - 0.5 (in row units of pixel centres).
    Columns where the profile is not monotone-ish are not detected here; see `cutoff_column_valid`.
    """
    return p_above.sum(axis=0) - 0.5


def cutoff_column_valid(p_above: np.ndarray, min_contrast: float = 0.8) -> np.ndarray:
    """A column is usable if it has a confident 'above' run at the top and 'below' at the bottom."""
    top = p_above[: max(1, p_above.shape[0] // 20)].mean(axis=0)
    bot = p_above[-max(1, p_above.shape[0] // 20):].mean(axis=0)
    return (top - bot) >= min_contrast


def eval_abscissa(sample: dict) -> tuple[float, int]:
    """X (mm) where the horizontal part of the cut-off is evaluated, and the side (-1 left / +1 right) of the
    horizontal part relative to it.  Spec: elbow abscissa if there is an elbow, else lamp X.
    RHT: horizontal part is LEFT of the elbow (kick-up on the right); LHT mirrored."""
    x = sample["elbow_mm"][0] if sample.get("elbow_mm") else sample["lamp_reference_mm"]["x"]
    side = -1 if sample.get("traffic_side", "RHT") != "LHT" else +1
    return float(x), side


def cutoff_y_from_prob(p_above: np.ndarray, layout: dict, x_eval: float, side: int) -> float | None:
    """Cut-off Y (mm) at x_eval from a line fit over columns 20-120 mm on the horizontal side (None if not found)."""
    rows = cutoff_rows(p_above)
    valid = cutoff_column_valid(p_above)
    mpp = layout["mmPerPixel"]
    c0, _ = mm_to_px(layout, x_eval + side * EVAL_BAND_MM[0], 0)
    c1, _ = mm_to_px(layout, x_eval + side * EVAL_BAND_MM[1], 0)
    lo, hi = int(math.floor(min(c0, c1))), int(math.ceil(max(c0, c1)))
    lo, hi = max(lo, 0), min(hi, p_above.shape[1] - 1)
    if hi < lo:
        return None
    cols = np.arange(lo, hi + 1)
    cols = cols[valid[cols]]
    if cols.size < 3:
        return None
    xs = layout["windowXMinMm"] + cols * mpp
    ys = layout["windowYMaxMm"] - rows[cols] * mpp
    return _line_at(xs, ys, x_eval)


def _line_at(xs: np.ndarray, ys: np.ndarray, x_eval: float) -> float:
    """Least-squares line through the horizontal-part samples, evaluated (extrapolated) at x_eval.
    Removes the bias a tilted cut-off would otherwise add when sampling beside the elbow."""
    k, b = np.polyfit(xs, ys, 1)
    return float(k * x_eval + b)


def cutoff_y_from_polyline(poly: list[list[float]], x_eval: float, side: int) -> float | None:
    if not poly:
        return None
    pts = np.asarray(sorted(poly, key=lambda q: q[0]), dtype=float)
    xs = x_eval + side * np.linspace(EVAL_BAND_MM[0], EVAL_BAND_MM[1], 11)
    if xs.min() < pts[0, 0] or xs.max() > pts[-1, 0]:
        return None
    return _line_at(xs, np.interp(xs, pts[:, 0], pts[:, 1]), x_eval)


def elbow_from_heatmap(hm: np.ndarray, layout: dict, min_peak: float = 0.3, win: int = 3) -> tuple[list[float] | None, float]:
    """Soft-argmax in a (2*win+1)^2 window around the heatmap maximum -> elbow (mm) and peak value."""
    r, c = np.unravel_index(int(np.argmax(hm)), hm.shape)
    peak = float(hm[r, c])
    if peak < min_peak:
        return None, peak
    r0, r1 = max(r - win, 0), min(r + win + 1, hm.shape[0])
    c0, c1 = max(c - win, 0), min(c + win + 1, hm.shape[1])
    patch = np.clip(hm[r0:r1, c0:c1], 0, None)
    rr, cc = np.mgrid[r0:r1, c0:c1]
    s = patch.sum()
    rs, cs = float((rr * patch).sum() / s), float((cc * patch).sum() / s)
    x, y = px_to_mm(layout, cs, rs)
    return [x, y], peak


# ----------------------------------------------------------------------------------------------
# Scalar metrics
# ----------------------------------------------------------------------------------------------
def ece(confidences: np.ndarray, correct: np.ndarray, n_bins: int = 10) -> dict:
    """Expected calibration error with equal-width bins over max-probability confidence."""
    confidences = np.asarray(confidences, float)
    correct = np.asarray(correct, float)
    n = len(confidences)
    if n == 0:
        return {"ece": None, "n": 0, "bins": []}
    edges = np.linspace(0, 1, n_bins + 1)
    total, bins = 0.0, []
    for i in range(n_bins):
        sel = (confidences > edges[i]) & (confidences <= edges[i + 1]) if i else (confidences >= 0) & (confidences <= edges[1])
        k = int(sel.sum())
        if k == 0:
            bins.append({"lo": edges[i], "hi": edges[i + 1], "n": 0})
            continue
        acc, conf = float(correct[sel].mean()), float(confidences[sel].mean())
        total += k / n * abs(acc - conf)
        bins.append({"lo": float(edges[i]), "hi": float(edges[i + 1]), "n": k, "accuracy": acc, "confidence": conf})
    return {"ece": total, "n": n, "bins": bins}


def error_stats(errors: list[float]) -> dict:
    e = np.asarray([v for v in errors if v is not None and np.isfinite(v)], float)
    if e.size == 0:
        return {"n": 0}
    a = np.abs(e)
    return {"n": int(e.size), "mean": float(e.mean()), "std": float(e.std(ddof=1)) if e.size > 1 else None,
            "mae": float(a.mean()), "median_abs": float(np.median(a)), "p95_abs": float(np.percentile(a, 95)), "max_abs": float(a.max())}


def classification(gt: list[str | None], probs: list[dict | None], classes: list[str]) -> dict:
    pairs = [(g, p) for g, p in zip(gt, probs) if g is not None and p]
    if not pairs:
        return {"n": 0}
    conf_mat = {g: {c: 0 for c in classes} for g in classes}
    confs, correct = [], []
    for g, p in pairs:
        pred = max(classes, key=lambda c: p.get(c, 0.0))
        conf_mat.setdefault(g, {c: 0 for c in classes})[pred] += 1
        confs.append(p.get(pred, 0.0))
        correct.append(pred == g)
    return {"n": len(pairs), "accuracy": float(np.mean(correct)), "confusion": conf_mat, "calibration": ece(np.array(confs), np.array(correct))}


def binary_flags(gt: list[dict], pred: list[dict | None], names: list[str] = FLAG_NAMES, thr: float = 0.5) -> dict:
    out = {}
    for f in names:
        tp = fp = fn = tn = 0
        for g, p in zip(gt, pred):
            if p is None or f not in p or f not in g:
                continue
            y, yhat = bool(g[f]), p[f] >= thr
            tp += y and yhat
            fp += (not y) and yhat
            fn += y and not yhat
            tn += (not y) and not yhat
        n = tp + fp + fn + tn
        out[f] = {"n": n, "n_pos": tp + fn, "precision": tp / (tp + fp) if tp + fp else None,
                  "recall": tp / (tp + fn) if tp + fn else None, "accuracy": (tp + tn) / n if n else None}
    return out


# ----------------------------------------------------------------------------------------------
# Per-sample comparison and summary
# ----------------------------------------------------------------------------------------------
def compare_sample(sample: dict, pred: dict) -> dict:
    """Errors for one sample. pred keys (all optional): cutoff_y_mm, elbow_mm, beam_probs, traffic_probs, flag_probs."""
    D = sample["station"]["headlamp_to_screen_mm"]
    row = {"sample_id": sample["sample_id"], "groups": sample["groups"], "provenance": sample["provenance"]}
    if sample["beam_type"] == "low" and sample.get("cutoff_polyline_mm"):
        x_eval, side = eval_abscissa(sample)
        gt_y = cutoff_y_from_polyline(sample["cutoff_polyline_mm"], x_eval, side)
        py = pred.get("cutoff_y_mm")
        if gt_y is not None and py is not None:
            row["cutoff_err_mm"] = py - gt_y
            row["cutoff_err_pct"] = 100.0 * (py - gt_y) / D
        else:
            row["cutoff_missed"] = True
        # Inclination vs ground truth (independent instrument for real data, simulation for synthetic)
        gt_i = sample["ground_truth"].get("inclination_pct")
        if py is not None and gt_i is not None:
            dy = py - sample["lamp_reference_mm"]["y"]
            row["inclination_err_pct"] = 100.0 * dy / D - gt_i
    if sample.get("elbow_mm") and pred.get("elbow_mm"):
        ex, ey = pred["elbow_mm"][0] - sample["elbow_mm"][0], pred["elbow_mm"][1] - sample["elbow_mm"][1]
        row["elbow_err_x_mm"], row["elbow_err_y_mm"], row["elbow_err_mm"] = ex, ey, math.hypot(ex, ey)
    return row


def summarise(samples: list[dict], preds: list[dict], group_keys=("workshop_id", "vehicle_id", "lamp_assembly_id")) -> dict:
    rows = [compare_sample(s, p) for s, p in zip(samples, preds)]
    prov = defaultdict(int)
    for s in samples:
        prov[s["provenance"]] += 1
    real_ref = all(s["provenance"] == "real" and s["ground_truth"].get("source") == "reference_instrument" for s in samples)

    def block(rs):
        return {
            "cutoff_mm": error_stats([r.get("cutoff_err_mm") for r in rs]),
            "cutoff_pct_at_D": error_stats([r.get("cutoff_err_pct") for r in rs]),
            "inclination_vs_ground_truth_pct": error_stats([r.get("inclination_err_pct") for r in rs]),
            "elbow_mm": error_stats([r.get("elbow_err_mm") for r in rs]),
            "cutoff_missed": int(sum(1 for r in rs if r.get("cutoff_missed"))),
        }

    out = {
        "n_samples": len(samples),
        "provenance_counts": dict(prov),
        "contains_synthetic": prov.get("synthetic", 0) > 0,
        "validation_evidence": bool(samples) and real_ref,
        "warning": None if real_ref and samples else
        "NOT VALIDATION EVIDENCE: evaluation set is synthetic or lacks reference-instrument ground truth.",
        **block(rows),
        "beam_type": classification([s["beam_type"] for s in samples], [p.get("beam_probs") for p in preds], BEAM_CLASSES),
        "traffic_side": classification([s["traffic_side"] if s["beam_type"] == "low" else None for s in samples],
                                       [p.get("traffic_probs") for p in preds], TRAFFIC_CLASSES),
        "flags": binary_flags([s["flags"] for s in samples], [p.get("flag_probs") for p in preds]),
        "per_group": {},
    }
    for key in group_keys:
        by = defaultdict(list)
        for r in rows:
            by[r["groups"][key]].append(r)
        out["per_group"][key] = {g: {"n": len(rs), **block(rs)} for g, rs in sorted(by.items())}
    out["per_sample"] = rows
    return out


def agreement(model_rows: list[dict], det_incl: dict[str, float], samples: list[dict]) -> dict:
    """Model vs deterministic pipeline inclination (both vs ground truth) on the same samples."""
    by_id = {s["sample_id"]: s for s in samples}
    det_err, mdl_err, diff = [], [], []
    for r in model_rows:
        sid = r["sample_id"]
        if sid not in det_incl or "inclination_err_pct" not in r:
            continue
        gt = by_id[sid]["ground_truth"].get("inclination_pct")
        if gt is None:
            continue
        de = det_incl[sid] - gt
        det_err.append(de)
        mdl_err.append(r["inclination_err_pct"])
        diff.append(r["inclination_err_pct"] - de)
    return {"n": len(diff), "deterministic_vs_gt_pct": error_stats(det_err), "model_vs_gt_pct": error_stats(mdl_err),
            "model_minus_deterministic_pct": error_stats(diff)}


def deployment_gate(metrics: dict, min_vehicles: int = 30, min_workshops: int = 3) -> tuple[bool, list[str]]:
    """Gate for on-device deployment (see ml/README.md). Returns (passed, reasons_failed).

    Requires: real reference-instrument evaluation data only; enough independent groups; a deterministic-
    pipeline comparison on the same held-out samples; the model's cut-off error not worse than the
    deterministic pipeline's (MAE and p95). There is no absolute accuracy threshold here on purpose:
    absolute acceptance limits belong in VALIDATION.md and are set from the reference-instrument study.
    """
    why = []
    if not metrics.get("validation_evidence"):
        why.append("evaluation data is not exclusively real reference-instrument data")
    pg = metrics.get("per_group", {})
    if len(pg.get("vehicle_id", {})) < min_vehicles:
        why.append(f"fewer than {min_vehicles} held-out vehicles")
    if len(pg.get("workshop_id", {})) < min_workshops:
        why.append(f"fewer than {min_workshops} held-out workshops")
    ag = metrics.get("agreement_with_deterministic")
    if not ag or not ag.get("n"):
        why.append("no comparison with the deterministic pipeline on the same samples")
    else:
        d, m = ag["deterministic_vs_gt_pct"], ag["model_vs_gt_pct"]
        if m.get("mae") is None or d.get("mae") is None or m["mae"] > d["mae"] or m["p95_abs"] > d["p95_abs"]:
            why.append("model inclination error (MAE or p95) is worse than the deterministic pipeline")
    return (not why), why
