using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ROS2;

internal static class Program
{
    private static void Main(string[] args)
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
#if TEST_UNITY_COMPONENT
            Action[] tests = [DeferredComponentNodeReleasePreservesTerminalFailure,
                ComponentRejectsNodeDisposedDuringCreation, ComponentRejectsNodeDisposedBeforePublication,
                ComponentReleasesNodeDisposedAfterPublication];
#else
            Action[] tests = args.Length == 0
                ? [CoreRejectsNodeDisposedDuringCreation, CoreRejectsNodeDisposedBeforePublication,
                    CoreReleasesNodeDisposedAfterPublication, WaitsForNotification, ConsumesNotificationDuringAttempt,
                    SchedulesNotificationAtBudgetLimit, LastOwnerReleaseCompletesPendingShutdown,
                    StandaloneContextReinitializes, NativeFailureBlocksFurtherShutdownAndInit]
                : args[0] switch
                {
                    "retry-recovery" => [RetryBudgetExhaustionAllowsExplicitRecovery],
                    "retry-terminal" => [LastNativeResultWins],
                    "init-rollback" => [InitRollbackPreservesPendingShutdown],
                    "init-throws" => [CleanInitRollbackAllowsInit, RetryableInitRollbackKeepsContextOwned,
                        InitRollbackRetryBudgetAllowsExplicitRecovery],
                    "init-throws-terminal" => [TerminalInitRollbackFailsShutdown],
                    "node-terminal" => [TerminalNodeLeavesExecutorAndIsReportedOnShutdown],
                    "node-next-generation" => [SuccessfulInitClearsPriorNodeReleaseErrors],
                    "node-late-error" => [LateNodeReleaseErrorsStayWithTheirGeneration],
                    _ => throw new ArgumentException("Unknown scenario: " + args[0])
                };
#endif
            foreach (Action test in tests)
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
                    ShutdownTestHooks.StopAll = () => true;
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
        ShutdownTestHooks.StopAll = () => ++attempts == 2;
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
        ShutdownTestHooks.StopAll = () =>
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
        ShutdownTestHooks.StopAll = () =>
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
        Func<bool> previousStopAll = ShutdownTestHooks.StopAll;
        SynchronizationContext.SetSynchronizationContext(null);
        ShutdownTestHooks.StopAll = ROS2UnityCore.StopAllExecutorsForRosShutdown;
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
            ShutdownTestHooks.StopAll = previousStopAll;
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static void NativeFailureBlocksFurtherShutdownAndInit()
    {
        using var owner = new ROS2ForUnity();
        int shutdownCalls = Ros2cs.ShutdownCalls;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        var failure = new InvalidOperationException("Injected native shutdown failure");
        ShutdownTestHooks.StopAll = () => true;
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

    private static void StandaloneContextReinitializes()
    {
        ShutdownTestHooks.StopAll = () => true;
        string metadataPath = Path.Combine(ROS2ForUnity.GetPluginPath(), "metadata_ros2cs.xml");
        string originalMetadata = File.ReadAllText(metadataPath);
        const string ownerVariable = "R2FU_STANDALONE_ROS_DISTRO_OWNER_PID";
        string originalOwner = Environment.GetEnvironmentVariable(ownerVariable);
        try
        {
            File.WriteAllText(metadataPath, originalMetadata.Replace("<standalone>false", "<standalone>true"));
            Environment.SetEnvironmentVariable(ownerVariable, "0");
            RejectContextInit("should not source ROS2");
            Environment.SetEnvironmentVariable("ROS_DISTRO", null);

            using (var first = new ROS2ForUnity())
                Check(first.Ok(), "Standalone Context did not initialize");

            Check(Environment.GetEnvironmentVariable(ownerVariable) == Environment.ProcessId.ToString(),
                "Standalone initialization did not record ownership for this process");
            using (var second = new ROS2ForUnity())
                Check(second.Ok(), "Standalone Context did not reinitialize");

            Environment.SetEnvironmentVariable("ROS_DISTRO", "humble");
            RejectContextInit("should not source ROS2");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ROS_DISTRO", "jazzy");
            Environment.SetEnvironmentVariable(ownerVariable, originalOwner);
            File.WriteAllText(metadataPath, originalMetadata);
        }
    }

    private static void RetryBudgetExhaustionAllowsExplicitRecovery()
    {
        using var owner = new ROS2ForUnity();
        using var exhausted = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int attempts = 0;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        ShutdownTestHooks.StopAll = () => true;
        Ros2cs.ShutdownOutcome = () =>
        {
            int attempt = Interlocked.Increment(ref attempts);
            if (attempt == 3)
                exhausted.Set();
            if (attempt < 4)
                return NativeReleaseResult.RetryableFailure;
            released.Set();
            return NativeReleaseResult.Succeeded;
        };

        owner.Dispose();
        Check(exhausted.Wait(TimeSpan.FromSeconds(5)), "Native shutdown did not exhaust its three-attempt budget");
        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.RetryableFailure
            && ReferenceEquals(ROS2UnityCore.LastContextShutdownError, Ros2cs.RetryableError),
            "Pending Context shutdown did not expose the last retryable failure");
        RejectContextInit("shutting down");
        ROS2ForUnity.RetryPendingShutdown();
        Check(attempts == 3 && Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls,
            "Executor notification consumed a native retry or reset native ownership");

        Check(ROS2UnityCore.RetryPendingContextShutdown(), "Explicit shutdown request was rejected");
        Check(released.Wait(TimeSpan.FromSeconds(5)), "Explicit shutdown request did not resume native shutdown");
        Check(!owner.Ok(), "The released Context still reports ready");
        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded
            && ROS2UnityCore.LastContextShutdownError == null, "Successful recovery did not clear the pending outcome");
        Check(attempts == 4 && Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls + 1,
            "Native shutdown did not complete exactly once after explicit retry");
        Ros2cs.ShutdownOutcome = () => NativeReleaseResult.Succeeded;
        using var next = new ROS2ForUnity();
        Check(next.Ok(), "Context did not initialize after successful native shutdown");
    }

    private static void LastNativeResultWins()
    {
        using var owner = new ROS2ForUnity();
        using var terminal = new ManualResetEventSlim();
        int attempts = 0;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        Ros2cs.ShutdownOutcome = () =>
        {
            if (Interlocked.Increment(ref attempts) < 3)
                return NativeReleaseResult.RetryableFailure;
            terminal.Set();
            return NativeReleaseResult.TerminalFailure;
        };

        owner.Dispose();
        Check(terminal.Wait(TimeSpan.FromSeconds(5)), "Native shutdown never reached the terminal attempt");
        RejectContextInit("shutdown failed");
        ROS2ForUnity.RetryPendingShutdown();
        UnityEditor.EditorApplication.ExitPlayMode();
        Check(attempts == 3 && Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls,
            "Earlier attempts hid the terminal result or caused another release");
        Check(ReferenceEquals(UnityEngine.Debug.LastException, Ros2cs.TerminalError), "Lost the final native error");
        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.TerminalFailure
            && ReferenceEquals(ROS2UnityCore.LastContextShutdownError, Ros2cs.TerminalError),
            "The public shutdown outcome did not retain the Context error");
    }

    private static void InitRollbackPreservesPendingShutdown()
    {
        using var retryStarted = new ManualResetEventSlim();
        using var releaseRetry = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int attempts = 0;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        Ros2cs.OnGetRmwImplementation = () => throw new InvalidOperationException("Injected RMW lookup failure");
        Ros2cs.ShutdownOutcome = () =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
                return NativeReleaseResult.RetryableFailure;
            retryStarted.Set();
            Check(releaseRetry.Wait(TimeSpan.FromSeconds(5)), "Rollback test did not release the retry");
            released.Set();
            return NativeReleaseResult.Succeeded;
        };

        try
        {
            RejectContextInit("Injected RMW lookup failure");
            Check(retryStarted.Wait(TimeSpan.FromSeconds(5)), "Init rollback did not schedule native shutdown retry");
            Check(Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls, "Init rollback reset registration while native shutdown was pending");
        }
        finally
        {
            Ros2cs.OnGetRmwImplementation = () => "test";
            releaseRetry.Set();
        }

        Check(released.Wait(TimeSpan.FromSeconds(5)), "Init rollback did not reach native shutdown success");
        Ros2cs.ShutdownOutcome = () => NativeReleaseResult.Succeeded;
        using var next = new ROS2ForUnity();
        Check(next.Ok() && Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls + 1,
            "Init rollback did not recover the Context and native registration");
    }

    private static void CleanInitRollbackAllowsInit()
    {
        ROS2ForUnity.ContextGeneration previous = ShutDownGeneration();
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        Ros2cs.InitRollback = NativeReleaseResult.Succeeded;
        try
        {
            Check(ReferenceEquals(FailContextInit(), Ros2cs.InitError), "Clean rollback did not rethrow the original Init error");
        }
        finally
        {
            Ros2cs.InitRollback = null;
        }

        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded
            && ROS2UnityCore.LastContextShutdownError == null, "Clean rollback was not reported as released");
        Check(previous.NativeShutdownResult == NativeReleaseResult.Succeeded && previous.NativeShutdownError == null,
            "Failed Init changed the previous generation");
        Check(Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls + 1, "Clean rollback did not reset native registration");
        using var next = new ROS2ForUnity();
        Check(next.Ok(), "Context did not initialize after a clean Init rollback");
    }

    private static void RetryableInitRollbackKeepsContextOwned()
    {
        ROS2ForUnity.ContextGeneration previous = ShutDownGeneration();
        using var retryStarted = new ManualResetEventSlim();
        using var releaseRetry = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int attempts = 0;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        Ros2cs.InitRollback = NativeReleaseResult.RetryableFailure;
        Ros2cs.ShutdownOutcome = () =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
                return NativeReleaseResult.RetryableFailure;
            retryStarted.Set();
            Check(releaseRetry.Wait(TimeSpan.FromSeconds(5)), "Rollback test did not release the retry");
            released.Set();
            return NativeReleaseResult.Succeeded;
        };

        try
        {
            var error = FailContextInit() as AggregateException;
            Check(error != null && ReferenceEquals(error.InnerExceptions[0], Ros2cs.InitError),
                "Retryable rollback lost the original Init error");
            Check(retryStarted.Wait(TimeSpan.FromSeconds(5)), "Pending rollback did not schedule a native shutdown retry");
            // The retry holds the lifecycle lock while it waits here, so Init rejection is checked in the budget test.
            Check(Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls, "Pending rollback reset native registration");
            Check(previous.NativeShutdownResult == NativeReleaseResult.Succeeded && previous.NativeShutdownError == null,
                "Pending rollback was recorded in the previous generation");
        }
        finally
        {
            Ros2cs.InitRollback = null;
            releaseRetry.Set();
        }

        Check(released.Wait(TimeSpan.FromSeconds(5)), "Pending rollback did not reach native shutdown success");
        WaitFor(() => Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls + 1, "Released rollback did not reset native registration");
        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded
            && ROS2UnityCore.LastContextShutdownError == null, "Released rollback kept the retryable outcome");
        Ros2cs.ShutdownOutcome = () => NativeReleaseResult.Succeeded;
        using var next = new ROS2ForUnity();
        Check(next.Ok(), "Context did not initialize after the pending rollback was released");
    }

    private static void InitRollbackRetryBudgetAllowsExplicitRecovery()
    {
        using var exhausted = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int attempts = 0;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        Ros2cs.InitRollback = NativeReleaseResult.RetryableFailure;
        Ros2cs.ShutdownOutcome = () =>
        {
            int attempt = Interlocked.Increment(ref attempts);
            if (attempt == 3)
                exhausted.Set();
            if (attempt < 4)
                return NativeReleaseResult.RetryableFailure;
            released.Set();
            return NativeReleaseResult.Succeeded;
        };

        try
        {
            Check(FailContextInit() is AggregateException, "Retryable rollback did not report the rollback error");
        }
        finally
        {
            Ros2cs.InitRollback = null;
        }

        Check(exhausted.Wait(TimeSpan.FromSeconds(5)), "Rollback did not exhaust its three-attempt budget");
        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.RetryableFailure
            && ReferenceEquals(ROS2UnityCore.LastContextShutdownError, Ros2cs.RetryableError),
            "Exhausted rollback did not expose the retryable outcome");
        RejectContextInit("shutting down");
        Thread.Sleep(200);
        Check(attempts == 3 && Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls,
            "Exhausted rollback retried on its own or reset native registration");
        // The last attempt clears the in-progress flag after it returns, so poll until the request is accepted.
        WaitFor(ROS2UnityCore.RetryPendingContextShutdown, "Explicit retry was not accepted after the budget ran out");
        Check(released.Wait(TimeSpan.FromSeconds(5)), "Explicit retry did not resume the rollback");
        WaitFor(() => Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls + 1, "Recovered rollback did not reset native registration");
        Check(attempts == 4 && ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded,
            "Recovered rollback kept the retryable outcome or released more than once");
        Ros2cs.ShutdownOutcome = () => NativeReleaseResult.Succeeded;
        using var next = new ROS2ForUnity();
        Check(next.Ok(), "Context did not initialize after explicit rollback recovery");
    }

    private static void TerminalInitRollbackFailsShutdown()
    {
        ROS2ForUnity.ContextGeneration previous = ShutDownGeneration();
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        Ros2cs.InitRollback = NativeReleaseResult.TerminalFailure;
        try
        {
            var error = FailContextInit() as AggregateException;
            Check(error != null && ReferenceEquals(error.InnerExceptions[0], Ros2cs.InitError),
                "Terminal rollback lost the original Init error");
        }
        finally
        {
            Ros2cs.InitRollback = null;
        }

        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.TerminalFailure
            && ReferenceEquals(ROS2UnityCore.LastContextShutdownError, Ros2cs.TerminalError),
            "Terminal rollback did not report the rollback error");
        Check(previous.NativeShutdownResult == NativeReleaseResult.Succeeded && previous.NativeShutdownError == null,
            "Terminal rollback was recorded in the previous generation");
        Check(Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls, "Terminal rollback reset native registration");
        Check(!ROS2UnityCore.RetryPendingContextShutdown(), "Terminal rollback scheduled another native release");
        RejectContextInit("shutdown failed");
    }

    // Initializes and shuts down one Context and returns its generation, for checks that a later Init leaves it alone.
    private static ROS2ForUnity.ContextGeneration ShutDownGeneration()
    {
        ROS2ForUnity.ContextGeneration generation;
        using (var owner = new ROS2ForUnity())
            generation = owner.Generation;
        Check(generation.NativeShutdownResult == NativeReleaseResult.Succeeded, "Setup Context did not shut down");
        return generation;
    }

    private static Exception FailContextInit()
    {
        try
        {
            using var unexpected = new ROS2ForUnity();
        }
        catch (Exception error)
        {
            return error;
        }

        throw new InvalidOperationException("Context initialization did not fail");
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Check(DateTime.UtcNow < deadline, message);
            Thread.Sleep(10);
        }
    }

    private static void TerminalNodeLeavesExecutorAndIsReportedOnShutdown()
    {
        using var core = new ROS2UnityCore();
        ROS2Node failed = core.CreateNode("release_failure");
        ROS2Node live = core.CreateNode("still_owned");
        ROS2Node directlyDisposed = core.CreateNode("direct_dispose_failure");
        INode failedNative = failed.NativeNode;
        INode directNative = directlyDisposed.NativeNode;
        Ros2cs.NodeOutcome = native => ReferenceEquals(native, failedNative) || ReferenceEquals(native, directNative)
            ? NativeReleaseResult.TerminalFailure
            : NativeReleaseResult.Succeeded;

        try
        {
            directlyDisposed.Dispose();
            throw new InvalidOperationException("First Dispose did not report the terminal failure");
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error.InnerException, Ros2cs.NodeError))
        {
        }
        directlyDisposed.Dispose();
        Check(!directlyDisposed.TryDispose() && Ros2cs.RemoveNodeCalls == 1,
            "Repeated Dispose attempted native release or lost the terminal status");

        Check(!core.TryRemoveNode(failed), "Reported terminal node release as successful");
        failed.Dispose();
        Check(failed.IsDisposed && !failed.TryDispose() && !core.TryRemoveNode(failed),
            "Repeated disposal lost the terminal node outcome");
        var capture = typeof(ROS2UnityCore).GetMethod("CaptureSnapshot",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var snapshot = (ROS2ExecutorSnapshot)capture.Invoke(core, null);
        Check(!snapshot.Nodes.Contains(failedNative) && !snapshot.Nodes.Contains(directNative) && snapshot.Nodes.Contains(live.NativeNode),
            "Executor snapshot retained the terminal node or lost the live node");

        int shutdownCalls = Ros2cs.ShutdownCalls;
        int resetCalls = Ros2ForUnityNativePluginBootstrap.ResetCalls;
        core.Dispose();
        Check(Ros2cs.RemoveNodeCalls == 3 && Ros2cs.ShutdownCalls == shutdownCalls + 1,
            "Teardown retried the terminal node or failed to release remaining resources");
        Check(Ros2ForUnityNativePluginBootstrap.ResetCalls == resetCalls + 1,
            "Node failure prevented cleanup of a successfully released Context");
        CheckNodeShutdownErrors(2);
        using var next = new ROS2ForUnity();
        Check(next.Ok(), "Node release failure prevented the next Context from initializing");
    }

