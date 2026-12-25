# Future enhancements

Status: **Proposed designs, with implementation status noted in each specification**.

This directory breaks down TlaLink's highest-leverage future enhancements—originally synthesized in [sota-adoptions.md](../proposals/sota-adoptions.md)—into standalone, implementation-ready specifications grounded in current open-source tools and publications (2024–2026).

Each spec includes:
- a **research alignment** note explaining the current state of the art, upstream formats, and why the chosen design is future-proof;
- **backend parity** across TLA+/TLC, Lean 4/Veil, and P/PChecker;
- **typed schema/contract design** matching TlaLink's schema-4 / `@link` v4 rules;
- **evidence and incomplete-outcome boundaries**;
- **positive, negative, and incomplete controls**; and
- **explicit non-goals**.

## Specs

| # | Enhancement | Primary SOTA Alignment | TLA+/TLC | Lean 4/Veil | P/PChecker | Effort | Risk |
|---|---|---|---|---|---|---|---|
| 01 | [Binding-mapped counterexample digest](01-counterexample-digest.md) | ModelWisdom (`ModelDigest`, 2026); TLC `-dumpTrace json` & ITF | Yes | Yes | Yes | Small | Low |
| 02 | [Sidestep & templatized trace validation](02-sidestep-trace-validation.md) | TraceLink / PGo (*OOPSLA 2025*); TLC Trace Validation (*SoSyM* 2026) | Both parts | Sidestep fast path | N/A | Medium | Medium |
| 03 | [Ghost-log multi-step emissions](03-ghost-step-emissions.md) | ReFlex ([arXiv:2612.17672](https://arxiv.org/abs/2612.17672), Dec 2026) | Yes | Yes | Optional later | Medium | Medium |
| 04 | [Counterexample-to-C# replay scaffold](04-counterexample-replay-scaffold.md) | Specular ([arXiv:2607.25333](https://arxiv.org/abs/2607.25333)); Microsoft Coyote | Yes | Yes | Yes | Medium–Large | Medium |
| 05 | [Model-coverage & uncovered-transition frontier](05-model-coverage-frontier.md) | Mocket; TLC `-dump dot,actionlabels` | Partial (export-gated) | Easiest first | N/A | Small–Medium | Low |
| 06 | [LeanCIL evidence adapter](06-leancil-evidence-adapter.md) | [NethermindEth/LeanCIL](https://github.com/NethermindEth/LeanCIL) (method + closure CIL proofs in Lean 4) | N/A (complementary leaf proof) | Same Lean 4 stack | N/A | Medium | Low–Medium |

## Recommended implementation order

1. **Increment A — Read-only visibility:** `01` (digest) and `05` (Veil-first `model_coverage`). Neither changes `@link` grammar or C# instrumentation.
2. **Increment B — Trace scalability & triage:** `02` (causal-aware sidestep frontier + pinned TLA+ trace helper module).
3. **Increment C — Structural decoupling:** `03` (`capture` multi-step ghost emissions with faithfulness/regrouping checks and `links inspect` visibility).
4. **Increment D — Bug reproduction loop:** `04` (`counterexample scaffold` generating `replay-plan.json` + optional Microsoft Coyote xUnit stub).
5. **Increment E — Compiled leaf proofs (parallel/independent):** `06` (`leancil-verify` stage pinning method-plus-closure Release CIL proofs for pure/low-level C# helpers).

## Shared design rules

All five specs preserve TlaLink's core invariants from [DESIGN.md](../../DESIGN.md):
- Keep TlaLink a **deterministic, local C#/.NET 10 CLI**—do not bundle an LLM agent runtime, MCP server, custom model checker, or custom .NET thread scheduler.
- Keep **typed C# contracts and schema-4 JSON** everywhere; no raw property bags, heuristic name pairing, or legacy compatibility branches.
- Keep **incomplete outcomes explicit** (budget exhaustion, truncation, unparseable native output, or frontier overflow never become `passed` or `rejected`).
- Keep **agent self-review distinct from human approval**.
