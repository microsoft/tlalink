---
name: tlalink-run-proof-campaign
description: 'Design and run a repeatable TlaLink campaign for a concrete C# safety, deadlock or progress risk, including controls, causal traces, reassessment and evidence reporting.'
---

# Run a proof campaign

Use this for end-to-end proof work. For individual operations use:

- [source navigation](../tlalink-source-navigation/SKILL.md)
- [correspondence inspection](../tlalink-inspect-correspondence/SKILL.md)
- [link maintenance](../tlalink-maintain-links/SKILL.md)

The authoritative contracts remain [project workflow](../../../REFERENCE.md#project-workflow),
[checker selection](../../../REFERENCE.md#choosing-tools-and-checkers) and
[agent safeguards](../../../AGENTS.md).

## 1. Define one risk

State:

- one observable failure: corruption, lost failure, early cleanup, deadlock,
  unbounded wait or protocol-order violation;
- the selected C# scope and environment/interface boundary;
- separate safety, deadlock and progress obligations;
- required scheduler, peer, callback and external-I/O fairness.

Do not inspect below a declared boundary and then assume stronger behavior.

## 2. Select the smallest checker

| Need | Typical stage |
|---|---|
| Inductive invariant | `veil-inductive`, Dafny or supported invariant induction |
| Lifecycle/interleaving defect | `veil-model-check`, TLC or P |
| Finite deadlock freedom | `veil-model-check`, TLC or exhaustive P |
| Conditional eventual progress | `veil-temporal-proof` or another explicitly fair temporal checker |
| One C# execution has a model witness | `veil-trace` or TLC `trace` |

Finite exploration is not induction. A finite trace is not liveness or general
refinement.

## 3. Author evidence and a control

For each important claim:

1. Preserve distinct source phases such as admission, publication, callback,
   settlement, owner removal, join and completion.
2. Add schema-4 model-owned selectors using IDs returned by `symbols`.
3. Add a named broken-model control and require its exact diagnostic.
4. Give finite model checks exactly one termination clause. Use
   `termination false` when every stuck state is a deadlock.
5. Add only justified support invariants. A missing action/property preservation
   obligation means the property is not inductive as authored.
6. Declare source/model correspondence as an agent-origin review by default.
   The reviewing agent must revisit the C# independently, record concrete
   evidence and state assumptions, omissions and confidence in its rationale.

Never weaken a property, hide an action or invent causality to make a stage pass.

### Escalate review ownership deliberately

This is an agent-centric workflow. Agents own detailed correspondence review,
including source phases, competing accesses, awaits, callbacks, exceptions,
cleanup, controls, traces and reduction boundaries. Record an accepted
agent-origin review only when its evidence supports the scoped claim.

Use a human-origin obligation only when a person must decide something that
cannot be established from the available source, contracts and evidence:

- the intended product claim or acceptable residual risk;
- a new or disputed trust-boundary, environment or fairness assumption;
- materially conflicting agent reviews;
- ambiguous source behavior or an intentional omission relevant to the claim;
- acceptance of a reduction without the theorem required for its stated claim.

Before escalating, exhaust agent-accessible evidence: inspect the implementation
and its callers, follow competing state access and cleanup, read declared
interface contracts, inspect relevant history when intent is unclear, and run
the smallest useful control, test or trace. Uncertainty, time pressure, a large
diff or lack of a general refinement proof is not a human decision. If evidence
can answer the question, answer it and record the finding.

Do not create a blanket human gate for ordinary source/model correspondence,
ask a person to reperform the transition-by-transition review, or leave a
human obligation pending merely because formal evidence does not prove general
C# refinement. Escalate the specific unresolved decision and keep mechanically
or agent-verifiable correspondence under agent ownership.

### Create a claim card only for a human decision

Do not create cards for agent-resolved claims, accepted reviews, evidence
inventory, residual-risk disclosure or “no action” status. Put those facts in
the ordinary campaign report. If no question requires human authority, report
`Human actions: none` once and produce no claim cards.

Create a card only after the agent has exhausted implementation, caller,
contract, history, test, control and trace evidence and one concrete decision
still requires product authority or risk acceptance. The agent prefills every
fact and recommendation; the person should need only choose an option and may
add a short rationale.

```markdown
## Decision: <one concrete question>

**Why a human must decide:** <authority or product choice evidence cannot supply>
**Affected production claim:** <observable behavior and scope>
**Agent finding:** <conclusion from implementation and evidence inspection>
**Evidence:** <links to stable current receipts>
**Assumptions and residual risk:** <only facts relevant to this decision>

**Options**
- [ ] <option one> - <consequence>
- [ ] <option two> - <consequence>
- [ ] defer - <consequence of deferral>

**Agent recommendation:** <option and concise reason>
**Human rationale:** <optional>
```

Group lower-level obligations into one card when they require the same human
decision. Split cards only when decisions can be made independently or require
different authorities. Never mirror stages, models, theorem receipts or review
obligations as separate cards.

Treat cards as presentation, not fingerprinted review evidence. Record reviews
against stable implementation-inspection, native-result, control, trace or
acceptance receipts. Otherwise a wording-only card edit unnecessarily makes
reviews stale.

### Reduce state only through a justified abstraction

1. Measure the detailed baseline: reachable states, edges, artifact size and bounds.
2. Define `alpha : DetailedState → ReducedState` and an action mapping.
3. Prove initial-state correspondence, forward simulation and safety-property
   preservation. Prove backward simulation only when claiming equivalence.
4. Keep fairness/liveness mapping separate unless explicitly proved.
5. Rerun a named broken control and representative causal trace on the reduced model.

Removing a functionally redundant field may reduce storage without reducing
reachable states. Aggregating symmetric identities into counts can reduce states.
An inductive theorem can replace enumeration for its property, but does not
automatically prove the reduced model equivalent to the detailed model. Record
state counts and theorem/review boundaries separately.

## 4. Use one project workflow

Declare explicit compiler context, scenarios, stage dependencies, requirements,
config hashes, check obligations and review obligations. Give routine
correspondence obligations `origin: "agent"`; give only the explicit escalation
decisions above `origin: "human"`. Keep generated runs in new ignored output
directories.

```powershell
.\TlaLink.ps1 project check --project <project> --scenario <scenario>
.\TlaLink.ps1 project run --project <project> --scenario <scenario> --output <new-run>
.\TlaLink.ps1 project accept --project <project> --run <new-run>
```

`run` performs the same preflight as `doctor`; use `doctor` separately while
authoring or diagnosing prerequisites, not as a mandatory step before every
run. The launcher defaults to bounded summary output. Read its outcome, diagnostic,
evidence path and next action first. Use `--format json` or native logs only
when the summary omits a fact needed for the next decision.

`run` treats an expected rejection control as completed. Only `accept` evaluates
requirements and reviews.

## 5. Add a causal trace when useful

- Use a deterministic host that calls the real implementation.
- Build product binaries through the consumer's supported build.
- Put generated standalone capture output outside managed product build trees.
- Record task/queue/handoff causes that instrumentation cannot infer.
- Require a complete trace, execution receipt, model witness and archived read.

For an authorized strong-named `InternalsVisibleTo` seam:

```json
{
  "assembly_name": "Synthetic.FriendCapture",
  "public_key": "<hexadecimal strong-name public key>"
}
```

TlaLink applies and verifies this public identity in Roslyn, the delay-signed
capture and archived evidence. Never request or embed a private key.

## 6. Handle and report results

- Exit `0`: pass or requested witness.
- Exit `1`: completed rejection or unsatisfied acceptance.
- Exit `2`: incomplete input, tool, execution or evidence.

If a concise diagnostic still requires unrelated log reconstruction, improve
TlaLink with a focused public regression instead of adding a consumer workaround.

Report the risk/boundary, native outcome and bounds, control result, C# replay
result, archive currentness, acceptance/reviews, assumptions, agent confidence,
human escalations and remaining uncaptured behavior. Do not collapse them into
a generic “verified” claim. Create the decision card above only for a genuine
human escalation; otherwise report `Human actions: none`.