#if TEST_UNITY_COMPONENT
    private static void ComponentRejectsNodeDisposedDuringCreation()
    {
        WithComponent(component =>
            CheckNodeCreationRejectsDisposedNode(component, component.CreateNode, disposeDuringClockCreation: false));
    }

    private static void ComponentRejectsNodeDisposedBeforePublication()
    {
        WithComponent(component =>
            CheckNodeCreationRejectsDisposedNode(component, component.CreateNode, disposeDuringClockCreation: true));
    }

    private static void ComponentReleasesNodeDisposedAfterPublication()
    {
        WithComponent(component => CheckNodeDisposedAfterPublicationIsReleased(
            component, component.CreateNode, node => component.TryRemoveNode(node)));
    }

    private static void WithComponent(Action<ROS2UnityComponent> test)
    {
        var component = new ROS2UnityComponent();
        try
        {
            test(component);
        }
        finally
        {
            typeof(ROS2UnityComponent).GetMethod("OnDestroy",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(component, null);
        }
    }

    private static void DeferredComponentNodeReleasePreservesTerminalFailure()
    {
        var component = new ROS2UnityComponent();
        object InvokeComponentMethod(string name) => typeof(ROS2UnityComponent)
            .GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(component, null);

        try
        {
            ROS2Node failed = component.CreateNode("deferred_failure");
            ROS2Node live = component.CreateNode("still_owned");
            INode failedNativeNode = failed.NativeNode;
            var inFlight = (ROS2ExecutorSnapshot)InvokeComponentMethod("CaptureSnapshot");
            Check(inFlight.Nodes.Contains(failedNativeNode), "Target node was not in the in-flight snapshot");
            Check(component.TryRemoveNode(failed) && Ros2cs.RemoveNodeCalls == 0,
                "Deferred removal did not accept the request without releasing the in-flight node");

            InvokeComponentMethod("SnapshotFinished");
            int attempts = 0;
            Ros2cs.NodeOutcome = native => !ReferenceEquals(native, failedNativeNode)
                ? NativeReleaseResult.Succeeded
                : ++attempts == 1 ? NativeReleaseResult.RetryableFailure : NativeReleaseResult.TerminalFailure;

            InvokeComponentMethod("RetryPendingNodeDisposals");
            Check(!failed.IsDisposed && attempts == 1, "Retryable release did not retain the pending node");
            InvokeComponentMethod("RetryPendingNodeDisposals");
            InvokeComponentMethod("RetryPendingNodeDisposals");
            Check(failed.IsDisposed && !failed.TryDispose() && attempts == 2,
                "Terminal release lost its outcome or was retried");

            var next = (ROS2ExecutorSnapshot)InvokeComponentMethod("CaptureSnapshot");
            Check(!next.Nodes.Contains(failedNativeNode) && next.Nodes.Contains(live.NativeNode),
                "The next snapshot retained the failed node or lost the live node");
            InvokeComponentMethod("SnapshotFinished");
            InvokeComponentMethod("OnDestroy");
            Check(Ros2cs.RemoveNodeCalls == 3 && Ros2cs.ShutdownCalls == 1,
                "Component teardown did not release the remaining node and native Context exactly once");
            CheckNodeShutdownErrors(1);
            using var nextContext = new ROS2ForUnity();
            Check(nextContext.Ok(), "Deferred Node failure prevented the next Context from initializing");
        }
        finally
        {
            InvokeComponentMethod("OnDestroy");
        }
    }
#endif

    private static void CoreRejectsNodeDisposedDuringCreation()
    {
        using var core = new ROS2UnityCore();
        CheckNodeCreationRejectsDisposedNode(core, core.CreateNode, disposeDuringClockCreation: false);
    }

    private static void CoreRejectsNodeDisposedBeforePublication()
    {
        using var core = new ROS2UnityCore();
        CheckNodeCreationRejectsDisposedNode(core, core.CreateNode, disposeDuringClockCreation: true);
    }

    private static void CoreReleasesNodeDisposedAfterPublication()
    {
        using var core = new ROS2UnityCore();
        CheckNodeDisposedAfterPublicationIsReleased(core, core.CreateNode, node => core.TryRemoveNode(node));
    }

    /// <summary>
    /// ros2cs reports an already released node as AlreadyReleased from TryRemoveNode.
    /// </summary>
    private static NativeReleaseResult ReleaseLikeRos2cs(INode native) =>
        native.IsDisposed ? NativeReleaseResult.AlreadyReleased : NativeReleaseResult.Succeeded;

    private static int NativeNodeCount(object owner) =>
        ((System.Collections.Generic.List<INode>)owner.GetType()
            .GetField("ros2csNodes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .GetValue(owner)).Count;

    // disposeDuringClockCreation models a Shutdown on another thread that runs after the constructor
    // check and before the owner publishes the node.
    private static void CheckNodeCreationRejectsDisposedNode(
        object owner, Func<string, ROS2Node> createNode, bool disposeDuringClockCreation)
    {
        const string name = "disposed_during_creation";
        int disposedClocks = 0;
        int nativeRemovals = Ros2cs.RemoveNodeCalls;
        ROS2Clock.OnDispose = () => disposedClocks++;
        Ros2cs.NodeOutcome = ReleaseLikeRos2cs;
        Ros2cs.OnNodeCreated = node =>
        {
            if (disposeDuringClockCreation)
            {
                ROS2Clock.OnCreate = () => node.IsDisposed = true;
            }
            else
            {
                node.IsDisposed = true;
            }
        };
        try
        {
            createNode(name);
            throw new InvalidOperationException("CreateNode returned a node already disposed by ros2cs");
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            Ros2cs.OnNodeCreated = null;
            ROS2Clock.OnCreate = null;
            ROS2Clock.OnDispose = null;
            Ros2cs.NodeOutcome = _ => NativeReleaseResult.Succeeded;
        }

        // The constructor rejects before the clock exists. A later rejection releases the facade,
        // which asks ros2cs once and receives AlreadyReleased.
        int expectedReleases = disposeDuringClockCreation ? 1 : 0;
        Check(disposedClocks == expectedReleases, "Rejected creation did not release its clock exactly once");
        Check(Ros2cs.RemoveNodeCalls - nativeRemovals == expectedReleases,
            "Rejected creation did not report the native release recorded by ros2cs");
        Check(NativeNodeCount(owner) == 0, "A rejected node reached the executor");
        Check(createNode(name) != null, "A rejected node must leave its name available");
        Check(NativeNodeCount(owner) == 1, "The executor did not register the next node");
    }

    // A Shutdown can still dispose the native node after the owner published it. The owner then
    // releases the node like any node of a context that shut down.
    private static void CheckNodeDisposedAfterPublicationIsReleased(
        object owner, Func<string, ROS2Node> createNode, Func<ROS2Node, bool> removeNode)
    {
        const string name = "disposed_after_publication";
        ROS2Node node = createNode(name);
        Check(NativeNodeCount(owner) == 1, "The executor did not register the node");

        int disposedClocks = 0;
        int nativeRemovals = Ros2cs.RemoveNodeCalls;
        ((Ros2cs.NativeNode)node.NativeNode).IsDisposed = true;
        ROS2Clock.OnDispose = () => disposedClocks++;
        Ros2cs.NodeOutcome = ReleaseLikeRos2cs;
        try
        {
            Check(removeNode(node), "The owner did not release a node disposed after publication");
        }
        finally
        {
            ROS2Clock.OnDispose = null;
            Ros2cs.NodeOutcome = _ => NativeReleaseResult.Succeeded;
        }

        Check(node.IsReleasedSuccessfully, "The facade did not record a successful release");
        Check(disposedClocks == 1, "The released node did not dispose its clock exactly once");
        Check(Ros2cs.RemoveNodeCalls - nativeRemovals == 1, "The owner did not ask ros2cs for the native outcome");
        Check(NativeNodeCount(owner) == 0, "The released node stayed in the executor");
        Check(createNode(name) != null, "A released node must leave its name available");
    }

    private static void SuccessfulInitClearsPriorNodeReleaseErrors()
    {
        using (var core = new ROS2UnityCore())
        {
            ROS2Node node = core.CreateNode("first_generation_failure");
            Ros2cs.NodeOutcome = _ => NativeReleaseResult.TerminalFailure;
            Check(!core.TryRemoveNode(node) && core.Ok(), "Node release failure did not preserve the running Context");
        }

        CheckNodeShutdownErrors(1);
        Ros2cs.NodeOutcome = _ => NativeReleaseResult.Succeeded;
        using (var next = new ROS2UnityCore())
        {
            Check(next.Ok() && ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.AlreadyReleased
                && ROS2UnityCore.LastContextShutdownError == null, "Successful Init retained previous shutdown evidence");
            next.CreateNode("second_generation_node");
        }

        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded
            && ROS2UnityCore.LastContextShutdownError == null, "The next Context shutdown inherited the previous Node failure");
    }

    private static void LateNodeReleaseErrorsStayWithTheirGeneration()
    {
        using var owner = new ROS2ForUnity();
        using var bothReleasing = new CountdownEvent(2);
        using var finishBeforeInit = new ManualResetEventSlim();
        using var finishAfterInit = new ManualResetEventSlim();
        TimeSpan timeout = TimeSpan.FromSeconds(5);
        Ros2cs.NodeOutcome = _ => NativeReleaseResult.TerminalFailure;

        Task ReleaseDetachedNode(string name, ManualResetEventSlim finish) => Task.Run(() =>
        {
            ROS2Node node;
            using (var core = new ROS2UnityCore())
            {
                node = core.CreateNode(name);
                core.DetachNode(node);
            }

            ROS2Clock.OnDispose = () =>
            {
                bothReleasing.Signal();
                Check(finish.Wait(timeout), "Timed out while delaying a detached Node error");
            };
            try
            {
                Check(!node.TryDispose(), "Detached Node lost its native failure");
            }
            finally
            {
                ROS2Clock.OnDispose = null;
            }
        });

        Task before = ReleaseDetachedNode("late_node_before_init", finishBeforeInit);
        Task after = ReleaseDetachedNode("late_node_after_init", finishAfterInit);
        try
        {
            Check(bothReleasing.Wait(timeout), "Detached Nodes did not reach clock disposal");
            owner.Dispose();
            Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded,
                "The first Context did not shut down before either Node error arrived");

            finishBeforeInit.Set();
            Check(before.Wait(timeout), "First detached Node release did not finish");
            CheckNodeShutdownErrors(1);

            using (var next = new ROS2ForUnity())
            {
                Check(next.Ok(), "Late Node failure blocked Context initialization");
                finishAfterInit.Set();
                Check(after.Wait(timeout), "Second detached Node release did not finish");
                Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.AlreadyReleased
                    && ROS2UnityCore.LastContextShutdownError == null, "The active generation received a stale Node error");
            }

            Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.Succeeded
                && ROS2UnityCore.LastContextShutdownError == null, "The next shutdown reported a stale Node error");
        }
        finally
        {
            finishBeforeInit.Set();
            finishAfterInit.Set();
            Task.WaitAll([before, after], timeout);
        }
    }

    private static void CheckNodeShutdownErrors(int expectedCount)
    {
        Check(ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.TerminalFailure,
            "The final outcome did not preserve the Node failure");
        var error = ROS2UnityCore.LastContextShutdownError as AggregateException;
        Check(error != null && error.InnerExceptions.Count == expectedCount,
            "The final error did not aggregate every Node release failure");
        foreach (Exception nodeError in error.InnerExceptions)
            Check(ReferenceEquals(nodeError, Ros2cs.NodeError), "The final error lost the original Node exception");
    }

    private static void RejectContextInit(string expectedMessage)
    {
        try
        {
            using var unexpected = new ROS2ForUnity();
        }
        catch (InvalidOperationException error) when (error.Message.Contains(expectedMessage))
        {
            return;
        }

        throw new InvalidOperationException("Context initialization did not report: " + expectedMessage);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
