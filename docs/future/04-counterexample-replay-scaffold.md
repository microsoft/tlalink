# 04: Counterexample-to-C# replay scaffold (Microsoft Coyote bridge)

Status: **Proposed (not implemented)**.  
Backends: **TLA+/TLC, Lean 4/Veil, P/PChecker** (consumes Workstream 01's `CounterexampleDigest`).  
Target modules: `Common` (plus CLI command); optional external dependency on Microsoft Coyote in the *generated* test project only.

## 1. Research alignment & future-proofing

- **Specular** ([arXiv:2607.25333](https://arxiv.org/abs/2607.25333)) demonstrates that the highest-impact step for practicing engineers is bridging an abstract model-checking violation back to a **concrete, executable failure reproduction** in real code.
- **Microsoft Coyote** (`Microsoft.Coyote.SystematicTesting`, evolved from P#) is the mature .NET ecosystem tool for deterministic concurrency testing and schedule replay:
  - `Configuration` + `TestingEngine.Create(configuration)` run controlled interleavings over standard .NET `Task`/`Thread`/`Monitor` code (via rewriting or runtime hooks).
  - When a bug is found, Coyote emits a text log and a `.schedule` file that replays deterministically via:
    ```powershell
    coyote replay YourTestProject.dll path/to/bug_trace.schedule -m YourNamespace.YourClass.YourTest
    ```
- **Future-proofing choice:** Do **not** build a custom .NET scheduler or bundle Coyote into TlaLink's core runtime. Emit a **schema-4 `replay-plan.json` + starter xUnit/Coyote C# test scaffold** into a new output directory. Both human engineers and coding agents can complete the concrete inputs/assertions and run Coyote (or standard xUnit) cleanly.

## 2. Problem today

When TLC, Veil, or PChecker finds a counterexample, TlaLink surfaces the native trace (and, with Workstream 01, a `CounterexampleDigest`). Translating that abstract interleaving into a runnable C# regression test is still entirely manual—slowing triage and forcing engineers to interpret formal specs.

## 3. Contract design

### CLI surface
- `counterexample scaffold --run <archived-run-dir> --out <new-output-dir> [--runner coyote|xunit]` (default: `coyote`).
- Requires an archived run whose `CounterexampleDigest` has `kind` in `safety | deadlock | assertion | liveness` and `digest_status != "incomplete"` (passing, incomplete, or damaged runs fail cleanly with an explicit error).
- Always writes to a **new** output directory; never modifies product code or archived evidence.

### Generated artifacts
1. **`replay-plan.json` (schema 4):**
   - `source_run_pin`: archived run fingerprint and digest provenance (`backend`, `property_name`, `kind`).
   - `runner`: `"coyote" | "xunit"`.
   - `steps`: ordered list copied from `CounterexampleDigest`, each annotated with:
     - `index`, `native_action`, `binding_ids`, `source_symbols`,
     - `classification`: `"linked-code" | "environment-placeholder" | "initial"`,
     - `deltas` (canonical scalar hints),
     - `todo_reasons`: explicit list of what cannot be synthesized automatically (e.g., `"constructor arguments"`, `"environment callback timing"`, `"liveness fairness witness"`).
   - `omitted_steps`: preserved from digest.
2. **`ReplayTests.cs`:**
   - Clean, compilable C# test stub referencing the project's exact Roslyn symbol names inside comments/arrange blocks.
   - For `--runner coyote`: includes `Configuration.Create()` / `TestingEngine.Create(...)` boilerplate with a comment showing the `coyote replay` command for deterministic debugging once a `.schedule` file is captured.
   - For unlinked environment steps: emits explicit placeholder comments rather than silently dropping the step.
3. **`Replay.csproj` (optional template):**
   - References the target .NET 10 test conventions with a commented/pinned `Microsoft.Coyote` package placeholder (no implicit NuGet downloads or tool installs performed by TlaLink).

## 4. Evidence & soundness boundary

- A generated scaffold is a **reproduction aid, not evidence**:
  - Generating a scaffold does not confirm the bug exists in C#.
  - A passing stub does not prove the bug is absent in C#.
  - Only an actually executed test run producing a concrete failure trace (and archived `.schedule`/log separately) establishes reproduction.
- Liveness lassos (`cycle_start_step != null`) generate an explicit warning that finite unit tests cannot prove general starvation/liveness absence; they can only reproduce bounded stalls or deadlock symptoms.

## 5. Controls & acceptance criteria

- Positive (TLC safety race): synthetic linked counterexample produces valid `replay-plan.json` and syntactically valid `ReplayTests.cs` referencing exact Roslyn symbols.
- Positive (unlinked environment step): appears explicitly with `classification = "environment-placeholder"` and a `todo_reasons` entry.
- Guard (passing run / incomplete digest / damaged archive): command exits non-zero with a clear diagnostic and creates no partial output directory.
- Guard (existing output directory): command refuses to overwrite an existing `--out` directory.

## 6. Non-goals

- Bundling `Microsoft.Coyote` binaries inside the TlaLink tool package.
- Automatically executing arbitrary generated C# tests or installing NuGet packages during `counterexample scaffold`.
- Synthesizing full data-flow inputs, mock networks, or arbitrary object graphs automatically (left to the user or external coding agent).
