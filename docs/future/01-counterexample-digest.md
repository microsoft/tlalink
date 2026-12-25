# 01: Binding-mapped counterexample digest

Status: **Proposed (not implemented)**.  
Backends: **TLA+/TLC, Lean 4/Veil, P/PChecker** (shared contract in `Common`).  
Target modules: `Common`, `Tlc`, `Veil`, `PLang`.

## 1. Research alignment & future-proofing

- **ModelWisdom (`ModelDigest`, early 2026)** demonstrates that dumping raw model-checker traces directly into human or LLM context wastes budget and hides semantic bugs. Pre-digesting traces into compact, delta-encoded steps linked back to spec artifacts sharply improves debugging and automated repair.
- **TLC `-dumpTrace json` and ITF (Informal Trace Format):** Modern TLC supports structured trace export (`-dumpTrace json trace.json`), though plain JSON loses some TLA+ type distinctions (e.g., sets vs. tuples/functions). **ITF** (widely used across Apalache and TLA+ tooling) preserves richer type tags.
- **Future-proofing choice:** Define a **backend-neutral `CounterexampleDigest` record** in `Common` whose field values preserve canonical string/tagged spellings without lossy JSON coercion. Keep parser adapters pluggable so TLC can prefer structured `-dumpTrace json` (or ITF when available) with plain-text fallback only when structured output is absent, Veil reads its archived native counterexample/graph witness, and P reads PChecker's emitted trace.

## 2. Problem today

Native counterexamples from TLC, Veil, and P repeat unchanged state variables on every step and name internal operators/actions without Roslyn binding context. Agents and humans must manually correlate those names back to `@link` IDs and C# members.

## 3. Contract design

### CLI surface
- Additive flags on `explain` and `project explain`:
  - `--digest` (`bool`, default `false`): emit `counterexample_digest` alongside existing fields.
  - `--digest-limit <N>` (`int`, default `32`, max `512`): bound emitted steps while preserving `omitted_steps`.
  - `--digest-delta-limit <M>` (`int`, default `32`, max `256`): bound emitted variable deltas per step while preserving `omitted_deltas`.

### Typed records (`Common`)

```json
{
  "digest_status": "complete",
  "digest_source": "tlc-dump-trace-json",
  "backend": "tlc",
  "property_name": "NoLostUpdate",
  "kind": "safety",
  "total_steps": 6,
  "omitted_steps": 0,
  "cycle_start_step": null,
  "steps": [
    {
      "index": 0,
      "is_initial": true,
      "native_action": null,
      "binding_ids": [],
      "source_symbols": [],
      "deltas": {
        "active": { "before": null, "after": "0", "type_tag": "int", "truncated": false }
      },
      "omitted_deltas": 0
    }
  ]
}
```

- `digest_status`: `"complete" | "partial" | "incomplete"`.
- `digest_source`: explicit provenance (`"tlc-dump-trace-json"`, `"itf"`, `"tlc-text"`, `"veil-trace"`, `"pchecker-trace"`).
- `kind`: `"safety" | "deadlock" | "liveness" | "assertion" | "unknown"`.
- `StateFieldDelta`: `{ before, after, type_tag, truncated }`, preserving exact canonical spelling from the native emitter. `type_tag` is optional (`null` when the native emitter lacks type info—never guessed).
- `binding_ids` and `source_symbols` are resolved strictly from the run's **archived** `@link` map, never mutable workspace files.

## 4. Backend adapters

| Backend | Primary source | Fallback | Special cases |
|---|---|---|---|
| `Tlc` | Structured `-dumpTrace json` (and ITF if emitted by `Apalache` or future TLC) | Archived stdout trace parser | Preserve `cycle_start_step` for liveness lassos; handle stuttering steps explicitly. |
| `Veil` | Archived finite check / temporal violation output | None (mark `incomplete`) | Distinguish temporal product states from model states. |
| `PLang` | Archived PChecker trace JSON/log | Text error trace parser | Map machine/event names to P `@link` bindings when present; preserve unlinked environment events. |

## 5. Evidence & failure boundaries

- Strictly **read-only projection** over archived bytes. Enabling `--digest` never reruns a checker or changes any `accept` / `report` verdict.
- Truncated logs, missing structured files, or unparseable values produce `digest_status = "incomplete"` (with a structured reason) rather than omitting steps silently.
- Digests are triage aids, not proof summaries or approval receipts.

## 6. Controls & acceptance criteria

Using maintained fixtures under `tests/TlaLink.Tests/Fixtures`:
- Positive: TLC safety violation (with `-dumpTrace json`), TLC liveness lasso (`cycle_start_step` set), Veil safety violation, PChecker assertion failure, and an unlinked environment step (`binding_ids = []`).
- Incomplete: truncated native output and malformed variable value (must emit `digest_status = "incomplete"` and preserve omission counts).
- Byte-preservation: `type_tag` stays `null` when absent; no silent coercion of TLA+ sets/sequences into lossy JSON arrays.

## 7. Non-goals

- Calling an LLM to summarize counterexamples inside TlaLink (leave narrative explanation to external coding agents reading the structured digest).
- Replacing raw archived native logs (always keep raw logs authoritative).
