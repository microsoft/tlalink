# 03: Ghost-log multi-step emissions

Status: **Proposed (not implemented)**.  
Backends: **TLA+/TLC and Lean 4/Veil** (shared Roslyn instrumentation & event stream); optional future extension for `PLang`.  
Target modules: `Common`, `Tlc`, `Veil`.

## 1. Research alignment & future-proofing

- **ReFlex** (Zhang et al., [arXiv:2612.17672](https://arxiv.org/abs/2612.17672), Dec 2026) shows why real-world optimized systems (batching, pipelining, async I/O, coalescing) resist 1:1 structural correspondence with abstract specs. ReFlex decouples code structure from spec structure using a **specificational ghost log** and splits correctness into two obligations:
  1. **Faithfulness:** the ghost log accurately captures actual execution effects.
  2. **Regrouping / trace validation:** recorded effects can be legally regrouped/linearized into a valid abstract trace.
- **Specular** ([arXiv:2607.25333](https://arxiv.org/abs/2607.25333)) explicitly warns against collapsing observable interleavings (load/check/CAS) purely to shrink the model.
- **Future-proofing choice:** Adopt ReFlex's **ghost-log decoupling** strictly for *non-suspending, locally atomic* C# code steps—never as a license to hide real concurrency interleavings. Keep the two ReFlex concepts visibly separate in `links inspect` and review records: *is the emission faithful to the C# effects?* vs. *does the abstract model accept the emitted sequence?*

## 2. Problem today

TlaLink's `capture` metadata maps a C# point to one observation event. When one C# lock body or helper legitimately performs multiple abstract transitions (e.g., draining a batch of items or atomically completing two state changes), authors must either warp the model to mirror C# batching or drop intermediate transitions.

## 3. Contract design

### Annotation extension (`@link` v4 JSON, no new comment marker)

Extend `capture` entries on a formal binding with optional fields:
- `emit_order` (`int?`, 0-based): explicit sequence order when multiple `capture` entries attach to the same C# endpoint.
- `emission_group` (`string?`): groups ordered entries belonging to one atomic C# step so instrumentation assigns deterministic, chained causal IDs (`seq_i` precedes `seq_{i+1}`).
- `effect_condition` (`string?`): optional restricted scalar guard (reusing the same closed Roslyn expression subset as `state_mapping`—no arbitrary calls or side effects) when a step conditionally emits one of several ghost events.

Example (conceptual):
```json
{
  "bind": [
    {
      "id": "queue::flush_one",
      "source": { "symbol": "M:BatchQueue.Flush", "syntax": "ExpressionStatement", "tokens": "this.items.Clear();" }
    }
  ],
  "capture": [
    {
      "binding": "queue::flush_one",
      "point": "commit",
      "classification": "transition",
      "emission_group": "flush",
      "emit_order": 0,
      "observe": ["queue::count"]
    }
  ]
}
```
Multiple bindings targeting the same `emission_group` at the same Roslyn site emit strictly in `emit_order` order, with synthetic causal predecessor edges chained by the instrumentation runtime.

## 4. Static faithfulness guardrails (Roslyn)

Before instrumentation, preflight enforces:
1. **No suspension inside the emission:** reject `await` or yielding inside the bound span between ordered emissions.
2. **Unique ordering:** duplicate `emit_order` values within one `(site, emission_group)` fail validation.
3. **Lock/atomicity visibility:** if the site accesses shared mutable state, require either a declared `lock`/monitor region or an explicit review note explaining why no competing access is observable.
4. **No hidden callbacks:** reject emissions spanning foreign delegate/virtual/interface invocations unless explicitly excluded or modeled as separate steps.
5. **Restricted `effect_condition`:** validated by the same closed Roslyn walker used by `PrimitiveStateMapping.cs` (pure field/param reads, constants, allowlisted comparisons).

## 5. Inspection & review visibility

- `links inspect` renders the full `emission_group` in `emit_order` sequence, clearly tagging:
  - `multi_step_ghost_emission: true`,
  - the synthetic causal edges between emitted events,
  - the lock/non-suspension check result.
- Reviewers (agent or human) evaluate **faithfulness** (do the emitted ghost events match what the C# code actually executes?) separately from **trace acceptance** (does TLC/Veil match the emitted trace?).

## 6. Controls & acceptance criteria

- Positive: synthetic batched queue fixture where one lock body emits two ordered abstract events and matches both TLC and Veil trace validation.
- Negative (regrouping/order): swapped `emit_order` fails trace validation against the model.
- Negative (faithfulness guardrail): attempting an `emission_group` across an `await` fails preflight with an explicit diagnostic.
- Negative (duplicate order): duplicate `emit_order` in one group fails link validation.
- Negative (impure guard): non-allowlisted method call in `effect_condition` fails Roslyn validation.

## 7. Non-goals

- Full automated static refinement proofs (like Verus/ReFlex) over arbitrary C# code.
- Reordering emitted events across different threads or locks automatically (cross-thread ordering stays governed by explicit causal edges).
- Collapsing observable load/check/CAS steps into a single ghost emission.
