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
