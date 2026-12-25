#Requires -Version 7.3
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-(alpha|beta|rc)\.\d+)?$')]
    [string]$Version,
    [Parameter(Mandatory)]
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$project = Join-Path $root 'src/BgpGen/BgpGen.csproj'
$output = (New-Item -ItemType Directory -Path $OutputDirectory).FullName
$work = [IO.Directory]::CreateTempSubdirectory('bgpgen-package-')

try {
    $targets = if ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64', 'portable' } else { throw 'Use Windows or Linux x64.' }
    foreach ($target in $targets) {
        $name = "BgpGen-v$Version-$target"
        $stage = Join-Path $work $name
        $unpacked = Join-Path $work "test-$target"
        $options = if ($target -eq 'portable') {
            '--self-contained', 'false', '-p:UseAppHost=false'
        } else {
            '--runtime', $target, '--self-contained', 'true'
        }

        dotnet publish $project -c Release -o $stage "-p:Version=$Version" -p:DebugType=None @options
        Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'README.md'), (Join-Path $root 'THIRD-PARTY-NOTICES.txt') -Destination $stage
        Copy-Item (Join-Path $root 'docs/*.md') -Destination (Join-Path $stage 'docs')
        Copy-Item (Join-Path $root 'ROADMAP.md') -Destination $stage
        $images = New-Item -ItemType Directory -Path (Join-Path $stage 'docs/architecture')
        Copy-Item (Join-Path $root 'docs/architecture/*') -Include '*.md', '*.png', '*.gif', '*.svg' -Destination $images
        New-Item -ItemType Directory -Path $unpacked | Out-Null
        if ($target -eq 'linux-x64') {
            $archive = Join-Path $output "$name.tar.gz"
            tar -czf $archive -C $stage .
            tar -xzf $archive -C $unpacked
        } else {
            $archive = Join-Path $output "$name.zip"
            [IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive)
            [IO.Compression.ZipFile]::ExtractToDirectory($archive, $unpacked)
        }

        # Exercise the download, not the build tree or the publish directory.
        Push-Location $unpacked
        try {
            foreach ($file in 'LICENSE', 'README.md', 'THIRD-PARTY-NOTICES.txt', 'docs/examples/peers.json',
                'docs/examples/routes.csv', 'docs/examples/receiver/peers.json', 'docs/examples/receiver/empty.csv') {
                if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "$name is missing $file" }
            }
            $command = if ($IsWindows) { '.\BgpGen.exe' } else { './BgpGen' }
            $arguments = @()
            if ($target -eq 'portable') {
                $command = 'dotnet'
                $arguments = @('BgpGen.dll')
            }
            $actual = & $command @arguments --version
            if (($actual -split '\+')[0] -cne "BgpGen $Version") { throw "Unexpected version: $actual" }
            $help = & $command @arguments --help examples
            if (($help -join "`n") -notmatch 'peers\.json') { throw "$name failed the offline help check" }
            Write-Host "Verified $archive ($actual)"
        } finally {
            Pop-Location
        }
    }
} finally {
    $work.Delete($true)
}
