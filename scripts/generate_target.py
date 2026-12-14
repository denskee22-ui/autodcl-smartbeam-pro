#!/usr/bin/env python3
"""Generate printable calibration targets for AutoDCL SmartBeam Pro (standard library only).

Writes into assets/calibration-target/ (or --out):
  fiducial-sheet.svg              six 60 mm dark dots (IDs 1-6) with outside alignment ticks, ID labels,
                                  cut guides and a 100 mm scale bar (A4 portrait; --paper A3 for A3)
  screen-layout-default.svg       whole default screen layout at 1:20 (A4 landscape) with dimensions
  screen-layout-default.json      same values as SmartBeam.Core ScreenLayout.Default (camelCase, as the app serialises)
  checkerboard-9x6-25mm.svg       9 x 6 inner corners, 25 mm squares (10 x 7 squares, 250 x 175 mm, A4 landscape)

All SVGs use millimetre user units (width="210mm" viewBox="0 0 210 297"), so printing at 100 % / "actual size"
gives true dimensions. ALWAYS verify the printed 100 mm scale bar with a calibrated rule before use.
Printed targets are prototypes; positions on the screen must be SURVEYED (hardware/calibration-screen-specification.md).

  python -I scripts/generate_target.py [--out assets/calibration-target] [--paper A4|A3]
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

DEFAULT_LAYOUT = {
    "name": "Prototype 6-marker 2400x1200",
    "markers": [
        {"id": 1, "xMm": -1200.0, "yMm": 1500.0, "diameterMm": 60.0},
        {"id": 2, "xMm": 0.0, "yMm": 1500.0, "diameterMm": 60.0},
        {"id": 3, "xMm": 1200.0, "yMm": 1500.0, "diameterMm": 60.0},
        {"id": 4, "xMm": -1200.0, "yMm": 300.0, "diameterMm": 60.0},
        {"id": 5, "xMm": 0.0, "yMm": 300.0, "diameterMm": 60.0},
        {"id": 6, "xMm": 1200.0, "yMm": 300.0, "diameterMm": 60.0},
    ],
    "windowXMinMm": -1300.0,
    "windowXMaxMm": 1300.0,
    "windowYMinMm": 250.0,
    "windowYMaxMm": 1550.0,
    "mmPerPixel": 4.0,
}
PAPER = {"A4": (210.0, 297.0), "A3": (297.0, 420.0)}
FONT = "font-family:Arial,Helvetica,sans-serif"


def svg_doc(w: float, h: float, body: list[str], title: str) -> str:
    return "\n".join([
        '<?xml version="1.0" encoding="UTF-8"?>',
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{w:g}mm" height="{h:g}mm" viewBox="0 0 {w:g} {h:g}">',
        f"<title>{title}</title>",
        f'<rect x="0" y="0" width="{w:g}" height="{h:g}" fill="#ffffff"/>',
        *body,
        "</svg>",
        "",
    ])


def text(x, y, s, size=3.5, anchor="start", weight="normal", fill="#000"):
    return f'<text x="{x:.2f}" y="{y:.2f}" style="{FONT};font-size:{size}px;font-weight:{weight}" text-anchor="{anchor}" fill="{fill}">{s}</text>'


def line(x1, y1, x2, y2, w=0.25, color="#000", dash=None):
    d = f' stroke-dasharray="{dash}"' if dash else ""
    return f'<line x1="{x1:.3f}" y1="{y1:.3f}" x2="{x2:.3f}" y2="{y2:.3f}" stroke="{color}" stroke-width="{w}"{d}/>'


def scale_bar(x, y, length=100.0) -> list[str]:
    out = [f'<rect x="{x:.2f}" y="{y:.2f}" width="{length:g}" height="2" fill="#000"/>']
    for mm in range(0, int(length) + 1):
        t = 4.0 if mm % 10 == 0 else (3.0 if mm % 5 == 0 else 1.8)
        out.append(line(x + mm, y + 2, x + mm, y + 2 + t, 0.12))
        if mm % 10 == 0:
            out.append(text(x + mm, y + 2 + t + 3.0, str(mm), 2.4, "middle"))
    out.append(text(x, y - 1.5, f"SCALE CHECK: this bar must measure {length:g}.0 mm (tolerance +/-0.5 mm). If not, do not use this print.", 2.6))
    return out


def fiducial_sheet(paper: str) -> str:
    W, H = PAPER[paper]
    d = 60.0
    r = d / 2
    cols, rows = 2, 3
    margin_top, margin_bot = 18.0, 34.0
    cw, ch = W / cols, (H - margin_top - margin_bot) / rows
    body = [text(W / 2, 9, "AutoDCL SmartBeam Pro - circular fiducials, 60 mm (prototype)", 4.2, "middle", "bold"),
            text(W / 2, 14, "Print at 100 % (actual size), matte paper, no scaling. Survey each dot's centre after mounting.", 2.8, "middle")]
    for i in range(6):
        cx = cw * (i % cols) + cw / 2
        cy = margin_top + ch * (i // cols) + ch / 2
        x0, y0 = cw * (i % cols), margin_top + ch * (i // cols)
        body.append(f'<rect x="{x0 + 1:.2f}" y="{y0 + 1:.2f}" width="{cw - 2:.2f}" height="{ch - 2:.2f}" fill="none" stroke="#999" stroke-width="0.15" stroke-dasharray="2 1.5"/>')
        body.append(f'<circle cx="{cx:.3f}" cy="{cy:.3f}" r="{r:g}" fill="#111111"/>')
        # alignment ticks OUTSIDE the dot (nothing inside, so the detector sees a clean disc)
        t0, t1 = r + 2, min(r + 8, ch / 2 - 3)
        for (dx, dy) in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            body.append(line(cx + dx * t0, cy + dy * t0, cx + dx * t1, cy + dy * t1, 0.3))
        body.append(text(x0 + cw - 4, y0 + 7, f"ID {i + 1}", 4.0, "end", "bold"))
        mk = DEFAULT_LAYOUT["markers"][i]
        body.append(text(x0 + 4, y0 + ch - 4, f"default X={mk['xMm']:+.0f} Y={mk['yMm']:.0f} mm", 2.3, "start", fill="#444"))
        body.append(text(x0 + 4, y0 + ch - 7, "(re-survey)", 2.3, "start", fill="#444"))
    body += scale_bar((W - 100) / 2, H - 22)
    body.append(text(W / 2, H - 5, "Cut along dashed lines. Alignment ticks point at the dot centre. Diameter 60.0 mm nominal - measure and record.", 2.4, "middle", fill="#444"))
    return svg_doc(W, H, body, "SmartBeam fiducial sheet 60 mm")


def screen_layout_svg(layout: dict) -> str:
    W, H = 297.0, 210.0
    s = 1 / 20.0
    ox, oy = 148.5, 175.0  # page position of screen origin (X=0, Y=0 floor reference)

    def P(x, y):
        return ox + x * s, oy - y * s

    xmin, xmax, ymin, ymax = layout["windowXMinMm"], layout["windowXMaxMm"], layout["windowYMinMm"], layout["windowYMaxMm"]
    body = [text(W / 2, 10, f"Screen layout '{layout['name']}' - scale 1:20 on A4 landscape (schematic; values must be surveyed)", 4.0, "middle", "bold")]
    # floor reference and centre line
    body.append(line(P(xmin - 300, 0)[0], oy, P(xmax + 300, 0)[0], oy, 0.4))
    body.append(text(P(xmax + 300, 0)[0], oy + 4, "Y = 0 screen floor reference", 2.6, "end"))
    body.append(line(ox, P(0, -100)[1], ox, P(0, ymax + 150)[1], 0.2, "#c00", "3 1 0.6 1"))
    body.append(text(ox + 1, oy + 8, "X = 0 (vehicle centre line)", 2.6, fill="#c00"))
    # measurement window
    x0, y0 = P(xmin, ymax)
    body.append(f'<rect x="{x0:.2f}" y="{y0:.2f}" width="{(xmax - xmin) * s:.2f}" height="{(ymax - ymin) * s:.2f}" fill="#f4f4f4" stroke="#000" stroke-width="0.35"/>')
    wx, wy = P(-600, (ymin + ymax) / 2)
    body.append(text(wx, wy, f"rectified window {xmax - xmin:.0f} x {ymax - ymin:.0f} mm @ {layout['mmPerPixel']:g} mm/px", 2.5, "middle"))
    mid_y = (ymin + ymax) / 2
    for m in layout["markers"]:
        cx, cy = P(m["xMm"], m["yMm"])
        body.append(f'<circle cx="{cx:.3f}" cy="{cy:.3f}" r="{m["diameterMm"] * s / 2:.3f}" fill="#111"/>')
        ly = cy + 5.0 if m["yMm"] > mid_y else cy - 3.0  # label toward the window centre
        anchor, lx = ("end", cx - 1.0) if m["xMm"] > 0 else ("start", cx + 1.0)
        body.append(text(lx, ly, f"<tspan font-weight=\"bold\">{m['id']}</tspan> ({m['xMm']:+.0f}, {m['yMm']:.0f})", 2.4, anchor, fill="#222"))

    def hdim(xa, xb, y_page, label):
        a, b = P(xa, 0)[0], P(xb, 0)[0]
        return [line(a, y_page, b, y_page, 0.2), line(a, y_page - 1.5, a, y_page + 1.5, 0.2), line(b, y_page - 1.5, b, y_page + 1.5, 0.2),
                text((a + b) / 2, y_page - 1.2, label, 2.4, "middle")]

    def vdim(x_page, ya, yb, label):
        a, b = P(0, ya)[1], P(0, yb)[1]
        return [line(x_page, a, x_page, b, 0.2), line(x_page - 1.5, a, x_page + 1.5, a, 0.2), line(x_page - 1.5, b, x_page + 1.5, b, 0.2),
                f'<text x="{x_page - 1.5:.2f}" y="{(a + b) / 2:.2f}" style="{FONT};font-size:2.4px" text-anchor="middle" transform="rotate(-90 {x_page - 1.5:.2f} {(a + b) / 2:.2f})">{label}</text>']

    top = P(0, ymax)[1]
    body += hdim(-1200, 0, top - 6, "1200")
    body += hdim(0, 1200, top - 6, "1200")
    body += hdim(xmin, xmax, top - 14, f"{xmax - xmin:.0f} (window)")
    left = P(xmin, 0)[0]
    body += vdim(left - 6, 300, 1500, "1200")
    body += vdim(left - 14, 0, 300, "300")
    body += vdim(left - 14, 1500, ymax, f"{ymax - 1500:.0f}")
    right = P(xmax, 0)[0]
    body += vdim(right + 8, 0, ymin, f"{ymin:.0f}")
    body += vdim(right + 16, 0, ymax, f"{ymax:.0f}")
    body.append(text(15, 197, "Dimensions in mm, screen frame (X right as seen from the driver's seat, Y up). Marker diameter 60 mm.", 2.6))
    body.append(text(15, 202, "Screen minimum 2.6 m x 1.4 m matte white (see hardware/calibration-screen-specification.md). Not a manufacturing drawing.", 2.6))
    body += [line(200, 187, 250, 187, 0.6), text(225, 185.5, "50 mm on paper = 1000 mm on screen", 2.2, "middle")]
    return svg_doc(W, H, body, "SmartBeam default screen layout 1:20")


def checkerboard(inner_cols=9, inner_rows=6, sq=25.0) -> str:
    W, H = 297.0, 210.0
    nc, nr = inner_cols + 1, inner_rows + 1
    bw, bh = nc * sq, nr * sq
    x0, y0 = (W - bw) / 2, (H - bh) / 2
    body = []
    for r in range(nr):
        for c in range(nc):
            if (r + c) % 2 == 0:
                body.append(f'<rect x="{x0 + c * sq:.3f}" y="{y0 + r * sq:.3f}" width="{sq:g}" height="{sq:g}" fill="#000"/>')
    body.append(f'<rect x="{x0:.3f}" y="{y0:.3f}" width="{bw:g}" height="{bh:g}" fill="none" stroke="#000" stroke-width="0.1"/>')
    body.append(text(W / 2, y0 - 6, f"Checkerboard {inner_cols} x {inner_rows} inner corners, {sq:g} mm squares ({bw:g} x {bh:g} mm). Print at 100 %; mount flat on a rigid board.", 2.8, "middle"))
    body.append(text(W / 2, y0 + bh + 6, "Measure 10 squares with a calibrated rule and pass the true square size to scripts/calibrate_intrinsics.py --square-mm.", 2.6, "middle"))
    # short scale bar in the bottom margin
    sb_x, sb_y = W - 15 - 50, y0 + bh + 9
    body.append(f'<rect x="{sb_x:.2f}" y="{sb_y:.2f}" width="50" height="1.2" fill="#000"/>')
    for mm in range(0, 51, 5):
        body.append(line(sb_x + mm, sb_y + 1.2, sb_x + mm, sb_y + (3 if mm % 10 == 0 else 2), 0.12))
    body.append(text(sb_x - 2, sb_y + 2, "50 mm", 2.4, "end"))
    return svg_doc(W, H, body, f"Checkerboard {inner_cols}x{inner_rows} {sq:g} mm")


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description="Generate SmartBeam calibration target SVGs and the default layout JSON.")
    ap.add_argument("--out", type=Path, default=Path(__file__).resolve().parents[1] / "assets" / "calibration-target")
    ap.add_argument("--paper", choices=list(PAPER), default="A4", help="paper size for the fiducial sheet")
    a = ap.parse_args(argv)
    a.out.mkdir(parents=True, exist_ok=True)
    files = {
        "fiducial-sheet.svg": fiducial_sheet(a.paper),
        "screen-layout-default.svg": screen_layout_svg(DEFAULT_LAYOUT),
        "screen-layout-default.json": json.dumps(DEFAULT_LAYOUT, indent=2) + "\n",
        "checkerboard-9x6-25mm.svg": checkerboard(),
    }
    for name, content in files.items():
        (a.out / name).write_text(content, encoding="utf-8")
        print(f"wrote {a.out / name} ({len(content.encode()):,} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
