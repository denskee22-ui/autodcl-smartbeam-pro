#!/usr/bin/env python3
"""Evaluate the SmartBeam assist model against ground truth and write a metrics JSON.

Prediction sources (exactly one):
  --checkpoint run/checkpoint.pt   run the PyTorch model (needs torch)
  --predictions preds.json         pre-computed predictions, e.g. from the Core ML model on device:
                                   {"<sample_id>": {"cutoff_y_mm": float|null, "elbow_mm": [x,y]|null,
                                    "beam_probs": {"low":p,"high":p,"none":p}, "traffic_probs": {"RHT":p,"LHT":p},
                                    "flag_probs": {"saturated":p, ...}}}
  --oracle                         SELF-TEST ONLY: predictions derived from the ground-truth masks. Checks
                                   the metric code (errors should be ~0); says nothing about any model.

Optional --deterministic det.json  {"<sample_id>": inclination_pct} from the deterministic SmartBeam pipeline
                                   on the same samples -> "agreement_with_deterministic" block (deployment gate).

Metrics: cut-off position error (mm, and % at the sample's D) at the elbow abscissa (or lamp X), inclination
error vs ground truth (reference instrument for real data), elbow error (mm), beam-type / traffic-side
accuracy + ECE, flag precision/recall, all also per workshop / vehicle / lamp assembly.
Metrics on synthetic data are marked "NOT VALIDATION EVIDENCE".
"""
from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import numpy as np  # noqa: E402

from dataset import entries_from_splits, layout_of, load_arrays  # noqa: E402
from metrics import (  # noqa: E402
    BEAM_CLASSES, FLAG_NAMES, TRAFFIC_CLASSES, agreement, cutoff_y_from_prob, deployment_gate, elbow_from_heatmap,
    eval_abscissa, summarise,
)
from sb_common import MASK_ABOVE, MASK_IGNORE, git_commit  # noqa: E402

METRICS_VERSION = "0.1.0"


def dense_to_pred(label: dict, p_above: np.ndarray, hm: np.ndarray, beam=None, traffic=None, flags=None) -> dict:
    lay = layout_of(label)
    pred: dict = {}
    if label["beam_type"] == "low":
        x_eval, side = eval_abscissa(label)  # evaluated at the ground-truth abscissa: isolates vertical localisation
        pred["cutoff_y_mm"] = cutoff_y_from_prob(p_above, lay, x_eval, side)
    pred["elbow_mm"], pred["elbow_peak"] = elbow_from_heatmap(hm, lay)
    if beam is not None:
        pred["beam_probs"] = {c: float(beam[i]) for i, c in enumerate(BEAM_CLASSES)}
    if traffic is not None:
        pred["traffic_probs"] = {c: float(traffic[i]) for i, c in enumerate(TRAFFIC_CLASSES)}
    if flags is not None:
        pred["flag_probs"] = {c: float(flags[i]) for i, c in enumerate(FLAG_NAMES)}
    return pred


def oracle_predictions(items) -> list[dict]:
    preds = []
    for root, label in items:
        d = load_arrays(root, label)
        h, w = d["orig_hw"]
        m = d["mask"][:h, :w]
        p_above = np.where(m == MASK_IGNORE, 0.0, (m == MASK_ABOVE).astype(float))
        onehot = lambda classes, v: {c: float(c == v) for c in classes}  # noqa: E731
        p = dense_to_pred(label, p_above, d["heatmap"][:h, :w])
        p["beam_probs"] = onehot(BEAM_CLASSES, label["beam_type"])
        if label.get("traffic_side"):
            p["traffic_probs"] = onehot(TRAFFIC_CLASSES, label["traffic_side"])
        p["flag_probs"] = {f: float(label["flags"].get(f, False)) for f in FLAG_NAMES}
        preds.append(p)
    return preds


