using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using ROS2;
using UnityEditor;
using UnityEngine.TestTools;

public class LifecycleTests
{
    [Test]
    public void DotnetTimeSourceDoesNotReturnEarlierTime()
    {
        var source = new DotnetTimeSource();
        source.GetTime(out int previousSeconds, out uint previousNanoseconds);
        for (int i = 0; i < 10000; i++)
        {
            source.GetTime(out int seconds, out uint nanoseconds);
            long previous = previousSeconds * 1000000000L + previousNanoseconds;
            long current = seconds * 1000000000L + nanoseconds;
            Assert.That(current, Is.GreaterThanOrEqualTo(previous), "iteration " + i);
            previousSeconds = seconds;
            previousNanoseconds = nanoseconds;
        }
    }

    [Test]
    public void DotnetTimeSourceClampsBackwardResynchronization()
    {
        var source = new DotnetTimeSource();
        source.GetTime(out int previousSeconds, out uint previousNanoseconds);
        long previous = previousSeconds * 1000000000L + previousNanoseconds;

        FieldInfo startField = typeof(DotnetTimeSource).GetField(
            "systemTimeIntervalStart", BindingFlags.Instance | BindingFlags.NonPublic);
        startField.SetValue(source, 0.0);

        source.GetTime(out int seconds, out uint nanoseconds);
        long current = seconds * 1000000000L + nanoseconds;
        Assert.That(current, Is.GreaterThanOrEqualTo(previous));
    }

    [Test]
    public void CoreInitShutdownInit()
    {
        var first = new ROS2UnityCore();
        Assert.That(first.Ok(), Is.True, "first init");
        first.DestroyNow();
        WaitForShutdownResult();
        Assert.That(ROS2UnityCore.LastContextShutdownResult, Is.EqualTo(NativeReleaseResult.Succeeded));

        var second = new ROS2UnityCore();
        try
        {
            Assert.That(second.Ok(), Is.True, "second init");
        }
        finally
        {
            second.DestroyNow();
        }
        WaitForShutdownResult();
        Assert.That(ROS2UnityCore.LastContextShutdownResult, Is.EqualTo(NativeReleaseResult.Succeeded));
    }

    [Test]
    public void CoreRejectsNodeDisposedByCreationLogCallback()
    {
        var core = new ROS2UnityCore();
        LogLevel previousLevel = Ros2csLogger.LogLevel;
        bool shutdownCalled = false;
        try
        {
            Assert.That(core.Ok(), Is.True);
            Ros2csLogger.SetCallback(LogLevel.INFO, message =>
            {
                if (!shutdownCalled && message is string text && text.Contains("Node initialized"))
                {
                    shutdownCalled = true;
                    Ros2cs.Shutdown();
                }
            });
            Ros2csLogger.LogLevel = LogLevel.INFO;

            Exception creationError = null;
            try
            {
                core.CreateNode("r2fu_shutdown_during_node_creation");
            }
            catch (Exception error)
            {
                creationError = error;
            }

            Assert.That(shutdownCalled, Is.True, "The creation callback must shut down ros2cs.");
            Assert.That(Ros2cs.Ok(), Is.False, "The callback must finish native shutdown.");
            Assert.That(creationError, Is.TypeOf<ObjectDisposedException>(),
                "R2FU must reject the node disposed during native creation.");
        }
        finally
        {
            Ros2csLogger.SetCallback(LogLevel.INFO, UnityEngine.Debug.Log);
            Ros2csLogger.LogLevel = previousLevel;
            core.DestroyNow();
            WaitForShutdownResult();
        }
    }

    [Test]
    public void CoreReleasesNodeDisposedByShutdownAfterCreation()
    {
        var core = new ROS2UnityCore();
        try
        {
            Assert.That(core.Ok(), Is.True);
            ROS2Node node = core.CreateNode("r2fu_shutdown_after_node_creation");
            INode native = NativeNode(node);

            Ros2cs.Shutdown();

            Assert.That(native.IsDisposed, Is.True, "Shutdown must dispose the registered native node.");
            Assert.That(() => node.CreatePublisher<std_msgs.msg.String>("/r2fu_disposed_node_topic"),
                Throws.InvalidOperationException, "A node of a shut down context must reject entity creation.");
            Assert.That(core.TryRemoveNode(node), Is.True,
                "The owner must release a node that a shutdown disposed after registration.");
        }
        finally
        {
            core.DestroyNow();
            WaitForShutdownResult();
        }
    }

