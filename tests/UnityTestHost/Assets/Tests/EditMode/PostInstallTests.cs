using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using ROS2;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public class PostInstallTests
{
    // Builds StandaloneWindows64 and checks the Windows plugin layout, so it runs only in the Windows Editor.
    [Test]
    [UnityPlatform(RuntimePlatform.WindowsEditor)]
    public void ExistingPlayerOutputCanBeBuiltTwice()
    {
        string runId = Guid.NewGuid().ToString("N");
        var scenePath = "Assets/Tests/EditMode/B5PostInstallScene-" + runId + ".unity";
        var outputDirectory = Path.Combine(Path.GetTempPath(), "R2FU-B5-PostInstallPlayer-" + runId);
        var outputPath = Path.Combine(outputDirectory, "R2FU-B5.exe");
        Assert.That(Directory.Exists(outputDirectory), Is.False, "per-run output directory already exists");
        Directory.CreateDirectory(outputDirectory);

        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);

            var first = Build(outputPath, scenePath);
            Assert.That(first.summary.result, Is.EqualTo(BuildResult.Succeeded), first.summary.ToString());

            string r2fuOutput = Path.Combine(outputDirectory, "R2FU-B5_Data", "metadata_ros2_for_unity.xml");
            string r2csOutput = Path.Combine(outputDirectory, "R2FU-B5_Data", "Plugins", "x86_64", "metadata_ros2cs.xml");
            // Stale content shows whether the second build replaces the files or keeps the first build's copies.
            File.WriteAllText(r2fuOutput, "<stale_metadata />");
            File.WriteAllText(r2csOutput, "<stale_metadata />");

            // The second build writes into the same existing output; PostInstall must replace its files.
            var second = Build(outputPath, scenePath);
            Assert.That(second.summary.result, Is.EqualTo(BuildResult.Succeeded), second.summary.ToString());

            AssertSameBytes(Path.Combine(AssetPath("GetRos2ForUnityPath"), "metadata_ros2_for_unity.xml"), r2fuOutput);
            AssertSameBytes(Path.Combine(AssetPath("GetPluginPath"), "metadata_ros2cs.xml"), r2csOutput);
        }
        finally
        {
            AssetDatabase.DeleteAsset(scenePath);
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, true);
            }
        }
    }

    private static BuildReport Build(string outputPath, string scenePath)
    {
        return BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            locationPathName = outputPath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
    }

    // PostInstall copies from ROS2ForUnity.GetRos2ForUnityPath() and GetPluginPath(); ROS2ForUnity is internal.
    private static string AssetPath(string methodName)
    {
        Type type = typeof(ROS2UnityComponent).Assembly.GetType("ROS2.ROS2ForUnity");
        Assert.That(type, Is.Not.Null, "ROS2.ROS2ForUnity not found");
        MethodInfo method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.That(method, Is.Not.Null, "ROS2ForUnity." + methodName + " not found");
        return (string)method.Invoke(null, null);
    }

    private static void AssertSameBytes(string expectedPath, string actualPath)
    {
        Assert.That(File.Exists(expectedPath), Is.True, "missing source " + expectedPath);
        Assert.That(File.Exists(actualPath), Is.True, "missing output " + actualPath);
        Assert.That(File.ReadAllBytes(actualPath), Is.EqualTo(File.ReadAllBytes(expectedPath)),
            actualPath + " differs from " + expectedPath);
    }
}
