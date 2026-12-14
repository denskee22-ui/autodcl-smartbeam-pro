#!/usr/bin/env python3
"""Minimal annotation / correction helper for SmartBeam samples (numpy + stdlib; OpenCV optional).

Subcommands
  summary  --data ROOT                      list samples, beam type, missing labels, validation problems
  validate --data ROOT                      check labels (jsonschema if installed, else built-in checks)
  render   --data ROOT --id ID --out F.png  8-bit overlay: cut-off polyline, elbow (+), hotspot (x), markers
  set      --data ROOT --id ID --annotator A [--beam low|high|none] [--traffic RHT|LHT|none]
           [--elbow X,Y | --no-elbow] [--hotspot X,Y] [--cutoff "X,Y;X,Y;..."] [--flag name=true|false ...]
           (negative values: use the '=' form, e.g. --elbow=-100,800 --cutoff="-1300,700;0,700")
  import-csv --data ROOT --csv F --annotator A   rows: sample_id,field,value (field = beam|traffic|elbow|hotspot|cutoff|flag:<name>)
  gui      --data ROOT --id ID --annotator A    OpenCV window (only if cv2 is installed):
           left click = add cut-off point, right click = set elbow, h = high beam, l = low beam,
           t = toggle traffic side, c = clear cut-off, u = undo last point, s = save, q = quit
  rehash   --data ROOT                       recompute manifest dataset_hash after edits

All coordinates are screen mm (Y up). Every edit regenerates the mask from the polyline and appends to
annotation.history (who, when, what changed). Real samples must then be reviewed by a second person
(set annotation.reviewed_by with --reviewer).
"""
from __future__ import annotations

import argparse
import csv
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import numpy as np  # noqa: E402

from dataset import layout_of, read_image  # noqa: E402
from sb_common import dataset_hash, mm_to_px, px_to_mm, rasterise_cutoff, write_png_gray  # noqa: E402

SCHEMA = Path(__file__).resolve().parent / "annotation_schema.json"


def now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def label_path(root: Path, sid: str) -> Path:
    p = root / "labels" / f"{sid}.json"
    if not p.exists():
        sys.exit(f"no label {p}")
    return p


def load(root: Path, sid: str) -> dict:
    return json.loads(label_path(root, sid).read_text(encoding="utf-8"))


def parse_pt(s: str) -> list[float]:
    x, y = (float(v) for v in s.split(","))
    return [x, y]


def save(root: Path, lab: dict, annotator: str, changes: dict, reviewer: str | None = None) -> None:
    lay = layout_of(lab)
    if lab["images"].get("mask"):
        write_png_gray(root / lab["images"]["mask"], rasterise_cutoff(lay, lab.get("cutoff_polyline_mm")),
                       {"Provenance": lab["provenance"]})
    ann = lab.setdefault("annotation", {"history": []})
    ann.setdefault("history", []).append({"by": annotator, "at": now(), "changes": changes})
    ann["annotator_id"], ann["annotated_at"], ann["tool"] = annotator, now(), "annotate.py"
    if reviewer:
        ann["reviewed_by"] = reviewer
    label_path(root, lab["sample_id"]).write_text(json.dumps(lab, indent=1), encoding="utf-8")
    print(f"saved {lab['sample_id']}: {list(changes)} (run 'rehash' before splitting/training)")


def apply_field(lab: dict, field: str, value: str) -> dict:
    if field == "beam":
        lab["beam_type"] = value
        if value != "low":
            lab["cutoff_polyline_mm"], lab["elbow_mm"] = None, None
    elif field == "traffic":
        lab["traffic_side"] = None if value in ("", "none") else value
    elif field == "elbow":
        lab["elbow_mm"] = None if value in ("", "none") else parse_pt(value)
    elif field == "hotspot":
        lab["hotspot_mm"] = None if value in ("", "none") else parse_pt(value)
    elif field == "cutoff":
        pts = [parse_pt(p) for p in value.split(";") if p.strip()]
        lab["cutoff_polyline_mm"] = sorted(pts, key=lambda q: q[0]) if pts else None
    elif field.startswith("flag:"):
        lab["flags"][field[5:]] = value.strip().lower() in ("1", "true", "yes")
    else:
        raise SystemExit(f"unknown field {field}")
    return {field: value}