    [Test]
    [UnityPlatform(UnityEngine.RuntimePlatform.WindowsEditor)]
    public void CoreInitRegistersRuntimePluginDirectory()
    {
        WithoutRegisteredNativeDirectories(() =>
        {
            var core = new ROS2UnityCore();
            try
            {
                Assert.That(core.Ok(), Is.True);
                Assert.That(IndexOfDirectory(RuntimePluginDirectory()), Is.EqualTo(0));
            }
            finally
            {
                core.DestroyNow();
            }
            WaitForShutdownResult();
        });
    }

    [Test]
    [UnityPlatform(UnityEngine.RuntimePlatform.WindowsEditor)]
    public void CustomPackageInALongDirectoryRegistersAfterRuntimePluginDirectory()
    {
        string packageRoot = CreateCustomPackage(300, "r2fu_custom_msgs__rosidl_typesupport_c.dll");
        try
        {
            Assert.That(CustomPluginDirectory(packageRoot).Length, Is.GreaterThanOrEqualTo(300));
            WithoutRegisteredNativeDirectories(() =>
            {
                Assert.That(Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory(packageRoot), Is.True);
                Assert.That(IndexOfDirectory(RuntimePluginDirectory()), Is.EqualTo(0));
                Assert.That(IndexOfDirectory(CustomPluginDirectory(packageRoot)), Is.EqualTo(1));
            });
        }
        finally
        {
            System.IO.Directory.Delete(packageRoot, true);
        }
    }

    [Test]
    [UnityPlatform(UnityEngine.RuntimePlatform.WindowsEditor)]
    public void CustomPackageShippingRuntimeDllNamesIsRejected()
    {
        string packageRoot = CreateCustomPackage(
            0, "r2fu_custom_msgs__rosidl_typesupport_c.dll", "Std_Msgs__rosidl_typesupport_c.dll", "RCL.dll");
        try
        {
            WithoutRegisteredNativeDirectories(() =>
            {
                var error = Assert.Throws<System.ArgumentException>(
                    () => Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory(packageRoot));
                StringAssert.Contains(": RCL.dll, Std_Msgs__rosidl_typesupport_c.dll", error.Message);
                Assert.That(GlobalVariables.GetRegisteredNativeLibraryDirectories(), Is.Empty);
            });
        }
        finally
        {
            System.IO.Directory.Delete(packageRoot, true);
        }
    }

    // Runs a test against an empty ros2cs directory registry and restores the previous registrations.
    private static void WithoutRegisteredNativeDirectories(System.Action action)
    {
        bool preload = GlobalVariables.preloadLibrary;
        string preloadName = GlobalVariables.preloadLibraryName;
        string absolutePath = GlobalVariables.absolutePath;
        string[] directories = GlobalVariables.GetRegisteredNativeLibraryDirectories();
        GlobalVariables.SetLoaderSettings(preload, preloadName, absolutePath);
        try
        {
            action();
        }
        finally
        {
            GlobalVariables.SetLoaderSettings(preload, preloadName, absolutePath);
            foreach (string directory in directories)
            {
                GlobalVariables.RegisterNativeLibraryDirectory(directory);
            }
        }
    }

