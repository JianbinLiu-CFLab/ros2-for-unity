using System;
using System.IO;
using System.Linq;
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

    // A Linux Player built from the Windows Editor must use the Linux plugin folder, not the Editor's
    // host folder. With only the Windows asset installed, PostInstall must fail the build instead of
    // reporting success for a Player that cannot find metadata_ros2cs.xml at runtime.
    [Test]
    [UnityPlatform(RuntimePlatform.WindowsEditor)]
    public void LinuxBuildUsesLinuxPluginFolder()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64))
        {
            Assert.Ignore("Linux Build Support is not installed in this Editor.");
        }

        string runId = Guid.NewGuid().ToString("N");
        var scenePath = "Assets/Tests/EditMode/PostInstallLinuxScene-" + runId + ".unity";
        var outputDirectory = Path.Combine(Path.GetTempPath(), "R2FU-PostInstallLinux-" + runId);
        var outputPath = Path.Combine(outputDirectory, "R2FU-Linux.x86_64");
        string linuxPluginPath = Path.Combine(AssetPath("GetRos2ForUnityPath"), "Plugins", "Linux", "x86_64");
        string linuxMetadata = Path.Combine(linuxPluginPath, "metadata_ros2cs.xml");
        Directory.CreateDirectory(outputDirectory);
        LogAssert.ignoreFailingMessages = true;

        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);

            var report = Build(outputPath, scenePath, BuildTarget.StandaloneLinux64);
            if (File.Exists(linuxMetadata))
            {
                Assert.That(report.summary.result, Is.EqualTo(BuildResult.Succeeded), report.summary.ToString());
                AssertSameBytes(linuxMetadata,
                    Path.Combine(outputDirectory, "R2FU-Linux_Data", "Plugins", "metadata_ros2cs.xml"));
            }
            else
            {
                Assert.That(report.summary.result, Is.Not.EqualTo(BuildResult.Succeeded),
                    "Linux build succeeded without " + linuxMetadata);
                bool postInstallFailed = report.steps
                    .SelectMany(step => step.messages)
                    .Any(message => message.content.Contains("Cannot copy ROS2 metadata after build")
                        && message.content.Contains("Plugins/Linux/x86_64"));
                Assert.That(postInstallFailed, Is.True, "PostInstall did not report the missing Linux metadata.");
            }
        }
        finally
        {
            LogAssert.ignoreFailingMessages = false;
            AssetDatabase.DeleteAsset(scenePath);
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, true);
            }
        }
    }

    private static BuildReport Build(string outputPath, string scenePath,
        BuildTarget target = BuildTarget.StandaloneWindows64)
    {
        return BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            locationPathName = outputPath,
            target = target,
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
