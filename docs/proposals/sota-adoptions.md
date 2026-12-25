# Proposal: State-of-the-art adoptions for TlaLink

Status: **Proposal (not implemented)**.  
Scope: C#/.NET 10 toolchain, Roslyn-anchored `@link` v4, schema-4 manifests, and TlaLink's existing native backends (`Tla`, `Tlc`, `Apalache`, `Veil`, `Dafny`, `PLang`).

This specification selects the five highest-leverage ideas from recent open-source systems and publications (2025–2026) that strengthen TlaLink's core niche—**keeping formal models, C# correspondence, and execution evidence in sync as code evolves**—without duplicating what other tools already own.

## 1. Guiding constraints and non-goals

Consistent with [DESIGN.md](../../DESIGN.md) and TlaLink's pre-alpha principles:

- **Adopt mechanisms, not platforms.** Do not rebuild an autonomous agent orchestrator (owned by [Specular](https://github.com/specular-org/Specular), formerly Specula, [arXiv:2607.25333](https://arxiv.org/abs/2607.25333)), a new model checker, a new theorem prover, or a new .NET thread scheduler (owned by [Microsoft Coyote](https://github.com/microsoft/coyote)).
- **Preserve strict evidence boundaries.** Digests, trace optimizations, ghost sequences, and reproduction harnesses never turn a missing witness, timeout, budget exhaustion, or agent explanation into acceptance or a C# correctness proof.
- **Typed contracts only.** New receipts, projections, and CLI outputs use named C# records and schema-4 JSON with explicit omission counts—no raw property bags, no heuristic name matching, and no parallel binding catalogs.
- **One current design.** No backward-compatibility branches or legacy schema aliases; when an increment lands, update producers, consumers, fixtures, and docs together.
- **C#/.NET focus.** All source-side resolution, instrumentation, and replay remain anchored in Roslyn and explicit compiler context.

## 2. Prioritized workstreams

| Order | Workstream | Primary SOTA source | Target modules | Effort | Risk |
|---|---|---|---|---|---|
| 1 | Counterexample digest (`explain --digest`) | ModelWisdom (`ModelDigest`, early 2026) | `Common`, `Tlc`, `Veil`, `PLang` | Small | Low |
| 2 | Templatized & sidestep trace validation | TraceLink / PGo (*OOPSLA 2025*); TLC Trace Validation (*SoSyM* 2026) | `Tlc`, `Veil`, `Common` | Medium | Medium |
| 3 | Ghost-log multi-step emissions (`capture.emit`) | ReFlex ([arXiv:2612.17672](https://arxiv.org/abs/2612.17672), Dec 2026) | `Common`, `Tlc`, `Veil` | Medium | Medium |
| 4 | Counterexample-to-C# replay scaffold (Coyote) | Specular ([arXiv:2607.25333](https://arxiv.org/abs/2607.25333)); Microsoft Coyote | `Common`, `Tlc`, `Veil`, `PLang` | Medium–Large | Medium |
| 5 | Uncovered-transition frontier report | Mocket (model-checking-guided testing) | `Veil`, `Tlc`, `Common` | Small–Medium | Low |

Workstreams 1 and 5 are read-only projections over existing archived evidence and can land first with minimal risk. Workstreams 2 and 3 improve trace-validation scalability and fidelity. Workstream 4 closes the bug-reproduction loop for C# engineers.

---

## 3. Workstream 1: Binding-mapped counterexample digest

### Idea adopted
From **ModelWisdom** (`ModelDigest` / `ModelVisualizer`, early 2026): condense large model-checker counterexample traces into minimal state-delta steps mapped back to specification actions and source locations, so neither humans nor coding agents have to wade through full raw state dumps.

### Problem today
Native counterexamples from TLC, Veil, and P/PChecker repeat full unchanged state snapshots and report native action names without Roslyn binding context. Agents spend excessive context and time reconstructing what actually changed and which C# member owns the failing step.

### Specification

1. **CLI surface** (additive flag on existing `explain` / `project explain`):
   - `--digest` (boolean, default `false`) emits a compact `counterexample_digest` projection alongside existing fields without altering the underlying archived receipt.
   - Optional `--digest-limit <N>` (default `32`, max `512`) bounds emitted steps while recording `omitted_steps`.
2. **Typed contract** (in `Common`):
   - `CounterexampleDigest`:
     - `backend`: `"tlc" | "veil" | "p"`
     - `property_name`: `string?` (exact native invariant/property/liveness name if emitted)
     - `kind`: `"safety" | "deadlock" | "liveness" | "assertion" | "unknown"`
     - `total_steps`: `int`
     - `omitted_steps`: `int`
     - `cycle_start_step`: `int?` (for TLC/Veil liveness lassos)
     - `steps`: `IReadOnlyList<CounterexampleStepDigest>`
   - `CounterexampleStepDigest`:
     - `index`: `int` (0-based)
     - `native_action`: `string?`
     - `binding_ids`: `IReadOnlyList<string>` (resolved from the run's pinned `@link` map; empty if unlinked environment action)
     - `source_symbols`: `IReadOnlyList<string>` (Roslyn documentation IDs from those bindings)
     - `deltas`: `IReadOnlyDictionary<string, StateFieldDelta>` (only variables whose value changed relative to `index - 1`; step `0` records initial values or marks `is_initial = true`)
     - `omitted_deltas`: `int`
   - `StateFieldDelta`: `{ "before": string?, "after": string }` (canonical native spelling; no type coercion or lossy truncation without marking `truncated = true`).
3. **Reader discipline**:
   - Reconstruct strictly from archived native counterexample output + archived `@link` index. Never re-run a checker or inspect mutable workspace files.
   - If a native output format cannot be parsed completely, return `digest_status = "incomplete"` with a reason rather than guessing missing steps.
4. **Controls & acceptance**:
   - Positive fixtures for: TLC safety violation, TLC liveness lasso, Veil safety violation, and unlinked environment step.
   - Negative/incomplete fixtures for: truncated native log and unparseable variable value (must report `incomplete` and preserve omission counts).
   - Verify no existing `accept` or `report` verdict changes when `--digest` is enabled.

---

## 4. Workstream 2: Templatized & sidestep trace validation

### Idea adopted
From **TraceLink / PGo** (Hackett & Beschastnikh, *OOPSLA 2025*):
1. **Templatized trace validation specs** that keep the checker-facing trace spec small and parameterized instead of inlining large monolithic trace logic.
2. **Sidestep path validation** that checks trace transitions incrementally and catches mismatches earlier with lower search overhead.

Complemented by **TLC Trace Validation** (Cirstea, Kuppe, Loillier, Merz, *SoSyM* 2026) for handling partial/incomplete state observations.

### Problem today
In `Tlc` and `Veil`, trace validation currently relies on either constrained TLC search over recorded events or enumerating a finite reachable graph in Veil followed by DFS backtracking with a product-state budget. On longer traces or specs with unlogged hidden actions, product-state budgets can exhaust early and end as `incomplete`.

### Specification

1. **Per-step deterministic fast path ("sidestep check")**:
   - Before entering full backtracking over hidden actions, attempt a bounded single-step transition check from the current candidate state(s) matching the next event's binding ID and observed scalar values.
   - Maintain a *frontier set* of compatible model states rather than committing greedily to one branch; when the frontier size stays within `frontier_limit`, proceed step-by-step (BFS over trace index).
   - When an event cannot extend any state in the frontier within `max_hidden_steps`, emit a **localized mismatch diagnostic** naming:
     - the failing `event_index`,
     - the event's `binding_id` and causal predecessors,
     - the last non-empty frontier size and sample candidate states,
     - whether the failure is a **hard mismatch** (frontier exhausted within exact hidden-step bound) vs. **incomplete** (budget/deadline/frontier limit hit).
2. **Templatized trace adapter (TLA+ / TLC)**:
   - Factor shared trace-matching boilerplate (event indexing, causal predecessor check, scalar projection, hidden-action allowance, omission tracking) into one shipped, pinned TLA+ helper module under `src/tlalink/Tla/` rather than regenerating redundant logic per target.
   - Pin the shipped helper's bytes in the stage's native import closure and result-store key, just like shipped synchronization primitive kind modules.
3. **Evidence & soundness boundary**:
   - Frontier truncation, `max_hidden_steps` exhaustion, or product-budget exhaustion **must** produce outcome `incomplete`—never `failed`/`rejected` and never `passed`.
   - Archive readers independently re-verify the recorded witness path (or frontier exhaustion proof within budget) without re-executing Lean or TLC.
4. **Controls & acceptance**:
   - Positive: long trace with repeated hidden actions that previously hit DFS backtracking slowdown; must produce a valid witness with fewer expanded product states.
   - Positive (branching): ambiguous early observation where two model states match event `k`, only one matches event `k+1`; frontier check must retain both and accept the valid path.
   - Negative: single mutated scalar or out-of-order causal edge; must report localized mismatch at the exact `event_index`.
   - Incomplete: artificially low `frontier_limit` / `max_hidden_steps`; must return `incomplete`, not rejection.

---

## 5. Workstream 3: Multi-step ghost emissions (`capture.emit`)

### Idea adopted
From **ReFlex** (Zhang et al., [arXiv:2612.17672](https://arxiv.org/abs/2612.17672), Dec 2026): real-world systems use batching, pipelining, `async/await` continuations, and coalescing that break 1:1 structural correspondence between a single code statement and a single spec action. ReFlex decouples code structure from spec structure via an explicit **ghost log** of semantic effects.

### Problem today
TlaLink's `capture` metadata ties one C# point closely to one transition observation. When a single C# method flushes a batch, coalesces two state updates under one lock, or emits a logical step before/after a continuation, authors are pushed to either distort the formal model to mirror C# or omit observable transitions.

### Specification

1. **Annotation schema extension** (within `@link` v4 JSON, no new marker or external file):
   - Add an optional `emit_index` (non-negative `int`, ordered per site) and optional `guard_expr` reference on `capture` entries, allowing one bound C# endpoint to emit an explicit, deterministic **sequence** of typed logical events at a single execution point—still using only the existing scalar observation and `arguments` contract.
   - Example: a single `FlushBatch()` lock body can emit `queue::dequeue` followed by `queue::commit_batch` with exact causal chaining (`seq_i` precedes `seq_{i+1}`) generated automatically by the instrumentation runtime.
2. **Guardrails (preventing hidden interleavings)**:
   - Multi-event emission is allowed **only** when the bound C# site is verified by Roslyn to be non-suspending (no `await` between emitted steps) and, for shared mutable state, inside a single declared lock or atomic region.
   - Every emitted step retains its own binding ID and appears separately in the recorded trace and `links inspect` output.
   - Do **not** allow multi-event emissions to collapse observable competing accesses or callback invocations (preserving the Specula/Specular warning documented in [04-tlalink-decisions.md](../research/specula/04-tlalink-decisions.md)).
3. **Inspection & review visibility**:
   - `links inspect` displays emitted sequences in order, highlighting the synthetic causal edge between them and flagging `multi_step_atomic_emission` so agent/human reviewers verify that no intermediate state is observably exposed to other threads.
4. **Controls & acceptance**:
   - Positive: synthetic batched queue fixture where one lock body emits two sequential abstract events and matches the TLA+ (and Veil) spec.
   - Negative (model mismatch): reversed emission order must be rejected by trace matching.
   - Negative (invalid C# site): attempting multi-step emission across an `await` boundary must be rejected during validation/preflight, not silently captured.

---

## 6. Workstream 4: Counterexample-to-C# replay scaffold (Microsoft Coyote bridge)

### Idea adopted
From **Specular** ([arXiv:2607.25333](https://arxiv.org/abs/2607.25333)): close the loop from an abstract model-checker violation back to an executable implementation-level reproduction.  
From **Microsoft Coyote**: reuse an existing, mature .NET controlled-concurrency scheduler instead of writing a new one.

### Problem today
TlaLink can catch a bug in TLA+, Veil, or P, and can check recorded C# traces against a model. However, turning a model-checker counterexample into a reproducible C# failing test is still manual work—the highest-friction step for engineers who do not read formal specs.

### Specification

1. **Scope**: Optional, explicit CLI command (e.g. `counterexample scaffold --run <dir> --out <new-dir>`) that generates a **separate, uncompiled-into-product** reproduction test project scaffold from an archived `CounterexampleDigest` (Workstream 1).
2. **Generated artifacts** (written to a new output directory; never edits product files):
   - A structured `replay-plan.json` (schema 4) mapping each counterexample step to its `@link` binding ID, Roslyn member ID, actor/operation hint, and observed scalar deltas.
   - A starter xUnit + Coyote C# test stub (`ReplayTests.cs`) encoding the expected step ordering and invariant assertion comments, with explicit `TODO` markers wherever data inputs or environment doubles cannot be synthesized deterministically.
3. **Hard boundary**:
   - Generated scaffolds are **reproduction aids, not evidence of bug absence or confirmation**. Only an executed test run producing a concrete failure trace (archived separately) establishes reproduction.
   - Coyote itself is **not** bundled into TlaLink's core runtime or required for any existing command; it is an optional consumer dependency in the generated test project.
4. **Controls & acceptance**:
   - Positive: given a synthetic TLC race counterexample digest with linked bindings, `counterexample scaffold` emits a valid `replay-plan.json` and compilable C# stub referencing exact Roslyn symbols.
   - Guard: unlinked steps are emitted as explicit environment placeholders, never dropped silently.
   - Guard: running on a non-counterexample run (e.g. passing or incomplete run) fails cleanly with an explicit error.

---

## 7. Workstream 5: Uncovered-transition frontier report

### Idea adopted
From **Mocket** (model-checking-guided testing): use the model's explored state/action graph to identify which reachable transitions and states real execution traces have *not* yet exercised.

### Problem today
Trace validation proves that recorded C# runs stayed inside the model, but says little about how much of the model's reachable behavior those runs actually covered. A passing trace that only hits the happy path gives weak confidence.

### Specification

1. **Data source**: Reuse the reachable graph already emitted by Veil trace validation (and optional action-hit summaries exported by TLC trace/model-checking runs when available).
2. **Report surface** (extend `campaign report` / trace result summary):
   - `model_coverage` (explicitly labeled **trace-hit coverage of finite model graph**, never C# code coverage):
     - `reachable_actions`: distinct linked/unlinked model actions present in the finite graph.
     - `hit_actions`: actions matched along accepted trace witness path(s).
     - `unhit_actions`: actions never matched, paired with their `@link` binding IDs and Roslyn symbols where linked.
     - `unhit_edges_sample`: bounded list of reachable `(from_state, action, to_state)` edges never hit, with `omitted_edges` count.
3. **Boundary**:
   - Report missing metrics as absent (never `0`).
   - Do **not** aggregate model-action hit rates into a generic "verified" or "coverage %" badge, and do not auto-fail existing acceptance policies unless a consumer explicitly opts in.
4. **Controls & acceptance**:
   - Positive: Veil trace fixture with one intentionally unexercised error branch; report must list that branch's action and binding ID under `unhit_actions`.
   - Incomplete graph: if the model graph hit its state limit, mark `model_coverage.graph_complete = false` so unhit lists are not mistaken for exhaustive gaps.

---

## 8. Explicitly out of scope (do not adopt)

- **Bundled LLM agent loops / MCP servers inside the TlaLink binary.** Keep TlaLink as a deterministic CLI operated by external coding agents via workspace skills.
- **Replacing TLA+, Veil, Dafny, or P with a single custom IR/verifier.** Multi-backend explicit claims are a strength, not accidental duplication.
- **Code-generation-first workflows (PGo / Dafny-to-C# as default).** TlaLink's value is linking *hand-written, idiomatic C#*, not forcing rewrites into generated code.
- **Custom .NET thread/task scheduler.** Delegate deterministic interleaving control to Microsoft Coyote when needed.
- **Automatic human-review discharge.** No digest, frontier report, ghost emission, or replay scaffold may satisfy a human review obligation.

## 9. Recommended sequencing

1. **Increment A — Read-only visibility (Workstreams 1 & 5):** Implement `CounterexampleDigest` and `model_coverage` over existing archived Veil/TLC/P runs. Zero changes to `@link` grammar or instrumentation.
2. **Increment B — Trace scalability (Workstream 2):** Add the frontier/sidestep fast path and pinned TLA+ trace helper module, validated on synthetic long/branching/incomplete fixtures.
3. **Increment C — Structural decoupling (Workstream 3):** Add `capture` multi-step ghost emissions with Roslyn non-suspension checks and `links inspect` visibility.
4. **Increment D — Optional replay loop (Workstream 4):** Add `counterexample scaffold` producing `replay-plan.json` and Coyote/xUnit stubs from `CounterexampleDigest`.
