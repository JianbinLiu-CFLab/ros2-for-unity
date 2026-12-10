<!--
Modifications Copyright (c) 2026 Jianbin Liu.
Modifications by Jianbin Liu:
- Reframed Ubuntu instructions as legacy guidance for the current Jazzy maintenance line and pointed ros2cs prerequisites to the maintained fork.
- Replaced the legacy status with the Humble/Jazzy/Lyrical Docker CI and WSL2 evidence, and documented
  Linux Player builds from the Windows Editor, headless Players, and the native closure check.
-->

# ROS2 For Unity - Ubuntu (Humble 22.04, Jazzy 24.04, Lyrical 26.04)

This readme contains information specific to Ubuntu. For general information, please see [README.md](README.md)

## Current verification status

| Evidence | Humble | Jazzy | Lyrical |
|---|---|---|---|
| Docker CI (`ros:<distro>-ros-base`): standalone build, `ros2cs` tests, managed DLL loadability, ROS-independent native closure | verified | verified | verified |
| Local WSL2 (Ubuntu 24.04) standalone ZIP build, `ros2cs` tests, native closure without ROS sourced | no local base | verified | no local base |
| Linux Unity Player (built from the Windows Editor, run in WSL2 without ROS sourced) | not run | verified (Mono and IL2CPP, Unity 6000.3.14f1)¹ | not run |

