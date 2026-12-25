# 06: LeanCIL evidence adapter

Status: **Implemented for explicitly selected sequential contracts**.
The [current command/config reference](../../REFERENCE.md#leancil-compiled-method-proofs)
is authoritative. The pinned current LeanCIL revision requires **net11.0 Release**
inputs and Lean 4.35.0, rather than the original .NET 10 profile below.
Native contracts additionally require independent implementation and interface pins.
Monitor ownership and lock-aware composition remain outside this adapter.

The sections below retain the original design proposal and its acceptance goals.
The implementation uses LeanCIL's native certificate audit plus a pinned theorem
bridge; receipts follow TlaLink's shared input/artifact evidence contracts.
Backends: **LeanCIL (compiled .NET 10 CIL bytecode verified in Lean 4)** — complementary leaf-level evidence alongside TlaLink's concurrency/protocol backends (`Tla`/`Tlc`/`Apalache`/`Veil`/`Dafny`/`PLang`).  
Target modules: `LeanCil` (new directory under `src/tlalink/LeanCil/`), `Common`, `schemas/project.schema.json`.

## 1. Research alignment & complementarity

**[LeanCIL](https://github.com/NethermindEth/LeanCIL)** (Nethermind) is an open-source formal verification framework in **Lean 4** that proves functional correctness and memory safety directly against compiled **.NET 10 Common Intermediate Language (CIL)** bytecode emitted by Roslyn/F#.

LeanCIL and TlaLink cover **opposite, non-competing layers of the same .NET 10 + Lean 4 stack**:

- **LeanCIL owns the low-level sequential leaf layer:** integer arithmetic (exact overflow and divide-by-zero faults), explicit/sequential structs, enums, `ValueTuple`, `Span<T>`/`ReadOnlySpan<T>`, slicing, arrays, `stackalloc`, unsafe pointers with checked provenance, generic instantiations per concrete type argument, tail calls, and selected SIMD intrinsics (`Vector128/256/512`, SSE, AVX2, AVX-512).
- **LeanCIL explicitly excludes:** class instances / heap OOP / virtual dispatch on classes, floating-point types, `try`/`catch`/`finally`, ordinary recursion, and concurrency/`async`/`await`.
- **TlaLink owns the upper layer:** classes, fields, locks, `async/await`, cancellation, `try/finally` disposal/fault paths, synchronization primitives and regions, protocol model checking, trace validation, and day-2 evidence staleness tracking.

### Method-and-closure extraction (not whole-DLL)

From LeanCIL's CLI and architecture (`docs/CLI.md`, `docs/ARCHITECTURE.md`):
- `leancil extract` takes a compiled `.dll` and an entry method (**method zero**), then extracts only its **reachable managed callees** in dependency order into `Extracted.lean` and an identity/closure manifest (`closure`, `libraryKey`, `libraryModules`).
- External library boundaries are scoped explicitly via:
  - `--reference <Lib.dll>`: referenced assemblies for resolving callees;
  - `--import <Lib.leancil.contracts>`: pre-verified contract sidecars instead of re-extracting library implementations;
  - `--import-implementation` / `--import-sha256`: pinned transitive implementation closures for reproducible verification graphs.
- `leancil blockers` accepts the same arguments and walks call chains down to individual instruction sites, reporting unsupported constructs without building full artifacts.

Because extraction is **per entry method + reachable closure**, a single pure helper can be verified even when the rest of the assembly contains classes, `async/await`, `try/finally`, or recursion.

## 2. Repository layout

Mirror existing backend folders (`Veil/`, `Dafny/`, `PLang/`, `Tlc/`):

```text
src/tlalink/LeanCil/
  LeanCilBackend.cs          # Orchestrates blockers -> extract -> verify -> axiom audit
  LeanCilContracts.cs        # Typed records (stage config, closure manifest, receipt)
  LeanCilAxiomAudit.cs       # Enforces allowed Lean axioms + theorem binding
  LeanCilArchiveReader.cs    # Independent read-only verification of archived receipts
  LeanCilBridge.lean         # Pinned Lean helper emitting theorem/axiom audit JSON
```

- Shared workflow and result contracts stay in `Common` (`ProjectContracts.cs`, `ProjectWorkflow.cs`, `WorkflowResults.cs`).
- Add stage kind `"leancil-verify"` to [project.schema.json](../../schemas/project.schema.json) alongside `"dafny-verify"` and `"veil-inductive"`.
- Add an explicit `leancil` entry to `native-toolchain.json`. Provisioning is explicit setup only; analysis commands never install tools.

## 3. Linking C# source, compiled CIL, and Lean proof

Use existing **proof-owned `@link` v4** annotations so C# source stays free of binding comments:

```lean
/- @link {
  "bind": [{
    "id": "codec::checked_add",
    "source": {
      "symbol": "M:Codec.Math.AddChecked(System.UInt64,System.UInt64)"
    }
  }]
} -/
theorem add_checked_spec : ... := by
  ...
```

- **No name inference:** every entry requires both a Roslyn declaration ID (`M:...`) resolved from the C# source compilation and an exact LeanCIL `cil_signature` (plus explicit concrete `type_arguments` for generic methods/structs).
- Preflight rejects missing, duplicate, or signature-mismatched endpoints.

## 4. Stage configuration (schema 4)

```json
{
  "name": "codec-add-leancil",
  "kind": "leancil-verify",
  "assembly": "src/Codec/bin/Release/net10.0/Codec.dll",
  "configuration": "Release",
  "references": [
    "src/Codec/bin/Release/net10.0/SharedPrimitives.dll"
  ],
  "contract_imports": [
    {
      "path": "contracts/SharedPrimitives.leancil.contracts",
      "sha256": "..."
    }
  ],
  "correspondence_scope": "codec-scope.json",
  "methods": [
    {
      "binding": "codec::checked_add",
      "cil_signature": "Codec.Math::AddChecked(ulong,ulong)",
      "type_arguments": [],
      "proof": "proofs/AddChecked.lean",
      "theorem": "add_checked_spec",
      "imports": ["proofs/Common.lean"]
    }
  ],
  "timeout_seconds": 120
}
```

## 5. Execution pipeline

```mermaid
flowchart LR
    A["Preflight\n(Roslyn + pins)"] --> B["leancil blockers\n(call-chain check)"]
    B --> C{"Unsupported\nCIL blocker?"}
    C -- Yes --> I["Outcome: incomplete\n(instruction site + call chain)"]
    C -- No --> D["leancil extract\n(method zero + closure)"]
    D --> E["leancil verify\n+ axiom audit"]
    E --> F{"Proof OK &\nallowed axioms?"}
    F -- Yes --> P["Outcome: passed\n(pinned receipt)"]
    F -- No --> X["Outcome: failed\n(diagnostic log)"]
```

1. **Preflight (no proof execution):**
   - Resolve every `binding` in Roslyn under the project compiler profile.
   - Hash `assembly`, every `--reference` assembly, every `contract_imports` sidecar (verifying declared `sha256`), `proof`, declared Lean `imports`, `correspondence_scope`, and Lean/LeanCIL tool fingerprints.
2. **Blocker check (`leancil blockers`):**
   - Run with the exact `assembly`, `references`, and `contract_imports` flags in a fresh working directory.
   - If any entry or reachable callee hits an unsupported construct, record the exact instruction-site diagnostic and call chain and classify the stage as **`incomplete`** (never `failed` and never skipped silently).
3. **Extract (`leancil extract`):**
   - Extract method zero and its reachable managed callees in dependency order into a fresh staging directory.
   - Archive `Extracted.lean` and the closure/identity manifest (`closure`, `libraryKey`, `libraryModules`) alongside the run receipt so an independent reader can inspect *exactly* what was proved.
4. **Verify + Axiom audit (`leancil verify`):**
   - Run Lean verification against the archived/staged artifact using the pinned Lean 4 / LeanCIL toolchain.
   - Enforce Veil's existing **axiom allowlist** from [DESIGN.md](../../DESIGN.md): only `propext`, `Classical.choice`, and `Quot.sound` are permitted. Any `sorryAx` or custom axiom fails the stage.
   - Confirm the audited theorem name matches `theorem` and references the extracted artifact (preventing a proof file from silently proving an unrelated trivial lemma).

## 6. Typed receipt (`leancil-result`, schema 4)

```json
{
  "schema_version": 4,
  "kind": "leancil-result",
  "status": "passed",
  "tool_fingerprint": { "leancil": "sha256:...", "lean": "4.x.x" },
  "assembly_pin": { "path": ".../Codec.dll", "sha256": "..." },
  "reference_pins": [
    { "path": ".../SharedPrimitives.dll", "sha256": "..." }
  ],
  "contract_import_pins": [
    { "path": ".../SharedPrimitives.leancil.contracts", "sha256": "..." }
  ],
  "methods": [
    {
      "binding_id": "codec::checked_add",
      "roslyn_symbol": "M:Codec.Math.AddChecked(System.UInt64,System.UInt64)",
      "cil_signature": "Codec.Math::AddChecked(ulong,ulong)",
      "type_arguments": [],
      "closure_sha256": "...",
      "extracted_lean_sha256": "...",
      "library_key": "...",
      "library_modules": [],
      "proof_sha256": "...",
      "theorem": "add_checked_spec",
      "axioms": ["propext", "Classical.choice", "Quot.sound"],
      "status": "passed",
      "incomplete_reason": null,
      "blockers": [],
      "elapsed_ms": 1840
    }
  ]
}
```

## 7. Outcome taxonomy & independent archive reader

| Condition | Stage outcome | Notes |
|---|---|---|
| All entries pass blockers, extract, verify, theorem binding, and axiom allowlist | `passed` | Conditional on declared theorem statement, imported contracts, and CLR/JIT trust boundary |
| Lean typecheck/proof error, wrong theorem target, or forbidden axiom (`sorryAx`, custom) | `failed` | Proof defect, not incomplete |
| Unsupported CIL blocker, missing `leancil`/Lean tool, timeout, or unparseable output | `incomplete` | Exact native diagnostic and call chain preserved |

**`LeanCilArchiveReader.cs`** validates archived runs without rerunning Lean or LeanCIL:
- Verifies `assembly_pin`, `reference_pins`, `contract_import_pins`, `closure_sha256`, `extracted_lean_sha256`, `proof_sha256`, declared Lean imports, and `tool_fingerprint`.
- Re-checks the recorded axiom list against the allowlist.
- Resolves archived `@link` Roslyn selectors.
- Marks the run stale when C# source, compiler context, any input `.dll`, any imported contract sidecar, the proof file, or pinned Lean/LeanCIL versions change.

## 8. Integration with existing TlaLink features

- **Primitive / helper support:** A `custom` primitive manifest (for a `pure`, `non-blocking` leaf helper such as a parser, codec, or arithmetic kernel) can cite an accepted `leancil-verify` stage as machine-checked support—stronger than manual inspection or a separate Dafny oracle that does not verify emitted CIL.
- **Report presentation:** `campaign report` surfaces LeanCIL claims with their exact boundary: *"compiled Release CIL method and reachable closure satisfy Lean theorem `<name>` under allowed axioms; does not prove caller concurrency, JIT/CPU behavior, or unverified callers."*

## 9. Controls & acceptance criteria

- **Positive:** Pure C# arithmetic/`Span<T>` method (with one pure helper callee) compiled in Release mode, valid proof, allowed axioms → `passed`, with both methods recorded in the closure manifest.
- **Negative (proof defect):** Mutated theorem or `sorry` → `failed`.
- **Negative (stale binary):** Recompiled `.dll` with a changed callee body (same signature) → `accept` flags stale/inapplicable.
- **Negative (wrong import hash):** Tampered `contract_imports` `sha256` → fails preflight/archive check.
- **Incomplete (unsupported CIL callee):** Entry calls a helper containing a class allocation or `try/finally` → `leancil blockers` returns `incomplete` with the exact callee instruction site.
- **Incomplete (missing tool):** Missing `leancil` binary → `incomplete` (never installs automatically).

## 10. Non-goals

- Whole-DLL verification or auto-translating OOP/async C# into LeanCIL.
- Bundling LeanCIL binaries inside the TlaLink .NET tool package (explicit pinned setup only).
- Treating a LeanCIL leaf proof as a proof of caller concurrency, deadlock freedom, or liveness.
- Auto-generating LeanCIL proofs inside TlaLink (external coding agents author proofs; TlaLink orchestrates, audits, and pins evidence).
