#!/usr/bin/env python3
"""Group-wise (leakage-free) train/val/test split for SmartBeam datasets. Standard library only.

Rules (ml/README.md, "Splitting"):
  * Samples that share ANY of vehicle_id, lamp_assembly_id or workshop_id are connected; every connected
    component goes to exactly one split. A vehicle, a lamp assembly and a workshop therefore never appear
    in two splits.
  * Random per-sample splitting is refused (--random exits with an error).
  * val/test may only contain REAL samples with reference-instrument ground truth. Synthetic samples are
    forced into train (or dropped with --drop-synthetic). Override for plumbing tests only:
    --allow-synthetic-eval, which stamps the split file "NOT VALIDATION EVIDENCE".

Usage:
  python -I ml/training/split.py --data data/ds1 [--data data/synth_v1] --out data/splits.json \
      --fractions 0.7 0.15 0.15 --seed 1
"""
from __future__ import annotations

import argparse
import hashlib
import json
import random
import sys
from collections import defaultdict
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

GROUP_KEYS = ("vehicle_id", "lamp_assembly_id", "workshop_id")


class DSU:
    def __init__(self) -> None:
        self.p: dict[str, str] = {}

    def find(self, x: str) -> str:
        self.p.setdefault(x, x)
        while self.p[x] != x:
            self.p[x] = self.p[self.p[x]]
            x = self.p[x]
        return x

    def union(self, a: str, b: str) -> None:
        ra, rb = self.find(a), self.find(b)
        if ra != rb:
            self.p[rb] = ra


def load(paths: list[Path]) -> list[dict]:
    out = []
    for root in paths:
        for p in sorted((root / "labels").glob("*.json")):
            d = json.loads(p.read_text(encoding="utf-8"))
            d["_label_path"] = str(p.relative_to(root).as_posix())
            d["_root"] = str(root)
            out.append(d)
    return out


def components(samples: list[dict], keys: tuple[str, ...]) -> dict[str, list[dict]]:
    dsu = DSU()
    for s in samples:
        g = s.get("groups") or {}
        missing = [k for k in keys if not g.get(k)]
        if missing:
            raise SystemExit(f"{s['sample_id']}: missing group id(s) {missing}; cannot split without leakage.")
        node = f"sample:{s['_root']}|{s['sample_id']}"
        for k in keys:
            dsu.union(node, f"{k}:{g[k]}")
    comps: dict[str, list[dict]] = defaultdict(list)
    for s in samples:
        comps[dsu.find(f"sample:{s['_root']}|{s['sample_id']}")].append(s)
    return comps


def is_eval_eligible(s: dict) -> bool:
    return s.get("provenance") == "real" and (s.get("ground_truth") or {}).get("source") == "reference_instrument"


def assign(comps: list[list[dict]], fractions: list[float], seed: int) -> list[list[list[dict]]]:
    """Greedy: shuffle components (seeded), then largest first into the split furthest below its target."""
    rng = random.Random(seed)
    comps = comps[:]
    rng.shuffle(comps)
    comps.sort(key=len, reverse=True)
    total = sum(len(c) for c in comps)
    targets = [f * total for f in fractions]
    splits: list[list[list[dict]]] = [[] for _ in fractions]
    sizes = [0] * len(fractions)
    for c in comps:
        i = max(range(len(fractions)), key=lambda j: (targets[j] - sizes[j]) / max(targets[j], 1e-9))
        splits[i].append(c)
        sizes[i] += len(c)
    return splits