¹ Jazzy Linux ZIP from Plan30 B6 (R2FU `ae3026d`) with the `PostInstall.cs` fix from [#45](https://github.com/JianbinLiu-CFLab/ros2-for-unity/pull/45), which copies the
Linux metadata into Linux Players built from a Windows Editor. Without that fix the Player starts without
`metadata_ros2cs.xml`.

The Docker CI jobs and their pass tokens are described in [docker/README.md](docker/README.md). Native
Ubuntu installs outside those containers are not verified.

## Building

We assume that the working directory is `~/ros2-for-unity` and that a ROS 2 installation is sourced.

### Prerequisites

Complete the prerequisites of this fork's `ros2cs`
([README-UBUNTU.md](https://github.com/JianbinLiu-CFLab/ros2cs/blob/main/README-UBUNTU.md#prerequisites)):
.NET 10 SDK, `vcstool`, `patchelf`, and the RMW packages to ship (`rmw_fastrtps_cpp`,
`rmw_cyclonedds_cpp`, and on Lyrical `rmw_zenoh_cpp`).

### Steps

* Clone this project.
    ```bash
    git clone https://github.com/JianbinLiu-CFLab/ros2-for-unity.git ~/ros2-for-unity
    ```
* Source your ROS 2 installation in each new terminal. `setup.bash` sets `ROS_DISTRO`.
    ```bash
    source /opt/ros/jazzy/setup.bash   # or /opt/ros/humble, /opt/ros/lyrical
    ```
* Set up your custom messages in `ros2_for_unity_custom_messages.repos`.
* Import the pinned `ros2cs` and the message repositories.
    ```bash
    cd ~/ros2-for-unity
    ./pull_repositories.sh
    ```
    > *NOTE* `pull_repositories.sh` doesn't update existing repositories; remove `src/ros2cs` to re-import a new pin.
* Build the asset in standalone or overlay mode. `--with-tests` builds `ros2cs_tests` for the next step.
    ```bash
    ./build.sh --standalone --with-tests --strict-pin   # standalone mode
    ./build.sh --with-tests --strict-pin                # overlay mode
    ```
    * `--clean-install` removes the R2FU install tree plus the ros2cs build, log and install roots first.
    * `build.sh` warns when `src/ros2cs` does not match `ros2cs.repos`; `--strict-pin` makes it fail.
    * The standalone deployment validates required managed and native files after copy, including
      `ros2cs_common.dll`, `ros2cs_core.dll`, `librcl.so*`, `libclass_loader.so*`,
      `librmw_implementation.so*`, the Fast DDS libraries and the required ament index entries.
* Run the `ros2cs` tests against the tree `build.sh` produced (`src/ros2cs/build` and `src/ros2cs/install`).
  The subshell keeps the working directory at the R2FU root for the next steps.
    ```bash
    (cd src/ros2cs && ./test.sh --build-base build --install-base install)
    ```
    `test.sh` checks that the tree was built for the current `ROS_DISTRO`, clears old results and fails
    when no test ran.
* The Unity asset is in `install/asset/Ros2ForUnity`.
* (optional) Create a `.unitypackage` in `install/unity_package`:
    ```bash
    ./create_unity_package.sh -u <your-path-to-unity-editor-executable>
    ```
    > *NOTE* A Unity license is required. The script writes a matching `.sha256.txt` next to the package.
    > Every run creates a new Unity project in a private `mktemp -d` directory under `TMPDIR` (default `/tmp`)
    > and removes it after a successful export; a failed run keeps it for diagnosis. Projects are not reused.

### Checking the native closure

`ldd` in a ROS-sourced shell resolves anything the asset lacks from `/opt/ros`, so it cannot prove
the standalone asset is complete. Check it with only the plugin directory on the library path:

```bash
docker/check_native_closure.sh install/asset/Ros2ForUnity/Plugins/Linux/x86_64 "$PWD" /tmp/closure.log
```

The script exits `1` if a dependency is unresolved or resolves into `/opt` or the workspace, and `2`
if nothing could be inspected. It prints the base-system libraries the asset still needs from the
target machine. On Jazzy these include `libssl`, `libcrypto`, `liborocos-kdl`, `libtinyxml2`,
`libfmt`, `liblttng-ust`, `libnuma` and `libpython3.12`; a machine without ROS 2 needs the matching
Ubuntu packages.

## Linux Players

### Building a Linux Player from the Windows Editor

* Install the Linux Build Support module for the Editor (Unity Hub > Installs > Add modules).
* Import the **Linux** asset (`Plugins/Linux/x86_64`). The Windows asset has no Linux plugins, and the
  build fails in `PostInstall` with "Missing source: .../Plugins/Linux/x86_64/metadata_ros2cs.xml".
* Mono needs nothing else. IL2CPP also needs a cross toolchain and a Linux sysroot from the Unity
  registry. For Unity 6000.3 add to `Packages/manifest.json`:
    ```json
    "com.unity.toolchain.win-x86_64-linux": "1.1.1",
    "com.unity.sdk.linux-x86_64": "1.1.1"
    ```
  Without them the build fails with "Unable to find an Linux Sysroot". The Editor registers the
  toolchain only at startup: let it import the packages once, then start the build with
  `-buildTarget Linux64` (or switch the platform to Linux and restart the Editor). Other Editor
  versions need their matching package versions.

`PostInstall` copies `metadata_ros2cs.xml` and the versioned `*.so.N` libraries into
`<Player>_Data/Plugins`, and `metadata_ros2_for_unity.xml` into `<Player>_Data`. A Player without
them fails at startup with `FileNotFoundException: .../Plugins/metadata_ros2cs.xml`.

### Running a Player headless

Unity 6 Linux Players crash at startup (`SIGSEGV`, "Selected window backend: (null)") when there is
no display, even with `-batchmode -nographics`. On a server, in a container, or under `env -i`, set
an SDL video driver:

```bash
SDL_VIDEODRIVER=dummy ./MyPlayer.x86_64 -batchmode -nographics -logFile player.log
```

A standalone Player does not need ROS 2 sourced. To prove that, run it under `env -i` with only
`HOME`, `PATH`, `ROS_DOMAIN_ID` and `SDL_VIDEODRIVER`.

## Usage troubleshooting

**No ROS environment sourced. You need to source your ROS2 (..)**

* This message comes from an overlay-mode asset. The Editor was started without the ROS 2
  environment, for example through Unity Hub, which keeps running in the background and ignores the
  environment of the terminal that launched the Editor. Run the Editor directly with `-projectPath`
  from a sourced terminal, or source ROS 2 in `~/.profile` and log in again. To switch ROS 2
  distributions, stop the running Unity Hub process first.

**There are no errors but I can't see topics published by Ros2ForUnity**

* Make sure `ROS_DOMAIN_ID` and the RMW implementation match on both sides, and that your DDS
  configuration is correct.
* The ROS 2 daemon can break after network or distribution changes. Stop it (`pkill -9 _ros2_daemon`)
  and start it again (`ros2 daemon start`).
