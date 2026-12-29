# Working on TlaLink

Read [README.md](README.md) for the human-facing, agent-first introduction,
[REFERENCE.md](REFERENCE.md) for commands/setup/schema, and [DESIGN.md](DESIGN.md)
for architecture and evidence boundaries before changing behavior. This is a
C#/.NET 10 tool for TLA+, Veil, Dafny and P source/model evidence, not a bundled agent
or hosted AI service. Design and document it around the C#/.NET toolchain:
Roslyn source resolution, explicit C# compiler context, and build/execution
evidence. Rust additionally supports a separately built rust-analyzer semantic
bridge, explicit Cargo harness execution and manual finite-trace capture, not
source/model-link or automatic-instrumentation parity. Keep its implementation
in `Rust`; share evidence and trace
contracts, not Roslyn syntax or language semantics. Do not present the tool as
language-agnostic or imply source-check parity between C# and Rust.

Rust trace stages use model-owned `@link` binding/capture metadata and the existing
trace envelope and execution receipt. Structured Rust supports explicitly typed
scalar arguments, lock-consistent observations, invoke/commit/complete/fault/cleanup
points and explicit causal handoffs, with pinned local workspace/path dependencies.
TLC and Veil consume the same bindings/captures; Lean kernel model proofs remain
separate claims. Source selectors use exact native declaration IDs; link updates
preserve other annotations and use the ordinary exclusive-edit helper. Unsupported
statement selectors, registry dependencies, generated code and procedural macros
remain incomplete. Cargo runs
offline in a fresh copied workspace with isolated configuration; it never installs
tools. Record actual compiler inputs, selected Rust tools and their compiler/runtime
library closure. System linker/platform libraries remain a declared trust boundary.
Manual emissions require correspondence review; trace inclusion does not establish
Rust refinement, memory safety or progress. Future digest/frontier/ghost/replay work
must consume shared binding/event evidence rather than introduce a Rust catalogue.

Rust source inspection uses the pinned `ra_ap_load-cargo`/HIR/IDE bridge and an
explicit Cargo context. Preserve descriptor kinds in native moniker identities;
never replace them with line numbers or infer source/model pairs from names.
Report native inactive-cfg spans separately from missing or ambiguous definitions.
Build scripts/procedural macros, implicit effects and full compiler/CFG parity
remain unsupported boundaries, not empty successful checks. Build/provision the
bridge explicitly; inspection never restores dependencies. `native-toolchain.json`
owns one tested Rust pin and the 1.98 minimum for the helper, examples and CI.
The separately built helper is not currently bundled into the .NET tool package.
Require unambiguous non-local identities and explicit call targets for this
supported profile. Local/field shorthand is not an ambiguity when exactly one
non-local definition resolves. Never pick one of several non-local candidates,
erase concurrency, or silently rewrite code to make a model pass.

Keep shared workflow/C# infrastructure in `Common`, P in `PLang`, SANY and
TLA bindings in `Tla`, TLC execution/trace matching in `Tlc`, PlusCal-specific
frontend helpers in `PlusCal`, symbolic safety in `Apalache`, and Dafny in
`Dafny`. Preserve the public
namespace and flat deployed bridge-asset names when moving implementation.

## Pre-alpha development

TlaLink is pre-alpha. Prefer a coherent current design over backward
compatibility for CLI commands, APIs, schemas and evidence formats. Update
producers, consumers, examples, tests and documentation together; remove
superseded paths rather than adding compatibility layers or migration machinery
solely to preserve earlier prototypes. Collect fresh evidence with the current
tool instead of treating old runs or tool pins as a compatibility requirement.
Breaking changes do not authorize weakening claims, requirements or checks,
rewriting historical outcomes, or carrying forward review approval.

Tests must use the current public commands, schemas, toolchain layout and
fixtures directly. When a contract changes, update its tests and test helpers
in the same change; do not add test-only normalization, legacy aliases,
fallback paths or compatibility shims to keep superseded test inputs working.
Add explicit rejection coverage for removed contracts only when that behavior
is itself part of the current public boundary.

When assessing the state of the art or designing modeling, abstraction,
synchronization-primitive or agent-workflow features, consult the
[Specula research](docs/research/specula/README.md) before introducing new
machinery. Use its overlap analysis and pinned sources to identify reusable
ideas; recheck upstream for current claims rather than treating the research
snapshot as exhaustive or permanently current.

## Agent CLI skills

Workspace workflows live under `.github/skills`; load only the matching skill.
They orchestrate the existing CLI, not a second tool implementation or evidence
format. [REFERENCE.md](REFERENCE.md) remains authoritative for command contracts.

| Skill | Use when |
|---|---|
| [tlalink-source-navigation](.github/skills/tlalink-source-navigation/SKILL.md) | Finding Roslyn IDs, inspecting C# members or following references/callers/callees with explicit compiler context |
| [tlalink-inspect-correspondence](.github/skills/tlalink-inspect-correspondence/SKILL.md) | Reading model/C# pairs, selecting useful context/captures/calls, or filtering/paging inspection output without edits |
| [tlalink-maintain-links](.github/skills/tlalink-maintain-links/SKILL.md) | Creating, updating, checking, removing or explicitly migrating model-owned connections |
| [tlalink-run-proof-campaign](.github/skills/tlalink-run-proof-campaign/SKILL.md) | Designing and running a repeatable safety/deadlock/progress campaign with controls, causal traces, evidence reassessment and explicit review boundaries |

