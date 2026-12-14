#!/usr/bin/env python3
"""Offline checkerboard intrinsic calibration (OpenCV) -> JSON for the desktop app's "Import intrinsic calibration".

NOT RUN IN THE AUTHORING ENVIRONMENT (OpenCV not installed there) - only byte-compiled. See ADR-0002.

Output JSON fields (DevicesViewModel.ImportIntrinsics reads deviceId, width, height, fx, fy, cx, cy, k1, k2, k3,
p1, p2, rmsReprojectionPx; the app rejects rmsReprojectionPx > 1.0):
  deviceId, width, height, fx, fy, cx, cy, k1, k2, k3, p1, p2, rmsReprojectionPx, imageCount, lensPosition, date
plus informational extras (ignored by the importer): perImageRmsPx, pattern, squareMm, rejectedImages, opencvVersion.

Distortion model: OpenCV Brown-Conrady (k1, k2, p1, p2, k3) - the same convention SmartBeam.Core implements.
Pixel coordinates: OpenCV convention (centre of the top-left pixel = (0, 0)), as in the measurement spec.

Procedure (see assets/calibration-target/README.md):
  1. Print checkerboard-9x6-25mm.svg at 100 %, mount it FLAT on a rigid board, measure the true square size.
  2. Lock focus at the measurement lens position (the app shows lensPosition) and use the SAME capture format
     and resolution as measurement frames. Disable any digital zoom / stabilisation crop.
  3. Capture >= 15 sharp views covering the whole frame incl. corners, tilted +/-30 deg, at several distances.
  4. python scripts/calibrate_intrinsics.py --images DIR --device-id "iPhone16Pro-A1" --square-mm 25.02 \
        --lens-position 0.73 --out intrinsics_iPhone16Pro-A1.json

  The target RMS reprojection error is < 0.5 px (feasibility study 4.2); this is a target, not a guarantee.
"""
from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

