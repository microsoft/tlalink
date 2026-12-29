#requires -Version 7
param([Parameter(Mandatory)][string]$LeanCilRoot,
      [Parameter(Mandatory)][string]$Output)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$framework = Join-Path (Resolve-Path $LeanCilRoot) '.lake/build/lib/lean'
$work = (Resolve-Path $Output).Path
$primitive = Join-Path $PSScriptRoot '../../src/tlalink/Veil/Primitives/TlaLinkCountingResource.lean'
$source = (Get-Content $primitive -Raw).Replace("`r`n","`n")
# Only the Veil registration depends on Lean 4.36. Retain the exact state and definitions.
$header = "module`npublic import Veil`n`n@[expose] public section`nnamespace TlaLinkCountingResource`n`n@[veil_decl] "
if (!$source.StartsWith($header, [StringComparison]::Ordinal)) { throw 'Unexpected Veil primitive header' }
$pure = "namespace TlaLinkCountingResource`n`n" + $source.Substring($header.Length)

function Compile([string]$module, [switch]$Reject) {
    $log = @(& lean --root=. -o "$module.olean" "$module.lean" 2>&1)
    $code = $LASTEXITCODE
    $log | Set-Content "$module.log"
    if ($Reject) {
        $errors = @($log -match 'error:')
        if ($code -ne 1 -or $errors.Count -ne 4 -or
            ($errors -notmatch 'error: cil_kernel_rfl: the kernel does not accept the two sides as equal')) {
            throw "Expected the release equation to fail: $log"
        }
    } elseif ($code -or $log -match 'sorryAx|declaration uses .sorry') {
        throw "Failed to check ${module}: $log"
    }
}

$saved = $env:LEAN_PATH
foreach ($case in 'Good','Broken') {
    Push-Location (Join-Path $work "$case/cil")
    try {
        $env:LEAN_PATH = $PWD.Path + [IO.Path]::PathSeparator + $framework
        $pure | Set-Content TlaLinkCountingResource.lean
        Compile TlaLinkCountingResource
        Compile Extracted
        foreach ($module in 'Scenario','Cleanup','Leak') {
            Copy-Item (Join-Path $PSScriptRoot "$module.lean") .
        }
        Compile Scenario
        if ($case -eq 'Good') {
            Compile Cleanup
            'PASS: both clients release and restore capacity for all four read outcomes.'
        } else {
            Compile Leak
            Compile Cleanup -Reject
            'PASS: missing release strands client 2 on both paths and fails the same cleanup proof.'
        }
    } finally {
        $env:LEAN_PATH = $saved
        Pop-Location
    }
}
