#!/usr/bin/env python3
"""Train the SmartBeam assist model (TinyUNet). Requires torch (see requirements.txt).

NOT RUN IN THE AUTHORING ENVIRONMENT (torch not installed) - only byte-compiled.

  python ml/training/train.py --splits data/splits.json --out runs/2027-01-10_a --version 0.1.0 --epochs 60

The checkpoint records: semantic version, dataset hash(es), split hash, git commit, provenance counts of the
training data, and status "unvalidated". A checkpoint becomes a registry candidate only after evaluate.py
on held-out REAL reference-instrument data and the deployment gate (convert_coreml.py / ml/README.md).
"""
from __future__ import annotations

import argparse
import json
import random
import re
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

try:
    import numpy as np
    import torch
    import torch.nn.functional as F
    from torch.utils.data import DataLoader
except ImportError as e:  # pragma: no cover
    sys.exit(f"train.py needs torch + numpy (pip install -r ml/training/requirements.txt): {e}")

from dataset import SmartBeamDataset  # noqa: E402
from model import MAX_PARAMS, TinyUNet, count_params  # noqa: E402
from sb_common import dataset_hash, git_commit  # noqa: E402

SEMVER = re.compile(r"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$")


def losses(out: dict, b: dict, w: dict) -> tuple[torch.Tensor, dict]:
    valid = b["seg_valid"]
    seg = F.binary_cross_entropy_with_logits(out["seg"], b["seg"], reduction="none")
    seg = (seg * valid).sum() / valid.sum().clamp(min=1.0)
    # Heatmap: weighted MSE (positives are rare)
    p = torch.sigmoid(out["heatmap"])
    t = b["heatmap"]
    hm = (((p - t) ** 2) * (1.0 + 20.0 * t)).mean()
    beam = F.cross_entropy(out["beam"], b["beam"])
    traffic = F.cross_entropy(out["traffic"], b["traffic"], ignore_index=-100) if (b["traffic"] >= 0).any() else out["traffic"].sum() * 0
    flags = F.binary_cross_entropy_with_logits(out["flags"], b["flags"])
    total = w["seg"] * seg + w["heatmap"] * hm + w["beam"] * beam + w["traffic"] * traffic + w["flags"] * flags
    return total, {"seg": seg.item(), "heatmap": hm.item(), "beam": beam.item(), "traffic": traffic.item(), "flags": flags.item()}


def run_epoch(net, loader, opt, device, w) -> dict:
    train = opt is not None
    net.train(train)
    agg, n = {}, 0
    with torch.set_grad_enabled(train):
        for b in loader:
            b = {k: (v.to(device) if torch.is_tensor(v) else v) for k, v in b.items()}
            out = net(b["image"])
            loss, parts = losses(out, b, w)
            if train:
                opt.zero_grad(set_to_none=True)
                loss.backward()
                opt.step()
            bs = b["image"].shape[0]
            n += bs
            for k, v in {"total": loss.item(), **parts}.items():
                agg[k] = agg.get(k, 0.0) + v * bs
    return {k: v / max(n, 1) for k, v in agg.items()}


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Train the SmartBeam assist model (advisory only).")
    ap.add_argument("--splits", type=Path, required=True)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--version", required=True, help="semantic version of this model, e.g. 0.1.0")
    ap.add_argument("--epochs", type=int, default=60)
    ap.add_argument("--batch", type=int, default=8)
    ap.add_argument("--lr", type=float, default=1e-3)
    ap.add_argument("--base", type=int, default=16, help="U-Net base width")
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--workers", type=int, default=0)
    ap.add_argument("--device", default="cuda" if torch.cuda.is_available() else ("mps" if torch.backends.mps.is_available() else "cpu"))
    a = ap.parse_args(argv)
    if not SEMVER.match(a.version):
        ap.error("--version must be semantic (MAJOR.MINOR.PATCH)")

    random.seed(a.seed)
    np.random.seed(a.seed)
    torch.manual_seed(a.seed)
    splits = json.loads(a.splits.read_text(encoding="utf-8"))
    tr = SmartBeamDataset(a.splits, "train", augment=True, seed=a.seed)
    va = SmartBeamDataset(a.splits, "val", augment=False)
    if len(tr) == 0:
        sys.exit("empty training split")
    dl_tr = DataLoader(tr, batch_size=a.batch, shuffle=True, num_workers=a.workers, drop_last=len(tr) > a.batch)
    dl_va = DataLoader(va, batch_size=a.batch, shuffle=False, num_workers=a.workers) if len(va) else None

    net = TinyUNet(base=a.base).to(a.device)
    n_params = count_params(net)
    if n_params >= MAX_PARAMS:
        sys.exit(f"model has {n_params} params >= budget {MAX_PARAMS}")
    opt = torch.optim.AdamW(net.parameters(), lr=a.lr, weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.CosineAnnealingLR(opt, T_max=a.epochs)
    w = {"seg": 1.0, "heatmap": 5.0, "beam": 0.3, "traffic": 0.3, "flags": 0.3}

    a.out.mkdir(parents=True, exist_ok=True)
    log, best = [], float("inf")
    for ep in range(1, a.epochs + 1):
        t0 = time.time()
        m_tr = run_epoch(net, dl_tr, opt, a.device, w)
        m_va = run_epoch(net, dl_va, None, a.device, w) if dl_va else {}
        sched.step()
        log.append({"epoch": ep, "train": m_tr, "val": m_va, "seconds": round(time.time() - t0, 1)})
        print(f"ep {ep:3d} train {m_tr['total']:.4f} val {m_va.get('total', float('nan')):.4f}")
        score = m_va.get("total", m_tr["total"])
        if score < best:
            best = score
            torch.save(net.state_dict(), a.out / "best_state_dict.pt")

    roots = sorted({e["root"] for part in splits["splits"].values() for e in part})
    prov = splits["counts"]["train"]
    ckpt = {
        "state_dict": torch.load(a.out / "best_state_dict.pt", map_location="cpu"),
        "arch": {"name": "TinyUNet", "base": a.base, "params": n_params},
        "version": a.version,
        "status": "unvalidated",
        "advisory_only": True,
        "dataset_hashes": {r: dataset_hash(r) for r in roots},
        "split_hash": splits.get("split_hash"),
        "git_commit": git_commit(),
        "train_provenance": {"real": prov["real"], "synthetic": prov["synthetic"]},
        "trained_on_synthetic_only": prov["real"] == 0,
        "created_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "args": {k: str(v) for k, v in vars(a).items()},
        "input": {"layout": "1x1xHxW float32, scene-linear [0,1], padded to multiple of 16", "pad_multiple": 16},
    }
    torch.save(ckpt, a.out / "checkpoint.pt")
    (a.out / "training_log.json").write_text(json.dumps({**{k: v for k, v in ckpt.items() if k != "state_dict"}, "log": log}, indent=1), encoding="utf-8")
    print(f"saved {a.out / 'checkpoint.pt'} (status: unvalidated{'; SYNTHETIC-ONLY training data' if ckpt['trained_on_synthetic_only'] else ''})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
