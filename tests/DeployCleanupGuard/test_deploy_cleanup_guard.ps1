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
    New-Item -ItemType Directory -Path $l.Native, $l.Share, $l.Legacy -Force | Out-Null
    foreach ($f in @((Join-Path $l.Native "native.dll"), (Join-Path $l.Plugins "managed.dll"), (Join-Path $l.Plugins "metadata_ros2cs.xml"),
                     (Join-Path $l.Plugins "user.txt"), (Join-Path $l.Share "index"), (Join-Path $l.Legacy "legacy"))) {
        New-Item -ItemType File -Path $f -Force | Out-Null
    }
}

function Test-OutputsPresent([string]$Plugins) {
    $l = Get-Layout $Plugins
    return (Test-Path -LiteralPath (Join-Path $l.Plugins "managed.dll")) -and
           (Test-Path -LiteralPath (Join-Path $l.Plugins "metadata_ros2cs.xml")) -and
           (Test-Path -LiteralPath (Join-Path $l.Plugins "user.txt")) -and
           (Test-Path -LiteralPath (Join-Path $l.Native "native.dll")) -and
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

function Invoke-Deploy([string]$Plugins, [string]$Script = $deploy) {
    # Windows PowerShell turns child stderr into terminating errors under Stop.
    $ErrorActionPreference = "Continue"
    return (& $shell -NoProfile -ExecutionPolicy Bypass -File $Script $Plugins (Join-Path $work "missing-install") 2>&1 | Out-String)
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

function Assert-Refused([string]$Name, [string]$Plugins, [string]$Script = $deploy) {
    $output = Invoke-Deploy $Plugins $Script
    Write-Result $Name (($output -match "Refusing") -and (Test-OutputsPresent $Plugins)) $output
}

# Seeds through the junction, so the files reached through it must survive a refused cleanup.
function Assert-RefusedThroughJunction([string]$Name, [string]$Link, [string]$Target, [string]$Plugins, [string]$Script = $deploy) {
    New-Item -ItemType Directory -Path $Target, (Split-Path -Parent $Link) -Force | Out-Null
    New-Item -ItemType Junction -Path $Link -Target $Target | Out-Null
    New-Outputs $Plugins
    Assert-Refused $Name $Plugins $Script
}

function New-Metadata([string]$Asset) {
    New-Item -ItemType File -Path (Join-Path $Asset "metadata_ros2_for_unity.xml") -Force | Out-Null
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

    New-Metadata (Join-Path $work "f\Assets\Ros2ForUnity")
    Assert-RefusedThroughJunction "native directory is a junction" `
        (Join-Path $work "f\Assets\Ros2ForUnity\Plugins\Windows\x86_64") (Join-Path $work "outside-f") `
        (Join-Path $work "f\Assets\Ros2ForUnity\Plugins")

    New-Metadata (Join-Path $work "g\Assets\Ros2ForUnity")
    Assert-RefusedThroughJunction "native platform parent is a junction" `
        (Join-Path $work "g\Assets\Ros2ForUnity\Plugins\Windows") (Join-Path $work "outside-g") `
        (Join-Path $work "g\Assets\Ros2ForUnity\Plugins")

    New-Metadata (Join-Path $work "h\Assets\Ros2ForUnity")
    Assert-RefusedThroughJunction "shared StreamingAssets parent is a junction" `
        (Join-Path $work "h\Assets\StreamingAssets") (Join-Path $work "outside-h") `
        (Join-Path $work "h\Assets\Ros2ForUnity\Plugins")

    $redirectedRepo = Join-Path $work "redirected-repo"
    New-Item -ItemType Directory -Path $redirectedRepo | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot "deploy_unity_plugins.ps1") -Destination $redirectedRepo
    Assert-RefusedThroughJunction "first build staging asset is a junction" `
        (Join-Path $redirectedRepo "install\asset\Ros2ForUnity") (Join-Path $work "outside-i\Ros2ForUnity") `
        (Join-Path $redirectedRepo "install\asset\Ros2ForUnity\Plugins") (Join-Path $redirectedRepo "deploy_unity_plugins.ps1")

    # An alias of the asset root would put the shared StreamingAssets target next to the alias, not the real asset.
    $aliasRepo = Join-Path $work "alias-repo"
    New-Item -ItemType Directory -Path $aliasRepo | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot "deploy_unity_plugins.ps1") -Destination $aliasRepo
    Assert-RefusedThroughJunction "asset root is an alias of the staging asset" `
        (Join-Path $work "j\Ros2ForUnity") (Join-Path $aliasRepo "install\asset\Ros2ForUnity") `
        (Join-Path $work "j\Ros2ForUnity\Plugins") (Join-Path $aliasRepo "deploy_unity_plugins.ps1")

    New-Metadata (Join-Path $work "k-real\Assets\Ros2ForUnity")
    Assert-RefusedThroughJunction "asset root is an alias of an asset with metadata" `
        (Join-Path $work "k\Ros2ForUnity") (Join-Path $work "k-real\Assets\Ros2ForUnity") `
        (Join-Path $work "k\Ros2ForUnity\Plugins")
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
