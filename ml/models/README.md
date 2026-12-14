# ml/models — model registry

**Status: empty. There is no trained model and no validated model.**

| File | Purpose |
|---|---|
| `registry.json` | The list of models that passed the deployment gate. Currently `"models": []`. |
| `*.mlpackage` | Core ML ML Program packages produced by `ml/training/convert_coreml.py`. These are large binaries: store them in Git LFS or an artifact store, not in plain git. |
| `*.metrics.json` | Copy of the `evaluate.py` output that admitted the model. Its SHA-256 is recorded in the registry entry. |

## Rules

1. **Versioning.** Each model has a semantic version:
   - MAJOR: input/output contract changes (grid, classes, flags).
   - MINOR: retrained on new data or with a new architecture, same contract.
   - PATCH: re-export or metadata-only changes.

   A registry entry must also carry:
   - dataset hash(es) (`sb_common.dataset_hash`);
   - split hash;
   - training git commit;
   - the metrics JSON and its SHA-256.
2. **Only gated models are registered.** `convert_coreml.py --register` re-computes the gate from the metrics file and refuses development builds.
3. **Advisory only.** The iOS app and the desktop app label model output as `AiPrediction`. It may:
   - pre-fill a suggestion;
   - raise a warning (e.g. "pattern looks irregular");
   - disagree with the measurement visibly.

   It must never replace the deterministic measurement or change the decision outcome.
4. **Retirement.** Never delete an entry. Add `"retired": true` and a reason, so that old reports remain traceable to the model that produced their AI annotations.
5. **Synthetic-only models** (trained without real data) may exist as development builds (`-dev` version suffix, metadata `DEV BUILD - NOT FOR DEPLOYMENT`). They are never registered.
