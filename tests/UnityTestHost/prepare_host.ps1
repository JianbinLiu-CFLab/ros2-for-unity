param(
    [Parameter(Mandatory = $true)][string]$ReleaseZip,
    [string]$SourceCheckout
)

$ErrorActionPreference = "Stop"
if ($PSVersionTable.PSEdition -eq "Desktop") {
    $pwsh = Get-Command pwsh.exe -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty Source
    if ($pwsh) {
        $arguments = @("-NoProfile", "-NonInteractive", "-File", $PSCommandPath, "-ReleaseZip", $ReleaseZip)
        if ($SourceCheckout) { $arguments += @("-SourceCheckout", $SourceCheckout) }
        & $pwsh @arguments
        exit $LASTEXITCODE
    }
} elseif ($PSVersionTable.PSVersion.Major -lt 7) {
    throw "Unity test host preparation requires PowerShell 7 or Windows PowerShell 5.1."
}
$archiveModule = Import-Module (Join-Path $PSHOME "Modules\Microsoft.PowerShell.Archive\Microsoft.PowerShell.Archive.psd1") -Force -PassThru
Write-Host "PowerShell $($PSVersionTable.PSVersion) | Expand-Archive module $($archiveModule.Path)"
$hostRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$assetRoot = Join-Path $hostRoot "Assets\Ros2ForUnity"
$tempRoot = Join-Path $hostRoot ".asset-extract"
if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force }
New-Item -ItemType Directory -Path $tempRoot | Out-Null
Microsoft.PowerShell.Archive\Expand-Archive -LiteralPath (Resolve-Path $ReleaseZip) -DestinationPath $tempRoot -Force
$assetSource = Get-ChildItem -LiteralPath $tempRoot -Directory -Recurse | Where-Object { $_.Name -eq "Ros2ForUnity" } | Select-Object -First 1
if ($null -eq $assetSource) { throw "Ros2ForUnity asset was not found in $ReleaseZip" }
if (Test-Path -LiteralPath $assetRoot) { Remove-Item -LiteralPath $assetRoot -Recurse -Force }
New-Item -ItemType Directory -Path (Split-Path $assetRoot) -Force | Out-Null
Copy-Item -LiteralPath $assetSource.FullName -Destination $assetRoot -Recurse -Force
if ($SourceCheckout) {
    $scriptsSource = Join-Path (Resolve-Path $SourceCheckout) "src\Ros2ForUnity\Scripts"
    if (-not (Test-Path -LiteralPath $scriptsSource)) { throw "Scripts folder was not found in $SourceCheckout" }
    $scriptsTarget = Join-Path $assetRoot "Scripts"
    if (Test-Path -LiteralPath $scriptsTarget) { Remove-Item -LiteralPath $scriptsTarget -Recurse -Force }
    Copy-Item -LiteralPath $scriptsSource -Destination $scriptsTarget -Recurse -Force
    # link.xml controls managed code stripping in Player builds, so it comes from the checkout too.
    foreach ($name in @("link.xml", "link.xml.meta")) {
        $linkTarget = Join-Path $assetRoot $name
        if (Test-Path -LiteralPath $linkTarget) { Remove-Item -LiteralPath $linkTarget -Force }
        $linkSource = Join-Path (Resolve-Path $SourceCheckout) ("src\Ros2ForUnity\" + $name)
        if (Test-Path -LiteralPath $linkSource) { Copy-Item -LiteralPath $linkSource -Destination $linkTarget }
    }
}
# Test assemblies cannot reference Assembly-CSharp, so the host compiles the asset into its own assembly.
Set-Content -LiteralPath (Join-Path $assetRoot "Ros2ForUnity.asmdef") -Encoding UTF8 -Value '{ "name": "Ros2ForUnity", "autoReferenced": true }'
$sha = (Get-FileHash -Algorithm SHA256 -LiteralPath (Resolve-Path $ReleaseZip)).Hash.ToLowerInvariant()
$commit = "unknown"
$scriptsDirty = $null
if ($SourceCheckout) {
    $checkout = Resolve-Path $SourceCheckout
    $commit = (git -C $checkout rev-parse HEAD).Trim()
    $scriptsDirty = [bool](git -C $checkout status --porcelain -- src/Ros2ForUnity/Scripts src/Ros2ForUnity/link.xml src/Ros2ForUnity/link.xml.meta)
}
@{
    zip = (Resolve-Path $ReleaseZip).Path
    zipSha256 = $sha
    r2fuCommit = $commit
    r2fuScriptsDirty = $scriptsDirty
    powerShellVersion = $PSVersionTable.PSVersion.ToString()
    expandArchiveModulePath = $archiveModule.Path
    expandArchiveModuleVersion = $archiveModule.Version.ToString()
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $hostRoot "test-input.json") -Encoding UTF8
Remove-Item -LiteralPath $tempRoot -Recurse -Force
