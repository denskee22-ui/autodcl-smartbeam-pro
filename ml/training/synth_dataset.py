#!/usr/bin/env python3
"""Synthetic rectified-screen dataset generator (numpy + standard library only).

*** EVERY SAMPLE WRITTEN BY THIS SCRIPT IS SYNTHETIC. ***
Synthetic data is useful for pipeline plumbing, unit tests and pre-training. It is NOT evidence of
accuracy and must never be used as (or mixed into) the validation / test split that gates a model.
See ml/README.md.

Beam model: a line-by-line port of SmartBeam.Simulation.SyntheticRenderer.BeamSignal (C#):
  - angles from the lamp reference centre: h = atan2(X - X_L, D) - horizontal aim, v = atan2(Y - Y_L, D)
  - LHT is the mirror image (hs = -h)
  - cos^3 falloff on a flat screen
  - low beam: cut-off at vertical aim + tilt; 15 deg kick-up on the hs > 0 side, rising 1 deg then flat;
    normal-CDF transition with std. dev. = sharpness; core + wide gaussians; glare fraction above the cut-off
  - high beam: core + wide gaussians around (0, vertical aim)
  - Phi() uses the same Abramowitz-Stegun 7.1.26 approximation as the C# code.

Differences from the C# renderer (deliberate, documented):
  - Images are produced directly on the rectified screen grid (no camera projection, no lens distortion,
    no resampling). The C# image-space vignetting is approximated by a mild radial gain on the screen grid.
  - Output is a 16-bit linear PNG (value 65535 == C# clip level 1.0).

Usage:
  python -I ml/training/synth_dataset.py --count 200 --seed 1 --out data/synth_v1
Output layout:
  <out>/images/<id>.png   16-bit linear greyscale rectified screen image
  <out>/masks/<id>.png    8-bit: 0 below cut-off, 1 above cut-off, 255 ignore (high beam / no beam)
  <out>/labels/<id>.json  one sample per annotation_schema.json, provenance "synthetic"
  <out>/manifest.json     generator version, seed, parameter ranges, dataset hash
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))  # sibling modules (python -I does not add the script dir)

import numpy as np  # noqa: E402

from sb_common import (  # noqa: E402
    DEFAULT_LAYOUT, MASK_ABOVE, MASK_BELOW, MASK_IGNORE, dataset_hash, grid_mm, grid_shape, marker_mask,
    write_png_gray,
)

GENERATOR_VERSION = "0.1.0"
SCHEMA_VERSION = "0.1.0"
DEG = math.pi / 180.0
TAN15 = math.tan(15 * DEG)

# Sampling ranges (synthetic only; chosen so that the cut-off normally lies inside the default window).
RANGES = {
    "p_high_beam": 0.25,
    "p_no_beam": 0.05,
    "p_lht": 0.5,
    "inclination_pct": (-3.0, 0.5),
    "horizontal_aim_deg": (-1.5, 1.5),
    "cutoff_sharpness_deg": (0.04, 0.30),
    "cutoff_tilt_deg": (-1.0, 1.0),
    "glare_fraction": (0.002, 0.05),
    "beam_brightness": (0.3, 1.3),
    "ambient_level": (0.0, 0.08),
    "headlamp_to_screen_mm": (5000.0, 10000.0),
    "lamp_height_mm": (550.0, 1050.0),
    "lamp_lateral_offset_mm": (-800.0, 800.0),
    "read_noise": (0.001, 0.005),
    "shot_noise": (0.002, 0.008),
    "vignetting": (0.0, 0.25),
}
EXCESS_SCATTER_GLARE = 0.03  # synthetic flag rule: glare_fraction >= this -> excess_scatter
SATURATION_FRACTION = 0.002  # same threshold as the SATURATED quality code (0.2 % of beam pixels)


def phi(z: np.ndarray) -> np.ndarray:
    """Normal CDF, Abramowitz-Stegun 7.1.26 (identical to SyntheticRenderer.Phi)."""
    x = np.abs(z) / math.sqrt(2.0)
    t = 1.0 / (1.0 + 0.3275911 * x)
    erf = 1.0 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * np.exp(-x * x)
    return np.where(z >= 0, 0.5 * (1.0 + erf), 0.5 * (1.0 - erf))


def angles(p: dict, x: np.ndarray, y: np.ndarray):
    D = p["headlamp_to_screen_mm"]
    h = np.degrees(np.arctan2(x - p["lamp_lateral_offset_mm"], D)) - p["horizontal_aim_deg"]
    v = np.degrees(np.arctan2(y - p["lamp_height_mm"], D))
    hs = h if p["traffic_side"] == "RHT" else -h
    return h, v, hs


def cutoff_v(p: dict, hs: np.ndarray) -> np.ndarray:
    """Vertical angle (deg) of the low-beam cut-off as a function of the mirrored horizontal angle hs."""
    vc = p["vertical_aim_deg"] + math.tan(p["cutoff_tilt_deg"] * DEG) * hs
    return vc + np.where(hs > 0, np.minimum(hs * TAN15, 1.0), 0.0)


def beam_signal(p: dict, x: np.ndarray, y: np.ndarray) -> np.ndarray:
    """Relative illuminance on the screen (port of SyntheticRenderer.BeamSignal)."""
    D = p["headlamp_to_screen_mm"]
    h, v, hs = angles(p, x, y)
    dx = x - p["lamp_lateral_offset_mm"]
    dy = y - p["lamp_height_mm"]
    cos_a = D / np.sqrt(D * D + dx * dx + dy * dy)
    fall = cos_a ** 3
    va = p["vertical_aim_deg"]
    if p["beam_type"] == "high":
        dv = v - va
        core = np.exp(-(h * h) / (2 * 3.5 * 3.5) - dv * dv / (2 * 1.6 * 1.6))
        wide = 0.25 * np.exp(-(h * h) / (2 * 15 * 15) - dv * dv / (2 * 4 * 4))
        return (core + wide) / 1.25 * fall
    vc = cutoff_v(p, hs)
    below = vc - v
    transition = phi(below / max(1e-3, p["cutoff_sharpness_deg"]))
    vrel = v - (va - 1.0)
    core_l = np.exp(-((hs - 1.5) ** 2) / (2 * 4.5 * 4.5) - vrel * vrel / (2 * 1.1 * 1.1))
    wide_l = 0.35 * np.exp(-hs * hs / (2 * 18 * 18) - (v - (va - 2)) ** 2 / (2 * 3.0 * 3.0))
    beam = (core_l + wide_l) / 1.2
    return beam * (transition + p["glare_fraction"] * (1 - transition)) * fall


def angle_to_screen(p: dict, hs_deg: float, v_deg: float) -> list[float]:
    """Mirrored horizontal angle + vertical angle (deg) -> screen (X, Y) mm."""
    D = p["headlamp_to_screen_mm"]
    h = hs_deg if p["traffic_side"] == "RHT" else -hs_deg
    x = p["lamp_lateral_offset_mm"] + D * math.tan((h + p["horizontal_aim_deg"]) * DEG)
    y = p["lamp_height_mm"] + D * math.tan(v_deg * DEG)
    return [round(x, 3), round(y, 3)]


def cutoff_polyline(p: dict, layout: dict) -> list[list[float]]:
    """Cut-off polyline (mm) sampled every ~1 deg across the window, with the exact break points included."""
    D = p["headlamp_to_screen_mm"]
    xs = [layout["windowXMinMm"], layout["windowXMaxMm"]]
    hs_ends = []
    for xe in xs:
        h = math.degrees(math.atan2(xe - p["lamp_lateral_offset_mm"], D)) - p["horizontal_aim_deg"]
        hs_ends.append(h if p["traffic_side"] == "RHT" else -h)
    lo, hi = min(hs_ends), max(hs_ends)
    knots = set(np.round(np.arange(math.floor(lo), math.ceil(hi) + 1, 1.0), 6).tolist())
    knots.update([lo, hi, 0.0, 1.0 / TAN15])
    out = []
    for hs in sorted(k for k in knots if lo <= k <= hi):
        vc = float(cutoff_v(p, np.array([hs]))[0])
        out.append(angle_to_screen(p, hs, vc))
    return sorted(out, key=lambda q: q[0])


def in_window(layout: dict, pt: list[float]) -> bool:
    return layout["windowXMinMm"] <= pt[0] <= layout["windowXMaxMm"] and layout["windowYMinMm"] <= pt[1] <= layout["windowYMaxMm"]


def sample_params(rng: np.random.Generator) -> dict:
    u = lambda key: float(rng.uniform(*RANGES[key]))  # noqa: E731
    r = rng.random()
    beam = "none" if r < RANGES["p_no_beam"] else ("high" if r < RANGES["p_no_beam"] + RANGES["p_high_beam"] else "low")
    incl = u("inclination_pct")
    return {
        "beam_type": beam,
        "traffic_side": "LHT" if rng.random() < RANGES["p_lht"] else "RHT",
        "inclination_pct": incl,
        "vertical_aim_deg": math.degrees(math.atan(incl / 100.0)),
        "horizontal_aim_deg": u("horizontal_aim_deg"),
        "cutoff_sharpness_deg": u("cutoff_sharpness_deg"),
        "cutoff_tilt_deg": u("cutoff_tilt_deg"),
        "glare_fraction": u("glare_fraction"),
        "beam_brightness": u("beam_brightness"),
        "ambient_level": u("ambient_level"),
        "headlamp_to_screen_mm": u("headlamp_to_screen_mm"),
        "lamp_height_mm": u("lamp_height_mm"),
        "lamp_lateral_offset_mm": u("lamp_lateral_offset_mm"),
        "read_noise": u("read_noise"),
        "shot_noise": u("shot_noise"),
        "vignetting": u("vignetting"),
    }


def render(p: dict, layout: dict, rng: np.random.Generator):
    x, y = grid_mm(layout)
    h, w = x.shape
    sig = np.zeros_like(x) if p["beam_type"] == "none" else beam_signal(p, x, y)
    reflect = np.where(marker_mask(layout), 0.06, 0.9)
    cols, rows = np.meshgrid(np.arange(w), np.arange(h))
    cx, cy = (w - 1) / 2.0, (h - 1) / 2.0
    vign = 1 - p["vignetting"] * ((cols - cx) ** 2 + (rows - cy) ** 2) / (cx * cx + cy * cy)
    val = (p["beam_brightness"] * sig + p["ambient_level"]) * reflect * vign
    noise = p["read_noise"] * rng.standard_normal(val.shape) + p["shot_noise"] * np.sqrt(np.maximum(val, 0)) * rng.standard_normal(val.shape)
    raw = val + noise
    clipped = raw >= 1.0
    img = np.clip(raw, 0.0, 1.0)
    return img, sig, clipped, x, y


def make_sample(idx: int, rng: np.random.Generator, layout: dict, out: Path, n_workshops: int) -> dict:
    p = sample_params(rng)
    img, sig, clipped, x, y = render(p, layout, rng)
    sid = f"syn_{idx:06d}"

    # Mask
    if p["beam_type"] == "low":
        _, v, hs = angles(p, x, y)
        mask = np.where(v > cutoff_v(p, hs), MASK_ABOVE, MASK_BELOW).astype(np.uint8)
    else:
        mask = np.full(img.shape, MASK_IGNORE, dtype=np.uint8)

    # Geometry labels
    poly = cutoff_polyline(p, layout) if p["beam_type"] == "low" else None
    elbow = angle_to_screen(p, 0.0, p["vertical_aim_deg"]) if p["beam_type"] == "low" else None
    if elbow is not None and not in_window(layout, elbow):
        elbow = None
    if p["beam_type"] == "high":
        hotspot = angle_to_screen(p, 0.0, p["vertical_aim_deg"])
    elif p["beam_type"] == "low":
        hotspot = angle_to_screen(p, 1.5, p["vertical_aim_deg"] - 1.0)
    else:
        hotspot = None

    # Flags (rules on the synthetic parameters / rendered pixels; documented in the label)
    beam_px = sig > 0.1 * max(float(sig.max()), 1e-12)
    sat_frac = float(clipped[beam_px].mean()) if beam_px.any() else 0.0
    peak = p["beam_brightness"] * float(sig.max())
    flags = {
        "saturated": bool(sat_frac > SATURATION_FRACTION),
        "no_beam": p["beam_type"] == "none",
        "invalid_frame": p["beam_type"] == "none" or bool(sat_frac > SATURATION_FRACTION),
        "irregular_shape": False,  # the analytic model cannot produce irregular patterns
        "excess_scatter": bool(p["beam_type"] == "low" and p["glare_fraction"] >= EXCESS_SCATTER_GLARE),
        "high_ambient": bool(peak > 0 and p["ambient_level"] > 0.25 * peak),
        "elbow_outside_window": bool(p["beam_type"] == "low" and elbow is None),
    }

    vehicle = idx // 2  # two lamps per synthetic "vehicle"
    lamp_side = "left" if idx % 2 == 0 else "right"
    workshop = vehicle % n_workshops  # a vehicle is captured in one workshop (keeps groups splittable)

    img_rel, mask_rel, lab_rel = f"images/{sid}.png", f"masks/{sid}.png", f"labels/{sid}.json"
    tags = {"Provenance": "synthetic", "Software": f"SmartBeam synth_dataset.py {GENERATOR_VERSION}"}
    write_png_gray(out / img_rel, np.round(img * 65535.0).astype(np.uint16), tags)
    write_png_gray(out / mask_rel, mask, tags)

    hh, ww = img.shape
    label = {
        "schema_version": SCHEMA_VERSION,
        "sample_id": sid,
        "provenance": "synthetic",
        "provenance_note": "SYNTHETIC - analytic beam model (port of SyntheticRenderer.cs). Not real data; not validation evidence.",
        "images": {
            "rectified": img_rel,
            "rectified_encoding": "linear_uint16",
            "raw_frame": None,
            "mask": mask_rel,
            "mask_encoding": "0=below cut-off, 1=above cut-off, 255=ignore",
        },
        "rectification": {**{k: layout[k] for k in ("windowXMinMm", "windowXMaxMm", "windowYMinMm", "windowYMaxMm", "mmPerPixel")},
                          "widthPx": ww, "heightPx": hh, "layoutName": layout["name"], "markers": layout["markers"],
                          "homographyRmsMm": 0.0, "calibrationId": None, "intrinsicsRef": None,
                          "note": "ideal synthetic rectification (no camera model)"},
        "station": {"headlamp_to_screen_mm": round(p["headlamp_to_screen_mm"], 3), "floor_offset_mm": 0.0, "camera_to_screen_mm": None},
        "lamp_reference_mm": {"x": round(p["lamp_lateral_offset_mm"], 3), "y": round(p["lamp_height_mm"], 3), "side": lamp_side},
        "beam_type": p["beam_type"],
        "traffic_side": p["traffic_side"] if p["beam_type"] == "low" else None,
        "cutoff_polyline_mm": poly,
        "elbow_mm": elbow,
        "hotspot_mm": hotspot,
        "hotspot_note": "analytic core-gaussian centre of the model, not the image intensity maximum",
        "flags": flags,
        "flag_rules": {
            "saturated": f"> {SATURATION_FRACTION:.3f} of beam pixels (signal > 10 % of max) clipped at 1.0",
            "excess_scatter": f"low beam and glare_fraction >= {EXCESS_SCATTER_GLARE}",
            "high_ambient": "ambient > 25 % of beam peak",
        },
        "ground_truth": {
            "source": "simulation",
            "inclination_pct": None if p["beam_type"] == "none" else round(p["inclination_pct"], 6),
            "horizontal_deg": None if p["beam_type"] == "none" else round(p["horizontal_aim_deg"], 6),
            "instrument_id": None,
            "instrument_model": None,
            "calibration_certificate": None,
            "certificate_valid_until": None,
            "measured_at": None,
        },
        "groups": {"vehicle_id": f"SYN-V{vehicle:05d}", "lamp_assembly_id": f"SYN-V{vehicle:05d}-{lamp_side[0].upper()}",
                   "workshop_id": f"SYN-W{workshop:02d}"},
        "annotation": {"annotator_id": "synth_dataset.py", "annotated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
                       "tool": f"synth_dataset.py {GENERATOR_VERSION}", "reviewed_by": None, "history": []},
        "consent": None,
        "synthetic_parameters": {k: (round(v, 6) if isinstance(v, float) else v) for k, v in p.items()},
    }
    (out / lab_rel).write_text(json.dumps(label, indent=1), encoding="utf-8")
    return label


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Generate a SYNTHETIC rectified-screen dataset (numpy only).")
    ap.add_argument("--count", type=int, required=True, help="number of samples")
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--workshops", type=int, default=3, help="number of synthetic workshop groups")
    ap.add_argument("--layout", type=Path, default=None, help="screen layout JSON (default: ScreenLayout.Default)")
    a = ap.parse_args(argv)
    if a.count < 1:
        ap.error("--count must be >= 1")

    layout = json.loads(a.layout.read_text(encoding="utf-8")) if a.layout else DEFAULT_LAYOUT
    for d in ("images", "masks", "labels"):
        (a.out / d).mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(a.seed)
    counts: dict[str, int] = {}
    flagged: dict[str, int] = {}
    for i in range(a.count):
        lab = make_sample(i, rng, layout, a.out, max(1, a.workshops))
        counts[lab["beam_type"]] = counts.get(lab["beam_type"], 0) + 1
        for k, v in lab["flags"].items():
            flagged[k] = flagged.get(k, 0) + int(v)

    manifest = {
        "provenance": "synthetic",
        "warning": "SYNTHETIC DATA - not real captures; must not be used as validation/test evidence.",
        "generator": "ml/training/synth_dataset.py",
        "generator_version": GENERATOR_VERSION,
        "schema_version": SCHEMA_VERSION,
        "seed": a.seed,
        "count": a.count,
        "grid_shape_hw": list(grid_shape(layout)),
        "layout": layout,
        "parameter_ranges": RANGES,
        "beam_type_counts": counts,
        "flag_counts": flagged,
        "created_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
    }
    manifest["dataset_hash"] = dataset_hash(a.out)
    (a.out / "manifest.json").write_text(json.dumps(manifest, indent=1), encoding="utf-8")
    h, w = grid_shape(layout)
    print(f"[SYNTHETIC] wrote {a.count} samples ({w}x{h} px, {layout['mmPerPixel']} mm/px) to {a.out}")
    print(f"  beam types: {counts}  flags: {flagged}")
    print(f"  dataset_hash: {manifest['dataset_hash']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
