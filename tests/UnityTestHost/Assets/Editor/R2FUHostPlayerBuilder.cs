using System;
using System.IO;
using ROS2;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

// Entry point for build_player.ps1: Unity -batchmode -executeMethod R2FUHostPlayerBuilder.Build
//   -r2fuBuildPath <player path> -r2fuScriptingBackend mono|il2cpp -r2fuTarget windows|linux
public static class R2FUHostPlayerBuilder
{
    public static void Build()
    {
        int exitCode;
        try
        {
            exitCode = BuildProbePlayer();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            exitCode = 12;
        }
        EditorApplication.Exit(exitCode);
    }

    private static int BuildProbePlayer()
    {
        string buildPath = GetArg("-r2fuBuildPath");
        string backendName = GetArg("-r2fuScriptingBackend") ?? "mono";
        string targetName = GetArg("-r2fuTarget") ?? "windows";
        if (string.IsNullOrEmpty(buildPath))
        {
            Debug.LogError("Missing -r2fuBuildPath");
            return 10;
        }
        if (backendName != "mono" && backendName != "il2cpp")
        {
            Debug.LogError("-r2fuScriptingBackend must be mono or il2cpp: " + backendName);
            return 10;
        }
        if (targetName != "windows" && targetName != "linux")
        {
            Debug.LogError("-r2fuTarget must be windows or linux: " + targetName);
            return 10;
        }

        var backend = backendName == "il2cpp" ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x;
        var target = targetName == "linux" ? BuildTarget.StandaloneLinux64 : BuildTarget.StandaloneWindows64;
        string scenePath = "Assets/R2FUHostPlayerProbe-" + Guid.NewGuid().ToString("N") + ".unity";
        // Restore the backend afterwards so the tracked ProjectSettings stay unchanged.
        ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
        try
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, backend);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // No ROS2UnityComponent in the scene: it would hold the context and hide the probe's shutdown.
            var probe = new GameObject("R2FU Host Player Probe");
            probe.AddComponent<R2FUHostPlayerProbe>();
            if (!EditorSceneManager.SaveScene(scene, scenePath))
            {
                Debug.LogError("Cannot save probe scene " + scenePath);
                return 11;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(buildPath)));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = buildPath,
                target = target,
                options = BuildOptions.None
            });
            Debug.Log("R2FU_HOST_PLAYER_BUILD_RESULT " + report.summary.result + " backend=" + backendName
                      + " target=" + targetName + " errors=" + report.summary.totalErrors);
            if (report.summary.result != BuildResult.Succeeded)
            {
                return 11;
            }
            Debug.Log("R2FU_UNITY_PLAYER_BUILD_PASS");
            return 0;
        }
        finally
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, previousBackend);
            AssetDatabase.DeleteAsset(scenePath);
            AssetDatabase.SaveAssets();
        }
    }

    private static string GetArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }
        return null;
    }
}
