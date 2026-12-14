"""Shared helpers for the SmartBeam ML pipeline (numpy + Python standard library only).

Contents
- Minimal PNG writer/reader for greyscale 8/16-bit images (zlib, no PIL).
- Rectified-grid conventions copied from shared/measurement-spec/coordinate-system.md and
  SmartBeam.Core/Measurement/Rectifier.cs:
    pixel (0,0) is at (WindowXMin, WindowYMax); columns go +X; rows go -Y; scale = MmPerPixel;
    width  = round((XMax - XMin) / MmPerPixel) + 1, height = round((YMax - YMin) / MmPerPixel) + 1.
- Default screen layout (must equal ScreenLayout.Default in Models.cs).
- Polyline -> "above cut-off" mask rasteriser, elbow heatmap, dataset hashing.

STATUS: development code, unvalidated. Nothing here makes any accuracy claim.
"""
from __future__ import annotations

import hashlib
import json
import struct
import zlib
from pathlib import Path

import numpy as np

# Same values as SmartBeam.Core.Measurement.ScreenLayout.Default (Models.cs). Re-survey for every real screen.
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

MASK_BELOW = 0      # pixel lies below the cut-off (lit side)
MASK_ABOVE = 1      # pixel lies above the cut-off (dark side)
MASK_IGNORE = 255   # no cut-off defined (high beam, no beam) or outside the labelled range


# ----------------------------------------------------------------------------------------------
# Rectified grid
# ----------------------------------------------------------------------------------------------
def grid_shape(layout: dict) -> tuple[int, int]:
    """(height, width) of the rectified image, identical to Rectifier.cs."""
    mpp = layout["mmPerPixel"]
    w = int(round((layout["windowXMaxMm"] - layout["windowXMinMm"]) / mpp)) + 1
    h = int(round((layout["windowYMaxMm"] - layout["windowYMinMm"]) / mpp)) + 1
    return h, w


def grid_mm(layout: dict) -> tuple[np.ndarray, np.ndarray]:
    """Screen X, Y (mm) of every rectified pixel centre, each of shape (H, W)."""
    h, w = grid_shape(layout)
    mpp = layout["mmPerPixel"]
    cols = np.arange(w, dtype=np.float64)
    rows = np.arange(h, dtype=np.float64)
    x = layout["windowXMinMm"] + cols * mpp
    y = layout["windowYMaxMm"] - rows * mpp
    return np.broadcast_to(x[None, :], (h, w)).copy(), np.broadcast_to(y[:, None], (h, w)).copy()


def mm_to_px(layout: dict, x_mm: float, y_mm: float) -> tuple[float, float]:
    """Screen mm -> (col, row) in the rectified image."""
    mpp = layout["mmPerPixel"]
    return (x_mm - layout["windowXMinMm"]) / mpp, (layout["windowYMaxMm"] - y_mm) / mpp


def px_to_mm(layout: dict, col: float, row: float) -> tuple[float, float]:
    mpp = layout["mmPerPixel"]
    return layout["windowXMinMm"] + col * mpp, layout["windowYMaxMm"] - row * mpp


def marker_mask(layout: dict) -> np.ndarray:
    x, y = grid_mm(layout)
    m = np.zeros(x.shape, dtype=bool)
    for mk in layout["markers"]:
        r = mk["diameterMm"] / 2.0
        m |= (x - mk["xMm"]) ** 2 + (y - mk["yMm"]) ** 2 <= r * r
    return m


# ----------------------------------------------------------------------------------------------
# Labels derived from geometry
# ----------------------------------------------------------------------------------------------
def rasterise_cutoff(layout: dict, polyline_mm: list[list[float]] | None) -> np.ndarray:
    """Per-pixel mask from a cut-off polyline [[x_mm, y_mm], ...] (any order in X).

    Columns inside the polyline's X range: ABOVE where Y > interpolated cut-off Y, else BELOW.
    Columns outside the X range: IGNORE.  polyline None/empty -> all IGNORE.
    """
    h, w = grid_shape(layout)
    mask = np.full((h, w), MASK_IGNORE, dtype=np.uint8)
    if not polyline_mm or len(polyline_mm) < 2:
        return mask
    pts = np.asarray(sorted(polyline_mm, key=lambda p: p[0]), dtype=np.float64)
    x, y = grid_mm(layout)
    xs = x[0]
    inside = (xs >= pts[0, 0]) & (xs <= pts[-1, 0])
    ycut = np.interp(xs, pts[:, 0], pts[:, 1])
    above = y > ycut[None, :]
    mask[:, inside] = np.where(above[:, inside], MASK_ABOVE, MASK_BELOW).astype(np.uint8)
    return mask


def elbow_heatmap(layout: dict, elbow_mm: list[float] | None, sigma_px: float = 3.0) -> np.ndarray:
    """Gaussian heatmap (peak 1.0) at the elbow; all zeros if there is no elbow."""
    h, w = grid_shape(layout)
    if elbow_mm is None:
        return np.zeros((h, w), dtype=np.float32)
    c, r = mm_to_px(layout, elbow_mm[0], elbow_mm[1])
    cols = np.arange(w)[None, :]
    rows = np.arange(h)[:, None]
    return np.exp(-((cols - c) ** 2 + (rows - r) ** 2) / (2 * sigma_px**2)).astype(np.float32)


# ----------------------------------------------------------------------------------------------
# PNG I/O (greyscale only)
# ----------------------------------------------------------------------------------------------
def _chunk(tag: bytes, data: bytes) -> bytes:
    return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)


