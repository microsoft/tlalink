# Rust semantic bridge exploration

These independently synthetic sources exercise the separately built
rust-analyzer library bridge. TlaLink remains C#; the helper uses pinned
`ra_ap_load-cargo`, HIR and IDE APIs and returns a narrow typed JSON protocol.
The common `native-toolchain.json` selects one tested compiler release and a
Rust 1.98 minimum.

## Build and inspect

From the repository root, provision tools and dependencies explicitly:

```powershell
$rust = & .\scripts\Initialize-Rust.ps1
$bridge = & .\scripts\Build-RustBridge.ps1 -Toolchain $rust -Restore
$extension = if ($IsWindows) { '.exe' } else { '' }
$cargo = Join-Path $rust "bin\cargo$extension"
$rustc = Join-Path $rust "bin\rustc$extension"
```

On Windows use a Visual Studio x64 developer shell. Setup verifies official
archive checksums; the helper's Cargo.lock pins dependencies. Inspection is
offline and never installs tools. The helper is currently built separately,
not bundled into the NuGet tool.

Create a fresh copy and analysis document:

```powershell
$work = Join-Path $PWD 'Results\rust-source-example'
$null = New-Item -ItemType Directory -Path $work
foreach ($file in @('Cargo.toml', 'Cargo.lock', 'lib.rs', 'arithmetic.rs')) {
    Copy-Item (Join-Path $PWD "tests\TlaLink.Tests\Fixtures\RustSource\$file") $work
}
function Pin($path) {
    @{ path = $path; sha256 = (Get-FileHash $path).Hash.ToLowerInvariant() }
}
@{
    schema_version = 4; kind = 'rust-source-analysis'; cargo_manifest = 'Cargo.toml'
    sources = @('lib.rs', 'arithmetic.rs'); bridge = (Pin $bridge)
    cargo = (Pin $cargo); rustc = (Pin $rustc)
    features = @(); no_default_features = $false
} | ConvertTo-Json -Depth 20 | Set-Content (Join-Path $work 'source.json') -Encoding utf8NoBOM

.\TlaLink.ps1 rust inspect --config .\Results\rust-source-example\source.json `
  --output .\Results\rust-source-inventory
.\TlaLink.ps1 rust symbols find --config .\Results\rust-source-example\source.json `
  --name increment --output .\Results\rust-source-symbols
.\TlaLink.ps1 rust read-source --result .\Results\rust-source-inventory\result.json --current true
```

Use the exact emitted opaque native ID with `show`, `references`, `callers`,
`callees` or `describe`; `resolve` takes a selected file and one-based
UTF-16 line/column. Every query requires a new output directory.
`rust-source` project stages select one such config and use ordinary
run/accept/report, without pretending that source readiness is a proof.

## Measured capabilities and gaps

The `--rust` native suite checks:

| Capability | Current evidence |
|---|---|
| Function, struct, field and trait declarations | Native monikers with descriptor kinds; no name-derived model pairs |
| Function and field types | Native HIR rendering |
| References and explicit direct/method calls | Includes a generic trait-bound call |
| Source position lookup | Containing-declaration identity disambiguates a field from its struct |
| Async context | Explicit await locations; not implicit polling/completion effects |
| Cargo features | Inactive declarations are reported/excluded using native diagnostics; enabling the feature resolves them |
| Typing defects | Named wrong-return-type control remains incomplete, not a successful inventory |
| Evidence | Archive readback, exact projections and current-source drift |

Full compiler diagnostic parity, CFG/dominance, aliasing, lock/resource
semantics, implicit Drop/awaiter/operator calls, generated/procedural-macro
context and automatic instrumentation remain gaps. Exact model-owned Rust
declaration links are supported by `rust links`; the
[structured fixture](../RustStructured/README.md) exercises them on both backends.
Native source facts do not establish runtime dispatch, memory safety,
source/model correspondence or refinement. `BrokenArithmetic.rs` is a deliberate
control and is not a normal crate input.