    private static string RuntimePluginDirectory()
    {
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(
            UnityEngine.Application.dataPath, "Ros2ForUnity", "Plugins", "Windows", "x86_64"));
    }

    private static string CustomPluginDirectory(string packageRoot)
    {
        return System.IO.Path.Combine(packageRoot, "Runtime", "Ros2ForUnity", "Plugins", "Windows", "x86_64");
    }

    // Creates a package root whose plugin directory is at least minimumPluginDirectoryLength characters.
    // The Editor's Mono FileStream cannot open paths of 260 characters or more (File.WriteAllBytes and
    // File.ReadAllText fail even with LongPathsEnabled), while File.Copy and the directory APIs the
    // bootstrap uses handle them, so the DLLs are copied into place.
    private static string CreateCustomPackage(int minimumPluginDirectoryLength, params string[] dllNames)
    {
        string packageRoot = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "r2fu_custom_package_" + System.Guid.NewGuid().ToString("N"));
        int padding = minimumPluginDirectoryLength - CustomPluginDirectory(packageRoot).Length;
        if (padding > 0)
        {
            packageRoot += new string('p', padding);
        }
        string pluginDirectory = CustomPluginDirectory(packageRoot);
        System.IO.Directory.CreateDirectory(pluginDirectory);
        string empty = System.IO.Path.GetTempFileName();
        try
        {
            foreach (string name in dllNames)
            {
                System.IO.File.Copy(empty, System.IO.Path.Combine(pluginDirectory, name));
            }
        }
        finally
        {
            System.IO.File.Delete(empty);
        }
        return packageRoot;
    }

    private static int IndexOfDirectory(string directory)
    {
        return System.Array.FindIndex(
            GlobalVariables.GetRegisteredNativeLibraryDirectories(),
            registered => string.Equals(registered, directory, System.StringComparison.OrdinalIgnoreCase));
    }

    [UnityTest]
    public IEnumerator DomainReloadWithLiveContextAllowsNewInit()
    {
        var live = new ROS2UnityCore();
        try
        {
            Assert.That(live.Ok(), Is.True);
            ROS2Node liveNode = live.CreateNode("r2fu_reload_graph");
            liveNode.CreatePublisher<std_msgs.msg.String>(GraphTopic);
            // Positive control: the observer's graph query must see a second publisher on the topic.
            ROS2Node controlNode = live.CreateNode("r2fu_reload_graph_control");
            controlNode.CreatePublisher<std_msgs.msg.String>(GraphTopic);
            int controlCount = WaitForStablePublisherCount(NativeNode(liveNode), 2, System.TimeSpan.Zero);
            Assert.That(controlCount, Is.EqualTo(2), "graph query did not see two publishers before the reload");
        }
        catch
        {
            // Only a failed setup shuts the context down; the reload itself must happen with a live context.
            live.DestroyNow();
            throw;
        }
        EditorUtility.RequestScriptReload();
        yield return new WaitForDomainReload();

        var afterReload = new ROS2UnityCore();
        try
        {
            Assert.That(afterReload.Ok(), Is.True);
            ROS2Node afterReloadNode = afterReload.CreateNode("r2fu_reload_graph");
            using (var publisher = afterReloadNode.CreatePublisher<std_msgs.msg.String>(GraphTopic))
            {
                // A leftover endpoint can appear after the first sample, so the count must stay at 1.
                int publisherCount = WaitForStablePublisherCount(
                    NativeNode(afterReloadNode), 1, System.TimeSpan.FromSeconds(2));
                Assert.That(publisherCount, Is.EqualTo(1), "domain reload left duplicate graph participants");
            }
        }
        finally
        {
            afterReload.DestroyNow();
        }
    }

    private const string GraphTopic = "/r2fu_reload_graph_topic";

    private static INode NativeNode(ROS2Node node)
    {
        return (INode)typeof(ROS2Node)
            .GetProperty("NativeNode", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(node);
    }

    // Returns expected once the count has equalled it for stableFor; otherwise the last differing count
    // seen before the 10 s timeout.
    private static int WaitForStablePublisherCount(INode observer, int expected, System.TimeSpan stableFor)
    {
        var deadline = Stopwatch.StartNew();
        Stopwatch stable = null;
        int differing = -1;
        while (deadline.Elapsed < System.TimeSpan.FromSeconds(10))
        {
            int count = observer.CountPublishers(GraphTopic);
            if (count != expected)
            {
                differing = count;
                stable = null;
            }
            else
            {
                if (stable == null)
                {
                    stable = Stopwatch.StartNew();
                }
                if (stable.Elapsed >= stableFor)
                {
                    return count;
                }
            }
            System.Threading.Thread.Sleep(100);
        }
        return differing;
    }

    private static void WaitForShutdownResult()
    {
        var watch = Stopwatch.StartNew();
        while (ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.RetryableFailure
               && watch.ElapsedMilliseconds < 2000)
        {
            System.Threading.Thread.Sleep(10);
        }
    }
}