def verify_no_leakage(split_samples: dict[str, list[dict]], keys: tuple[str, ...]) -> list[str]:
    seen: dict[tuple[str, str], str] = {}
    problems = []
    for name, ss in split_samples.items():
        for s in ss:
            for k in keys:
                key = (k, s["groups"][k])
                if key in seen and seen[key] != name:
                    problems.append(f"{k}={key[1]} in both {seen[key]} and {name}")
                seen.setdefault(key, name)
    return problems


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Leakage-free group-wise split (vehicle, lamp assembly, workshop).")
    ap.add_argument("--data", type=Path, action="append", required=True, help="dataset root (repeatable)")
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--fractions", type=float, nargs=3, default=[0.7, 0.15, 0.15], metavar=("TRAIN", "VAL", "TEST"))
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--drop-synthetic", action="store_true", help="exclude synthetic samples entirely")
    ap.add_argument("--allow-synthetic-eval", action="store_true",
                    help="PLUMBING TESTS ONLY: allow synthetic samples in val/test (output marked NOT VALIDATION EVIDENCE)")
    ap.add_argument("--random", action="store_true", help=argparse.SUPPRESS)
    a = ap.parse_args(argv)

    if a.random:
        print("REFUSED: random per-sample splitting leaks vehicles/lamps/workshops between splits. "
              "This tool only performs group-wise splits.", file=sys.stderr)
        return 2
    if abs(sum(a.fractions) - 1.0) > 1e-6 or min(a.fractions) < 0:
        ap.error("fractions must be >= 0 and sum to 1")

    samples = load(a.data)
    if not samples:
        ap.error("no labels found (expected <root>/labels/*.json)")
    synth = [s for s in samples if s.get("provenance") != "real"]
    real = [s for s in samples if s.get("provenance") == "real"]
    if a.drop_synthetic:
        synth = []

    if a.allow_synthetic_eval:
        pool, train_only = real + synth, []
    else:
        pool = [s for s in real if is_eval_eligible(s)]
        train_only = synth + [s for s in real if not is_eval_eligible(s)]

    names = ["train", "val", "test"]
    result: dict[str, list[dict]] = {n: [] for n in names}
    # Components are built over ALL samples so that a train-only sample still blocks its groups from eval.
    comps = components(pool + train_only, GROUP_KEYS)
    eval_comps, forced_train = [], []
    for c in comps.values():
        if any(s in train_only for s in c):
            forced_train.append(c)  # contains a sample that may not be used for evaluation -> whole component to train
        else:
            eval_comps.append(c)
    for name, cs in zip(names, assign(eval_comps, a.fractions, a.seed)):
        for c in cs:
            result[name].extend(c)
    for c in forced_train:
        result["train"].extend(c)

    problems = verify_no_leakage(result, GROUP_KEYS)
    if problems:
        print("LEAKAGE DETECTED (bug):\n  " + "\n  ".join(problems[:20]), file=sys.stderr)
        return 3

    eval_has_synth = any(s.get("provenance") != "real" for n in ("val", "test") for s in result[n])
    doc = {
        "created_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "tool": "ml/training/split.py",
        "group_keys": list(GROUP_KEYS),
        "seed": a.seed,
        "fractions": a.fractions,
        "validation_evidence": not eval_has_synth and bool(result["test"]),
        "warning": "NOT VALIDATION EVIDENCE: synthetic samples in val/test" if eval_has_synth else None,
        "roots": [str(p) for p in a.data],
        "splits": {n: [{"root": s["_root"], "label": s["_label_path"], "sample_id": s["sample_id"],
                        "provenance": s.get("provenance")} for s in result[n]] for n in names},
        "counts": {n: {"samples": len(result[n]),
                       "real": sum(s.get("provenance") == "real" for s in result[n]),
                       "synthetic": sum(s.get("provenance") != "real" for s in result[n]),
                       **{k: len({s["groups"][k] for s in result[n]}) for k in GROUP_KEYS}} for n in names},
        "components": {"total": len(comps), "forced_train": len(forced_train)},
    }
    doc["split_hash"] = hashlib.sha256(json.dumps(doc["splits"], sort_keys=True).encode()).hexdigest()
    a.out.parent.mkdir(parents=True, exist_ok=True)
    a.out.write_text(json.dumps(doc, indent=1), encoding="utf-8")
    print(json.dumps(doc["counts"], indent=1))
    if doc["warning"]:
        print("WARNING:", doc["warning"])
    if not result["test"]:
        print("NOTE: test split is empty - no real reference-instrument samples available (expected until data collection starts).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
