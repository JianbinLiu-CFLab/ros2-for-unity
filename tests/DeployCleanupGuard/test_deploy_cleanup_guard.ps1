# Copyright (c) 2026 Jianbin Liu.
#
# Regression tests for the stale plugin cleanup guard in deploy_unity_plugins.ps1.
# The deploy script runs against a missing install root, so it stops right after cleanup.

$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("r2fu-cleanup-guard-" + [guid]::NewGuid())
$fakeRepo = Join-Path $work "repo"
New-Item -ItemType Directory -Path $fakeRepo -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot "deploy_unity_plugins.ps1") -Destination $fakeRepo
$deploy = Join-Path $fakeRepo "deploy_unity_plugins.ps1"
$shell = (Get-Process -Id $PID).Path
$script:failures = 0

function Get-Layout([string]$Plugins) {
    $p = $Plugins.TrimEnd('\', '/')
    $asset = Split-Path -Parent $p
    $install = Split-Path -Parent $asset
    return @{
        Plugins = $p
        Native = Join-Path $p "Windows\x86_64"
        Share = Join-Path $install "StreamingAssets\Ros2ForUnity\share"
        Legacy = Join-Path $asset "StreamingAssets"
    }
}

function New-Outputs([string]$Plugins) {
    $l = Get-Layout $Plugins
    New-Item -ItemType Directory -Path $l.Plugins, $l.Share, $l.Legacy -Force | Out-Null
    if (-not (Test-Path -LiteralPath $l.Native)) {
        New-Item -ItemType Directory -Path $l.Native -Force | Out-Null
        New-Item -ItemType File -Path (Join-Path $l.Native "native.dll") -Force | Out-Null
    }
    foreach ($f in @((Join-Path $l.Plugins "managed.dll"), (Join-Path $l.Plugins "metadata_ros2cs.xml"),
                     (Join-Path $l.Plugins "user.txt"), (Join-Path $l.Share "index"), (Join-Path $l.Legacy "legacy"))) {
        New-Item -ItemType File -Path $f -Force | Out-Null
    }
}

function Test-OutputsPresent([string]$Plugins) {
    $l = Get-Layout $Plugins
    return (Test-Path -LiteralPath (Join-Path $l.Plugins "managed.dll")) -and
           (Test-Path -LiteralPath (Join-Path $l.Plugins "metadata_ros2cs.xml")) -and
           (Test-Path -LiteralPath (Join-Path $l.Plugins "user.txt")) -and
           (Test-Path -LiteralPath (Join-Path $l.Share "index")) -and
           (Test-Path -LiteralPath (Join-Path $l.Legacy "legacy"))
}

function Test-OutputsRemoved([string]$Plugins) {
    $l = Get-Layout $Plugins
    return -not (Test-Path -LiteralPath (Join-Path $l.Plugins "managed.dll")) -and
           -not (Test-Path -LiteralPath (Join-Path $l.Plugins "metadata_ros2cs.xml")) -and
           (Test-Path -LiteralPath (Join-Path $l.Plugins "user.txt")) -and
           -not (Test-Path -LiteralPath $l.Native) -and
           -not (Test-Path -LiteralPath $l.Share) -and
           -not (Test-Path -LiteralPath $l.Legacy)
}

function Invoke-Deploy([string]$Plugins) {
    # Windows PowerShell turns child stderr into terminating errors under Stop.
    $ErrorActionPreference = "Continue"
    return (& $shell -NoProfile -ExecutionPolicy Bypass -File $deploy $Plugins (Join-Path $work "missing-install") 2>&1 | Out-String)
}

function Write-Result([string]$Name, [bool]$Ok, [string]$Output) {
    if ($Ok) {
        Write-Host "PASS $Name"
    } else {
        Write-Host "FAIL $Name"
        Write-Host (($Output -split "`n" | Select-Object -Last 3) -join "`n")
        $script:failures++
    }
}

function Assert-Allowed([string]$Name, [string]$Plugins) {
    $output = Invoke-Deploy $Plugins
    Write-Result $Name ((-not ($output -match "Refusing")) -and (Test-OutputsRemoved $Plugins)) $output
}

function Assert-Refused([string]$Name, [string]$Plugins, [scriptblock]$Extra = { $true }) {
    $output = Invoke-Deploy $Plugins
    Write-Result $Name (($output -match "Refusing") -and (Test-OutputsPresent $Plugins) -and (& $Extra)) $output
}

try {
    $staging = Join-Path $fakeRepo "install\asset\Ros2ForUnity\Plugins"
    New-Outputs $staging
    Assert-Allowed "staging asset first build" ($staging + "\")

    $withMetadata = Join-Path $work "a\Assets\Ros2ForUnity\Plugins"
    New-Outputs $withMetadata
    New-Item -ItemType File -Path (Join-Path $work "a\Assets\Ros2ForUnity\metadata_ros2_for_unity.xml") | Out-Null
    Assert-Allowed "asset with metadata" $withMetadata

    $other = Join-Path $work "b\Assets\OtherAsset\Plugins"
    New-Outputs $other
    Assert-Refused "other asset without metadata" $other

    $sameName = Join-Path $work "c\Assets\Ros2ForUnity\Plugins"
    New-Outputs $sameName
    Assert-Refused "Ros2ForUnity name outside staging without metadata" $sameName

    $runtime = Join-Path $work "d\Assets\Ros2ForUnity\Runtime"
    New-Outputs $runtime
    New-Item -ItemType File -Path (Join-Path $work "d\Assets\Ros2ForUnity\metadata_ros2_for_unity.xml") | Out-Null
    Assert-Refused "non-Plugins directory inside an asset" $runtime

    $metadataDir = Join-Path $work "e\Assets\Ros2ForUnity\Plugins"
    New-Outputs $metadataDir
    New-Item -ItemType Directory -Path (Join-Path $work "e\Assets\Ros2ForUnity\metadata_ros2_for_unity.xml") | Out-Null
    Assert-Refused "metadata path is a directory" $metadataDir

    $outside = Join-Path $work "outside"
    New-Item -ItemType Directory -Path $outside | Out-Null
    New-Item -ItemType File -Path (Join-Path $outside "keep.dll") | Out-Null
    $linked = Join-Path $work "f\Assets\Ros2ForUnity\Plugins"
    New-Item -ItemType Directory -Path (Join-Path $linked "Windows") -Force | Out-Null
    New-Item -ItemType File -Path (Join-Path $work "f\Assets\Ros2ForUnity\metadata_ros2_for_unity.xml") | Out-Null
    New-Item -ItemType Junction -Path (Join-Path $linked "Windows\x86_64") -Target $outside | Out-Null
    New-Outputs $linked
    Assert-Refused "native directory is a junction" $linked { Test-Path -LiteralPath (Join-Path $outside "keep.dll") }
}
finally {
    Get-ChildItem -LiteralPath $work -Recurse -Force -Attributes ReparsePoint -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Delete() }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures -ne 0) {
    Write-Error "$($script:failures) cleanup guard test(s) failed"
    exit 1
}
Write-Host "All cleanup guard tests passed"