def basic_checks(lab: dict) -> list[str]:
    p = []
    for k in ("sample_id", "provenance", "images", "rectification", "station", "lamp_reference_mm", "beam_type", "flags", "ground_truth", "groups"):
        if k not in lab:
            p.append(f"missing {k}")
    if lab.get("beam_type") == "low" and not lab.get("cutoff_polyline_mm"):
        p.append("low beam without cut-off polyline")
    if lab.get("provenance") == "real":
        gt = lab.get("ground_truth") or {}
        if gt.get("source") != "reference_instrument":
            p.append("real sample without reference-instrument ground truth")
        for k in ("instrument_id", "calibration_certificate"):
            if not gt.get(k):
                p.append(f"ground_truth.{k} missing")
        if not (lab.get("consent") or {}).get("consent_record_id"):
            p.append("consent record missing")
        if not (lab.get("annotation") or {}).get("reviewed_by"):
            p.append("not reviewed by a second annotator")
    for k in ("vehicle_id", "lamp_assembly_id", "workshop_id"):
        if not (lab.get("groups") or {}).get(k):
            p.append(f"groups.{k} missing")
    return p


def cmd_validate(root: Path) -> int:
    try:
        import jsonschema  # type: ignore
        schema = json.loads(SCHEMA.read_text(encoding="utf-8"))
        validator = jsonschema.Draft202012Validator(schema)
    except ImportError:
        validator = None
        print("jsonschema not installed - running built-in checks only")
    bad = 0
    for p in sorted((root / "labels").glob("*.json")):
        lab = json.loads(p.read_text(encoding="utf-8"))
        probs = basic_checks(lab)
        if validator:
            probs += [f"schema: {e.message}" for e in validator.iter_errors(lab)]
        if probs:
            bad += 1
            print(f"{p.name}: " + "; ".join(probs))
    print(f"{bad} label(s) with problems")
    return 1 if bad else 0


def cmd_summary(root: Path) -> int:
    for p in sorted((root / "labels").glob("*.json")):
        lab = json.loads(p.read_text(encoding="utf-8"))
        probs = basic_checks(lab)
        print(f"{lab['sample_id']:<20} {lab['provenance']:<9} {lab['beam_type']:<5} {str(lab.get('traffic_side')):<5} "
              f"elbow={'y' if lab.get('elbow_mm') else 'n'} flags={[k for k, v in lab['flags'].items() if v]} {'| ' + '; '.join(probs) if probs else ''}")
    return 0


def overlay(root: Path, lab: dict) -> np.ndarray:
    lay = layout_of(lab)
    img = read_image(root, lab)
    out = (np.clip(img / max(float(img.max()), 1e-6), 0, 1) ** (1 / 2.2) * 200).astype(np.uint8)
    h, w = out.shape

    def dot(xm, ym, val, r=1):
        c, rr = mm_to_px(lay, xm, ym)
        c, rr = int(round(c)), int(round(rr))
        out[max(rr - r, 0):min(rr + r + 1, h), max(c - r, 0):min(c + r + 1, w)] = val

    poly = lab.get("cutoff_polyline_mm") or []
    for (x0, y0), (x1, y1) in zip(poly, poly[1:]):
        for t in np.linspace(0, 1, max(2, int(abs(x1 - x0) / lay["mmPerPixel"]) * 2)):
            dot(x0 + t * (x1 - x0), y0 + t * (y1 - y0), 255, 0)
    if lab.get("elbow_mm"):
        ex, ey = lab["elbow_mm"]
        for d in range(-24, 25, 2):
            dot(ex + d, ey, 255, 0)
            dot(ex, ey + d, 255, 0)
    if lab.get("hotspot_mm"):
        hx, hy = lab["hotspot_mm"]
        for d in range(-16, 17, 2):
            dot(hx + d, hy + d, 230, 0)
            dot(hx + d, hy - d, 230, 0)
    return out


