$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
$work = Join-Path $tempRoot ("r2fu-test-interface-filter-" + [Guid]::NewGuid().ToString("N"))
$fakeRepo = Join-Path $work "repo"
$install = Join-Path $work "install"
$asset = Join-Path $fakeRepo "install\asset\Ros2ForUnity"
$plugins = Join-Path $asset "Plugins"
$native = Join-Path $plugins "Windows\x86_64"
$streamingShare = Join-Path $fakeRepo "install\asset\StreamingAssets\Ros2ForUnity\share"
$index = "ament_index\resource_index"
$package = "ros2cs_abi_test_interfaces"
$neighbor = "$($package)_extra"
$managedExcluded = @("$($package)_assembly.dll", "$($package)_assembly.deps.json", "$($package)_assembly.runtimeconfig.json")
$managedKept = @("ros2cs_common.dll", "ros2cs_core.dll", "test_msgs_assembly.dll", "test_msgs_assembly.deps.json", "$($neighbor)_assembly.dll")
$nativeExcluded = @(
    "$($package)__rosidl_generator_c.dll"
    "$($package)__rosidl_generator_c.lib"
    "$($package)__rosidl_generator_c.exp"
    "$($package)__rosidl_generator_c.pdb"
    "$($package)_width_probe__rosidl_typesupport_c_native.dll"
    "$($package)_ab2_d__rosidl_typesupport_c_native.dll"
    "$($package)_srv_width_service__rosidl_typesupport_introspection_c_native.dll"
)
$nativeKept = @(
    "test_msgs__rosidl_generator_c.dll"
    "test_msgs__rosidl_generator_c.lib"
    "test_msgs__rosidl_generator_c.exp"
    "test_msgs__rosidl_generator_c.pdb"
    "test_msgs_basic_types__rosidl_typesupport_c_native.dll"
    "$($neighbor)__rosidl_generator_c.dll"
    "$($package)_other_msg__rosidl_typesupport_c_native.dll"
)

function New-FixtureFile([string]$Path) {
    New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force | Out-Null
    New-Item -ItemType File -Path $Path -Force | Out-Null
}

function Invoke-Deploy([string]$InstallRoot) {
    $ErrorActionPreference = "Continue"
    $output = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$fakeRepo\deploy_unity_plugins.ps1" $plugins $InstallRoot 2>&1 | Out-String
    return @{ ExitCode = $LASTEXITCODE; Output = $output }
}

function Assert-File([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Expected file is missing at '$Path'."
    }
}

function Assert-Absent([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        throw "Test interface package artifact was deployed at '$Path'."
    }
}

New-Item -ItemType Directory -Path $work | Out-Null
$previousRosRoot = $env:ROS2_ROOT
$previousPath = $env:PATH
try {
    New-Item -ItemType Directory -Path $plugins -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot "deploy_unity_plugins.ps1") -Destination $fakeRepo
    New-FixtureFile "$fakeRepo\src\Ros2ForUnity\metadata_ros2cs.xml"
    foreach ($name in $managedExcluded + $managedKept) { New-FixtureFile "$install\lib\dotnet\$name" }
    foreach ($name in $nativeExcluded + $nativeKept) { New-FixtureFile "$install\bin\$name" }
    New-FixtureFile "$install\standalone\$($nativeExcluded[0])"
    New-FixtureFile "$install\resources\$($nativeExcluded[4])"
    foreach ($name in @("rcl.dll", "class_loader.dll", "fastrtps-2.14.dll", "rmw_implementation.dll",
                        "rcl_logging_interface.dll", "rcl_logging_noop.dll", "rcl_logging_spdlog.dll", "yaml.dll")) {
        New-FixtureFile "$install\standalone\$name"
    }
    New-FixtureFile "$install\share\$package\package.xml"
    New-FixtureFile "$install\share\$index\packages\$package"
    New-FixtureFile "$install\share\$index\packages\rmw_implementation"
    New-FixtureFile "$install\share\$index\rmw_typesupport\rmw_fastrtps_cpp"
    $interfaceIndex = "$install\share\$index\rosidl_interfaces\$package"
    New-FixtureFile $interfaceIndex
    [IO.File]::WriteAllLines($interfaceIndex, @("msg/WidthProbe.idl", "msg/AB2D.idl", "srv/WidthService.idl"))
    New-FixtureFile "$plugins\$($package)_assembly.deps.json"

    $env:ROS2_ROOT = ""
    $env:PATH = "bin;$install\bin;$previousPath"
    $result = Invoke-Deploy $install
    if ($result.ExitCode -ne 0) { throw $result.Output }
    foreach ($name in $managedExcluded) {
        Assert-Absent "$plugins\$name"
        Assert-File "$install\lib\dotnet\$name"
    }
    foreach ($name in $nativeExcluded) {
        Assert-Absent "$native\$name"
        Assert-File "$install\bin\$name"
    }
    foreach ($name in $managedKept) { Assert-File "$plugins\$name" }
    foreach ($name in $nativeKept) { Assert-File "$native\$name" }
    foreach ($share in @("$native\share", $streamingShare)) {
        Assert-Absent "$share\$package"
        Assert-Absent "$share\$index\packages\$package"
        Assert-Absent "$share\$index\rosidl_interfaces\$package"
        Assert-File "$share\$index\packages\rmw_implementation"
    }
    Assert-File "$install\share\$package\package.xml"
    Assert-File "$install\share\$index\packages\$package"
    Assert-File $interfaceIndex

    $orphan = Join-Path $work "orphan"
    foreach ($name in @("ros2cs_common.dll", "ros2cs_core.dll", "test_msgs_assembly.dll")) {
        New-FixtureFile "$orphan\lib\dotnet\$name"
    }
    $orphanShim = "$($package)_width_probe__rosidl_typesupport_c_native.dll"
    $neighborShim = "$($package)_other_msg__rosidl_typesupport_c_native.dll"
    New-FixtureFile "$orphan\bin\$orphanShim"
    New-FixtureFile "$orphan\bin\$neighborShim"
    $result = Invoke-Deploy $orphan
    if ($result.ExitCode -eq 0 -or $result.Output -notmatch "without a usable ROSIDL index") {
        throw "Deployment must reject an orphan ABI shim with an index diagnostic.$([Environment]::NewLine)$($result.Output)"
    }
    Assert-File "$orphan\bin\$orphanShim"
    Assert-File "$plugins\test_msgs_assembly.dll"
    Assert-File "$native\test_msgs__rosidl_generator_c.dll"

    Remove-Item -LiteralPath "$orphan\bin\$orphanShim"
    $result = Invoke-Deploy $orphan
    if ($result.ExitCode -ne 0) { throw $result.Output }
    Assert-File "$native\$neighborShim"
    Assert-File "$plugins\test_msgs_assembly.dll"
    Write-Host "PASS ABI fixture deployment exclusion and missing-index guard"
} finally {
    $env:ROS2_ROOT = $previousRosRoot
    $env:PATH = $previousPath
    $item = Get-Item -LiteralPath $work
    if ($item.Parent.FullName -eq $tempRoot -and -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $item.FullName -Recurse -Force
    }
}
