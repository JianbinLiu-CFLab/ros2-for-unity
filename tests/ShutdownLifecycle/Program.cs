using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ROS2;

internal static class Program
{
    private static void Main()
    {
        string dataPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string assetPath = Path.Combine(dataPath, "Ros2ForUnity");
        string pluginPath = Path.Combine(assetPath, "Plugins", "Linux", "x86_64");
        Directory.CreateDirectory(pluginPath);
        File.WriteAllText(Path.Combine(assetPath, "metadata_ros2_for_unity.xml"),
            "<ros2_for_unity><ros2>jazzy</ros2></ros2_for_unity>");
        File.WriteAllText(Path.Combine(pluginPath, "metadata_ros2cs.xml"),
            "<ros2cs><ros2>jazzy</ros2><standalone>false</standalone></ros2cs>");
        UnityEngine.Application.dataPath = dataPath;
        Environment.SetEnvironmentVariable("ROS_DISTRO", "jazzy");

        int failures = 0;
        try
        {
            foreach (Action test in new Action[]
            {
                WaitsForNotification,
                ConsumesNotificationDuringAttempt,
                SchedulesNotificationAtBudgetLimit,
                LastOwnerReleaseCompletesPendingShutdown,
                NativeFailureBlocksFurtherShutdownAndInit
            })
            {
                try
                {
                    test();
                    Console.WriteLine("PASS " + test.Method.Name);
                }
                catch (Exception failure)
                {
                    Console.Error.WriteLine("FAIL " + test.Method.Name + ": " + failure.Message);
                    failures++;
                    ROS2UnityComponent.StopAll = () => true;
                    Ros2cs.OnShutdown = () => { };
                    ROS2ForUnity.RetryPendingShutdown();
                }
            }
        }
        finally
        {
            Directory.Delete(dataPath, true);
        }

        Environment.ExitCode = failures == 0 ? 0 : 1;
    }

    private static void WaitsForNotification()
    {
        using var owner = new ROS2ForUnity();
        int attempts = 0;
        int shutdownCalls = Ros2cs.ShutdownCalls;
        ROS2UnityComponent.StopAll = () => ++attempts == 2;
        owner.Dispose();
        Check(attempts == 1 && Ros2cs.ShutdownCalls == shutdownCalls, "Retried without a notification");

        ROS2ForUnity.RetryPendingShutdown();
        Check(attempts == 2 && Ros2cs.ShutdownCalls == shutdownCalls + 1, "Later notification did not complete shutdown");
    }

    private static void ConsumesNotificationDuringAttempt()
    {
        using var owner = new ROS2ForUnity();
        int attempts = 0;
        int shutdownCalls = Ros2cs.ShutdownCalls;
        ROS2UnityComponent.StopAll = () =>
        {
            if (++attempts == 2)
            {
                return true;
            }

            Check(Task.Run(ROS2ForUnity.RetryPendingShutdown).Wait(TimeSpan.FromSeconds(5)),
                "Concurrent notification blocked on the active scan");
            Check(attempts == 1, "Started a second scan while the first scan was active");
            return false;
        };

        owner.Dispose();
        Check(attempts == 2 && Ros2cs.ShutdownCalls == shutdownCalls + 1, "In-flight notification was lost");
    }

    private static void SchedulesNotificationAtBudgetLimit()
    {
        using var owner = new ROS2ForUnity();
        using var shutdown = new ManualResetEventSlim();
        int initiatingThread = Environment.CurrentManagedThreadId;
        int synchronousAttempts = 0;
        int attempts = 0;
        int shutdownCalls = Ros2cs.ShutdownCalls;
        ROS2UnityComponent.StopAll = () =>
        {
            if (Environment.CurrentManagedThreadId == initiatingThread)
            {
                synchronousAttempts++;
            }

            if (Interlocked.Increment(ref attempts) == 3)
            {
                return true;
            }

            ROS2ForUnity.RetryPendingShutdown();
            return false;
        };
        Ros2cs.OnShutdown = shutdown.Set;
        try
        {
            owner.Dispose();
            Check(synchronousAttempts == 2, "The synchronous attempt budget is not two");
            Check(shutdown.Wait(TimeSpan.FromSeconds(5)), "Notification at the budget limit did not schedule a follow-up");
            Check(!owner.Ok(), "The old context is still active");
            Check(attempts == 3 && Ros2cs.ShutdownCalls == shutdownCalls + 1, "Expected one deferred scan and one native shutdown");
        }
        finally
        {
            Ros2cs.OnShutdown = () => { };
        }
    }

    private static void LastOwnerReleaseCompletesPendingShutdown()
    {
        SynchronizationContext previousContext = SynchronizationContext.Current;
        Func<bool> previousStopAll = ROS2UnityComponent.StopAll;
        SynchronizationContext.SetSynchronizationContext(null);
        ROS2UnityComponent.StopAll = ROS2UnityCore.StopAllExecutorsForRosShutdown;
        try
        {
            using var owner = new ROS2UnityCore();
            int shutdownCalls = Ros2cs.ShutdownCalls;

            Check(Task.Run(UnityEditor.EditorApplication.ExitPlayMode).Wait(TimeSpan.FromSeconds(5)),
                "Global shutdown did not return from the non-owner thread");
            Check(!owner.Ok() && Ros2cs.Ok() && Ros2cs.ShutdownCalls == shutdownCalls,
                "Global shutdown was not left pending with the Core registered");

            owner.Dispose();
            Check(!Ros2cs.Ok() && Ros2cs.ShutdownCalls == shutdownCalls + 1,
                "Last Core release did not complete native shutdown exactly once");

            owner.Dispose();
            Check(Ros2cs.ShutdownCalls == shutdownCalls + 1, "Repeated Core release called native shutdown again");

            using var next = new ROS2UnityCore();
            Check(next.Ok(), "Core could not start again after the pending shutdown completed");
        }
        finally
        {
            ROS2UnityComponent.StopAll = previousStopAll;
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static void NativeFailureBlocksFurtherShutdownAndInit()
    {
        using var owner = new ROS2ForUnity();
        int shutdownCalls = Ros2cs.ShutdownCalls;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        var failure = new InvalidOperationException("Injected native shutdown failure");
        ROS2UnityComponent.StopAll = () => true;
        Ros2cs.OnShutdown = () =>
        {
            ROS2ForUnity.RetryPendingShutdown();
            throw failure;
        };

        UnityEditor.EditorApplication.ExitPlayMode();
        Check(Ros2cs.ShutdownCalls == shutdownCalls + 1, "Retried native shutdown immediately");
        Check(ReferenceEquals(UnityEngine.Debug.LastException, failure), "The native failure diagnostic was lost");

        owner.Dispose();
        ROS2ForUnity.RetryPendingShutdown();
        ROS2ForUnity.RetryPendingShutdown();
        Check(Ros2cs.ShutdownCalls == shutdownCalls + 1, "Owner release or a later notification retried native shutdown");
        Check(Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls, "Unsealed registration after failed native shutdown");
        Check(!owner.Ok(), "The failed context is still reported as operational");

        try
        {
            using var next = new ROS2ForUnity();
        }
        catch (InvalidOperationException e) when (e.Message.Contains("shutdown failed"))
        {
            return;
        }

        throw new InvalidOperationException("Allowed reinitialization after failed native shutdown");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
