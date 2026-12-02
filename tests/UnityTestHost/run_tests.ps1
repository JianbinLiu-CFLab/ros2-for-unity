param(
    [Parameter(Mandatory = $true)][ValidateSet("EditMode", "PlayMode")][string]$TestPlatform,
    [string]$UnityPath = "",
    [string]$Results = ""
)

$ErrorActionPreference = "Stop"
$hostRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $UnityPath) { $UnityPath = "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" }
if (-not (Test-Path -LiteralPath $UnityPath)) { $UnityPath = (Get-Command unity.exe -ErrorAction Stop).Source }
if (-not $Results) { $Results = Join-Path $hostRoot ("test-results-" + $TestPlatform + ".xml") }
$Results = [System.IO.Path]::GetFullPath($Results)
$env:APPDATA = if ($env:APPDATA) { $env:APPDATA } else { Join-Path $env:USERPROFILE "AppData\Roaming" }
$env:LOCALAPPDATA = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { Join-Path $env:USERPROFILE "AppData\Local" }
$env:USERPROFILE = if ($env:USERPROFILE) { $env:USERPROFILE } else { [Environment]::GetFolderPath("UserProfile") }
$env:HOMEDRIVE = if ($env:HOMEDRIVE) { $env:HOMEDRIVE } else { Split-Path $env:USERPROFILE -Qualifier }
$env:HOMEPATH = if ($env:HOMEPATH) { $env:HOMEPATH } else { $env:USERPROFILE.Substring($env:HOMEDRIVE.Length) }
$env:ProgramData = if ($env:ProgramData) { $env:ProgramData } else { "C:\ProgramData" }
$env:ALLUSERSPROFILE = if ($env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE } else { $env:ProgramData }

# Only a results file written by this run counts as evidence.
Remove-Item -LiteralPath $Results -Force -ErrorAction SilentlyContinue
# Start-Process joins arguments with spaces, so quote every path.
$process = Start-Process -FilePath $UnityPath -ArgumentList @(
    "-batchmode", "-nographics", "-projectPath", "`"$hostRoot`"",
    "-runTests", "-testPlatform", $TestPlatform, "-testResults", "`"$Results`"",
    "-logFile", "`"$Results.log`""
) -Wait -PassThru
$exitCode = $process.ExitCode

if (-not (Test-Path -LiteralPath $Results -PathType Leaf)) {
    Write-Error "Unity did not write test results: $Results (exit code $exitCode)" -ErrorAction Continue
    exit $(if ($exitCode -ne 0) { $exitCode } else { 1 })
}
try {
    $run = ([xml](Get-Content -LiteralPath $Results -Raw)).'test-run'
} catch {
    $run = $null
}
if ($null -eq $run) {
    Write-Error "Test results are not NUnit XML: $Results" -ErrorAction Continue
    exit $(if ($exitCode -ne 0) { $exitCode } else { 1 })
}
$total = [int]$run.total
Write-Host "$TestPlatform result=$($run.result) total=$total passed=$($run.passed) failed=$($run.failed) skipped=$($run.skipped)"
if ($exitCode -ne 0) { exit $exitCode }
if ($total -eq 0) {
    Write-Error "No tests ran: $Results" -ErrorAction Continue
    exit 1
}
if ($run.result -ne "Passed") { exit 1 }
exit 0
