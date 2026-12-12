
<!--
Modifications Copyright (c) 2026 Jianbin Liu.
Modifications by Jianbin Liu:
- Documented the JianbinLiu-CFLab Jazzy maintenance line, validation evidence, release artifacts, and ros2cs fork pin boundary.
- Documented the supported ROS 2 Lyrical Windows runtime and artifact line.
- Documented the ROS 2 Humble Windows standalone artifact line and its validation boundary.
- Replaced the verification status with the Plan30 Windows/Linux evidence and updated the ros2cs pin and platform matrix.
- Added the native library loading evidence and the custom package long-path pointer.
-->

Ros2 For Unity
===============

> [!NOTE]  
> **Upstream note (RobotecAI):**
> This project is officially supported for [AWSIM](https://github.com/tier4/AWSIM) users of Autoware. However, the Robotec team is unable to provide support and maintain the project for the general
> community. If you are looking for an alternative to Unity3D, [Open 3D Engine (O3DE)](https://o3de.org/) is a great, open-source and free simulation engine with excellent [ROS 2 integration](https://development--o3deorg.netlify.app/docs/user-guide/interactivity/), which Robotec is actively supporting and developing. 

ROS2 For Unity is a high-performance communication solution to connect Unity3D and ROS2 ecosystem in a ROS2 "native" way. Communication is not bridged as in several other solutions, but instead it uses ROS2 middleware stack (rcl layer and below), which means you can have ROS2 nodes in your simulation.
Advantages of this module include:
- High performance - higher throughput and considerably lower latencies comparing to bridging solutions.
- Your simulation entities are real ROS2 nodes / publishers / subscribers. They will behave correctly with e.g. command line tools such as `ros2 topic`. They will respect QoS settings and can use ROS2 native time.
- The module supplies abstractions and tools to use in your Unity project, including transformations, sensor interface, a clock, spinning loop wrapped in a MonoBehavior, handling initialization and shutdown.
- Supports all standard ROS2 messages.
- Custom messages are generated automatically with build, using standard ROS2 way. It is straightforward to generate and use them without having to define `.cs` equivalents by hand.
- The module is wrapped as a Unity asset.

`ROS2TimeSource` and `ROS2ScalableTimeSource` use ROS system time. ROS simulated time through `use_sim_time` is not supported.

## Maintained integration line

For the JianbinLiu-CFLab fork, `main` is the maintained integration line.

This fork consumes the maintained ros2cs fork through `ros2cs.repos`:

```text
https://github.com/JianbinLiu-CFLab/ros2cs.git
version: bd2df2067df79c259111040d599d5c84f19cb7e6
```

The `main` branch remains the active integration line, while public build inputs are pinned to verified commit hashes for reproducibility. Pin history and purpose are tracked in `ros2cs.repos`.

The upstream RobotecAI repositories remain the original source and licensing history, but they are not the active integration target for this Jazzy/R2FU maintenance line. Upstream changes should be reviewed and cherry-picked deliberately.

## Current verification status

The evidence below was recorded for R2FU `ae3026d` with ros2cs `d1cdc39` (Plan30 B6), unless a line says otherwise. It is a development baseline, separate from the published release artifacts: the `v0.9.0` release validation did not include Unity Editor or Player runs, and each release needs a fresh run of these checks on its tagged commits.

Windows 10 LTSC, `rmw_fastrtps_cpp`, Unity 6000.3.14f1:

| Check | Humble | Jazzy | Lyrical |
|---|---|---|---|
| Standalone build, validation ladder, asset sanity, native plugin inventory, `ros2cs_tests` (6 tests) | verified | verified | verified |
| Unity test host (`tests/UnityTestHost`): EditMode 5/5, PlayMode 10/10 | verified | verified | verified |
| Domain reload with a live context (F-12), checked by a cross-process graph observer | verified | verified | verified |
| Host Players: Mono 20 runs, IL2CPP 10 runs (same-process Init/Shutdown/Init, internal pub/sub, UTF-8 round-trip) | verified | verified | verified |
| Release Player smoke with external `ros2 topic echo`, Mono and IL2CPP (built with Unity 6000.0.74f1) | verified | verified | verified |

Native library loading (ros2cs [#48](https://github.com/JianbinLiu-CFLab/ros2cs/pull/48), R2FU [#48](https://github.com/JianbinLiu-CFLab/ros2-for-unity/pull/48)) was recorded in December 2026 on ZIPs built from R2FU `849dabb` with ros2cs `6dcfc1a`, Windows 10 LTSC, Unity 6000.3.14f1:

| Check | Humble | Jazzy | Lyrical |
|---|---|---|---|
| .NET process: custom message package in directories of 250, 251 and 300 characters (also non-ASCII with spaces), publishers, subscriptions and services against external `ros2` tools, two threads, Shutdown then Init, `NativeLibraryLoadError` stages for a missing dependency and a same-name DLL | verified | verified | verified, Fast DDS and Zenoh |
| Runtime directory depth: the package loads from runtime directories up to 185 characters; from 190 the Windows loader fails to resolve imports | not measured | measured, Fast DDS | measured, Zenoh |
| Unity test host (`tests/UnityTestHost`): EditMode 12/12, including a custom package in a long directory, and PlayMode 10/10 | verified | verified | verified |

The Players and the F-12 domain reload in the table above have not been rerun with the new loader yet.

Linux:

- Docker CI on Humble, Jazzy and Lyrical (`ros:<distro>-ros-base`): standalone build, `ros2cs` tests, managed DLL loadability, and a native closure check without the ROS underlay. See [docker/README.md](docker/README.md).
- Local WSL2 (Ubuntu 24.04) Jazzy standalone ZIP and Linux Player status: see [README-UBUNTU.md](README-UBUNTU.md#current-verification-status).

- Latest source release: [`v1.1.0`](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.1.0).
- Latest packaged Windows artifact: [`v1.1.0`](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.1.0).
- Current `v1.1.0` artifacts: `Ros2ForUnity_humble_standalone_windows_x86_64.zip`, `Ros2ForUnity_jazzy_standalone_windows_x86_64.zip`, `Ros2ForUnity_lyrical_standalone_windows_x86_64.zip`, and the Jazzy Ubuntu ZIP built in WSL2 (`Ros2ForUnity_jazzy_standalone_ubuntu_wsl2_x86_64.zip`). The release publishes matching `.sha256.txt` and `.manifest.json` files next to each zip. Optional `.unitypackage` outputs are created by `create_unity_package.*` and include their own adjacent `.sha256.txt`; they are not covered by the zip manifests.

Not yet claimed:

- Windows 11, and Unity versions other than 6000.3.14f1 for the host tests.
- Linux Players outside the recorded WSL2 run, and Linux release artifacts for Humble and Lyrical.
- RMW implementations other than `rmw_fastrtps_cpp` in Unity runtime checks (Lyrical Zenoh ships as an additive runtime).
- Release signing.

Test coverage note: current R2FU validation intentionally uses `ros2cs_tests` as the managed/native binding regression signal. Full upstream ROS interface package test sweeps are not claimed here.

Core `ros2cs` assemblies and generated message assemblies stay on `netstandard2.0`; `ros2cs` tests and examples use modern .NET where applicable. R2FU Unity scripts remain Unity/C# runtime scripts and are validated through Unity-side stages.

## Platforms

Maintained/validated OS status:
- Windows 10 LTSC + ROS 2 Humble, Jazzy, Lyrical: build, artifacts, Unity Editor tests and Players.
- Windows 11: expected to work through the same toolchain; not verified.
- Ubuntu 22.04 (Humble), 24.04 (Jazzy), 26.04 (Lyrical): Docker CI build, tests and native closure; see [README-UBUNTU.md](README-UBUNTU.md).

ROS 2 distribution status:
- Humble, Jazzy, Lyrical: maintained. Jazzy is the default.
- Lyrical uses the ros2cs direct spin fallback by default and ships Zenoh as an additive runtime; FastDDS stays the default RMW.
- Foxy/Galactic/Rolling: historical or experimental; do not treat as validated for this fork without a fresh build/test record.

Supported Unity3d:
- 6000.3.14f1: tested (test host, Mono and IL2CPP Players).
- 6000.0.74f1: release Player smoke, Mono and IL2CPP.
- 2020+ and other 6000.x versions: expected to work; not tested on this line.

Older versions of Unity3d may work, but the editor executable most probably won't be detected properly by deployment script. This would require user confirmation for using unsupported version.

This asset can be prepared in two flavours:

- standalone mode, where no ROS2 installation is required on target machine, e.g., your Unity3D simulation server. All required dependencies are installed and can be used e.g. as a complete set of Unity3D plugins.
- overlay mode, where the ROS2 installation is required on target machine. Only asset libraries and generated messages are installed therefore ROS2 instance must be sourced.

## Releases

RobotecAI pre-built [releases](https://github.com/RobotecAI/ros2-for-unity/releases) remain useful historical artifacts for their original supported ROS 2 and Unity versions.

For this fork's Humble/Jazzy/Lyrical Windows maintenance line, use the JianbinLiu-CFLab releases:

- latest source release: [`v1.1.0`](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.1.0)
- latest packaged Windows artifact: [`v1.1.0`](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.1.0)
- current Windows artifacts: `Ros2ForUnity_humble_standalone_windows_x86_64.zip`, `Ros2ForUnity_jazzy_standalone_windows_x86_64.zip`, and `Ros2ForUnity_lyrical_standalone_windows_x86_64.zip`
- previous: [`v1.0.0`](https://github.com/JianbinLiu-CFLab/ros2-for-unity/releases/tag/v1.0.0)

## Building

> **Note:** The project will pull `ros2cs` into the workspace, which also functions independently as it is a more general project aimed at any `C# / .Net` environment.
It has its own README and scripting, but for building the Unity Asset, please use instructions and scripting in this document instead, unless you also wish to run tests or examples for `ros2cs`.

Please see OS-specific instructions:
- [Instructions for Ubuntu](README-UBUNTU.md)
- [Instructions for Windows](README-WINDOWS.md)

## Custom messages

Custom messages can be included in the build by either:
* listing them in `ros2_for_unity_custom_messages.repos` file, or
* manually inserting them in `src/ros2cs` directory. If the folder doesn't exist, you must pull repositories first (see building steps for each OS).

Custom message packages can also ship outside the asset, in their own Unity package. On Windows such a package registers its plugin directory before ROS 2 starts; see [Native plugin directories and long paths](README-WINDOWS.md#native-plugin-directories-and-long-paths) for the API, the naming rules and the measured path limits.

## Installation

1. Perform building steps described in the OS-specific readme or download pre-built Unity package. Do not source `ros2-for-unity` nor `ros2cs` project into ROS2 workspace.
1. Open or create Unity project.
1. Import asset into project:
    1. copy `install/asset/Ros2ForUnity` into your project `Assets` folder, or
    1. if you have deployed an `.unitypackage` - import it in Unity Editor by selecting `Import Package` -> `Custom Package`

## Usage

**Prerequisites**

* If your build was prepared with `--standalone` flag then you are fine, and all you have to do is run the editor

otherwise

* source ROS2 which matches the `Ros2ForUnity` version, then run the editor from within the very same terminal/console.

**Initializing Ros2ForUnity**

1. Initialize `Ros2ForUnity` by creating a "hook" object which will be your wrapper around ROS2. You have two options:
    1. `ROS2UnityComponent` based on `MonoBehaviour` which must be attached to a `GameObject` somewhere in the scene, then:
        ```c#
        using ROS2;
        ...
        // Example method of getting component, if ROS2UnityComponent lives in different GameObject, just use different get component methods.
        ROS2UnityComponent ros2Unity = GetComponent<ROS2UnityComponent>();
        ```
    1. or `ROS2UnityCore` which is a standard class that can be created anywhere
        ```c#
        using ROS2;
        ...
        ROS2UnityCore ros2Unity = new ROS2UnityCore();
        ```
1. Create a node. You must first check if `Ros2ForUnity` is initialized correctly:
    ```c#
    private ROS2Node ros2Node;
    ...
    if (ros2Unity.Ok()) {
        ros2Node = ros2Unity.CreateNode("ROS2UnityListenerNode");
    }
    ```

**Publishing messages:**

1. Create publisher
    ```c#
    private IPublisher<std_msgs.msg.String> chatter_pub;
    ...
    if (ros2Unity.Ok()){
        chatter_pub = ros2Node.CreatePublisher<std_msgs.msg.String>("chatter"); 
    }
    ```
1. Send messages
    ```c#
    std_msgs.msg.String msg = new std_msgs.msg.String();
    msg.Data = "Hello Ros2ForUnity!";
    chatter_pub.Publish(msg);
    ```

**Subscribing to a topic**

1. Create subscriber:
    ```c#
    private ISubscription<std_msgs.msg.String> chatter_sub;
    ...
    if (ros2Unity.Ok()) {
        chatter_sub = ros2Node.CreateSubscription<std_msgs.msg.String>(
            "chatter", msg => Debug.Log("Unity listener heard: [" + msg.Data + "]"));
    }
    ```

**Creating a service**

1. Create service body:
    ```c#
    public example_interfaces.srv.AddTwoInts_Response addTwoInts( example_interfaces.srv.AddTwoInts_Request msg)
    {
        example_interfaces.srv.AddTwoInts_Response response = new example_interfaces.srv.AddTwoInts_Response();
        response.Sum = msg.A + msg.B;
        return response;
    }
    ```

1. Create a service with a service name and callback:
    ```c#
    IService<example_interfaces.srv.AddTwoInts_Request, example_interfaces.srv.AddTwoInts_Response> service = 
        ros2Node.CreateService<example_interfaces.srv.AddTwoInts_Request, example_interfaces.srv.AddTwoInts_Response>(
            "add_two_ints", addTwoInts);
    ```

**Calling a service**

1. Create a client:
    ```c#
    private IClient<example_interfaces.srv.AddTwoInts_Request, example_interfaces.srv.AddTwoInts_Response> addTwoIntsClient;
    ...
    addTwoIntsClient = ros2Node.CreateClient<example_interfaces.srv.AddTwoInts_Request, example_interfaces.srv.AddTwoInts_Response>(
        "add_two_ints");
    ```

1. Create a request and call a service:
    ```c#
    example_interfaces.srv.AddTwoInts_Request request = new example_interfaces.srv.AddTwoInts_Request();
    request.A = 1;
    request.B = 2;
    var response = addTwoIntsClient.Call(request);
    ```

1. You can also make an async call:
    ```c#
    Task<example_interfaces.srv.AddTwoInts_Response> asyncTask = addTwoIntsClient.CallAsync(request);
    yield return new WaitUntil(() => asyncTask.IsCompleted);
    if (asyncTask.IsFaulted) {
        Debug.LogException(asyncTask.Exception);
    } else if (!asyncTask.IsCanceled) {
        Debug.Log("Got answer " + asyncTask.Result.Sum);
    }
    ```
### Native shutdown

R2FU follows ros2cs in allowing initialization after a terminal Node release failure when the native Context shuts down successfully. The Node errors are available through ROS2UnityCore.LastContextShutdownResult and ROS2UnityCore.LastContextShutdownError until the next successful initialization. R2FU is stricter after a terminal native Context shutdown failure. It blocks initialization until the process restarts or the Unity Editor scripting domain reloads.

### Examples

1. Create a top-level object containing `ROS2UnityComponent.cs`. This is the central `Monobehavior` for `Ros2ForUnity` that manages all the nodes. Refer to class documentation for details.
    > **Note:** Each example script looks for `ROS2UnityComponent` in its own game object. However, this is not a requirement, just example implementation.

**Topics**
1. Add `ROS2TalkerExample.cs` script to the very same game object.
1. Add `ROS2ListenerExample.cs` script to the very same game object.

Once you start the project in Unity, you should be able to see two nodes talking with each other in  Unity Editor's console or use `ros2 node list` and `ros2 topic echo /chatter` to verify ros2 communication.

**Services**
1. Add `ROS2ServiceExample.cs` script to the very same game object.
1. Add `ROS2ClientExample.cs` script to the very same game object.

Once you start the project in Unity, you should be able to see client node calling an example service.

## Acknowledgements 

Open-source release of ROS2 For Unity was made possible through cooperation with [TIER IV](https://tier4.jp). Thanks to encouragement, support and requirements driven by TIER IV the project was significantly improved in terms of portability, stability, core structure and user-friendliness.
