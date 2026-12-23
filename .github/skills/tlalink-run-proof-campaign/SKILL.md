---
name: tlalink-run-proof-campaign
description: 'Design and run a repeatable TlaLink proof campaign for a concrete C# safety, deadlock or progress risk. Use when creating a project, selecting Veil/TLA+/Dafny/P stages, adding controls, recording a C# execution, reassessing evidence or explaining what remains unproved.'
---

# Run a proof campaign from one concrete risk

Use the project workflow as the single input surface. Do not assemble an
unrecorded sequence of low-level checker commands and call it a campaign.
Read [project workflow](../../../REFERENCE.md#project-workflow),
[checker selection](../../../REFERENCE.md#choosing-tools-and-checkers) and
[agent safeguards](../../../AGENTS.md) before authoring the package.

Use [source navigation](../tlalink-source-navigation/SKILL.md) to discover
Roslyn IDs, [correspondence inspection](../tlalink-inspect-correspondence/SKILL.md)
to review model/source pairs, and [link maintenance](../tlalink-maintain-links/SKILL.md)
only for deliberate annotation changes.

## Start with the failure, not a language

1. State one observable bad outcome: corrupted state, lost failure, cleanup
   completing early, deadlock, unbounded wait or protocol-order violation.
2. Declare the source boundary and environment contract. Do not inspect below a
   boundary and then silently depend on stronger implementation behavior.
3. Split safety, deadlock and progress into separate obligations. State scheduler,
   peer, callback and external-I/O fairness assumptions explicitly.
4. Choose the smallest useful checker:

| Obligation | Typical first stage |
|---|---|
| Inductive state/resource invariant | `veil-inductive`, Dafny or supported invariant induction |
| Concrete lifecycle/interleaving defect | `veil-model-check`, TLC or a suitable P checker |
| Finite deadlock freedom | `veil-model-check`, TLC or exhaustive P |
| Conditional eventual progress | `veil-temporal-proof` or an explicitly fair temporal checker |
| One observed C# execution has a model witness | `veil-trace` or TLC `trace` |

Do not substitute a larger finite run for induction or a finite-prefix trace for
liveness/general refinement.

## Author positive evidence and a defect-relevant control

For each material claim:

1. Write the smallest model that preserves the dangerous phases. Keep admission,
   publication, callback invocation, settlement, owner unregistration, joining
   and completion separate when the source separates them.
2. Add model-owned schema-4 source selectors using actual Roslyn IDs.
3. Add a named negative control that changes the risky ordering or ownership
   rule. Require the intended diagnostic and count in the acceptance policy.
4. For a finite model check, declare exactly one termination clause.
   Use `termination false` when every stuck state should count as deadlock.
5. For an inductive check, add only valid support invariants. If the summary says
   a selected action/property preservation obligation was not generated, the
   property is not inductive as authored; correct the transition or strengthen a
   justified invariant rather than reading native logs first.
6. Keep human correspondence reviews pending. Agent inspection and passing
   checkers do not approve them.

## Make one repeatable project

Declare:

- `tlalink.project.json` with explicit compiler context, scenarios, stages,
  dependencies, check obligations and review obligations;
- a separate acceptance policy pinning expected claims, diagnostics and config
  hashes;
- document-relative model, scope, source and helper paths;
- a new ignored artifacts directory for each run.

Run the supported sequence:

```powershell
.\TlaLink.ps1 doctor --project <project> --scenario <scenario>
.\TlaLink.ps1 plan --project <project> --scenario <scenario>
.\TlaLink.ps1 run --project <project> --scenario <scenario> --output <new-run>
.\TlaLink.ps1 accept --project <project> --run <new-run>
```

The checkout launcher defaults to bounded summary output. Start with that
output: it includes stage outcomes, diagnostics, evidence paths, archive
currentness and the next review/execution action. Use `--format json` or inspect
the named evidence file only when the summary omits a fact needed for the next
decision. Do not begin by grepping native logs.

`run` succeeds when every stage completes, including an expected rejection
control. Only `accept` evaluates the independent policy and reviews.

## Add a causal C# trace when it changes the claim

Use a trace to check one real execution against one finite model trajectory,
not as a replacement for proof or exploration.

1. Prefer a small deterministic host that calls the real implementation and
   owns its scheduling gates.
2. Build product binaries through the consumer repository's supported build.
   A generated standalone capture may reference those official outputs, but
   must not run an unsupported direct build inside a managed product tree.
3. Put generated capture/build output in a new permitted output directory.
4. Capture explicit task/queue/handoff causes that instrumentation cannot infer.
5. Require a completed trace, execution receipt, model witness and archived
   reader result. A rejected or incomplete trace is not conformance.

When a legitimate test seam uses `InternalsVisibleTo`, declare the generated
capture identity in the compiler profile:

```json
{
  "assembly_name": "Synthetic.FriendCapture",
  "public_key": "<hexadecimal strong-name public key>"
}
```

`public_key` is optional, requires `assembly_name`, and contains only the public
key. TlaLink applies the same identity to Roslyn analysis and the generated
delay-signed capture, records it in the manifest, verifies the built binary and
rechecks it from archived evidence. Never request, copy or embed a private key.

## Interpret failures without workarounds

- Exit `0`: the selected operation passed or produced the requested witness.
- Exit `1`: completed rejection or unsatisfied acceptance.
- Exit `2`: incomplete input, tool, execution or evidence.

Read the summary diagnostic first. Missing termination, non-inductive
action/property pairs, compiler errors and build failures should identify the
next input change and retain the full evidence path. If the supported summary
still requires manual reconstruction from unrelated logs, treat that as a
generic TlaLink usability gap and add a focused public regression before adding
a consumer workaround.

Never weaken a property, change an expected result, add a hidden action or
invent a causal edge merely to clear a diagnostic. Preserve failed attempts as
separate outputs; do not overwrite a run.

## Report the evidence boundary

Report separately:

- the concrete risk and selected source/environment boundary;
- native proof/search/trace outcome and bounds;
- negative-control outcome;
- deterministic C# replay/control outcome, if any;
- archive consistency and current applicability;
- acceptance and pending human reviews;
- fairness, callback and external-progress assumptions;
- unmodeled or uncaptured behavior.

Do not summarize these dimensions as a generic “verified” badge.
