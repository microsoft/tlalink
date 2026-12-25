# 05: Model-coverage & uncovered-transition frontier

Status: **Proposed (not implemented)**.  
Backends: **Lean 4/Veil** (first—reachable graph already archived); **TLA+/TLC** (optional export-gated via `-dump dot,actionlabels`); **P/PChecker** (future).  
Target modules: `Veil`, `Tlc`, `Common`.

## 1. Research alignment & future-proofing

- **Mocket** (model-checking-guided testing for distributed systems) demonstrates that passive trace validation only checks what tests happened to run. Exported model state graphs turn the model into a **coverage map and guide** that reveals unexercised transitions and guides test writers toward high-value interleavings.
- **TLC state-graph export:** TLC natively exports labeled transition graphs via:
  ```powershell
  tlc2.TLC -dump dot,actionlabels,colorize output.dot spec.tla
  ```
  (with ongoing community work around structured JSON state-graph exports).
- **Veil advantage in TlaLink:** TlaLink's Veil trace matcher **already enumerates and archives the complete reachable finite graph** (with native state/action labels and declared state limit) for every trace-validated finite instance. Computing uncovered actions/edges over Veil therefore requires **zero extra model-checker runs**.

## 2. Problem today

Trace validation answers: *"Did this C# run stay inside the model?"* It does **not** answer: *"Which reachable model actions, error branches, or transitions have our C# runs never exercised?"* A passing trace that only hits the happy path gives weak confidence.

## 3. Contract design

### Typed contract (`Common`)

Extend trace-validation receipts and `campaign report` nodes with an optional `model_coverage` section (absent—never zeroed—when the backend does not export a reachable graph):

```json
{
  "model_coverage": {
    "graph_source": "veil-reachable-graph",
    "graph_complete": true,
    "state_limit_hit": false,
    "total_reachable_states": 148,
    "total_reachable_edges": 412,
    "hit_actions": [
      { "native_action": "Admit", "binding_ids": ["gate::admit"], "hit_count": 12 }
    ],
    "unhit_actions": [
      { "native_action": "DrainTimeout", "binding_ids": ["gate::timeout"], "source_symbols": ["M:Gate.OnTimeout"] }
    ],
    "unhit_edges_sample": [
      { "from_state_id": "s17", "native_action": "Cancel", "to_state_id": "s42" }
    ],
    "omitted_unhit_edges": 18
  }
}
```

### Multi-run aggregation (`campaign report`)
- When comparing multiple trace runs over the **same pinned model graph**, `campaign report` may compute the union of `hit_actions` across explicitly selected `--run` entries.
- Never aggregate across runs whose model inputs, instantiation parameters, or graph fingerprints differ; mark those comparisons explicitly `incomparable`.

### Backend path
1. **Veil (Increment A):** Compute directly from the already-archived finite reachable graph + matched trace witness path(s). Zero Lean rerun needed.
2. **TLC (later increment):** Optional opt-in `-dump dot,actionlabels` (or structured JSON graph dump when supported by the pinned TLC version), parsed into the same `model_coverage` contract with an explicit `graph_source = "tlc-dump-dot-actionlabels"`. Bounded by graph size limit; exceeding the limit sets `graph_complete = false`.

## 4. Evidence & soundness boundary

- **Explicit label:** Always present as **"trace-hit coverage of finite model graph"**, never as C# line/branch code coverage or proof completeness.
- **Incomplete graphs:** If `state_limit_hit` or `graph_complete == false`, warn prominently so `unhit_actions` is not misread as an exhaustive list of missing behaviors.
- **Missing metrics are not zero:** When a stage has no graph export, omit `model_coverage` rather than emitting empty arrays or `0%`.
- **Policy separation:** `model_coverage` is informational by default; it never auto-fails existing `accept` policies unless a consumer explicitly configures a threshold.
- **No generic badge:** Do not collapse action-hit counts into a single "verified" or "100% covered" headline.

## 5. Controls & acceptance criteria

- Positive (Veil): synthetic fixture with one unexercised error branch; `model_coverage` lists that action and its `@link` binding ID / Roslyn symbol under `unhit_actions`.
- Positive (multi-run union): two Veil trace runs hitting disjoint branches report combined `hit_actions` in `campaign report` when graph fingerprints match.
- Guard (mismatched graphs): unioning runs with different model parameters/hashes is refused as `incomparable`.
- Incomplete (state limit): artificially low graph state limit sets `graph_complete = false` and `state_limit_hit = true`.
- Absent (TLC without graph export): `model_coverage` is omitted (not zero).

## 6. Non-goals

- Replacing C# code-coverage tools (e.g., Coverlet).
- Automatically driving live C# execution loops inside TlaLink (leave test authorship/scheduling to humans, agents, or Coyote).
- Turning model-action hit rates into a substitute for correspondence review or negative controls.
