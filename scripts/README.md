# Explicit setup commands

Setup is separate from `doctor`, `plan`, `run`, `check-p` and acceptance.
Those analysis commands never provision or refresh tools. The checkout
[launcher](../TlaLink.ps1) performs setup before starting the CLI, as described
below; set `TLALINK_AUTO_PROVISION=false` (or `0`) to disable it.

## Common .NET host

[global.json](../global.json) is the exact SDK authority, with roll-forward
disabled. [DotNet-Toolchain.ps1](DotNet-Toolchain.ps1) discovers the
`.tools\dotnet\<version>\distribution` SDK or the selected PATH host; discovery
alone never downloads or installs. When neither has the exact SDK, the root
[launcher](../TlaLink.ps1) provisions it into `.tools\dotnet\<version>\distribution`
from the official .NET release metadata, verifying the archive's published
SHA512, and uses that host for child builds. Direct build/test commands can
select it explicitly as shown in [the reference](../REFERENCE.md#requirements-and-build).
[Toolchain.Tests.ps1](../tests/Toolchain.Tests.ps1) tests exact pin enforcement,
missing-SDK rejection, nonmutating discovery, the provisioning opt-out,
missing-tool detection and PowerShell syntax.

## .NET tool packaging

With the selected SDK, `dotnet pack .\src\tlalink\TlaLink.csproj --configuration
Release --output .\dist` creates the .NET tool package without publishing it.
Use [ToolPackage.Tests.ps1](../tests/ToolPackage.Tests.ps1) with `-Package` to
install and restore it from an isolated offline feed and exercise the installed
CLI outside this checkout. Optional `-Jar` and `-JavaHome` select already
provisioned native prerequisites for Java/instrumentation smoke tests; they do
not download anything. The test restores its environment and removes its
temporary consumer/cache directory afterwards.

Consumer build setup uses a committed local tool manifest and
`dotnet tool restore`; native provisioning stays separate.
See [package commands and boundaries](../REFERENCE.md#net-tool-package).

## Prebuilt native tools

Use the installed CLI's `dotnet tlalink toolchain restore --directory .\.tools
--timeout 600` for idempotent JDK/TLC/Dafny/Apalache/P compiler setup; checkout
users can invoke `.\TlaLink.ps1 toolchain restore`, whose `--directory` defaults
to the checkout's `.tools`. For any other command the launcher restores just the
tools whose pinned entrypoint is missing from that cache before starting the CLI.
The bundled
[archive catalogue](../analysis-toolchain.json) reuses the Java/native pin
authorities. Offline mode rechecks cached archive and installation bytes.
Repair requires `--exclusive true` after stopping all cache users and retains
displaced files; it never upgrades version pins or edits project requirements.
See [the full command contract](../REFERENCE.md#native-tool-restore) for selection,
paths, prerequisites and incomplete outcomes. Extended P source builds remain
the separate workflow below.

## Rust toolchain and source bridge

`Initialize-Rust.ps1` explicitly provisions the tested compiler, Cargo, standard
libraries and Rust sources from SHA256-pinned official archives in
`native-toolchain.json`. It installs only into the checkout's ignored `.tools`
cache, never changes the machine toolchain, and checks installed bytes against
freshly extracted archives before reusing an existing installation.
`-Offline` requires all verified archives already present.

`Build-RustBridge.ps1 -Toolchain <distribution> -Restore` resolves/fetches the
helper's locked crate dependencies and builds its release executable separately.
Without `-Restore` the build is offline. The shared descriptor owns the tested
Rust release and analyzer crate version; the helper declares a Rust 1.98 minimum.
Windows needs a Visual Studio x64 developer shell. No analysis command invokes
either setup step.

See the [Rust source fixture](../tests/TlaLink.Tests/Fixtures/RustSource/README.md)
for the measured semantic capabilities and gaps, and the
[Rust lifecycle example](../examples/RustLifecycle/README.md) for finite trace
execution. The source helper is not currently bundled in the .NET package.

## LeanCIL

`Initialize-LeanCil.ps1 -LeanDirectory <installed Lean 4.35> -DotNet <SDK 11 host>`
builds the exact LeanCIL revision from `native-toolchain.json` and prints the four
tool pins used by `leancil-verify` configs. `-Plan` is read-only; `-Directory` selects
a new destination. Lean and the supported SDK feature band must already be installed.
The script does not upgrade them or overwrite a distribution.

The default Linux destination is under Linux home, avoiding mounted Windows
tool paths; a wholly Linux workflow may select a relative directory. The Windows
default is the ignored checkout cache. See
[compiled-method proofs](../REFERENCE.md#leancil-compiled-method-proofs) for the
analysis boundary, native controls and independent archive checks.
The opt-in [native workflow](../.github/workflows/leancil.yml) provisions the pinned
SDK and SHA256-verified Lean archive, then runs the same setup and focused controls
on Windows and Linux. It is manually dispatched, not a default CI prerequisite.

## Extended P (Windows x64 / PowerShell 7)

`Initialize-ExtendedP.ps1` translates the maintained
[source-pinned recipes](../examples/Dispatcher/setup/README.md) into reusable
explicit setup/build steps. Select one or more `-Engines pex,psym,pobserve,pverifier`
and a **new** `-Output` directory. There is no automatic fallback or
overwrite/reuse of a selected installation.

| Parameter | Contract |
|---|---|
| `-Engines`, `-Output` | Required explicit engine list and new output directory |
| `-Plan` | Validate local input paths and generation-patch pins; describe setup without writing, downloading or building |
| `-CheckPrerequisites` | Also check pinned installed SDK/runtime and Git; no writes/downloads/builds |
| `-PFiles`, `-PExPom`, `-PSymPom` | Explicit P models and authored version-pinned Java build recipes for selected artifact engines |
| `-PExName`, `-PSymName` | Generated Java project names (default `NativePEx`, `NativePSym`) |
| `-ObserveFiles`, `-MonitorInputs` | Explicit P monitor models and Java parser source files |
| `-ObservePom`, `-ObserveRuntimePom`, `-ObserveName` | Authored monitor/runtime recipes and generated monitor name |
| `-DependencyArchive`, `-DependencyArchiveSha256` | Optional independently reviewed ZIP pin for immutable dependency-cache reuse |

The command requires the separately provisioned SDK from
[global.json](../global.json), .NET 8 runtime from
[native-toolchain.json](../native-toolchain.json) and Git.
It does not install these machine prerequisites. Actual SDK/
runtime host information and commands are logged. Source commits, JDK/Maven/
SBT/Z3 archives and maintained generation patches have exact pins. Builds use
separate source clones and publish complete compiler/launcher closures; they
do not modify an official installed P compiler or generated Java afterwards.
PVerifier uses source-built UCLID5 and the truthful Windows launcher; PObserve
uses source-built runtime Java and explicit parser inputs.

Without a dependency archive, the explicit setup invocation provisions
version-selected build dependencies into fresh private caches. A dependency
archive may contain only `maven-cache/`, `nuget-cache/`, `sbt-global/`,
`sbt-boot/`, `ivy-cache/` and `coursier-cache/`. Supply its reviewed SHA256;
NuGet has no online sources, Maven uses offline package builds and UCLID uses
SBT offline dependency resolution. Pinned upstream source/tool archives still
require network access.
Missing dependencies or pin mismatches fail clearly, retain partial output,
and require a new directory on retry. Never derive an approval pin merely to
clear a failed setup or update dependencies with a latest-version goal.

Retain the **whole** setup directory, generated inputs, dependency caches and
logs unchanged. The files are setup provenance, not a new evidence format,
acceptance receipt, source correspondence approval or byte-reproducibility
promise. Before analysis, select the full build/compiler/runtime closure as
ordinary project review inputs. SDK/runtime installations are separately
trusted prerequisites, not authenticated by a version string.

The [Dispatcher wrapper](../examples/Dispatcher/setup/Initialize-Native.ps1)
supplies maintained public models/POMs. Its
[project initializer](../examples/Dispatcher/setup/Initialize-NativeProjects.ps1)
expands retained files plus the selected SDK/runtime closure into the existing
schema-4 human-review obligation. It never grants review. For ordinary pinned
Java setup see `Initialize-Java.ps1` and the root `java-toolchain.json`.
