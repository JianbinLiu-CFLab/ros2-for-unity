$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $false

function Assert-Equal($Expected, $Actual, [string]$Label) {
    if ($Expected -ne $Actual) {
        throw "$Label expected '$Expected', got '$Actual'."
    }
}

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..\..")).Path
$git = (Get-Command git.exe -CommandType Application).Source | Select-Object -First 1
$pwsh = (Get-Command pwsh.exe -CommandType Application).Source | Select-Object -First 1
$commit = & $git -C $repoRoot rev-parse HEAD
Assert-Equal 0 $LASTEXITCODE "Read source revision"
$sourceDirty = [bool](& $git -C $repoRoot status --porcelain -- src/Ros2ForUnity/Scripts src/Ros2ForUnity/link.xml src/Ros2ForUnity/link.xml.meta)
Assert-Equal 0 $LASTEXITCODE "Read Unity source status"

$system32 = Join-Path $env:SystemRoot "System32"
$legacyHome = Join-Path $system32 "WindowsPowerShell\v1.0"
$systemPath = @($legacyHome, $system32, (Split-Path -Parent $git)) -join ";"
$cases = @(
    @{ Name = "PowerShell 7"; Major = 7; Path = "$systemPath;$(Split-Path -Parent $pwsh)"; KeepModulePath = $true },
    @{ Name = "Windows PowerShell 5.1"; Major = 5; Path = $systemPath; KeepModulePath = $false }
)
$originalPath = $env:Path
$originalModulePath = $env:PSModulePath
$tempParent = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd("\")
$sandbox = Join-Path $tempParent ("r2fu host " + [guid]::NewGuid().ToString("N"))

try {
    $zipRoot = Join-Path $sandbox "zip fixture"
    $pluginDir = Join-Path $zipRoot "Ros2ForUnity\Plugins"
    New-Item -Path $pluginDir -ItemType Directory -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $pluginDir "fixture.dll"), "fixture")
    $zip = Join-Path $sandbox "standalone asset.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($zipRoot, $zip)
    $zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()

    $foreignModules = Join-Path $sandbox "foreign modules"
    $foreignArchive = Join-Path $foreignModules "Microsoft.PowerShell.Archive"
    New-Item -Path $foreignArchive -ItemType Directory -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $foreignArchive "Microsoft.PowerShell.Archive.psm1") -Value 'throw "Foreign Archive module selected."'

    $probe = Join-Path $sandbox "probe engine.ps1"
    Set-Content -LiteralPath $probe -Value @'
param([string]$OutputPath)

@{
    major = $PSVersionTable.PSVersion.Major
    version = $PSVersionTable.PSVersion.ToString()
    psHome = $PSHOME
    modulePath = $env:PSModulePath
} | ConvertTo-Json | Set-Content -LiteralPath $OutputPath -Encoding UTF8
exit 37
'@

    foreach ($case in $cases) {
        $hostPath = Join-Path $sandbox $case.Name
        New-Item -Path $hostPath -ItemType Directory | Out-Null
        foreach ($file in @("run_host.cmd", "prepare_host.ps1")) {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $hostPath
        }

        $env:Path = $case.Path
        $env:PSModulePath = "$foreignModules;$originalModulePath"
        $launcher = Join-Path $hostPath "run_host.cmd"
        $probeResult = Join-Path $hostPath "engine result.json"
        & $launcher $probe -OutputPath $probeResult
        Assert-Equal 37 $LASTEXITCODE "$($case.Name) child exit code"
        $engine = Get-Content -Raw -LiteralPath $probeResult | ConvertFrom-Json
        Assert-Equal $case.Major $engine.major "$($case.Name) selected engine"
        Assert-Equal $case.KeepModulePath (($engine.modulePath -split ";") -contains $foreignModules) "$($case.Name) module search path"

        & $launcher (Join-Path $hostPath "prepare_host.ps1") -ReleaseZip $zip -SourceCheckout $repoRoot
        Assert-Equal 0 $LASTEXITCODE "$($case.Name) host preparation"
        $inputRecord = Get-Content -Raw -LiteralPath (Join-Path $hostPath "test-input.json") | ConvertFrom-Json
        Assert-Equal $zip $inputRecord.zip "$($case.Name) quoted ZIP path"
        Assert-Equal $zipHash $inputRecord.zipSha256 "$($case.Name) ZIP hash"
        Assert-Equal $commit $inputRecord.r2fuCommit "$($case.Name) source revision"
        Assert-Equal $sourceDirty $inputRecord.r2fuScriptsDirty "$($case.Name) source status"
        Assert-Equal $engine.version $inputRecord.powerShellVersion "$($case.Name) recorded engine version"
        $modulePath = Join-Path $engine.psHome "Modules\Microsoft.PowerShell.Archive\Microsoft.PowerShell.Archive.psd1"
        Assert-Equal $modulePath $inputRecord.expandArchiveModulePath "$($case.Name) Archive module path"
        $moduleVersion = (Import-PowerShellDataFile -LiteralPath $modulePath).ModuleVersion.ToString()
        Assert-Equal $moduleVersion $inputRecord.expandArchiveModuleVersion "$($case.Name) Archive module version"
        Assert-Equal "fixture" (Get-Content -Raw -LiteralPath (Join-Path $hostPath "Assets\Ros2ForUnity\Plugins\fixture.dll")) "$($case.Name) extracted plugin"
        Write-Host "PASS $($case.Name) $($engine.version) | Archive $moduleVersion | child exit 37 preserved"
    }
} finally {
    $env:Path = $originalPath
    $env:PSModulePath = $originalModulePath
    if (Test-Path -LiteralPath $sandbox) {
        $fixture = Get-Item -LiteralPath $sandbox -Force
        if ($fixture.Parent.FullName -eq $tempParent -and -not ($fixture.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $fixture.FullName -Recurse -Force
        }
    }
}

exit 0
