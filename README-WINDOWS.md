<!--
Modifications Copyright (c) 2026 Jianbin Liu.
Modifications by Jianbin Liu:
- Updated Windows guidance for the JianbinLiu-CFLab Jazzy maintenance line, short-path build policy, artifact evidence, and forked ros2cs troubleshooting links.
- Documented the supported ROS 2 Lyrical Windows runtime and artifact line.
- Documented the ROS 2 Humble Windows standalone artifact line and its validation boundary.
- Documented the Unity test host, the Plan30 Windows evidence, and Linux Player builds from the Windows Editor.
- Documented native plugin directory registration, custom package rules and the measured path limits; moved the evidence to README.md and removed the local Unity Load smoke project.
-->

# ROS2 For Unity - Windows 10/11

This readme contains information specific to Windows. For general information, please see [README.md](README.md).

The Windows standalone packages cover ROS 2 Humble, Jazzy and Lyrical on Windows 10 LTSC. The current
validation evidence and its scope are listed under
[Current verification status](README.md#current-verification-status). Windows 11 should be verified
separately before making release claims. Latest packaged Windows release:
[`v1.1.0`](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.1.0).

## Current toolchain policy

- Use ROS 2 Humble, Jazzy, or Lyrical through the maintained environment wrappers when running ROS/colcon commands in this workspace.
- Release builds use Visual Studio 2022 (MSVC 19.44) and ship its VC++ runtime (14.44.35211). The release workspace pins the Visual Studio version and records it in each ZIP manifest; Visual Studio 2026 is not validated as a release toolchain.
- Use Ninja as the Windows generator for Jazzy builds. This is the preferred ROS 2 Windows build shape and avoids unsupported Visual Studio generator detection with newer Visual Studio shells.
- If Visual Studio 2026 / `VSCMD_VER=18.*` is present, do not rely on colcon auto-detecting a Visual Studio generator. Pass `-G Ninja` or set the generator through the wrapper/build orchestrator.
- If CMake finds the wrong Python, pass `"-DPython3_EXECUTABLE:FILEPATH=<jazzy-pixi-python>"` as one quoted `-D` argument.
- ROS 2 Jazzy + FastRTPS may print `ERRORFailed to load RTI Connext DDS Micro` while probing installed RMW plugins. Treat it as non-blocking only when `RMW_IMPLEMENTATION=rmw_fastrtps_cpp`, build/test exit codes are 0, and the message appears only in ROS interface package stderr.
- Lyrical standalone runtime uses the ros2cs direct spin fallback unless `ROS2CS_SPIN_FALLBACK` is overridden. Treat wait-set-specific claims separately from the supported artifact/runtime path.

## Building

The historical instructions below assume `C:\dev` and older ROS 2 layouts. For this fork's Jazzy maintenance line, prefer the repository-local scripts. The Windows build wrapper uses short build/log roots by default; override them with `R2FU_ROS2CS_BUILD_BASE` and `R2FU_ROS2CS_LOG_BASE` when you need explicit paths.

Do not run `colcon build` directly against this repository's `src` directory when `src\ros2cs` is a junction to a canonical ros2cs checkout. On Windows, Python packages such as `sensor_msgs_py` can compute junction-relative `egg_base` paths incorrectly and fail even though the canonical ros2cs workspace is buildable. Use `build.ps1`, which resolves the canonical ros2cs checkout and builds from that source path.

### Prerequisites

It is necessary to complete the `ros2cs` Windows prerequisites for the same branch/fork used by this repository. For this maintenance line, `ros2cs.repos` points to the maintained `JianbinLiu-CFLab/ros2cs` commit hash recorded in that file. The `main` branch remains the active integration line, but public builds should use pinned inputs.

### Steps

* Make sure [long paths on Windows are enabled](https://github.com/JianbinLiu-CFLab/ros2cs/blob/main/README-WINDOWS.md#important-notices)
* Make sure you open a Visual Studio Developer PowerShell compatible with the installed ROS 2 Jazzy toolchain.
* Prefer Ninja generator builds on Windows. Newer Visual Studio generator names may not be supported by the Jazzy-pinned CMake/colcon stack.
* Clone this project.
  ```powershell
  git clone git@github.com:JianbinLiu-CFLab/ros2-for-unity.git C:\dev\ros2-for-unity
  ```
* Source your ROS2 installation in the terminal before you proceed.
  ```
  C:\dev\ros2_jazzy\local_setup.ps1
  ```
* Enter `Ros2ForUnity` working directory.
    ```powershell
    cd C:\dev\ros2-for-unity
    ```
* Set up you custom messages in `ros2_for_unity_custom_messages.repos`
* Import necessary and custom messages repositories.
    ```powershell
    .\pull_repositories.ps1
    ```
    > *NOTE* `pull_repositories.ps1` script doesn't update already existing repositories, you have to remove `src\ros2cs` folder to re-import new versions.
* Build `Ros2ForUnty`. You can build it in standalone or overlay mode.
    ```powershell
    # standalone mode
    ./build.ps1 -standalone
    
    # overlay mode
    ./build.ps1
    ```
  * You can build with `-clean_install` to remove the R2FU install tree plus the configured ros2cs build, log, and install roots before deploying.
  * Build scripts print a phase timing summary covering metadata generation, ros2cs build, Unity asset staging, plugin deploy, and metadata copy.
  * Use `-quiet` to reduce live colcon terminal output while keeping logs under the configured colcon log base. Use `-console_direct` to preserve the chatty `console_direct+` output.
  * `build.ps1` warns when the local `src\ros2cs` checkout does not match `ros2cs.repos`; pass `-strict_pin` to make the mismatch fail the build.
  * Windows standalone deployment validates required managed and native closure files after copy, including `ros2cs_common.dll`, `ros2cs_core.dll`, `rcl.dll`, `class_loader.dll`, `fastdds*.dll`, `rmw_implementation.dll`, `rcl_logging_implementation.dll`, `rosidl_buffer_backend_registry.dll`, and the required ament index entries.
* Unity Asset is ready to import into your Unity project. You can find it in `install/asset/` directory.
* (optionally) To create `.unitypackage` in `install/unity_package`
  ```powershell
  .\create_unity_package.ps1 -unity_path <your-path-to-unity-editor-executable>
  ```
  > *NOTE* Unity license is required. The script removes stale package output before export, verifies that Unity produced a non-empty package, and writes a matching `.sha256.txt` next to the `.unitypackage`. By default the package filename includes the current ROS distro and `windows_x86_64`, for example `Ros2ForUnity_jazzy_windows_x86_64.unitypackage`.

## Unity test host

`tests/UnityTestHost` is a minimal Unity 6000.3.14f1 project with EditMode/PlayMode tests and a Player probe. It is never shipped in the asset or ZIP.

`run_host.cmd` starts `pwsh.exe` from `PATH` by default. When `pwsh.exe` is unavailable, it starts Windows PowerShell 5.1 with a fresh module search path. Run these commands from the test host folder.

```powershell
# -SourceCheckout replaces the extracted asset's Scripts with the checkout under test.
.\run_host.cmd .\prepare_host.ps1 -ReleaseZip "<path-to-zip>" -SourceCheckout "<r2fu-checkout>"
.\run_host.cmd .\run_tests.ps1 -TestPlatform EditMode -Results editmode.xml
.\run_host.cmd .\run_tests.ps1 -TestPlatform PlayMode -Results playmode.xml
.\run_host.cmd .\build_player.ps1 -Backend IL2CPP -Output "<dir>\R2FU-TestHost.exe" -Run -RunCount 10
```

Host preparation writes `test-input.json` with the ZIP SHA-256, R2FU checkout
revision, PowerShell engine version, and the loaded Archive module path and
version. Keep it with the test XML and process exit code. The tests need the
Unity Package Manager, so `-noUpm` is not used here.

The Windows plugin deployment CI job also exercises the launcher with a fixture
ZIP on PowerShell 7 and Windows PowerShell 5.1. From the repository root, run
`pwsh.exe -NoProfile -File .\tests\UnityTestHost\test_run_host.ps1` on Windows
with both engines installed to repeat that check.

## Native plugin directories and long paths

On Windows, ROS2 For Unity registers its runtime plugin directory (`Plugins/Windows/x86_64`) with
ros2cs before `Ros2cs.Init`, in the Editor and in Players. ros2cs then loads each native library from a
registered directory by its exact extended-length path, so the plugin directory may be longer than
`MAX_PATH`. See the ros2cs
[native library loading](https://github.com/JianbinLiu-CFLab/ros2cs/blob/main/README-WINDOWS.md#native-library-loading)
section for the lookup order and the `NativeLibraryLoadError` diagnostics.

A Unity Package Manager package that ships custom message typesupport registers its Windows plugin
directory in the Editor, before ROS 2 starts:

```csharp
// packageRoot contains Runtime/Ros2ForUnity/Plugins/Windows/x86_64
Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory(packageRoot);
```

- The runtime plugin directory is always registered first, then the package directory.
- Registration after ROS 2 native initialization has started throws `InvalidOperationException`.
- A package that ships a DLL whose name also exists in the runtime plugin directory (for example
  `rcl.dll` or `std_msgs__rosidl_typesupport_c.dll`, compared case-insensitively) is rejected with
  `ArgumentException` before anything is registered. A package must not carry its own copy of runtime
  libraries.
- Players do not inspect Package Manager packages; their plugin layout comes from the Player build.

Path limits measured on Windows 10 LTSC with `LongPathsEnabled=1`:

| Directory | Limit | What fails beyond it |
|---|---|---|
| Custom package plugin directory | 300 characters verified | Dependencies that sit in a second, separate long directory fail with Win32 206; keep interdependent packages in one directory |
| Runtime plugin directory (`Ros2ForUnity/Plugins/Windows/x86_64` in the project or Player) | 185 characters | At 190 Windows can no longer resolve imports from it (206), then rcutils and the RMW fail to load |

At startup ROS2 For Unity logs one warning when the longest runtime DLL path reaches 251 characters,
the length at which a bare-name load through `PATH` fails; with the current DLL names that happens from
a runtime directory of about 150 characters. Move the project or Player to a shorter path when you see
it.

In the Editor, Unity's Mono cannot open files through `FileStream` (`File.ReadAllText`,
`File.WriteAllBytes`, `XmlDocument.Load`) once the file path reaches 260 characters, even with
`LongPathsEnabled`; `File.Copy`, `File.Exists` and the `Directory` APIs work beyond it. ROS2 For Unity
reads its metadata files from the runtime plugin directory with `XmlDocument.Load`, which is one more
reason to keep that directory within the limit above.

## Linux Players from the Windows Editor

A Linux Player can be built from the Windows Editor with the Linux Build Support module and the **Linux** asset. IL2CPP also needs the Unity cross toolchain and Linux sysroot packages, and a headless Linux Player needs `SDL_VIDEODRIVER=dummy`. See [README-UBUNTU.md](README-UBUNTU.md#linux-players).

## Build troubleshooting

- If a standalone build is unexpectedly slow during native DLL copy or artifact staging, check antivirus/Defender real-time scanning first. This repository does not change Defender policy automatically; any exclusions should be a deliberate local or CI-machine decision.

- If `pull_repositories.ps1` exits non-zero, fix the reported network, authentication, or existing `src\ros2cs` checkout problem before building. The script does not update an existing checkout in place; remove or move `src\ros2cs` when you intentionally want to re-import the pinned repositories.

- If `build.ps1` exits non-zero, do not package the existing `install\asset` output as a fresh artifact. Re-run the failed command after fixing the reported error, or use `-clean_install` to remove stale staged asset files and ros2cs build/install outputs before rebuilding.

- If packaging creates no `.unitypackage` or zip artifact, treat the artifact as missing. Re-run package creation after confirming `install\asset\Ros2ForUnity` exists and came from a successful build.

- If you see one of the following errors:
><script_name> is not digitally signed

><script_name> cannot be loaded because running scripts is disabled on this system

Please execute `Set-ExecutionPolicy Bypass -Scope Process` in PS shell session to enable third party scripts execution only for this session. Otherwise please refer to official [Execution Policies](https://docs.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies?view=powershell-7.1).

- If you see the following error:
>     [4.437s] Traceback (most recent call last):
>     [4.437s]   File "<string>", line 1, in <module>
>     [4.437s]   File "C:\Python38\lib\site-packages\numpy\__init__.py", line 148, in <module>
>     [4.437s]     from . import _distributor_init
>     [4.437s]   File "C:\Python38\lib\site-packages\numpy\_distributor_init.py", line 26, in <module>
>     [4.437s]     WinDLL(os.path.abspath(filename))
>     [4.437s]   File "C:\Python38\lib\ctypes\__init__.py", line 373, in __init__
>     [4.453s]     self._handle = _dlopen(self._name, mode)
>     [4.453s] OSError: [WinError 193] %1 is not a valid Win32 application
>     [4.469s] CMake Error at C:/dev/ros2_foxy/share/rosidl_generator_py/cmake/rosidl_generator_py_generate_interfaces.cmake:213 (message)
>     [4.469s]   execute_process(C:/Python38/python.exe -c 'import
>     [4.469s]   numpy;print(numpy.get_include())') returned error code 1
>     [4.469s] Call Stack (most recent call first):
>     [4.469s]   C:/dev/ros2_foxy/share/ament_cmake_core/cmake/core/ament_execute_extensions.cmake:48 (include)
>     [4.469s]   C:/dev/ros2_foxy/share/rosidl_cmake/cmake/rosidl_generate_interfaces.cmake:286 (ament_execute_extensions)
>     [4.484s]   CMakeLists.txt:16 (rosidl_generate_interfaces)
Please reinstall `numpy` package from python by typing:
```powershell
pip uninstall numpy
pip install numpy
```

**If no solution of your problem is present in the section above, please make sure to check out this fork's `ros2cs` [Troubleshooting section](https://github.com/JianbinLiu-CFLab/ros2cs/blob/main/README-WINDOWS.md#troubleshooting). RobotecAI upstream documentation is useful historical reference, but this fork's Jazzy Windows toolchain may differ.**

## OS-Specific usage remarks

> If the Asset is built with `-standalone` flag (the default), then nothing extra needs to be done.
Otherwise, you have to source your ros distribution before launching either Unity3D Editor or Application.

> Note that after you build the Asset, you can use it on a machine that has no ros2 installation (if built with `-standalone`).

> You can simply copy over the `Ros2ForUnity` subdirectory to update your Asset.
