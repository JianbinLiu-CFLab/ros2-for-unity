using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ROS2;
using UnityEditor;
using UnityEditor.Build;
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

    // Only StandaloneWindows64 and StandaloneLinux64 have a plugin folder; other targets must fail the build
    // instead of receiving the Windows files.
    [Test]
    public void TargetPluginFolderRejectsUnsupportedTargets()
    {
        Assert.That(TargetPluginFolder(BuildTarget.StandaloneWindows64), Is.EqualTo("Windows"));
        Assert.That(TargetPluginFolder(BuildTarget.StandaloneLinux64), Is.EqualTo("Linux"));
        foreach (var target in new[] { BuildTarget.Android, BuildTarget.StandaloneOSX, BuildTarget.WebGL,
                     BuildTarget.StandaloneWindows })
        {
            var error = Assert.Throws<TargetInvocationException>(() => TargetPluginFolder(target));
            Assert.That(error.InnerException, Is.TypeOf<BuildFailedException>(), target.ToString());
            StringAssert.Contains(target.ToString(), error.InnerException.Message);
        }
    }

    // Without Linux metadata, a Linux Player built from the Windows Editor must fail in PostInstall instead of
    // reporting success for a Player that cannot find metadata_ros2cs.xml at runtime. A Linux asset that is
    // installed has its metadata moved aside for the build.
    [Test]
    [UnityPlatform(RuntimePlatform.WindowsEditor)]
    public void LinuxBuildFailsWithoutTargetMetadata()
    {
        RequireLinuxBuildSupport();
        WithoutLinuxMetadata(() => BuildLinuxPlayer((report, dataDirectory) =>
        {
            Assert.That(report.summary.result, Is.Not.EqualTo(BuildResult.Succeeded),
                "Linux build succeeded without " + LinuxMetadataPath());
            bool postInstallFailed = report.steps
                .SelectMany(step => step.messages)
                .Any(message => message.content.Contains("Cannot copy ROS2 metadata after build")
                    && message.content.Contains("Plugins/Linux/x86_64"));
            Assert.That(postInstallFailed, Is.True, "PostInstall did not report the missing Linux metadata.");
        }));
    }

    // A Linux Player built from the Windows Editor must take metadata_ros2cs.xml from the Linux plugin
    // folder, not the Editor's host folder. Without a Linux asset, a fixture Linux folder stands in.
    [Test]
    [UnityPlatform(RuntimePlatform.WindowsEditor)]
    public void LinuxBuildCopiesTargetMetadata()
    {
        RequireLinuxBuildSupport();
        WithLinuxPluginFolder(() => BuildLinuxPlayer((report, dataDirectory) =>
        {
            Assert.That(report.summary.result, Is.EqualTo(BuildResult.Succeeded), report.summary.ToString());
            AssertSameBytes(LinuxMetadataPath(), Path.Combine(dataDirectory, "Plugins", "metadata_ros2cs.xml"));
        }));
    }

    // Unity's plugin importer skips versioned libraries such as libfastcdr.so.2; PostInstall copies them.
    [Test]
    [UnityPlatform(RuntimePlatform.WindowsEditor)]
    public void LinuxBuildCopiesVersionedNativeLibraries()
    {
        RequireLinuxBuildSupport();
        WithLinuxPluginFolder(() =>
        {
            var versionedLibraries = Directory.GetFiles(LinuxPluginPath())
                .Where(path => Regex.IsMatch(path, @"\.so(\.[0-9]+)+$"))
                .ToArray();
            Assert.That(versionedLibraries, Is.Not.Empty, "the Linux plugin folder has no versioned .so.N libraries");

            BuildLinuxPlayer((report, dataDirectory) =>
            {
                Assert.That(report.summary.result, Is.EqualTo(BuildResult.Succeeded), report.summary.ToString());
                foreach (var library in versionedLibraries)
                {
                    AssertSameBytes(library, Path.Combine(dataDirectory, "Plugins", Path.GetFileName(library)));
                }
            });
        });
    }

    private static void RequireLinuxBuildSupport()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64))
        {
            Assert.Ignore("Linux Build Support is not installed in this Editor.");
        }
    }

    private static string LinuxPluginPath()
    {
        return Path.Combine(AssetPath("GetRos2ForUnityPath"), "Plugins", "Linux", "x86_64");
    }

    private static string LinuxMetadataPath()
    {
        return Path.Combine(LinuxPluginPath(), "metadata_ros2cs.xml");
    }

    // Moves an installed Linux metadata file and its .meta aside, and restores both afterwards.
    private static void WithoutLinuxMetadata(Action action)
    {
        string metadata = LinuxMetadataPath();
        if (!File.Exists(metadata))
        {
            action();
            return;
        }

        string aside = Path.Combine(Path.GetTempPath(), "R2FU-LinuxMetadata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(aside);
        var moved = new[] { metadata, metadata + ".meta" }.Where(File.Exists).ToArray();
        try
        {
            foreach (var path in moved)
            {
                File.Move(path, Path.Combine(aside, Path.GetFileName(path)));
            }
            action();
        }
        finally
        {
            foreach (var path in moved)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(Path.Combine(aside, Path.GetFileName(path)), path);
            }
            Directory.Delete(aside, true);
            AssetDatabase.Refresh();
        }
    }

    // Uses the installed Linux asset, or a fixture Linux plugin folder with the Windows metadata and one
    // versioned library when only the Windows asset is installed. The fixture is removed afterwards.
    private static void WithLinuxPluginFolder(Action action)
    {
        if (File.Exists(LinuxMetadataPath()))
        {
            action();
            return;
        }

        string linuxRoot = Path.Combine(AssetPath("GetRos2ForUnityPath"), "Plugins", "Linux");
        Assert.That(Directory.Exists(linuxRoot), Is.False, "partial Linux plugin folder without metadata: " + linuxRoot);
        try
        {
            Directory.CreateDirectory(LinuxPluginPath());
            File.Copy(Path.Combine(AssetPath("GetPluginPath"), "metadata_ros2cs.xml"), LinuxMetadataPath());
            File.WriteAllText(Path.Combine(LinuxPluginPath(), "libr2fu_postinstall_fixture.so.1"), "fixture");
            action();
        }
        finally
        {
            if (Directory.Exists(linuxRoot))
            {
                Directory.Delete(linuxRoot, true);
            }
            if (File.Exists(linuxRoot + ".meta"))
            {
                File.Delete(linuxRoot + ".meta");
            }
            AssetDatabase.Refresh();
        }
    }

    private static void BuildLinuxPlayer(Action<BuildReport, string> check)
    {
        string runId = Guid.NewGuid().ToString("N");
        var scenePath = "Assets/Tests/EditMode/PostInstallLinuxScene-" + runId + ".unity";
        var outputDirectory = Path.Combine(Path.GetTempPath(), "R2FU-PostInstallLinux-" + runId);
        var outputPath = Path.Combine(outputDirectory, "R2FU-Linux.x86_64");
        Directory.CreateDirectory(outputDirectory);
        LogAssert.ignoreFailingMessages = true;

        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);
            check(Build(outputPath, scenePath, BuildTarget.StandaloneLinux64),
                Path.Combine(outputDirectory, "R2FU-Linux_Data"));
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

    // PostInstall is internal to the Ros2ForUnity assembly.
    private static string TargetPluginFolder(BuildTarget target)
    {
        Type type = typeof(ROS2UnityComponent).Assembly.GetType("ROS2.PostInstall");
        Assert.That(type, Is.Not.Null, "ROS2.PostInstall not found");
        MethodInfo method = type.GetMethod("TargetPluginFolder", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null, "PostInstall.TargetPluginFolder not found");
        return (string)method.Invoke(null, new object[] { target });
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
