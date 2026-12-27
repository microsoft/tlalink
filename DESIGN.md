# TlaLink design

See [README.md](README.md) to get started, [REFERENCE.md](REFERENCE.md) for
commands/schema and [AGENTS.md](AGENTS.md) for
maintenance instructions. Instrumentation operates on separate copied sources,
never product files.

## Agent-first operating model

TlaLink turns scoped C# behavior questions into repeatable checks and inspectable
evidence. It records the inputs, tools, assumptions and results supporting a
claim rather than inferring implementation correctness from a passing model.
Its deterministic CLI workflows can be operated directly or by a coding agent.
It does not include an agent, language-model runtime or hosted analysis
service. The human-facing README explains the value and workflow;
the reference documents the commands and formats; AGENTS.md gives operational
and maintenance safeguards.

The agent owns drafting models, properties, configurations and bindings,
running native tools, and technically challenging the resulting abstraction.
The [authoring workflow](REFERENCE.md#model-authoring-and-self-checks) requires
source correspondence review, reachability/non-vacuity checks, meaningful
controls and counterexample investigation rather than pass-chasing.
The user clarifies intent and reviews a plain-English explanation of the
claim, assumptions, limits and acceptance requirements; routine use does not
require reading TLA+, Veil, Dafny or P. Existing human or specialist review gates
remain explicit and cannot be discharged by agent self-review.
Neither an agent explanation nor a successful backend run discharges missing
correspondence or coverage obligations. The authoring instructions guide the
agent; the CLI does not automatically establish abstraction adequacy.
The project workflow separates planning, execution, evidence validation and
acceptance so those distinctions remain inspectable beyond the conversation.

Tool provisioning is explicit setup, separate from analysis. TlaLink's analyses
run locally; the surrounding agent's data handling is outside this tool's
guarantees. Trusted hosts, build projects and asserted reviewer identities
remain trust boundaries, not authentication.

Extended-P setup is an explicitly invoked Windows build recipe, with pinned
source/tool archives and generation patches, fresh private dependency caches,
and separately required SDK/runtime prerequisites. Its retained files and
command logs are build provenance, not a new analysis-evidence document or
approval. Ordinary project initialization selects the complete build closure
for the existing human review obligation. Manual CI exercises that same setup
and named native controls without discharging the review. Missing prerequisites,
failed builds and unsupported native outcomes remain explicit.

Common tool selection reuses the existing SDK and Java authorities:
`global.json` selects one exact SDK without roll-forward, and
`java-toolchain.json` selects the shared JDK distribution. The schema-4
`native-toolchain` pin document supplies remaining native build prerequisites
and explicit compatibility exceptions, not a competing SDK/JDK catalogue.
Setup, project initialization and CI consume those selections. Existing
installations and archived outcomes are not rewritten when a pin changes;
new builds retain their actual selected closure for review. Backend-bundled
dependencies remain an explicit distribution boundary rather than being
replaced merely to match a version number.

The compiler-resolved implementation-facing design targets the C#/.NET
toolchain, not a language-neutral source abstraction. Roslyn supplies C#
resolution and capture validation; compiler context, compiled adapters and
loaded .NET binaries tie execution evidence to that implementation. Rust adds a
narrow manual-capture execution bridge and selected semantic source queries, not source-check parity. TLA+, Veil,
Dafny and P remain distinct formal backends.

### LeanCIL compiled-method boundary

LeanCIL is explicitly selected through `leancil-verify` stages or `leancil check`.
The adapter resolves proof-owned schema-4 bindings in the supplied Roslyn context
and matches their method signatures to compiled metadata tokens. It does not infer
bindings from names or establish that the binary was built from the selected source.
The producer's source-to-binary provenance remains a declared trust boundary.

External effects are an explicit consumer boundary, not builtin runtime semantics.
The config pins the descriptor and a selected detached framework revision; admission,
extraction and independent archive validation require the same descriptor digest.
External normal-result conclusions are audited against the extracted entry separately
from ordinary interpreter contracts. A blocked or exceptional run cannot satisfy their
normal-result predicate. Consumer interpretations and concurrent refinement remain
separate review obligations.

Native admission checks precede method-and-reachable-closure extraction. The tested
LeanCIL source revision in `native-toolchain.json` requires net11.0 Release assemblies
and Lean 4.35.0; TlaLink and its other execution profiles remain unchanged.
Selected executable bytes, the LeanCIL managed distribution and framework sources,
source/compiler inputs, assemblies, references, contract sidecars and proofs are pinned.
The surrounding installed runtime and platform remain trusted, not fully attested.

The proof contains a pinned Lean audit helper. It checks that the named declaration is
a theorem whose conclusion is an `Ensures` or `MethodContract.Holds` contract for
`Extracted.program`, entry zero, and collects its transitive axioms. Imported entries
may instead use `HoldsGiven` with the exact generated import premise and a linked
entry-zero contract. The native certificate must record actual imported slots.
The helper also records
the native declaration range, allowing the reader to check the immediately preceding
proof-owned binding. Only `propext`, `Classical.choice` and `Quot.sound` are allowed.
Native extraction-certificate auditing and kernel replay remain LeanCIL's responsibility.

Imported contracts require independently supplied implementation and interface digests,
as well as the selected sidecar bytes. They remain conditional premises, not proofs of
their providers. Unsupported CIL, unavailable tools, resource limits, deadlines and
unrecognized output remain incomplete. Completed proof defects are rejected.

The archive reader does not rerun either tool. It reconstructs selected bindings and
outcomes from archived source, native reports, extraction manifests and proof audits;
ordinary currentness checks cover changed input bytes. Reports preserve the distinction
between these compiled sequential contracts and Veil/TLC concurrency claims.
Monitor ownership, memory visibility and lock composition are not implemented.
Existing upstream Monitor wrapper proofs do not establish those guarantees.

### Rust execution boundary

Rust-specific code lives in `Rust`. Common event bindings, trace envelopes,
execution receipts, native TLC matching and campaign acceptance are reused.
The execution receipt explicitly discriminates C# and Rust; Rust has its own
typed compiler context and independent receipt validation rather than filling
Roslyn fields with Rust meanings. Existing C# capture/source-selector checks
remain unchanged; only an explicitly selected Rust model frontend permits
manual capture metadata without a source selector.

The first slice selects one dependency-free Cargo binary and explicit `.rs`
inputs. It copies those sources plus Cargo.toml/Cargo.lock into a fresh workspace,
runs Cargo offline/locked/frozen with an isolated Cargo home and sanitized Rust
environment, and checks rustc dependency information against the exact selected
source list. Cargo runs from the filesystem root, not the copied project's
directory, to prevent parent/project configuration discovery; root Cargo
configuration is rejected. Compiler version, executable bytes and the selected
compiler/runtime library inventory are pinned. System linker/platform libraries
remain outside this closure.

The trusted Rust harness emits the ordinary trace envelope without asserting
binary hashes. TlaLink preserves that original capture, checks its executable
identity and supported serial event shape, and records the hash of the executable
it actually launched in a separate canonical trace. This is launch provenance,
not authentication or a proof that arbitrary capture code is faithful. Structured captures carry explicitly declared Int32/Boolean/string arguments,
guarded scalar observations, completion/fault/cleanup points and explicit
handoff causes. Recorder identities do not establish causality; predecessors
are reconstructed from operation, thread and actual guard order plus declared
causes. No global timestamp order, inferred snapshots or unsupported-feature
fallbacks are introduced.

`rust-trace` stages retain native TLC results and independent archive readers.
Input currentness, native-log consistency, manual-correspondence reviews and
acceptance remain distinct. This is compatible with the proposed
[future evidence work in PR 36](https://github.com/microsoft/tlalink/pull/36):
digests, matching frontiers and coverage can consume common binding/event
contracts, while capture faithfulness and language-specific replay remain
separate. This slice does not implement those proposals or treat a model
counterexample as an executable Rust schedule.

Rust trace configuration selects `backend = "tlc"` with `tlc_config`, or
`backend = "veil"` with an explicit module and graph/product bounds. Both
consume model-owned `@link` captures and optional exact Rust declaration
selectors from a pinned `source_analysis`. Native Veil graph export and the
existing causal matcher are reused; archived witnesses and completed rejections
are independently rechecked without rerunning Lean. Lean kernel safety/history
theorems remain model claims, not proofs that Rust implements the model.

Explicit `context_inputs` support ordinary local workspace/path dependencies
without implicit source discovery. Cargo metadata rejects undeclared dependency
manifests, generated code and unsupported target kinds. Compiler dependency
information must include selected sources and may refer only to declared copied
inputs. The semantic bridge loads the selected standard-library source context
and attaches the native HIR database for type/diagnostic queries. The structured
fixture checks local dependencies, model-owned link edits, typed observations,
successful `Drop`, cross-thread handoffs and a leaked-operation control on both
TLC and Veil, plus separately audited Lean model proofs.

The source-resolution bridge is a separately built Rust executable using pinned
rust-analyzer Cargo-loader/HIR/IDE crates. A narrow typed JSON protocol isolates
upstream API churn from TlaLink's C# workflow. The common native-toolchain
descriptor selects one tested Rust release for the helper/examples/CI and a 1.98
minimum; older source toolchains fail explicitly instead of being upgraded.
The helper is not bundled into the .NET tool package.

An explicit Cargo manifest, selected sources, features, target and pinned
Cargo/rustc/helper executables define the source request. Sources are copied to a
new workspace; the helper loads it offline, reports the byte-pinned VFS input
closure, and returns declarations, native monikers, function/field types,
selected-source references, explicit calls, awaits and native inactive-cfg spans.
Moniker identities retain both descriptor kinds and names. UTF-8 native offsets
are exposed as one-based UTF-16 line/column locations for the C# consumer.
Containing-declaration identities disambiguate position queries without choosing
the shortest span heuristically. Archive readers reconstruct projections from
the retained request/native result without rerunning rust-analyzer.

This establishes useful source-navigation parity, not a Roslyn-equivalent
compiler context or source/model bridge. Native HIR diagnostics identify selected
typing defects; full compiler diagnostics, CFG/dominance, alias and cleanup
analysis, generated/procedural-macro context, implicit effects and automatic
instrumentation remain gaps. Missing/ambiguous native definitions and incomplete
analysis stay explicit. Compiler-derived MIR extraction such as Charon remains
a separate future candidate for deeper structural obligations.

The Veil adapter elaborates a working copy with a Lean bridge inside the
authored module. Native syntax ranges identify state, initializer, procedure,
action and assertion endpoints. The proof route asks Veil to generate theorems,
rebuilds each expected weakest-precondition goal from the module, checks its
type against the theorem and collects transitive axioms. Only `propext`,
`Classical.choice` and `Quot.sound` are allowed. Initialization and each action
must establish every safety/invariant clause and discharge `doesNotThrow`.
Background assumptions and action guards still constrain the theorem. Neither
their feasibility nor the adequacy of the abstraction follows from that audit.

Temporal proofs additionally check the requested theorem against Veil's
`temporal_theorem_body_of%` and audit its axioms. Finite checks instead
retrieve the one native search result from the progress registry. They require
a completed, nonempty search or a concrete violation trace. Temporal product
states are not model states. Check state equality and hashing when authoring
finite instances; these runs do not prove an arbitrary parameterization.
Compiled searches use a per-run Lake workspace and retain the generated
checker build artifacts alongside the native result. The transient link to
the pinned Veil dependency cache is removed before archiving. Independent
readers validate those archived artifacts, the invoked mode, and the tool
fingerprint; they do not rebuild the checker or infer C# refinement.

The reader compares the native inventory, theorem statements, proof dependencies,
driver, invocation and selected links with archived inputs, resolving archived
C# selectors through Roslyn. It does not rerun Lean or authenticate the host.
It also reconstructs the list of native actions without source bindings for
review; an unlinked environment action is not inherently an error or a code
coverage claim.
Tool bytes in Linux are fingerprinted rather than copied into each archive.
The combined stage tracks whole source files, even for narrow links; a change
outside a selector can leave the link intact but invalidate current evidence.

Veil trace matching reuses the shared C# instrumentation, compiler/build
receipts, typed scalar events and causal predecessor checks. A pinned Lean
working copy enumerates the complete reachable graph for a selected finite
instantiation, retaining native state/action labels and a declared state
limit. The completeness claim depends on native equality for model states;
the graph interns with native `BEq`/`Hashable` and checks each hit against
the stored state. Equal states must have equal hashes; review custom equality
and hashing before relying on exhaustion. The matcher
searches one trajectory through that graph across all recorded events, using
depth-first backtracking and an independent product-state budget. It allows
only declared hidden actions and causally permitted event orders. Its result
retains a complete selected path of recorded events and native edges or one
bounded diagnostic frontier; summary output reports witness omissions. Product
budget/deadline exhaustion stays incomplete on first check and archive read,
not rejection or inconsistent history. No independent per-event reachability
or reconstructed action labels suffice. Assertion failures, oversized/incomplete
graphs and missing capture semantics are incomplete, not a witness. An archived
reader rechecks the selected path against the graph and trace without
re-executing Lean. A matching finite run is not general implementation
refinement or temporal progress.

Veil primitive kinds are distinct Lean helpers with one state value per
instance and atomic pure transition functions. They are shipped and pinned
separately from TLA+ kind modules; custom `.lean` helpers and their declared
dependencies compile in an isolated per-run directory. Other user-authored
Lean helpers must be explicitly listed after the root in the target's
ordered inputs; only those sources are copied into the native workspace.
Lean elaboration
indexes helper types, imports and transitive action references. A region's
existing Roslyn site/receiver analysis is reused, with Veil `instance`
annotations on native state declarations instead of TLA+ `INSTANCE`
definitions. Exact helper references and model state types are checked, not
whether the action correctly applies them. When a primitive declares
`state_mapping`, an instrumented C# snapshot under its lock is compared
against native Lean `view<Field>` values along the causal trace. It can
overconstrain under interference; it cannot create a false witness from an
unobserved or missing value. Support still requires accepted verification
scenarios and separately current human inspection. One synchronization
region scope selects TLA+ or Veil instances, not both, so site ownership is
unambiguous. Indexed owner fields may map to native Veil function state with
checked arity/result type, but owner identity remains a human correspondence
obligation; indexed instances are excluded from trace snapshots because no
capture identity for the index is available.
The cancellation-source helper models requested/disposed flags, not callback
registration, ownership, completion or a join with disposal. A client claim
about callback quiescence needs a separate phase/contract and source review.

## Installed tool distribution

The CLI is a framework-dependent .NET 10 tool package. A consumer's local tool
manifest pins its version; tool restore is explicit build setup, not an analysis
side effect. The package carries its managed Roslyn runtime closure and the same
flat bridge/runtime source assets used by checkout execution. It does not carry
consumer sources, native engines, their distributions or machine SDK/JDK
installations. SDK redistribution notices accompany the copied Roslyn assemblies.
The existing embedded JDK pin remains authoritative; an installed tool outside
the checkout requires an explicit same-pin `TLALINK_JAVA_HOME` selection.

`toolchain restore` is a separate, explicit setup boundary for pinned prebuilt
distributions. The embedded analysis archive catalogue complements, rather than
duplicates, the Java/native pin authorities. It performs no version negotiation,
project edits or approval. Every invocation verifies archive bytes and derives
complete installed-file expectations from that archive; mutable inventory
receipts and timestamp shortcuts are not trusted. An exclusive restorer lock
coordinates setup only. Repair requires an explicit offline-users assertion,
checks a staged replacement and retains the displaced tree. Promotion briefly
retries a staged-tree rename blocked by transient handles, such as real-time
scanning of freshly extracted executables, and retains the staging directory
if the rename still fails. Tools commit independently, so a failed multi-tool
restore can be safely repeated.
Archive-internal relative file links become ordinary files with target contents;
filesystem-link traversal, external/cyclic archive links and unsupported entries
are rejected. This trusts a non-adversarial local filesystem without concurrent
external mutation; it is not publisher authentication or runtime readiness.
.NET hosts, platform prerequisites and extended source-built engines remain
separate setup. Analysis commands never call restore, and a restored distribution
does not make project pins, archived evidence or human decisions current.

Packaging changes deployment, not source resolution, evidence formats, outcome
classification or acceptance. The producing build/host and installed tool remain
trusted, not authenticated. Package smoke tests restore an exact local manifest
against an isolated offline feed and run outside the checkout, checking bridge
bytes and compiler-backed behavior. Optional installed Java instrumentation
tests complement, rather than replace, native backend suites or human review.

## Architecture

### Typed JSON contracts

Owned fixed-shape documents and native bridge messages have named C# contracts.
Execution may accumulate typed mutable state, but workflow and acceptance
operate on concrete result contracts, not serialized property bags. A small
discriminator reader selects a strict contract once at the process/document
boundary. Structural decoding remains separate from native semantic checks,
archived-byte consistency, current applicability and acceptance.

Summaries use explicit result-family records and typed projections. Worklist
grouping, omission counts and truncation happen before serialization; full
receipts are not mutated. Inspection section selection uses serialization
metadata on the existing typed inspection records, preserving selected nulls
and omitting unselected fields without a second copy of the inspection schema.
Unsupported summary types produce an explicit error.

Dynamic names (paths, bindings, counters and observations) use typed
dictionaries. Trace values have a constrained scalar contract, including exact
wire spelling where existing correlation keys depend on it. Raw JSON is limited
to JSON Schema transformation, truly variable native payloads and short-lived
boundary dispatch/invalid-input diagnostics. A fixed upstream format is not
dynamic merely because another process produced it. No compatibility schema,
historical-evidence rewrite or change to backend claim boundaries is introduced
by converting the implementation contracts.

Oracle case inputs use a separate native-boundary scalar contract restricted to
Int32 and Boolean, matching the supported C#/Dafny signatures. They are not trace
identities or arbitrary JSON values; unsupported scalar kinds and numeric
encodings fail explicitly rather than being coerced.

### Synchronization primitives

A primitive manifest declares one C# type, its explicit sources, an abstract
kind and a mapping of every public/internal member to kind actions, wait
predicates and caller preconditions. Kinds are TLA+ modules shipped with the
tool under one fixed interface; `custom` primitives name an author module with
the same shape. This replaces reviewed method summaries: a stateless helper is
a `custom` primitive with `pure` operations, and the summary inspection, origin
and staleness rules carry over.

Validation uses existing authorities only. Roslyn resolves the type with the
project compiler profile and checks operation completeness; SANY, through the
existing native index, resolves each named operator in the kind module. There
is no expression parsing and no inferred member mapping. Asynchronous members
are accepted because a wait is modeled as the caller's action guarded by the
kind's wait predicate.

Primitives are declared by a correspondence scope's `synchronization` section
and used by TLC/trace stages. Only those stages get the shipped library on the
SANY/TLC module search path; standalone link and review commands over a scope
that declares primitives get it too, so model-owned links stay checkable. A
stage's kind modules must appear, at their resolved paths, in the consumer's
native import closure, so module bytes are pinned, archived and part of
result-store keys like any model input, and an author module cannot shadow a
shipped one.

Support is evidence about a primitive, not a cached result. A primitive is
verified once by the scenarios its manifest names; those scenarios do not
require its support. Other scenarios require, transitively over `depends_on`,
a current accepted inspection whose review records one acceptance receipt per
verification scenario, and each recorded verification run must be accepted
when re-evaluated. Source, manifest, scope, module, compiler-context and tool
changes stale the inspection; verification-input changes fail re-evaluation.
Agent decisions cannot satisfy human obligations.

A library primitive declares a referenced metadata type with no sources, for
example a cancellation source over `CancellationTokenSource`. It declares only
the members a region uses, its support is inspection plus any listed scenarios,
and none of its guarantees can be discharged by a source check.

Two guarantees have static discharge checks over a source primitive's own type
declarations: `signals-async` (every `TaskCompletionSource` construction passes
`RunContinuationsAsynchronously`, and every `ManualResetValueTaskSourceCore`
field sets it on every construction path) and `non-blocking` (no blocking
waits, `Result`/`GetResult` reads or sleeps, and `await` only inside wait
operations). Preflight records each check's status with the resolved
primitive; a failed check blocks runs and acceptance. `fifo-waiters` and
`cancellable-wait` stay declared and inspection-backed. Running foreign code
on the caller's stack is a property of an operation, not of the type, so it is
an operation-level `inline_callbacks` declaration (required for a
cancellation source's `Cancel`) that restricts where the operation may be used.
Support is a finite check of a harness against the kind plus inspection; it is
not a machine-checked refinement proof of the C# type.

### Synchronization regions and environments

A correspondence scope's `synchronization.region` names explicit C# files in
which only declared primitives, environments and locks may synchronize. The
checks live in `SynchronizationRegion.cs` and run on one Roslyn compilation of
the region files and the primitive sources under the project compiler profile:
raw synchronization types and undeclared `lock` targets, members of declared
primitive and environment types that their manifests do not declare, every
`await` classified as a primitive wait, an environment operation, a region
call or a declared spawn (anything else needs a typed `waits` disposition),
lock bodies followed through the region methods they call, spawn sites
matched one-to-one with typed `spawns` entries, and the guarantee checks above.
Scope-owned `spawns` and `waits` entries reuse the typed source selector of
`bind`; the formal-owned `exclude` mechanism is not used because these checks
need no model and belong to the region, not to a formal target.

Environment manifests declare parties outside the region: their types (source
or metadata), the operations the region uses, which of them are `lock_safe`,
optional TLA+ contract operators resolved through SANY, obligations and
evidence stage or scenario IDs. Obligations are assumptions: plans list them
and project reports carry them on synchronization stages, and an environment
without evidence is reported as an unsupported assumption, not a failure.
Environment and library-primitive operations may be members a declared type
inherits (an interface's `IDisposable.Dispose`); a use is attributed to a
declared type by its receiver's static type, because Roslyn resolves such a
call to the base member. Lock-region resumption is only a hazard for a
primitive that has waiters, so the `signals-async` requirement under a lock
applies only to primitives that declare a `wait` operation.

These are syntactic Roslyn checks over explicit files, not alias, data-flow or
runtime analysis. Instances are not traced through locals or parameters, code
outside the region and implicit callbacks are not followed, and declared
dispositions, `lock_safe` and environment obligations are trusted. Passing
checks establish that the declared vocabulary covers the region's
synchronization sites; they do not prove deadlock freedom or progress.

When the scope has TLA+ targets, the region checks also cover the model side
(`SynchronizationInstances.cs`). Region fields of declared primitive types are
instances; each must be declared by an `instance` annotation on the INSTANCE
definition of its kind module in some target, or excluded. Attaching the
annotation to the INSTANCE definition keeps the field, the kind module and the
instance expression in one place that SANY resolves, and requires no separate
catalogue. Operation sites are Roslyn member uses on those fields; each must
be contained in a `bind` source selection of a target that declares an instance
for the site's field, or in an `exclude`, so the code-to-model direction is
complete over the region, and receivers that are not fields are reported rather
than traced. Coverage and contract checks are scoped to instance-declaring
targets: another target, such as a coarser model that binds a whole statement
or method for its own correspondence without modeling the primitive, neither
discharges the site nor is contract-checked against it. Model expressions are
parse-checked by SANY in a generated module that extends the target and is
discarded, never pinned or archived.

The contract check uses a SANY reference index rather than text matching:
`TlaIndex.java` reports each named INSTANCE definition of the root module with
the module it instantiates, and, for every root or extended author-module
operator definition, the top-level operators its body applies or passes, with
the instance prefix (`Gate!ExitApply` is instance `Gate`, operator
`ExitApply`) and the defining module. The walk visits SANY semantic children,
so LET definitions are included in their enclosing operator, and it records
instantiated operators as references without walking their bodies. TlaLink
closes a bound operator over author-module references only and requires the
kind operators of the site's operation behind the declared prefix. The check
establishes which kind operations an action uses, not that it applies them to
the declared instance expression, in the declared order, on a reachable path,
or that the action refines the C# code; those remain model review and trace
validation concerns.

The checks run in two places. A `synchronization` stage runs them alone,
without a model checker, and records a `synchronization-result` receipt whose
outcome requirements accept like any stage; negative controls are separate
scopes over named mutant files. Preflight also runs them for every region
scope that a TLC/trace stage uses a primitive from, except stages of a
primitive's own verification scenarios, which model the primitive's harness
rather than the region. A failing region there makes `doctor`/`plan` report
`failed` and blocks `run`, and its files are pinned into the run, so a model
result cannot be accepted over a changed or failing region.

### Model-stage assumptions, fairness and trace capture

A model result over a region is conditional on the region's environments and,
for liveness, on fairness. `ModelAssumptions.cs` derives each TLC/trace
stage's assumptions in preflight from the regions analyzed for it and from its
configuration (`TlcConfiguration.cs` reads `SPECIFICATION`, `PROPERTY`/
`PROPERTIES` and `SYMMETRY` tokens after removing comments, skipping constant
values; it is not a TLA+ expression parser). The same record flows through the
plan, `run.json`, the acceptance result and the report node, so presentation
never re-derives it from changed inputs; acceptance only checks that the
recorded fairness still equals the declaration, while environment changes
already stale the run through its pins. A stage with temporal properties must
declare `fairness`, either kind-module formulas or author text. A kind-module
entry reuses the contract checks' SANY reference closure from the
`SPECIFICATION` operator: it shows the formula is conjoined, not that it
suffices. TLC symmetry reduction can miss liveness violations, so `SYMMETRY`
together with temporal properties is rejected (`SR115`) rather than reported.

`state_mapping` resolves the former open question by restricting expressions
instead of trusting them: Roslyn binds each one in the primitive type and a
closed walk admits field reads, constants, allowlisted properties and pure
`Math` calls under a fixed operator set (`PrimitiveStateMapping.cs`). Property
getters and calls are effectful unless allowlisted, because a getter can run
arbitrary code. Kinds expose a scalar `View(i)` so traces compare scalars with
the existing typed trace values instead of serializing sequences or sets.

Trace capture extends the existing generated-checker approach rather than
adding a second validator. `PrimitiveStateCapture.cs` resolves the trace
target's instances whose primitive maps state, finds the sites a bound
statement contains, and instrumentation inserts one snapshot method into the
primitive type, called on the calling thread after the statement and before
`TraceRuntime.EmitStates` takes the recorder lock. The primitive's own lock
(`state_lock`) gives an internally consistent snapshot; nothing makes it the
exact post-state of the bound action under concurrency. That is acceptable
because each snapshot only adds a conjunct to the event's match: interference
can cause a false rejection, never a false witness. Owner-indexed instances
have no trace identity for their index and are rejected. Projecting one run
onto several component models is not implemented.

### Source and native correspondence

The [source correspondence vocabulary](docs/proposals/source-correspondence.md)
defines qualified `bind`, optional `capture` and
explicit `exclude` directives, including symbol-resolved logging omissions.
Its [synthetic conformance cases](docs/proposals/source-correspondence-cases.md)
cover TLA+/PlusCal, TLC/Apalache, Dafny and P; the case matrix is not itself an
execution result.

Binding comments use `@link` without an embedded version. The root project's
required `annotation_version` selects one grammar for all components and
annotated C# and formal inputs. Standalone annotation commands require explicit
version context instead. This keeps source comments focused on correspondence
and makes version changes project-wide migrations, not mixed per-comment
interpretations. Only annotation version 4 is supported; JSON schema 4 is
independent. Payloads are standard JSON deserialized into strict typed binding,
capture and exclusion records, not a bespoke token language or free-form JSON
objects. Old `@tla` markers and version-2 directives are rejected. The neutral
marker does not unify backend semantics; source resolution remains C#-specific.

Maintained examples now place `bind.source` and capture metadata in formal
comments, leaving C# unmodified. Source selectors reuse the preparation
contract's Roslyn declaration IDs, syntax kinds, token matching and explicit
occurrence counts; both commands use one resolver. `links list/check/set/remove`
indexes native declarations through their authoritative frontend before
validating or editing metadata. One ID cannot have competing C#/formal owners.
The staged example migration does not rewrite consumer inputs or historical
receipts. Archived formal-owned bindings reconstruct their source selectors
using archived source and the explicitly recorded compiler reference bytes.
Reconstruction resolves only the binding IDs selected by the declaring native
manifest, matching live pairing. Imported declarations remain pinned native
dependencies, but their unselected source attachments do not enlarge the
selected C# compilation. A missing selected attachment still fails.

`links inspect` is a read-only authoring view over the same native index and
Roslyn selector/matching implementation. Native declaration spans delimit the
displayed model text; C# excerpts mark the exact attachment and expose lexical
control, exception and lock context. Observed state bindings resolve to their
field declarations and declared guards. Optional explicit call sites reuse
the symbol-query resolver, retaining declared dispatch and source locations,
not inferred runtime targets or transitive effects. Condition evaluation is
distinct from entering a branch; lexical context outside a nested function
does not establish its invocation-time guards. Earlier guard clauses and
implicit cleanup require further review; block/member excerpts aid that review.
Unlinked declarations are not classified as model-only automatically. Compact
output omits input fingerprints, not diagnostics, and endpoint filtering records
omitted counts. Full JSON includes the checked pins. Text/Markdown/JSON are
presentations of the same inspection, not new binding stores, acceptance
receipts, instrumentation-readiness checks or automatic review decisions.
Exact multi-binding/endpoint selections define inspection scope. Subsequent
source member/file, native kind/status, capture-point and literal search
filters refine the presentation; same-binding constraints prevent accidental
cross-matches on multi-bound endpoints. Deterministic endpoint paging preserves
complete endpoint groups and reports candidate/matching/returned totals.
Whitelisted section projection removes code or metadata consistently from
JSON and readable output without removing identities, diagnostics or omission
information. A calls section requests the existing explicit-call resolver, not
transitive body expansion. Filters/pages cannot hide validation failures or
turn an empty selection into an adequacy claim; page-to-page inputs are not
transactionally frozen.

Member grouping reuses the already resolved source attachments and merges their
physical excerpts once per containing declaration on the returned page.
Per-attachment lexical context, model identity and capture points remain
separate; source order is not runtime order or a complete member-coverage claim.
Optional callee source expansion uses the same compilation and original
declaration identities as symbol queries, including selected partial
implementation parts. It emits a deduplicated page-local catalogue with
per-call references and explicit unavailable/declaration-only statuses. Unique
declaration and physical-line budgets expose omissions and truncation rather
than hiding them or classifying them as semantic failures. Expansion is exactly
one level from calls in the selected syntax, not from arbitrary surrounding
context; no transitive effects, dynamic dispatch, exception propagation or
resource transfer are inferred. All source/compiler pins remain checked.
Public controls use independent synthetic member/handler/call fixtures and
exercise budget thresholds, generic/extension identities, partial methods,
nested functions, paging and section projection.

One schema-4 `correspondence-scope` names explicit language/input aliases and
symbol-resolved routine omission rules. Each connection has one unique
`scope::name` ID, a compiler-resolved source attachment and a native attachment.
Native manifests select IDs and own their cases,
assumptions and checks; C# does not spell native declaration names.
SANY/PlusCal, Dafny's resolved AST and P's authoritative frontend resolve native
endpoints from authoritative declaration spans and their annotations. Several independent
bindings may attach to one C# node. Only the TLC adapter currently consumes
`capture`; no generic native execution/refinement capability is inferred.
TLA+ state pairs may attach directly to SANY variable declarations; parameterized
observation operators remain appropriate for projections such as per-entity
state. The bridge exports both from the native AST rather than inventing wrapper
operators or parsing declarations from text.

Exclusions and logging omissions are correspondence dispositions, not code
removal or safety exemptions. Receiver/argument evaluation, competing accesses,
awaits, disposal and unresolved callee effects remain explicit. All scope and
source bytes stay fingerprinted. Archive readers reconstruct paired declarations
from archived source/formal bytes and native inventories without live sources.

Source preparation is authoring infrastructure, separate from instrumentation
and execution evidence. One strict schema-4 manifest pins explicit source bytes,
compiler context and destinations. Roslyn declared symbol identities delimit C#
syntax selection; token matching ignores trivia, with explicit counts/ordinals
for repeated syntax. Formal files are copied without inserted bindings;
PlusCal/generated translations are not edited. Typed JSON comments are inserted
at resolved C# spans and C# controls require
declared replacement text and reasons. Original encoding/BOM/newlines are retained.
All targets and resulting C# compilations are checked before new output is
published. Readonly validation checks recorded input/output bytes and rejects
unexpected files. These copies and their ledger establish neither binding
adequacy nor general source/model correspondence, and are not acceptance receipts.

Context-only preparation imports share approved source pins without inheriting
compiler settings or output edits. Explicit prepared-source ledger references
in project input sets expand to the ledger and its declared output paths through
the normal authoring reader, including archived readers; they do not scan a
directory or automatically approve the producer's semantics.

Source inventories can select the exact compiler context from independently
checked regression evidence, requiring selected current sources/references to
match the observed bytes. This avoids reconstructing long command lines without
loading MSBuild or claiming all recorded compiler sources were analyzed.
The `symbols find/show/resolve` commands share that compiler-context loader
without running inventory CFG/call analysis. They query Roslyn declarations
directly, group partial locations by documentation ID and preserve ambiguity
rather than guessing from line proximity or span length. Symbol queries ignore
annotation payloads; annotation-aware commands retain their validation.
They emit source identities, signatures, physical UTF-16 spans and input pins,
not metadata-wide lookup, runtime dispatch or source/model correspondence.
Focused `references/callers/callees/describe` actions reuse the same symbol
resolution and compilation. They inspect explicit syntax/semantic targets in
the selected sources, preserving candidate references, constructed generic
targets, extension declaration identities and nested-function boundaries.
Incoming call sites do not infer possible implementations or delegate targets.
Metadata declaration IDs can select scoped uses without scanning metadata
bodies. `describe` shares member-fact extraction with source inventory but
omits CFG construction; ordinary queries do not build unrelated member CFGs.
No persistent source cache, daemon, separate query language or new evidence
acceptance claim is introduced.
Inventories declare their exact selected source list, including memberless files.
Source compiler profiles select C# 8 or C# 14 through one `language_version`
field and the equivalent standalone `--language-version` option. The selected
version is pinned and reused by archive readers and recorded-context inventories.
It is a source syntax/resolution setting, not a .NET Framework API-compatibility
claim. Tool-generated instrumentation/runtime hosts remain .NET 10/C# 14 and
record their actual build context separately from the original source context.
Method/constructor inventories also expose Roslyn's explicit control-flow blocks,
reachable-block dominance and resolved invocation receiver/ref-argument facts.
Nested function bodies are not merged into a parent's graph. This supports
reviewable guard/effect correspondence without claiming that CFG dominance
models implicit exception dispatch, finally behavior or concurrent execution.
Integrated bindings can declare executable `source_obligations` against their
existing binding IDs and exact Roslyn documentation IDs. Guarded-effect checks
require an authorized Boolean branch edge on every path to one reachable effect
site, not merely a dominating gate block. Stable-storage checks account for every
selected field use; exchange-gate and monotonic-Int32 checks recognize a narrow
set of resolved framework intrinsics. No source-to-Dafny translation is involved.
Stable storage supports both writable inline value-type gates without an
initializer and readonly reference helpers with a direct fresh constructor
initializer. The latter preserves reference identity, not helper purity:
constructor replacement, factories, copies, aliases and unapproved calls or
getters do not become accepted storage summaries.

Async gate lifetime checks use one conservative structured C# rule: a normal
direct acquisition is immediately followed by a top-level try whose finally
contains only the matching release call on the same readonly fresh helper.
The acquisition may be the last statement under an immediately preceding
Monitor lock; normal lock exit is an explicit trusted premise. Compiler
reachability rejects dead sites, while C# try/finally semantics cover implicit
exceptions and faulted/canceled awaits without inventing exceptional CFG edges.
The receipt identifies both calls, the protected region and explicit awaits.
Unsupported alias/control-flow/task-transfer shapes remain incomplete.
The result concerns release attempts on completing invocations, not the
helper's implementation semantics, transitive callee effects, successful
release, eventual drain or permission to destroy protected resources.

Reference-CAS effect authorization recognizes a synchronous method's direct CAS
result local (including a predeclared uninitialized local), its immediate
built-in nonnull old-value return guard, and the following direct effect call.
An optional Volatile.Read fast path may return an already observed reference.
That same non-ref local may receive the subsequent CAS result only when its
initializer is an authoritative read of the selected instance field and its
declaration has an immediate built-in nonnull early return. Intervening writes,
ref aliases, other-field reads and stale-result guards do not satisfy that
shape. The following dispatch may discard its return with `_ = ...`; this is
still a direct call, not evidence of asynchronous completion.
Candidates must be structurally nonnull, not merely nullable-annotated; unknown
property/factory contracts remain incomplete. The one explicit property contract
is the BCL `TaskCompletionSource<T>.Task` getter on an unchanged, non-ref local
initialized directly by fresh construction. The constructed type, nonvirtual
getter and returned `Task<T>` must match framework metadata from the compiler's
core assembly or its type forwarders; source/shadow lookalikes do not qualify.
Direct BCL constructor-option constants are permitted, and the same getter can
appear in the final return. This explicitly trusts the BCL nonnull-task contract
and selected framework references, not arbitrary property purity or metadata
authentication. Factory receivers, reassignment and ref escapes stay incomplete.
Resolved intrinsic signatures and
the same CFG authorized-edge/reachability helpers check dispatch authorization.
An async callee's completion, exception handling, task settlement and progress
are outside this premise.

Callback-effect checks are a separate wiring inventory: one direct invocation
on the readonly helper receives the owner's private instance callback as its
only method-group argument. The callback's first direct effect may sit in one
top-level try/catch, with return statements after that effect. Other callback
references, delegate escapes, direct callback bypasses and other direct selected
effect invocations in the owner fail the scoped inventory. It neither summarizes
handlers or indirect calls nor proves helper authority. Claims relying on CAS
authorization, scoped cell writes and stable helper identity need their separate
premises and correspondence review; their passes are not automatically composed
into a C# correctness or at-most-once completion proof.
These checks use the same explicit compiler scope and pins as integrated links.
They reject known structural counterexamples and report unsupported exception
regions, alias escapes and partial storage containers as incomplete. They do not
summarize arbitrary callees or infer an atomicity/concurrency theorem. Source
premise outcomes remain separate from native proof, audit, conformance, coverage
and human correspondence; unmet premises block subsequent proof/execution.
Reference cells add exact generic metadata CompareExchange-to-null and
Volatile.Read shapes, with original-declaration matching for generic field
closure. Flow facts keep constructed and definition identities separately.
Authored allowed getters do not establish purity. A narrow guarded first-try
effect checks the normal prefix and unique try entry without pretending to
summarize handler semantics. Null candidates can report success without a
nonnull publication; any one-success/one-callback theorem must state its nonnull
premise independently of the shape checks and library/caller review.
The existing evidence-report format can project these regions through explicit
authored per-file dispositions and nonoverlapping symbol-prefix overrides.
Project reports compose that same authored presentation alongside independently
evaluated runs. Presentation data never approves reviews or infers validated code.

Executable steps may append typed scalar action arguments after their existing
identity parameters. Arguments are captured only from simple locals, parameters
or literals; fields/getters/calls/reference objects cannot bypass guarded state
observation rules. They are kept outside the recorder's operation/guard identity
keys, so changing a value does not fabricate or erase causal edges. Trace readers
check exact presence/count/types before applying the mapped native action.
Hidden actions do not infer domains for these data arguments.

Sources are physically grouped into `Common`, `PLang`, `Tla`, `Tlc`,
`Apalache`, `PlusCal` and `Dafny` under `src\tlalink`. This is a responsibility split in
one executable, not independently versioned plugins. Public namespaces
and flat deployed bridge asset names remain stable. The upstream Java adapter
is shared by SANY and PlusCal and remains under `Tla`; PlusCal-only discovery
and freshness handling are in a separate partial frontend under `PlusCal`.

| Component | Responsibility |
|---|---|
| `Contracts.cs` | Evidence records, strict decoding, original-byte hashes, exclusive writes |
| `ErrorCode.cs` / `DiagnosticCatalog.cs` | Attributed diagnostic IDs/default severities, validated cached metadata and stable string output |
| `Markup.cs` | The single maintained `@link` grammar/comment envelopes; project-level annotation version |
| `SourceInventory.cs` | Current Roslyn source/member/call/lock/await facts under explicit compiler scope; no coverage or atomicity verdict |
| `CSharpFrontend.cs` | Explicit Roslyn compilation, attachments, field symbols and boundaries |
| `SourcePreparation.cs` | Byte-pinned source copies, Roslyn/SANY annotation targets, explicit C# control mutations and readonly copy validation |
| `TlaBackend.cs` | Bounded fresh Java processes, normalized spans, dependencies and freshness |
| `TlaIndex.java` | Authoritative SANY/PlusCal adapter, including INSTANCE definitions and operator reference rows |
| `Tla/Primitives/TlaLink*.tla` | Shipped primitive kind modules, deployed under `primitives` |
| `Primitives.cs` | Primitive manifests, stage selection, Roslyn completeness, SANY operator resolution and support pins |
| `SynchronizationGuarantees.cs` | Static `signals-async` and `non-blocking` discharge checks over a source primitive's declarations |
| `Environments.cs` | Environment manifests, Roslyn member resolution and SANY operator resolution |
| `SynchronizationRegion.cs` | Region declaration validation and Roslyn region checks (raw synchronization, operations, waits, locks, spawns) |
| `SynchronizationInstances.cs` | Instance declarations, operation sites, bind/exclude coverage and SANY-reference contract checks for region scopes with TLA+ targets |
| `SynchronizationWorkflow.cs` | Region scopes of a selection, environment evidence IDs and preflight blocking |
| `ModelAssumptions.cs` / `TlcConfiguration.cs` | Model-stage environment and fairness assumptions, `SR112`..`SR115`, and the TLC configuration directives they read |
| `PrimitiveStateMapping.cs` | Roslyn validation of `state_mapping` expressions (`SR116`/`SR117`) against the kind `View` fields |
| `PrimitiveStateCapture.cs` | Trace-target instances with mapped state, their sites in bound statements and the generated snapshot method |
| `ModelScope.cs` | Model annotations, explicit label bindings and operator arities |
| `Review.cs` | Scoped uniqueness/link/coverage diagnostics and review questions |
| `Instrumentation.cs` | Validated, separately generated source captures and binding manifest |
| `Runtime/TraceRuntime.cs` | Primitive events and actual operation/guard/thread ordering |
| `Execution.cs` | Observed build/run closure and source-to-loaded-binary receipt |
| `ObservedExecution.cs` | Shared compiler-time input/context capture and bounded .NET processes, without trace requirements |
| `CSharpRegression.cs` / `StageEvidence.cs` | Explicit console-harness selections, frozen runtime snapshots and independent regression/native archive readers |
| `DafnyAnalysis.cs` | Proof-only native Dafny roots, verification and assumption audit without artificial C# bindings |
| `TraceValidation.cs` | TLC-backed existential whole-trace matching |
| `DafnyContracts.cs` | Strict explicit bindings and independent evidence dimensions |
| `DafnyIndex.source.cs` | Isolated bridge compiled against the selected Dafny frontend; resolved declarations and include closure |
| `DafnyBackend.cs` | Pinned local distribution, native verification/audit, bounded processes and logs |
| `IntegratedReview.cs` | Shared Roslyn scope, source/proof links, optional existing TLA review and explicit cross-model obligations |
| `DafnyConformance.cs` | Verified concrete-call wrappers, upstream-generated C# oracle/runtime, explicit Roslyn compilation and adapter comparisons |
| `IntegratedEvidence.cs` | Independent archived-consistency/current-applicability reader |
| `Schema.cs` | Single current public JSON schema version |
| `ProjectContracts.cs` | Strict project, compiler profile, requirements, run and review records |
| `ProjectWorkflow.cs` | Preflight, dependency plan, bounded orchestration and immutable run provenance |
| `ProjectAcceptance.cs` | Semantic acceptance, exact requirements, current review decisions and explanations |
| `CommandSummary.cs` | Presentation-only status/diagnostic projections; full saved evidence and exit semantics remain unchanged |
| `AcceptanceWorklist.cs` | Bounded acceptance work items from structured stage, review and requirement evaluation; no diagnostic-message parsing or changed verdicts |
| `EvidenceReport.cs` | Backend-neutral schema-4 evidence-report validation and local Markdown/Mermaid presentation; recorded claims remain separate from byte applicability and acceptance |
| `ProjectReport.cs` | Independently reread explicit project runs into the same presentation manifest; no theorem composition |
| `Program.cs` / `CliOptions.cs` | Strict command surface, drift and exit semantics |
| `PLang/PFrontend.cs` / `PLang/PIndex.source.cs` | Isolated authoritative P parse/typecheck and qualified declaration inventory |
| `PLang/PContracts.cs` | Strict explicit P scope, resolved source links, native claim dimensions |
| `PLang/PBackend.cs` / `PLang/PProcess.cs` | PChecker/PEx/PSym/PVerifier/PObserve native processes and bounded logs |
| `PLang/PResults.cs` / `PLang/PEvidence.cs` | Conservative backend-specific outcomes and independent immutable-evidence validation |
| `Apalache/ApalacheContracts.cs` | Strict selected safety scopes, queries, tool-distribution pins and native receipts |
| `Apalache/ApalacheBackend.cs` / `Apalache/ApalacheEvidence.cs` | Isolated native checks and independent mode/obligation/artifact validation |

## Human-readable evidence reports

Project report generation selects explicit immutable runs and invokes the same
independent acceptance evaluator as `accept`. It saves those evaluations and
one ordinary `evidence-report` manifest before rendering Markdown/Mermaid.
Native outcomes, expected controls, pending reviews and per-run archive/current
applicability remain separate. Multiple runs do not overwrite, merge or repair
one another's verdicts. Generated projects do not invent source dispositions.
The generic renderer's freshness describes its presentation snapshot; historical
run applicability remains the separately recorded per-run assessment.

Optional typed stage details live on existing report nodes, not a separate
campaign document. They preserve authored requirement IDs/expectations and
review statuses alongside measured stage wall time, available native metrics,
reuse provenance and incomplete reasons. Matrix comparisons do not equate
different engine claims or manufacture missing statistics. Report byte pins
support presentation consistency, not independent native semantic validation.

Selective next steps are a read-only projection of ordinary acceptance,
archived execution definitions and current applicability. They do not create
an execution cache, stage dependency graph, approval receipt or automatic
retry. Review-only changes retain execution; stale/unknown execution does not
infer safe stage-level reuse. Eligible incomplete TLC searches can use the
existing explicitly declared result store, otherwise execution advice is
scenario-wide. Damaged evidence and changed independent checker expectations
require investigation before new execution advice.

Acceptance worklists are transient presentation metadata, not additional evidence
or a saved acceptance format. Evaluation associates unmet reviews and incomplete
stages with their requirements; other requirement gaps stay explicit. Unclassified
diagnostics remain visible by code/severity, without inferring their root cause
from message text. Summary previews have exact omitted counts; full receipts,
diagnostic messages, review freshness and exit codes are unchanged.

Console regressions use observed compiler-time sources, references, compiler
settings and build inputs, followed by a byte-checked runtime-output copy.
The harness reports its loaded entry assembly and the exact required test IDs.
Missing, duplicate, skipped, partial or contradictory observations are incomplete,
not successful executions or assertion counterexamples. A native assertion
failure requires complete observations and exit 1. This is not test-framework
integration, a causal trace or model conformance. Build projects, the harness,
compiler/source-generator behavior and OS/runtime remain trusted. Inputs exposed
at the MSBuild capture boundary are recorded; this is not a complete MSBuild
workspace or authenticated compiler/runtime closure.
The SDK version is captured from `NETCoreSdkVersion` in that same observed
build, not from an extra `dotnet --version` process in a different directory.
The archived `sdk.log` contains this build-reported value.

Source inventories can use that recorded reference closure and defines with
explicit nullable mode, rather than silently adding the tool host's framework
references. The compiler settings and reference-selection mode are recorded and
fingerprinted. This reproduces the selected Roslyn context, not MSBuild execution
or source-generator behavior; the inventory remains source facts, not coverage.

Standalone Dafny uses the same authoritative frontend, distribution pinning,
verification classifier and assumption audit as integrated bindings. Its native
contracts do not become C# correspondence or executable-oracle evidence.
Its `proof_diagnostics` projects native JSON error records, including primary
and related source ranges, without parsing formal expressions. Native terminal
verified/error counts remain separate from bounded diagnostic-entry counts.
Readers reconstruct this projection from pinned native output; previews are
not another proof obligation language or a verdict. Missing/ambiguous counts
are null, and parser failures and deadlines remain incomplete.
Native Dafny CSV verification logging supplies separately bounded named
proof-effort timings/resource counts. It does not time error messages or
provide source ranges; no inferred join assigns durations to diagnostics.
Assertion isolation is not enabled, and native CSV outcomes do not replace
the JSON completion classifier.

TLC model/trace resource settings share one typed representation and conservative
validation. Defaults remain command-specific; recorded effective resources and
native invocations are independently cross-checked. Worker/heap changes do not
alter logical properties, bounds, configuration approvals or incomplete outcomes.
Heap is not hard process-memory isolation, and more resources do not remove
combinatorial state growth.

One explicit `evidence-report` manifest describes an acyclic graph of recorded
claims, their pinned supporting files, code-region dispositions, assumptions
and open gates. `report` renders it into Markdown with Mermaid role/dependency
diagrams, evidence tables and a complete selected-code appendix. It needs no
backend tool or online diagram service.

Native/private adapters perform independent backend rereads before producing
this presentation manifest. The generic renderer does not decode private
archives or infer source-to-proof edges from symbol or contract names.
Recorded claims, expected negative controls and pending reviews
retain their own recorded statuses. Green denotes a declared expectation
matched in a byte-current snapshot, not verified C#.

The renderer validates graph identity, source spans and pinned evidence,
rechecks the observed snapshot before exclusive publication, and exposes
changed/missing input files as a stale report with exit 2. A report is neither
an acceptance receipt nor an automatic retention root; no archived evidence or
independent requirements are rewritten to improve its appearance.

## P analysis and evidence claims

P analysis uses project orchestration and independent acceptance.
Explicit `p-analysis` manifests select one
native engine and reviewed source bindings. The native compiler is pinned to
P 3.1.0; the frontend bridge pins its exact API version and never parses P
expressions itself. C# symbols reuse the existing Roslyn resolver.

Each P stage has an independently pinned configuration and exact required
claim. Schedule sampling, finite exhaustive exploration, inductive invariants
and observed log properties are not interchangeable success dimensions.
Unknown output, budgets, partial searches, unresolved solver goals, parser
errors and empty observation streams are incomplete. Property rejections
retain their own diagnostic; tool/build failures cannot satisfy them.

PChecker compiles and executes P-generated C#, retaining the actual generated
outputs. This does not execute the linked C# implementation as a P model.
PEx and legacy PSym consume explicitly pinned generated JARs: the native
PEx compiler's automatic Maven latest-version update is intentionally excluded.
PObserve consumes pinned runtime and separately generated monitor/parser JARs.
External artifact/source correspondence requires a current build review and
does not acquire an automatic provenance or refinement proof.

The PVerifier frontend rejects procedural helper calls identified by the
native call graph. The pinned generator can commit callee effects and then
overwrite them with caller-local copies of machine fields or sent messages.
Inline event-handler effects and declared pure expressions avoid that known
unsupported shape; the guard is not a whole-program effect analysis or a
general attestation of the native compiler. Meaningful controls still need
to challenge each proof. Native executable selection uses exact platform
launcher filenames, not stems shared by documentation or library files.
PObserve invocation records and readers agree on the upstream `--inputkind`
enum and `--replaySize` window options, and recheck the selected parser,
monitor, runtime, log and Java identities independently of native outcomes.

P manifests may share workflow review obligations with TLA+/Dafny stages.
Cross-model correspondence remains an explicit human obligation; no native
success composes a theorem across backends. PObserve's timestamp-sequenced
monitoring remains separate from TLC's causal existential whole-trace matcher.

P output archives are independent of the project run: the reader checks
original inputs, generated artifacts and native outcome semantics, optionally
checks current bytes, and never silently upgrades a historical result.
PVerifier's bounded `proof_diagnostics` retains native failed/unknown/remaining
goal messages and source coordinates only where the compiler emitted them.
Native invariant/property totals and preview omission counts retain distinct
meanings. Diagnostic output parsing does not resolve or interpret formal
expressions, infer dependencies, or promote mixed unknown/counterexamples to
completed rejection. Independent readers rederive the projection from logs.

## Apalache as a selected TLA+ engine

Apalache stages are explicitly selected for typed TLA+ safety obligations,
not automatic fallback from TLC.
Native Snowcat types remain distinct from source binding annotations. SANY
still establishes the local module closure, operator arities and PlusCal
freshness. The adapter reports authoritative ASSUME declarations over loaded
modules; Apalache manifests reject them without changing TLC behavior.
Only explicit nullary predicates and constant initialization are supported.
TLC configuration translation, temporal checking and simulation are excluded.
Project preflight reuses native execution's SANY compatibility validator and
pins imported model dependencies before creating a run. Parsing is shared only
within that preflight invocation; execution reparses and validates its inputs.
This is structural compatibility, not native Snowcat typing or a safety claim.

The backend pins the local 0.62.4 distribution and Java toolchain, stages the
model closure, and invokes fresh local incremental Z3/oopsla19 processes.
Native configuration is generated solely from the approved manifest and uses
an explicit JSON file. Child environment/JVM home are isolated; user-wide
configuration, JVM injection and telemetry opt-in are not inherited.
No analysis installs tools or sends source code to a service.

Successful typechecking, safety through `length` Next transitions, and supplied
invariant induction have different claims. Induction requires three successful
queries with identical constants: initiation (length 0), preservation from
the candidate invariant (length 1), and implication of all selected safety
properties (length 0). The candidate must include type/domain constraints.
Those constraints must generate native initial states as well as typecheck;
a sequence length bound alone is not a sequence assignment.
Native failure summaries retain the query, last native pass, exit/deadline and
recognized error/source text. They are bounded excerpts of archived logs, not
an alternate outcome classifier; unsupported assignment remains incomplete.
Counterexamples to inductiveness do not necessarily originate from a reachable
model state. Unknowns, deadlines and empty initial searches are incomplete;
native exit zero alone is never a completed safety claim. Each successful query
also needs a native example of exactly length + 1 states, excluding vacuous
NoError outcomes with no satisfying execution. This conservatively leaves
short terminal searches and vacuous induction obligations incomplete; intended
terminal stuttering must be modeled explicitly. Deadlocks are disabled and no
deadlock-freedom claim is made.

The independent reader rederives the obligation sequence, exact native
configuration/invocations and outcomes from archived inputs and native logs,
including nonempty ITF counterexamples for property rejections. Project
acceptance checks the exact stage/mode/configuration/tool/deadline and independent
claim requirement. A bounded pass cannot satisfy an induction or TLC requirement.
Archived validity, optional current applicability and acceptance stay separate.
Existing TLC causal trace witness/rejection semantics are unchanged; no
bounded absence of an Apalache witness is promoted to trace rejection.
Available native `PASS` timestamps additionally delimit recorded wall-clock
phase intervals. The final interval ends at the native total-time log marker
and can include reporting, not just the last pass. These intervals are not
internal CPU/solver timers; unclosed phases remain absent. The native query,
phase number/name and both timestamps accompany every duration, and readers
reconstruct them from archived logs without changing outcome classification.

## Evidence retention and dependency impact

GC defaults to a read-only planner. One schema-4
`evidence-retention` document declares path/reason `pins` and `review_projects`.
CLI paths are caller-relative; manifest paths are document-relative. Store
units are immediate child directories. Only completed schema-4 workflow runs
are collection candidates. Other archives and loose sidecars may participate
through one schema-4 `protected-consumer-catalog`, selected by the retention
manifest's optional `catalog` path. This is an explicit native integration
boundary, not legacy public evidence acceptance or an ignore switch.

A catalog pins its producer sources and every file in each declared protected
unit/sidecar, and supplies native-adapter-extracted file inputs and references.
The complete on-disk file set and bytes must match; missing entries, extra files,
stale producer code or changed bytes block the scope. Catalog consumers remain
protected roots, whose dependency closure retains ordinary workflow runs.
Catalog generation is trusted, not authenticated: the native adapter must cover
its recorded path fields and declaring bases, including explicit historical
relocations, and must reject unknown reference-bearing representations.
It does not infer arbitrary external consumers or future executions of archived
code. Private adapters stay private; the public engine reads only this one
current schema. Historical source evidence is not upgraded or rewritten.

Retention follows recorded file fingerprints and review evidence transitively,
including decisions embedded in acceptance receipts. Explicit review projects
provide the project-relative base for append-only review sidecars and retain
that history, not just the latest decision. Accepted or stale status alone is
neither a retention root nor permission to collect.

The same graph reports changed/missing recorded file inputs and transitively
affected runs/reviews. Recheck is conservative at whole-run granularity, not an
invented stage-level mapping. No recorded file change is not current applicability
or acceptance; native checks, review freshness and environment changes still
require independent readers.

Plans never authorize deletion. Reparse points, unreadable/malformed records,
scan races and unsupported formats are explicit blockers. A grace interval
protects recent output but does not prove inactivity. Byte totals are logical
lengths, not guaranteed reclaimed space or hard-link identity proofs.

For TLC result-store cleanup, `result_projects` explicitly selects the complete
set of projects whose current families must be retained. The inspected store is
the result store's `tlc` directory; each immediate child is one immutable family,
containing all its fingerprint-function entries. SANY resolves current closures
before family keys are compared. Matching families are roots regardless of age;
unmatched families may be candidates under the same pins, grace, snapshot,
byte-complete verification and Windows handle guards as workflow units. Unknown,
malformed and active units block the whole plan. The project list is trusted
reference scope, not discovery or a claim that no other project needs a result.
Copied run evidence has no dependency on the store. No automatic pruning or
second cleanup command is introduced.

On Windows, existing recorded input paths may pass through links only when an
opened read handle supplies their final native path and the bytes hashed through
that same handle. Physical store-relative identities supply retention edges;
recorded spellings remain provenance/display identities. Resolved targets are
rechecked and pinned in plans/apply. Managed outputs, catalogs and deletion
ancestors still reject reparse points. Missing linked inputs and unsupported
host resolution remain explicit blockers, not assumed-distinct files.

Explicit application uses `gc --apply <full-plan> --exclusive true --output
<new-receipt>`. It never accepts a summary or overrides pins/grace. Application
is Windows-only: retained native directory handles deny ancestor
rename/replacement, and each directory is checked for reparse attributes through
its handle. Unsupported platforms fail explicitly rather than substituting
weaker path-only deletion. The caller must first stop all writers; the exclusive
assertion is a trust boundary, not authentication or automatic process discovery.
A sibling exclusive GC lease prevents competing applications.

The full plan includes observed filesystem metadata. Apply recomputes the whole
graph, compares snapshots, decision-document hashes, changed inputs and candidate
sets, and verifies candidate artifact/input bytes before deleting anything.
Deletion uses only the enumerated candidate files and nonrecursive empty-directory
removal, never a recursive delete or a rescan that would include new files.
Unknown scope still blocks all candidates; it cannot be ignored or narrowed away
to force collection. A new schema-4 `gc-apply-result` is reserved and flushed as
incomplete before mutation. Errors stop application, retain explicit partial
progress and return incomplete; interrupted final receipt writes can be
incomplete/malformed, never evidence of transactional completion. There is no
rollback, forced deletion, physical-space guarantee or inference of proof
acceptance. Catalog consumers themselves are never deletion candidates.

## Tool selection and test setup

Select by the obligation and evidence required, not by a backend hierarchy.
The [selection guide](REFERENCE.md#choosing-tools-and-checkers) covers useful cases
and limitations for the frontends, TLC, Apalache, Dafny and each P checker.
Parsing, sampled schedules, bounded safety, finite exhaustion, induction,
concrete oracle comparisons and log monitoring retain different claims.
Unsupported dependencies or incomplete searches do not justify substituting
another checker or weakening an acceptance requirement. Native test coverage
is stated separately from adapter availability.

Language expressiveness, checker guarantees and integrated profiles are separate
design dimensions. Dafny supports inductive concurrent-system safety arguments,
not just arithmetic; TLA+ supports deduction as well as explicit-state checking;
P supports deductive invariants as well as schedule exploration. Unsupported
upstream backends do not become evidence stages merely by being named here.
Keep a suitable existing model when another checker can discharge its obligation;
use a focused comparison before introducing a second specification.

For history-based safety, one-step preservation and induction establish what
legal abstract executions preserve. Showing that C# produces those legal steps
is a separate source-language bridge, not a consequence of a transition guard.
Unbounded finite histories do not imply arbitrary parameters or eventual
completion. Preserve synchronous reentry, shared storage, backpressure and
effect/settlement phases when choosing an event-driven abstraction; P's ordinary
nonblocking sends, for example, do not implement a blocking I/O contract.
Cross-backend results compose only through justified relations and compatible
assumptions, never merely through passing stages.

Production hashing streams original bytes without tool-sized allocations.
The console harness installs an internal, test-session lookup only for exact
canonical paths to its selected immutable tool distributions, pinned Java
files and deployed tool/Roslyn assemblies. It hashes them at startup and holds
read leases until teardown. Windows sharing denies writes/replacement; on
Unix a final byte recheck fails the suite if a writer ignored sharing locks.
No timestamp-only cache is used. The snapshot exists only under the temporary
test directory. Workflow child commands run through the test executable and
explicitly inherit that snapshot; ordinary CLI commands cannot enable it
through arguments or ambient environment. The production process/deadline
handling remains in use.

All other paths, including sources, approved configurations, generated files,
archived tool copies and mutation fixtures, are freshly hashed. Tool mutation
controls copy the selected binaries rather than change a leased installation.
Tests may share unchanged fixture setup and a completed bounded run for reader
controls, but parsing/checking processes remain isolated. Cache startup cost,
in-process hits and per-test/native-process durations expose setup versus
solver cost; the cache does not remove JVM startup or archive-copy costs.

## Authoritative frontends and paths

Integrated inspection may select only TLA+ targets, without initializing a
Dafny frontend or fabricating a proof binding. Its TLA+ native inventory and
formal-owned source attachments are checked against archived model/source bytes
and compiler references. Native declaration extents are recorded frontend
evidence, not a second model parser or authenticated proof of frontend behavior.
Verification/oracle commands still require selected Dafny bindings. An
inspection cannot claim proof, audit or execution outcomes, and neither an empty
manifest nor missing selected attachments can produce ready evidence.

TLA+ parsing uses SANY, not a local interpreter or replacement parser. One typed
bridge response supplies endpoints, dependencies, declared variables and operator
arities from the same SANY pass; metadata does not start a second JVM or repeat
parsing. The bridge compiles one adapter and creates fresh processes
to isolate upstream static state and cleans its own temporary compiler outputs.
SANY/PlusCal compilation and execution, TLC stages and trace matching share the
repository's `java-toolchain.json` pin through `Common/JavaToolchain.cs`.
Explicit setup verifies the Temurin JDK 25.0.4.1+1 archive for Windows/Linux x64
and installs it in the platform-specific ignored cache; analysis never installs
Java or falls back to PATH.
An absolute `TLALINK_JAVA_HOME` can relocate the same pinned distribution.
Release/launcher hashes are checked at selection and included in evidence;
this does not attest every installed runtime file. Native P manifests retain
their separately explicit Java dependency pins.
`Common/FilePaths.cs` normalizes either input separator into canonical absolute
native paths. Path comparison is ordinal case-insensitive on Windows and ordinal
on Linux. Foreign Windows drive/UNC roots are rejected for local resolution;
historical absolute evidence keys remain recognizable for archive validation
without pretending they are currently applicable on another host.
Canonical paths do not establish physical file identity across links.
JAR/adapter/tool binaries are pinned; local imports and standard-library contents
remain fingerprinted. Imported annotations require explicit binding scope.
PlusCal freshness regenerates the upstream translation in memory, never trusting
checksums alone and never editing the module.

## Complementary Dafny evidence

All maintained public JSON uses schema 4 with a document-kind discriminator.
Older versions are rejected, with no compatibility branches or implicit
upgrades. Historical evidence is not rewritten. The `@link` source grammar
is independent of JSON versioning. Integrated commands use an external strict
binding manifest and an independent evidence packet. This keeps source parsing, file hashing, compiler
context and TLA review shared without making model-language semantics generic.
No custom Dafny expression parser, interpreter or C#-to-Dafny translator exists.

The bridge is compiled locally against the explicitly selected Dafny 4.11.0
distribution and runs in a fresh process. Its own resolver supplies qualified
declarations, locations, kinds, ghost/static/body information and formal types.
All local .dfy includes are pinned, including declaration-free include files.
Discovery precedes a second resolution pass under those pins; closure changes
and changed bytes invalidate the run. Verification includes dependencies.
Importantly, native `audit` must receive the full closure as explicit roots:
its default traversal does not audit assumptions in merely included files.
Precompiled .doo and nonlocal include dependencies are not accepted.

Executable bindings use verified, generated Dafny case wrappers rather than
handwriting the specification in C#. Each wrapper makes one concrete call.
Native verification establishes its call preconditions; native translation
produces the executable oracle and runtime. A separately generated harness
compares the oracle outputs with an explicit C# adapter. Supported int/bool
types and value/out modes are checked against both resolved signatures.
Single-output Dafny methods compile to C# return values; multiple outputs
compile to out parameters. The adapter contract remains uniform.

The original C# syntax trees, original reference set, generated oracle/runtime
and harness are emitted together through Roslyn under the analyzed parse/
nullable context. There is no product MSBuild evaluation or hidden generated
Compile item. Exact original/generated input and reference hashes, compiler
context, loaded entry binary and every expected case ID are checked/recorded.
Mathematical-integer outputs are compared without narrowing to Int32. Explicit
nonframework reference identities are available to the runtime resolver.

This is still a trusted test adapter/host boundary. A stateful adapter can set
up and call a real instance, but its abstraction, environment and cleanup are
review obligations. Automatic exception equivalence, heap/side-effect equality,
async linearizability and general C# refinement are not established. Unexecuted
bindings remain visible. Zero cases cannot yield conformance.

Cross-model relations explicitly reference real TLA+ source links and Dafny
bindings and retain their assumptions and obligations. They never acquire a
"proved" status. An accepted-unit credit return, for example, does not silently
cover rejected counts, publication races or shutdown. Native proof success and
TLC success alone cannot establish a common abstraction or compose their claims.

Every run keeps exclusive outputs, subprocess invocations/logs, tool bytes,
source/reference bytes and generated artifacts under content-addressed pins.
Maintained-input baseline drift is separate from per-run generated outputs.
The reader checks semantic consistency and archive consistency independently
of optional current source/tool applicability. Only project acceptance evaluates
the declared requirements and reviews.

## Binding versus execution

Keys are `(model, kind, stable ID)`. The nearest annotated C# type supplies the
namespace. One annotated TLA+ module supplies one namespace. State binds one
field to an observation operator; a step binds a source statement to an operator
or real explicit PlusCal label. Synthetic labels are excluded. The corresponding
generated SANY operator supplies process-label arity when available.

Roslyn resolves actual field symbols, including generic original definitions;
unrelated same-named members do not become interference. Out-of-step writes
include adjacent statements, tuple assignments and ref escapes. This is still
bounded supplied-source coverage, not a proof about external code/reflection.
Syntax errors fail structurally; missing compilation context is explicitly
incomplete. Review-only steps remain useful without executable metadata.

Generation supports expression statements directly in blocks/switch sections.
It validates all rewrites with the supplied compilation before writing output.
No arbitrary getter/call/indexer is evaluated for capture. Primitive fields are
read under one actually held readonly reference-field lock. Mutable identity
fields need an explicit held-guard claim. This cannot establish that all writers
use the guard; reviewers retain that obligation.

Invoke captures precede the source/model action; commit/complete follow success.
Selected expression-statement faults record and rethrow the original exception.
Selected synchronous reference IDisposable using lifetimes are lowered to
single acquisition and explicit try/finally disposal with interface dispatch.
Null and failed acquisitions do not invent cleanup; nested declarations close
in reverse order, including across awaits and exceptional exits. Cleanup means
Dispose returned; a disposer fault is recorded separately and rethrown, not
reclassified as release success. Unsupported resource conversions, await-using,
value/pattern disposal, multiple resources and held source locks block generation.
Rewrites are compiled before publication; this is selected execution evidence,
not a general source-language semantics proof. Scheduling callbacks run outside the recorder's internal
lock and cannot be generated inside source locks. Instrumentation necessarily
perturbs scheduling and allocations; it observes test executions, not untouched
production execution.

## Execution receipt

An injected MSBuild target hashes the actual Compile/ReferencePath items before
CoreCompile and the target binary after Build. The runner verifies generated
sources participate exactly, checks target/language/nullable/defines against
the standalone Roslyn context, hashes inputs again after execution, and matches
the entry assembly reported by the running capture. Actual reference assemblies
and helper/entry-point sources are recorded, not silently assumed identical to
the analysis runtime references.

This is provenance from trusted tooling/projects. It is not remote attestation,
a proof of the compiler, a full native/OS closure or an adversarially secure
build sandbox. No code or credentials are sent to an external service.

## Causal trace matching

For events `1..N`, the wrapper adds a `seen` set to the base model variables.

1. Start from the selected base Init with `seen = {}`.
2. An event may advance only when all recorded predecessors are in `seen`.
3. A transition applies its mapped model action **and** base Next, checks typed
   pre/post observations according to point, and adds that event to `seen`.
4. A stutter leaves all base variables unchanged and adds the event to `seen`.
5. Internal base Next steps are allowed only through explicitly annotated,
   justified `visibility=hidden` actions. Hidden action arguments range over
   the recorded actors/operations; this is a finite-domain limitation.

The state trajectory persists across every event. Independently reachable
per-event observations do not suffice. Recorded operation, physical source-guard
and managed-thread edges are checked for internal consistency. Event numbers
cannot replace those causal relations. One observed state/connection cannot
silently switch guard identities within an entity. Explicit scalar entities
index per-lane observations and operation identity without conflating separate
guarded objects. Manual captures can supply extra causal IDs and explicit
handoff tokens.
Automatic capture does not infer every Task join/channel/handoff edge; the
interpretation is conditional on the captured/reviewed causal coverage.

`TLNotMatched == Cardinality(seen) < N` is a deliberately searched invariant.
Its violation is a witness that all events match one execution/linearization.
Successful finite exhaustion without violation is rejection, subject to TLC's
64-bit fingerprint omission risk. An error, timeout, unbounded hidden search or
unsupported configuration is incomplete. A matching finite prefix makes no
fairness/liveness/general-refinement claim.

Wrapper names are tool-reserved. Single-root declared variables, scalar
observations, zero/one/two-argument actions, one connection, bounded trace size
and conservative single-line configurations define the supported trace scope.
Do not silently extend a graph restriction or strip unsupported syntax.

## Project orchestration and acceptance

User-authored projects may compose explicit code-adjacent `project-component`
documents and shared input-set/execution-profile documents. One typed loader
resolves paths against their declaring files, validates import identities and
profile references, and produces the same normalized `AnalysisProject` used by
inline projects. Scenario membership is explicit; no filesystem discovery,
inheritance or backend semantics are introduced by composition.

The loader retains original-byte authoring fingerprints and stage origins outside
the serialized normalized project. Preflight/run pin those exact bytes. Each run
stores a `project-expansion` snapshot; acceptance independently reconstructs it
through archived authoring files rather than trusting the saved expansion.
Review-root retention uses the same loader through its guarded scan reader.
Expansion requires no native checker and does not establish readiness or acceptance.
Editor schemas are generated from the typed contracts, not separately maintained
validation rules or an alternative project language.

Projects declare stable IDs, pinned tools, an explicit supported compiler
profile, dependency-ordered stages and review obligations. A separate policy
declares expected outcomes, diagnostic-specific rejection controls, required
bindings/cases and reviewed assumptions. Execution never weakens the policy.
Preflight makes supported capability limits explicit but does not claim native
proof/signature readiness. Low-level commands remain directly usable.
Optional `check_obligations` map declared safety/deadlock/progress obligations
to positive acceptance requirements in the same scenario. One shared coverage
implementation feeds preflight and acceptance. Empty or backend-incompatible
mappings remain missing and prevent a new run, not silently successful defaults.
Coverage mappings support TLC and Apalache's distinct capabilities; they neither
invent temporal requirements for safety-only projects nor interpret TLC
configuration semantics. Mapped checks are a plan, not evidence or a theorem.

Each stage keeps its native evidence meaning. Native TLC runs use a fresh JVM,
validated worker/heap budgets and the exact pinned configuration; process deadlines
are incomplete. A completed native deadlock (`TLC2114`) is a rejection and may
satisfy only a requirement selecting that rejection/diagnostic, not a positive
safety obligation. TLC diagnostics surface bounded native error bodies and
nested exception locations; full logs remain archived and classification still
uses native diagnostic IDs. Oracle/trace runs retain actual compiler/binary receipts.
No generic shell/plugin runner, replacement model interpreter or automatic
source translation is introduced.

The declared TLC result store is the single reuse mechanism for analysis
evidence. A completed exhaustive TLC outcome is a function of its model closure,
configuration, tools, fingerprint function and adapter semantics, not of the
workers, heap or deadline that let it finish. The key therefore covers exactly
those answer-determining bytes, and a match reuses the same native evidence
rather than inferring a new answer. Reused entries are copied into each run and
independently revalidated by acceptance against the current declaration and the
run's recorded inputs. Runs stay self-contained, and the store is a disposable
cache, not a retention root or acceptance input. Only completed TLC outcomes are
stored. Incomplete searches, trace matching, regressions and other backends
always execute, and the recheck planner remains whole-run impact reporting,
not a reuse decision. The adapter version, not the TlaLink binary hash, scopes
entries, so it must change whenever TLC invocation or result interpretation
changes. Requiring passes under several fingerprint functions reduces, but does
not eliminate, fingerprint collision risk.
Stored-key input lookup uses the host filepath comparer for absolute paths and
ordinal comparison for named metadata inputs, rejecting aliased path keys.

Run metadata separates execution completion from stage outcomes and acceptance.
Acceptance rechecks exact declared stages, semantic result consistency,
artifacts, archived bytes, current inputs and required review dispositions.
Artifacts are run-relative; source paths inside a relocated project are mapped
relative to its recorded root. External tool/reference paths remain explicit.

Review-only inputs are dependencies of review decisions, not native execution.
New runs do not add required review inputs to their execution fingerprints.
For a completed run with broad input pins, acceptance can classify an input as
review-only only when a required review explicitly declares it and validated
stage evidence establishes the execution closure. Authoring documents, compiler
references, stage declarations, primitive inputs and backend fingerprints
remain execution dependencies; execution wins when roles overlap. Stored TLC
keys supply its complete execution inputs. Missing, inconsistent or unknown
closures keep current-byte checks conservative. Every original archived input
is still checked, and `changed_review_inputs` exposes exempted current-file
drift without renewing any review.

Project/policy authoring is compared semantically before review-only drift is
exempted. Acceptance independently reconstructs the archived project and
validates its saved expansion, root hash and archived policy hash. Typed
projections retain the run's selected normalized scenario and check obligations,
along with every shared execution setting except review obligations,
review-directory selection and policy-document location. Every requirement
field for that scenario except its review references remains in the
checker-expectation projection. This is the single applicability convention:
adding, changing or removing another scenario does not invalidate this run,
because it did not execute that scenario. Shared compiler/tool/store settings
and selected stages, dependencies, budgets and coverage remain conservative.
New fields are retained by those record projections and unknown JSON fields
fail boundary decoding; there is no DOM field-stripping allowlist. Ordering
and path spellings within the selected projections remain significant.

The `scenario-equivalent` policy status distinguishes unrelated-scenario
changes from `review-only` changes. It grants no outcome or approval for the
other scenario and does not exempt any file actually consumed by execution.
Every imported authoring file, including unselected components, remains part
of archive integrity validation.

Only equivalent execution and checker projections permit automatic current-policy
reassessment in the existing accept/explain/report flow. The resulting typed
policy comparison links recorded/current project, policy and authoring hashes,
compatibility judgments and changed areas. Native stage/compiler/primitive input
roles override this exemption, including when a stage consumed authoring bytes.
Incomplete evidence or an unknown execution closure cannot turn a changed
project into current execution. All original archived inputs and artifacts are
still checked; approvals are never inherited from different review identities
or origins. Current policy authorship remains trusted, not authenticated.

This reassesses existing provenance, writes only new acceptance/report outputs,
and does not record a new execution or introduce a backend cache. Incompatible
execution/requirement changes remain stale and require appropriate fresh
evidence; pending or stale current reviews remain separate acceptance blockers.

Review decisions are append-only sidecar records, never edits to pinned run
inputs. They pin the claim/assumptions, explicit source inputs and supporting
evidence. Claim or input drift invalidates prior review. The newest decision
is authoritative; acceptance reports retain decisions used. These are trusted
review assertions, not authentication or composed refinement proofs. The
configured review directory is therefore inside the project trust boundary:
hostile-pull-request CI must obtain authenticated approval from a protected
external gate rather than treating repository-controlled decisions as reviewer
authentication.

New review decisions serialize evidence and fingerprint keys relative to their
declaring project. Readers resolve recorded spellings to native identities and
reject aliased fingerprint keys; original absolute records are not rewritten.
Cross-root paths that cannot be represented relatively fail before a decision
is written. Regression file arguments use explicit `path_arguments` indices,
not guessed path-looking strings; loading and independent reads use one resolver.
