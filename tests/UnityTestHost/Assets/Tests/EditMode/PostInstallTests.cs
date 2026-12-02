using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

public class PostInstallTests
{
    [Test]
    public void ExistingPlayerOutputCanBeBuiltTwice()
    {
        var scenePath = "Assets/Tests/EditMode/B5PostInstallScene.unity";
        var outputDirectory = Path.Combine(Path.GetTempPath(), "R2FU-B5-PostInstallPlayer");
        var outputPath = Path.Combine(outputDirectory, "R2FU-B5.exe");
        Directory.CreateDirectory(outputDirectory);

        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);

            var first = Build(outputPath, scenePath);
            Assert.That(first.summary.result, Is.EqualTo(BuildResult.Succeeded), first.summary.ToString());

            var second = Build(outputPath, scenePath);
            Assert.That(second.summary.result, Is.EqualTo(BuildResult.Succeeded), second.summary.ToString());
            Assert.That(File.Exists(Path.Combine(outputDirectory, "R2FU-B5_Data", "metadata_ros2_for_unity.xml")), Is.True);
            Assert.That(File.Exists(Path.Combine(outputDirectory, "R2FU-B5_Data", "Plugins", "x86_64", "metadata_ros2cs.xml")), Is.True);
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
}