def cmd_gui(root: Path, sid: str, annotator: str) -> int:
    try:
        import cv2  # type: ignore
    except ImportError:
        print("OpenCV (cv2) is not installed, so the click GUI is unavailable.\n"
              "Use 'render' to make an overlay PNG, read coordinates in any image viewer (col,row -> mm: "
              "X = windowXMinMm + col*mmPerPixel, Y = windowYMaxMm - row*mmPerPixel), then apply them with 'set' "
              "or 'import-csv'. To enable the GUI: pip install opencv-python (not opencv-python-headless).")
        return 2
    lab = load(root, sid)
    lay = layout_of(lab)
    pts = [list(p) for p in (lab.get("cutoff_polyline_mm") or [])]
    state = {"elbow": lab.get("elbow_mm"), "beam": lab["beam_type"], "traffic": lab.get("traffic_side")}
    scale = 2

    def on_mouse(ev, x, y, *_):
        xm, ym = px_to_mm(lay, x / scale, y / scale)
        if ev == cv2.EVENT_LBUTTONDOWN:
            pts.append([round(xm, 1), round(ym, 1)])
        elif ev == cv2.EVENT_RBUTTONDOWN:
            state["elbow"] = [round(xm, 1), round(ym, 1)]

    cv2.namedWindow(sid)
    cv2.setMouseCallback(sid, on_mouse)
    while True:
        tmp = dict(lab, cutoff_polyline_mm=sorted(pts, key=lambda q: q[0]) or None, elbow_mm=state["elbow"])
        view = cv2.resize(overlay(root, tmp), None, fx=scale, fy=scale, interpolation=cv2.INTER_NEAREST)
        cv2.putText(view, f"{state['beam']} {state['traffic']} pts={len(pts)}  s=save q=quit", (8, 20),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.5, 255, 1)
        cv2.imshow(sid, view)
        k = cv2.waitKey(30) & 0xFF
        if k == ord("q"):
            break
        if k == ord("u") and pts:
            pts.pop()
        if k == ord("c"):
            pts.clear()
        if k == ord("h"):
            state["beam"] = "high"
        if k == ord("l"):
            state["beam"] = "low"
        if k == ord("t"):
            state["traffic"] = "LHT" if state["traffic"] == "RHT" else "RHT"
        if k == ord("s"):
            changes = {"beam": state["beam"], "traffic": state["traffic"], "elbow": state["elbow"], "cutoff_points": len(pts)}
            lab["beam_type"], lab["traffic_side"] = state["beam"], state["traffic"]
            lab["cutoff_polyline_mm"] = sorted(pts, key=lambda q: q[0]) if state["beam"] == "low" and pts else None
            lab["elbow_mm"] = state["elbow"] if state["beam"] == "low" else None
            save(root, lab, annotator, changes)
    cv2.destroyAllWindows()
    return 0


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="SmartBeam annotation / correction helper")
    sub = ap.add_subparsers(dest="cmd", required=True)
    for name in ("summary", "validate", "rehash", "render", "set", "import-csv", "gui"):
        sp = sub.add_parser(name)
        sp.add_argument("--data", type=Path, required=True)
        if name in ("render", "set", "gui"):
            sp.add_argument("--id", required=True)
        if name in ("set", "import-csv", "gui"):
            sp.add_argument("--annotator", required=True)
        if name in ("set", "import-csv"):
            sp.add_argument("--reviewer")
        if name == "render":
            sp.add_argument("--out", type=Path, required=True)
        if name == "import-csv":
            sp.add_argument("--csv", type=Path, required=True)
        if name == "set":
            sp.add_argument("--beam", choices=["low", "high", "none"])
            sp.add_argument("--traffic", choices=["RHT", "LHT", "none"])
            sp.add_argument("--elbow")
            sp.add_argument("--no-elbow", action="store_true")
            sp.add_argument("--hotspot")
            sp.add_argument("--cutoff")
            sp.add_argument("--flag", action="append", default=[], help="name=true|false")
    a = ap.parse_args(argv)
    root = a.data

    if a.cmd == "summary":
        return cmd_summary(root)
    if a.cmd == "validate":
        return cmd_validate(root)
    if a.cmd == "rehash":
        mp = root / "manifest.json"
        man = json.loads(mp.read_text(encoding="utf-8")) if mp.exists() else {}
        man["dataset_hash"], man["rehashed_at"] = dataset_hash(root), now()
        mp.write_text(json.dumps(man, indent=1), encoding="utf-8")
        print(man["dataset_hash"])
        return 0
    if a.cmd == "render":
        write_png_gray(a.out, overlay(root, load(root, a.id)))
        print(f"wrote {a.out}")
        return 0
    if a.cmd == "gui":
        return cmd_gui(root, a.id, a.annotator)
    if a.cmd == "set":
        lab, changes = load(root, a.id), {}
        for field, val in (("beam", a.beam), ("traffic", a.traffic), ("elbow", a.elbow), ("hotspot", a.hotspot), ("cutoff", a.cutoff)):
            if val is not None:
                changes |= apply_field(lab, field, val)
        if a.no_elbow:
            changes |= apply_field(lab, "elbow", "none")
        for f in a.flag:
            k, _, v = f.partition("=")
            changes |= apply_field(lab, f"flag:{k}", v)
        if not changes and not a.reviewer:
            ap.error("nothing to change")
        save(root, lab, a.annotator, changes, a.reviewer)
        return 0
    if a.cmd == "import-csv":
        by: dict[str, list[tuple[str, str]]] = {}
        with open(a.csv, newline="", encoding="utf-8") as f:
            for row in csv.DictReader(f):
                by.setdefault(row["sample_id"], []).append((row["field"], row["value"]))
        for sid, rows in by.items():
            lab, changes = load(root, sid), {}
            for field, val in rows:
                changes |= apply_field(lab, field, val)
            save(root, lab, a.annotator, changes, a.reviewer)
        return 0
    return 1


if __name__ == "__main__":
    sys.exit(main())
