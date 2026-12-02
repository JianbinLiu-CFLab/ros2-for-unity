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
$env:APPDATA = if ($env:APPDATA) { $env:APPDATA } else { Join-Path $env:USERPROFILE "AppData\Roaming" }
$env:LOCALAPPDATA = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { Join-Path $env:USERPROFILE "AppData\Local" }
$env:USERPROFILE = if ($env:USERPROFILE) { $env:USERPROFILE } else { [Environment]::GetFolderPath("UserProfile") }
$env:HOMEDRIVE = if ($env:HOMEDRIVE) { $env:HOMEDRIVE } else { Split-Path $env:USERPROFILE -Qualifier }
$env:HOMEPATH = if ($env:HOMEPATH) { $env:HOMEPATH } else { $env:USERPROFILE.Substring($env:HOMEDRIVE.Length) }
$env:ProgramData = if ($env:ProgramData) { $env:ProgramData } else { "C:\ProgramData" }
$env:ALLUSERSPROFILE = if ($env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE } else { $env:ProgramData }
$process = Start-Process -FilePath $UnityPath -ArgumentList @(
    "-batchmode", "-nographics", "-projectPath", $hostRoot,
    "-runTests", "-testPlatform", $TestPlatform, "-testResults", $Results,
    "-logFile", "$Results.log"
) -Wait -PassThru
$exitCode = $process.ExitCode
if (-not (Test-Path -LiteralPath $Results)) { throw "Unity did not write test results: $Results" }
exit $exitCode
