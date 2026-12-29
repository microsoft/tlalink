# Two compiled clients, one permit

What happens to a waiting client when the holder's read throws? This standalone
example runs the Release CIL of [Client.Run](Client.cs) twice, with IDs 1 and 2.
LeanCIL controls the caller's instructions, including the `finally`. TlaLink's
[counting resource](../../src/tlalink/Veil/Primitives/TlaLinkCountingResource.lean)
controls who can proceed.

## Run

Use PowerShell 7, Git, the .NET 11.0.100 SDK feature band and Lean/Lake 4.35.0
on `PATH`. From the TlaLink root, use a fresh output directory and a trusted
checkout of the upstream revision that merged resumable imports:

```powershell
git clone https://github.com/NethermindEth/LeanCIL.git .tools/LeanCIL-demo
git -C .tools/LeanCIL-demo checkout --detach 313686f91f31d2e9e5425c3b5d856d1fae7c8c15
Push-Location .tools/LeanCIL-demo
try { dotnet build Extractor -c Release } finally { Pop-Location }
./examples/ResumableImports/Run.ps1 -LeanCilRoot .tools/LeanCIL-demo -Output .tools/counting-run
```

The first run builds the framework and can take tens of minutes. The script
publishes a verified [port contract](Port/PortContract.lean), extracts and rechecks
both client assemblies with that import, and compiles each proof against its own
generated `Extracted.program` and `Extracted.imports`. No generated CIL is checked in.

## What the kernel checks

1. Client 1 acquires the permit and stops at its read. Client 2 requests the same
   permit. It queues once, cannot resume and cannot register a second time.
2. The driver supplies either `42` or an invalid-operation exception to the first
   read. It requires an actual `Release` request from client 1 before updating
   the model. The permit goes directly to client 2, with none available to others.
3. Client 2 resumes the saved acquisition, reads and releases. Each invocation
   must return `42` or propagate the injected fault at the original read site.
   [Cleanup.lean](Cleanup.lean) checks the exact initial resource state is restored
   for all four combinations of read outcomes.
4. [MissingRelease.cs](MissingRelease.cs) omits only the release. The unchanged
   cleanup theorem must fail in all four cases. [Leak.lean](Leak.lean) separately
   proves that the holder completes without releasing and the waiter stays blocked.
   A build failure or failed extraction is not a successful negative control.

Inspect `Good/cil/Cleanup.log`, `Broken/cil/Leak.log` and the expected rejection
in `Broken/cil/Cleanup.log` under the output directory. Only the successful
proofs are evidence. Each assembly has its own extraction identity and source copy.

## Scope

[Scenario.lean](Scenario.lean) checks the imported slot, operation and client ID
at each request. The [port](Port/Port.cs) is an ordinary identity function used
to establish a real static import. The responses are supplied by the scenario,
not by that function. They are not claimed to satisfy its contract.

Veil uses Lean 4.36 and this LeanCIL revision uses 4.35. [Check.ps1](Check.ps1)
checks the primitive's header, removes only the Veil-specific module setup and
registration, and compiles the same state and operation definitions with Lean
4.35. It does not load Veil or run an SMT solver.

This is one schedule with separate caller memories, capacity one and fuel 32 per
invocation. It does not verify a CLR semaphore, arbitrary interleavings, shared
heap interference, fairness or liveness. It is not a TlaLink acceptance result
and does not change the installed adapter's toolchain or theorem requirements.
