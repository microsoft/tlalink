#requires -Version 7
param([switch]$Offline)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'Native-Toolchain.ps1')
$pin = (Get-TlaLinkNativeToolchain $root).rust
$rid = if ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64' } else { throw 'Rust setup supports Windows/Linux x64.' }
if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne [Runtime.InteropServices.Architecture]::X64) {
    throw 'Rust setup requires x64.'
}
$tools = Join-Path $root ".tools\rust\$($pin.version)"
$archives = Join-Path $tools 'archives'
$destination = Join-Path $tools 'distribution'
$stage = Join-Path $tools ".staging\$([Guid]::NewGuid().ToString('N'))"
$distribution = Join-Path $stage 'distribution'
$null = New-Item -ItemType Directory -Path $archives, $distribution -Force
try {
    foreach ($component in $pin.platforms[$rid]) {
        $name = [IO.Path]::GetFileName(([Uri]$component.archive_url).AbsolutePath)
        $archive = Join-Path $archives $name
        if (!(Test-Path -LiteralPath $archive) -or
            (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $component.archive_sha256) {
            if ($Offline) { throw "Missing verified offline Rust archive: $archive" }
            Invoke-WebRequest $component.archive_url -OutFile $archive -TimeoutSec 600
            if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $component.archive_sha256) {
                throw "Rust archive checksum mismatch: $archive"
            }
        }
        $extract = Join-Path $stage $component.component
        $null = New-Item -ItemType Directory -Path $extract
        tar -xzf $archive -C $extract
        if ($LASTEXITCODE -ne 0) { throw "Could not extract $archive" }
        $package = @(Get-ChildItem -LiteralPath $extract -Directory)
        if ($package.Count -ne 1) { throw "Unexpected Rust package root: $archive" }
        $components = Get-Content -LiteralPath (Join-Path $package[0].FullName 'components')
        foreach ($part in $components) {
            $source = Join-Path $package[0].FullName $part
            foreach ($item in @(Get-ChildItem -LiteralPath $source | Where-Object Name -ne 'manifest.in')) {
                Copy-Item -LiteralPath $item.FullName -Destination $distribution -Recurse -Force
            }
        }
    }
    if (Test-Path -LiteralPath $destination) {
        $expected = @(Get-ChildItem -LiteralPath $distribution -Recurse -File)
        $actual = @(Get-ChildItem -LiteralPath $destination -Recurse -File)
        if ($expected.Count -ne $actual.Count) { throw "Rust installation differs; retained without replacement: $destination" }
        foreach ($file in $expected) {
            $existing = Join-Path $destination ([IO.Path]::GetRelativePath($distribution, $file.FullName))
            if (!(Test-Path -LiteralPath $existing) -or
                (Get-FileHash -LiteralPath $existing).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "Rust installation differs; retained without replacement: $existing"
            }
        }
    } else {
        Move-Item -LiteralPath $distribution -Destination $destination
    }
    Write-Output $destination
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