def model_predictions(items, ckpt_path: Path, device: str) -> tuple[list[dict], dict]:
    try:
        import torch
    except ImportError:
        sys.exit("--checkpoint needs torch (pip install -r ml/training/requirements.txt)")
    from model import InferenceWrapper, TinyUNet

    ckpt = torch.load(ckpt_path, map_location="cpu", weights_only=False)
    net = TinyUNet(base=ckpt["arch"]["base"])
    net.load_state_dict(ckpt["state_dict"])
    wrap = InferenceWrapper(net).eval().to(device)
    preds = []
    with torch.no_grad():
        for root, label in items:
            d = load_arrays(root, label)
            h, w = d["orig_hw"]
            x = torch.from_numpy(np.ascontiguousarray(d["image"]))[None, None].to(device)
            seg, hm, beam, traffic, flags = (t.cpu().numpy() for t in wrap(x))
            preds.append(dense_to_pred(label, seg[0, 0, :h, :w], hm[0, 0, :h, :w], beam[0], traffic[0], flags[0]))
    meta = {k: v for k, v in ckpt.items() if k != "state_dict"}
    return preds, meta


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Evaluate SmartBeam assist predictions; writes metrics JSON.")
    ap.add_argument("--splits", type=Path, required=True)
    ap.add_argument("--split", default="test", choices=["train", "val", "test"])
    src = ap.add_mutually_exclusive_group(required=True)
    src.add_argument("--checkpoint", type=Path)
    src.add_argument("--predictions", type=Path)
    src.add_argument("--oracle", action="store_true", help="self-test of the metric code using ground-truth masks")
    ap.add_argument("--deterministic", type=Path, help="JSON {sample_id: inclination_pct} from the deterministic pipeline")
    ap.add_argument("--device", default="cpu")
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--no-per-sample", action="store_true")
    a = ap.parse_args(argv)

    items = entries_from_splits(a.splits, a.split)
    if not items:
        sys.exit(f"split '{a.split}' is empty")
    samples = [lab for _, lab in items]
    model_meta: dict = {}
    if a.oracle:
        preds, source = oracle_predictions(items), "oracle (ground truth; metric self-test, not a model)"
    elif a.predictions:
        pj = json.loads(a.predictions.read_text(encoding="utf-8"))
        preds, source = [pj.get(s["sample_id"], {}) for s in samples], f"predictions file {a.predictions}"
    else:
        preds, model_meta = model_predictions(items, a.checkpoint, a.device)
        source = f"checkpoint {a.checkpoint}"

    m = summarise(samples, preds)
    if a.deterministic:
        det = json.loads(a.deterministic.read_text(encoding="utf-8"))
        m["agreement_with_deterministic"] = agreement(m["per_sample"], det, samples)
    passed, reasons = deployment_gate(m)
    splits_doc = json.loads(a.splits.read_text(encoding="utf-8"))
    doc = {
        "metrics_version": METRICS_VERSION,
        "created_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "git_commit": git_commit(),
        "prediction_source": source,
        "model": model_meta,
        "split": a.split,
        "split_hash": splits_doc.get("split_hash"),
        **m,
        "deployment_gate": {"passed": passed, "reasons_failed": reasons},
    }
    if a.oracle:
        doc["validation_evidence"] = False
        doc["warning"] = "ORACLE SELF-TEST: ground truth used as prediction. Not a model result. " + (doc.get("warning") or "")
        doc["deployment_gate"] = {"passed": False, "reasons_failed": ["oracle self-test"]}
    if a.no_per_sample:
        doc.pop("per_sample", None)
    a.out.parent.mkdir(parents=True, exist_ok=True)
    a.out.write_text(json.dumps(doc, indent=1, default=float), encoding="utf-8")

    def fmt(s):
        return "n=0" if not s.get("n") else f"n={s['n']} MAE={s['mae']:.4g} p95={s['p95_abs']:.4g} max={s['max_abs']:.4g}"
    print(f"source: {source}")
    print(f"samples: {doc['n_samples']} {doc['provenance_counts']}  validation_evidence={doc['validation_evidence']}")
    print(f"cut-off mm      : {fmt(doc['cutoff_mm'])}")
    print(f"cut-off % at D  : {fmt(doc['cutoff_pct_at_D'])}")
    print(f"inclination %   : {fmt(doc['inclination_vs_ground_truth_pct'])}")
    print(f"elbow mm        : {fmt(doc['elbow_mm'])}")
    bt = doc["beam_type"]
    if bt.get("n"):
        print(f"beam type acc   : {bt['accuracy']:.3f} (n={bt['n']}, ECE={bt['calibration']['ece']:.3f})")
    print(f"deployment gate : {'PASSED' if doc['deployment_gate']['passed'] else 'NOT PASSED'} {doc['deployment_gate']['reasons_failed']}")
    if doc.get("warning"):
        print("WARNING:", doc["warning"])
    return 0


if __name__ == "__main__":
    sys.exit(main())
