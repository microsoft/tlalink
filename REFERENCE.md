# TlaLink reference

For an introduction and first run, start with [the README](README.md).
This reference supplies detailed setup, commands, formats and maintenance
guidance for agents operating the tool and people inspecting or running it.
Run shell examples from the repository root; relative Markdown links are also
root-relative because this document lives beside the README.

## Contents

- [Overview](#overview)
- [LeanCIL compiled-method proofs](#leancil-compiled-method-proofs)
- [Human-readable evidence reports](#human-readable-evidence-reports)
- [Requirements and build](#requirements-and-build)
- [.NET tool package](#net-tool-package)
- [Workspace and publication boundary](#workspace-and-publication-boundary)
- [Continuous integration](#continuous-integration)
- [Optional P prerequisites](#optional-p-prerequisites)
- [Source organization](#source-organization)
- [Model authoring and self-checks](#model-authoring-and-self-checks)
- [Choosing tools and checkers](#choosing-tools-and-checkers)
- [Apalache setup and analysis](#using-apalache-with-tla)
- [P analysis workflow](#p-analysis-workflow)
- [Rust execution and traces](#rust-execution-and-traces)
- [Rust source inspection](#rust-source-inspection)
- [Project workflow and acceptance](#project-workflow)
- [Synchronization primitives](#synchronization-primitives)
- [Evidence retention and recheck planning](#evidence-retention-and-recheck-planning)
- [Integrated TLA+ and Dafny workflow](#integrated-tla-and-dafny-workflow)
- [Review commands](#review-commands)
- [Finding C# symbols](#finding-c-symbols)
- [Maintaining model-owned links](#maintaining-model-owned-links)
- [Current C# source inventory](#current-c-source-inventory)
- [Preparing annotated source copies](#preparing-annotated-source-copies)
- [Source annotation grammar](#one-maintained-markup-link)
- [Instrumentation and trace validation](#instrument-execute-validate)
- [Tests and evidence](#tests-and-evidence)

## Overview

TlaLink is a C#/.NET 10 CLI for turning a scoped behavior question into repeatable
checks and inspectable evidence. It combines source/model correspondence review,
explicit native analyses, selected C# regressions, recorded-execution checks
against TLA+, and C# adapter comparisons with verified Dafny oracles.
You can run it directly or have a coding agent operate it; it is not a bundled
agent or hosted AI service. Its implementation-facing integrations target the C#/.NET toolchain:
Roslyn source resolution, explicit compiler context, compiled adapters and
build/execution provenance. TLA+, Veil, Dafny and P are complementary formal backends,
not support for arbitrary implementation languages. Rust additionally supports
explicit Cargo execution and manual typed causal traces, not Roslyn
source-resolution or instrumentation parity.
All maintained public JSON documents use **schema 4** and a document
`kind`; older formats are explicitly rejected, not silently upgraded.

- Roslyn supplies C# syntax, symbols, field accesses and capture validation.
- The upstream Java SANY/PlusCal parsers remain authoritative for TLA+,
  explicit labels, imports and translation freshness.
- TLC, not a new interpreter, checks a whole finite recorded execution.
- Explicitly selected Apalache 0.62.4 checks typed TLA+ safety models, through a
  stated transition bound or all three supplied-invariant induction obligations.
- The selected local Dafny 4.11.0 frontend resolves Dafny declarations/includes;
  its verifier, assumption auditor and C# compiler remain authoritative.
- The selected local P 3.1.0 frontend resolves P declarations. PChecker, PEx,
  PSym, PVerifier and PObserve retain separate native evidence claims; P is
  not routed through Dafny or interpreted as TLA+.

**Neither structural links, matching traces nor passing oracle tests prove all
C# executions, atomicity, general refinement or liveness. Dafny verification
proves the supplied Dafny program, not the linked C#.** See [DESIGN.md](DESIGN.md) for the
precise evidence boundary and [AGENTS.md](AGENTS.md) for the agent workflow.

## LeanCIL compiled-method proofs

LeanCIL proves named sequential contracts over compiled Release CIL and its
reachable managed callees. It does not prove caller concurrency or Monitor
ownership. TlaLink itself remains net10.0; the pinned optional LeanCIL backend
requires net11.0 Release inputs, a .NET 11 SDK in the pinned feature band and
Lean 4.35.0. Provision them explicitly; analysis never installs tools.

```powershell
.\scripts\Initialize-LeanCil.ps1 -LeanDirectory <installed-lean> -DotNet <dotnet-host> -Plan
.\scripts\Initialize-LeanCil.ps1 -LeanDirectory <installed-lean> -DotNet <dotnet-host>
.\TlaLink.ps1 leancil check --config .\leancil.json --output .\runs\leaf --timeout 1200
.\TlaLink.ps1 leancil read --result .\runs\leaf\result.json --current true
```

Setup builds the exact source revision in `native-toolchain.json` into a new
distribution and prints its four tool pins for the config's `tools` object.
Its default Linux directory is under Linux home; when TlaLink itself runs on
Linux, explicit relative directories are also valid. The Windows setup defaults
to the ignored `.tools` cache. A pre-existing setup destination is not overwritten.
No LeanCIL binaries are included in the .NET tool package.

The strict config has the following shape; replace illustrative hashes with
independently selected bytes:

```json
{
  "schema_version": 4,
  "kind": "leancil-verify",
  "name": "rundown-completion",
  "assembly": "bin/Release/net11.0/Leaf.dll",
  "configuration": "Release",
  "target_framework": "net11.0",
  "tools": {
    "dotnet": { "path": "<host>", "sha256": "<64 hex>" },
    "leancil": { "path": "<distribution>/Nethermind.LeanCIL.dll", "sha256": "<64 hex>" },
    "lean": { "path": "<lean>/bin/lean", "sha256": "<64 hex>" },
    "lake": { "path": "<lean>/bin/lake", "sha256": "<64 hex>" }
  },
  "sources": ["Leaf.cs"],
  "references": [],
  "contract_imports": [],
  "correspondence_scope": "leaf-scope.json",
  "methods": [{
    "binding": "rundown::complete",
    "cil_signature": "LeanCilExample.RundownLeaf::Complete(uint)",
    "type_arguments": [],
    "proof": "Complete.lean",
    "theorem": "RundownProof.correctness",
    "imports": []
  }]
}
```

The correspondence scope selects a `language = "lean"` target with explicit
proof inputs. Each proof owns its method binding in an immediately preceding
`/- @link ... -/` comment. Plain Lean endpoints are checked by this backend,
not the general model-navigation frontends. The source selector must identify
a whole method. Custom-modifier/function-pointer source signatures are currently
rejected explicitly. Generic instantiations use explicit native type arguments
and must match the source method's compiled definition token.

Each selected theorem must conclude `CIL.Safety.Ensures` or
`CIL.Safety.MethodContract.Holds` for the extracted program and entry zero.
Imported entries may use `HoldsGiven` with exactly `Extracted.ImportsHold`
and a linked-program contract for entry zero; the native certificate must record
actual imported slots.
Other theorem shapes are rejected, even if they mention an extracted symbol.
The allowlist is exactly `propext`, `Classical.choice`, `Quot.sound`; `sorryAx`
and custom axioms are rejected. Preconditions and the theorem's adequacy remain
review obligations.

Declared Lean `imports` are explicit proof-relative modules. The adapter copies
them into a fresh local Lake package. Such configs additionally select
`framework_source`, the detached source checkout produced by setup. The adapter
copies that exact Git revision locally into the package without fetching remote
dependencies, and verifies its CIL sources against the selected distribution.
External `contract_imports` additionally require `assembly`, `implementation`,
`implementation_sha256` and `interface_sha256`. Their sidecar `sha256` follows
the config's [`normalized_line_hashing`](#normalized-line-hashing) and does not
replace either independent native import pin. Imported contracts remain conditional
premises, not authenticated provider proofs.

Project stages select one config:

```json
{
  "id": "compiled-completion",
  "kind": "leancil-verify",
  "depends_on": [],
  "timeout_seconds": 1200,
  "config": "leancil.json"
}
```

Acceptance requires the independently approved config hash and claim
`leancil-compiled-contract` for a pass, or `not-established` and diagnostic
`WF012` for a completed proof rejection. Unsupported CIL, missing tools, native
resource limits, deadlines and unrecognized output are incomplete, not rejection
controls. The timeout covers the entire selected stage, including native library
preparation.

`leancil-result` receipts retain input/artifact closures, method bindings,
native blocker sites and call chains, extraction identities, proof audits and
native certificates. `read` and project acceptance reconstruct archive consistency
without rerunning Lean or LeanCIL; optional currentness reports changed input bytes.
Campaign reports identify the compiled sequential boundary separately from model
checking and caller concurrency.

Run the focused native lane with explicitly selected tools:

```powershell
$env:TLALINK_DOTNET11 = "<dotnet-host>"
$env:TLALINK_LEANCIL = "<distribution>\Nethermind.LeanCIL.dll"
$env:TLALINK_LEAN = "<lean>\bin\lean.exe"
$env:TLALINK_LAKE = "<lean>\bin\lake.exe"
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --leancil
```

This lane is separate from core/default tests and fails on unavailable
prerequisites. It checks a compiled decrement against a natural-number transition,
the reachable helper closure, proof and unrelated-theorem rejection, actual
callee-body binary drift, import pin rejection, missing tools and the unchanged
locking rundown's explicit Monitor blockers.

## Human-readable evidence reports

```powershell
.\TlaLink.ps1 evidence report --manifest .\evidence-report.json --output .\assurance.md --format summary
```

`report` generates one local Markdown document with Mermaid overview and
complete dependency diagrams, grouped evidence tables, linked source-region
dispositions, assumptions, gaps and current input applicability. The output
must be new; existing files are never overwritten. Mermaid rendering is done
by the reader's Markdown viewer, not by an online service or the report CLI.
`--format json|text|summary` selects the CLI result presentation, not a second
report format.

The strict manifest uses schema 4 and kind `evidence-report`:

```json
{
  "schema_version": 4,
  "kind": "evidence-report",
  "title": "Counter evidence",
  "scope": "Selected counter tests and source coverage, not general refinement.",
  "fingerprints": {
    "Counter.cs": "<64-hex SHA256 of the approved source text>",
    "checks\\result.json": "<64-hex SHA256 of the selected evidence text>"
  },
  "nodes": [{
    "id": "counter-tests",
    "kind": "test",
    "title": "Selected counter cases",
    "claim": "Recorded selected test cases; not all executions.",
    "recorded_status": "passed",
    "expected_status": "passed",
    "depends_on": [],
    "evidence": ["Counter.cs", "checks\\result.json"],
    "assumptions": ["The producing test host is trusted."],
    "gaps": ["Concurrent operations remain outside this test scope."]
  }],
  "code_regions": [{
    "file": "Counter.cs", "line": 3, "end_line": 7,
    "symbol": "Counter.Value", "profile": "selected source",
    "disposition": "selected-test-coverage",
    "contracts": ["Counter test cases"],
    "reason": "Authored coverage assignment, not a per-method proof."
  }],
  "assumptions": [],
  "gaps": ["Source/model correspondence remains a separate review."],
  "normalized_line_hashing": true
}
```

Replace the illustrative hash placeholders with the independently approved
hashes (`project hash --file`), not whatever hashes happen to clear a stale
check. With optional [`normalized_line_hashing`](#normalized-line-hashing) set
to `true`, `fingerprints` of text files are normalized line hashes; otherwise
they are raw-byte SHA-256. Project `report` writes `true`, or the value of its
`--source-report`. All declared
evidence/source paths must be pinned. Paths are manifest-relative; CLI paths
are caller-relative. IDs follow the shared stable-ID rules. Dependencies must
resolve, be unique and form an acyclic graph. Supported node kinds are `code`,
`check`, `proof`, `test`, `trace`, `review`, `requirement`, `milestone`, `audit`.
`expected_status` may be null for historical or coverage-only statements.
Recorded/expected comparisons are ordinal and exact, not a shared proof flag.

Exit 0 means a structurally valid report of a byte-current snapshot was
published, **not that its claims passed or its milestones were accepted**.
Changed/missing pinned inputs produce an explicitly stale report and exit 2
(`RP002`); no node receives a current green match. Invalid manifests are
`RP001`; a snapshot change during generation is `RP003` and prevents
publication. The CLI emits schema-4 `report-result` with node/region/input
counts. Unknown/duplicate JSON properties are rejected.

Adapters must retain native guarantee boundaries and explicit review status;
the generic renderer does not independently validate backend semantics.
Expected rejection controls stay rejected even when matching expectations.
Historical claims and assigned code coverage are not new acceptance.
Reports/manifests are not automatic GC roots: retain required underlying
evidence through the separate explicit retention/recheck workflow.

### Source inventory presentation

Instead of maintaining a script that enumerates `code_regions`, an
`evidence-report` can declare `source_inventories`:

```json
"source_inventories": [{
  "inventory": "inventory.json",
  "dispositions": [
    {
      "file": "Counter.cs", "profile": "selected C#",
      "disposition": "inventory-only", "contracts": [],
      "reason": "Authored scope, not per-member validation."
    },
    {
      "file": "Counter.cs", "symbol_prefix": "M:Counter.Helper",
      "profile": "selected C#", "disposition": "excluded",
      "contracts": [], "reason": "Explicit authored exclusion."
    }
  ]
}]
```

Pin the inventory and every selected source in `fingerprints`. The inventory
must be ready and list its exact sources. It records raw-byte source hashes.
Without `normalized_line_hashing` those must equal the report's approved pins.
When it is `true`, each must match the current source whose normalized hash matches the
approved pin; an inventory of a stale source is not expanded. Every source
needs exactly one default disposition.
Optional symbol prefixes compare ordinally, must match a member and must not
overlap. The renderer expands recorded member spans; a file with no explicit
members receives a line-1 file disposition. Missing defaults, stale policy
prefixes and ambiguous overrides fail rather than manufacturing coverage.
Changed inventory bytes produce a stale report without expanding untrusted
replacement regions; changed source bytes retain stale presentation status.
Neither expansion nor a disposition establishes tested or validated code.

## Requirements and build

Windows x64 and Linux x64 are supported. Building and running core tests need
the .NET 10 SDK/runtime; repository scripts need PowerShell 7 (`pwsh` on Linux).

```powershell
dotnet build .\TlaLink.sln
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --core
```

Provision only the backends selected for the workflow. Java-backed commands
require the pinned local Temurin JDK **25.0.4.1+1**; SANY/PlusCal and TLC also
require the pinned TLA tools JAR. Provision Java explicitly before analysis:

```powershell
.\scripts\Initialize-Java.ps1
# Offline alternative: supply the exact pinned distribution archive.
.\scripts\Initialize-Java.ps1 -Archive C:\downloads\OpenJDK25U-jdk_x64_windows_hotspot_25.0.4.1_1.zip
```

[java-toolchain.json](java-toolchain.json) pins the upstream archive URL/SHA256
and per-platform release/launcher hashes. Setup verifies the archive and installs
it into `.tools\java\win-x64\jdk-25.0.4.1+1` or the corresponding
`linux-x64` directory; it never changes machine-wide Java. Repeated setup
checks an existing installation and refuses changed pinned files rather than
overwriting it. The CLI never downloads or updates Java.

SANY/PlusCal, TLC and Java-backed tests select both Java launchers
from this one JDK, independently of the caller's directory, `PATH` and
`JAVA_HOME`. `TLALINK_JAVA_HOME` may select an absolute relocated copy of the
**same pinned distribution**, not another Java version or vendor. A deployed
binary outside the repository requires that explicit override. Missing or
changed pinned files fail explicitly; there is no system-Java fallback.
Selection checks release and launcher bytes, not every installed JDK file;
the archive checksum establishes the distribution at provisioning time.
These inputs are also retained in Java-backed analysis fingerprints.
Explicit native P manifests continue to select their own Java dependencies.

Download the pinned `tla2tools.jar` into `.tools\tla\v1.8.0` and verify its SHA256 before using it:
`D15655EEAFF4B3F7B3D65C46B838BC0F35D131B2EF4B1E473689B62C98D4726F`.
It is the TLA+ 1.8.0 rolling build of upstream commit `2ef2af8`. Upstream replaces its
[v1.8.0 release](https://github.com/tlaplus/tlaplus/releases/tag/v1.8.0) asset in place
on each rolling build, so this repository keeps an unchanging
[mirror of the pinned file](https://github.com/microsoft/tlalink/releases/tag/tla2tools-2ef2af8)
with its MIT license. A different TLA+ build requires a new mirror tag and explicitly
updated pins, never a replaced asset.

```powershell
Invoke-WebRequest https://github.com/microsoft/tlalink/releases/download/tla2tools-2ef2af8/tla2tools.jar -OutFile .\.tools\tla\v1.8.0\tla2tools.jar
Get-FileHash .\.tools\tla\v1.8.0\tla2tools.jar -Algorithm SHA256
```

The full console suite needs the native TLA+, Apalache, Dafny and P prerequisites
described below; do not run it as a backend-free installation check.

[global.json](global.json) selects SDK 10.0.204 exactly, without roll-forward.
There are no third-party NuGet dependencies: Roslyn references come from the
selected SDK. [NuGet.Config](NuGet.Config) retains the approved package proxy.
No product-tree build is involved. TlaLink does not upload code; any surrounding
agent or editor has its own data handling policy.

Common prerequisites have one authoritative pin per tool:

| Selection | Authoritative file |
|---|---|
| C# build SDK, including generated native build roots | [global.json](global.json) |
| Shared JDK for SANY/PlusCal, TLC, Apalache and compatible P profiles | [java-toolchain.json](java-toolchain.json) |
| Native build tools, .NET 8 prerequisite and justified backend exceptions | [native-toolchain.json](native-toolchain.json) |

Both CI workflows read these pins instead of floating .NET versions or
duplicating SDK selections. The .NET 8 SDK installed by CI supplies the exact
runtime needed by upstream P; maintained C# projects still build with the one
.NET 10 SDK. Backend-bundled solvers remain part of their selected distribution,
not replacements for an independently selected UCLID solver.

[TlaLink.ps1](TlaLink.ps1) and native setup share
[SDK discovery](scripts/DotNet-Toolchain.ps1). They prefer an already provisioned
`.tools\dotnet\<sdk-version>\distribution` host, otherwise require the exact SDK
on the selected PATH host. Discovery never installs tools. When neither host has
the exact SDK, the wrapper downloads it into
`.tools\dotnet\<sdk-version>\distribution`, checking the archive against the SHA512
published in the official .NET release metadata. Before any command other than
`toolchain`, it also runs `toolchain restore` for each pinned analysis tool whose
entrypoint is missing from `.tools`. Analysis commands themselves still never
install tools. Set `TLALINK_AUTO_PROVISION=false` (or `0`) to disable both steps
and keep setup fully explicit. The wrapper selects
that host for child builds and restores the caller's environment afterwards.
For direct `dotnet` commands using a repository-local installation:

```powershell
. .\scripts\DotNet-Toolchain.ps1
$dotnet = Get-TlaLinkDotNet $PWD
$env:PATH = "$(Split-Path $dotnet)$([IO.Path]::PathSeparator)$env:PATH"
$env:DOTNET_ROOT = Split-Path $dotnet
dotnet --version
dotnet build .\TlaLink.sln
.\tests\Toolchain.Tests.ps1
```

After switching SDKs, force a fresh restore if the previous SDK's asset files
cannot be read: `dotnet restore .\TlaLink.sln --force --configfile .\NuGet.Config`.
Do not modify the shared product-tree SDK or rewrite old evidence to clear drift.

## .NET tool package

TlaLink is packable as the framework-dependent `TlaLink` .NET tool, command
`tlalink`, targeting .NET 10. Building the package requires the repository's
exact SDK. The installed command needs the .NET 10 runtime; commands that build
C# hosts additionally need an appropriate, explicitly selected SDK and compiler
context. Packaging does not introduce an agent, hosted service or new evidence
format.

From the tool repository:

```powershell
dotnet pack .\src\tlalink\TlaLink.csproj --configuration Release --output .\dist
.\tests\ToolPackage.Tests.ps1 -Package .\dist\TlaLink.0.1.0-alpha.1.nupkg
```

The project declares the initial prerelease version `0.1.0-alpha.1`. An
intentional release build can override it with `-p:Version=<version>`.
`pack` creates a local package; it does not push to a feed or claim that this
package ID/version is published or reserved.

In a consumer repository, after making the package available through an
approved feed or a local directory:

```powershell
dotnet new tool-manifest --output .config
dotnet tool install TlaLink --version 0.1.0-alpha.1 --add-source C:\packages
dotnet tlalink doctor --project .\proofs\tlalink.project.json --scenario source-links
```

Replace the example package directory, project and scenario with the consumer's
explicit selections. Commit `.config\dotnet-tools.json`, including its exact
version. Subsequent build setup uses `dotnet tool restore` with the consumer's
approved NuGet sources, followed by ordinary `dotnet tlalink` commands.
The installed tool requires neither the TlaLink checkout nor its PowerShell
launcher; existing reference examples using `.\TlaLink.ps1` can instead invoke
`dotnet tlalink` with the same arguments. CLI paths still resolve against the
caller's directory, authored references against their declaring document.
The checkout `TlaLink.ps1` launcher defaults to bounded `summary` output for
interactive and agent workflows. Pass `--format json` when a caller needs the
complete machine-readable document; full archived results and native logs remain
under the selected output directory.

The package contains the tool, SDK-selected Roslyn runtime assemblies, flat
Java/Dafny/P bridge sources, trace runtime source, embedded toolchain pins and the
existing approved NuGet configuration used by generated native builds.
MIT licensing and SDK redistribution notices accompany it. It does **not**
include example projects, consumer inputs, a .NET SDK, JDK, solvers or native
checker distributions. Those remain explicit separately provisioned selections.
Outside the checkout, set `TLALINK_JAVA_HOME` to the absolute directory of the
same pinned JDK; no PATH/JAVA_HOME substitution or analysis-time provisioning
is introduced. Native build package sources retain the existing approved
configuration; packaging does not add feed discovery or credentials.

The PowerShell package tests install into an isolated consumer directory and
fresh package cache, using only the supplied package through an offline feed.
They check exact local manifest restoration, every deployed bridge's bytes,
Roslyn resolution, typed schema generation and incomplete exit semantics.
With separately provisioned prerequisites they also run the installed Java
frontend and generate actual trace instrumentation:

```powershell
.\tests\ToolPackage.Tests.ps1 -Package .\dist\TlaLink.0.1.0-alpha.1.nupkg `
  -Jar .\.tools\tla\v1.8.0\tla2tools.jar `
  -JavaHome C:\tools\pinned-jdk
```

These are installation/structural controls, not source/model approval or a
replacement for backend-specific native suites. Package installation and tool
restoration belong to setup, not `doctor`, `run` or acceptance.
The existing exit-code and evidence/currentness/review distinctions are unchanged.

## Native tool restore

The explicit setup command provisions pinned **prebuilt** tools on Windows/Linux
x64. It works in the installed .NET tool as well as through the checkout launcher:

```powershell
dotnet tlalink toolchain restore --directory .\.tools --timeout 600
dotnet tlalink toolchain restore --directory .\.tools --tool java --tool tlc --offline true
# Only after stopping every analysis process or other user of this cache:
dotnet tlalink toolchain restore --directory .\.tools --exclusive true --timeout 600
```

`--directory` resolves against the caller's directory. When omitted from a
checkout build it defaults to that checkout's ignored `.tools`; a deployed tool
outside a checkout requires it. No
environment variables, manifests, requirements, existing evidence or reviews are
rewritten. Select distinct `--tool` values `java`, `tlc`, `dafny`, `apalache`, `p`;
omitting them selects all five. Both `--offline` and `--exclusive` default to
`false` and accept only `true`/`false`. `--timeout` is 1..7200 seconds (default
30), per download, including streaming the response; use a larger value for
large archives. `--format json|text|summary` uses the ordinary output contract.

The bundled [analysis-toolchain.json](analysis-toolchain.json) pins archive
URLs, SHA256, layout and entrypoints. Java is derived from the existing
[java-toolchain.json](java-toolchain.json); the P package version must agree with
[native-toolchain.json](native-toolchain.json). The installed tool's package
version selects these pins. This is **restore, not upgrade**: changing a version
requires an intentional tool release and explicit consumer pin updates, not a
floating latest-version lookup or automatic migration.

Each invocation rehashes `.archives\<sha256>` and derives its complete expected
file inventory from those verified archive bytes, then checks every installed
file's contents and, on Linux, permission bits. Missing, changed or extra files
make the installation differ. Healthy tools are returned as `current` without
rewriting their files. Missing installations are staged and returned as
`installed`. Online mode fetches missing or damaged archives over HTTPS and
verifies their digest before use. Offline mode requires a complete healthy
archive cache even when installed files already exist; it performs no downloads.
The cache and inventories are not timestamp-based evidence reuse.

A mismatched installation requires `--exclusive true`, an assertion that **all
users of the cache are stopped**. A restorer lock coordinates setup commands
only, not running analysis. Repair first stages and checks the replacement,
then retains the previous installation under `.replaced\<unique-name>` and
returns `repaired` with `replaced_directory`. Nothing recursively deletes old
installations. Failed staging/download files are retained for diagnosis.
Tools commit independently: if a later tool fails, earlier completed
installations remain, and repeating restore rechecks them. Do not mix authored
files or mutable backend outputs into managed installation directories.

Archive paths are validated; duplicate entries, escaping/cyclic links,
unsupported entry types and filesystem-link traversal at cache/installation
boundaries fail explicitly. Archive-internal relative file links are materialized
as regular files, never filesystem symlinks. Archive hashes are integrity pins,
not independent publisher authentication, and setup assumes a trusted local
filesystem with no concurrent external mutation.

Exit 0 and `toolchain-restore-result.status=ready` mean the selected distributions
match the bundled archive pins. `tools` lists each ID, version, status, absolute
directory/entrypoint, archive hash, file count and displaced location. Failure
uses ordinary `command-error`, incomplete/exit 2; partial progress is not a
successful all-tools result. This checks distribution bytes, **not** native
execution readiness, model correctness or review approval. Platform libraries,
the tool's .NET 10 host and the P compiler's .NET 8 runtime are separately
provisioned prerequisites. Extended source-built P engines and their dependencies
still use [explicit extended setup](scripts/README.md#extended-p-windows-x64--powershell-7).

Pass the returned entrypoints explicitly to CLI options or authored tool pins;
restore never updates those pins. Default managed locations are:

| Tool | Path below the requested directory |
|---|---|
| JDK | `java\<win-x64|linux-x64>\jdk-25.0.4.1+1` |
| TLC | `tla\v1.8.0\tla2tools.jar` |
| Dafny | `dafny\4.11.0\<win-x64|linux-x64>\Dafny.exe` (Windows) or `dafny` (Linux) |
| Apalache | `apalache\0.62.4\lib\apalache.jar` |
| P compiler | `p\3.1.0\p.dll` (invoked through the selected `dotnet` host) |

Outside a checkout set `TLALINK_JAVA_HOME` explicitly to the absolute returned
JDK directory. Check selected prerequisites with project `doctor` afterwards.

## Workspace and publication boundary

Consumer repositories should separate maintained product sources, models, proofs,
harness projects, requirements and append-only review decisions from ignored
tool caches, scratch builds and immutable execution archives. Use document-relative
references in maintained inputs; runtime receipts retain observed absolute
identities. A root project manifest can contain source and verification scopes
under one declaring directory. Restoring old archives does not by itself establish
current applicability after relocation; do not rewrite their original provenance.
The tool repository's ignored `local` remains private and is never exported.

Open [TlaLink.sln](TlaLink.sln) for the public tool and standalone console tests,
or [TlaLink.code-workspace](TlaLink.code-workspace) to browse the whole folder
in VS Code, including ignored local work.

- `src`, `tests` and `examples` contain maintained generic code and synthetic
  inputs. They have no dependency on private work packages.
- `local` is a Git-ignored home for private consumer projects, copied sources,
  proofs and evidence. It is not part of the public solution.
- `.tools` contains ignored local backend distributions, separate from work.
- Historical implementations, generated evidence and local environments are
  not public source inputs.

Export public source using the explicit allowlist, not a recursive ZIP of the
working directory:

```powershell
.\scripts\Export-Source.ps1 -Destination C:\temp\TlaLink-source
```

The destination must be new and outside this working tree. The export excludes
private work, tools, build output, evidence, caches and Git history. It is a
source bundle, not legal approval or a binary release.

The current example/cache convention is `.tools\tla\v1.8.0\tla2tools.jar`,
`.tools\dafny\4.11.0\<platform>\Dafny.exe` (or `dafny` on Linux), and
`.tools\p\3.1.0\p.dll`. Tests accept
`TLALINK_TLA_JAR`, `TLALINK_DAFNY`, `TLALINK_P_COMPILER` and
`TLALINK_APALACHE_JAR` overrides.
P's .NET 8 runtime must also be installed for native P tests.
Missing prerequisites fail explicitly. For backend-independent tests:

```powershell
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --core
```

Focused selections can also save the same full JSON report as the complete
suite, without running unrelated backends:

```powershell
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . .\Results\workflow-tests-new.json --workflow
```

The report path and selector may appear in either order after the repository
root. Unknown or repeated selectors fail with exit 2 rather than silently
starting the full suite. Report files are exclusive new outputs.

Backend provisioning is explicit; analysis commands do not install tools.
The Java setup script provisions only the pinned Java distribution.

## Continuous integration

[GitHub Actions](.github/workflows/ci.yml) runs on pull requests, pushes to
`main` and manual dispatches using Ubuntu 24.04 x64. It builds Release with the
.NET SDK selected by `global.json`, runs backend-independent controls, then
explicitly provisions the pinned Java, TLC 1.8.0, Dafny 4.11.0 and P 3.1.0 tools
before running the complete console suite. The exact .NET 8 prerequisite is
read from [native-toolchain.json](native-toolchain.json); it supplies P's runtime.
Apalache 0.62.4 is also explicitly provisioned for native safety/induction controls.
Archive downloads are checksum-verified; third-party actions use commit pins.
The TLA+ tools JAR comes from this repository's pinned mirror release, because the
upstream rolling release replaces its asset in place.
Missing tools, build errors and failed controls fail the job rather than skip
native tests. Console logs and the full suite's JSON report are retained for
seven days, including on failure when available.

CI also packs the .NET tool and runs the isolated offline installation tests.
After native provisioning, it exercises Java frontend/instrumentation through
that installed package rather than a checkout-built CLI.

Native P coverage exercises PChecker; the other P engines have classifier and
evidence controls, not automatically provisioned solver/monitor distributions.
CI setup is separate from analysis: analysis commands still never install or
upgrade backend tools.

Paths accept either separator at input boundaries; JSON output and internal
absolute paths use the host's native separator. Relative paths remain relative
to the caller or declaring document, as appropriate. File identity is ordinal
case-insensitive on Windows and ordinal on Linux; foreign drive/UNC roots are
not reinterpreted as local relative paths. Windows-style relative source paths
work on Linux through this input normalization; launcher filenames and tool
hashes remain platform-specific and must be selected explicitly in project
manifests. Shell examples below use PowerShell.
Approved configuration pins survive checkout line-ending changes either through
the pinning document's [`normalized_line_hashing`](#normalized-line-hashing) or through
explicit `.gitattributes` rules for raw pins; CI does not rewrite acceptance
pins for its host.

## Optional P prerequisites

For explicit source-pinned extended-P builds, use
[the setup command reference](scripts/README.md) and
[the Dispatcher recipes](examples/Dispatcher/setup/README.md).
The Windows x64 / PowerShell 7 wrapper plans all selected profiles without
provisioning:

```powershell
.\examples\Dispatcher\setup\Initialize-Native.ps1 -Engines pex,psym,pobserve,pverifier -Output .\.tools\extended-p-new -Plan
```

`-CheckPrerequisites` additionally checks the separately installed pinned
SDK/runtime and Git. Omitting `-Plan`/`-CheckPrerequisites` explicitly provisions
and builds into a new directory; analysis commands never call it. An optional
reviewed dependency archive enables offline dependency resolution without a
latest-version refresh. Keep the complete retained build closure for the
ordinary human build/source review; setup is not an approval receipt.
Shared native versions and any compatibility exception are declared in
[native-toolchain.json](native-toolchain.json), not separately selected by a
sample wrapper. See the setup recipes for measured compatibility and controls.
The manual [extended-P CI lane](.github/workflows/extended-p.yml) uses these same
recipes and explicit engine selections. It tests completed healthy/defect
outcomes and archive/currentness separately from pending human review.

The focused `--p` test suite includes
[native translation controls](tests/TlaLink.Tests/Fixtures/PTranslation/README.md)
for inline field/event persistence, helper rejection, supported verifier
invariants, PObserve generation/monitoring and PEx generation/Java compilation.
Select extended controls through explicitly pinned configurations as documented
there. Absent optional selections print `SKIP`; explicitly selected missing
inputs fail. Compilation defects, native property counterexamples and parser
incompleteness remain distinct. These controls do not attest the full P language.

P commands additionally require a complete local P 3.1.0 distribution.
The tool does not install or update it. To prepare the optional local tool:

```powershell
dotnet tool install P --version 3.1.0 --tool-path .\.tools\p --configfile .\NuGet.Config
```

The native P compiler's generated C# build restores its own dependencies.
Each P run copies and pins the deployed approved NuGet configuration. PEx/PSym JARs,
PObserve runtime/monitor/parser JARs and verifier dependencies are explicit
separately pinned inputs; they are not downloaded during an analysis.
The full suite includes native P tests; set `TLALINK_P_COMPILER` to an absolute
`p.dll` path when not using the example local installation.

[TlaLink.ps1](TlaLink.ps1) builds quietly before invoking the CLI, so it cannot
accidentally use a stale binary. Paths passed to it remain relative to the
caller's directory. Alternatively, after a build, invoke the compiled DLL with
`dotnet` directly.

## Source organization

The single executable uses the public `TlaLink` namespace. Sources under
`src\tlalink` are grouped by responsibility:

| Directory | Responsibility |
|---|---|
| `Common` | C# frontend, diagnostics, capture/execution, integrated evidence and workflow/acceptance |
| `PLang` | Native P frontend, bindings, backend execution, result classification and evidence reader |
| `Tla` | SANY model scope, source annotations, structural review and shared upstream Java adapter |
| `Tlc` | Native TLC workflow and causal whole-execution matching |
| `Apalache` | Native typechecking, bounded/inductive safety and independent evidence reading |
| `PlusCal` | Algorithm discovery and translation-freshness diagnostics in the shared TLA frontend |
| `Dafny` | Native Dafny frontend, contracts, verification/audit and executable oracles |

`Program.cs` is the composition root. Native bridge source assets deploy under
flat names. See [the architecture](DESIGN.md#architecture) for component ownership
and evidence boundaries.
Tool selection follows the obligation, modeling fit, available dependencies and
required evidence, rather than a fixed tool priority or reuse of an existing model.

Fixed JSON documents, receipts, native messages and summary views use named
C# contracts in their owning directories. Workflow/acceptance consume typed
results after strict schema/kind dispatch. Unknown summary result types fail
explicitly rather than producing a partial success-shaped summary. Full
receipts remain separate from presentation, and section-selected inspection
JSON distinguishes omitted fields from selected null values. JSON Schema
generation and genuinely variable native payloads retain narrowly scoped raw
JSON; variable dictionary keys alone do not require a JSON DOM.

## Model authoring and self-checks

The agent authors the formal artifacts and performs the technical review.
The user supplies intent and reviews an explanation of the assumptions, scope
and remaining risks; routine use does not require reading the formal language.
Use this procedure alongside the [agent safeguards](AGENTS.md). It is an
authoring discipline, not an additional enforced CLI gate or an automatic
source-to-model translation.

1. **Define the question before writing the model.** Identify the C# source
   scope, the safety/deadlock/progress obligation, the intended evidence and
   independent acceptance requirements. Choose a checker by
   [modeling fit and claim](#choosing-tools-and-checkers), not convenience.
   Inspect existing models for applicability rather than assuming they apply.
2. **Make the abstraction explicit.** Describe state, data domains, initial
   conditions, transitions, environmental behavior and excluded effects.
   Map these to the relevant C# operations, including competing calls, awaits,
   cancellation, exceptions and cleanup. Justify atomic steps using actual
   synchronization or explicit contract guarantees, not statement proximity.
   If the scope ends at an interface, model its specified guarantees rather
   than relying on the concrete/native implementation beneath it. Propose
   clarification of an underspecified contract instead of assuming a guarantee.
3. **Specify properties and limits independently of the result.** State
   bounds, fairness and environmental assumptions, and distinguish safety,
   deadlock and progress. Account for C# arithmetic, ordering and identity
   semantics where relevant. Reduce domains, omit data or use symmetry only
   with a justification that preserves the behavior relevant to the obligation;
   explain what the reduction does not cover. Never eliminate a race by
   serializing operations that can overlap in C#.
4. **Challenge the model before trusting a pass.** Use authoritative native
   frontends and supported checker profiles. Check that initialization is
   feasible and intended operations and checked conditions are reachable;
   a property guarded by an unreachable condition is not useful evidence.
   Include expected-valid behavior and a negative control representing the
   motivating defect, such as a copied model with a relevant guard removed.
   Require the expected native behavioral rejection, not merely any nonzero
   exit. Invalid syntax, unsupported inputs and incomplete searches do not
   demonstrate defect detection. Record which controls actually ran.
5. **Cross-check against the implementation.** Re-read the relevant C# with
   the completed abstraction in view: what behavior does the model accidentally
   forbid, and what required behavior or failure path is missing? Review the
   source/model mapping separately from the passing property. Use supported
   recorded-execution, oracle or regression checks when they address the
   question, and disclose unobserved paths and causal edges. These checks
   supplement correspondence reasoning; none automatically proves refinement.
6. **Run, diagnose and iterate reproducibly.** Keep maintained models,
   configurations, bindings and explicit project declarations under version
   control, near their code where appropriate. Keep requirements independent
   of execution. Use the [project workflow](#project-workflow) to retain exact
   inputs and native outcomes. Classify counterexamples as possible C# defects,
   abstraction/property defects or assumption gaps before making changes.
   Recheck affected controls and correspondence after changes; changed bounds
   or assumptions change the claim. Do not rewrite historical evidence or
   weaken approved requirements just to obtain acceptance.

Keep the abstraction rationale and control findings in existing model comments,
project review material and evidence references, not a parallel manifest format.
The agent's plain-English handoff must identify the claim, source coverage,
assumptions, reductions, actual checker/control outcomes and outstanding gaps.
Separate archive consistency, current applicability and acceptance. A second
reading by an agent is still agent reasoning, not independent human approval;
where requirements call for human or specialist review, leave those gates
pending until the actual review occurs. TlaLink checks supported structures,
pins and native evidence, not the completeness of the agent's abstraction.

## Choosing tools and checkers

Select the engine explicitly for the obligation; the framework never silently
switches engines or weakens requirements when a tool is missing or slow. Start
with the question and the smallest suitable model, not a preferred language.
The following describes the integrations available here, not every upstream
capability:

| Tool / checker | Useful when | Limits and evidence boundary |
|---|---|---|
| Roslyn | Resolve C# symbols, accesses, bindings and capture sites | Requires explicit sources/references/defines. Structural resolution does not establish atomicity or behavior. |
| SANY / PlusCal | Resolve TLA+ modules/operators and author labeled algorithms translated to TLA+ | Authoritative parsing and translation freshness, not a behavioral proof. PlusCal still needs a checker for the generated model. |
| TLC exploration | Explore a configured finite state graph, check invariants, deadlocks and selected temporal properties | Explicit states make debugging concrete but can cause state explosion. Exhaustion is scoped to the configuration and subject to TLC fingerprint omission risk; bounded or incomplete searches are not exhaustion. |
| TLC trace matching | Check whether one instrumented C# execution has a causal whole-model witness | Requires executable bindings, an execution receipt and explicit hidden-step assumptions. A finite observed prefix does not prove all C# executions or liveness. |
| Apalache typechecking | Catch inconsistent model data types before behavioral analysis | Requires native type annotations where inference is insufficient. Successful typing is not safety. |
| Apalache bounded safety | Search typed TLA+ safety models through an explicit transition bound, without enumerating every concrete state | SMT encodings can help with data combinations but solver cost is model-dependent. A pass is only bounded safety; this integration excludes temporal checking, simulation and trace matching. |
| Apalache induction | Establish initiation, preservation and safety implication for a supplied invariant | Can establish safety beyond a search bound, but requires a sufficiently strong typed/domain-constrained invariant and all three feasible obligations. Limited to the selected constants and supported profile, not arbitrary parameters or C# refinement. |
| Dafny verification / assumption audit | Verify algorithmic contracts, data/resource invariants and inductive safety arguments over arbitrary legal finite histories; inspect trusted assumptions | Deductive reasoning can avoid state enumeration but needs proof annotations and solver support. History proofs establish properties of the modeled transitions, not that linked C# generates only legal transitions or eventually completes. |
| Dafny executable oracle comparisons | Compare concrete C# adapter calls with upstream-compiled, verified Dafny behavior | Useful executable examples, but only for selected cases and supported synchronous int/bool adapters. Passing comparisons are not C# verification or exhaustive testing. |
| P frontend | Resolve state machines, events and qualified P/C# correspondence bindings | Native declarations and structural links only; no schedule exploration or automatic execution of the linked C#. |
| PChecker | Explore explicitly budgeted schedules of an asynchronous P model, with reproducible seeds | Often useful for finding interleaving bugs. Schedule sampling is not finite exhaustion; step limits and deadlines leave checks incomplete. |
| PEx | Exhaust a finite P model using an explicitly reviewed compiled JAR | Can establish finite-model exhaustion, but has state-space/resource costs and needs pinned Java/build dependencies. The unpinned upstream Maven update path is not run here. |
| PSym | Exhaust a supported symbolic P model with a compatible legacy runtime/artifact | Symbolic representation can reduce enumeration, but this integration targets the PSym 2.4.0 runtime. P 3.1.0 cannot compile that legacy artifact; an externally reviewed pinned build is required. |
| PVerifier | Establish supplied P invariants by induction with native proof obligations | Avoids a finite schedule sample, but needs UCLID5, a pinned solver/runtime closure and suitable invariants. Unresolved goals are incomplete. |
| PObserve | Check selected properties against an explicit nonempty log using reviewed monitor/parser artifacts | Useful for observations of real executions, but depends on log coverage, parsing and ordering assumptions. Monitoring is not exhaustive exploration or TLC causal trace inclusion. |

Maintained native tests exercise SANY/PlusCal, TLC, Apalache, Dafny and
PChecker. PEx, PSym, PVerifier and PObserve have result-classification and
evidence controls; their external solver/monitor distributions and end-to-end
native runs are not provisioned by the suite or CI. A configured adapter is
not a claim that every native dependency has been exercised.

Compare runtime and modeling/proof effort on the actual obligation when more
than one checker fits. Typechecking, sampled schedules, bounded safety, finite
exhaustion, induction, oracle comparisons and log monitoring are distinct
claims. Keep the selected configuration, assumptions, bounds and independent
acceptance requirements explicit; one claim cannot silently substitute for another.

### Match the obligation, not a language stereotype

Do not restrict Dafny to arithmetic, TLA+ to small finite instances, or P to
sampled schedules. Distinguish the language's expressive power, the selected
checker, the supported TlaLink profile, provisioned dependencies and actual
native evidence. The following are modeling choices, not a fixed tool order
or claims that these obligations have already been discharged:

| Obligation | Useful approach | Boundary to preserve |
|---|---|---|
| Numeric bounds, sequence contents and data transformations | Dafny contracts, loop invariants and sequence lemmas | Mathematical values need explicit machine-range premises; content equality does not establish allocator, exception or concurrent-access behavior. |
| Ownership, conservation, identity maps and one-shot authorization | Dafny state invariants and induction over transitions or histories; TLA+ induction when the state machine is already authored there | Distinguish authorization, effect attempt, successful effect and completion. Shared storage and every relevant source transition need justification. |
| Cancellation, callback reentry, notification replacement and reuse races | Explicit TLA+ phases with TLC exploration; P when its event semantics faithfully represent those phases | Do not merge registration, synchronous callbacks, notification and cleanup into one convenient atomic step. A discovered invariant can subsequently support a general deductive argument. |
| Communicating protocols, peer failures and asynchronous coordination | P state machines and monitors, or TLA+ actions; choose the P backend by the required exploration/proof claim | Model capacity, blocking, ordering and failures explicitly rather than inheriting stronger communication guarantees. |
| Deadlock, shutdown dependencies and eventual progress | TLA+ dependency/temporal models with an appropriate checker, or P progress specifications with a supported backend | State scheduling, consumer, callback and external-settlement premises. Safety, absence of deadlock and eventual completion are different obligations. |
| Generalizing beyond explored instances | Dafny induction, supported Apalache invariant induction, or an explicitly supported deductive backend | Unbounded history length, arbitrary participant count and arbitrary numeric parameters are separate dimensions. A larger run or symmetry audit is not a cutoff theorem. |
| Relating a model to C# | Roslyn source premises, source-pinned inspection, meaningful controls and supported execution evidence | Neither a model theorem nor matching declarations establishes general C# refinement. Cross-model assumptions and relations remain explicit obligations. |

### Deductive safety and the source bridge

Dafny can define an event datatype, state, transition relation and invariant,
prove one-step preservation, then induct over a finite event sequence. An
arbitrary-finite-history theorem covers every permitted finite sequence with
no fixed length cutoff; a prefix may end with operations still pending.
Participant domains, capacity bounds and other parameters retain their
separately declared scope. Proving termination of the replay function or lemma
does not prove progress of the modeled asynchronous system.

Review the legal-transition premises independently. If a transition permits an
effect only after authorization, the model proof does not also prove that C#
enforces authorization. Establish that bridge through supported source premises
and an explicit semantic argument, including competing accesses, failures,
cleanup and relevant callees. Use defect-relevant controls to challenge that
bridge as well as the invariant; do not make a counterexample disappear by
declaring the offending source behavior illegal without justification.

### Capabilities beyond a single checker

TLA+ is not synonymous with TLC. Existing TLA+ safety models may benefit from
Apalache induction without translation to another language. Upstream
[TLAPS](https://proofs.tlapl.us/doc/web/content/Home.html) also checks deductive
safety proofs, potentially with parameterized arguments; it is not a supported
TlaLink evidence adapter, and its documented temporal-reasoning limitations
must remain explicit. Do not present upstream capabilities as provisioned
project stages. Likewise, upstream Apalache modes outside the supported
profile are not enabled by their presence in upstream documentation.

P has deductive verification through
[PVerifier](https://p-org.github.io/P/advanced/PVerifierLanguageExtensions/announcement/),
not only schedule exploration. Its suitability still depends on the authored
invariant, supported model and available dependencies. Under
[P's communication semantics](https://p-org.github.io/P/advanced/psemantics/),
ordinary sends are reliable, buffered and nonblocking. Backpressured I/O,
borrowed-storage lifetimes, shared-memory operations and synchronous reentry
need explicit modeling; an actor rewrite must not remove relevant waits or races.
Observed-log monitoring remains limited to the events and ordering actually
supported by the log, not all implementation behavior.

When several approaches fit, pilot the smallest unresolved obligation and
compare counterexample usefulness, proof/model maintenance, source-bridge
effort and measured runtime/resources. State explosion motivates investigation,
not an assumption that symbolic checking or induction will be cheaper.
Exploration can discover an invariant that deduction generalizes; neither
automatically composes with another language's theorem. Prefer retaining a
suitable existing model over maintaining duplicate specifications without a
specific evidence benefit. See upstream
[Dafny induction guidance](https://dafny.org/latest/OnlineTutorial/Lemmas),
[TLA+ tools](https://lamport.azurewebsites.net/tla/tools.html) and
[Apalache modes](https://apalache-mc.org/docs/apalache/running.html).

### Lean 4 with Veil

See the [two examples](examples/Veil/README.md) for setup, source selection and
project commands. This optional x86-64 Linux backend uses Ubuntu under WSL on
Windows. It does not need TLC, a JDK or a TLA+ input. Analysis never runs Lake
setup. Only elaborate trusted models: Lean commands can execute code, including
during link inspection. Neither the model nor its toolchain is sandboxed.

Use one root `.lean` file per `veil` scope target, with a nonempty
`required_bindings` list. Start with `module` and `public import Veil` on the
first two lines, declare one `veil module`, set `veil.smt.trust false`, and
finish with `#gen_spec`, any interactive proofs, and `end Name` on its own
last line. Use ordinary `/- @link ... -/` comments immediately before native
declarations. Use `links set` with the unqualified endpoint name. The target
`inputs` list places the root first and any explicitly selected `.lean`
imports afterward in dependency order; use both `public meta import` and
`public import` for helpers used by executable actions. Native import auditing
rejects unexpected axioms and unsafe declarations, but elaboration still runs
trusted code without a sandbox. Primitive-kind imports also come from the
scope's declared manifests. Imported `.lean` basenames are unique ASCII
module identifiers; the native workspace flattens their authored paths.
Undeclared Lean imports and TLA+
kind modules are not accepted as Veil dependencies. Imported helpers supply
model behavior, not additional C# binding endpoints; root declarations own
`@link` annotations. Capture and hidden actions
require the separate trace workflow below.

`check-veil --annotation-version 4 --config <file> --output <new-directory>`
accepts `--timeout`, `--language-version`, repeated `--reference` and `--define`.
The schema-4 `veil-analysis` config names a `scope`, `target`, explicit C#
`sources`, a native `module` and the exact nonempty list of named `safety`
`properties` for safety modes, or exactly one named temporal property for
temporal modes. Paths are config-relative. The stage uses the project compiler
settings and must match `mode`. Each requirement pins `config_sha256`.

| Mode | Stage | Passing claim | Coverage |
|---|---|---|---|
| `inductive` (default) | `veil-inductive` | `veil-inductive-safety` | safety |
| `model-check` | `veil-model-check` | `veil-finite-safety-deadlock` | safety, deadlock |
| `temporal-check` | `veil-temporal-check` | `veil-finite-temporal` | progress |
| `temporal-proof` | `veil-temporal-proof` | `veil-temporal-theorem` | progress |

Finite checks accept `execution` as `interpreted` (default) or `compiled`.
The choice is pinned by the analysis config. Compiled execution requires a
working native C toolchain in the selected WSL distribution. It builds in a
per-run Lake workspace, with generated native checker inputs and binaries
retained in that run's artifacts. The selected Veil dependencies still use
the pinned tool installation under WSL home. A compiled check is not a
different claim or a substitute for independent source review. Veil's
temporal search is single-threaded; run independent scenario instances
concurrently only when their resource budgets and native tool closure allow.
Finite checks accept `parameters` mapping identifiers to strings such as
`"true"`, `"3"` or `"Fin 3"`. Use a single explicit `termination` clause
for `model-check` (`termination false` to report every stuck state). Do
not include execution commands in the model. TlaLink invokes the native
selected checker without a depth bound. `search.json` retains native
state traces and repeating loops. For a concrete state trace, `steps` lists
each native transition, its ordered native `arguments` and model-owned
binding IDs. The reader compares the arguments with the archived native
trace, including structured values. These are model inputs, not observations
of C# argument values. Inspect bindings with
`links inspect --binding ...`. Empty lists are unmapped steps, not C# execution
observations. Summaries show 32 steps and an omission count. Temporal loops
contain states, not necessarily action labels, so no labels are inferred.
`unlinked_actions` lists native Veil actions without a source-owned binding;
it is an inventory for source/environment review, not an automatic coverage
failure or proof that the omitted actions are harmless.
Only completed finite counterexamples
can satisfy `rejected` requirements with claim `not-established` and
`VL100` (deadlock), `VL101` (temporal), or `VL102` (named safety).
For a passing finite-state claim, the independent reader also requires
Veil's `termination_reason.kind` to be `explored_all_reachable_states`; a
depth bound or other early termination remains incomplete even if the native
message says no violation was found.

Both temporal modes require a nonempty `fairness` description. This documents
the assumptions; express any actual fairness premise in the formula. The
finite temporal checker repeats a stopped state. `prove_temporal_by` considers
infinite action runs, so make continuation at termination explicit when relevant.
Never infer progress from a stability theorem, a vacuous implication or a model
with no infinite executions. Inspect a saved result with `read-veil --result <result.json>
--current true`. A missing obligation, unexpected axiom, timeout or failed
elaboration is incomplete, not evidence of a reachable violation.
Imported pure helpers can require an explicit `prove_veil_invariant_goal`
to discharge a preservation theorem; a finite model-check pass does not
substitute for that missing inductive goal.

The separate native test selection is `dotnet run --project
.\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --veil`. It requires the
explicit setup in the example's README, not just the core .NET SDK.
Use `--veil-kinds` for the focused shipped-kind positive/mutant suite while
iterating on primitive helpers; finish with `--veil` before publication.

#### Veil C# execution matching

The schema-4 `veil-trace-analysis` config selects a `scope`, `target`, explicit
C# `sources`, one native `module`, optional finite `parameters`, and a
`state_limit` (1..100000) plus an independently bounded
`product_state_limit` (1..1000000, default 100000). Its commands reuse the C# compiler context and
execution receipts of the TLA+ trace workflow:

```powershell
.\TlaLink.ps1 veil instrument --config <veil-trace-analysis.json> --output <new-instrumentation-dir>
.\TlaLink.ps1 veil validate-trace --config <veil-trace-analysis.json> --manifest <instrumentation-dir>\generated\bindings.json --trace <trace.json> --execution <execution-dir>\execution.json --output <new-validation-dir>
.\TlaLink.ps1 veil read-trace --result <validation-dir>\result.json --current true
```

Use actual new outputs and the manifest/trace/execution paths returned by
`instrument-veil` and `execute`; the placeholders above describe argument
roles, not preexisting artifacts. The
[synthetic gate fixture](tests/TlaLink.Tests/Fixtures/VeilPrimitives/GateTrace.lean)
and [native test](tests/TlaLink.Tests/VeilTraceTests.cs) exercise a complete
execution. Model-owned `capture` records select typed
scalar arguments and observations at a validated C# statement. Hidden model
actions need explicit scope reasons. Native Veil exports one complete finite
state graph with equality-based interning; the matcher searches one persistent
trajectory with witness-directed backtracking, respecting recorded causal
predecessors, pre/post observations and enabled hidden actions. The result's
`matching` records explored/queued product states and the budget, the complete
ordered event/graph-edge witness on success, or one labeled diagnostic frontier
with a causally ready binding/action and compared values on rejection. The
summary shows at most 32 witness steps and reports omitted steps; the archived
result retains the complete path, which the reader rechecks against its archived
graph and trace. A selected rejection frontier is not a unique first bad event.
Budget or deadline exhaustion remains incomplete, including during archive
replay; it is not a completed trace rejection or archive inconsistency. An
incomplete graph, unsupported capture, changed binary/compiler inputs or
unmatched execution is never a successful witness. A matching run proves
existence of one finite causal witness, not general C# refinement or liveness.
`read-veil-trace` checks archived inputs and native graph consistency without
rerunning Lean or granting review. See the
[trace semantics](DESIGN.md#causal-trace-matching) for the shared limits.
To investigate a Veil counterexample in C#, first inspect its native trace
and model-owned links with the selected Roslyn compiler context. Reproduce
its proposed schedule in a copied C# control using explicit ordering outside
source locks; observe the actual outcome, not just the intended interleaving.
Then, if useful, instrument and execute that control and compare its complete
recorded trace with `validate-veil-trace`. That comparison runs from observed
C# execution to finite model, **not** from a model counterexample to an
automatically replayed C# schedule. Retain missing causal handoffs, distinct
scheduling hooks and capture points, changed review inputs and pending human
approval in the subsequent `accept` assessment.

#### Veil synchronization primitives

The existing schema-4 `primitive` manifest, `synchronization.region` and
stage `primitives` uses also apply to Veil stages. A standard kind selects
the shipped Lean helper `TlaLink<Kind>.lean` instead of its TLA+ module;
a `custom` Veil primitive selects a `.lean` `module`. Explicit `depends_on`
kind modules compile before their consumer. Each helper defines atomic
kind-state transitions and named `view<Field>` projections. Only scalar views
can participate in trace snapshots. Authored models
use `public meta import` **and** `public import` for each selected helper.
Only these pinned kind imports and the target's explicitly listed helper
inputs are admitted; a Veil kind is not a translated TLA+ proof.

For a region field `F:...gate`, annotate the corresponding Veil state
declaration with an `instance` whose `field` is the Roslyn ID,
`kind_instance` names the imported helper module, and `model` names that
state field. For owner-indexed instances, `index` declares bound names and
the Veil state field is a function returning the helper's state type; Lean
checks the function arity and result type. The source-owner/index relation
still needs review, not merely a matching declaration.
Each region operation site must be covered by a model-owned `bind` of that
instance's target or an explicit exclusion. The region checker resolves the
C# receiver and selector through Roslyn, checks the Veil state type and
import through Lean, and checks the bound action's elaborated references to
the required kind helpers. A reference does **not** establish that the
helper is applied in the right order with the right arguments or that the
C# operation refines it. Keep a multi-step wait, callback or cleanup in
distinct visible phases; citing every helper in one action does not make
those phases atomic. Verification scenarios and a current human
inspection remain separate support requirements.
The `cancellation-source` helper records only requested/disposed state.
It does not track ownership, registration, settlement or joining of
in-flight cancellation callbacks. Its `cancel`/`dispose` references cannot
establish callback quiescence at owner disposal. If disposal must wait for
callbacks, model those phases and provide an independent registration/join
contract and delayed-callback-versus-disposal control; until then this is
an outstanding source/model and progress obligation, not a helper guarantee.

When `state_mapping` is declared, Veil trace capture snapshots the mapped
C# primitive under its declared `state_lock` after a bound site. Lean
computes the corresponding native `view<Field>` values in every graph state;
the matcher compares typed scalars along one causal path. A concurrent
snapshot may observe interference after the action and can reject a real
execution; it is not an exact post-state or a new proof of C# atomicity.
Views must fit the trace scalar contract (signed-64-bit-compatible integers,
booleans or strings); missing and non-scalar values are incomplete.
Indexed owner instances do not have a supported trace identity for their
index and are rejected by `instrument-veil`, as with the TLA+ trace profile.
Use separate correspondence scopes for TLA+ and Veil primitive instances.

### Using Apalache with TLA+

Apalache uses the same TLA+ language, not a simpler replacement language.
Variables/constants need upstream `@type:` comments; many operator types are
inferred by Snowcat. These are independent of `@link` source correspondence.
A bounded pass is not TLC exhaustion or an inductive proof. Inductive success
is scoped to the selected constants/domains, assumptions and supported native
encoding, not all C# executions or arbitrary model parameters.

### Local Apalache prerequisite

Provision the complete trusted [Apalache 0.62.4 distribution](https://github.com/apalache-mc/apalache/releases/tag/v0.62.4)
explicitly under `.tools\apalache\0.62.4`, containing `lib\apalache.jar`.
The versioned ZIP SHA256 is
`3B6B7EBF24E778535BF47E0CB3F0799C9AB9048DF41119C7D3091C6CA1760BC1`;
the JAR SHA256 is
`E5223915507B65CC5F1638BD037EDE60F8A4FC1644AFF46355779F9B05DF9262`.
Analysis never downloads or updates tools. The backend uses the existing
pinned Java 25 toolchain directly, not the distribution's shell launcher.
It fingerprints/archives the distribution and selected inputs, isolates native
JSON configuration and child environment, and uses an isolated JVM home so a
user's telemetry opt-in and global configuration are not inherited.
SANY indexing and PlusCal freshness still require the pinned TLA tools JAR.
Tests accept `TLALINK_APALACHE_JAR` for an alternative absolute local
`lib\apalache.jar` location.

```powershell
$apalache = ".\.tools\apalache\0.62.4\lib\apalache.jar"
$tla = ".\.tools\tla\v1.8.0\tla2tools.jar"
.\TlaLink.ps1 apalache check --config .\examples\Apalache\Credit\inductive.json --apalache $apalache --jar $tla --output .\Results\apalache-induction --timeout 60
.\TlaLink.ps1 apalache read --result .\Results\apalache-induction\result.json --current true
.\TlaLink.ps1 project check --project .\examples\Apalache\tlalink.project.json
.\TlaLink.ps1 project run --project .\examples\Apalache\tlalink.project.json --scenario credit --output .\Results\apalache-credit
.\TlaLink.ps1 project accept --project .\examples\Apalache\tlalink.project.json --run .\Results\apalache-credit
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --apalache
```

### Manifest, claims and limits

The strict schema-4 `apalache-analysis` manifest selects `model`, named nullary
`init`/`next` predicates, `properties`, explicit review `assumptions`, optional
`const_init`, and exactly one mode:

| Manifest mode / project stage | Additional fields | Successful claim |
|---|---|---|
| `typecheck` / `apalache-typecheck` | Empty properties, no length/invariant/constant initializer | `well-typed-model` |
| `bounded` / `apalache-check` | Explicit `length` (0..10000), nonempty properties | `bounded-safety` |
| `inductive` / `apalache-inductive` | Named `invariant`, nonempty properties, no length | `inductive-invariants` |

Induction checks `Init => Inv`, `Inv /\ Next => Inv'`, and `Inv => Safety`,
with the same selected constant initializer in each fresh native process.
Include the necessary type/domain constraints in `Inv`. Failed induction may
show an unreachable state outside an insufficiently strong invariant; it is
not automatically a reachable safety bug.
Because preservation initializes from `Inv`, its domains must also support
native state generation. A bound on `Len(sequence)` alone does not assign the
sequence; use an explicit finite sequence domain for a fixed tiny configuration.
Snowcat typing does not establish that these initialization constraints execute.

The integration uses the local incremental Z3/oopsla19 encoding and
accepts state-level safety/candidate predicates only (SANY checks their levels).
It does not accept arbitrary native arguments, TLC configuration files,
simulation, temporal properties, or Apalache trace matching. SANY-resolved
`ASSUME` declarations, including imports, are rejected rather than silently
reinterpreted. Encode executable constraints in the selected predicates;
the manifest's assumption descriptions are review context, not solver input.
Project `doctor` and `run` preflight use the same SANY compatibility
checks as native execution: fresh parsing, imported assumptions, selected
nullary predicate levels and unambiguous module basenames. Assumption errors
identify the declaring modules. Preflight pins the transitive model closure,
but does not run Snowcat or establish safety; use a typecheck stage for native
typing. Apalache-only readiness still makes no deadlock or progress claim;
required deadlock/temporal obligations need explicitly selected TLC checks.
For those TLC stages, a completed native deadlock (`TLC2114`) is a rejection,
not an incomplete tool run; negative requirements can pin that exact diagnostic.
TLC stage diagnostics include bounded excerpts of native error messages and
locations, including nested exception messages; complete output remains in `tlc.log`.
Apalache itself does not check deadlock freedom. A successful safety query must
also produce a
native example with exactly `length + 1` states (including its initial state);
this blocks vacuous success from unsatisfiable initialization. Models whose
executions all terminate before the requested bound are conservatively
incomplete; explicitly model intended terminal stuttering or use TLC when
finite exhaustion is the obligation. This feasibility check also applies to
each induction query, so vacuous preservation is not accepted.
Native failure summaries retain the query, last native pass, process exit/deadline
and recognized native error text (including source locations); complete stdout,
stderr and counterexamples remain archived. Summaries do not change classification.
Unknown output, empty initialization, timeouts and unsupported evaluation
remain incomplete, even if native exit is zero. A property rejection requires
native error completion and a nonempty ITF violation trace, not an example
trace; type errors cannot satisfy a negative property control.

Project stages use `tools.apalache` and `tools.jar`, take their scope only
from `config`, and pin its approved bytes through `config_sha256` requirements.
Requirements select the exact successful claim, or `not-established` plus
`AP100` (safety counterexample) / `AP101` (failed induction) for a deliberate
negative control. Archive consistency, current applicability and independent
acceptance remain separate; `read-apalache` reports the native analysis status
without treating archive validity as a property pass.

The focused native suite shares synthetic model setup and reuses its successful
bounded run for reader controls, not for changed-input analyses. Console tests
report per-test elapsed times; Apalache receipts also retain per-process times.
`processes[].phase_timings` retains available native `PASS #n` timestamp
intervals (`pass`, `phase`, `start_timestamp`, `end_timestamp`,
`duration_seconds`, `basis=native-log-timestamp-interval`). An interval ends
at the next pass marker; the last ends at the native total-time log marker
and can include final reporting. These are log wall-clock intervals, not
solver CPU time or isolated internal pass timers. Missing closing timestamps
leave phases absent, including interrupted final phases. Midnight rollover
is handled only for adjacent 23:xx/00:xx markers. The command summary exposes
the same intervals keyed by native query ID in `phase_timings`.
Independent readers reconstruct them from archived logs.
Native checks remain fresh processes. Large tool fingerprints are streamed
without allocating a tool-sized byte array.

All test selections share one startup hash cache for explicitly selected,
unchanged tool distributions, Java pins and deployed tool/Roslyn assemblies.
Workflow subprocesses use an explicit test host to inherit that snapshot;
the production CLI has no cache flag or environment-variable bypass.
Read leases prevent ordinary writes/replacement on Windows. On Unix the
harness additionally rehashes the originals before reporting success, because
other writers need not honor sharing locks. Treat selected tool installations
as immutable for the whole test session; tests that change tools must use copies.
Sources, configurations, generated output, archived tool copies and other
mutation/drift fixtures are not cached and still use current bytes.
Logs report startup cost and in-process cache hits; this removes repeated
hashing, not native JVM/solver startup or evidence archive copying.
Use `--core` for quick backend-independent feedback; it needs no backend tools.
Every native safety query already includes Snowcat typechecking, so a separate
typecheck stage is optional rather than required setup for checking. Keep it
when its fast, independently reported feedback is useful; omit redundant
typecheck-only stages in a latency-sensitive workflow.

## P analysis workflow

For a PVerifier run, use `check-p ... --format summary` to see bounded native
`proof_diagnostics` as well as the unchanged outcome. The same typed field is
retained in `p-result`: `verified_invariants` and `failed_properties` are the
native terminal counts (null when absent/ambiguous), `observed_goals` and
`omitted_goals` count diagnostic entries, and `goals` contains native
`status=failed|unknown|remaining`, `message` and optional
`location={file,line,column}`. Locations retain upstream path/coordinate
spelling; no source location is invented for base cases/default obligations.
At most 100 goals and 2048 message characters per goal are retained; complete
stdout/stderr remain archived. Counts are not interchangeable: native failed
properties may include unknown solver goals and remaining goals may depend
on earlier failures. Mixed unknown/counterexample output remains incomplete;
diagnostic previews never change classification or satisfy a rejection gate.
`read-p --result ... --current true` independently reconstructs these fields
from archived native logs before checking current applicability.

`native_metrics` retains available native numeric totals: PEx
`distinct_states`, `timelines`, `schedules`, `maximum_reported_depth`; PSym
`symbolic_executions`, `schedules`, `maximum_reported_depth` (maximum emitted
completed-execution depth); PChecker `schedules`; and PObserve `events_read`,
`verified_events`, `verified_keys`, `partition_keys`, `parser_errors`,
`spec_errors`, `out_of_order_errors`, `unknown_errors`. Unemitted or ambiguous
totals remain null, not invented zeros. Partial-run counters are observations,
not evidence of exhaustion or completion. PObserve totals reuse its native
metrics table. PVerifier does not emit per-goal timings in its supported output;
its goal diagnostics and native counts are not goal-duration measurements.

Select the distribution's actual `p.dll`, not a global tool shim. The bridge
checks the exact compiler/frontend version and runs parsing/typechecking in a
fresh process. Models are explicit `.p` files/directories; implicit `.pproj`
discovery, foreign implementation files and handwritten P parsing are not used.

```powershell
$p = ".\.tools\p\3.1.0\p.dll"
.\TlaLink.ps1 p inspect --config .\examples\P\credit.json --p $p --output .\Results\p-links
.\TlaLink.ps1 p check --config .\examples\P\credit.json --p $p --output .\Results\p-credit --timeout 60
.\TlaLink.ps1 p read --result .\Results\p-credit\result.json --current true
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --p
```

The strict `p-analysis` manifest selects an engine, explicit P/C# inputs,
a correspondence `scope`, binding IDs, assumptions and exploration bounds.
C# sources compile with `--reference`, `--define`, `--language-version` and
`--framework-references implicit|explicit` as with
[source inventory](#current-c-source-inventory).
Inline C# bindings name qualified native P endpoints such as
`credit-p::Credit.ReturnCredit`; the manifest does not duplicate those endpoints.
A binding is a reviewable
correspondence, not an executable oracle comparison or refinement proof.
Native testcase selection must resolve exactly, avoiding PChecker's
otherwise implicit prefix expansion.

| Engine / project stage | Successful claim | Additional requirements |
|---|---|---|
| `inspect` / `p-inspect` | `structural-links` | Native resolved inventory; no exploration |
| `pchecker` / `p-pchecker` | `explored-schedules` | Explicit testcase, schedule count, step bound and seed |
| `pex` / `p-pex` | `exhaustive-finite-model` | Pinned compiled `artifact` JAR and Java 17+ dependency |
| `psym` / `p-psym` | `exhaustive-symbolic-model` | Pinned PSym 2.4.0-runtime `artifact` JAR and compatible Java dependency |
| `pverifier` / `p-pverifier` | `inductive-invariants` | Pinned UCLID5 and solver/runtime dependency closure |
| `pobserve` / `p-pobserve` | `observed-properties` | Pinned runtime/monitor/parser JARs, one explicit log, specification and parser class |

PEx's upstream compiler invokes Maven's latest-version update goal. This
integration deliberately does **not** invoke that unpinned build path. Build
the JAR separately using an approved pinned/offline toolchain and provide its
hash as `artifact`. P 3.1.0 does not expose a PSym compiler, so PSym
also consumes an explicitly reviewed externally generated JAR. PObserve
consumes a separately built monitor/parser JAR rather than inventing a log
parser or pretending timestamp ordering is causal trace inclusion.
Project acceptance for all three external-artifact engines requires a current
explicit build/source review. The reviewed obligation must cover the actual
JAR, P sources, compiler inputs and parser/log assumptions, not just a name.

All dependency entries are `{ "path": "...", "sha256": "..." }`, resolved
relative to the manifest. Their directories are prepended only to the child
process PATH. Include the complete selected tool/solver runtime closure, not
just launchers. Select exactly one native `java.exe`/`java` executable for
external engines and one `uclid.exe`/`uclid` for PVerifier; same-stem DLLs,
Markdown files and batch scripts are not executable selections.
PVerifier rejects procedural helper calls through the authoritative frontend's
call graph: the pinned native generator can overwrite their field/message
effects. Use inline handlers and declared pure expressions for this supported
profile. This safeguard does not attest every native translation.
For `pobserve`, `observation` contains `runtime_jar`,
`monitor_jar`, `specification`, `parser`, `logs`, `input_kind` (`text`/`json`)
and `replay`. `artifact` is only valid for PEx/PSym.
`parser` is the upstream parser's **simple class name**, not its namespace.
The adapter translates `input_kind` to native `TEXT`/`JSON` through
`--inputkind` and `replay` to `--replaySize`; the latter is a replay window,
not a count of complete log executions. Readers recheck these exact options
and selected runtime/monitor/log identities.

The [dispatcher campaign](examples/Dispatcher/README.md) exercises the main
backends and separately built P engines on one synthetic C# lifecycle. Its
external-project initializer pins selected distributions and build inputs;
it does not install them or approve their correspondence. Native installation
and build recipes are a separate [setup step](examples/Dispatcher/setup/README.md).

PChecker assertion traces are read from native JSON, including failures whose
details appear only in counterexample artifacts rather than stdout. A timeout,
step-limit hit, unknown output, failed build, unresolved proof goal, empty log,
parser failure or out-of-order log is incomplete, not a passing or deliberately
rejected property check. PEx/PSym depth-limited or partial safety is not promoted
to exhaustion. PVerifier requires positive verified invariants and default
proof obligations, not merely process exit 0. PObserve requires nonempty
completed monitoring and keeps observational/liveness limits explicit.

Each P result archives source/tool bytes, native frontend output, invocation,
stdout/stderr, generated binaries and counterexamples. `read-p` independently
checks archived hashes and native outcome semantics; `--current true` also
checks applicability. Archive consistency does not mean the property passed.

To create an executable project example with positive and rejection controls:

```powershell
.\examples\P\Initialize-Project.ps1 -PCompiler $p -Output .\Results\p-project
.\TlaLink.ps1 project check --project .\Results\p-project\project.json
.\TlaLink.ps1 project run --project .\Results\p-project\project.json --scenario credit --output .\Results\p-project-run
.\TlaLink.ps1 project accept --project .\Results\p-project\project.json --run .\Results\p-project-run
```

Projects select `tools.p`, a P stage and its `config`; P scope comes entirely
from that manifest. Independent requirements pin `config_sha256`, name the
exact `claim`, optionally require linked binding IDs and retain diagnostic-
specific negative controls. Sampled exploration cannot satisfy an exhaustive
requirement. Existing TLA/Dafny stages and P stages may share a scenario DAG and
review obligations; successful backends do not automatically compose proofs.

### Diagnostic codes

Maintained C# diagnostics use `ErrorCode` enum members with `DiagnosticInfo`
attributes defining their stable external IDs and default severities.
`DiagnosticCatalog` caches and validates the metadata once; missing attributes,
duplicate IDs/enum values and invalid severities fail explicitly.
Use `new InputException(ErrorCode.InvalidWorkflowInput, message)` for coded input
errors and `new Issue(ErrorCode.WorkflowStageFailed, message)` for reports.
Exception messages retain their existing ID prefix. Public JSON still emits
string IDs such as `WF001` and lowercase severity strings, not enum names or
ordinals. Native backend codes remain strings at the evidence boundary.
Top-level command errors preserve a typed input exception's diagnostic ID in
both full and summary output; untyped input/I/O errors retain generic `TL900`.
The incomplete command status and exit 2 do not change.

Run the focused metadata/serialization controls with:

```powershell
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --diagnostics
```

## Project workflow

### CLI namespaces

Project operations use one task namespace:

```powershell
.\TlaLink.ps1 project check --project <project> [--scenario <id>]
.\TlaLink.ps1 project run --project <project> --scenario <id> --output <new-directory>
.\TlaLink.ps1 project accept --project <project> --run <run-directory>
.\TlaLink.ps1 project review --project <project> --obligation <id> --reviewer <name> --rationale <text> --evidence <path>
.\TlaLink.ps1 project report --project <project> --run <run-directory> --output <report.md>
.\TlaLink.ps1 project expand --project <project>
.\TlaLink.ps1 project schema --output <schema.json>
.\TlaLink.ps1 project hash --file <path> [--normalized-line-hashing true|false]
```

`project check` is the one authoring/preflight command. `project run` performs
the same preflight, so callers do not need to invoke both in a fixed sequence.
`project accept` always includes the bounded worklist formerly exposed through
a separate explanation alias. Legacy top-level project verbs and the duplicate
`plan`/`explain` commands are rejected.

### Normalized line hashing

Documents that pin text files accept an optional top-level boolean
`"normalized_line_hashing"`. When it is absent or `false`, every hash in the
document is SHA-256 of the raw file bytes. When it is `true`, every text-file
hash in that document is SHA-256 of the file bytes with each CR LF byte pair
and each remaining lone CR replaced by LF, so CR LF, CR and LF line breaks hash
identically. Other bytes are hashed unchanged, and no encoding is decoded. The
same text checked out with LF or CRLF therefore has one hash. Only JSON `true`
and `false` are accepted.

The property applies to these hashes:

| Document | Text-file hashes |
|---|---|
| `acceptance-policy` | requirement `config_sha256` |
| `source-preparation` | `files[].sha256` and `context_sources[].sha256` |
| LeanCIL analysis config | `contract_imports[].sha256` |
| [`review-decision`](#persistent-review-decisions) | `fingerprints`, and the C# source pins inside a primitive inspection's `source_context_sha256` |
| [`evidence-report`](#human-readable-evidence-reports) | `fingerprints` |

Review-decision inputs with a `.dll`, `.exe`, `.jar`, `.winmd`, `.so` or
`.dylib` extension, reference assemblies in `source_context_sha256`, and tool,
assembly and implementation pins are always raw-byte SHA-256. So is every
fingerprint TlaLink records in run, preparation or archive receipts.
Acceptance verifies the archived copy of a pinned config by its raw fingerprint.
When the policy sets `normalized_line_hashing` to `true`, acceptance then
compares that copy's normalized hash with the
requirement, so a line-ending change after a run still makes recorded evidence
stale.

`project review` and `project report` write `true`; a report uses the value of
its `--source-report` when one is given. Authored documents keep raw hashing
unless they set the property. The schema version stays 4. Older TlaLink
versions reject the unknown property rather than misreading normalized hashes
as raw ones.

`project hash --file <path>` prints the hash of an existing file using
`--normalized-line-hashing true` (default) or `false` for raw bytes. Use the
value that matches the target document's `normalized_line_hashing`. Computing a hash
does not approve the file; review its content before writing the hash into a
requirement or manifest.

An explicit `analysis-campaign` combines runs from multiple projects without
implicit latest-run discovery:

```powershell
.\TlaLink.ps1 campaign report --manifest <campaign.json> --output <campaign.md> --format summary
```

Each entry names a stable ID, project and run directory. The generated
Markdown/JSON reevaluates every run, deduplicates shared human decisions and
bounds displayed diagnostics; it does not compose proofs or authenticate
reviewers.

### Ordinary Lean theorem verification

Use a `lean-verify` stage for ordinary Lean theorems that are not Veil
invariants:

```json
{
  "id": "abstraction-proof",
  "kind": "lean-verify",
  "config": "abstraction-theorems.json",
  "timeout_seconds": 180
}
```

The `lean-verification` config declares simple explicit `.lean` source files,
the main module, required fully qualified theorem names and an explicit
`allowed_axioms` list. TlaLink uses the pinned Lean/Veil installation directly,
treats warnings (including `sorry`) as errors, checks every named theorem,
parses `#print axioms`, rejects undeclared axioms with `LN100` and archives the
`.olean`/audit closure. The positive acceptance claim is
`lean-kernel-theorems`. This establishes kernel checking of those declarations,
not C# correspondence, fairness or model adequacy.

### Code-adjacent component authoring

An `analysis-project` can declare inline stages or explicitly import component
files. The maintained example projects all use components: the
[component example](examples/Components/README.md) is the smallest, with a root
project, verification declarations beside the C# code they describe, and shared
input sets and execution profiles.
There is no directory scanning, arbitrary templating or implicit component selection.

| Declaration | Meaning |
|---|---|
| Root `components` | Explicit component file paths, relative to the root document |
| Scenario `components` | IDs of imported components whose stages belong to that scenario |
| Root `input_sets` | Explicit `project-input-sets` document paths |
| Root `execution_profiles` | Explicit `project-execution-profiles` document paths |
| Component `components` | Optional explicit child-component file paths; selection still uses component IDs |

All documents use schema 4 and their explicit kind. A `project-component` declares
`id`, `stages`, optional `obligations` and `check_obligations`. Paths inside each
component resolve relative to that component file, not the root or working directory.
Requirements remain in the independently authored acceptance policy.
Dependencies use the unchanged stage IDs across the assembled scenario.
Reviews and check declarations are project-wide; importing a component does not
grant acceptance or silently narrow its source scope.

An input-set document declares `sets`, each with an `id` and explicit `inputs`.
Reviews reference set IDs through `input_sets`, optionally adding inline `inputs`.
Set paths resolve against the set document; equivalent review input identities are
deduplicated using the host comparer. Input sets do not discover files with globs.

An input set may additionally declare `prepared_sources`, an explicit list of
`prepared-sources.json` ledger paths. Authoring expands each ledger into the
ledger itself and its declared output files, relative to its own directory.
This replaces manually repeated output paths without directory discovery.
The ledger is included in authoring fingerprints and supports archived
composition with the ordinary source reader. This file-list expansion does
not validate preparation semantics, establish acceptance or authorize deletion.

An execution-profile document declares `profiles`, each with `id`, stage `kind`,
`timeout_seconds` (1..172800, that is up to 48 hours) and optional TLC/trace
`resources`. A stage selects `profile`
instead of inline timeout/resources; mixing them or selecting a different kind is
an error. Omitted `depends_on` means no dependencies. Profiles do not change native
properties, bounds, configuration approvals or acceptance requirements.

```powershell
.\TlaLink.ps1 project expand --project .\examples\Components\tlalink.project.json
.\TlaLink.ps1 project schema --output .\Results\project-schema-new.json
```

`expand` requires no backend installation. It emits a `project-expansion` containing
the normalized `expanded_project`, its declaring `project_directory` and original-byte
fingerprints of every imported authoring document. It is structural inspection,
not checker readiness; use `doctor` afterward. Optional `--output` saves
the same expansion exclusively. The expansion is not another editable project format.

`project-schema` generates JSON Schema 2020-12 from the typed authoring contracts.
Use the optional standard `$schema` property to select that schema in an editor.
This property affects editor support only; analyses do not load its URI.

Every new run saves `expanded-project.json` and archives all imported authoring bytes,
including explicitly imported but unselected components and unused shared declarations.
Independent acceptance reconstructs the expansion from those archived bytes and detects
changed, omitted or contradictory composition. Duplicate imports/IDs, missing selections,
unknown references and import cycles fail explicitly. Composition is limited to 1,000
documents, 32 child-import levels and 16 MiB per authoring document.

Start with [the maintained project](examples/Workflow/tlalink.project.json) and its
separate [acceptance policy](examples/Workflow/verification/requirements.json):

```powershell
.\TlaLink.ps1 project check --project .\examples\Workflow\tlalink.project.json --scenario lanes
.\TlaLink.ps1 project run --project .\examples\Workflow\tlalink.project.json --scenario lanes --output .\Results\lanes-new
.\TlaLink.ps1 project accept --project .\examples\Workflow\tlalink.project.json --run .\Results\lanes-new --output .\Results\lanes-acceptance-new.json
```

`doctor` checks strict configuration, tool hashes, executable availability,
selected compiler settings, input existence, dependencies, capability
boundaries, required outcomes and pending/stale reviews. It does not run proofs.
`run` performs the same preflight, then executes fresh subprocesses
in dependency order, retaining independent stages after an unrelated failure.
Dependencies require a successful predecessor; expected rejection controls
should be independent stages. Existing output directories are never reused.

Use `--scenario` on `doctor` to limit backend prerequisites to the
selected scenario. Omitting it checks all scenarios; the workflow project's
Dafny scenarios then require Dafny even if the next run will select only `lanes`.
Example project manifests pin platform-specific tool paths/hashes. On another
host, create a separate project with the explicitly selected local distributions;
do not change approved requirements or configuration pins to clear a failure.

The project has three representative scenarios: `credits` (all explicit oracle
cases), `lanes` (native TLC followed by a compiled entity-aware causal trace),
and `cancellation` (cleanup observations and a specifically rejected unsafe
proof). These are synthetic tooling examples, not consumer acceptance policies.
The cancellation scenario deliberately requires an explicit adapter review.

Project paths, binding paths and review evidence paths resolve relative to
their declaring project/manifest, not the shell. Tool paths and SHA256 values
are explicit; there is no installation, credential lookup or implicit upgrade.
Scenario/stage/requirement/obligation IDs are stable, case-sensitive ASCII IDs.
Binding, case and correspondence IDs use the same 1..100-character letters,
digits, dots, underscores and hyphens. Case requirements use the unambiguous
`binding-id/case-id` form; IDs cannot contain its separator.
Dependencies are explicit and cycles fail preflight.

### Campaign comparison and selective next steps

Use the existing project report with every run selected explicitly:

```powershell
.\TlaLink.ps1 project report --project .\examples\Dispatcher\tlalink.project.json --run .\Results\dispatcher-tla-new --run .\Results\dispatcher-dafny-new --output .\Results\dispatcher-comparison-new.md --format summary
.\TlaLink.ps1 project accept --project .\examples\Dispatcher\tlalink.project.json --run .\Results\dispatcher-tla-new --format summary
```

Runs must belong to the selected project; generated external-P projects need
their own explicit project reports. There is no latest-run discovery.
The same `evidence-report` manifest now retains optional node `stage` records
and renders a campaign matrix: backend-specific expected/observed outcomes,
independent requirement dispositions, stage wall time, native metrics where
recorded, TLC reuse, incomplete reasons, required review statuses and each run's
separate archive/applicability/acceptance results. Missing metrics are absent,
not zero; neither elapsed time nor engine outcomes imply equivalent claims.
Named controls come from authored requirements, never filename inference.

`accept` includes typed `next_steps` in full and summary output.
Each item has `kind`, optional `stage`, `reason`, an `arguments` array and
`working_directory`. These are CLI argument vectors, not shell commands;
prepend the normal TlaLink launcher. Empty arguments mean a required
investigation/review, not an executable action.

Summary output retains at most ten next steps, with exact
`counts.next_steps`/`omitted.next_steps` totals; full acceptance output retains
all steps. Guidance never executes anything:

- Current execution with changed or pending reviews calls for review and
  `accept`, not replaying unchanged execution.
- Stale execution or incomplete stages call for scenario-selected `doctor`
  and a new scenario `run`. The suggested output directory is new.
- A current incomplete TLC stage may additionally suggest `check-stage`,
  **only** when the project declares `result_store`, retaining the authored
  budget. This optional search neither repairs the old run nor accepts it.
- Damaged/unknown archives, inconsistent evidence or changed independent
  checker expectations block automatic execution advice.
- Unexpected completed outcomes require investigation before changing
  inputs; an unchanged rerun is not a fix.

This is whole-scenario advice, not a stage-level change-impact analysis.
Non-TLC stages are not cached, no approval is carried forward, and approved
requirements/configurations are never changed by guidance.

Supported stage kinds are:

| Family | Stage kinds | Scope |
|---|---|---|
| Integrated C#/Dafny | `inspect`, `verify`, `oracle` | An explicit binding manifest, optionally including TLA+ links |
| C# regression | `csharp-regression` | A `csharp-regression` config selecting one SDK console project and exact test IDs |
| Native Dafny | `dafny-verify` | A `dafny-analysis` config selecting explicit `.dfy` roots and transitive includes |
| TLA+ | `inputs`, `tlc`, `trace` | Explicit model inputs; TLC/trace require one root model and config |
| Apalache | `apalache-typecheck`, `apalache-check`, `apalache-inductive` | An `apalache-analysis` config |
| P | `p-inspect`, `p-pchecker`, `p-pex`, `p-psym`, `p-pverifier`, `p-pobserve` | A `p-analysis` config |

Apalache and P scope comes only from their native analysis manifests.
Trace stages
select copied C# sources including their entry point; the generated standalone
project passes the trace path as the first entry-point argument, followed by
the stage's optional `arguments`. No arbitrary shell commands are accepted.
The compiler profile is explicit: net10.0 with `language_version` set to `"8"`
or `"14"`, nullable enabled, unchecked,
unsafe enabled, explicit references and optional replacement defines.
Optional `framework_references` is `"implicit"` (the default: the host
runtime's trusted platform assemblies plus `references`) or `"explicit"`
(`references` only; at least one is required). Use explicit mode when
`references` already supply a complete framework reference closure, such as a
targeting pack and its shared-framework packs, because implicit host assemblies
would otherwise duplicate their identities. Child commands receive the selection
as `--framework-references`. Trace and oracle stages execute C# on the implicit
.NET 10 framework and reject explicit mode.
Unsupported settings fail rather than approximate another build.

TLC and trace stages optionally select `"resources": {"workers": 2,
"max_heap_mib": 2048}`. Workers must be 1..64 and heap 128..65536 MiB.
Omission preserves one worker and 512 MiB for TLC, or one worker and 1024 MiB
for trace matching. `validate-trace` exposes the equivalent `--workers` and
`--max-heap-mib` options. Preflight/plan show requested and effective settings;
run stage records retain those configured settings even when a deadline/failure
interrupts execution or a dependency blocks it. Configuration is not evidence
that a blocked stage launched; actual invocation evidence remains separate.
results retain them and the native invocation, which acceptance cross-checks.
The heap is a JVM allocation limit, not a total process-memory cap or reservation.
Choose resources explicitly for the shared host; there is no automatic sizing,
fallback, arbitrary JVM flag forwarding or retry. Resource experiments use fresh
runs and unchanged logical model/configuration requirements. Timed-out and
resource-exhausted checks remain incomplete.

### Reusing completed TLC results

Every `tlc` stage runs with an explicit TLC fingerprint function, `-fp`, which
selects how TLC hashes states. Stages may set `"fingerprint": 0..130`;
omission means 0. Results and plans record it, and acceptance checks it against
the native invocation.

A project may declare `"result_store": "<directory>"`, relative to the root
project file. `run` then reuses completed TLC outcomes automatically, much like
an incremental build:

- **Key.** Each stage's key covers the bytes of the model and every module it
  imports (as resolved by SANY), the configuration, the TLA+ tools JAR, the
  pinned JDK, the semantic TLC options, the fingerprint function and the
  adapter version. It excludes workers, heap and deadline, which only decide
  whether a search completes.
- **Lookup.** Before running TLC, `run` looks up the key. A matching entry is
  verified byte for byte and copied into the new run under
  `<stage>/stored/fp-<n>`, so runs stay self-contained. Otherwise TLC runs, and
  a completed `passed` or `rejected` outcome is stored.
- **Never stored:** incomplete, timed-out or failed searches.
- **Rejections take precedence.** A stored counterexample is used for any
  fingerprint function, because an exhaustive rejection is definitive.
- **Additional passes are attached.** Passes stored under other fingerprint
  functions with the same inputs are copied in alongside the primary result.
- **`--fresh true`** runs TLC again without lookup. It still stores new
  outcomes; an existing entry is never replaced.

Entries remain valid for as long as their inputs are byte-identical: changing
an input and changing it back makes the old entry match again. Rebuilding
TlaLink does not invalidate them; only an adapter-version change does.

Run expensive searches separately, with their own budget, directly into the
store. The project's routine budget and requirements stay unchanged:

```powershell
.\TlaLink.ps1 project check-stage --project .\tlalink.project.json --stage <tlc-stage> --fingerprint 3 --workers 16 --max-heap-mib 16384 --timeout 14400
```

`check-stage` accepts deadlines up to 48 hours, the same ceiling as stage and
profile `timeout_seconds`. A deadline is a process wait timeout, not a wall-clock
end time: on Windows it does not advance while the host sleeps or hibernates, so a
suspended run resumes with its remaining budget. It reports `stored`,
`already-stored` or `incomplete` (exit 2) and never accepts requirements.
`doctor` lists the stored outcomes available for each TLC stage. In run
summaries, each stage reports `reused` and the top-level `reuse` reports the
counts.

Acceptance revalidates every copied entry:

- its files, key and location;
- that its key material describes the current declaration;
- that every key input matches the run's recorded inputs.

Reused primary evidence is checked against its own recorded budget, not the
routine one. A reused pass satisfies requirements exactly as a fresh one does,
because it is the same native evidence.

TLC exhaustion can miss states when two states share a fingerprint. Repeating a
search with independent fingerprint functions reduces that risk. A passed
`tlc` requirement may therefore set `"fingerprint_functions": N`, which requires
passes under N distinct fingerprint functions for the same key. Expected
rejections need only one counterexample.

The store is a cache. Runs never depend on it, because reused evidence is copied
into them, so deleting it only forces re-execution. To plan stale-entry cleanup,
use the existing guarded retention workflow with an `evidence-retention`
manifest that declares `result_projects`:

```json
{
  "schema_version": 4,
  "kind": "evidence-retention",
  "pins": [],
  "review_projects": [],
  "result_projects": ["tlalink.project.json"]
}
```

Select `<result_store>/tlc` as `gc --store`, not the containing result store.
The manifest paths are relative to the manifest. Each result project must name
that same result store. Include every project whose current results should be
kept; this is explicit trusted scope, not automatic discovery of other users.
The planner resolves current model closures through SANY and computes their
current family keys. It retains all fingerprint functions in matching families.
An unmatched family may be a candidate, subject to pins, grace and the usual
snapshot/byte/directory-handle guards. No time-based expiry applies to matching
families. Missing projects/tools, parse errors, malformed or changed entries,
unknown folders and active `.work-*` directories block collection.

Planning remains read-only. Actual Windows deletion still requires a saved full
plan, offline writers, `--exclusive true` and a new receipt; see
[guarded application](#explicit-guarded-application-windows). Applying a stale
plan fails rather than weakening the checks. The store is never automatically
pruned by `run`, and result families cannot use protected-consumer catalogs.

### C# regressions and standalone Dafny proofs

Regression `arguments` are opaque strings. Optional `path_arguments` lists
distinct zero-based argument indices that represent input files. Those arguments
resolve relative to the regression configuration, are included in its pinned
input closure, and are passed as absolute paths only at execution. For example,
`"arguments": ["selection", "scope.json"], "path_arguments": [1]` leaves
`selection` unchanged and pins the config-relative `scope.json`. The independent
reader checks the same resolved invocation and file closure.

[The evidence-stage project](examples/Evidence/tlalink.project.json) is an independently
authored arithmetic example. Its correspondence review deliberately starts
pending: successful tests and a Dafny proof do not supply that review.

```powershell
dotnet restore .\examples\Evidence\src\Increment\Regression.csproj --configfile .\NuGet.Config
.\TlaLink.ps1 project check --project .\examples\Evidence\tlalink.project.json --scenario arithmetic
.\TlaLink.ps1 project run --project .\examples\Evidence\tlalink.project.json --scenario arithmetic --output .\Results\arithmetic-new
.\TlaLink.ps1 project accept --project .\examples\Evidence\tlalink.project.json --run .\Results\arithmetic-new
.\TlaLink.ps1 project report --project .\examples\Evidence\tlalink.project.json --run .\Results\arithmetic-new --output .\Results\arithmetic-report.md
```

Restore is a separate setup step. Regression execution builds with `--no-restore`
and `--no-incremental`; it does not install packages or formal backends.
A `csharp-regression` config declares `schema_version`, `kind`, `project`,
explicit `sources`, `compiler`, exact `tests`, additional pinned `inputs`,
entry-point `arguments`, and optional `configuration` (`Debug`, the default, or
`Release`). Paths resolve from the config. The regression compiler profile is
independent of the trace/Roslyn profile: net10.0 or net10.0-windows, C# 8 or 14,
nullable enable/disable, explicit checked/unsafe flags, exact `defines`
(including SDK/configuration symbols) and explicit additional references.
The SDK build supplies its implicit framework, so `framework_references` must
remain `"implicit"`.
Actual sources must match the declared sources plus SDK-generated assembly-info,
framework-attributes and global-usings files. Single-target SDK console projects
are supported; arbitrary shell commands and testhost/TRX guessing are not.

The harness entry point receives `<new-observations.json> <selection.json>`
followed by the config's arguments. Selection is schema-4
`regression-selection` with an ordered `tests` array. The harness writes one
schema-4 `regression-observations` document with:

- `complete`: all selected cases completed.
- `binary` and lowercase `binary_sha256`: the actual loaded entry assembly.
- `selection`: the exact selection array.
- `results`: one `{id, status, message}` per selected test. Status is `passed`
  or `failed`; a failure requires a nonempty message.

Complete passing observations require exit 0; complete assertion failures
require exit 1 and emit `CS100`. Missing/duplicate/skipped/partial results,
wrong binary, unknown output, deadlines and contradictory exits are incomplete.
Requirements independently pin the config, exact `tests` and the claim
`selected-csharp-regressions` (or `not-established` with `CS100` for controls).
The build project, harness, compiler/source generators and OS/runtime are
trusted. Compiler-time inputs, references, context, imports, analyzer/config
files and the frozen ordinary runtime-output files are captured, not a full
MSBuild workspace or authenticated loaded dependency closure. Absent optional
configuration probes are retained as `missing_build_inputs`; later appearance
is applicability drift. Retention uses a null `expected_sha256` for such
expected absences rather than inventing an input hash.

A `dafny-analysis` config contains current schema/kind and explicit `proofs`
(`.dfy` files, not directories). Native `dafny-verify` stages use the selected
Dafny 4.11.0 distribution, authoritative transitive-include resolution,
verification with included files, and assumption audit. No C# binding or oracle
is required. Requirements pin the config and claim `dafny-contracts` (or
`not-established` with `DF100` for verifier controls). Audit findings, parser/tool
failures and budgets cannot satisfy verification or assertion rejection.
For compound controls, optional requirement `diagnostic_count` pins the exact
number (1..1000) of matching code/text diagnostics. One failed assertion cannot
stand in for several required negative controls.

`check-dafny ... --format summary` exposes the same `proof_diagnostics` stored
in `dafny-result`. `verified_obligations` and `errors` are the native terminal
summary counts, null if missing/ambiguous; they are not C# coverage counts.
`observed_goals`/`omitted_goals` count native error-diagnostic entries, and
`goals` retains `severity`, `source`, `error_id`, `message`, native `location`
and bounded `related_information` with `omitted_related_information`.
Locations preserve native `filename`, `file_path`, `uri` and zero-based
`range.start/end.{line,character}`; URIs are not filepaths. Related messages
may omit a location; it remains null without changing the native proof outcome.
At most 100 goals,
10 related entries per goal and 2048 characters per message are retained.
Complete native JSON logs remain archived. `read-dafny` reconstructs these
fields from those logs, without interpreting Dafny expressions or promoting
parser/resource errors to completed rejections. The native `LeakedCredit.dfy`
terminal-credit control checks a failed postcondition; a separate malformed
source control must remain incomplete. Use `--core` for diagnostic-parser and
summary tests and `--evidence` for the native Dafny control.
The verifier also archives native `dafny-verification.csv` using Dafny's
supported `--log-format csv` (without assertion isolation). `proof_timings`
retains `observed_efforts`, `omitted_efforts` and at most 100 native named
`efforts` with `name`, `outcome`, `duration_seconds`, `resource_count` and
`random_seed`. These time named verification efforts, not individual error
messages; CSV supplies no source ranges. No time is assigned to a diagnostic
by declaration spelling. Readers reconstruct the exact bounded CSV projection.
Missing CSV leaves timings null, including early frontend failure.

Direct commands are `check-regression --config ... --output ... --timeout ...`
and `check-dafny --config ... --dafny ... --output ... --timeout ...`.
`read-regression --result ... --current true|false` and
`read-dafny --result ... --current true|false` independently reread the native
evidence without rerunning it. They report archive consistency, semantic
consistency and optional current applicability; acceptance remains separate.
Artifact paths in these receipts are native, stage-relative paths.

Project `report` accepts repeated explicit `--run` directories. It independently
evaluates each against the selected project/policy and saves normal acceptance
snapshots, one `evidence-report` manifest (`<output>.json`) and Markdown/Mermaid.
Command-error summaries retain the single `run` path or ordered `runs` list for
multiple explicit inputs, without hiding the underlying diagnostic.
No run is selected implicitly, merged into another, or treated as a theorem
composition. Presentation freshness does not replace the separately recorded
per-run archive/applicability/acceptance results. Source dispositions are not
invented, and reports are not automatic retention roots. Custom source-region
presentation continues to use the ordinary explicit report manifest.

Use `--source-report authored-report.json` to compose an ordinary
`evidence-report` presentation manifest with those project-run nodes. Its title,
scope, nodes, source dispositions, assumptions and gaps remain explicitly
authored; all paths resolve against the declaring presentation file.
For a fresh runtime-selected inventory, supply `--source-inventory inventory.json`
and declare exactly one `source_inventories` entry with `"inventory": null`.
The tool pins and binds that one slot, but never replaces an existing declared
inventory or updates approved source hashes to clear drift.

### Declared check coverage

Unused tool pins may be omitted from `tools`; selected stage kinds still require
their own pinned tools. Optional compiler `defines` may be omitted (no additional
symbols); compiler `references` and the supported compiler profile remain explicit.

Projects may declare `check_obligations` separately from review obligations:

```json
"check_obligations": [
  {"id": "ingress-safety", "kind": "safety", "scenario": "ingress", "requirements": ["inductive-safety"]},
  {"id": "ingress-progress", "kind": "progress", "scenario": "ingress", "requirements": ["conditional-progress"]}
]
```

Each declaration names `safety`, `deadlock` or `progress`, one scenario and
acceptance requirement IDs in that scenario. This single representation is used
by preflight and acceptance; obligations are never inferred from stage names.
An empty requirement list explicitly records an unmapped obligation.
`doctor` reports `check_coverage` as `mapped` or `missing`; missing mappings
return 2 and block `run` before its output directory is created. Acceptance also
rejects missing mappings. Scenario selection limits reporting to that scenario.
Projects without declarations acquire no implicit temporal/deadlock obligations.

The coverage profile maps positive TLC requirements to all three kinds
and positive Apalache bounded/inductive requirements to safety only. Typechecking,
trace matching and rejection controls cannot discharge those positive obligations;
other native backends retain their separate claims rather than being guessed
equivalent. `mapped` means a compatible required check is selected, **not** that
the property is proved. Review the pinned TLC configuration's exact properties,
deadlock setting, bounds and fairness: this report does not infer their semantics
or compose a theorem across checks. Acceptance still requires their actual evidence.

### Execution is not acceptance

Acceptance rejects undeclared or duplicate run stages with structured workflow
diagnostics, including when a receipt is paired with the wrong project. A
project mismatch is not permission to reinterpret its stages or accept its
results.

Use `--format summary` for the common agent/operator status view without filtering
large provenance objects. It emits schema-4 `command-summary` JSON with the
original `result_kind`, distinct readiness/execution/archive/applicability/
acceptance statuses, native claims, stage outcomes and timings, required-check
coverage, requirement results, diagnostics and receipt locations. TLC run stages
include native state counts, search depth and the optimistic fingerprint omission
estimate when reported; missing native statistics stay null, never invented zeros.
Statistics do not establish exhaustion or collision freedom.

For `accept`, summary `worklist.groups` separates incomplete/missing
stage evidence, shared nonaccepted reviews, other unmet requirements and remaining
diagnostics grouped by code/severity. Each group has a `next_action`, exact `count`,
up to ten `items` and an exact `omitted` count. Review items count distinct affected
stages and requirements; they never infer approval from passing checks.
Remaining diagnostic groups include one original example per code/severity;
warnings remain warnings and do not change an accepted verdict.
Expected completed rejection controls are not work items merely because they
rejected. Incomplete-stage items do not infer a timeout or its cause.

Acceptance summaries preview at most three diagnostics, requirements, review
statuses and check-coverage rows; top-level `counts`/`omitted` describe these lists.
Nested missing-reason and check-reference previews also stop at three and report
omissions. Requirement/review status counts and diagnostic severity counts retain
the full totals. `next_actions` contains the grouped worklist actions, not one
repetition per diagnostic. Use default full JSON or `--output` for every detail.
These limits apply to acceptance summaries, not to the saved acceptance receipt.

TLC `doctor` and `run` preflight use the same authoritative SANY
parse/freshness gate, pin transitive imports, and reject invalid models before
creating a run directory. A ready plan does not execute TLC or prove that native
configuration evaluation will succeed.

```powershell
.\TlaLink.ps1 project check --project .\examples\Workflow\tlalink.project.json --scenario lanes --format summary
.\TlaLink.ps1 project run --project .\examples\Workflow\tlalink.project.json --scenario lanes --output .\Results\lanes-new --format summary
.\TlaLink.ps1 project accept --project .\examples\Workflow\tlalink.project.json --run .\Results\lanes-new --format summary
```

This is presentation only, not an evidence document: `run.json`, native results
and any explicit `--output` receipt retain their full formats. Independent readers
do not accept a summary in place of evidence. Exit codes and classification are
unchanged, including errors. Full JSON remains the default for automation needing
fingerprints, inventories, invocations or complete recorded packets.

`run` exit 0 means all declared stages **completed**, including any completed
rejections; it never means the requirements were accepted. Incomplete/blocked
stages, changed inputs and process deadlines return 2. Each stage records its
own outcome. `accept` rechecks archived input bytes, current inputs,
artifact hashes, stage consistency, exact required bindings/case IDs,
diagnostic-specific negative controls and current review decisions.
TLC/trace requirements independently pin `config_sha256`, hashed according to
the policy's [`normalized_line_hashing`](#normalized-line-hashing), covering the exact
approved properties, bounds, fairness selection and reductions. Removing a
property or weakening a bound cannot silently become acceptable on a new run;
it requires an explicit policy change.

Negative requirements can additionally set `diagnostic_text` to a nonempty
literal, case-sensitive message fragment, for example
`"diagnostic": "TLC2110", "diagnostic_text": "Invariant Ownership is violated."`.
The code and text must match the **same** diagnostic. This distinguishes a
targeted mutant from an unrelated invariant failure with the same native code.
It does not parse model expressions or replace approved configuration pins.
Text selectors are valid only for rejected outcomes with an explicit code.
Use the actual native diagnostic: a named temporal rejection can report
`TLC2116` and `Temporal property Settles was violated.`, rather than the grouped
`TLC2114` temporal message. Do not substitute a generic rejection or change
properties/configuration pins to make a negative control pass.
Summary acceptance output includes current review status separately from the
recorded disposition/reviewer/rationale; a stale accepted decision stays stale.

Acceptance exit 0 means the declared requirements are satisfied, 1 means
rejected/inconsistent evidence or unsatisfied requirements, and 2 means stale
or incomplete evidence. Expected build failures and timeouts cannot satisfy
rejection controls. Archive consistency, current applicability, execution,
individual outcomes and acceptance remain separate fields.
Here `current_applicability` describes the run inputs. A pending, rejected or
stale required review is separately reported in the review status and leaves a
requirement unsatisfied (`WF015`, exit 1) even when run inputs are current.
If run inputs also changed, their stale-evidence diagnostic instead makes the
exit 2. Do not infer review approval from current run applicability.

Before rerunning a scenario, use `accept` on its existing run. Changes to files
declared only as required review inputs affect review freshness, not execution
applicability. New runs do not pin these files as execution inputs. Acceptance
also recognizes review-only pins in completed runs when validated stage
evidence supplies the execution closure; `changed_review_inputs` lists changed
or removed files whose execution checks were exempted. Archive bytes remain
strictly checked. A file also used by a stage, compiler context or selected
primitive remains an execution input. Unknown or invalid closures remain
conservative.
This does not rerun or cache native work, renew reviews or imply acceptance.
The existing TLC result store is still the only native execution reuse mechanism.

#### Automatic review-policy reassessment

Use the ordinary commands; there is no bypass flag or separate update command:

```powershell
.\TlaLink.ps1 project accept --project .\tlalink.project.json --run .\Results\existing-run --output .\Results\reassessment-new.json --format summary
```

`accept` and project `report` automatically reconstruct the recorded
project from archived authoring and independently check its saved expansion.
When project/policy bytes changed, they compare the run's selected normalized
scenario, its check-coverage declarations and every requirement for that
scenario with only its `reviews` list excluded. Review obligations, review
storage and the policy document's path may differ; selected stages,
dependencies, source/model/config selections, shared compiler context, tools,
result store, resources, budgets, primitive uses and every selected
non-review requirement field must remain identical. Other scenarios and their
requirements may be added, changed, removed or reordered without invalidating
this run. The comparison remains conservative about shared settings, list
order within the selected projection and path spelling.

The typed `policy_reassessment` result is retained in full acceptance receipts,
summaries and project report acceptance snapshots:

- `unchanged`: recorded/current authoring and policy identities match.
- `review-only`: the validated archived execution definition and non-review
  requirements match; the explicitly authored current review policy is evaluated.
- `scenario-equivalent`: the selected scenario and requirements match, but
  other scenarios or their requirements changed. This grants no evidence or
  approval for those other scenarios.
- `incompatible`: an execution definition or checker expectation changed.
- `unavailable`: archived comparison material is missing or invalid.

It includes recorded/current project, policy and authoring hashes, two explicit
compatibility judgments and bounded changed-area labels. This classification
does not replace `archive_status`, `current_applicability` or `acceptance_status`.
A file also consumed by native execution remains an execution dependency even
when it is project/policy authoring. Unknown stage closures do not receive
exemptions. Missing or corrupted archived files still fail integrity checks.
Unknown JSON fields are rejected, not projected away. Every archived imported
authoring file remains integrity-checked, including unselected components.

Review consolidation therefore can leave execution applicability `current`
while acceptance remains `not-accepted` because the replacement review is
`pending`. Current obligations, origins, claims, assumptions, input bytes and
decisions are checked normally; old IDs and agent decisions cannot grant a new
human approval. The current policy is an explicit trusted authoring input:
reassessment does not authenticate or authorize its edits.

The original run, outcomes and input archive are never rewritten. A new
acceptance receipt identifies both policies and the unchanged run hash.
This is reevaluation of existing evidence, not execution reuse for additional
backends or permission to change properties/configuration pins to fit results.

Keep caller path spelling consistent across a campaign. Native build tools can
embed it in generated configuration, assemblies and debug information; changed
bytes remain actual drift even when the host considers the paths equivalent.
Likewise, stored key bytes retain their original path spelling. Acceptance uses
the host comparer for filepath lookups, not case-folded metadata IDs or rewritten
historical paths. Shared build outputs can stale earlier compiler observations;
recollect affected observations rather than treating those outputs as review-only.

### Persistent review decisions

Review decisions live outside the project/run files so review after execution
does not itself invalidate the run. For example, after inspecting the actual
cleanup adapter and evidence:

```powershell
.\TlaLink.ps1 project review --project .\examples\Workflow\tlalink.project.json --obligation cleanup-adapter --reviewer "<alias>" --rationale "<review findings>" --evidence "..\..\Results\cancellation-new\cleanup\result.json"
```

Evidence paths above are project-relative. New decisions serialize evidence
and fingerprint keys relative to the project, canonicalizing and deduplicating
equivalent paths with the host path comparer. References on another Windows
drive cannot be serialized relatively and are rejected. Existing absolute
schema-4 records remain readable at their recorded identities; relocation
does not rewrite those records or make them portable.
Decisions are append-only under the configured review directory. The latest
decision is authoritative; its
claim/assumption/input identity and supporting evidence hashes must still
match. Input and evidence fingerprints follow the decision's
[`normalized_line_hashing`](#normalized-line-hashing). `project review` records `true`,
so only a content change, not a checkout line-ending difference, makes such a
review stale. Changed claims or inputs make reviews stale. Acceptance reports retain
the decisions used. Reviewer names are explicit assertions, not authenticated
identities, and accepted review is not an automatic refinement proof. A CI job
that analyzes an untrusted pull request must not treat review decisions from
that pull request's checkout as authenticated approval. Supply approval through
a protected branch, service or other external policy gate when reviewer
authenticity is required.

### Synchronization primitives

A primitive is a C# type whose instances carry synchronization state, declared
by one `primitive` manifest and checked against one abstract kind. Each
primitive is verified once in its own scenarios; caller models reuse the kind
contract by instancing its TLA+ module. Primitives replace the former reviewed
method summaries: a stateless helper is a `custom` primitive whose operations
are `pure`. Environments and synchronization regions declare the parties
outside a region and the C# files inside it, checked without a model checker.
Model stages list the environment obligations and fairness their results
assume, and trace stages compare primitive state through `state_mapping`. The
design and what remains (per-component trace projection) are in the
[proposal](docs/proposals/synchronization-primitives.md). See the runnable
[synthetic example](examples/Primitives/README.md).

#### Kind library

TlaLink ships one module per kind under `primitives` beside the tool
(`src/tlalink/Tla/Primitives` in a checkout). The interface is fixed by
[section 4.1](docs/proposals/synchronization-primitives.md#41-kind-module-interface):
`CONSTANT Instances` plus kind constants, one `VARIABLE state`, `Init`,
`TypeOK`, `Invariant`, actions taking the instance first, `Can<Wait>` wait
predicates, `Internal(i)` and `Fairness`. Every action `A` also has pure
`AEnabled(s, i, ...)` and `AApply(s, i, ...)` operators, plus `InitState`.

| `primitive_kind` | Module | Actions | Waits |
|---|---|---|---|
| `register` | `TlaLinkRegister` | `Set`, `TrySet` | none |
| `latch` | `TlaLinkLatch` | `TrySet`, `TryFail` | `CanWait` |
| `once` | `TlaLinkOnce` | `Publish`, `Start`, `Settle` | `CanWait` |
| `admission-gate` | `TlaLinkAdmissionGate` | `Enter`, `EnterRejected`, `TryEnter`, `Exit`, `Close` | `CanWaitDrained` |
| `rundown-gate` | `TlaLinkRundownGate` | `TryEnter`, `CompleteSuccess`, `CompleteFailure`, `Close` | `CanWaitDrained`, `HasFailure` |
| `counting-resource` | `TlaLinkCountingResource` | `TryAcquire`, `Acquire`, `Release`, `Close`, `Resume` | `CanResume` |
| `channel` | `TlaLinkChannel` | `TryEnqueue`, `Dequeue`, `StartWait`, `Complete` | `CanDequeue` |
| `cancellation-source` | `TlaLinkCancellationSource` | `Cancel`, `CancelRejected`, `Dispose` | `CanWait` |
| `custom` | the manifest's `module` | declared by that module | declared by that module |

`rundown-gate` differs from `admission-gate` by treating successful and failed
settlement as distinct actions and retaining sticky aggregate failure state.
It models ownership and quiescence, not exception identity, callback internals
or unconditional progress when admitted work never settles.

`critical-section` is a proposal concept for lock regions, not a manifest
kind. Callers substitute their own variable and sets, for example
`Gate == INSTANCE TlaLinkCountingResource WITH Instances <- {"g"}, Waiters <- Senders, Capacity <- [i \in {"g"} |-> 1], state <- gate`.

#### Manifest

```json
{
  "$schema": "../../../../schemas/project.schema.json",
  "schema_version": 4,
  "kind": "primitive",
  "id": "permit-gate",
  "type": "T:PrimitivesExample.PermitGate",
  "sources": ["..\\..\\src\\PermitGate.cs"],
  "primitive_kind": "counting-resource",
  "operations": [
    { "member": "M:PrimitivesExample.PermitGate.#ctor(System.Int32)", "role": "create" },
    { "member": "P:PrimitivesExample.PermitGate.Available", "role": "query" },
    { "member": "M:PrimitivesExample.PermitGate.TryAcquire", "role": "try-acquire", "actions": ["TryAcquire"] },
    { "member": "M:PrimitivesExample.PermitGate.AcquireAsync", "role": "wait", "actions": ["Acquire", "Resume"], "wait": "CanResume" },
    { "member": "M:PrimitivesExample.PermitGate.Release", "role": "release", "actions": ["Release"], "precondition": "ReleaseEnabled" },
    { "member": "M:PrimitivesExample.PermitGate.Close", "role": "close", "actions": ["Close"] }
  ],
  "guarantees": ["signals-async", "fifo-waiters"],
  "verification": { "scenarios": ["permit-gate"], "inspection": "permit-gate-inspection" },
  "assumptions": ["Each successful TryAcquire or completed AcquireAsync is paired with exactly one Release by its owner."],
  "limits": ["Inspection is not machine-checked implementation refinement."]
}
```

| Field | Rule |
|---|---|
| `id` | Stable ID, unique among the primitives of one correspondence scope. |
| `type`, `sources` | A `T:` documentation ID resolved with Roslyn and the project compiler profile in at most 1000 explicit `.cs` files relative to the manifest. With sources, the type must be declared in them (a source primitive); `sources: []` declares a [library primitive](#library-primitives) over a referenced metadata type. |
| `primitive_kind` | One kind above. `module` (a `.tla` path relative to the manifest) is required for `custom` and rejected otherwise. |
| `operations` | For a source primitive, every public, internal or protected internal method, constructor, operator and property declared by the type, exactly once, by `M:`/`P:` ID. Compiler-generated members and nested types are excluded; unknown members are errors; visible non-constant fields and events are rejected. Asynchronous and `Task`-returning members are allowed. A library primitive lists the members a region uses. |
| `role` | `create`, `query`, `acquire`, `try-acquire`, `release`, `signal`, `wait`, `close`, `complete`, `enqueue`, `dequeue` or `pure`. State-changing roles (`acquire` through `dequeue`, except `wait`) need at least one action. |
| `actions`, `fails`, `wait`, `precondition` | Kind-module operator names. `actions` are in order, and a trailing `?` marks a conditional step; `fails` lists the actions modeling exceptional outcomes; `wait` names the wait predicate and is required exactly for `wait` operations; `precondition` names an operator the caller must establish. Each must resolve through SANY to a parameterized operator defined in the kind module. |
| `inline_callbacks` | Optional `true` on an operation that can run foreign code on the caller's stack, for example a queue completion that runs discard callbacks or a run-once operation that starts the shared action inline. Rejected on `create` and `query` operations; required on a `cancellation-source` operation that maps to `Cancel`. |
| `guarantees` | Unique entries of `signals-async`, `non-blocking`, `fifo-waiters`, `cancellable-wait`. |
| `verification` | Up to 100 project scenario IDs that verify the primitive, each with a TLC/trace stage directly using it (at least one for a source primitive), and one existing review obligation. |
| `depends_on` | Other primitive IDs in the same scope; unknown IDs and cycles are errors. |
| `assumptions`, `limits` | Nonempty entries; at least one limit. Carried into acceptance results and reports. |
| `state_mapping` | Optional, source primitives only: 1..100 entries mapping a field of the kind's `View(i)` projection to a one-line C# expression over the type's own state (see [trace capture](#trace-capture-through-state_mapping)). Fields the type does not represent may be omitted; they are not compared. |
| `state_lock` | Optional with `state_mapping`: the `F:` ID of a readonly reference-type instance field of the type; snapshots evaluate the mapping inside `lock` on it. |

Unknown or duplicate properties are rejected.

A schema-4 `correspondence-scope` declares its primitives and, optionally, a
[synchronization region](#synchronization-regions):

```json
"synchronization": {
  "primitives": ["..\\primitives\\permit-gate\\primitive.json"]
}
```

`primitives` lists 1..1000 unique existing manifest paths relative to the
scope (it may be empty beside a region).

#### Library primitives

A primitive with `sources: []` declares a type from a compiler reference, for
example a `cancellation-source` over `T:System.Threading.CancellationTokenSource`.
The type must resolve to exactly one metadata type and each declared member to
one of its methods or properties, or to a member it inherits from a base type
or an implemented interface (for example `M:System.IDisposable.Dispose`). A use
is classified by the receiver's static type when that is a declared library
primitive or environment type, so `source.Dispose()` matches the inherited
declaration. Completeness is over the members a region
uses (`SR101` reports others), not all members. `verification.scenarios` may be
empty: support is the inspection plus any listed scenarios, and every listed
guarantee stays outstanding because there are no sources to check.

#### Environments

One `environment` manifest per party outside a region:

```json
{
  "$schema": "../../../../schemas/project.schema.json",
  "schema_version": 4,
  "kind": "environment",
  "id": "chunk-sink",
  "environment_kind": "interface",
  "types": ["T:PrimitivesExample.IChunkSink"],
  "operations": [
    { "member": "M:PrimitivesExample.IChunkSink.WriteAsync(System.ReadOnlyMemory{System.Byte})", "role": "submit" }
  ],
  "obligations": ["Every WriteAsync call completes or faults; it never waits for another Uploader operation."],
  "evidence": []
}
```

| Field | Rule |
|---|---|
| `environment_kind` | `interface` (code outside the region implementing a type the region calls) or `consumer` (code calling into the region or reading what it produces). The scheduler is built in and cannot be declared. |
| `types` | 1..100 unique `T:` IDs, each resolving to exactly one source or referenced (metadata) type, for example `T:System.IO.Pipelines.PipeWriter` through a compiler reference. |
| `operations` | 1..1000 unique `M:`/`P:` members of those types or of their base types and interfaces (for example `M:System.IDisposable.Dispose` for an interface that extends `IDisposable`), with a `role` from the primitive roles plus `submit`. A use is classified by the receiver's static type when that is a declared type. Only members the region uses must be declared. `lock_safe: true` marks an operation whose synchronous part may run inside a declared lock: it does not block, take region locks or run region code inline. |
| `module`, `actions`, `wait` | Optional `.tla` contract relative to the manifest. `actions` and `wait` name operators that SANY must resolve in it; they require a module. |
| `obligations` | 1..100 nonempty statements the region relies on. They are assumptions, listed in plans and in project reports of synchronization stages. |
| `evidence` | Up to 100 unique project scenario or stage IDs supporting the obligations; unknown IDs are errors at project load. Without evidence the obligations are reported as unsupported assumptions. |

#### Synchronization regions

```json
"synchronization": {
  "region": ["..\\src\\Uploader.cs"],
  "primitives": ["..\\primitives\\permit-gate\\primitive.json"],
  "environments": ["..\\environments\\chunk-sink\\environment.json"],
  "locks": [
    { "field": "F:Demo.Connection.stateLock", "may_hold": ["F:Demo.Connection.tableLock"] },
    { "field": "F:Demo.Connection.tableLock", "indexed_by": "T:Demo.Connection" }
  ],
  "spawns": [{
    "site": { "symbol": "M:Demo.Connection.Start", "syntax": "InvocationExpression", "tokens": "Task.Run(this.PumpAsync)" },
    "disposition": "joined",
    "reason": "CloseAsync awaits the stored pump task."
  }],
  "waits": [{
    "site": { "symbol": "M:Demo.Connection.CloseAsync", "syntax": "AwaitExpression", "tokens": "await this.pump.ConfigureAwait(false)" },
    "kind": "join",
    "reason": "Joins the pump spawned by Start."
  }]
}
```

| Field | Rule |
|---|---|
| `region` | 1..1000 unique existing `.cs` files relative to the scope. A scope with a region may declare no formal `targets`. `environments`, `locks`, `spawns` and `waits` require a region unless empty. |
| `environments` | Up to 1000 unique environment manifest paths. |
| `locks` | Every `lock` target in the region: unique `F:` fields declared in the region. `may_hold` lists other declared locks that may be acquired while this one is held (`[]` or omitted: none); the graph must be acyclic. `indexed_by` is a `T:` owner type (used by later model instances). Unresolved or unused locks are `SR105`. |
| `spawns` | One entry per spawn site: a `site` using the typed source selector of `bind` entries (`symbol`, `syntax`, `tokens`, `match`, `expected_matches`), `disposition` `joined` or `detached`, and a nonempty `reason`. An entry matches a site that its selected node contains within the same statement. |
| `waits` | Explicit dispositions for awaits that are not declared waits: a `site` selector (an `AwaitExpression`, or the statement of an `await foreach`/`await using`), a `kind` (`join`, `timer`, `yield` or `external`) and a `reason`. |

Waits and spawns are scope-owned dispositions rather than formal `exclude`
entries: region checks run without models and their sites belong to the region,
not to a formal target.

Every optional list of a region declaration (`environments`, `locks`,
`may_hold`, `spawns`, `waits`) and the scope's `omissions` may be omitted or
empty; both mean "none" and are at most 1000 entries. Only `region` needs at
least one file, and `primitives` at least one manifest without a region.

Primitive types declared inside a region file, for example a nested class, are
exempt from region rules inside their own declarations; their guarantee checks
apply instead. Everything else in a region file is region code, including
lambdas passed to spawns.

#### Region diagnostics

Every region diagnostic is an error with a file:line location, the documentation
ID of the enclosing member and a precise message (`Connection.cs:41:
M:Demo.Connection.TrySend(System.Int32): ...`). Scope-level findings start
with the scope file name.

| Code | Check | Rule |
|---|---|---|
| `SR100` | Raw synchronization | Outside declared primitive bodies, any use of `Interlocked`, `Volatile`, `volatile` fields, `Monitor`, `Lock`, `SemaphoreSlim`, `Semaphore`, `Mutex`, `EventWaitHandle`, `ManualResetEvent(Slim)`, `AutoResetEvent`, `CountdownEvent`, `Barrier`, `SpinLock`, `ReaderWriterLock(Slim)`, `TaskCompletionSource` (generic and not), `ManualResetValueTaskSourceCore`, `System.Threading.Channels` types, an `IValueTaskSource` implementation, or a `lock` whose target is not a declared lock field. Declared primitive and environment types are exempt; the type of a declared lock field may be `Lock`. |
| `SR101` | Undeclared operation | A member of a declared primitive or environment type is used but not declared in its manifest, including an undeclared visible member of a source primitive. Implicit constructors of source primitives need no declaration. |
| `SR102` | Undeclared wait | An `await` (after stripping `ConfigureAwait`) that does not target a primitive operation with role `wait`, a declared environment operation, an invocation of a region method or local function, or a `Task.Run`/`TaskFactory.StartNew` spawn site, and is not covered by a `waits` disposition. Awaiting a Task-typed field, local, parameter or property, `Task.WhenAll`, `Task.Delay` or `Task.Yield` needs a disposition; `await foreach` and `await using` always do. |
| `SR103` | Lock region | Inside a declared lock, and transitively in the region methods, constructors and accessors it calls: no primitive `wait` operation; no operation declared `inline_callbacks`; no `release`, `signal`, `complete`, `close`, `enqueue` or `try-acquire` operation of a primitive that has waiters (declares a `wait` operation) unless it claims `signals-async`; environment operations only when `lock_safe`; no delegate or event invocation; nested locks only when listed in the held lock's `may_hold`. Constructors and queries are never flagged. |
| `SR104` | Spawn | A spawn site without a `spawns` entry, or a contradictory disposition (an awaited site declared `detached`; a discarded, unawaited, `async void` or `ThreadPool.QueueUserWorkItem` site declared `joined`). Spawn sites are `Task.Run`, `TaskFactory.StartNew`, `ThreadPool.QueueUserWorkItem`, `new Thread`, discards `_ = <task>`, expression statements whose value is an unawaited `Task`/`ValueTask`, and invocations of `async void` methods. |
| `SR105` | Stale declaration | A `spawns` or `waits` entry that does not resolve, selects code outside the region, or matches no (or several) sites; a wait disposition on an already declared wait; an unresolved or unused lock; an unresolved primitive or environment type or member; an environment operator SANY does not resolve. |
| `SR106` | Undischarged guarantee | A source primitive's `signals-async` or `non-blocking` static check failed. |
| `SR107` | Undeclared instance | A region field whose declared type is a declared primitive has no `instance` declaration in any TLA+ target of the scope and no formal `exclude` whose `source` selects the field. |
| `SR108` | Unbound site | An [instance site](#instances-and-sites) whose syntax no `bind` source selection of a TLA+ target declaring an instance for the site's field contains, and no `exclude` covers. Binds of other targets do not count. |
| `SR109` | Contract mismatch | A `bind` covering a site does not reference, through the declared kind instance, every non-optional action of the site's operation (`A`, `AEnabled` or `AApply`) and, for role `wait`, the wait predicate. Only binds of targets that declare an instance for the site's field are checked. |
| `SR110` | Stale instance | An `instance` whose field is not a region field of a declared primitive type, whose ID is not of its target or is used by a bind, whose `kind_instance` is not the INSTANCE definition it precedes or does not instantiate the primitive's kind module, whose model expression does not parse, or a second instance of one field in one target. |
| `SR111` | Unresolved instance receiver | A site's receiver is not a region field (a local, parameter, property, call result, field outside the region or an implicit `this`) and no `exclude` covers it. |
| `SR118` | Synchronous wait probe | A site of a `wait` operation of an `admission-gate` or `rundown-gate` primitive whose task is read through `IsCompleted`, `IsCompletedSuccessfully`, `IsFaulted`, `IsCanceled` or `Status`, and no `exclude` covers it. These kinds signal the drain in the operation that closes or empties the gate, while an implementation may complete the task just after, so such a check can observe a state the kind does not represent. Other library kinds complete their waits with their state change (a latch's state is its task), so reading their completion is an exact query and is not reported. |
| `SR200` | Incomplete | The region and primitive sources do not compile with the project compiler profile, or a TLA+ target of the scope does not resolve through SANY or its annotations do not attach; the outcome is incomplete, not rejected. |

The lock check follows region calls depth first, visiting each callee once per
`lock` statement, so recursion terminates. Lambdas and local functions are not
entered unless invoked; a called async method is checked in full, conservatively
including code after its first `await`. A primitive operation is classified by
its declared role, not by what its implementation does.

The `signals-async` check covers every `TaskCompletionSource` construction in
the primitive's declarations (a constant `TaskCreationOptions` argument with
`RunContinuationsAsynchronously`) and every instance `ManualResetValueTaskSourceCore`
field (set to constant `true` in its initializer or at the top level of every
constructor, directly or through `: this(...)`, and never reassigned or set to
anything else). `non-blocking` rejects `Wait`, `WaitAll`, `WaitAny`,
`SignalAndWait`, `WaitHandle.WaitOne`, `Thread.Sleep`/`Join`,
`SpinWait.SpinUntil`, `Task<T>.Result`/`ValueTask<T>.Result` and awaiter
`GetResult` calls, and any `await` outside an operation with role `wait`;
acquiring a `lock` is not counted as blocking. Both checks are syntactic and
may reject safe code, for example reading `Result` of a completed task.

#### Instances and sites

When a region scope has TLA+ `targets`, its models must account for every
primitive instance in the region and every place the region changes or waits
on one. These checks need SANY (the pinned TLA+ JAR) and run with the other
region checks; Dafny and P targets are not read by them.

An **instance** is a field declared in a region file whose declared type is a
declared primitive (generic instantiations included). A TLA+ target declares
the instances it models in an `instance` array, in a comment that holds only
`instance` entries and immediately precedes the INSTANCE definition of the
primitive's kind module:

```tla
(* @link {"instance":[{"id":"uploader::gate","field":"F:PrimitivesExample.Uploader.gate","kind_instance":"Gate","model":"\"g\""}]} *)
Gate == INSTANCE TlaLinkCountingResource
    WITH Instances <- {"g"}, Waiters <- Senders, Capacity <- [i \in {"g"} |-> 1], state <- gate
```

| Field | Rule |
|---|---|
| `id` | A `scope::name` ID of this target, unique among the file's instances and not used by a `bind`. |
| `field` | The `F:` documentation ID of the region field, resolved with Roslyn in the region compilation. |
| `kind_instance` | The name of the INSTANCE definition the comment precedes. SANY must resolve it to an INSTANCE of exactly the primitive's kind module (the shipped `TlaLink<Kind>` module or a `custom` primitive's `module`), at the resolved path in the target's import closure. |
| `model` | A one-line TLA+ expression (at most 1000 characters) for the instance identifier within that kind instance's `Instances`, for example `"g"` or `<<"session", s>>`. |
| `index` | Optional 1..10 unique bound names used in `model`, for fields of an owner type with many instances (one gate per session). |

The model expression is checked by parsing it through SANY as the body of an
operator over the `index` names, in a generated module that extends the
target's root module; that is a parse and level check, not a check that the
value belongs to `Instances` or that indexed owners are modeled faithfully.

A **site** is a use, in a region file, of a declared operation with role
`acquire`, `try-acquire`, `release`, `signal`, `wait`, `close`, `complete`,
`enqueue` or `dequeue` (not `create`, `query` or `pure`): an invocation or
property access whose receiver is the instance, as in `this.f.Op(...)`,
`f.Op(...)` or `this.f?.Op(...)`, awaited or not (`ConfigureAwait` is not part
of the receiver). Receivers that are not region fields are `SR111`, because
instances are fields by design and TlaLink does not trace aliases.

Sites are bound with ordinary `bind` entries: a bind **covers** a site when its
target declares an `instance` for the site's field and its resolved source
selection contains the site's syntax, so a statement-level
selector covers the sites in that statement and a member-level selector covers
every site in the member. A formal `exclude` whose `source` contains a site, or
selects the instance field (which also excludes all of that field's sites),
accounts for it instead. Bind and exclude selectors that do not resolve to
region code are ignored by these checks; ordinary link checks report them.
A bind of a target that declares no instance for the field, for example a coarser
model binding the whole method for its own correspondence, is ignored for that
field's sites: it neither covers them nor is contract-checked against them, so
every site still needs a bind of an instance-declaring target or an exclusion.

For each bind covering a site, TlaLink resolves the bound operator through SANY
and collects the kind operators it references through the declared
`kind_instance` prefix, directly or through operators it uses in the root and
extended author modules; it never descends into instantiated or kind modules.
Each non-optional action `A` of the site's operation must be referenced as `A`,
`AEnabled` or `AApply`, and a `wait` operation's predicate must be referenced;
trailing-`?` actions are optional. A multi-step operation therefore binds an
operator that composes its steps, as in `AcquirePermit(s) == Acquire(s) \/ Send(s)`.
This checks which kind operations an action uses, not that their arguments
equal the declared instance expression, the order of the steps or that the
action is reachable.

`check-synchronization` receipts and `doctor` regions (in full and in
`--format summary`) and project reports carry the coverage: each instance with
status `declared`, `excluded` or `undeclared`, its declaring instance IDs and
its counts of `bound`, `excluded` and `unbound` sites; each site with its
field, operation, receiver, location, status (`bound`, `excluded`, `unbound`
or `unresolved`) and covering binds; and each covering bind with its operator,
site count, status `matched` or `mismatch` and the kind operators it misses.
Project reports list the coverage summary and its boundary as assumptions of
the synchronization stage and excluded instances or sites as a gap. Scopes
without TLA+ targets carry no coverage.

#### Synchronization stages

A stage of kind `synchronization` names one scope with a region and takes no
models, config, sources, bindings, arguments, primitive uses or target:

```json
{ "id": "uploader-region", "kind": "synchronization", "timeout_seconds": 60, "scope": "verification\\scope.json" }
```

It runs `check-synchronization` with the project compiler profile (plus the
pinned TLA+ JAR when an environment declares a module or the scope has TLA+
targets) and records a
`synchronization-result` receipt: status `passed`, `rejected` or `incomplete`,
the region report (files, primitives with guarantee statuses, environments,
locks, site counts and, with TLA+ targets, instance coverage) and every diagnostic. Requirements use `passed`, or
`rejected` with an `SR` diagnostic, optional `diagnostic_text` and
`diagnostic_count`, like other stages; no backend claim is selected. Every
region, primitive, environment and TLA+ target input is pinned and archived. Acceptance
checks the receipt against the declared scope and the archived pins; it does
not rerun the checks, and any changed input makes the run stale. Project
reports list each environment's obligations and `lock_safe` operations as
assumptions of the stage, and an environment without evidence as a gap.

The checks also run in preflight for each region scope that a TLC/trace stage
uses a primitive from, unless the stage belongs to a verification scenario of
every primitive it uses. `doctor` lists each analyzed region under
`regions` with role `stage` or `preflight`; a failing preflight region or a
failed guarantee check makes their status `failed` (exit 1), and `run` refuses
to start. Standalone:

```powershell
.\TlaLink.ps1 synchronization check --scope .\examples\Primitives\verification\scope.json --jar .\.tools\tla\v1.8.0\tla2tools.jar --format summary
```

`--jar` is required when an environment declares a module or the scope has
TLA+ targets. `--reference`, `--define`, `--language-version 8|14` and
`--framework-references implicit|explicit` select the compiler context as with
[source inventory](#current-c-source-inventory).

Exit codes are 0 (passed), 1 (rejected) and 2 (incomplete or invalid input).

#### Stage uses

TLC/trace stages declare the primitives their model uses:

```json
"primitives": [{
  "scope": "..\\verification\\scope.json",
  "ids": ["permit-gate"]
}]
```

Component references resolve against the declaring file and are rebased into
the ordinary project expansion. Uses select declared dependencies
transitively. For a stage with uses, TlaLink adds the shipped library directory
and the folders of directly used custom modules to the SANY and TLC module
search path (`-DTLA-Library`); other stages do not get it. Preflight requires
each directly used primitive's kind module, at its resolved path, in the
consumer's native import closure, so an author module with a shipped name
cannot shadow it. Module bytes are pinned, archived and part of TLC
result-store keys like other model inputs. Import presence does not establish
that the caller uses the contract correctly: check preconditions explicitly as
authored properties at the call boundary.

`doctor` resolves every selected primitive (Roslyn type and operation
completeness, SANY operators, guarantee checks) and show its inspection status,
each guarantee's status (`discharged`, `failed` or `outstanding`) and the
outstanding ones. Pending support does not prevent exploring a model; a failed
guarantee check does. `run` archives
the resolved primitives and their inputs; acceptance summaries and
project reports show them.

#### Model-stage assumptions and fairness

A TLC or trace stage that uses a primitive from a scope with a region analyzed
in its preflight inherits that region's environments: each obligation and
`lock_safe` operation is an assumption of the stage, and an environment
without evidence is a gap, exactly as for the synchronization stage. A stage
whose configuration checks temporal properties (`PROPERTY` or `PROPERTIES`)
must also say what its liveness result assumes:

```json
"fairness": [
  { "kind_instance": "Gate", "operator": "Fairness" },
  { "assumption": "Weak fairness of every sender's AcquirePermit and Finish steps." }
]
```

| Entry | Rule |
|---|---|
| `kind_instance`, `operator` | A kind-module fairness formula: `kind_instance` names an INSTANCE definition of the stage's root model that instantiates the kind module of a primitive the stage uses, and the configuration's `SPECIFICATION` formula must reference `kind_instance!operator`, directly or through author-module operators (the SANY reference closure of [contract checks](#instances-and-sites)). |
| `assumption` | Author fairness as text, for example weak fairness of named actions or of an environment consumer. Trusted, not checked. |

`fairness` holds 1..100 unique entries, each exactly one of the two forms, and
is accepted on TLC and trace stages only. The configuration directives are read
token by token after removing comments; constant values are skipped.

| Code | Rule |
|---|---|
| `SR112` | Missing fairness: the configuration checks temporal properties and the stage declares no `fairness`. |
| `SR113` | Unused fairness: the stage declares `fairness` but its configuration checks no temporal property. |
| `SR114` | Unresolved fairness: a `kind_instance` is not an INSTANCE definition of the root model, instantiates no kind module of a used primitive, or is not referenced through the `SPECIFICATION` formula (or the configuration has none). |
| `SR115` | Symmetry with liveness: a TLC stage's configuration declares `SYMMETRY` and checks temporal properties. TLC symmetry reduction is unsound for liveness; check those properties in a stage without `SYMMETRY`. Symmetry stays available to safety and deadlock stages. |

These run in preflight: `doctor` reports them with status `failed` (exit
1) and `run` refuses to start. `doctor` lists each model stage's
`assumptions` (temporal properties, symmetry, fairness, environments with
obligations, `lock_safe` operations and support, and gaps); `run` records them
in `run.json`, acceptance results copy them (and reject a run whose recorded
fairness differs from the declaration) and project reports list them on the
stage node, with the sentence that its temporal properties are conditional on
them. Trace validation does not check temporal properties, so a trace stage's
fairness only describes the model; reports say so as a gap.

#### Trace capture through state_mapping

Each kind module exports `View(i)`, a record of scalar projections of one
instance's state:

| Kind | `View` fields |
|---|---|
| `register` | `value` |
| `latch`, `once` | `status` (string) |
| `admission-gate` | `count` (int), `closed`, `signaled` (bool) |
| `rundown-gate` | `active` (int), `closed`, `signaled`, `failed` (bool) |
| `counting-resource` | `available`, `waiting` (queued waiters a grant can still reach; zero once closed), `granted` (int), `closed` (bool) |
| `channel` | `items` (int, queue length), `completion` (string), `waiting` (bool) |
| `cancellation-source` | `requested`, `disposed` (bool) |
| `custom` | the author module's `View(i)` fields; required when the manifest maps state |

A `state_mapping` expression is bound with Roslyn at an instance member body of
the primitive type and may contain only: reads of the type's own instance
fields (implicit or through `this`) and of fields of those fields; constants
such as `int.MaxValue`; the properties `Count`, `Length`, `IsCompleted`,
`IsCompletedSuccessfully`, `IsFaulted`, `IsCanceled`, `IsCancellationRequested`
and `Task`; calls of `System.Math.Min`, `Max` and `Abs`; numeric, string,
boolean and null literals; `!`, unary `-`/`+`, `&&`, `||`, comparisons, `+`,
`-`, `*`, `/`, `%`, `&`, `|`, `?:` and parentheses. Its type must be the field's
scalar type (int, bool or string). Anything else is rejected when the manifest
loads (unknown field names) or in preflight (`Primitives` resolution):

| Code | Rule |
|---|---|
| `SR116` | Invalid state mapping: an unknown `View` field, an expression that does not bind or uses other syntax, a read of something other than primitive state, a wrong result type, a missing `View` operator in the kind module, or a `state_lock` that is not a readonly reference-type instance field of the type. |
| `SR117` | Effectful state mapping: assignments, increments, `await`, object or array creation, lambdas, indexers, conditional access, calls outside the allowlist and reads of other properties, whose getters may run code. |

In a trace stage, a `bind` with `point` `commit` or `complete` whose selected
statement contains a [site](#instances-and-sites) on an instance declared by the
trace target, of a primitive with a `state_mapping`, captures that instance
without capture annotations. Instrumentation adds an `internal` snapshot method
to the primitive type (its sources must be among the stage's sources) that
evaluates every mapped expression once, inside `lock (state_lock)` when one is
declared, and calls it on the calling thread right after the statement
completes (after an awaited site resumes) and before the trace event is
recorded, so no primitive lock is taken under the recorder lock. The event
carries the values under the instance ID; the generated checker requires
`((K!View(m)).f)' = v` for each field after the bound action, where `K` is the
instance's `kind_instance` and `m` its `model` expression. Invoke points and
indexed instances are not captured (instrumentation rejects indexed ones).

Consistency: a snapshot is one atomic view of the primitive's fields with
respect to `state_lock` (without one, fields are read without synchronization
and may be torn across fields), taken after the site returned. It equals the
state right after the bound action only if no other operation on the instance
completes between the site's return and the snapshot; otherwise validation can
reject a conforming execution. Captures only add conjuncts, so they can turn a
witness into a rejection but never create one. A snapshot at a site inside a
held region lock takes `state_lock` there, nesting like a call of one of the
primitive's operations at that site.

#### Support, acceptance and staleness

A scenario listed in a primitive's `verification.scenarios` establishes that
primitive's support and does not require it. Every other scenario requires
current support for each primitive its stages use, transitively over
`depends_on`:

- the inspection obligation is `accepted` and current, and
- each verification scenario's recorded run is accepted when re-evaluated now.

Record the inspection after accepting each verification scenario with
`accept --output`, passing exactly one acceptance receipt per verification
scenario as evidence:

```powershell
.\TlaLink.ps1 project review --project .\examples\Primitives\tlalink.project.json --obligation permit-gate-inspection --origin agent --reviewer "agent:self-review" --rationale "<review findings>" --evidence "primitives\permit-gate\inspection.md" --evidence "..\..\Results\primitives\permit-gate-new.acceptance.json"
```

`record-review` resolves the selected primitives and rejects an accepted
decision without currently accepted receipts. It adds source/compiler
references, scopes, manifests, kind modules and tool pins to the review
fingerprints. `primitive_support` records selection and compiler-context
identities, the supplemental input list and the receipt used for each
verification scenario. Review obligations default to `origin: "agent"`. A human-origin obligation must
declare one actionable `decision` with a question, 2..10 options and
consequences, plus a recommended option and rationale. Agent obligations cannot
declare human decision metadata. Record an accepted human decision with
`record-review --selection <option-id>`; pending or rejected reviews do not
select an option. The origin must match exactly, although it normally need not
be repeated because `record-review` defaults to the obligation's origin.
Origins and reviewer identities are assertions, not authentication.

A Veil-only primitive inspection indexes its pinned Lean kind module and does
not require an unrelated TLA+ JAR. An inspection selecting any TLA+ kind module
requires the project's pinned JAR. A primitive verification scenario cannot
require the inspection that depends on its accepted receipt; preflight rejects
that cycle and identifies the requirement. Use a separate correspondence
obligation for the verification scenario, then record primitive inspection
with the accepted scenario receipt.

Changing a primitive's sources, manifest, scope, kind module or compiler
context makes its inspection stale. Changing an input of a verification run
makes that re-evaluation fail. Either withdraws support until the primitive is
verified and inspected again; caller results stay applicable to the abstraction
but are not accepted meanwhile. An unchanged TLC search can still be reused
through the result store. Whole-file pins invalidate conservatively; compiler
and tool inputs outside the project retain absolute identities, so relocating
the tool also stales support.

#### What is and is not claimed

Environment obligations and fairness entries are assumptions: a temporal result
holds only under them, and only a kind-module entry's reference from the
specification formula is checked. A trace with state capture establishes that
one recorded execution has a model path whose kind state equals each captured
snapshot under the stated consistency, not that unmapped fields agree or that
other executions conform.

Support means a finite model check of the primitive's harness against its kind,
an accepted inspection and declared completeness of its operations. It is not a
machine-checked refinement proof of the C# type, inspection is not proof, and a
caller's result is conditional on the primitive's assumptions and limits.
Only the static `signals-async` and `non-blocking` checks discharge guarantees;
acceptance results record each status, a failed check fails acceptance, and
reports list the others as outstanding obligations. Region checks establish
that declared vocabulary covers a region's synchronization sites under the
stated syntactic rules, not that the region is deadlock free; environment
obligations are assumptions. Instance and site checks establish that every
instance field and site of a region is declared, bound or excluded and that
each covering action references the mapped kind operators through the
declared kind instance; they do not establish that the action applies them to
that instance, in that order, or that the model refines the C# code.

### One current public format

All public manifests, receipts, traces, packets, plans, reviews and reports use
`schema_version: 4` plus a `kind` discriminator. Each kind has a specific shape;
tool-specific evidence is not flattened into a generic proof claim. Unknown
versions, kinds, duplicate fields and unknown project options are errors.
Source annotations use `@link` with root `annotation_version: 4`; that grammar number is not a JSON
schema version. Native backend output and .NET runtime/project configuration
retain their upstream formats.

Maintained examples/producers/readers/tests are updated together. There are no
legacy JSON acceptance branches. Frozen source/model profiles and historical
evidence remain untouched and are not relabeled as current evidence.

## Evidence retention and recheck planning

`gc` defaults to a **read-only planner**. It reports which completed
workflow archives are retained, protected or unreferenced within an explicitly
declared store. The same dependency graph identifies recorded file inputs that
changed or disappeared and runs/reviews that conservatively need rechecking.
No backend tools are required.

Create an explicit retention manifest, for example:

```json
{
  "schema_version": 4,
  "kind": "evidence-retention",
  "pins": [
    { "path": "Results\\milestone-run", "reason": "Retained milestone and its dependencies" },
    { "path": "Results\\defect-control", "reason": "Representative counterexample" }
  ],
  "review_projects": ["project.json"]
}
```

Both arrays are required; use an empty array when intentionally selecting no
roots of that type. Pin paths/reasons must be nonblank. Pins identify an existing
immediate-child run directory, or a file/directory inside one, in the selected
store. Selecting a file retains its entire owning run. Paths inside the manifest
are relative to the manifest, while CLI paths are relative to the caller:

```powershell
.\TlaLink.ps1 evidence gc --store .\Results --pins .\retention.json --format summary
.\TlaLink.ps1 evidence gc --store .\Results --pins .\retention.json --grace-hours 24 --output .\gc-plan-new.json --format summary
```

For native/historical archives or loose sidecars, an optional manifest
`"catalog": "protected-consumers.json"` selects a schema-4
`protected-consumer-catalog` **outside the store**. It has:

- `store`: catalog-relative store path.
- `producer_fingerprints`: catalog-relative producer-source paths and SHA-256
  pins. Changed producer code requires a fresh export.
- `consumers`: entries with catalog-relative `path`, nonblank `reason`, `files`
  (all owned relative file paths and SHA-256 values), `inputs` (recorded absolute
  `path`/`sha256` pairs), and absolute `references`.

Each consumer is an immediate store child directory or root sidecar file.
Directory file paths are consumer-relative; a sidecar's single file path is
store-relative. The file set and every byte must still match. These consumers
are **protected roots**, not native deletion candidates; their references retain
ordinary workflow dependencies transitively. Extra files, changed bytes,
missing consumers, unmapped loose JSON or unsupported archives still block
collection. A catalog is not an ignore list and does not certify native proofs.

The native exporter is trusted to interpret its recorded path fields and
declaring bases. Historical formats stay at that explicit integration boundary,
never accepted as current public evidence or rewritten. Exports must preserve
original expected hashes, keep model symbols/URIs distinct from filepaths, and
apply explicit relocation maps only to retention references, not silently
relabel missing original inputs as current.

`--format json|text|summary` controls presentation only. Saved output is always
the full schema-4 `gc-plan`, written exclusively to a **new file outside the
store**; its parent must already exist. Plans always state `read_only: true` and
`deletion_authorized: false`. Deletion requires the separate explicit application
below; there is no delete/force override.
GC summaries preview at most ten entries per list and give exact per-list
`omitted` counts. Per-run changes/dependencies and per-input consumers are counts,
not unbounded provenance dumps. Use the full saved plan for all paths and reasons.

### Retention decisions

- Every immediate store child directory is a collection unit. Only structurally
  recognized, completed schema-4 `analysis-run` archives are supported. Root
  files are never candidates.
- Explicit pins retain the whole transitive run dependency closure, including
  dependencies referenced by recorded file fingerprints and embedded review
  decisions. If the retention manifest itself is inside a unit, that unit is
  retained too.
- `review_projects` selects analysis-project documents as the path context for
  their append-only review directories. **All review histories** and their
  evidence dependencies are retained, not just the latest accepted decision.
  Review evidence/fingerprint paths resolve against the original project, not
  against the review file or acceptance receipt.
- The grace interval defaults to 24 hours; integer values 0..87600 are accepted.
  Recent output and future timestamps protect a unit and retain its dependencies.
- Missing, malformed, legacy/private/unknown or unfinished archives, unresolved
  references, unreadable scope, loose root JSON other than the manifest, reparse
  points in managed output and observed scan changes block **all collection candidates**. An
  `incomplete` plan includes diagnostics and exits 2. A structurally ready plan
  exits 0, even when it reports changes requiring rechecks.

An accepted run is not automatically a permanent root, and stale evidence is not
automatically garbage. Pin evidence still relied upon, including useful defect
controls. The planner cannot infer undeclared external consumers or arbitrary
Markdown references; declare that retention explicitly. Do not suppress unknown
archives just to produce candidates.

### Recheck impact is separate from retention

`changed_inputs` reports changed/missing/unreadable recorded file inputs, their
actual hash when readable, and the consumers whose own expected hash no longer
matches. A review consumer whose decision sets
[`normalized_line_hashing`](#normalized-line-hashing) to `true` carries that
value and is compared with the input's normalized hash, reported as
`actual_normalized_sha256`; other consumers are compared with the raw
`actual_sha256`. `recheck` lists
direct and transitively affected runs/reviews, with
changed-input paths, immediate affected dependencies and recommended actions.
Thus changing a model can flag its consuming run **and downstream runs even
before that run's output bytes change**. Unrelated consumers remain unaffected.
`entries[].recheck_required` exposes the same impact next to retention status.
Retained stale evidence stays retained; an unreferenced unit may need a recheck
without becoming a retention root.

The impact scope is deliberately **whole-run conservative**, not an invented
stage-level invalidation plan. A clear recheck list is not a proof, applicability
or acceptance verdict: the planner does not evaluate nonfile runtime metadata,
review obligations/dispositions or backend semantics. Re-run the affected
analysis, review changed contracts/assumptions as appropriate, then use the
independent `accept` command. Do not replace a baseline or alter acceptance pins
merely to clear a change.
SANY `library:` member identities remain opaque metadata, consistent with the
frontend; the separately recorded JAR file participates in ordinary file-input
tracking. Library identities are not normalized as Windows filepaths.

Byte estimates are logical file lengths, not physical reclaimable space.
Managed output links are not followed; hard-link identity and concurrent filesystem atomicity
are not proven. Input document reads are capped at 16 MiB, the store at 10,000
units and scanning at 100,000 entries. Metadata and read bytes are rechecked
before reporting, but the report is **never deletion authorization**.

On Windows, recorded input links are resolved through opened read handles and
the same handles supply the hashed bytes. Resolved physical identities supply
store dependency edges and are rechecked alongside original recorded paths.
This permits a linked SDK input without assuming it is outside the store.
Managed outputs, catalogs and deletion ancestors still prohibit links. Missing
linked inputs and unsupported host resolution fail closed.

### Explicit guarded application (Windows)

Stop all writers to the store and selected review histories before applying a
saved full plan. The assertion below means the caller has ensured exclusive
maintenance; it does not automatically discover or stop processes:

```powershell
.\TlaLink.ps1 evidence gc --apply .\gc-plan-new.json --exclusive true --output .\gc-apply-new.json --format summary
```

Apply uses the saved store, pins and grace interval; `--store`, `--pins` and
`--grace-hours` overrides are rejected. A summary, incomplete plan, changed
candidate set, changed filesystem snapshot or changed input/decision hashes
cannot authorize deletion. Apply re-plans, verifies candidate artifact and
archived-input bytes, and rechecks observed inputs before removing anything.
The full plan's `snapshot` and `file_inputs` are intentionally omitted from
presentation summaries.

Initial application is **Windows-only** so native directory handles can prevent
ancestor replacement. Links/reparse points are rejected through handle
attributes; a sibling exclusive `.gc.lock` lease prevents competing applications.
Other platforms still support planning and explicitly reject apply. Unknown
native/private archives continue to block the entire store; preserving them is
not an excuse to ignore their possible references to other runs.

Only the saved, revalidated candidate files are removed, followed by
nonrecursive empty-directory deletion. New files are never swept into a
recursive delete. The default 24-hour protection remains unchanged, so today's
runs normally remain protected even if unreferenced.

`--output` is mandatory, must be a new file outside the store and scanned review
directories, and is reserved/flushed as an incomplete schema-4 `gc-apply-result`
before mutation. The final receipt records removed files, deleted/pending units,
any partially removed unit, authorization and diagnostics. Completed application
exits 0; failure exits 2 and stops further deletion. Deletion is not transactional
and has no rollback: inspect an incomplete receipt before doing anything else.
A process interrupted while rewriting its final receipt may leave malformed or
incomplete JSON, not a completion claim. Do not rerun the same plan to force past
a partial failure; reassess the remaining store first.

## Integrated TLA+ and Dafny workflow

Select the trusted local **Dafny 4.11.0** distribution explicitly with `--dafny`.
It must contain its frontend assemblies and bundled solver; a global tool shim
alone is not sufficient. No package installation or public service is involved.
Using the repository-local tool cache:

```powershell
.\TlaLink.ps1 integrated inspect --annotation-version 4 --bindings .\examples\Integrated\bindings.json --dafny .\.tools\dafny\4.11.0\win-x64\Dafny.exe --jar .\.tools\tla\v1.8.0\tla2tools.jar --output .\Results\integrated-review-new
.\TlaLink.ps1 integrated verify --annotation-version 4 --bindings .\examples\Integrated\bindings.json --dafny .\.tools\dafny\4.11.0\win-x64\Dafny.exe --jar .\.tools\tla\v1.8.0\tla2tools.jar --output .\Results\integrated-proof-new
.\TlaLink.ps1 integrated test --annotation-version 4 --bindings .\examples\Integrated\bindings.json --dafny .\.tools\dafny\4.11.0\win-x64\Dafny.exe --jar .\.tools\tla\v1.8.0\tla2tools.jar --output .\Results\integrated-test-new --timeout 60
.\TlaLink.ps1 integrated read --result .\Results\integrated-test-new\result.json --current true
```

All run output directories must be new. A current `integrated-result` packet is retained
as `result.json`, alongside native logs, exact subprocess invocations, generated
sources/runtime/binary, case comparisons and content-addressed input copies.
The distribution, transitive source includes, C# references, compiler and tool
are hashed. Archives can be sizable: they retain the actual tool/reference
bytes, not only source files. Keep shared-machine disk usage in mind.

| Command | Evidence produced |
|---|---|
| `inspect-integrated` | Resolved C#/formal links and inventories for selected TLA+ targets and/or Dafny bindings; no proof or execution |
| `verify-integrated` | The above plus Dafny verification and a clean assumption audit over the complete local include closure |
| `test-integrated` | The above plus verified concrete call preconditions, generated Dafny C# oracle/runtime and actual C# adapter comparisons |
| `read-integrated` | Archived byte consistency and optional current-file applicability, separately from recorded outcomes; no rerun or project acceptance |

Integrated commands accept `--reference`, `--define`, `--language-version`,
`--framework-references implicit|explicit` (explicit is unsupported by
`test-integrated`, which executes C#), `--timeout`, `--format`
and `--baseline` (a prior current-format result). A baseline detects changed, added or
removed maintained inputs; it does not replace review. `--jar` is required only
when the manifest selects TLA+ models. Existing TLA-only commands retain their
command names and do not require Dafny; their JSON uses the same current schema.
`inspect-integrated` and project `inspect` stages also support a TLA+-only
manifest (`bindings: []`, nonempty `tla_targets`) without selecting or launching
Dafny. Such results remain inspection-only: proof, audit and execution are
`not-run`. `verify-integrated`, `test-integrated`, `verify` and `oracle` still
require actual selected Dafny bindings; an empty manifest never succeeds.
Archived readers check the selected TLA+ declarations, native source extents,
formal-owned selectors, C# attachments and pinned input closure independently.

### One explicit binding manifest, not another source annotation language

[The example manifest](examples/Integrated/bindings.json) uses kind `integrated-bindings`:

- `sources`: explicit C# file/directory scopes, relative to the manifest.
- `scope`: one correspondence scope whose aliases select explicit native files.
  Proof/model inputs come from the selected inline bindings' aliases, not
  duplicate `proofs`/`models` arrays.
- `tla_targets`: explicit TLA+ aliases to review alone or alongside Dafny; default `[]`.
  Merely declaring another alias or having links in C# does not select that
  native frontend or require its tool.
- `bindings`: unique inline binding `id`, nullable C# `adapter`, and explicit
  `cases` with unique IDs and typed `inputs`. Formal-owned `bind.source`
  selectors resolve the C# endpoints; duplicate manifest endpoints are rejected.
- Roslyn resolves the attached C# declaration directly, including overloads.
  Review-only bindings can target fields/properties. Explicit adapters retain
  resolved C# symbol selectors where the native oracle requires them.
- Dafny names/signatures/locations/ghost status come from its resolved AST.
  Review bindings can reference ghost lemmas; these do not become runtime tests.
- Executable targets currently support static non-ghost Dafny methods/functions/
  predicates with bodies, `int`/`bool` inputs and one or more `int`/`bool`
  outputs. The accessible synchronous C# adapter is a non-generic static
  `void` method with `int`/`bool` value inputs followed by matching `out`
  outputs. `adapter: null` tests the linked C# method directly.
- Case integers must fit signed 32-bit C# inputs. Oracle outputs retain
  mathematical-integer precision, so C# overflow cannot be hidden by narrowing
  the expected result. Strings, sequences, heap objects, generic/instance Dafny
  calls and direct async adapters are explicitly unsupported for execution,
  not silently approximated. Handwritten adapters can exercise an instance
  component, but their setup/abstraction/cleanup are trusted test code.
- A manifest supports up to 1000 bindings, 1000 total executable cases and
  1000 correspondence claims. Oracle comparison tests the executable oracle's
  particular outputs, not arbitrary membership in an underspecified relation.
- `correspondences`: unique `id`, linked `tla_step` key, `dafny_binding` ID,
  a textual `relation`, and nonempty `assumptions` and `obligations`. Missing
  endpoints are errors. These claims always remain `requires-review` /
  `not-proved`; matching names or two successful backends never prove composition.

### Executable C# source premises

The same `integrated-bindings` manifest optionally declares `source_obligations`
(default `[]`, maximum 1000). Each has a unique `id`, an existing `binding` ID,
a `kind`, and an exact field documentation ID in `storage`. Selectors are
case-sensitive semantic identities, not source text or CFG block numbers.

| Kind | Additional fields | Checked premise |
|---|---|---|
| `guarded-effect` | `gate`, `effect`: method documentation IDs; `when`: Boolean | Exactly one gate call on `this.storage` decides a direct Boolean branch. Every entry-to-effect path crosses the declared outcome edge, that outcome can reach the effect, and the one effect block cannot repeat. A value-type gate receiver must not be readonly. |
| `guarded-try-effect` | Same as `guarded-effect` | Extends that check only to a selected first direct call in the body of one top-level try statement. The gate must be in the method prefix outside that region. Exception dispatch cannot enter the selected first site; handler behavior and arbitrary exception-flow summaries are not established. |
| `balanced-async-gate` | `gate`, `effect`: distinct acquisition/release method IDs | In one async Task/ValueTask instance method, a direct acquisition on private readonly fresh reference storage immediately precedes a top-level try/finally, or is the last statement in its immediately preceding Monitor lock. The finally contains only the matching release attempt. Both sites must be reachable. Every completing path after normal acquisition, including returns, implicit exceptions and faulted/canceled awaits, therefore attempts release once under trusted C# try/finally semantics. This is not gate semantics, successful release, eventual completion or drain-before-destroy. |
| `stable-storage` | `allowed_calls`: nonempty unique source method documentation IDs; optional `allowed_properties`: getter property IDs | In a reference-type owner, either a private writable value-type field with no initializer, or a private readonly reference-type field initialized directly by fresh `new T(...)` (including target-typed `new(...)`, without an object initializer). No replacement, copy or ref escape is allowed in the selected scope. Every use is an authored direct method call or instance getter without a setter/ref return. Factories, constructor-only initialization and constructor replacement are unsupported or rejected, not inferred fresh. Callee/getter effects and purity are not inferred. |
| `atomic-exchange-gate` | none | The bound synchronous instance method consists of `return Interlocked.Exchange(ref this.storage, 1) == 0`, or its expression-bodied/equality-operand-order equivalent, using writable private Int32 storage. |
| `monotonic-int32` | none | Selected private writable Int32 storage starts at zero and every scoped use is a recognized `Volatile.Read`, `Volatile.Write(..., 1)` or `Interlocked.Exchange(..., 1)`. Direct writes, resets and unrecognized ref escapes do not pass. |
| `reference-cas-gate` | `parameter`: source parameter name | The bound instance method returns recognized reference `Interlocked.CompareExchange(ref this.storage, parameter, null) == null` with built-in, not overloaded, equality. This checks shape, not a nonnull input precondition. |
| `reference-cas-effect` | `effect`: method documentation ID | A synchronous instance source method performs exactly one recognized reference `CompareExchange(ref this.storage, nonnullCandidate, null)`, initializes or directly assigns its result to a local, immediately returns that local under built-in `if (local != null)`, then directly calls the one selected effect. CFG reachability and authorized-edge checks reject bypasses. This authorizes dispatch only, including a call to an async method; it does not check task settlement or progress. |
| `callback-effect` | `gate`, `effect`: method documentation IDs | A synchronous instance source method contains only `this.readonlyHelper.Gate(this.PrivateCallback)` (an expression body, return or expression statement). Its single argument must be a private synchronous instance callback method group on the same owner. The callback has one first direct selected effect, in a block or one top-level try/catch, followed only by returns. Its only selected-source reference is that argument; direct callback bypasses, delegate escapes, additional references and other direct selected effect calls in the owner are rejected. This checks wiring, not helper authority or automatic composition. |
| `reference-read` | none | The selected instance getter or synchronous method returns a direct generic reference `Volatile.Read(ref this.storage)`. |
| `reference-cell` | none | Private writable reference storage starts null. Every scoped use is a recognized reference Volatile.Read or CompareExchange with null comparand. Nonnull replacement comparands, resets, aliases and unrecognized operations do not pass. |

For example, independently authored notification logic could declare:

```json
"source_obligations": [
  {
    "id": "delivery-guard",
    "binding": "notification",
    "kind": "guarded-effect",
    "gate": "M:SignalFlag.Raise",
    "effect": "M:Notification.OnRaised",
    "storage": "F:Notification.flag",
    "when": true
  }
]
```

Storage containers must not be partial or use explicit/inline-array layouts;
closure outside selected sources and storage-alias arguments are not invented.
Generic source declarations use their declaration documentation IDs. Recorded
flow calls retain both the constructed target and its `definition`; matching
does not collapse their display identities. Closure checks compare original
field declarations so writes through other constructed generic types cannot
escape the inventory.

Guard checks initially exclude loops, jumps, general exception regions,
`using`, locks, suspension, unsafe blocks and nested functions. More complex
branch expressions are unsupported rather than approximated. Storage checks
inspect all selected syntax trees, including nested functions. Whole-struct
replacement is rejected; escapes, copies or calls on the containing
value-type `this` require unsupported effect summaries rather than being ignored.
These checks do not infer global heap aliasing or object lifetime. Recognized
intrinsics must resolve to metadata methods with the expected Int32 or generic
reference signatures (including the exact metadata object CompareExchange overload);
source lookalikes do not qualify. Framework references and CLR intrinsic
semantics remain trusted, not authenticated or proved.

A null candidate can make CompareExchange return null without publishing a
nonnull reference. Repeated such calls may all return true. At-most-one
nonnull publication and stable-first-reference claims differ from at-most-one
true result or guarded callback; the latter need an explicit nonnull argument
premise. Neither a source-shape pass nor nullable annotations supplies that
runtime precondition.

`reference-cas-effect` uses no `gate`, `when`, `parameter`, `allowed_calls` or
`allowed_properties`; `callback-effect` likewise forbids `when`, `parameter`
and both allowlists. Both require `storage` and `effect`, and only
`callback-effect` requires `gate`. Nonnull CAS candidates are limited to a
direct fresh construction without object initializer, `this`, a nonnull constant,
or an unchanged local initialized by a fresh construction. One explicit BCL
contract also admits `completion.Task` where `completion` is an unchanged,
non-ref local initialized directly by fresh `new TaskCompletionSource<T>(...)`
without an object initializer. The same getter may appear in the final return.
The constructor's direct BCL `TaskCreationOptions` constants, including
`RunContinuationsAsynchronously`, are supported. Both the constructed type and
its nonvirtual `Task<T>` getter must resolve to the framework metadata types
from the compiler's core assembly (or its explicit type forwarders), not
source/shadow lookalikes. This trusts the BCL guarantee that the getter returns
a nonnull task; it is not arbitrary getter purity, nullable-annotation inference,
or proof of task settlement. Selected framework references and their contracts
remain trusted, not authenticated. Factory-created, reassigned, ref-escaped or
unknown receiver locals do not qualify. Nullable annotations, other property
getters, factory results and parameter names are not runtime nonnull premises.
A predeclared result local must be non-ref and either uninitialized or initialized
by authoritative `Volatile.Read(ref this.storage)`. In the latter case its
declaration must be immediately followed by a matching built-in nonnull return
fast path, and the same unchanged local must then receive the CAS result before
the checked authorization guard. A stale read, other-field read, discarded CAS
result or intervening write/ref escape does not qualify.
The optional prefix is limited to candidate declarations, that result
declaration, and a direct `Volatile.Read(ref this.storage)` local with a matching
built-in nonnull early return. A reference-parameter null check may throw a
directly constructed BCL `ArgumentNullException` with constant arguments;
returns, arbitrary exceptions and side-effecting validation are not this
supported precondition. Only a simple return (including the recognized
BCL completion-source getter) may follow the effect. The direct selected dispatch
call may explicitly discard its return value with `_ = Dispatch(...)`; an
assignment to another variable is not that supported discard pattern.
Additional calls, fields, local writes/ref escapes, exception regions, loops,
nested functions and other unsupported control remain incomplete. Known inverted
or absent authorization, nonnull comparands and duplicate effects are rejected.

Callback catch bodies are not effect summaries. The check inventories all
selected source for references to the callback, including nested functions, and
other direct selected effect invocations in its owner. It does not infer indirect
callee effects, reflection behavior or behavior outside that source scope.
Require separate helper `reference-cas-effect`, `reference-cell` and owner
`stable-storage` premises when the claim depends on those properties; a wiring
pass does not establish them or compose their results into a C# correctness,
at-most-once completion, settlement or liveness proof. The callback's first-call
try support does not establish exception-handler semantics.

Inspection, verification and testing record `source_obligations` with per-item
`passed` / `rejected` / `incomplete`, source locations, explanations and guard
flow facts. `source_obligations_status` is `not-specified` for an empty list;
otherwise incomplete takes precedence over rejection, then all-pass. A known
failed premise exits 1; unsupported or unresolved premises exit 2. Either blocks
native proof and oracle execution. Readers check outcome consistency and compare
the recorded premises with the explicitly pinned archived binding manifest,
separately from archive/current bytes. These are selected structural premises, not a proof
that the abstraction, allowed callees, resource identity or C# implementation
matches the linked theorem. Coverage and required human reviews remain pending.

For `balanced-async-gate`, `storage` belongs to the bound method's reference-type
owner and is initialized directly by `new` of a sealed reference helper.
`gate` and `effect` select synchronous, nonvirtual, parameterless void source
methods on that helper. Scoped replacement, alias/ref escape, acquisition or
release from another source method, and alias-returning getters do not pass.
The protected method may use the gate field only for the selected acquisition
and release. Other scoped helper methods/getters retain their own effect-contract
obligations; their purity or admission effects are not inferred.

The initial supported shape deliberately uses structured enclosure rather than
claiming ordinary CFG dominance models exceptions. Nested handlers, filters and
disposal inside the protected try remain enclosed by its outer finally.
Only a simple return may follow that lifetime. Loops, jumps, nested functions,
delegate/dynamic calls, outer using declarations, nested task results and
unawaited task-returning calls are incomplete. A task call must be directly
awaited, optionally through the framework Boolean `ConfigureAwait`; passing a
task into `WhenAny` does not establish that task's settlement.

Full results include `async_gate` with acquisition/release/region locations,
explicit await locations and the claim boundary, alongside compiler flow facts.
An acquisition that throws is outside the acquired-call guarantee. If release
itself throws, its attempt is recorded structurally, not successful release.
No conclusion follows about callee-internal detached work, resource-use
termination or whether a particular input reaches a successful acquisition.

Inline JSON `bind` entries identify the Dafny and optional TLA+ correspondences;
adapters, cases and `tla_targets` remain explicit in the manifest. The example exercises
multi-output credit return, a mathematical-integer function, and Boolean
functions. Its accepted-unit-return correspondence deliberately does not cover
rejected or non-unit returns.

### Separate evidence, never one "verified C#" badge

The integrated packet independently reports `links_status`, `source_obligations_status`, `coverage_status`, `proof_status`,
`audit_status`, `conformance_status`, `correspondence_status` and
`provenance_status`. Coverage still requires review; tested and untested bindings
are listed in the execution receipt. A nonempty subset of test cases does not
establish whole-scope implementation coverage. TLA+ readiness remains a nested
`source-review` packet with `conformance_status: not-run`: use `validate-trace` for
its independent finite-execution check.

Run exit codes are 0 for the requested ready/passed evidence stages, 1 for a
completed proof rejection, audit findings or oracle disagreement, and 2 for
incomplete/unsupported inputs, drift, invalid case preconditions, timeout or
tool/build/runtime failures. A failing build is never a successful negative
control. Correspondence/coverage obligations are not discharged by exit 0.
`read-integrated` instead returns 0 for consistent requested archive/current
and semantic checks, 1 for archive/semantic inconsistency and 2 for stale requested current inputs;
its recorded run outcome and unevaluated acceptance remain explicit.

Focused integration controls:

```powershell
dotnet run --project .\tests\TlaLink.Tests\TlaLink.Tests.csproj -- . --integrated
```

They compare the synthetic integrated example with its Dafny oracle and include
an extra-credit mutation rejected specifically for disagreement, false proofs,
audited assumptions (including included files), invalid preconditions, unresolved
bindings, adapter signatures and archive/current drift. Fixtures are created in
temporary directories and removed after their test group. The complete console
run also releases each group's fixtures before starting the next group, so
byte-complete native archives do not accumulate across the entire run. It logs
each group's fixture bytes and retains all test outcomes in the final report.
The session-wide immutable-tool hashes and read leases remain active until the
whole run finishes; checker coverage and evidence validation are unchanged.

## Finding C# symbols

For task-oriented agent workflows, use the workspace
[source navigation skill](.github/skills/tlalink-source-navigation/SKILL.md),
[correspondence inspection skill](.github/skills/tlalink-inspect-correspondence/SKILL.md)
and [link maintenance skill](.github/skills/tlalink-maintain-links/SKILL.md).
They guide CLI use without defining another binding format or review policy.

`symbols` discovers and resolves compiler-generated documentation declaration
IDs without editing source or requiring annotation context:

```powershell
.\TlaLink.ps1 source symbols find --source .\examples\Primitives\src\PermitGate.cs --name TryAcquire --format summary
.\TlaLink.ps1 source symbols show --source .\examples\Primitives\src\PermitGate.cs --id "M:PrimitivesExample.PermitGate.TryAcquire" --format summary
.\TlaLink.ps1 source symbols resolve --source .\examples\Primitives\src\PermitGate.cs --line 30 --column 5 --format summary
.\TlaLink.ps1 source symbols callees --source .\examples\Primitives\src\PermitGate.cs --id "M:PrimitivesExample.PermitGate.TryAcquire" --format summary
.\TlaLink.ps1 source symbols describe --source .\examples\Primitives\src\PermitGate.cs --id "M:PrimitivesExample.PermitGate.TryAcquire" --format summary
```

Actions:

- `find --name`: exact ordinal simple name, qualified name or displayed C#
  signature. Returns all overloads/candidates; it does not choose one. Constructor
  discovery uses the containing type's name, so it can also return that type.
- `show --id`: resolve an exact Roslyn documentation declaration ID against the
  supplied compilation, limited to selected source declarations.
- `resolve --line [--column] [--file]`: find the innermost supported declaration
  containing a physical source position, not the declaration referenced by an
  identifier at that position. Multiple selected sources require `--file`.
  Without a column, sibling declarations on the same line remain ambiguous.
  There is no nearest-line or shortest-span fallback.
- `references --id`: selected-source semantic use sites, including method
  groups, `nameof`, documentation crefs, constructors, indexers and named type
  uses. Candidate overload references are explicitly marked `candidate`;
  comments/string literals are not spelling matches.
- `callers --id`: explicit call sites targeting the selected method/instance
  constructor. Each row records the containing declaration, native location,
  dispatch kind and whether the site is inside a nested function. Multiple
  sites in one caller remain separate rows.
- `callees --id`: explicit calls owned by one selected source member, including
  object creation, target-typed creation and explicit `this`/`base` constructor
  initializers. IDs identify original declarations; constructed target signatures
  retain actual generic arguments. Reduced extension calls resolve to their
  original extension declaration.
- `describe --id`: selected member source and signature plus references, outgoing
  calls, locks, awaits, throws, using regions and candidate field accesses. It
  reuses inventory member analysis without constructing a CFG for every member.

`references` and `callers` also accept compiler-resolved metadata IDs, for
example a framework method ID emitted by `callees`. Metadata bodies are never
scanned; these commands still search only selected source. The symbol result's
`assembly` distinguishes compiler identities, and metadata targets have no
selected source spans. `show` remains a source-declaration lookup.
`callees`/`describe` accept written methods/constructors, properties/indexers,
events and fields, not whole types.

Caller queries do not infer interface implementations, override dispatch,
delegate destinations or reflection targets. Method groups, `nameof` and crefs
are references, not call edges. Unknown dynamic calls cannot be attributed to an
ID by `callers`; outgoing dynamic calls make `callees`/`describe` incomplete.
Implicit property accessors, disposal, awaiter/operator/runtime calls and
attribute activation are not enumerated as calls. Nested-function sites are
attributed to their enclosing supported declaration and marked, not assumed
executed. These are scoped structural queries, not whole-program call/effect
analysis.

All actions require explicit `--source` inputs. Use repeated sources/references
and replacement defines, `--language-version 8|14`, `--nullable enable|disable`
and `--framework-references implicit|explicit` exactly as with
[source inventory](#current-c-source-inventory). Alternatively,
`--regression-result` reuses independently checked observed compiler context
with explicit selected sources, no implicit host references and no context
overrides. This is not an MSBuild workspace or metadata-wide search.

Full JSON is schema 4, kind `source-symbols`. It includes `query`, `status`,
`match_count`, `symbols`, `compiler`, `sources`, `fingerprints`, diagnostics and
boundaries. Each symbol has its exact ID, name, kind, C# signature, containing
type, assembly and all selected declaration spans. Partial type/method declarations share
one result ID with multiple locations. `--format summary` retains the query
and matches; `--output` writes full JSON exclusively to a new file.
Utility queries additionally return `details.references`, `details.calls` and/or
`details.members`, with `reference_count` and `call_count`. `match_count` counts
resolved target symbols, not use sites. A resolved target with zero scoped use
sites is a successful empty query, not evidence that it is unused globally.

Positions are one-based physical lines and UTF-16 columns, independent of
`#line` mappings. Spans also record zero-based UTF-16 `start` and `length`, plus
an exclusive end column. Source types, written methods/constructors/operators,
fields, properties/indexers, events and enum members are supported. Namespaces,
accessors, local functions and implicit/generated members are not separate
endpoints; primary constructors are not listed separately.

Exit 0 means discovery succeeded (`found`) or one declaration resolved
(`resolved`). Exit 1 means `not-found` (`SY002`) or an ambiguous position
(`SY003`). Invalid selectors/coordinates (`SY001`) and incomplete compiler
context return 2. Incomplete context emits diagnostics rather than plausible
partial symbol results.

Comments, including `@link` payloads, are not interpreted by `symbols`.
Annotation-aware commands retain their existing strict validation. IDs remain
stable across formatting and line movement, but renames and signature changes
can change them; unchanged IDs do not establish unchanged behavior. Source
fingerprints remain necessary. In PowerShell, single-quote generic IDs containing
backticks, or pass emitted IDs as string variables instead of reconstructing them.

## Maintaining model-owned links

The public examples keep binding metadata in TLA+/PlusCal, Dafny and P comments,
not in C#. Each formal `bind` owns a typed `source` selector:

```tla
(* @link {"bind":[{"id":"counter::step","source":{
  "symbol":"M:ComponentsExample.Counter.Step",
  "syntax":"ExpressionStatement","tokens":"Value = (Value + 1) % 3;"
}}]} *)
Next == value' = (value + 1) % 3
```

`source` uses the same Roslyn declaration ID, optional syntax/token selector and
explicit `match`/`expected_matches` contract as source preparation. It resolves
against the explicitly supplied compilation, not a line number or inferred
declaration spelling. Omit syntax/tokens for a whole declaration. Captures live
in the same formal comment and reference its binding ID. Only the TLC adapter
supports captures; Dafny/P capture entries are rejected.

Use the `symbols` commands to discover IDs, then maintain the formal comments:

```powershell
.\TlaLink.ps1 links list --annotation-version 4 --scope .\examples\Components\src\Counter\verification\scope.json --target counter --jar .\.tools\tla\v1.8.0\tla2tools.jar --format summary
.\TlaLink.ps1 links check --annotation-version 4 --scope .\examples\Components\src\Counter\verification\scope.json --target counter --source .\examples\Components\src\Counter\Counter.cs --jar .\.tools\tla\v1.8.0\tla2tools.jar
.\TlaLink.ps1 links set --annotation-version 4 --scope .\examples\Components\src\Counter\verification\scope.json --target counter --source .\examples\Components\src\Counter\Counter.cs --jar .\.tools\tla\v1.8.0\tla2tools.jar --binding "counter::step" --endpoint Next --symbol "M:ComponentsExample.Counter.Step" --syntax ExpressionStatement --tokens "Value = (Value + 1) % 3;"
```

`list` inventories selected native endpoints and their metadata. `check`
resolves source selectors, capture shapes and the target's required binding IDs.
`set` creates or updates one connection; a new binding requires `--endpoint`.
`remove --binding <id>` removes that binding and its capture entries, not the
independent required-binding declaration or acceptance policy. A removal can
therefore deliberately leave `check` failing.

`links migrate --scope <file> --source <explicit files> ...` bulk-converts
existing source-owned metadata. It indexes all targets in the scope unless
`--target` selects one. Supply each selected language's pinned frontend tool.
The default is a read-only `link-migration-result` plan; only `--apply true`
writes changes. It verifies unique pairs, moves captures and preserves native
executable text and C# token streams. Statement selectors use the containing
Roslyn ID, syntax kind and explicit occurrence/count, so independently authored
negative controls can still change statement contents.

Different endpoint reasons block by default. After reviewing their meanings,
`--reason-policy preserve-both` retains both labeled explanations without
claiming compatibility. `--strip-source false` imports metadata from immutable
copies without editing those inputs. Source exclusions move with their type/
member selector and per-alias reason into formal comments. Nothing updates
consumer source allowlists, independent configuration pins, acceptance policies
or reviews automatically. Bulk edits are not a multi-file crash transaction;
retain the before/after hashes and inspect any interrupted application.

The selected scope determines the native language. TLA+ uses `--jar`, Dafny uses
`--dafny`, and P uses `--p` with their documented pinned distributions. Native
frontends supply attachment spans; the CLI does not parse model expressions.
`set` and `check` require explicit C# `--source` inputs and accept the same
references, defines, language/nullable/framework settings or recorded regression
context as symbol queries.

Set options include `--reason`, `--match`, `--expected-matches`, repeated
`--capture '<typed CaptureAnnotation JSON>'`, and `--clear-capture true`.
Capture JSON must name the edited binding. Existing capture entries are retained
unless explicitly supplied or cleared. Native endpoint movement requires an
explicit remove followed by set; there is no fuzzy retargeting. Use
`--output <new-file.json>` to save a `link-maintenance-result`.

Edits preserve native file encoding and executable text, check input hashes and
use an exclusive file handle. Results record before/after hashes. They are
authoring changes, not review approvals, transactional crash-recovery receipts
or source/model proofs. PlusCal metadata belongs on authored labels, never
generated translation bodies; regenerate translations explicitly when required.

### Inspecting correspondence

`links inspect` displays authoritative native declaration text alongside its
resolved C# attachment. It is read-only and requires `--scope`, `--target`,
explicit `--source` inputs, `--annotation-version 4`, the selected native tool,
and sufficient compiler context, just like `links check`.

```powershell
.\TlaLink.ps1 links inspect --annotation-version 4 --scope .\examples\Components\src\Counter\verification\scope.json --target counter --source .\examples\Components\src\Counter\Counter.cs --jar .\.tools\tla\v1.8.0\tla2tools.jar --binding "counter::step" --format text
.\TlaLink.ps1 links inspect --annotation-version 4 --scope .\examples\Components\src\Counter\verification\scope.json --target counter --source .\examples\Components\src\Counter\Counter.cs --jar .\.tools\tla\v1.8.0\tla2tools.jar --include-unlinked false --context member --calls true --format markdown --output .\Results\counter-inspection.md
```

| Option | Meaning |
|---|---|
| `--binding <id>` | Inspect a binding, including its observed-state attachments. Repeat for several bindings. |
| `--endpoint <name>` | Inspect a native declaration, even if unlinked. Repeat for several names. Mutually exclusive with `--binding`. |
| No binding/endpoint filter | Inspect root-input declarations and any imported declarations carrying this target's bindings. |
| `--symbol <Roslyn-ID>` | Keep bindings attached within this exact C# declaration. Repeat for several declarations. |
| `--syntax <Roslyn-SyntaxKind>` | Keep exact C# attachment kinds, such as `ExpressionStatement`, `InvocationExpression`, `ThrowStatement` or `MethodDeclaration`. Repeat for alternatives; separates a selected call statement from an enclosing region that also contains that call. |
| `--source-file <path>` | Keep bindings resolved in an exact C# file. Repeat for several files; caller-relative paths use normal host path comparison. |
| `--kind <native-kind>` | Keep native declaration kinds, such as `operator`, `label`, `variable` or a backend's `function`/`method`. Repeat for alternatives; spelling is backend-specific and case-sensitive. |
| `--status <status>` | Keep `linked`, `unlinked`, `declared-hidden` or `unresolved` native endpoints. Repeat for alternatives. These describe attachments, not proof outcomes. |
| `--capture-point <point>` | Keep bindings declaring `invoke`, `commit`, `complete`, `fault` or `cleanup`. `none` selects bindings without an executable point, including state metadata and review-only links. Repeat for alternatives. |
| `--search <text>` | Case-insensitive literal substring search over native name/body, binding ID, source declaration ID and exact selected C# text. Not a regex or a search of surrounding context/callees. |
| `--section <section>` | Include `model`, `source`, `context`, `captures`, `observations` or `calls`. Repeat to choose several; default all sections. Identities, locations, reasons, diagnostics and omission/paging metadata remain visible. Explicit `--section calls` also requests call resolution. |
| `--limit <positive integer>` | Maximum returned native endpoints after filtering; default unbounded. Bindings on an endpoint stay together. |
| `--offset <nonnegative integer>` | Skip this many matching endpoints in deterministic native file/span order. Default `0`; responses include matching totals and `next_offset`. |
| `--context 0..20` | Surrounding physical C# lines; default `3`. Selected multiline syntax is always shown in full. |
| `--context block` | Show the nearest enclosing C# block, including sibling statements. |
| `--context member` | Show the containing member; useful for earlier guard clauses and cleanup paths. |
| `--group-by member` | Add a source-ordered attachment map per containing C# member and show shared context once instead of repeating it per binding. Default `endpoint` keeps the original view. Paging still counts native endpoints; groups report returned versus matching attachment counts. |
| `--callee-source true` | Request calls and inline one-level selected-source declarations in a deduplicated catalogue. Default `false`. Requires the calls section and conflicts with `--calls false`; does not infer concrete virtual/interface/delegate dispatch or expand transitive callees. |
| `--callee-limit 1..100` | With callee source enabled, maximum unique declaration excerpts across the returned page; default `10`. Repeated calls reuse catalogue entries. Omitted declarations remain listed as `budget-omitted`. |
| `--callee-max-lines 1..500` | Maximum physical lines per callee excerpt; default `80`. Truncated entries report total and omitted lines. Both callee budgets require `--callee-source true`. |
| `--view compact` | Default. Concise readable captures; JSON omits the potentially large fingerprint map. Compiler settings, diagnostics and omission counts remain visible. |
| `--view full` | Include raw capture/selector JSON in readable output and the complete checked fingerprint map in JSON. |
| `--include-unlinked false` | Hide unlinked and declared-hidden native declarations; report how many were omitted. Default `true`. |
| `--calls true` | Add statically resolved explicit calls within the selected C# syntax, declaration IDs, dispatch and available source-definition locations. Default `false`; no transitive body expansion. Cannot be combined with sections excluding calls; `--section calls` cannot be combined with `--calls false`. |
| `--format json\|text\|markdown\|summary` | Structured `link-inspection`, readable code/context, Markdown report, or concise counts/diagnostics. Markdown is supported only by `links inspect`. |
| `--output <new-file>` | Save the selected presentation format without overwriting an existing file. |

Repeated values within one filter are alternatives (OR); different filters
combine (AND). Member/file/capture filters must match the same binding, not
different bindings sharing one model declaration. Search can match either
the native declaration or that binding. Matching bindings retain all their
capture entries, including points other than the matching point. Native
attachment status is recorded before individual binding filters.

For example, append these option suffixes after the common scope/source/tool
options; no JSON post-processing is needed:

```text
# Only successful observation points for one C# member, with code on both sides.
--symbol "M:ComponentsExample.Counter.Step" --capture-point commit --section model --section source
# Review unresolved attachments, ten endpoints at a time.
--status unresolved --limit 10 --offset 0 --format text
# Show only resolved explicit call details for selected bindings.
--binding "counter::step" --section calls --format json
```

Filters and sections control presentation, not prerequisite validation.
Diagnostics from the binding/endpoint-selected inspection are always retained,
including failures on excluded entries or later pages; filtering cannot turn
an attachment failure into success. Counts distinguish candidate, matching and
returned endpoints/bindings. A valid query matching nothing reports zero
matches explicitly, not a coverage or correctness conclusion. Only unknown or
ambiguous exact binding/endpoint selections are input errors; other filters
can legitimately match nothing. Source-dependent filters exclude unlinked
native declarations. Pagination assumes stable inputs between invocations;
it is not a multi-command snapshot or acceptance protocol. Section selection
omits unrequested JSON fields and readable blocks consistently; source context
can itself contain selected code even when the separate `source` section is
omitted.

For multi-step ownership or cleanup review, combine `--symbol <member-ID>
--group-by member --context member --callee-source true` with the ordinary
filters and sections. `member_groups` lists returned attachments in physical
source order with their model endpoint names and capture points, not runtime
execution order. Shared context merges the selected excerpts; numbered gaps
remain omissions. With member grouping, JSON places these shared `lines` in
the group instead of each attachment, but retains each attachment's exact
selection, lexical frames and calls. The context section controls shared lines;
identities and group counts remain present when context is omitted.
Unresolved and unlinked entries remain in the endpoint list rather than being
silently assigned to a source member.

`callee_sources` contains one excerpt per selected-source declaration, referenced
by page-local `callee_keys` on calls. The catalogue is populated only from calls
within returned selected syntax, not the surrounding member excerpt unless that
whole member is itself selected. Budgets are consumed in deterministic endpoint/
binding/call order; partial declarations and implementation parts count separately.
An interface/abstract signature can be `declaration-only`; metadata or other
unavailable bodies report `no-selected-source`. Calls without an addressable
declaration ID report `no-declaration-id`. These are explicit inspection limits,
not inferred concrete implementations. Original generic/reduced-extension IDs,
constructed target signatures and nested-function flags remain visible.
No recursive expansion, property/implicit-disposal expansion, exception summary
or ownership inference is performed. A truncated excerpt can omit its cleanup;
inspect the reported remaining lines before drawing a conclusion. Source
availability does not override an authored interface/environment scope boundary.
Budget omissions do not fail an otherwise structurally ready inspection;
summary output counts omitted/truncated declaration excerpts separately.

Use the existing explicit references/defines/language settings, or
`--regression-result <native-engine-result.json>` to reuse a recorded compiler
context; selected sources must actually occur in that compiler's input list.
For project regression stages this is the native receipt under
`<stage>/engine/result.json`, not the enclosing stage receipt.

Inspection highlights exact selected syntax and intersecting lines, reports
lexical branches/locks/try/catch/finally, capture timing and resolved observation
fields/declared guards. Positional selectors explicitly warn that equal-count
replacement/reordering can change their meaning. A failing selector remains
unresolved with diagnostics rather than being silently repaired; other entries
can still be displayed. Unknown/ambiguous exact binding/endpoint selections are input errors.
Exit `0` means the selected inspection resolved structurally, `1` reports
attachment/required-binding failures, and `2` means an input/prerequisite failure.

`unlinked` does not mean model-only or uncovered implementation; supporting
operators, variables and invariants can legitimately lack source attachments.
Lexical context is not a computed path condition: earlier guard clauses can
matter without enclosing the selection. Locks outside nested callbacks do not
establish invocation-time locking. Calls list declared targets, not concrete
virtual/interface dispatch, implicit disposal/awaiter calls or effects.
`commit`/`complete` timing on selected syntax is not necessarily whole-method
or returned-Task completion. Capture declarations are not an instrumentation
readiness result. Model delegations are shown as authored, not recursively
expanded by parsing expression text. Reports may contain sensitive source
and are presentation snapshots, not correspondence approvals or acceptance
receipts; do not insert generated C# copies into maintained models.
Native failure logs are retained in the reported temporary work directory.

Migration starts with the public examples. Existing nonmigrated callers and
historical receipts are not rewritten. Within a connection, competing C# and
formal owners are rejected rather than merged. No external link catalogue or
second selector language is introduced. Archive readers reconstruct formal-owned
source attachments from archived source/model bytes and the recorded compiler
reference list, not the live checkout.

## Current C# source inventory

`inspect-source` produces a schema-4 `source-inventory` from Roslyn without a
formal backend. Supply the actual source scope and any additional references
and replacement defines explicitly:

```powershell
.\TlaLink.ps1 source inspect --annotation-version 4 --source .\examples\Demo.cs --output .\Results\demo-source-inventory.json --format summary
```

The full inventory includes declared methods, constructors, properties, events
and fields, with resolved explicit calls, declared dispatch kind, nested-function
markers, locks, awaits, throws, using scopes and candidate field accesses.
Explicit constructor initializers are included. Candidate field accesses are
restricted to each declaration's exact source span, not neighboring members
that happen to share a line.
Field initializers have their own regions. It pins source/reference bytes, the
selected defines, producing tool and runtime. Output is exclusive; use a new
path for each inventory.

Method/constructor `flow` records include reachable blocks, predecessor and
branch destinations, conditions and fixed-point block dominators. Resolved
calls identify their block, receiver field (including readonly status) and
ref-argument symbols. These facts can show a gate block dominating an effect
block or reveal a writable value-type receiver; they do not prove the called
gate's semantics, branch polarity's adequacy or a concurrent refinement.
Nested callbacks/local functions are not inlined into the parent flow.
Implicit exception/finally execution remains a separate review obligation.

The `compiler` object records the selected C# version, nullable mode, unsafe/overflow options,
defines and framework-reference selection. `--language-version 8|14` selects
the source language; the default is 14. The same choice is authored as
`compiler.language_version` in project, preparation and regression JSON.
The selector checks syntax and resolution; it does not select a target runtime
or establish API compatibility with .NET Framework. Other defaults are `--nullable enable`
and `--framework-references implicit` (the host's trusted platform assemblies
plus additional references). To reproduce a recorded compiler reference closure,
use `--framework-references explicit` with every observed `--reference`, the
observed `--define` values and `--nullable enable|disable`. Explicit mode adds no
implicit framework references and requires at least one reference. This does
not load an MSBuild workspace or discover project settings.

Alternatively, `--regression-result <native-engine-directory>\result.json`
uses an independently checked schema-4 C# regression archive. Supply the selected
`--source` files explicitly. The tool takes the exact observed references,
defines and supported settings internally, adds no implicit host references,
and requires each selected source/reference to retain its observed bytes.
Do not combine this option with reference/define/nullable/framework overrides.
The inventory pins the receipt and records its compiler provenance; `sources`
lists the actual analyzed files. This is compiler-context reuse, not reuse of
the regression's correctness claim or automatic analysis of all its inputs.

Compiler errors, unresolved call targets and unsupported top-level scopes return
2 with an incomplete inventory, rather than a success-shaped empty result.
Summary output retains compiler context, status, diagnostics and source/member/call/await counts;
use full JSON or the saved file for individual regions.

This is an inventory under the supplied C# compiler context, not an MSBuild
workspace, coverage disposition or proof. Declared call targets do not establish
runtime dispatch. Implicit disposal calls, compiler-generated async machinery,
generated members and external behavior still need review. A resolved source
region is not validated code and does not discharge correspondence gates.

## Preparing annotated source copies

Use `prepare-sources` instead of maintaining annotation generators based on text
searches, surrounding lines or newline spelling:

Generated `@link` block comments occupy their own lines immediately before the
selected code, preserving its leading indentation and line-ending convention.
Empty top-level `bind`, `capture` and `exclude` arrays are omitted when encoding
annotations; omitted arrays mean no entries. Nonempty declarations and capture
options remain unchanged, and an entirely empty annotation is still invalid.

```powershell
.\TlaLink.ps1 source prepare --manifest .\preparation.json --output .\Results\prepared-new --format summary
.\TlaLink.ps1 source check-prepared --result .\Results\prepared-new\prepared-sources.json --format summary
```

The strict manifest is schema 4, kind `source-preparation`, with one required
`annotation_version: 4`, a supported standalone `compiler` profile and explicit
`files`. Each file declares `source`, approved `sha256` and output-relative
`destination`. Supply real approved hashes, not placeholders chosen to clear
drift. Paths resolve against the manifest; destinations must remain inside a
new output directory. Original files are never edited.

For example, independently authored code containing `class Gadget`,
`int total` and `void Apply()` can declare these annotations:

```json
{
  "schema_version": 4,
  "kind": "source-preparation",
  "annotation_version": 4,
  "compiler": {
    "target_framework": "net10.0", "language_version": "14",
    "nullable": "enable", "checked": false, "allow_unsafe": true,
    "references": []
  },
  "files": [{
    "source": "Gadget.cs",
    "sha256": "<approved SHA256>",
    "destination": "scope/Gadget.cs",
    "annotations": [
      { "target": { "symbol": "T:Gadget" },
        "payload": { "bind": [{ "id": "sample::gadget" }] } },
      { "target": { "symbol": "F:Gadget.total" },
        "payload": { "bind": [{ "id": "sample::total" }] } },
      {
        "target": {
          "symbol": "M:Gadget.Apply",
          "syntax": "ExpressionStatement",
          "tokens": "total = 1;"
        },
        "payload": { "bind": [{ "id": "sample::update" }] }
      }
    ]
  }]
}
```

C# `symbol` values are Roslyn documentation declaration IDs. Type/field/member
declarations can be selected directly; statement/expression targets add a
Roslyn `SyntaxKind` name. Optional `tokens` restrict selection using C# token
kind/text, not whitespace or comments. String literals retain their exact token
text. Default selection requires exactly one match. Repeated syntax requires
explicit `expected_matches` and one-based `match`; ambiguity never silently
selects the first occurrence. Generic explicit interface members use their
actual declared IDs rather than a handwritten symbol-name approximation.

The compiler profile is standalone net10.0 with C# 8 or 14, nullable-enable,
unchecked, unsafe context, not an MSBuild workspace. Optional `assembly_name`
sets and pins the generated capture assembly identity, including the identity
used for an explicitly authorized `InternalsVisibleTo` test seam; execution
rejects a build whose observed assembly name differs. Optional hexadecimal
`public_key` delay-signs that capture and pins/verifies its strong-name public
key; it requires `assembly_name` and never supplies or requests a private key.
References and replacement
defines are explicit profile inputs; omitted defines use the standalone
frontend defaults. Optional `framework_references` (`"implicit"` by default, or
`"explicit"` with at least one reference) selects whether the host framework
assemblies are added, as in analysis projects. Optional `context_sources` is an array of `{ "path": "...",
"sha256": "..." }` C# inputs needed only for resolution, not copied output.
File and context-source `sha256` values follow the manifest's optional
[`normalized_line_hashing`](#normalized-line-hashing); `prepared-sources.json` records
raw-byte hashes of the inputs it read.
The complete selected reference/source/define context is fingerprinted.

Use `context_imports` to share those pinned compiler-only sources. Each explicit
path names another schema-4 `source-preparation` manifest with empty `files`,
no `jar`, no reference/define/framework-reference overrides, and the same supported standalone
compiler profile. Only its `context_sources` and nested context imports are
selected; output edits are not inherited. Paths resolve against their declaring
manifest. Import bytes are fingerprinted, cycles and conflicting pins fail,
and shared declarations are not copied into output.

Formal inputs can be copied byte-for-byte, but binding insertion is C# only.
Native declarations and PlusCal labels are resolved directly during review;
they do not need duplicate binding comments. Formal/generated translation edits
and TLA+ mutations are rejected.

Explicit C# negative controls use a file's `mutations` array. Each entry has a
`target`, `replacement` and nonempty `reason`. Replacements are checked in the
selected C# compilation, and overlapping edits are rejected. They are labeled
`comment_only: false` in the output ledger, never passed off as approved code.
Files without edits are copied byte-for-byte; edited sources preserve their
encoding, BOM and line endings. `payload` is the typed annotation object, not a
string of directives. Serialization uses standard JSON escaping, including
comment-terminator escaping, before insertion into the C# block comment.

Preparation writes `prepared-sources.json` only after input rechecks and output
publication. It records source/output hashes, selectors, typed payloads, mutations,
compiler inputs and producing tools. Output is exclusive: never overwrite a
previous preparation. `check-prepared-sources` is readonly and rejects changed
inputs, missing/changed outputs and unexpected files. Failed or partial output
is not reusable evidence; choose a fresh directory after correcting the cause.

Exit 0 establishes copy preparation or recorded-byte readiness only, not valid
capture metadata, model adequacy, atomicity, trace conformance, refinement or
acceptance. Use the normal review/instrumentation workflow afterward.

## Review commands

```powershell
.\TlaLink.ps1 tla inspect --annotation-version 4 --source .\examples\Demo.cs --scope .\examples\demo-scope.json --target demo --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar
.\TlaLink.ps1 tla review --annotation-version 4 --source .\examples\Demo.cs --scope .\examples\demo-scope.json --target demo --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar --step demo::Admit
.\TlaLink.ps1 tla check --annotation-version 4 --source .\examples\Demo.cs --scope .\examples\demo-scope.json --target demo --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar --snapshot .\review-new.json
.\TlaLink.ps1 tla check --annotation-version 4 --source .\examples\Demo.cs --scope .\examples\demo-scope.json --target demo --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar --baseline .\review-new.json
.\TlaLink.ps1 tla inputs --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar
```

`inspect`, `check` and `review` produce `source-review` packets with independent
`links_status`, `coverage_status` and `conformance_status`. Coverage still needs
review; these commands do not execute C# or establish conformance.
`inputs` produces a `model-inputs` readiness record in the same current schema.
It does not require annotations or C#.

Common options:

| Option | Meaning |
|---|---|
| `--source`, `--model` | Explicit file/directory; repeatable, maximum 1,000 files per language |
| `--scope` | Schema-4 correspondence scope for TLA review/capture; optional on source inventory |
| `--target` | Explicit TLA+ alias; its one root must agree with any `--model` |
| `--jar` | Required trusted local JAR |
| `--reference` | Additional C# metadata reference; repeatable |
| `--define` | Full replacement preprocessor-symbol set; repeatable |
| `--step` | One qualified common step ID (`scope::name`), required for `review` |
| `--baseline` | Conservative added/removed/changed-input detection |
| `--snapshot` | Exclusive new report, never overwrite |
| `--format` | `json` (default), `text`, or `summary` |
| `--timeout` | 1..7200 seconds; default 30, per subprocess stage |

Every command also accepts one `@<file>` argument in place of its whole argument
list. The file is a schema-4 `command-arguments` document whose `arguments` array
replaces it verbatim, for example
`{"schema_version": 4, "kind": "command-arguments", "arguments": ["source", "inspect", "--source", "A.cs"]}`.
A relative file path resolves against the caller's directory; arguments inside
the document are not expanded again. Project `run` invokes each child command
this way and archives the document as the stage's `command.arguments.json`, so
large compiler contexts are not bounded by the platform command-line length.

Default C# context is Debug, nullable-enabled C# 14/net10.0, with runtime
framework references and the standard Debug/TRACE/framework symbols.
`WINDOWS` is not automatically defined for a plain net10.0 target.
This is an explicit standalone compilation, **not** a product MSBuild workspace.
Unresolved compilation produces TL202/incomplete and blocks instrumentation.
Reflection, aliasing, external calls and accesses outside supplied files retain
review obligations. Interference analysis compares resolved field symbols,
not field-name text.

## One maintained markup: `@link`

For the vocabulary specification, see the
[source correspondence vocabulary](docs/proposals/source-correspondence.md)
and its [synthetic conformance cases](docs/proposals/source-correspondence-cases.md).
The conformance matrix includes design controls as well as behavior exercised
by the executable suites; it is not itself a test result.

Declare `"annotation_version": 4` once in the root `analysis-project`.
All imported components, C# source comments and formal endpoint comments use that grammar;
components cannot select or override it. JSON `schema_version` remains 4 and
is independent of the annotation grammar version.

Standalone `inspect-source`, `inspect`, `check`, `review`, `instrument`, `validate-trace` and the
three integrated analysis commands require `--annotation-version 4`. Project
workflows pass their declared version to child commands. Missing or unsupported
versions fail explicitly; neither filenames nor comments select a version.
Commands such as `inputs`, which do not interpret bindings, need no annotation
version. Standalone P commands read the annotation version from their explicitly
selected correspondence scope instead of a CLI version option.
The marker denotes correspondence, not general implementation-language
support: the source integration remains C#, and native checker configurations
and claims remain backend-specific.

Version 2's `model`/`state`/`step` syntax, version 3's source-side `target`
references and old `@tla` headers are rejected. Maintained examples attach one
unique `scope::name` ID and its Roslyn source selector to the formal endpoint.
Attach formal markers to authored declarations
or PlusCal labels, never generated translation bodies. Regenerate translations
explicitly and collect new successor evidence,
preserving historical receipts and independent configuration/requirement pins.
Direct TLA+ variable endpoints use SANY's identifier span: place the marker after
`VARIABLE`/`VARIABLES` and immediately before that variable's name. Observation
operators remain useful for derived or entity-indexed projections.

Use a native block comment containing `@link` followed by a standard JSON object.
Formal-owned `bind.source` and associated `capture` entries are the maintained
example convention; existing nonmigrated inputs retain their explicit ownership.
Formal-owned `exclude` entries require a `source` selector and retain their
explicit `from` aliases and reason. They scope correspondence, not runtime
execution, input retention or relevant effects.
TLA+ comments may also carry an `instance` array that declares which region
fields a model instance of a kind module represents; such a comment holds only
`instance` entries and immediately precedes the INSTANCE definition (see
[instances and sites](#instances-and-sites)). C#, Dafny and P comments cannot
declare instances.
`System.Text.Json`
deserializes strict typed records, including enum-valued capture choices;
unknown fields, duplicate properties, malformed JSON and invalid array entries
fail explicitly. No XML or semicolon-language alternative is accepted.

```csharp
class Lane {
    readonly object gate = new();
    int available;

    void Acquire() {
        lock (gate) {
            available--;
        }
    }
}
```

The formal declaration owns both source selection and capture:

```tla
(* @link {
  "bind":[{"id":"credit::available","source":{"symbol":"F:Lane.available"}}],
  "capture":[{"binding":"credit::available","guard":"gate","type":"int","units":"frames"}]
} *)
ObservedAvailable == available

(* @link {
  "bind":[{"id":"credit::acquire","source":{
    "symbol":"M:Lane.Acquire","syntax":"ExpressionStatement","tokens":"available--;"
  }}],
  "capture":[{"binding":"credit::acquire","actor":"1","operation":"1",
    "point":"commit","classification":"transition","observe":["credit::available"]}]
} *)
Acquire == available' = available - 1
```

Declare formal aliases once in a schema-4 `correspondence-scope`:

```json
{
  "schema_version": 4,
  "kind": "correspondence-scope",
  "annotation_version": 4,
  "targets": [
    {"id":"credit","language":"tla","inputs":["Credit.tla"],
     "required_bindings":["credit::available","credit::acquire"]}
  ],
  "omissions": []
}
```

Targets select `tla`, `dafny` or `p`. Inputs are explicit files, relative to the
scope document; TLA+ selects exactly one root and pins its native import closure.
TLA+ targets declare `required_bindings` so deleting one inline mapping cannot
silently reduce the selected correspondence. Dafny/P select required IDs in
their backend configurations instead.
Bindings retain unique `alias::correspondence-name` identities.
Each attachment is resolved independently by Roslyn, SANY/PlusCal,
Dafny's resolved AST or the authoritative P frontend. Declaration spelling need
not match the correspondence name. Missing and duplicate counterparts fail.
A class can participate in several independent correspondences; there is no
implicit active model or cross-model proof.

TLA review/instrumentation commands require `--scope` and `--target`; optional
`--model` must agree with the selected target. `validate-trace` reuses the exact
scope pinned during instrumentation. Trace project stages declare `scope` and
`target`; `doctor` and execution validate the same selection. When that scope
declares `synchronization.primitives`, `links`, `inspect`, `check` and `review`
parse its models with the shipped primitive library (and declared custom module
folders) on the SANY search path. `instrument` and `validate-trace` take that
path only from repeated explicit `--module-path` options, which trace stages
supply for their declared primitive uses.

Integrated manifests declare `scope`, C# `sources`, and selected binding IDs
with their adapters/cases. P analysis manifests declare `scope` when they select
source bindings. Source/formal endpoints live only in C#, not duplicated in
those manifests. Native P model inputs must agree with their selected target.

A review-only `bind` needs no `capture`. It can attach to declarations,
statements or supported invocation expressions, including callbacks.
State observations can be nullary TLA+ operators or entity-indexed unary
operators. `capture` currently supports only the TLC execution adapter; it is
not an Apalache trace adapter, Dafny oracle or P monitoring adapter.

Invocation-expression bindings cannot declare an executable `point`; automatic
capture still requires a supported statement. Locks enclosing a callback's
creation site are not treated as held when its body runs. A callback must
acquire its own guard for generated shared-field capture.
State capture options are `guard`, `type` (`int`, `bool`, `string`) and `units`.
Action capture options:

- `actor`, `operation`, `connection`: scalar source expressions identifying the
  logical operation. Actor/operation are required for capture; connection defaults
  to integer zero. The user must choose meaningful stable identities.
- `entity`: optional explicit scalar object/lane identity. Entity-indexed
  observations use it as their model-operator argument; separate entities may
  hold independent guards. One entity cannot silently switch observation guards.
- `point`: `invoke`, `commit`, `complete`, `fault`, `cleanup`.
  Invoke observations precede the selected statement; commit/complete follow
  successful execution. A fault observation on an expression statement records
  its exception and rethrows it; declarations with introduced variables and
  source-lock fault capture are unsupported.
  An outer await statement may pass a delegate argument: its commit/fault
  observation surrounds the await, not the delegate body. Nested capture
  sites inside that delegate remain unsupported for the combined rewrite;
  this does not add method-completion or Task-handoff evidence.
  On one synchronous reference-type `using` statement/declaration, cleanup
  records successful implicit `IDisposable.Dispose`; fault records a disposer
  exception and rethrows it. Acquisition is evaluated once, failed acquisition
  emits no disposal event, null skips disposal, and nested lifetimes retain
  reverse cleanup order across awaits, returns and body exceptions. This
  selected compiler lowering does not support await-using, value-type/pattern
  disposal, boxing/user-defined conversions, multiple declarators or source
  locks. Cleanup/fault scheduling hooks are unsupported. Scope exit alone is
  never reported as a successful resource return or method completion.
- `classification`: `transition`, `stutter`, `unresolved`. Unresolved blocks
  instrumentation. Stutter preserves **all** model state.
- `observe`: a JSON array of state-binding IDs; captures typed source fields.
- `arguments`: a JSON array of 1..8 scalar local, parameter or literal C#
  expression strings, for example `["count","enabled","label"]`. C# string
  literal expressions may contain commas. Fields, getters, calls, indexers, reference
  objects, named/ref/out argument syntax and non-scalar types are rejected.
  An out parameter's scalar value can be captured after its assignment.
- `guard`, `reason`: review claims, not proofs of protection.
- `hook`: optional `before`/`after` scheduling callback, separate from capture.
  Generation rejects hooks inside held source locks.
- Target `hidden_actions` entries explicitly name native endpoints and reasons.
  These permit internal model transitions between observations; they are not
  implementation stutters. Hidden and observed mappings cannot overlap.

`exclude` entries require `id`, a `from` array of explicit aliases and `reason`,
and attach to the next declaration, statement or block. They do not remove code
from compilation/execution, source fingerprints or competing-access inspection.
Same-target bindings inside excluded regions and overlapping exclusions fail.

Scope `omissions` rules are optional (omit the array or leave it empty) and require `id`, `targets`, exact Roslyn method declaration
IDs in `calls`, `reason` and explicit boundary `assumptions`. They classify
synchronous void invocation statements without a comment on every log call.
They do not omit receiver/argument evaluation, transitively match wrappers,
erase awaits/disposal or prove logger effects harmless. Known modeled-state
conflicts fail; unresolved callee/dispatch effects remain visible obligations.
Source inventories with `--scope` and native review packets retain dispositions.

Model actions take zero identity parameters, actor, actor+operation, or
actor+operation+entity in that order, followed by any declared typed `arguments`.
Three identity parameters require an explicit captured entity; data arguments
do not double as entity identities. With `arguments="count,enabled"`, for example,
`Apply(actor, op, count, enabled)` receives two identity and two data parameters.
The trace binds exact argument count and int/bool/string types. Argument values
do not participate in operation/guard identity keys, create causal edges or
replace guarded shared-field observations. Hidden actions retain the existing
0..3 identity-only convention; no data domains are inferred for them.
Capture expressions exclude calls, getters, indexers and mutations.
Enum-valued identities are lowered to their integral value; UInt64-backed enums
are rejected because trace integers are signed. Mutable enum identity fields
still require an actually held guard. Enum state observations are not supported.
`actor=this` or `entity=this` gives a class receiver an execution-local reference
identity without calling user equality/hashing. Struct/interface `this`
identities are rejected. The `object:` prefix is reserved for these identities.
Simple class-reference fields, parameters and locals can likewise be identities;
null or boxed-value references fail explicitly, and getters/instance chains
remain unsupported. String identities retain their literal values.
Identity numbers are nominal labels, not causal ordering or domain IDs.
Independent pumps on one receiver still need distinct operation identities.

`operation="$call"` generates one collision-free local identity per invocation
of the enclosing block-bodied function, shared by its observation points and
preserved across awaits. Different concurrent invocations have different
identities; the `call:` prefix is reserved. Allocation does not add causal edges
or establish caller/callee, Task or queue handoffs. Use explicit handoffs where
those edges matter.

Automatic capture supports ordinary local declarations as well as expression
statements in blocks/switch sections. Using declarations are not completion
points: their disposal happens later and cannot be captured as if the
declaration completed the resource lifetime.
Return, throw and switch statements support invoke-only observation immediately
before control transfers; automatic post-return or exceptional capture is not
inferred.
Observed primitive fields must share an actually held readonly reference-field
lock. Cross-lock snapshots are rejected. This does not prove that *all other*
accesses obey that lock.

## Instrument, execute, validate

The generated TLC trace wrapper imports its own arithmetic and finite-set
operators; the user's model need not import them. A completed whole-trace
rejection reports diagnostic `TL511`. Project negative controls can require
`"expected": "rejected", "diagnostic": "TL511"`; syntax/tool/deadline failures
remain incomplete and cannot satisfy that control.

For a runnable example, use the `lanes` [project workflow](#project-workflow).
Its trace stage runs all three low-level commands and generates/restores the
standalone capture project automatically:

```powershell
.\TlaLink.ps1 project run --project .\examples\Workflow\tlalink.project.json --scenario lanes --output .\Results\lanes-trace-new
.\TlaLink.ps1 project accept --project .\examples\Workflow\tlalink.project.json --run .\Results\lanes-trace-new
```

For a custom low-level integration, `instrument` writes separate rewritten
copies, runtime source and `bindings.json`. Supply a standalone net10.0
executable project whose compiler settings match the instrumentation context
and whose compile inputs include those generated files. Restore it before
`execute`; call `TraceRuntime.Complete(args[0])` only after the workload has
been joined. The [lane workload](examples/Workflow/src/Lanes/Lanes.cs) demonstrates
completion and explicit handoffs.

`execute` takes `--manifest`, `--project`, a new `--trace` file and a new
`--output` directory. `validate-trace` takes that manifest, the
`execution.json` receipt via `--execution`, the trace, root `--model`,
approved `--config`, pinned `--jar` and a new output directory.
Inputs and existing output directories are never overwritten.

`execute` captures actual compiler source/reference hashes, compiler context,
SDK, build/run commands and the loaded entry binary. It checks generated inputs
were really compiled, and that target/language/nullable/defines match the
instrumentation context. Current execution support is one net10.0 target,
not arbitrary product projects. Additional entry-point/compiler inputs are
recorded too. Projects and the producing host are trusted, not authenticated.

Trace checking starts at configured `Init` and uses `Next` (override with
`--init`/`--next`). It keeps one consistent hidden-state trajectory while
exploring causal-compatible event orderings. Logging sequence is an identity,
not a global model ordering. Recorded operation, actual guard-object and
managed-thread orders are enforced. Manual `TraceRuntime.Emit` returns an event
ID and accepts explicit predecessor IDs for additional known causal edges.
`CaptureHandoff`/`AcceptHandoff` explicitly carry known communication edges;
see the two-lane example. They do not infer queue/task causality.
Task creation/join, queues and cross-thread handoffs are **not automatically
fully instrumented**; review/add their edges before interpreting that scope.

Supported trace configs contain only single-line `CONSTANT(S)` declarations and
single-line SPECIFICATION/INVARIANT/PROPERTY/CHECK_DEADLOCK directives. Original
properties are not re-proved: finite-prefix inclusion uses configured Init/Next
without temporal fairness. Views, symmetry and graph constraints are rejected.
One connection and 1..1000 events are supported. Parser failures, unsupported
inputs, missing completion and timeouts are incomplete, never conformance.

Result meanings:

- `conforms`: TLC found a complete matching finite-trace witness.
- `rejected`: TLC exhausted the configured finite graph without a witness,
  subject to ordinary TLC fingerprint omission risk.
- `incomplete`: no reliable result. Inspect retained logs.

Outputs include the TLC wrapper/config/log, result and content-addressed input
copies. Hashes establish recorded consistency, not host authenticity or a proof
that the compiler implements C# correctly.

## Rust source inspection

Build the separately provisioned helper with `scripts/Build-RustBridge.ps1`.
`native-toolchain.json` pins one Rust release and the rust-analyzer crate version,
with Rust 1.98 as the minimum. The helper is not bundled in the .NET package.

```powershell
.\TlaLink.ps1 rust inspect --config .\rust-source.json --output .\Results\rust-source
.\TlaLink.ps1 rust symbols find --config .\rust-source.json --name Counter `
  --output .\Results\rust-counter
.\TlaLink.ps1 rust read-source --result .\Results\rust-source\result.json --current true
```

The schema-4 `rust-source-analysis` document selects `cargo_manifest`, explicit
`sources`, `bridge`/`cargo`/`rustc` executable SHA256 pins, `features`,
`no_default_features`, and optional `target`. All paths are document-relative.
No dependency or helper provisioning occurs during inspection. The
[runnable semantic fixture](tests/TlaLink.Tests/Fixtures/RustSource/README.md)
shows complete setup and authoring.

`rust symbols` supports `find` (`--name`), `show`, `references`, `callers`,
`callees`, `describe` (`--id`), and `resolve` (`--file`, `--line`, optional
`--column`). Use exact emitted native moniker IDs, which preserve namespace
descriptor kinds; do not construct IDs by guessing names or source positions.
Locations use one-based UTF-16 line/columns. A containing-declaration ID
disambiguates nested position matches; remaining ambiguity is explicit.
Every query takes a fresh `--output` directory. Exit 0 means structural
readiness/resolution, 1 means no match/ambiguity, and 2 means incomplete.

Results retain native source symbols, function/field types, selected references,
explicit calls, await locations, native inactive-cfg spans, the selected compiler
and Cargo feature context, and the analyzer's loaded input closure. Native HIR
typing diagnostics remain explicit. `rust-source` project stages take exactly
one analysis config and use ordinary execution/acceptance/reporting.
Archive readers reconstruct typed projections without rerunning the helper.
Current-file applicability and acceptance remain separate.

These are selected source-navigation capabilities, not full Roslyn parity.
Full compiler diagnostics, CFG/dominance, alias/lock/resource checks, implicit
Drop/awaiter/operator effects, generated/procedural-macro context, Rust
automatic instrumentation remain unsupported; model-owned Rust declaration
links are supported through `rust links`.
Source readiness does not establish runtime dispatch, memory safety or refinement.

### Model-owned Rust links

`rust links --config <rust-link-analysis.json> --output <new-directory>` resolves
and presents exact Rust declarations alongside authoritative TLA+/Veil endpoints.
The schema-4 config contains `source_analysis`, `scope` and `target`; TLA+ also
requires a selected `--jar`. Add `--binding <id> --symbol <native-id>` to update
an existing model-owned selector, preserving captures and original encoding under
an exclusive write. Rust files are never modified. Whole-declaration selectors
are supported; ambiguous/missing IDs and statement selectors fail explicitly.

## Rust execution and traces

```powershell
.\TlaLink.ps1 rust check --config .\rust-trace.json --jar <pinned-tlc-jar> `
  --output .\Results\rust-new --timeout 120
.\TlaLink.ps1 rust read --result .\Results\rust-new\result.json --current true
```

`rust check` selects a strict schema-4 `rust-trace-analysis` document:

```json
{
  "schema_version": 4,
  "kind": "rust-trace-analysis",
  "scope": "scope.json",
  "target": "lifecycle",
  "cargo_manifest": "Cargo.toml",
  "binary": "rust-lifecycle",
  "sources": ["main.rs", "trace_runtime.rs"],
  "cargo": { "path": "<actual-cargo-executable>", "sha256": "<64-hex-byte-pin>" },
  "rustc": { "path": "<actual-rustc-executable>", "sha256": "<64-hex-byte-pin>" },
  "tlc_config": "Lifecycle.cfg"
}
```

Paths resolve against this document. Cargo.toml, Cargo.lock and every selected
source must exist; source globs and implicit discovery are unsupported. The Rust
release must meet the 1.98 minimum in `native-toolchain.json`; setup and CI use
its one exact tested release. Select actual compiler/Cargo binaries,
not toolchain-launcher proxies. Install prerequisites in a separate setup step;
Rust analysis never downloads or installs tools.

The correspondence scope selects one TLA+ or Veil target and exact required bindings.
Model-owned `@link` declarations need a reason describing correspondence and
one transition capture. Arguments have explicit `argument_types` (`int`, `bool`,
`string`) matching native action arity. Typed observations bind nullary model
fields and require an actual guard identity. Supported points are invoke, commit,
complete, fault and cleanup. Exact whole-declaration Rust selectors require
`source_analysis` with the same compiler/source context as execution.
Entities, hooks, statement selectors and primitive snapshots remain unsupported. The trusted harness
emits the ordinary schema-4 trace envelope with a complete trace, matching
binding/executable identity, no asserted binary hashes, and one serial thread.
Each event's predecessors must exactly match operation/thread/guard order and
explicit handoff causes. Unobserved handoffs are not inferred.

`context_inputs` explicitly lists local dependency manifests/sources and other
workspace inputs. Registry dependencies and generated build inputs remain
unsupported. Rust runs in a new copied workspace with isolated Cargo configuration and
compiler-confirmed source inputs. Build/runtime compiler libraries are pinned;
system linker/platform libraries remain a declared trust boundary. Original
capture, canonical trace and ordinary language-discriminated execution receipt
are retained. `conforms` means finite trace inclusion, `rejected` means completed
TLC exhaustion without a witness (`TL511`), and all unsupported/build/deadline
cases are incomplete. Standalone exit codes are 0/1/2 respectively.

Use a project stage with `kind = "rust-trace"`, one analysis `config`, a pinned
project TLC JAR for TLC, and optional `arguments` for the harness. For Veil select
`backend = "veil"`, `tlc_config = null`, `module`, and finite `state_limit`/
`product_state_limit`; no TLC JAR is required. Other source/model
stage settings, primitives, fairness and resource overrides are unsupported.
The root C# compiler profile is unused by Rust stages; their typed Rust context
is recorded separately. Project run/accept/report preserve the ordinary
execution-versus-acceptance distinction, including successful rejection controls
and explicitly required manual-correspondence reviews.

`rust read` independently checks archived bytes, original capture preservation,
execution identity and native TLC log/result consistency without re-execution.
`--current true` checks current bytes and compiler-library inventory as well;
missing/changed inputs are stale, not repaired. Reading evidence grants no review.
The [runnable example](examples/RustLifecycle/README.md) includes an initializer,
valid lifecycle and leaked-operation control. There is no Rust refinement,
memory-safety, exhaustive-schedule or liveness claim.

## Tests and evidence

`--links` runs formal-owned selector/capture and native CLI edit/check controls
using only the selected TLA+ JAR and pinned JDK. Core selector controls also run
under `--core`; workflow, integrated and P suites cover migrated examples and
their ordinary archive/current-applicability readers.

`--symbols` runs backend-free Roslyn/CLI controls for overloads, constructors,
generic/ref IDs, partial declarations, interfaces/operators, ambiguous positions,
UTF-16 spans, annotation independence, scoped reference/call queries, nested
sites, metadata targets, generic/extension identities, bundled member facts and
missing/dynamic compiler context. The same
controls run under `--core`, which also checks recorded compiler-context reuse.

`--primitives` selects primitive manifest structure, Roslyn operation
completeness, SANY kind-module operator resolution, review-origin, source and
verification drift, import-closure, report composition and shipped kind-module
harness/negative-control suites (`primitives-core`, `primitives-native` and
`primitive-kinds-native`). It requires only the selected TLA+ JAR and pinned
Java toolchain. Core primitive controls also run under `--core`; the native
suites also run under `--trace` and the full selection.

`--frontend` selects the native SANY/PlusCal parity, metadata/arity, import,
translation freshness, source extent and failure controls without running
unrelated proof or trace suites. It requires only the selected TLA+ JAR and
pinned Java toolchain. Endpoint and metadata resolution share one SANY pass;
parsing remains fresh, not a cached native result.

`--trace` selects scalar argument, entity/guard, causal-order and whole-trace
controls. It requires only the selected TLC JAR and pinned Java toolchain, not
Dafny, Apalache or P.

`--rust` selects native Cargo/TLC lifecycle, completed rejection control,
project acceptance/report, archive integrity and source-drift checks, plus the
rust-analyzer source bridge's declaration/type/reference/call, feature,
position-resolution, typing-defect and source-stage controls. It requires
the Rust release from `native-toolchain.json` and the selected TLC/JDK. Set
`TLALINK_CARGO` and `TLALINK_RUSTC` to actual toolchain executables, or let the
test host resolve them from the installed rustc sysroot. Windows requires its
native linker environment. Backend-free Rust capture/dependency controls also
Build the separately pinned helper first, or set `TLALINK_RUST_BRIDGE` to its
explicit built executable. Backend-free Rust capture/dependency controls also
run under `--core`; native Rust tests remain an explicit selection.

`--evidence` selects focused native regression, standalone Dafny, TLC-resource,
trace, acceptance/report and retention controls; it requires the selected
Dafny, TLC and pinned Java tools. `--core` also exercises the console regression
route without formal backends.

Consumer checkers can invoke this tool and record .NET runtime metadata.
Archive consistency, current-file applicability and project acceptance are
separate results. Preserve frozen model/source/evidence archives and do not
relabel prior runs as fresh.

The .NET suite covers grammar/encoding, semantic scope, review/coverage/drift,
capture rejection, SANY/PlusCal/import/freshness and timeout safeguards, actual
compiled executions, mutation rejection, causal ordering, explicit hidden steps
and whole-trace hidden-state consistency. Integrated controls additionally cover
Dafny resolution, verification, assumption auditing, generated-oracle comparison
and explicit cross-model correspondence obligations. See the test result
emitted by the suite for the exact current count.

SANY/PlusCal controls run inside the backend test group. Reports retain source
compiler resolution, execution receipts and independent evidence dimensions.