Skill examples are independently synthetic public material. Private package
recipes and generated reports stay in their ignored package; do not copy them
into shared skills. Missing compiler/native prerequisites remain incomplete.
Skills do not install tools, approve correspondence or discharge human gates.

## Branch and PR workflow

- Before marking a PR ready or reporting it as publication-ready, fetch and
  integrate the latest target branch (normally `main`) into the PR branch,
  resolve any conflicts, validate the integrated result, push it and confirm
  that GitHub reports the PR mergeable.
- While a PR is open, keep related work on its one existing feature branch and
  push subsequent changes there to update that PR. Do not create or switch to
  parallel branches, stacked branches or additional PRs without explicit user
  instructions.
- After that PR merges, pull the latest main before starting the next feature
  branch. Follow explicit user instructions to work on main or another branch
  instead; do not move unfinished work between branches on your own.

## Helping a user obtain evidence

- Publication is limited to independently authored public material. Never put
  non-public names, paths, identifiers, content, provenance or references in
  source code, examples, committed documents, commit messages, branch names or
  PR text, including statements revealing their existence. Keep public tool
  enhancements generic and public regression fixtures independently synthetic.
- Start with the user's concrete behavior/risk and relevant source scope.
  Recommend the smallest suitable claim and checker; make the abstraction,
  bounds, assumptions and missing context visible for human review.
- Handle CLI commands, explicit manifests, prerequisite checks and evidence
  collection. Provision only documented pinned tools as a separate setup step,
  never during analysis; report unavailable prerequisites rather than substitute
  another engine or weaken the claim.
- Prefer project `doctor`/`plan`/`run`/`accept`/`explain` for repeatable work.
  Select the scenario explicitly for preflight as well as execution when only
  that scenario is needed. Start from synthetic examples, but do not treat
  their acceptance policies as requirements for a consumer system.
- Reassess existing runs with `accept` before rerunning. Review-only changes
  require revisiting the affected decisions, not replaying unchanged execution.
  Keep execution applicability, changed review inputs and review status separate;
  never carry approval forward merely because native inputs remain current.
- Applicability comparison is scoped to the run's selected normalized scenario
  and its requirements, retaining shared execution settings. Unrelated scenario
  edits use `scenario-equivalent`, not automatic approval or a reason to replay
  unchanged execution. Preserve all archived authoring checks and let actual
  execution inputs override authoring/review exemptions.
- Read `accept`/`explain` `next_steps` before rerunning. They are read-only CLI
  argument vectors with a working directory, not shell commands or a new
  execution plan. Empty vectors require investigation/review. Current
  review-only drift needs review then acceptance, not execution. Only eligible
  incomplete TLC searches with a declared `result_store` suggest `check-stage`;
  other execution advice selects the whole scenario and a new output.
  Damaged archives and changed independent expectations block automatic
  execution advice; never treat rerunning as a repair of historical evidence.
- Use project `report` with explicit `--run` selections for campaign comparison.
  Its stage matrix separates expected/observed controls, requirement status,
  elapsed time, available native metrics, incomplete reasons, reviews and
  archive/applicability/acceptance. Missing metrics are not zero, reused TLC
  time is not a fresh search, and backend outcomes are not equivalent claims.
- Extended-P provisioning is explicitly invoked through
  [the setup commands](scripts/README.md), with a new output, exact native
  source/tool pins and retained build closure. Start with `-Plan`; use
  `-CheckPrerequisites` without installing during analysis. The manual native
  CI lane and [translation controls](tests/TlaLink.Tests/Fixtures/PTranslation/README.md)
  preserve separate property rejection, compilation failure and incomplete
  parser/solver outcomes. Optional test selections that print `SKIP` are
  uncovered, not successful controls. No setup/CI operation grants human review.
- For proof investigation, use `proof_diagnostics` in native PVerifier/Dafny
  summaries and their archived logs to localize failures/unknowns. Dafny
  `proof_timings` measures native named verification efforts, not source-mapped
  diagnostic time; Apalache `phase_timings` measures emitted timestamp
  intervals, including reporting. Preserve omission counts and absent native
  values. Mixed unknowns, frontend/parser errors and timeouts remain incomplete,
  never successful rejection controls. Readers reconstruct these fields;
  diagnostics do not replace source/model review or grant acceptance.
- Keep the established caller path spelling during an evidence campaign.
  Host-equivalent paths can still produce different native cache keys or be
  embedded differently in generated compiler inputs and binaries. Diagnose that
  byte drift rather than rewriting receipts or weakening currentness checks.
- Report the requested claim, scope, native outcomes, evidence locations,
  archive consistency, current applicability and acceptance separately.
  Identify coverage gaps, uncaptured causal edges and outstanding reviews.
  Agent reasoning, resolved links and backend passes do not compose a proof
  of C# correctness; do not summarize them as a generic "verified" badge.
- Keep the README concise and human-facing. Put command/format details in the
  reference, architecture and claim boundaries in the design, and actionable
  agent safeguards here. Update the relevant documents together when behavior
  changes. TlaLink's local execution does not establish the agent's own data
  handling policy.

