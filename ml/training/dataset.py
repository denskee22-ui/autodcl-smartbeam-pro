"""Dataset loading for the SmartBeam assist model.

`load_arrays()` is numpy-only (usable without torch). `SmartBeamDataset` needs torch.
NOT TESTED WITH TORCH IN THE AUTHORING ENVIRONMENT (torch not installed there).

Input  : rectified screen image, scene-linear, scaled to [0, 1] (1.0 == sensor clip level), padded to a
         multiple of 16 (default grid 651x326 -> 656x336). Padding is labelled IGNORE.
Targets: seg (P(above cut-off), 255 = ignore), elbow heatmap (gaussian, sigma 3 px), beam type, traffic side,
         flags (saturated, invalid_frame, irregular_shape, excess_scatter).
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import numpy as np  # noqa: E402

from metrics import BEAM_CLASSES, FLAG_NAMES, TRAFFIC_CLASSES  # noqa: E402
from sb_common import MASK_ABOVE, MASK_BELOW, MASK_IGNORE, elbow_heatmap, rasterise_cutoff, read_png_gray  # noqa: E402

PAD_MULTIPLE = 16


def layout_of(label: dict) -> dict:
    r = label["rectification"]
    return {k: r[k] for k in ("windowXMinMm", "windowXMaxMm", "windowYMinMm", "windowYMaxMm", "mmPerPixel")} | {
        "markers": r.get("markers", []), "name": r.get("layoutName", "")}


def read_image(root: Path, label: dict) -> np.ndarray:
    a = read_png_gray(root / label["images"]["rectified"]).astype(np.float32)
    enc = label["images"]["rectified_encoding"]
    if enc == "linear_uint16":
        return a / 65535.0
    if enc == "linear_uint8":
        return a / 255.0
    # srgb_uint8 -> linear (approximation; such samples are flagged NONLINEAR in the capture app)
    s = a / 255.0
    return np.where(s <= 0.04045, s / 12.92, ((s + 0.055) / 1.055) ** 2.4).astype(np.float32)


def read_mask(root: Path, label: dict) -> np.ndarray:
    lay = layout_of(label)
    if label["images"].get("mask") and (root / label["images"]["mask"]).exists():
        return read_png_gray(root / label["images"]["mask"])
    return rasterise_cutoff(lay, label.get("cutoff_polyline_mm"))


def pad_to(a: np.ndarray, mult: int, value) -> np.ndarray:
    h, w = a.shape[-2:]
    ph, pw = (-h) % mult, (-w) % mult
    if ph == 0 and pw == 0:
        return a
    pad = [(0, 0)] * (a.ndim - 2) + [(0, ph), (0, pw)]
    return np.pad(a, pad, constant_values=value)


def load_arrays(root: Path, label: dict) -> dict:
    """Image, mask, heatmap and class targets for one sample (numpy, padded)."""
    lay = layout_of(label)
    img = read_image(root, label)
    mask = read_mask(root, label)
    hm = elbow_heatmap(lay, label.get("elbow_mm"))
    ts = label.get("traffic_side")
    return {
        "image": pad_to(img, PAD_MULTIPLE, 0.0),
        "mask": pad_to(mask, PAD_MULTIPLE, MASK_IGNORE),
        "heatmap": pad_to(hm, PAD_MULTIPLE, 0.0),
        "beam": BEAM_CLASSES.index(label["beam_type"]),
        "traffic": TRAFFIC_CLASSES.index(ts) if ts in TRAFFIC_CLASSES else -100,
        "flags": np.array([float(label["flags"].get(f, False)) for f in FLAG_NAMES], np.float32),
        "orig_hw": img.shape,
        "layout": lay,
    }


def entries_from_splits(splits_path: Path, split: str) -> list[tuple[Path, dict]]:
    doc = json.loads(Path(splits_path).read_text(encoding="utf-8"))
    out = []
    for e in doc["splits"][split]:
        root = Path(e["root"])
        out.append((root, json.loads((root / e["label"]).read_text(encoding="utf-8"))))
    return out


try:
    import torch
    from torch.utils.data import Dataset

    class SmartBeamDataset(Dataset):
        def __init__(self, splits_path: Path, split: str, augment: bool = False, seed: int = 0):
            self.items = entries_from_splits(splits_path, split)
            self.augment = augment
            self.rng = np.random.default_rng(seed)

        def __len__(self) -> int:
            return len(self.items)

        def _augment(self, d: dict) -> dict:
            # Photometric: global gain + extra read noise (stays scene-linear, re-clipped at 1.0).
            g = float(self.rng.uniform(0.7, 1.3))
            img = np.clip(d["image"] * g + self.rng.normal(0, 0.002, d["image"].shape), 0, 1).astype(np.float32)
            d = dict(d, image=img)
            # Geometric: horizontal mirror == traffic-side swap (RHT <-> LHT). Valid on the rectified grid.
            if self.rng.random() < 0.5:
                d["image"] = d["image"][:, ::-1].copy()
                d["mask"] = d["mask"][:, ::-1].copy()
                d["heatmap"] = d["heatmap"][:, ::-1].copy()
                if d["traffic"] in (0, 1):
                    d["traffic"] = 1 - d["traffic"]
            return d

        def __getitem__(self, i: int):
            root, label = self.items[i]
            d = load_arrays(root, label)
            if self.augment:
                d = self._augment(d)
            mask = d["mask"]
            seg_t = np.where(mask == MASK_ABOVE, 1.0, 0.0).astype(np.float32)
            seg_valid = ((mask == MASK_ABOVE) | (mask == MASK_BELOW)).astype(np.float32)
            return {
                "image": torch.from_numpy(np.ascontiguousarray(d["image"]))[None],
                "seg": torch.from_numpy(seg_t)[None],
                "seg_valid": torch.from_numpy(seg_valid)[None],
                "heatmap": torch.from_numpy(np.ascontiguousarray(d["heatmap"]))[None],
                "beam": torch.tensor(d["beam"], dtype=torch.long),
                "traffic": torch.tensor(d["traffic"], dtype=torch.long),
                "flags": torch.from_numpy(d["flags"]),
                "index": i,
            }

except ImportError:  # torch missing: numpy helpers above remain usable
    torch = None
    SmartBeamDataset = None  # type: ignore[assignment,misc]
