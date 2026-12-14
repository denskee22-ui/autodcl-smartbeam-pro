#!/usr/bin/env python3
"""Convert a trained TinyUNet checkpoint to a Core ML ML Program (.mlpackage), iOS 17+.

NOT RUN IN THE AUTHORING ENVIRONMENT (torch / coremltools not installed) - only byte-compiled.

  python ml/training/convert_coreml.py --checkpoint runs/a/checkpoint.pt --metrics runs/a/metrics_test.json \
      --out ml/models/SmartBeamAssist-0.1.0.mlpackage [--register]

Deployment gate (ml/README.md): conversion for deployment requires a metrics JSON produced by evaluate.py on a
held-out REAL reference-instrument test split, including the comparison with the deterministic pipeline,
whose `deployment_gate.passed` is true (re-checked here). Without it, only a development build can be made
(--allow-unvalidated-dev-build); it is stamped "DEV BUILD - NOT FOR DEPLOYMENT" and is never registered.

The model is ADVISORY ONLY: metadata says so, and the app must never let it override calibrated geometry.
"""
from __future__ import annotations

import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

try:
    import coremltools as ct
    import torch
except ImportError as e:  # pragma: no cover
    sys.exit(f"convert_coreml.py needs torch and coremltools==9.0 (pip install -r ml/training/requirements.txt): {e}")

from metrics import BEAM_CLASSES, FLAG_NAMES, TRAFFIC_CLASSES, deployment_gate  # noqa: E402
from model import InferenceWrapper, TinyUNet  # noqa: E402
from sb_common import git_commit, sha256_file  # noqa: E402

REGISTRY = Path(__file__).resolve().parents[1] / "models" / "registry.json"


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="TinyUNet checkpoint -> Core ML mlprogram (iOS 17).")
    ap.add_argument("--checkpoint", type=Path, required=True)
    ap.add_argument("--metrics", type=Path, help="evaluate.py output on the held-out REAL test split")
    ap.add_argument("--out", type=Path, required=True, help="output .mlpackage path")
    ap.add_argument("--height", type=int, default=336, help="padded input height (multiple of 16)")
    ap.add_argument("--width", type=int, default=656, help="padded input width (multiple of 16)")
    ap.add_argument("--input-kind", choices=["image", "tensor"], default="image",
                    help="image: 8-bit greyscale (scaled to [0,1]); tensor: float32 1x1xHxW scene-linear")
    ap.add_argument("--allow-unvalidated-dev-build", action="store_true")
    ap.add_argument("--register", action="store_true", help="append an entry to ml/models/registry.json (gate must pass)")
    a = ap.parse_args(argv)
    if a.height % 16 or a.width % 16:
        ap.error("height/width must be multiples of 16")

    metrics = json.loads(a.metrics.read_text(encoding="utf-8")) if a.metrics else None
    if metrics is not None:
        passed, reasons = deployment_gate(metrics)  # recomputed, not trusted from the file
    else:
        passed, reasons = False, ["no metrics file"]
    if not passed and not a.allow_unvalidated_dev_build:
        print("REFUSED: deployment gate not passed:\n  - " + "\n  - ".join(reasons), file=sys.stderr)
        print("Use --allow-unvalidated-dev-build for a development build (never deployable).", file=sys.stderr)
        return 2
    dev = not passed

    ckpt = torch.load(a.checkpoint, map_location="cpu", weights_only=False)
    net = TinyUNet(base=ckpt["arch"]["base"])
    net.load_state_dict(ckpt["state_dict"])
    wrap = InferenceWrapper(net).eval()
    example = torch.rand(1, 1, a.height, a.width)
    traced = torch.jit.trace(wrap, example)

    if a.input_kind == "image":
        inp = ct.ImageType(name="image", shape=example.shape, color_layout=ct.colorlayout.GRAYSCALE, scale=1.0 / 255.0)
    else:
        inp = ct.TensorType(name="image", shape=example.shape)
    outputs = [ct.TensorType(name=n) for n in ("p_above_cutoff", "elbow_heatmap", "beam_probs", "traffic_probs", "flag_probs")]
    mlmodel = ct.convert(
        traced,
        inputs=[inp],
        outputs=outputs,
        convert_to="mlprogram",
        minimum_deployment_target=ct.target.iOS17,
        compute_precision=ct.precision.FLOAT16,
    )

    version = ckpt["version"] + ("-dev" if dev else "")
    status = "DEV BUILD - NOT FOR DEPLOYMENT (unvalidated)" if dev else "gate passed - advisory only"
    mlmodel.author = "AutoDCL SmartBeam Pro ML pipeline"
    mlmodel.version = version
    mlmodel.license = "Proprietary - internal"
    mlmodel.short_description = ("SmartBeam assist model (ADVISORY ONLY - never overrides the calibrated deterministic "
                                 f"measurement). Status: {status}.")
    meta = mlmodel.user_defined_metadata
    meta["advisory_only"] = "true"
    meta["validation_status"] = status
    meta["model_version"] = version
    meta["dataset_hashes"] = json.dumps(ckpt.get("dataset_hashes", {}))
    meta["split_hash"] = str(ckpt.get("split_hash"))
    meta["train_git_commit"] = str(ckpt.get("git_commit"))
    meta["convert_git_commit"] = git_commit()
    meta["trained_on_synthetic_only"] = str(ckpt.get("trained_on_synthetic_only"))
    meta["metrics_file_sha256"] = sha256_file(a.metrics) if a.metrics else "none"
    meta["input"] = f"rectified screen 1x1x{a.height}x{a.width}, scene-linear [0,1], padded bottom/right, grid per layout mmPerPixel"
    meta["classes_beam"] = ",".join(BEAM_CLASSES)
    meta["classes_traffic"] = ",".join(TRAFFIC_CLASSES)
    meta["flags"] = ",".join(FLAG_NAMES)
    meta["created_at"] = datetime.now(timezone.utc).isoformat(timespec="seconds")
    a.out.parent.mkdir(parents=True, exist_ok=True)
    mlmodel.save(str(a.out))
    print(f"saved {a.out}  version={version}  status={status}")

    if a.register:
        if dev:
            print("NOT registered: development builds are never added to the registry.", file=sys.stderr)
            return 0
        reg = json.loads(REGISTRY.read_text(encoding="utf-8"))
        reg["models"].append({
            "name": "SmartBeamAssist",
            "version": version,
            "artifact": a.out.name,
            "dataset_hashes": ckpt.get("dataset_hashes", {}),
            "split_hash": ckpt.get("split_hash"),
            "git_commit": ckpt.get("git_commit"),
            "metrics_file": str(a.metrics),
            "metrics_sha256": sha256_file(a.metrics),
            "deployment_gate": {"passed": True, "evaluated_at": metrics.get("created_at")},
            "advisory_only": True,
            "registered_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        })
        REGISTRY.write_text(json.dumps(reg, indent=2), encoding="utf-8")
        print(f"registered in {REGISTRY}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
