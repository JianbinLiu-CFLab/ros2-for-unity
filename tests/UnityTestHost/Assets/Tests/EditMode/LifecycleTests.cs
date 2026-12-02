using System.Collections;
using System.Diagnostics;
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

        EditorUtility.RequestScriptReload();
        yield return new WaitForDomainReload();

        var afterReload = new ROS2UnityCore();
        try
        {
            Assert.That(afterReload.Ok(), Is.True);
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
