#requires -Version 7
param(
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Cargo,
    [Parameter(Mandatory)][string]$Rustc,
    [Parameter(Mandatory)][string]$Jar
)
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Output must be a new directory.' }
function Get-Pin([string]$Path) {
    $Path = [IO.Path]::GetFullPath($Path)
    return @{ path = $Path; sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
}
$cargoPin = Get-Pin $Cargo
$rustcPin = Get-Pin $Rustc
$jarPin = Get-Pin $Jar
$null = New-Item -ItemType Directory -Path $Output
foreach ($file in @('Cargo.toml', 'Cargo.lock', 'main.rs', 'trace_runtime.rs', 'Lifecycle.tla', 'Lifecycle.cfg', 'scope.json')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination (Join-Path $Output $file)
}
$analysis = @{
    schema_version = 4; kind = 'rust-trace-analysis'; scope = 'scope.json'; target = 'lifecycle'
    cargo_manifest = 'Cargo.toml'; binary = 'rust-lifecycle'; sources = @('main.rs', 'trace_runtime.rs')
    cargo = $cargoPin; rustc = $rustcPin; tlc_config = 'Lifecycle.cfg'
}
$analysisFile = Join-Path $Output 'rust-trace.json'
$analysis | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $analysisFile -Encoding utf8NoBOM
$hash = (Get-FileHash -LiteralPath $analysisFile -Algorithm SHA256).Hash.ToLowerInvariant()
$project = @{
    schema_version = 4; kind = 'analysis-project'; annotation_version = 4; id = 'rust-lifecycle'
    tools = @{ jar = $jarPin }
    compiler = @{
        target_framework = 'net10.0'; language_version = '14'; nullable = 'enable'
        checked = $false; allow_unsafe = $true; references = @()
    }
    requirements = 'requirements.json'; review_directory = 'reviews'
    scenarios = @(
        @{ id = 'valid'; stages = @(@{ id = 'trace'; kind = 'rust-trace'; config = 'rust-trace.json'; timeout_seconds = 120 }) },
        @{ id = 'leak'; stages = @(@{ id = 'trace'; kind = 'rust-trace'; config = 'rust-trace.json'; timeout_seconds = 120; arguments = @('--leak') }) }
    )
    obligations = @(
        @{
            id = 'manual-correspondence'; origin = 'agent'
            claim = 'The single-thread Rust captures faithfully report acquire, release and finish calls for this synthetic example.'
            assumptions = @('No concurrency is inferred from the serial trace.', 'TLC checks this finite trace, not Rust refinement or memory safety.')
            inputs = @('main.rs', 'trace_runtime.rs', 'Lifecycle.tla', 'scope.json', 'rust-trace.json')
        }
    )
}
$requirements = @{
    schema_version = 4; kind = 'acceptance-policy'; project = 'rust-lifecycle'
    requirements = @(
        @{ id = 'valid-trace'; scenario = 'valid'; stage = 'trace'; expected = 'passed'; config_sha256 = $hash; reviews = @('manual-correspondence') },
        @{ id = 'leak-control'; scenario = 'leak'; stage = 'trace'; expected = 'rejected'; diagnostic = 'TL511'; config_sha256 = $hash; reviews = @('manual-correspondence') }
    )
}
$project | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath (Join-Path $Output 'tlalink.project.json') -Encoding utf8NoBOM
$requirements | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath (Join-Path $Output 'requirements.json') -Encoding utf8NoBOM
Write-Output (Join-Path $Output 'tlalink.project.json')
