using System.Collections;
using System.Diagnostics;
using System.Linq;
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

    [UnityTest]
    public IEnumerator DomainReloadWithLiveContextAllowsNewInit()
    {
        var live = new ROS2UnityCore();
        Assert.That(live.Ok(), Is.True);
        ROS2Node liveNode = live.CreateNode("r2fu_reload_graph");
        liveNode.CreatePublisher<std_msgs.msg.String>("/r2fu_reload_graph_topic");
        EditorUtility.RequestScriptReload();
        yield return new WaitForDomainReload();

        var afterReload = new ROS2UnityCore();
        try
        {
            Assert.That(afterReload.Ok(), Is.True);
            ROS2Node afterReloadNode = afterReload.CreateNode("r2fu_reload_graph");
            using (var publisher = afterReloadNode.CreatePublisher<std_msgs.msg.String>("/r2fu_reload_graph_topic"))
            {
                INode nativeNode = (INode)typeof(ROS2Node)
                    .GetProperty("NativeNode", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(afterReloadNode);
                var deadline = Stopwatch.StartNew();
                int topicCount = 0;
                while (deadline.Elapsed < System.TimeSpan.FromSeconds(5))
                {
                    topicCount = nativeNode.GetTopicNamesAndTypes()
                        .Count(topic => topic.Name == "/r2fu_reload_graph_topic");
                    if (topicCount == 1)
                    {
                        break;
                    }
                    System.Threading.Thread.Sleep(100);
                }
                Assert.That(topicCount, Is.EqualTo(1), "domain reload left duplicate graph participants");
            }
        }
        finally
        {
            afterReload.DestroyNow();
        }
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