def write_png_gray(path: str | Path, img: np.ndarray, text: dict[str, str] | None = None) -> None:
    """Write a 2-D uint8 or uint16 array as a greyscale PNG (filter 0, zlib level 6).

    Optional tEXt chunks (latin-1) are used to embed provenance, e.g. {"Provenance": "synthetic"}.
    """
    a = np.asarray(img)
    if a.ndim != 2:
        raise ValueError("expected a 2-D array")
    if a.dtype == np.uint8:
        depth, raw_rows = 8, a
    elif a.dtype == np.uint16:
        depth, raw_rows = 16, a.astype(">u2")
    else:
        raise ValueError(f"unsupported dtype {a.dtype}; use uint8 or uint16")
    h, w = a.shape
    row_bytes = raw_rows.reshape(h, -1).view(np.uint8).reshape(h, -1)
    payload = np.hstack([np.zeros((h, 1), dtype=np.uint8), row_bytes]).tobytes()
    out = [b"\x89PNG\r\n\x1a\n", _chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, depth, 0, 0, 0, 0))]
    for k, v in (text or {}).items():
        out.append(_chunk(b"tEXt", k.encode("latin-1") + b"\x00" + v.encode("latin-1", "replace")))
    out.append(_chunk(b"IDAT", zlib.compress(payload, 6)))
    out.append(_chunk(b"IEND", b""))
    Path(path).write_bytes(b"".join(out))


def _paeth(a: int, b: int, c: int) -> int:
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    if pa <= pb and pa <= pc:
        return a
    return b if pb <= pc else c


def read_png_gray(path: str | Path) -> np.ndarray:
    """Read a non-interlaced greyscale 8/16-bit PNG (all five filter types). Returns uint8/uint16."""
    data = Path(path).read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"{path}: not a PNG")
    pos, idat, hdr = 8, [], None
    while pos < len(data):
        (length,) = struct.unpack(">I", data[pos:pos + 4])
        tag = data[pos + 4:pos + 8]
        body = data[pos + 8:pos + 8 + length]
        pos += 12 + length
        if tag == b"IHDR":
            hdr = struct.unpack(">IIBBBBB", body)
        elif tag == b"IDAT":
            idat.append(body)
        elif tag == b"IEND":
            break
    if hdr is None:
        raise ValueError(f"{path}: missing IHDR")
    w, h, depth, ctype, _, _, interlace = hdr
    if ctype != 0 or depth not in (8, 16) or interlace != 0:
        raise ValueError(f"{path}: only non-interlaced greyscale 8/16-bit PNGs are supported")
    bpp = depth // 8
    stride = w * bpp
    raw = zlib.decompress(b"".join(idat))
    out = np.zeros((h, stride), dtype=np.uint8)
    prev = np.zeros(stride, dtype=np.int32)
    for r in range(h):
        f = raw[r * (stride + 1)]
        line = np.frombuffer(raw, dtype=np.uint8, count=stride, offset=r * (stride + 1) + 1).astype(np.int32)
        if f == 0:
            cur = line
        elif f == 2:
            cur = (line + prev) & 0xFF
        elif f in (1, 3, 4):
            cur = np.zeros(stride, dtype=np.int32)
            for i in range(stride):
                a = cur[i - bpp] if i >= bpp else 0
                b = prev[i]
                c = prev[i - bpp] if i >= bpp else 0
                pred = a if f == 1 else ((a + b) >> 1 if f == 3 else _paeth(a, b, c))
                cur[i] = (line[i] + pred) & 0xFF
        else:
            raise ValueError(f"{path}: bad filter type {f}")
        out[r] = cur
        prev = cur
    if depth == 8:
        return out
    return out.view(">u2").reshape(h, w).astype(np.uint16)


# ----------------------------------------------------------------------------------------------
# Hashing / provenance
# ----------------------------------------------------------------------------------------------
def sha256_file(path: str | Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def dataset_hash(root: str | Path) -> str:
    """Order-independent SHA-256 over every label JSON and PNG below root (relative path + content hash)."""
    root = Path(root)
    entries = sorted(
        f"{p.relative_to(root).as_posix()}:{sha256_file(p)}"
        for p in root.rglob("*")
        if p.is_file() and p.suffix.lower() in (".json", ".png") and p.name not in ("manifest.json", "splits.json")
    )
    return hashlib.sha256("\n".join(entries).encode()).hexdigest()


def load_labels(root: str | Path) -> list[dict]:
    """All sample label files (labels/*.json) below a dataset root, with '_path' and '_root' added."""
    root = Path(root)
    out = []
    for p in sorted((root / "labels").glob("*.json")):
        d = json.loads(p.read_text(encoding="utf-8"))
        d["_path"] = str(p)
        d["_root"] = str(root)
        out.append(d)
    return out


def git_commit(repo: str | Path | None = None) -> str:
    """Current git commit hash, or 'unknown' (no subprocess shell; reads .git directly)."""
    start = Path(repo or Path(__file__).resolve().parent)
    for d in [start, *start.parents]:
        g = d / ".git"
        if g.is_dir():
            head = (g / "HEAD").read_text().strip()
            if head.startswith("ref: "):
                ref = g / head[5:]
                if ref.exists():
                    return ref.read_text().strip()
                packed = g / "packed-refs"
                if packed.exists():
                    for line in packed.read_text().splitlines():
                        if line.endswith(head[5:]):
                            return line.split()[0]
                return "unknown"
            return head
    return "unknown"