IMAGE_EXT = {".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp"}


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Checkerboard intrinsic calibration -> SmartBeam intrinsics JSON.")
    ap.add_argument("--images", type=Path, required=True, help="folder with calibration images")
    ap.add_argument("--device-id", required=True, help="must match the device id shown in the desktop app")
    ap.add_argument("--pattern", default="9x6", help="inner corners COLSxROWS (default 9x6)")
    ap.add_argument("--square-mm", type=float, default=25.0, help="MEASURED square size in mm")
    ap.add_argument("--lens-position", type=float, default=None, help="locked AVCaptureDevice.lensPosition (0..1)")
    ap.add_argument("--min-images", type=int, default=15)
    ap.add_argument("--reject-factor", type=float, default=3.0,
                    help="drop views whose RMS exceeds this multiple of the median, then recalibrate once")
    ap.add_argument("--fix-k3", action="store_true", help="fix k3 = 0 (recommended if coverage of the corners is poor)")
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args(argv)

    try:
        import cv2  # type: ignore
        import numpy as np
    except ImportError:
        print("OpenCV (cv2) and numpy are required: pip install opencv-python-headless numpy\n"
              "(OpenCV is used only for this offline step; the desktop app does not ship OpenCV - ADR-0002.)",
              file=sys.stderr)
        return 2

    try:
        cols, rows = (int(v) for v in a.pattern.lower().split("x"))
    except ValueError:
        ap.error("--pattern must look like 9x6")
    if a.square_mm <= 0:
        ap.error("--square-mm must be > 0")

    files = sorted(p for p in a.images.iterdir() if p.suffix.lower() in IMAGE_EXT)
    if not files:
        print(f"no images in {a.images}", file=sys.stderr)
        return 1

    objp = np.zeros((rows * cols, 3), np.float32)
    objp[:, :2] = np.mgrid[0:cols, 0:rows].T.reshape(-1, 2) * a.square_mm
    criteria = (cv2.TERM_CRITERIA_EPS + cv2.TERM_CRITERIA_MAX_ITER, 100, 1e-4)
    obj_pts, img_pts, used, rejected = [], [], [], []
    size = None
    for f in files:
        img = cv2.imread(str(f), cv2.IMREAD_GRAYSCALE)
        if img is None:
            rejected.append({"file": f.name, "reason": "unreadable"})
            continue
        if size is None:
            size = img.shape[::-1]
        elif img.shape[::-1] != size:
            rejected.append({"file": f.name, "reason": f"size {img.shape[::-1]} != {size}"})
            continue
        found, corners = False, None
        if hasattr(cv2, "findChessboardCornersSB"):
            found, corners = cv2.findChessboardCornersSB(img, (cols, rows), flags=cv2.CALIB_CB_EXHAUSTIVE + cv2.CALIB_CB_ACCURACY)
        if not found:
            found, corners = cv2.findChessboardCorners(img, (cols, rows), cv2.CALIB_CB_ADAPTIVE_THRESH + cv2.CALIB_CB_NORMALIZE_IMAGE)
            if found:
                corners = cv2.cornerSubPix(img, corners, (11, 11), (-1, -1), criteria)
        if not found:
            rejected.append({"file": f.name, "reason": "pattern not found"})
            continue
        obj_pts.append(objp)
        img_pts.append(corners.astype(np.float32))
        used.append(f.name)

    if len(used) < a.min_images:
        print(f"only {len(used)} usable views (< {a.min_images}); capture more. Rejected: {rejected}", file=sys.stderr)
        return 1

    flags = cv2.CALIB_FIX_K3 if a.fix_k3 else 0

    def calibrate(op, ip):
        rms, K, dist, rvecs, tvecs = cv2.calibrateCamera(op, ip, size, None, None, flags=flags, criteria=criteria)
        per = []
        for o, i, r, t in zip(op, ip, rvecs, tvecs):
            proj, _ = cv2.projectPoints(o, r, t, K, dist)
            per.append(float(np.sqrt(np.mean(np.sum((proj.reshape(-1, 2) - i.reshape(-1, 2)) ** 2, axis=1)))))
        return rms, K, dist, per

    rms, K, dist, per = calibrate(obj_pts, img_pts)
    med = float(np.median(per))
    keep = [i for i, e in enumerate(per) if e <= a.reject_factor * med]
    if len(keep) < len(per) and len(keep) >= a.min_images:
        for i in sorted(set(range(len(per))) - set(keep)):
            rejected.append({"file": used[i], "reason": f"outlier view RMS {per[i]:.3f} px"})
        obj_pts = [obj_pts[i] for i in keep]
        img_pts = [img_pts[i] for i in keep]
        used = [used[i] for i in keep]
        rms, K, dist, per = calibrate(obj_pts, img_pts)

    d = dist.ravel().tolist() + [0.0] * 5
    k1, k2, p1, p2, k3 = d[:5]
    out = {
        "deviceId": a.device_id,
        "width": int(size[0]),
        "height": int(size[1]),
        "fx": float(K[0, 0]),
        "fy": float(K[1, 1]),
        "cx": float(K[0, 2]),
        "cy": float(K[1, 2]),
        "k1": float(k1),
        "k2": float(k2),
        "k3": float(k3),
        "p1": float(p1),
        "p2": float(p2),
        "rmsReprojectionPx": float(rms),
        "imageCount": len(used),
        "lensPosition": a.lens_position,
        "date": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        # informational extras
        "perImageRmsPx": {n: round(e, 4) for n, e in zip(used, per)},
        "pattern": f"{cols}x{rows}",
        "squareMm": a.square_mm,
        "fixK3": a.fix_k3,
        "rejectedImages": rejected,
        "opencvVersion": cv2.__version__,
        "status": "unverified until residuals are checked on the screen fiducials (CALIBRATION.md)",
    }
    a.out.parent.mkdir(parents=True, exist_ok=True)
    a.out.write_text(json.dumps(out, indent=2), encoding="utf-8")
    print(f"{len(used)} views, RMS {rms:.3f} px -> {a.out}")
    if rms > 1.0:
        print("WARNING: RMS > 1.0 px - the desktop app will REJECT this file. Recapture.", file=sys.stderr)
    elif rms > 0.5:
        print("WARNING: RMS > 0.5 px target - consider recapturing (flatter target, sharper images, better coverage).", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
