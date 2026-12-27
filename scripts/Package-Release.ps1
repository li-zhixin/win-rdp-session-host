[CmdletBinding()]
param(
    [string]$Version = '0.0.1',
    [switch]$SkipNative,
    [switch]$SkipInstaller,
    [switch]$SignIfConfigured
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$stageDirectory = Join-Path $artifactsRoot 'staging\WinRdpSessionHost'
$publishDirectory = Join-Path $artifactsRoot 'publish\win-x64'
$releaseDirectory = Join-Path $artifactsRoot 'release'
$projectPath = Join-Path $repoRoot 'src\WinRdpSessionHost.Cli\WinRdpSessionHost.Cli.csproj'

if ($Version -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$') {
    throw "Version '$Version' is not a valid semantic version."
}

function Reset-Directory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $artifactsPrefix = [System.IO.Path]::GetFullPath($artifactsRoot) +
        [System.IO.Path]::DirectorySeparatorChar
    if (-not $fullPath.StartsWith(
            $artifactsPrefix,
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to remove directory outside artifacts: $fullPath"
    }

    if (Test-Path -LiteralPath $fullPath) {
        Remove-Item -LiteralPath $fullPath -Recurse -Force
    }

    New-Item -ItemType Directory -Path $fullPath -Force | Out-Null
}

function Find-SignTool {
    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path -LiteralPath $kitsRoot) {
        $candidate = Get-ChildItem -LiteralPath $kitsRoot -Filter signtool.exe -Recurse |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($candidate) {
            return $candidate.FullName
        }
    }

    throw 'signtool.exe was not found. Install the Windows SDK.'
}

function Invoke-SignFile {
    param(
        [Parameter(Mandatory = $true)][string]$SignTool,
        [Parameter(Mandatory = $true)][string]$PfxPath,
        [Parameter(Mandatory = $true)][string]$PfxPassword,
        [Parameter(Mandatory = $true)][string]$FilePath
    )

    & $SignTool sign `
        /f $PfxPath `
        /p $PfxPassword `
        /fd SHA256 `
        /tr 'http://timestamp.digicert.com' `
        /td SHA256 `
        $FilePath
    if ($LASTEXITCODE -ne 0) {
        throw "Code signing failed for $FilePath with exit code $LASTEXITCODE."
    }
}

if (-not $SkipNative) {
    & (Join-Path $PSScriptRoot 'Build-Native.ps1')
}

Reset-Directory -Path $publishDirectory
Reset-Directory -Path $stageDirectory
Reset-Directory -Path $releaseDirectory

& dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:InformationalVersion=$Version `
    -o $publishDirectory `
    -tl:off
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Copy-Item -LiteralPath (Join-Path $publishDirectory 'WinRdpSessionHost.Cli.exe') `
    -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $artifactsRoot 'native\RDPWrap.dll') `
    -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $artifactsRoot 'native\RDPWrapOffsetFinder.exe') `
    -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $repoRoot 'config\rdpwrap.base.ini') `
    -Destination (Join-Path $stageDirectory 'rdpwrap.base.ini')
Copy-Item -LiteralPath (Join-Path $repoRoot 'README.md') -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $repoRoot 'README.zh-CN.md') -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Destination $stageDirectory
Copy-Item -LiteralPath (Join-Path $repoRoot 'licenses') `
    -Destination $stageDirectory `
    -Recurse
Set-Content -LiteralPath (Join-Path $stageDirectory 'VERSION.txt') `
    -Value $Version `
    -Encoding ascii

$reportedVersion = (& (Join-Path $stageDirectory 'WinRdpSessionHost.Cli.exe') version).Trim()
if ($LASTEXITCODE -ne 0 -or $reportedVersion -ne $Version) {
    throw "Published CLI reported version '$reportedVersion'; expected '$Version'."
}

$pfxPath = $null
$pfxTemporaryDirectory = $null
try {
    $certificateBase64 = $env:WINDOWS_CERT_PFX_BASE64
    $certificatePassword = $env:WINDOWS_CERT_PASSWORD
    $signingEnabled = $SignIfConfigured -and
        -not [string]::IsNullOrWhiteSpace($certificateBase64) -and
        -not [string]::IsNullOrWhiteSpace($certificatePassword)

    $signTool = $null
    if ($signingEnabled) {
        $pfxTemporaryDirectory = Join-Path ([System.IO.Path]::GetTempPath()) `
            ("win-rdp-sign-" + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $pfxTemporaryDirectory -Force | Out-Null
        $pfxPath = Join-Path $pfxTemporaryDirectory 'certificate.pfx'
        [System.IO.File]::WriteAllBytes(
            $pfxPath,
            [Convert]::FromBase64String($certificateBase64))
        $signTool = Find-SignTool

        foreach ($fileName in @(
                'WinRdpSessionHost.Cli.exe',
                'RDPWrap.dll',
                'RDPWrapOffsetFinder.exe')) {
            Invoke-SignFile `
                -SignTool $signTool `
                -PfxPath $pfxPath `
                -PfxPassword $certificatePassword `
                -FilePath (Join-Path $stageDirectory $fileName)
        }

        Write-Output 'Code signing: binaries signed.'
    } elseif ($SignIfConfigured) {
        Write-Output 'Code signing: skipped (certificate secrets are not configured).'
    }

    $portableZip = Join-Path $releaseDirectory `
        "WinRdpSessionHost-$Version-x64-portable.zip"
    Compress-Archive -Path (Join-Path $stageDirectory '*') `
        -DestinationPath $portableZip `
        -CompressionLevel Optimal

    if (-not $SkipInstaller) {
        $isccCommand = Get-Command iscc.exe -ErrorAction SilentlyContinue
        $iscc = if ($isccCommand) {
            $isccCommand.Source
        } else {
            $fallback = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
            if (Test-Path -LiteralPath $fallback) {
                $fallback
            } else {
                $null
            }
        }

        if (-not $iscc) {
            throw 'ISCC.exe was not found. Install Inno Setup 6.'
        }

        $issPath = Join-Path $repoRoot 'installer\WinRdpSessionHost.iss'
        & $iscc `
            "/DMyAppVersion=$Version" `
            "/DStageDir=$stageDirectory" `
            "/DOutputDir=$releaseDirectory" `
            $issPath
        if ($LASTEXITCODE -ne 0) {
            throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
        }

        $setupPath = Join-Path $releaseDirectory `
            "WinRdpSessionHost-$Version-x64-setup.exe"
        if ($signingEnabled) {
            Invoke-SignFile `
                -SignTool $signTool `
                -PfxPath $pfxPath `
                -PfxPassword $certificatePassword `
                -FilePath $setupPath
            Write-Output 'Code signing: installer signed.'
        }
    }
}
finally {
    if ($pfxPath -and (Test-Path -LiteralPath $pfxPath)) {
        Remove-Item -LiteralPath $pfxPath -Force
    }

    if ($pfxTemporaryDirectory -and
        (Test-Path -LiteralPath $pfxTemporaryDirectory)) {
        Remove-Item -LiteralPath $pfxTemporaryDirectory -Recurse -Force
    }
}

$releaseFiles = Get-ChildItem -LiteralPath $releaseDirectory -File |
    Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
    Sort-Object Name
$checksumLines = foreach ($file in $releaseFiles) {
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash *$($file.Name)"
}
Set-Content -LiteralPath (Join-Path $releaseDirectory 'SHA256SUMS.txt') `
    -Value $checksumLines `
    -Encoding ascii

Get-ChildItem -LiteralPath $releaseDirectory -File |
    Sort-Object Name |
    Select-Object Name, Length
