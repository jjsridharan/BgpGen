#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $Baseline = 'main',
    [ValidateRange(1, 30)] [int] $Runs = 5,
    [ValidateRange(1, 65536)] [int] $RoutesPerFamily = 10000,
    [switch] $Quick,
    [switch] $Logging,
    [string] $Output = (Join-Path $PSScriptRoot 'results')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$temp = [System.IO.Directory]::CreateTempSubdirectory('BgpGen-compare-').FullName
Push-Location $root
try {
    $base = git rev-parse --verify --end-of-options "${Baseline}^{commit}"
    $candidate = git rev-parse HEAD
    if (git status --porcelain -- src/BgpGen) {
        $candidate += ' + local changes'
    }

    # Build the base from its own tree, without switching branches or touching the user's files.
    $archive = Join-Path $temp 'base.tar'
    git archive -o $archive $base
    tar -xf $archive -C $temp
    $project = 'src/BgpGen/BgpGen.csproj'
    $baseOut = Join-Path $temp 'baseline'
    $headOut = Join-Path $temp 'candidate'
    dotnet publish (Join-Path $temp $project) -c Release -p:UseAppHost=false -o $baseOut
    dotnet publish $project -c Release -p:UseAppHost=false -p:BaseOutputPath=bin/bench/ -o $headOut
    dotnet build $PSScriptRoot -c Release -p:BaseOutputPath=bin/bench/
    $runner = Join-Path $PSScriptRoot 'bin/bench/Release/net10.0/BgpGen.Benchmarks.dll'
    $profile = if ($Quick) { 'quick' } else { 'full' }
    $mode = if ($Logging) { 'logging' } else { 'paired' }
    dotnet $runner (Join-Path $baseOut 'BgpGen.dll') (Join-Path $headOut 'BgpGen.dll') `
        $outputPath $base $candidate $Runs $RoutesPerFamily $profile $mode
    Write-Host "Report: $(Join-Path $outputPath 'report.md')"
}
finally {
    Pop-Location
    [System.IO.Directory]::Delete($temp, $true)
}
