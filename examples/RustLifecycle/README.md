# Rust lifecycle trace

This independently synthetic example exercises TlaLink's first Rust support:
an explicit, dependency-free Cargo binary emits a finite single-thread trace,
and the ordinary TLC matcher checks it against model-owned `@link` events.
TlaLink remains a C#/.NET tool. Its separately built
[semantic source bridge](../../tests/TlaLink.Tests/Fixtures/RustSource/README.md)
supports selected source-navigation capabilities. Model-owned Rust declaration
links and richer typed/causal captures are demonstrated by the
[structured fixture](../../tests/TlaLink.Tests/Fixtures/RustStructured/README.md).
Automatic instrumentation, Loom/Shuttle and general Rust source obligations are
not implemented.

## Setup and run

Provision Rust separately at the version in `native-toolchain.json`, the pinned
.NET SDK, and the existing TLC/JDK toolchain. Select actual toolchain executables,
not rustup or other launcher proxies. On Windows, run from a Visual Studio x64
developer shell so Cargo can use the system linker. Analysis never installs tools.

Create a fresh copy with local executable-byte pins:

```powershell
.\examples\RustLifecycle\Initialize.ps1 -Output .\Results\rust-example `
  -Cargo <actual-cargo-executable> -Rustc <actual-rustc-executable> `
  -Jar .\.tools\tla\v1.8.0\tla2tools.jar

.\TlaLink.ps1 project check --project .\Results\rust-example\tlalink.project.json
.\TlaLink.ps1 project run --project .\Results\rust-example\tlalink.project.json `
  --scenario valid --output .\Results\rust-valid
.\TlaLink.ps1 project run --project .\Results\rust-example\tlalink.project.json `
  --scenario leak --output .\Results\rust-leak
.\TlaLink.ps1 rust read --result .\Results\rust-valid\trace\engine\result.json --current true
```

The valid run has acquire/release/finish events. The `--leak` control omits
release and still finishes; Cargo and the executable succeed, but TLC rejects
the trace with `TL511`. A build failure or timeout cannot satisfy that control.

Inspect the source/capture/model correspondence and record an agent-origin
`manual-correspondence` review through `project review`; then run `project accept`
for each output. Initialization and a matching trace do not grant that review.
The root's `compiler` profile describes the C# tool's existing project contract;
Rust stages do not use it. Their own toolchain/build context is in the execution
receipt.

## Evidence

`rust check --config <rust-trace.json> --jar <jar> --output <new-directory>`
is the standalone equivalent. Results retain Cargo metadata/build logs, the
compiler-confirmed source list, compiler/runtime library pins, the launched
executable, original capture, ordinary trace envelope and execution receipt,
and native TLC output. `rust read` checks archive/native-log consistency without
rerunning Cargo or TLC. `--current true` additionally checks current input bytes
and the compiler-library inventory.

Capture fidelity remains a review obligation. The helper rejects use from a
different thread; it does not inspect arbitrary Rust source for concurrency.
System linker/platform libraries are trusted outside the retained closure.
This result is finite trace inclusion, not Rust refinement, memory safety,
exhaustive execution coverage or liveness.