## Model authoring and self-checks

- Maintained public examples keep C# free of `@link` comments. Their formal
  TLA+/PlusCal, Dafny or P comments own typed `bind.source` selectors using
  Roslyn declaration IDs and the shared syntax-selector contract, together
  with any capture metadata. Do not introduce a separate binding catalogue,
  infer declaration-name pairs or replace semantic selectors with line numbers.
  Use the documented `symbols` and `links` CLI commands to discover, inspect,
  validate and maintain these connections. Migration starts with examples;
  do not rewrite historical evidence or private consumer packages implicitly.
- Use `links inspect` for inline model/C# review. Start with one binding or
  endpoint and compact output; request block/member context for earlier guards
  or cleanup and `--calls true` for explicit call identities. Omitted entries
  and call details are not coverage claims. Keep positional-selector risks,
  lexical-versus-runtime context, implicit effects and required human review
  visible. Save generated inspection reports separately from authored models;
  never treat them as another binding catalogue or approval receipt.
- Reusable synchronization contracts are primitive manifests checked against
  the shipped kind modules (`src/tlalink/Tla/Primitives`), declared under a
  correspondence scope's `synchronization.primitives`. TLC/trace consumers
  declare `primitives` uses explicitly and instance the kind module. Declare
  every public/internal member; map multi-step operations to every visible kind
  action instead of collapsing interleavings. Verify each primitive once in its
  own scenario with negative controls, then justify it through source-pinned
  inspection, including competing accesses, failures and inline effects. Check
  caller preconditions explicitly, not merely as disabling guards. Guarantees
  remain outstanding obligations unless their static check discharges them.
  Record agent inspection with `origin=agent`; it cannot discharge a human
  obligation. Declare synchronization regions as explicit file lists with
  environments, locks and typed `spawns`/`waits` dispositions; give every
  disposition a real reason, keep negative controls as named mutant files, and
  never add dispositions or `lock_safe` merely to clear a diagnostic. Region
  checks are syntactic Roslyn checks, not a deadlock or progress proof, and
  environment obligations stay visible assumptions. With TLA+ targets, declare
  each primitive field with an `instance` entry on its kind INSTANCE definition
  and bind every operation site to an action that uses the operation's kind
  operators (compose multi-step operations rather than splitting the check);
  never add exclusions, `inline_callbacks` omissions or unused operator
  references merely to clear `SR107`..`SR111`. Contract checks show which kind
  operators an action references, not that it applies them correctly. A
  liveness stage declares the fairness it actually assumes; never reference a
  kind `Fairness` formula, write an author assumption or drop a temporal
  property merely to clear `SR112`..`SR115`. Keep `state_mapping` expressions
  to the restricted, Roslyn-checked forms over the primitive's own fields,
  declare its `state_lock` when operations hold one, and treat trace snapshots
  as one consistent view after the site, not the exact post-state under
  concurrency. See
  [synchronization primitives](REFERENCE.md#synchronization-primitives).
- Use annotation version 4 with standard JSON inside native `@link` comments:
  typed `bind`, `capture`, `exclude` and (TLA+ only) `instance` arrays. Do not introduce XML, another
  tokenizer, raw JSON binding stores or version-2 acceptance branches. Formal
  aliases and exact logging API omissions use one schema-4
  `correspondence-scope`. Each formal endpoint owns its unique `scope::name`
  ID and, in maintained examples, a typed Roslyn `source` selector; the compiler
  resolves the C# attachment without changing that file. Never
  restore source-side `target` names or infer pairs from declaration spelling.
  Native manifests select IDs and retain backend-specific execution/claim semantics.
  Exclusions never remove runtime code, input pins or relevant argument/callee
  effects. See the [vocabulary](docs/proposals/source-correspondence.md).
- Prepare immutable annotation copies with one schema-4 `source-preparation`
  manifest and the `prepare-sources` command. Use Roslyn declaration IDs and
  syntax selectors and typed annotation payloads for C#, and explicit reasons
  for control mutations. Do not introduce text-replacement generators, regex
  model parsers or parallel copy-ledger formats. Check existing output with
  `check-prepared-sources`; changed inputs require a new output directory.
  Share pinned compiler-only sources through context-only `context_imports`
  using that same format, not duplicated hash catalogs.
- Reuse a recorded regression compiler context through
  `inspect-source --regression-result`; do not maintain scripts that reconstruct
  its references/defines or work around native argument limits. Keep selected
  sources explicit. Source inventories record their exact source list.
  Their method/constructor `flow` records contain Roslyn blocks, branch
  conditions, resolved calls/ref arguments and dominance. Treat these as
  structural correspondence evidence, not proof of call effects, implicit
  exception paths, atomicity or concurrency semantics.
- Declare executable C# premises in `integrated-bindings.source_obligations`,
  not a second proof-packet format or generated prose. Use binding IDs and
  Roslyn documentation IDs, never CFG block numbers. The initial checks cover
  guarded single effects, stable instance gate storage, an Int32 exchange gate
  and scoped monotonic Int32 writes. Unsupported control flow or alias escapes
  are incomplete, not successful approximations. These checks do not approve
  the source/model relation, infer CLR semantics or discharge human review.
- Reference publication uses `reference-cas-gate` and `reference-cell` premises:
  CompareExchange against null and scoped recognized reads/writes. A successful
  null-valued attempt need not publish anything; never infer one successful
  caller without a nonnull argument premise. Stable storage may explicitly
  allow source property getters; that does not prove getter purity. Generic
  source selectors use declaration IDs while flow facts retain constructed
  call targets. `guarded-try-effect` only extends the guard check to the first
  direct call in one top-level try body; it does not model handler semantics.
- Keep reference-helper authorization in the same source-obligation format:
  `reference-cas-effect` checks a null-comparand CAS winner before dispatch,
  while `callback-effect` checks the single private callback wiring through
  selected helper storage. Require cell-write and stable-storage premises
  separately; these checks do not automatically compose a theorem about
  callback effects, task settlement or progress. Readonly reference storage
  uses a direct fresh constructor initializer, not an inferred factory or
  a parallel helper-contract format.
- `balanced-async-gate` checks one normal acquisition immediately enclosing a
  top-level try/finally with one matching release attempt, optionally after a
  Monitor-lock prefix. It trusts structured C# finally/lock semantics, not raw
  CFG dominance as an exception proof. Keep gate semantics, successful release,
  eventual completion, transitive detached work and drain-before-destroy
  obligations separate. Unsupported aliases, delegates, loops and task
  transfers are incomplete, not approximated successes.
- Selected synchronous reference-type `using` lifetimes may use `point=cleanup`
  after a successful implicit `IDisposable.Dispose`, and `point=fault` for a
  throwing disposer. Instrumentation lowers that narrow compiler pattern once,
  retaining acquisition, null checks, reverse disposal order and exception
  propagation; it does not merely observe leaving a scope. Await-using,
  value-type/pattern disposal, multiple declarators and cleanup under source
  locks remain unsupported. Statement fault observations rethrow the original
  exception and do not imply successful cleanup. Keep these events distinct
  from resource-return attempts and whole-method completion.
- Keep report dispositions authored in the existing `evidence-report` manifest.
  Use `source_inventories` for mechanical member-region expansion and project
  `report --source-report` for presentation composition. Require explicit file
  defaults and unambiguous symbol-prefix overrides; never infer code coverage
  from checker outcomes or filename conventions.
- Own model development and technical self-review; do not delegate reading
  TLA+, Dafny or P to the user as the normal workflow. Follow the
  [authoring procedure](REFERENCE.md#model-authoring-and-self-checks), then
  explain the claim, assumptions, simplifications and gaps in plain English.
- Revisit the C# independently of the drafted model. Map relevant operations,
  competing accesses, awaits, cancellation, exceptions and cleanup to modeled
  behavior; list omissions. Resolved bindings alone do not establish this map.
  At an explicit interface boundary, use declared contract guarantees only,
  not behavior from excluded concrete or native implementations. Surface
  missing guarantees for a contract decision rather than inventing them.
- Justify atomic steps and state reductions. Do not hide relevant interleavings
  through serialization, invented snapshots or stronger environment assumptions.
  Obtain an explicit decision when an assumption changes the requested claim.
- Check reachability/non-vacuity and use defect-relevant positive and negative
  controls. A parser error, missing dependency or timeout is not a successful
  rejection control. Report untested controls and correspondence gaps.
- Investigate counterexamples before changing code, models or properties;
  rerun affected controls after changes. Do not tune independent requirements
  or approved configuration pins to fit observed outcomes.
- Make routine source/model correspondence an agent-origin review. Agents own
  the detailed phase, interleaving, failure, cleanup, control, trace and
  reduction-boundary inspection and may record a reasoned agent decision with
  concrete evidence. Use a human-origin obligation only for an explicit
  product-intent, trust-boundary, fairness, residual-risk or disputed-review
  decision that source, contracts and evidence cannot resolve. First inspect
  the implementation, callers, contracts, relevant history, controls and tests;
  do not escalate a question the agent can answer. Group review reporting by
  actionable production claim rather than mirroring every internal obligation.
  Create a human-facing decision card only for a concrete unresolved choice;
  do not create no-action cards, a blanket human gate or a request for a person
  to repeat transition-by-transition review.
- Keep agent self-review distinct from required human review. Never assert
  a user's approval or record yourself as the human reviewer. Instructions
  and self-checks are not an automatic guarantee of model adequacy or C#
  correctness; leave unsupported claims and required reviews outstanding.
- Pass measured call data through typed step `arguments`, not actor, operation
  or entity identities. Arguments are scalar values from locals, parameters or literals at
  the selected point, not guarded shared-state observations or causal edges.
  Keep serial-owner assumptions explicit for unguarded synchronous components.

## Build and validation

- Explicit `toolchain restore` setup uses `analysis-toolchain.json` for prebuilt
  archive identities, reusing `java-toolchain.json` for Java and
  `native-toolchain.json` for the P version. Do not duplicate those authorities.
  Verify cached archive bytes and derive complete installed-file expectations
  from them on every restore; timestamps and mutable installation receipts are
  not integrity checks. Materialize only archive-internal file links as regular
  files. Stage replacements and retain displaced installations; replacement
  requires an explicit offline-writers assertion. Analysis never calls restore;
  the checkout launcher `TlaLink.ps1` restores missing pinned entrypoints (and
  the exact SDK) before starting the CLI unless `TLALINK_AUTO_PROVISION` is
  `false`/`0`. Keep that provisioning in the launcher, not in analysis commands.

Prefer maintained sample source and contract files under
`tests/TlaLink.Tests/Fixtures` over embedded code strings in new tests. Share
canonical inputs between core and native suites where appropriate; keep
deliberate source mutants as named files rather than replacement strings.
Compile only explicitly selected fixture files, copy them to fresh test work
directories before use, and never mutate maintained samples. Fixture C# must
be content, not part of compiling the test runner.

- Source language selection uses `compiler.language_version` in JSON and
  `--language-version` for standalone source commands, with canonical values
  `8` or `14` and default `14`. Reuse that selection in source parsing,
  preparation, recorded compiler-context inventories and archived readers.
  Do not equate language compatibility with runtime/API compatibility.
  Tool-generated instrumentation hosts remain .NET 10/C# 14 and record their
  actual compilation context separately; regression builds must match their
  declared source language.

```powershell
dotnet build .\TlaLink.sln
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --core
.\TlaLink.ps1 project check --project .\examples\Workflow\tlalink.project.json --scenario lanes
.\TlaLink.ps1 review --annotation-version 4 --source .\examples\Demo.cs --scope .\examples\demo-scope.json --target demo --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar --step demo::Admit
```

The core suite needs no external backends. The example preflight/review
commands require their selected pinned tools. Run the focused native tests
for a changed backend and the full suite when appropriate after provisioning
its prerequisites; see [testing](REFERENCE.md#tests-and-evidence).
Before publication, map changed code to every affected CI job and test
selection. The no-selector console suite does not include separately
provisioned opt-in lanes such as `--veil`; run each affected focused selection
in addition to core/default validation, and report any lane whose exact pinned
prerequisites are unavailable. Do not call validation complete merely because
the default console suite passed. Keep validation proportional: documentation-
or guidance-only changes need only applicable documentation/schema/link checks,
not unrelated runtime or backend suites.

- The root solution, public tests and examples must not depend on `local`.
  Private consumer work packages, copied sources, proofs and evidence belong
  under that Git-ignored directory. Follow each package's own instructions.
  Never commit or publish anything from `local`, and never force-add it.
  Never use its files or content as sample code, examples or documentation,
  including copied, adapted, renamed or sanitized versions. Public samples and
  documentation examples must be independently authored synthetic material,
  not derived from private consumer work. Use the allowlisted source export script.
- WSL-native Lean and Veil use `~/.local/share/tlalink/tools/veil` in the
  Linux filesystem, not a mounted checkout.
  Linux-native tools and workspaces run under the Linux home directory when
  invoked from Windows. When the whole TlaLink workflow runs on Linux, ordinary
  relative workspace paths are appropriate; avoid Windows/Linux path translation.
  Use one root Veil module per target with explicit imported inputs and
  model-owned `/- @link ... -/` comments. Select finite
  deadlock checks, temporal searches, induction and temporal proofs separately.
  Check reachability, termination, fairness, stuttering and correspondence
  independently. Inspect native counterexamples in `search.json`.
  Compiled Veil search uses an isolated Lake workspace per run and retains
  its generated C/binary build closure. Do not place private model sources in
  the shared WSL tool distribution or treat a timed-out search as exhaustion.
  Veil trace capture uses the existing C# execution receipts and one native
  finite graph; preserve causal predecessors, typed arguments, explicit
  hidden steps and complete state continuity. A captured primitive snapshot
  is a lock-consistent view after a site, not necessarily its exact post-state
  under interference.   Explicit user Lean helper inputs and Veil kind helpers are separate pinned
  modules, not
  translations of TLA+ approval: pin their sources/imports, verify each kind
  with negative controls and require the usual source-pinned human inspection
  for caller support. For a region, attach each model `instance` to a native
  state declaration and account for all source operation sites; native
  operator references alone do not justify application, order or C# refinement.
  Do not collapse multi-step waits, callback reentry or cleanup into one
  Veil action merely because it names every kind helper.
  Indexed owner fields can use Veil function state with a checked arity,
  but the owner/index relation still requires review; do not instrument
  indexed primitive snapshots without a causal index identity.
  Other tool distributions belong in the ignored root `.tools` cache. Public tests
  accept `TLALINK_TLA_JAR`, `TLALINK_DAFNY`, `TLALINK_P_COMPILER` and
  `TLALINK_APALACHE_JAR` overrides;
  `--core` runs without external backend tools. Analysis commands must not
  install or upgrade tools; provisioning happens in explicit setup or the
  checkout launcher.
- Common build tools use one authoritative pin: `global.json` selects the exact
  SDK without roll-forward; `java-toolchain.json` selects the shared JDK;
  `native-toolchain.json` selects remaining native prerequisites and documents
  narrowly justified exceptions. CI, native setup and project initialization
  consume these pins, not floating or independently duplicated versions.
  `scripts\DotNet-Toolchain.ps1` discovers an already installed exact SDK and,
  only when the launcher requests it, provisions that exact SDK into `.tools`;
  `TlaLink.ps1` selects it for children without changing the shared
  product-tree SDK. After an SDK switch, regenerate incompatible
  restore assets rather than substituting another SDK. Test bootstrap behavior
  with `tests\Toolchain.Tests.ps1`. Changing a pin requires fresh applicable
  evidence, not rewritten receipts, requirements or carried-forward review.
- Java selection uses the single `java-toolchain.json` version pin: Temurin JDK 25
  with explicit Windows/Linux x64 distributions, provisioned with
  `scripts\Initialize-Java.ps1` under PowerShell 7.
  SANY/PlusCal, TLC, Apalache and their tests use `JavaToolchain`, never PATH or
  `JAVA_HOME`. `TLALINK_JAVA_HOME` may relocate only the same pinned JDK.
  Maintained native P profiles share that JDK where compatible. Keep any
  backend-specific Java exception explicit in `native-toolchain.json`, with
  measured incompatibility and a reason; native manifests still select and
  pin their actual Java dependency independently.
  Setup verifies the distribution archive; selection checks the pinned release
  and launcher bytes. This is not authentication or full installed-file attestation.
- Supply narrow sources/references/defines explicitly. Roslyn is not a product
  MSBuild workspace; unresolved context blocks instrumentation.
- Follow calls, competing accesses, awaits, cancellation, cleanup and external
  effects beyond the supplied scope. Symbol resolution does not prove atomicity.
- Use `inspect-source` with explicit sources/references/defines for a current
  Roslyn inventory before assigning source dispositions. Its calls and lock/
  await/access facts are not validated code, runtime dispatch or model coverage;
  review implicit disposal, async machinery and external effects separately.
- Use only `@link`, with `"annotation_version": 4` declared once in the root
  project. Components inherit it and must not override it. Standalone annotation
  commands require `--annotation-version 4`; never guess a version, restore
  per-comment version headers or add compatibility parsing for `@tla`.
  Review-only bindings need not have executable metadata.
- Instrument separate copied sources, never product code or frozen profiles.
  Keep selected observation points and missing coverage explicit.
- Use `execute` to bind generated sources to compiler inputs and a loaded binary,
  then `validate-trace` for a whole execution. Inspect explicit hidden-step
  assumptions and uncaptured Task/queue/handoff edges.
- Preserve archive consistency, current applicability and acceptance as distinct
  results. Never replace a baseline simply to clear drift.
- Evidence retention uses one schema-4 `evidence-retention` manifest with
  explicit path/reason pins and review-project roots. GC defaults to read-only;
  unknown reference scope blocks candidates and apply. Explicit Windows apply
  requires a saved full plan, offline writers, an exclusive assertion and a new
  receipt; never bypass its snapshot, byte or directory-handle guards.
  Native/legacy consumers use byte-complete protected catalogs from explicit
  trusted adapters, not ignore lists or public legacy acceptance. Preserve
  original applicability hashes and declaring bases; linked input targets must
  supply real retention edges and be revalidated by opened-handle identity.
  Retention and file-change/recheck impact
  are distinct from acceptance; do not infer stage-level impact or deletion
  safety from this graph. See the design for boundary rationale.
- Prefer project `doctor`/`plan`/`run`/`accept`/`explain` for complete workflows.
  Keep requirements separate from execution and reviews in append-only sidecars.
  TLC/trace requirements pin approved configuration bytes, including properties
  and bounds; do not update those pins merely to clear an acceptance failure.
  Acceptance policies, source-preparation manifests, LeanCIL configs, review
  decisions and evidence-report manifests may set top-level
  `"normalized_line_hashing": true`; their text-file hashes then treat CR LF
  and lone CR as LF, so checkout line endings cannot change them. Without it
  (or with `false`) they are raw-byte SHA-256. Recorded reviews and project
  reports use `true`. Compute pins with `project hash --file <path>`
  (normalized by default; `--normalized-line-hashing false` for raw) matching
  the document.
  Tool, assembly and run/archive evidence fingerprints remain raw-byte
  SHA-256. The example and Veil fixture acceptance policies use `true`. Files
  that are byte-sensitive for another reason (Lean modules, patches, shell
  scripts) still declare their line endings in `.gitattributes`.

## Maintenance safeguards

- Project composition uses explicit schema-4 `analysis-project` roots and
  `project-component`, `project-input-sets` and `project-execution-profiles`
  documents. Resolve each path against its declaring file, select components
  explicitly per scenario, and reject duplicate IDs/imports, cycles and mixed
  inline/profile budgets. Input sets use explicit file lists or explicit
  `prepared_sources` ledger references, never globs or directory discovery.
  Ledger-derived review scope is a file-list expansion, not proof or retention
  approval; preserve every required input when replacing manual listings.
  Keep one normalized `AnalysisProject` for execution and save a
  `project-expansion` snapshot with all authored-file pins. Independent readers
  reconstruct that snapshot from archived authoring bytes. Editor schemas are
  generated from the typed authoring contracts using JSON Schema 2020-12;
  they are not another project language or an evidence-document format.
- Maintained consumer inputs use document-relative file references. Review
  writers emit project-relative evidence/fingerprint paths through `FilePaths`;
  runtime receipts retain observed absolute identities. Regression arguments
  are opaque strings except explicit zero-based `path_arguments` indices,
  whose file inputs resolve against the declaring regression config and are
  pinned. Never guess paths from argument text or rewrite historical receipts.
- TLC resource settings use one typed `resources` object (`workers`,
  `max_heap_mib`) on TLC/trace stages and the equivalent explicit trace CLI
  options. Record requested/effective values and the native invocation; reject
  unsupported settings rather than forwarding arbitrary arguments. JVM heap
  is not a total process-memory limit. Resource experiments retain logical
  configuration pins, requirements and prior incomplete runs.
- Console regression evidence uses `csharp-regression` manifests and
  `csharp-regression-result` receipts, with a `regression-observations` document
  from the harness. Native proof-only Dafny evidence uses `dafny-analysis` and
  `dafny-result`, reusing the integrated frontend/verifier/audit implementation.
  These are stage evidence, not traces, oracle comparisons or C# refinement.
  Share observed build provenance with `execute`; do not fabricate traces or
  dummy C# bindings. Keep framework-specific testhost adapters explicit.
  Record absent optional compiler configuration probes in
  `missing_build_inputs`; their later appearance is drift. Retention represents
  those expected absences with a null `expected_sha256`, not a fabricated hash.
  Project reports reread explicit runs through ordinary acceptance and produce
  the same `evidence-report` manifest; presentation freshness is not historical
  run applicability or acceptance.

- Whole-evidence human reports use one schema-4 `evidence-report` manifest and
  Markdown with embedded Mermaid, not competing diagram formats or a generic
  "proof passed" flag. Private adapters supply recorded native claims, source
  coverage dispositions and outstanding obligations; the public renderer checks pinned
  bytes, not native proof semantics. Preserve recorded outcomes, expected
  controls, current applicability and pending correspondence separately.
  A source inventory/disposition is not validated code. Reports are presentation
  snapshots, not acceptance receipts or automatic retention roots.

- Select tools by the obligation, modeling fit and evidence required, using
  the advantages/limits in the [checker selection guide](REFERENCE.md#choosing-tools-and-checkers). Describe
  capabilities and constraints, not status or a fixed tool priority.
  Frontend resolution, TLC exploration/trace matching, Apalache typing/safety,
  Dafny verification/oracles and the individual P checker claims are not
  interchangeable. State adapter availability and native test coverage
  separately; missing dependencies never justify weakening requirements.
  Do not restrict Dafny to arithmetic, equate TLA+ with finite TLC exploration,
  or equate P with sampled schedules. Consider inductive safety for general
  data/resource histories, explicit phases for races and dependencies, and
  temporal/progress checks with stated environment premises. Keep language
  potential separate from supported profiles and measured results. A history
  theorem requires a separate argument that C# obeys its legal transitions;
  lemma termination is not asynchronous progress. P's ordinary nonblocking
  sends must not erase source backpressure, synchronous reentry or memory
  lifetimes. Pilot overlapping approaches on one unresolved obligation and
  compare proof maintenance, counterexamples, source-bridge effort and runtime
  before duplicating models or assuming a different engine scales better.
- Tests cache exact selected immutable tool paths once per session, including
  workflow children through an explicit test host. Hold read leases; on Unix
  recheck bytes before reporting success. Keep source/configuration/generated
  inputs, archives and mutation fixtures uncached. Mutate copied tools, not
  selected installations. Do not add production cache switches, environment
  bypasses or timestamp-only fingerprint reuse.
- The declared TLC `result_store` is the only analysis-evidence reuse
  mechanism. Keys cover every answer-determining byte (model closure,
  configuration, JAR, JDK, options, fingerprint function, adapter version) and
  exclude only workers, heap and deadline. Bump `TlcResultStore.AdapterVersion`
  whenever TLC invocation, outcome classification or result fields change.
  Never store incomplete outcomes, reuse by timestamps or partial keys, or
  extend reuse to trace, regression or other backends without the same
  answer-determining key and acceptance revalidation. Use `check-stage` for
  expensive searches instead of raising routine budgets or weakening configs.
  Result-store cleanup uses `evidence-retention.result_projects` and `gc` on
  `<result_store>/tlc`, never ad hoc deletion of unmatched keys. List every
  project to protect; unknown/active entries block collection. Keep matching
  families at any age and preserve the existing saved-plan/offline-writer/
  byte/snapshot/handle checks for explicit Windows application.
- Apalache is an explicitly selected TLA+ engine, not an automatic TLC
  fallback. Its strict `apalache-analysis` manifests select typechecking,
  bounded safety or complete initiation/preservation/implication induction.
  Keep these claims distinct from TLC exhaustion and causal trace matching.
  Use native Snowcat types alongside, not instead of, `@link` bindings.
  Use the supported named nullary predicates and explicit constant initialization,
  not TLC configuration translation, temporal properties or simulation.
  Reject SANY-resolved ASSUME declarations rather than depend on differing
  upstream interpretations; encode required constraints in the selected
  predicates. Pin the complete local distribution, isolate native JSON
  configuration/environment and telemetry, and never provision during analysis.
- Keep declared safety/deadlock/progress checks explicit through
  [check obligations](REFERENCE.md#declared-check-coverage). A compatible mapped
  requirement is a plan, not a proof; never infer coverage from stage names.
  Missing mappings block runs and acceptance, and safety-only Apalache checks
  cannot discharge deadlock or progress obligations.
- P uses explicit `p-analysis` manifests and native backend-specific evidence,
  not TLA annotations or a shared "proof passed" flag. PChecker exploration,
  PEx/PSym exhaustion, PVerifier induction and PObserve log monitoring retain
  distinct claims. Only authoritative frontend declarations may resolve P
  bindings. External generated JARs require explicit source/build review;
  their hashes alone do not establish source correspondence. Unknown native
  output, partial exploration, missing tools and deadlines are incomplete.
  Pin complete local tool distributions and explicitly selected dependencies;
  never install or upgrade tools while executing an analysis.
- PVerifier procedural helper calls remain unsupported: its pinned generator
  can overwrite callee field/message effects with caller-local state. Use
  inline handlers and declared pure expressions, and test non-vacuity rather
  than trusting a native pass. Select native dependency executables by exact
  platform filename, not the stem of supporting DLLs or documentation.
- External P sample builds use explicitly pinned Maven/runtime versions and
  generation-only compiler copies outside maintained sources; do not invoke
  upstream latest-version update goals. Keep compiler deltas, generated Java,
  runtime closure and build recipes in the required build/source review.
- When multiple standards or representations are possible, choose one and
  document the choice and rationale here before introducing new usage. Apply
  it consistently to maintained code, schemas, examples and tests. Do not add
  parallel conventions, compatibility branches or competing normalization
  helpers; reuse one shared implementation. Keep upstream formats distinct
  only at explicit integration boundaries.
- Filepaths accept either separator at input boundaries through `FilePaths`;
  literal backslashes in Unix filenames are outside the supported input format.
  Emit native separators in JSON paths; URIs are not filepaths. Resolve
  CLI-relative paths against the caller's directory and document-relative paths
  against the declaring document's directory. Internal identities are normalized
  absolute native paths, with dot segments removed and no trailing separator
  except at a filesystem root. Reject foreign drive/UNC roots instead of
  reinterpreting them as local relative paths. Preserve spelling for display and
  compare paths ordinal case-insensitively on Windows, ordinal on Linux; never
  lowercase paths or use culture-sensitive comparison. Native frontend bridges
  apply the host comparer at their isolated integration boundary. Assembly names,
  hashes and stable IDs retain their separate comparison semantics.
  Artifact paths are run-relative and must remain inside the run.
  Normalize at input boundaries and reuse canonical values internally, not
  independent per-component normalization rules. Do not treat lexical path
  normalization as proof that symlinks or hard links identify different files.
  Stable IDs, model symbols, URIs and hashes retain their own documented
  semantics and must not be processed as filepaths.
- Keep Java SANY/PlusCal authoritative; do not hand-parse TLA+ expressions or
  replace TLC with an ad hoc interpreter.
- Preserve transitive import pinning, nonmutating translation freshness,
  timeout/termination handling, strict input validation and exclusive writes.
- All maintained public JSON uses `Schema.Version` (4) and an explicit document
  kind. Update producers/readers/examples/tests together; do not add legacy
  acceptance branches or rewrite historical evidence. `@link` is a separate
  source annotation grammar, not an older JSON schema.
- Fixed JSON shapes use named C# contracts: records for documents, receipts,
  native messages and presentation, with typed mutable builders only where
  execution accumulates state. Deserialize at the boundary, then validate and
  project typed values; do not serialize into a DOM to implement application
  logic. Variable keys use typed dictionaries, not `JsonObject`. Keep raw JSON
  only for generated JSON Schema transformation, genuinely variable native
  payloads, discriminator dispatch and malformed-input diagnostics. Trace
  scalars use the shared constrained runtime contract and preserve their
  original wire spelling where it participates in identity keys. New command
  results require an explicit typed summary projection; unknown results must
  fail visibly rather than silently lose fields. Tests may inspect or corrupt
  JSON independently of production contracts. Types do not replace semantic,
  archive, applicability, acceptance or retention validation.
- Oracle case inputs use the native Int32/Boolean scalar contract, not arbitrary
  JSON or trace identities. Preserve their accepted wire spellings and reject
  coercions, fractional/exponent encodings and unsupported kinds explicitly.
- Keep capture side effects and scheduling hooks separate. Never run hooks
  under the recorder lock or generate them inside source locks.
- Receiver/reference and `$call` identities are nominal correlation labels,
  never ordering or Task-handoff evidence. Use separate operation identities
  for independent pumps on one receiver and `$call` for overlapping invocations;
  never merge concurrent calls into a constant operation merely to obtain a
  witness. Invoke-only return/throw/switch capture does not observe completion.
- No global timestamp/sequence ordering, invented cross-lock snapshots or
  independently reset per-event model states.
- The producing host/build project is trusted, not authenticated. A matching
  finite observed prefix is not general C# refinement or liveness.
- Exit 0 means structural readiness or a trace witness for the chosen command;
  1 means structural failure or a completed trace rejection; 2 means incomplete.
  Project `run` instead reports execution completion, including completed
  rejection controls. Only `accept` evaluates the independent requirements.
- Add a regression/control for a motivating defect; update directly related
  docs and run the focused/full console suite as appropriate.
- Do not edit generated PlusCal bodies, frozen evidence, canonical source
  profiles or consumer acceptance requirements. Intentional consumer-runner
  integration changes require focused runner validation.
- On Windows `src\tlalink` and `src\TlaLink` alias each other. Treat them as one
  source directory. Maintained references must use the actual `src\tlalink`
  spelling so Linux builds remain case-correct.
