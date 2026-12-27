[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$BuildDirectory,
    [string]$OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $BuildDirectory) {
    $BuildDirectory = Join-Path $repoRoot 'artifacts\native-build'
}
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'artifacts\native'
}

function Resolve-CMake {
    $cmakeCommand = Get-Command cmake.exe -ErrorAction SilentlyContinue
    if ($cmakeCommand) {
        return $cmakeCommand.Source
    }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $vsRoot = & $vswhere -latest -products * -property installationPath
        if ($vsRoot) {
            $candidate = Join-Path $vsRoot 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
            if (Test-Path -LiteralPath $candidate) {
                return $candidate
            }
        }
    }

    throw 'CMake was not found. Install CMake or the Visual Studio CMake tools.'
}

$cmake = Resolve-CMake
$sourceDirectory = Join-Path $repoRoot 'native'

& $cmake -S $sourceDirectory -B $BuildDirectory -A x64
if ($LASTEXITCODE -ne 0) {
    throw "CMake configure failed with exit code $LASTEXITCODE."
}

& $cmake --build $BuildDirectory --config $Configuration --parallel
if ($LASTEXITCODE -ne 0) {
    throw "Native build failed with exit code $LASTEXITCODE."
}

$configurationDirectory = Join-Path $BuildDirectory $Configuration
if (-not (Test-Path -LiteralPath $configurationDirectory)) {
    $configurationDirectory = $BuildDirectory
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

$artifacts = @(
    @{ Source = Join-Path $configurationDirectory 'RDPWrap.dll'; Name = 'RDPWrap.dll' },
    @{ Source = Join-Path $configurationDirectory 'RDPWrapOffsetFinder.exe'; Name = 'RDPWrapOffsetFinder.exe' }
)

foreach ($artifact in $artifacts) {
    if (-not (Test-Path -LiteralPath $artifact.Source)) {
        throw "Expected native artifact was not produced: $($artifact.Source)"
    }

    Copy-Item -LiteralPath $artifact.Source -Destination (Join-Path $OutputDirectory $artifact.Name) -Force
}

Get-ChildItem -LiteralPath $OutputDirectory -File |
    Where-Object { $_.Name -in @('RDPWrap.dll', 'RDPWrapOffsetFinder.exe') } |
    Select-Object Name, Length, @{ Name = 'SHA256'; Expression = { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } }
