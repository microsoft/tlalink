#requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$LeanDirectory,
    [Parameter(Mandatory)][string]$DotNet,
    [string]$Directory,
    [switch]$Plan
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$pin = (Get-Content -LiteralPath (Join-Path $root 'native-toolchain.json') -Raw | ConvertFrom-Json).leancil
if (!$Directory) {
    $Directory = if ($IsWindows) {
        Join-Path $root ".tools\leancil\$($pin.commit)"
    } else {
        [IO.Path]::Combine($HOME, '.local', 'share', 'tlalink', 'tools', 'leancil', $pin.commit)
    }
}
$Directory = [IO.Path]::GetFullPath($Directory)
$DotNet = [IO.Path]::GetFullPath($DotNet)
$LeanDirectory = [IO.Path]::GetFullPath($LeanDirectory)
$suffix = if ($IsWindows) { '.exe' } else { '' }
$lean = Join-Path $LeanDirectory "bin\lean$suffix"
$lake = Join-Path $LeanDirectory "bin\lake$suffix"
$source = Join-Path $Directory 'source'
$distribution = Join-Path $Directory 'distribution'
if ($Plan) {
    "Source: $($pin.repository) at $($pin.commit)"
    "Source directory: $source"
    "Distribution: $distribution"
    "Required SDK feature band: $($pin.dotnet_sdk)"
    "Required Lean: $($pin.lean_version) at $LeanDirectory"
    return
}
foreach ($file in @($DotNet, $lean, $lake)) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing prerequisite: $file" }
}
if (Test-Path -LiteralPath $Directory) { throw "Setup requires a new directory: $Directory" }
$sdk = @(& $DotNet --list-sdks)
$band = [Regex]::Escape(($pin.dotnet_sdk -replace '\d\d$', ''))
if ($LASTEXITCODE -ne 0 -or !($sdk | Where-Object { $_ -match "^$band\d\d " })) {
    throw "Selected host lacks the supported SDK feature band $($pin.dotnet_sdk)."
}
$version = & $lean --version
if ($LASTEXITCODE -ne 0 -or $version -notmatch [Regex]::Escape("version $($pin.lean_version),")) {
    throw "Selected Lean does not match $($pin.lean_version)."
}
New-Item -ItemType Directory -Path $Directory | Out-Null
& git init $source | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Could not initialize LeanCIL source checkout.' }
& git -C $source remote add origin $pin.repository
if ($LASTEXITCODE -ne 0) { throw 'Could not configure LeanCIL source remote.' }
& git -C $source fetch --depth 1 origin $pin.commit | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Could not fetch the pinned LeanCIL commit.' }
& git -C $source checkout --detach FETCH_HEAD | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Could not select the pinned LeanCIL commit.' }
$revision = & git -C $source rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $revision -cne $pin.commit) { throw 'LeanCIL source revision mismatch.' }
$savedPath = $env:PATH
$savedRoot = $env:DOTNET_ROOT
try {
    $env:PATH = (Join-Path $LeanDirectory 'bin') + [IO.Path]::PathSeparator +
        (Split-Path $DotNet) + [IO.Path]::PathSeparator + $savedPath
    $env:DOTNET_ROOT = Split-Path $DotNet
    Push-Location $source
    try {
        & $DotNet build (Join-Path $source 'Extractor') -c Release -o $distribution --nologo | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'Pinned LeanCIL build failed; output retained.' }
    } finally { Pop-Location }
    $assembly = Join-Path $distribution 'Nethermind.LeanCIL.dll'
    $report = & $DotNet $assembly --version
    if ($LASTEXITCODE -ne 0 -or $report -notcontains "LeanCIL revision: $($pin.commit)") {
        throw 'Built LeanCIL revision mismatch.'
    }
    $tools = [ordered]@{}
    foreach ($entry in @(
        @{ name = 'dotnet'; path = $DotNet },
        @{ name = 'leancil'; path = $assembly },
        @{ name = 'lean'; path = $lean },
        @{ name = 'lake'; path = $lake }
    )) {
        $tools[$entry.name] = @{
            path = $entry.path
            sha256 = (Get-FileHash -LiteralPath $entry.path -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    $tools | ConvertTo-Json -Depth 4
} finally {
    $env:PATH = $savedPath
    $env:DOTNET_ROOT = $savedRoot
}
