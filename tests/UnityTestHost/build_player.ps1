param(
    [ValidateSet("Mono", "IL2CPP")][string]$Backend = "Mono",
    [ValidateSet("Windows", "Linux")][string]$Target = "Windows",
    [string]$UnityPath = "",
    [string]$Output = "",
    [switch]$Run,
    [ValidateRange(1, 100)][int]$RunCount = 1,
    [int]$RunTimeoutSeconds = 120
)

$ErrorActionPreference = "Stop"
$hostRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $UnityPath) { $UnityPath = "C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe" }
if (-not (Test-Path -LiteralPath $UnityPath)) { $UnityPath = (Get-Command unity.exe -ErrorAction Stop).Source }
$extension = if ($Target -eq "Linux") { ".x86_64" } else { ".exe" }
if (-not $Output) { $Output = Join-Path $hostRoot ("Build\" + $Target + "-" + $Backend + "\R2FU-TestHost" + $extension) }
$Output = [System.IO.Path]::GetFullPath($Output)
$outputDir = Split-Path -Parent $Output
$env:USERPROFILE = if ($env:USERPROFILE) { $env:USERPROFILE } else { [Environment]::GetFolderPath("UserProfile") }
$env:HOMEDRIVE = if ($env:HOMEDRIVE) { $env:HOMEDRIVE } else { Split-Path $env:USERPROFILE -Qualifier }
$env:HOMEPATH = if ($env:HOMEPATH) { $env:HOMEPATH } else { $env:USERPROFILE.Substring($env:HOMEDRIVE.Length) }
$env:APPDATA = if ($env:APPDATA) { $env:APPDATA } else { Join-Path $env:USERPROFILE "AppData\Roaming" }
$env:LOCALAPPDATA = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { Join-Path $env:USERPROFILE "AppData\Local" }
$env:ProgramData = if ($env:ProgramData) { $env:ProgramData } else { "C:\ProgramData" }
$env:ALLUSERSPROFILE = if ($env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE } else { $env:ProgramData }

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
$buildLog = Join-Path $outputDir "build.log"
$summaryPath = Join-Path $outputDir "summary.json"
foreach ($stale in @($Output, $buildLog, $summaryPath)) {
    if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force -ErrorAction Stop }
}

# Start-Process joins arguments with spaces, so quote every path.
$build = Start-Process -FilePath $UnityPath -ArgumentList @(
    "-batchmode", "-nographics", "-quit", "-projectPath", "`"$hostRoot`"",
    "-executeMethod", "R2FUHostPlayerBuilder.Build",
    "-r2fuBuildPath", "`"$Output`"", "-r2fuScriptingBackend", $Backend.ToLowerInvariant(),
    "-r2fuTarget", $Target.ToLowerInvariant(), "-logFile", "`"$buildLog`""
) -Wait -PassThru
$buildText = if (Test-Path -LiteralPath $buildLog) { Get-Content -LiteralPath $buildLog -Raw } else { "" }
$testInput = Join-Path $hostRoot "test-input.json"
$summary = [ordered]@{
    unityPath = $UnityPath
    unityVersion = (Get-Item -LiteralPath $UnityPath).VersionInfo.ProductVersion
    scriptingBackend = $Backend
    target = $Target
    upmMode = "enabled"
    testInput = if (Test-Path -LiteralPath $testInput) { Get-Content -LiteralPath $testInput -Raw | ConvertFrom-Json } else { $null }
    player = $Output
    buildExitCode = $build.ExitCode
    buildLog = $buildLog
    markers = [ordered]@{ R2FU_UNITY_PLAYER_BUILD_PASS = $buildText.Contains("R2FU_UNITY_PLAYER_BUILD_PASS") }
}
$failed = $build.ExitCode -ne 0 -or -not $summary.markers.R2FU_UNITY_PLAYER_BUILD_PASS -or -not (Test-Path -LiteralPath $Output -PathType Leaf)

if ($Run -and -not $failed) {
    if ($Target -ne "Windows") { throw "-Run supports only the Windows target; run the Linux Player under WSL2." }
    # Some failures (for example stripped marshalling attributes) are intermittent, so run the Player repeatedly.
    $summary.runs = @()
    for ($i = 1; $i -le $RunCount; $i++) {
        $playerLog = Join-Path $outputDir ("player-" + $i + ".log")
        if (Test-Path -LiteralPath $playerLog) { Remove-Item -LiteralPath $playerLog -Force -ErrorAction Stop }
        $player = Start-Process -FilePath $Output -ArgumentList @("-batchmode", "-nographics", "-logFile", "`"$playerLog`"") -PassThru
        $null = $player.Handle # cache the handle so ExitCode is available after WaitForExit
        $timedOut = -not $player.WaitForExit($RunTimeoutSeconds * 1000)
        if ($timedOut) {
            $player.Kill()
            $player.WaitForExit()
        }
        $playerText = if (Test-Path -LiteralPath $playerLog) { Get-Content -LiteralPath $playerLog -Raw -Encoding UTF8 } else { "" }
        $runResult = [ordered]@{ log = $playerLog; exitCode = $player.ExitCode; timedOut = $timedOut; markers = [ordered]@{} }
        foreach ($marker in @("R2FU_UNITY_PLAYER_RUN_PASS", "R2FU_SAME_PROCESS_INIT_SHUTDOWN_INIT_PASS",
                              "R2FU_INTERNAL_PUBSUB_PASS", "R2FU_UTF8_ROUNDTRIP_PASS")) {
            $runResult.markers[$marker] = $playerText.Contains($marker)
            if (-not $runResult.markers[$marker]) { $failed = $true }
        }
        if ($timedOut -or $player.ExitCode -ne 0) { $failed = $true }
        $summary.runs += $runResult
        Write-Host "Player run $i/$RunCount exit=$($player.ExitCode) timedOut=$timedOut"
    }
}

$summary.result = if ($failed) { "Failed" } else { "Passed" }
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $summaryPath -Encoding UTF8
Write-Host "Player $Target $Backend result=$($summary.result) build=$($build.ExitCode) summary=$summaryPath"
if ($failed) { exit $(if ($build.ExitCode -ne 0) { $build.ExitCode } else { 1 }) }
exit 0
