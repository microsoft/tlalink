# 02: Sidestep & templatized trace validation

Status: **Proposed (not implemented)**.  
Backends: **TLA+/TLC** (both parts) and **Lean 4/Veil** (sidestep frontier fast path).  
Target modules: `Tlc`, `Veil`, `Common`, `Tla`.

## 1. Research alignment & future-proofing

- **TraceLink / PGo** (Hackett & Beschastnikh, *OOPSLA 2025*) introduces two complementary techniques for scalable trace validation:
  1. **Templatization:** minimizing the size and complexity of the TLA+ tracing specification so checking stays tractable on large traces.
  2. **Sidestep:** a **causal-aware trace path validation strategy** that detects the *earliest problem point* where an execution trace diverges from the model—shortening counterexamples by ~32% and catching bugs faster than naive full-trace checking (uncovering 9 previously undetected bugs in PGo's TCB).
- **TLC Trace Validation** (Cirstea, Kuppe, Loillier, Merz, *SoSyM* 2026) establishes the standard constrained-TLC pattern for partial/incomplete traces with unlogged internal transitions.
- **Future-proofing choice:** Separate **trace matching strategy** (causal-aware frontier / sidestep) from **backend encoding** (templatized TLA+ helper module vs. Veil finite graph). Both backends share one typed mismatch diagnostic contract in `Common`.

## 2. Problem today

- In `Veil`, trace validation enumerates a finite reachable graph and runs depth-first backtracking with a product-state budget. Longer traces or repeated hidden actions can exhaust that budget and fall back to `incomplete`.
- In `Tlc`, per-target trace specs risk duplicating event-indexing, causal-predecessor, and scalar-projection boilerplate—and failing traces often report late or noisy errors instead of pinpointing the earliest causal divergence.

## 3. Design

### Part A: Causal-aware sidestep frontier matcher (shared algorithm for `Veil` and `Tlc` post-check)

1. Order trace events respect causal predecessors (partial-order frontier of *currently enabled* events whose predecessors are already matched).
2. Advance step-by-step across a **deduplicated model-state frontier** `F_k` instead of committing greedily to one DFS branch:
   - Compute `F_{k+1}` by applying up to `max_hidden_steps` declared hidden actions followed by any causally ready event matching its `binding_id` and observed scalar values.
   - Deduplicate `F_{k+1}` by canonical state identity (reusing Veil's existing `BEq`/`Hashable` contract with collision check, or canonical TLC state fingerprint).
3. Stop immediately at the **earliest event/frontier index `k`** where:
   - `F_{k+1}` is empty **within the exact hidden-step bound and without hitting any budget limit** → **localized mismatch** (`status = "mismatch"`), pinpointing the earliest failing point instead of unwinding the whole trace.
   - `frontier_limit`, `max_hidden_steps`, or `product_budget` is exceeded → **`status = "incomplete"`** (never reported as a mismatch).
4. Record a minimal prefix witness up to `k` alongside candidate states in `F_k` so agents/humans inspect only the divergent prefix (mirroring TraceLink's sidestep triage benefit).

### Part B: Templatized TLA+ trace helper module (`Tla` / `Tlc`)

- Ship one pinned, parameterized TLA+ helper module under `src/tlalink/Tla/` encapsulating:
  - trace event cursor and causal-predecessor readiness,
  - scalar projection matching (including primitive `state_mapping` snapshots),
  - bounded hidden-action allowances,
  - structured mismatch reporting.
- Consumer/generated trace configs instantiate this module instead of duplicating boilerplate per target.
- Pin the shipped helper's bytes into the stage's native import closure and result-store key (same discipline as shipped synchronization primitive kind modules).

### Typed diagnostic contract (`Common`)

```json
{
  "trace_validation_status": "mismatch",
  "strategy": "sidestep-frontier",
  "earliest_failure_index": 14,
  "ready_events": [
    { "event_id": "e14", "binding_id": "queue::dequeue", "predecessors": ["e12", "e13"] }
  ],
  "last_frontier_size": 2,
  "hidden_step_bound": 3,
  "budget_exhausted": false,
  "prefix_omitted_events": 0,
  "candidate_states_sample": ["..."]
}
```

## 4. Evidence & soundness boundary

- Frontier truncation, deadline expiration, `hidden_step_bound` exhaustion, or oversized graphs **must** classify as `incomplete`, never `mismatch` or `matched`.
- An archived reader independently validates the recorded witness path (for `matched`) without re-executing Lean or TLC.
- Sidestep mismatch detection identifies the earliest divergence relative to the declared model, hidden actions, and causal order; it does not prove general implementation refinement.

## 5. Controls & acceptance criteria

- Positive (hidden-action stress): long trace with repeated hidden actions matches cleanly with lower product-state expansion than naive DFS.
- Positive (ambiguous branching): two model states match event `k`, only one matches `k+1`; frontier preserves both and accepts the valid path.
- Negative (early divergence): single mutated scalar at step 4 of a 40-step trace reports `earliest_failure_index = 4` (not step 40 or generic failure).
- Negative (causal inversion): swapped causally dependent events trigger localized mismatch.
- Incomplete: artificially low `frontier_limit` or `hidden_step_bound` reports `status = "incomplete"`.
- Byte-pinning: modifying the shipped TLA+ trace helper invalidates TLC result-store reuse and preflight applicability.

## 6. Non-goals

- Replacing TLC or Veil with a custom TLA+ interpreter.
- Automatically generating C# implementations from specs (unlike PGo's compilation-first workflow).
- Relaxing causal predecessor checks to force traces to pass.
