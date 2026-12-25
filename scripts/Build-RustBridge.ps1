#requires -Version 7
param(
    [Parameter(Mandatory)][string]$Toolchain,
    [switch]$Restore
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Native-Toolchain.ps1')
$pin = (Get-TlaLinkNativeToolchain $root).rust
$Toolchain = [IO.Path]::GetFullPath($Toolchain)
$extension = if ($IsWindows) { '.exe' } else { '' }
$cargo = Join-Path $Toolchain "bin\cargo$extension"
$rustc = Join-Path $Toolchain "bin\rustc$extension"
$manifest = Join-Path $root 'src\tlalink\Rust\Bridge\Cargo.toml'
$target = Join-Path $root '.tools\rust-bridge\target'
$cargoHome = Join-Path $root '.tools\rust-bridge\cargo-home'
$previous = @{}
$pushed = $false
foreach ($name in @('PATH', 'RUSTC', 'CARGO_HOME')) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
    $env:PATH = "$(Join-Path $Toolchain 'bin')$([IO.Path]::PathSeparator)$env:PATH"
    $env:RUSTC = $rustc
    $env:CARGO_HOME = $cargoHome
    $version = (& $rustc --version --verbose) -join "`n"
    if ($LASTEXITCODE -ne 0 -or $version -notmatch "(?m)^release: $([Regex]::Escape($pin.version))$") {
        throw "Bridge setup requires the shared Rust $($pin.version) toolchain."
    }
    Push-Location ([IO.Path]::GetPathRoot($root))
    $pushed = $true
    if ($Restore) {
        if (!(Test-Path -LiteralPath (Join-Path (Split-Path $manifest) 'Cargo.lock'))) {
            & $cargo generate-lockfile --manifest-path $manifest
            if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the Rust bridge lock file.' }
        }
        & $cargo fetch --manifest-path $manifest --locked
        if ($LASTEXITCODE -ne 0) { throw 'Could not restore Rust bridge prerequisites.' }
    }
    $metadata = (& $cargo metadata --manifest-path $manifest --no-deps --offline --locked --format-version 1) -join "`n"
    if ($LASTEXITCODE -ne 0) { throw 'Rust bridge prerequisites are missing; explicitly run setup with -Restore.' }
    $package = ($metadata | ConvertFrom-Json).packages | Where-Object name -eq 'tlalink-rust-bridge'
    foreach ($dependency in $package.dependencies | Where-Object name -like 'ra_ap_*') {
        if ($dependency.req -cne "=$($pin.analyzer_version)") { throw 'Rust bridge analyzer crates differ from the shared pin.' }
    }
    & $cargo build --manifest-path $manifest --offline --locked --release --jobs 2 --target-dir $target
    if ($LASTEXITCODE -ne 0) { throw 'Rust bridge build failed.' }
    Write-Output (Join-Path $target "release\tlalink-rust-bridge$extension")
} finally {
    if ($pushed) { Pop-Location }
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
