#requires -Version 7
param([Parameter(Mandatory)][string]$LeanCilRoot,
      [Parameter(Mandatory)][string]$Output)

$ErrorActionPreference = 'Stop'
$revision = '313686f91f31d2e9e5425c3b5d856d1fae7c8c15'
$root = (Resolve-Path -LiteralPath $LeanCilRoot).Path
$cli = Join-Path $root 'Extractor/bin/Nethermind.LeanCIL.dll'
$work = (New-Item -ItemType Directory -Path $Output).FullName

function Run([string]$command, [string[]]$arguments) {
    & $command @arguments
    if ($LASTEXITCODE) { throw "$command $arguments failed ($LASTEXITCODE)" }
}

Push-Location $work
try {
    Copy-Item (Join-Path $root 'global.json') .
    if ((Run dotnet @($cli, '--version')) -notcontains "LeanCIL revision: $revision") {
        throw "Build the pinned LeanCIL extractor at $revision"
    }
    if ((Run git @('-C', $root, 'rev-parse', 'HEAD')) -ne $revision) { throw 'Wrong LeanCIL checkout' }
    Run git @('-C', $root, 'diff', '--exit-code', 'HEAD', '--', 'CIL', 'CIL.lean', 'lean-toolchain')
    if ((Run lean @('--version')) -notmatch 'version 4\.35\.0,') { throw 'Expected Lean 4.35.0' }
    Push-Location $root
    try { Run lake @('build','CIL') } finally { Pop-Location }
    New-Item -ItemType Directory Port | Out-Null
    foreach ($file in 'Port/Port.csproj','Port/Port.cs','Port/PortProof.lean','Port/PortContract.lean',
                       'Client.csproj','Client.cs','export.json') {
        Copy-Item (Join-Path $PSScriptRoot $file) $file
    }
    Run dotnet @('build', 'Client.csproj', '-c', 'Release')
    $bin = 'bin/Release/net11.0'
    $dll = "$bin/Port.dll"
    $hash = (Get-FileHash $dll).Hash.ToLowerInvariant()

    # Use the local, already pinned checkout as the consumer package's git dependency.
    Copy-Item (Join-Path $root 'lean-toolchain') Port
    $source = ConvertTo-Json $root.Replace('\','/')
    @"
name = "publisher"
[[require]]
name = "leancil"
git = $source
rev = "$revision"
[[lean_lib]]
name = "PortContract"
[[lean_lib]]
name = "PortProof"
"@ | Set-Content Port/lakefile.toml
    Push-Location Port
    try { Run lake @('update') } finally { Pop-Location }
    Run dotnet @($cli,'extract',$dll,'Counting.Port::Call(uint,uint)','published')
    @{schema=1;proof='../Port/PortProof.lean';proofRoot='../Port';theorem='PortProof.correct'} |
        ConvertTo-Json | Set-Content published/verification.json
    Run dotnet @($cli,'export-contracts','export.json','--output','Port.leancil.contracts')
    $digest = (Get-Content Port.leancil.contracts -Raw | ConvertFrom-Json).interfaceDigest

    foreach ($case in 'Good','Broken') {
        if ($case -eq 'Broken') {
            Copy-Item (Join-Path $PSScriptRoot 'MissingRelease.cs') Client.cs
            Run dotnet @('build','Client.csproj','-c','Release','--no-incremental')
        }
        New-Item -ItemType Directory $case | Out-Null
        Copy-Item Client.cs $case
        Copy-Item "$bin/Client.dll" $case
        Run dotnet @($cli,'extract',"$case/Client.dll",'Counting.Client::Run(uint)',"$case/cil",
            '--import','Port.leancil.contracts','--import-implementation',"Port=$dll",
            '--import-sha256',"Port=$hash",'--import-interface-sha256',"Port=$digest")
        Run dotnet @($cli,'check',"$case/cil")
    }
    & (Join-Path $PSScriptRoot 'Check.ps1') -LeanCilRoot $root -Output $work
} finally { Pop-Location }
