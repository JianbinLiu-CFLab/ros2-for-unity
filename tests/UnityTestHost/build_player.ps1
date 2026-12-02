param(
    [ValidateSet("Mono", "IL2CPP")][string]$Backend = "Mono",
    [string]$UnityPath = "",
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$hostRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $UnityPath) { $UnityPath = "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" }
if (-not (Test-Path -LiteralPath $UnityPath)) { $UnityPath = (Get-Command unity.exe -ErrorAction Stop).Source }
if (-not $Output) { $Output = Join-Path $hostRoot ("Build\Windows-" + $Backend + "\R2FU-TestHost.exe") }
$backendFlag = if ($Backend -eq "IL2CPP") { "IL2CPP" } else { "Mono" }
$env:USERPROFILE = if ($env:USERPROFILE) { $env:USERPROFILE } else { [Environment]::GetFolderPath("UserProfile") }
$env:HOMEDRIVE = if ($env:HOMEDRIVE) { $env:HOMEDRIVE } else { Split-Path $env:USERPROFILE -Qualifier }
$env:HOMEPATH = if ($env:HOMEPATH) { $env:HOMEPATH } else { $env:USERPROFILE.Substring($env:HOMEDRIVE.Length) }
$env:APPDATA = if ($env:APPDATA) { $env:APPDATA } else { Join-Path $env:USERPROFILE "AppData\Roaming" }
$env:LOCALAPPDATA = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { Join-Path $env:USERPROFILE "AppData\Local" }
$env:ProgramData = if ($env:ProgramData) { $env:ProgramData } else { "C:\ProgramData" }
$env:ALLUSERSPROFILE = if ($env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE } else { $env:ProgramData }
& $UnityPath -batchmode -quit -projectPath $hostRoot -buildWindows64Player $Output -scriptingBackend $backendFlag -logFile -
exit $LASTEXITCODE
