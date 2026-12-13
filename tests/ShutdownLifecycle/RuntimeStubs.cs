using System;

namespace ROS2
{
    internal static class ShutdownTestHooks
    {
        internal static Func<bool> StopAll = () => true;
    }

#if !TEST_UNITY_COMPONENT
    internal static class ROS2UnityComponent
    {
        internal static bool StopAllExecutorsForRosShutdown() => ShutdownTestHooks.StopAll();
    }
#endif

    internal interface INode
    {
        bool IsDisposed { get; }
        Publisher<T> CreatePublisher<T>(string topic, QualityOfServiceProfile qos) where T : Message, new() => throw new NotSupportedException();
        Subscription<T> CreateSubscription<T>(string topic, Action<T> callback, QualityOfServiceProfile qos) where T : Message, new() => throw new NotSupportedException();
        Service<I, O> CreateService<I, O>(string topic, Func<I, O> callback, QualityOfServiceProfile qos) where I : Message, new() where O : Message, new() => throw new NotSupportedException();
        Client<I, O> CreateClient<I, O>(string topic, QualityOfServiceProfile qos) where I : Message, new() where O : Message, new() => throw new NotSupportedException();
        bool RemovePublisher(IPublisherBase value) => throw new NotSupportedException();
        bool RemoveSubscription(ISubscriptionBase value) => throw new NotSupportedException();
        bool RemoveService(IServiceBase value) => throw new NotSupportedException();
        bool RemoveClient(IClientBase value) => throw new NotSupportedException();
    }

    public class Message { }
    public class MessageWithHeader : Message { }
    public class Publisher<T> { }
    public class Subscription<T> { }
    public class Service<I, O> { }
    public class Client<I, O> { }
    public interface IPublisherBase { }
    public interface ISubscriptionBase { }
    public interface IServiceBase { }
    public interface IClientBase { }
    public enum QosPresetProfile { DEFAULT, SENSOR_DATA }

    public sealed class QualityOfServiceProfile : IDisposable
    {
        public QualityOfServiceProfile(QosPresetProfile preset) { }
        public void Dispose() { }
    }

    public sealed class ROS2Clock : IDisposable
    {
        [ThreadStatic]
        internal static Action OnCreate;

        [ThreadStatic]
        internal static Action OnDispose;

        public ROS2Clock() => OnCreate?.Invoke();
        public void Dispose() => OnDispose?.Invoke();
        internal void UpdateROSTimestamp(ref MessageWithHeader message) => throw new NotSupportedException();
    }

    public enum NativeReleaseResult { Succeeded, AlreadyReleased, RetryableFailure, TerminalFailure }

    internal static class Ros2cs
    {
        internal sealed class NativeNode : INode
        {
            public bool IsDisposed { get; set; }
        }

        private static bool initialized;
        private static bool shutdownPending;
        private static Exception terminalShutdownError;
        internal static int ShutdownCalls;
        internal static int RemoveNodeCalls;
        internal static Action<NativeNode> OnNodeCreated;
        internal static Action OnShutdown = () => { };
        internal static Func<NativeReleaseResult> ShutdownOutcome = () => NativeReleaseResult.Succeeded;
        internal static Func<INode, NativeReleaseResult> NodeOutcome = _ => NativeReleaseResult.Succeeded;
        internal static Func<string> OnGetRmwImplementation = () => "test";
        internal static readonly Exception RetryableError = new InvalidOperationException("Injected retryable shutdown failure");
        internal static readonly Exception TerminalError = new InvalidOperationException("Injected terminal shutdown failure");
        internal static readonly Exception NodeError = new InvalidOperationException("Injected terminal node failure");
        internal static readonly Exception InitError = new InvalidOperationException("Injected Init failure");
        // Null: Init succeeds. Otherwise Init fails after the native context exists and rolls it back like
        // ros2cs RollBackFailedInit: the rollback result decides whether the context stays owned.
        internal static NativeReleaseResult? InitRollback;

        internal static void Init()
        {
            if (shutdownPending)
                throw new InvalidOperationException("Native shutdown is still pending");
            terminalShutdownError = null;
            if (InitRollback is NativeReleaseResult rollback)
            {
                shutdownPending = rollback == NativeReleaseResult.RetryableFailure;
                terminalShutdownError = rollback == NativeReleaseResult.TerminalFailure ? TerminalError : null;
                if (rollback == NativeReleaseResult.Succeeded)
                    throw InitError;
                throw new AggregateException(InitError, shutdownPending ? RetryableError : TerminalError);
            }
            initialized = true;
        }

        internal static bool Ok() => initialized;
        internal static string GetRMWImplementation() => OnGetRmwImplementation();
        internal static INode CreateNode(string name)
        {
            var node = new NativeNode();
            OnNodeCreated?.Invoke(node);
            return node;
        }
        internal static void SpinOnce(System.Collections.Generic.List<INode> nodes, double timeout) { }

        internal static bool RemoveNode(INode node)
        {
            TryRemoveNode(node, out Exception error);
            if (error != null)
                throw error;
            return true;
        }

        internal static NativeReleaseResult TryRemoveNode(INode node, out Exception error)
        {
            RemoveNodeCalls++;
            NativeReleaseResult result = NodeOutcome(node);
            error = result == NativeReleaseResult.TerminalFailure ? NodeError : null;
            return result;
        }

        internal static void Shutdown()
        {
            TryShutdown(out Exception error);
            if (error != null)
                throw error;
        }

        internal static NativeReleaseResult TryShutdown(out Exception error)
        {
            ShutdownCalls++;
            error = terminalShutdownError;
            if (!initialized && !shutdownPending)
                return error == null ? NativeReleaseResult.AlreadyReleased : NativeReleaseResult.TerminalFailure;

            initialized = false;
            NativeReleaseResult result;
            try
            {
                OnShutdown();
                result = ShutdownOutcome();
                if (result == NativeReleaseResult.RetryableFailure)
                    error = RetryableError;
                if (result == NativeReleaseResult.TerminalFailure)
                    error = TerminalError;
            }
            catch (Exception exception)
            {
                error = exception;
                result = NativeReleaseResult.TerminalFailure;
            }

            shutdownPending = result == NativeReleaseResult.RetryableFailure;
            terminalShutdownError = result == NativeReleaseResult.TerminalFailure ? error : null;
            return result;
        }
    }
    internal static class Ros2ForUnityNativePluginBootstrap
    {
        internal static int ResetCalls;
        internal static void RegisterRuntimePluginDirectory() { }
        internal static void SealNativeLibraryRegistration() { }
        internal static void ResetNativeLibraryRegistration() => ResetCalls++;
    }

    internal enum LogLevel { ERROR, WARNING, INFO, DEBUG }

    internal static class Ros2csLogger
    {
        internal static LogLevel LogLevel { get; set; }
        internal static void setCallback(LogLevel level, Action<string> callback) { }
    }

    internal static class GlobalVariables
    {
        internal static string absolutePath { get; set; }
        internal static bool preloadLibrary { get; set; }
        internal static string preloadLibraryName { get; set; }
    }
}

namespace UnityEngine
{
#if TEST_UNITY_COMPONENT
    public class MonoBehaviour { }
    internal sealed class DefaultExecutionOrderAttribute(int order) : Attribute { }
    internal sealed class DisallowMultipleComponentAttribute : Attribute { }
#endif
    internal enum RuntimePlatform { LinuxEditor, LinuxPlayer, WindowsEditor, WindowsPlayer }

    internal static class Application
    {
        internal static RuntimePlatform platform => RuntimePlatform.LinuxEditor;
        internal static bool isEditor => true;
        internal static string dataPath { get; set; }
        internal static string streamingAssetsPath => dataPath;
        internal static void Quit(int exitCode) => throw new InvalidOperationException("Application quit: " + exitCode);
    }

    internal static class Debug
    {
        internal static Exception LastException;
        internal static void Log(string message) { }
        internal static void LogError(string message) { }
        internal static void LogWarning(string message) { }
        internal static void LogException(Exception exception) => LastException = exception;
    }
}

namespace UnityEditor
{
    internal enum PlayModeStateChange { ExitingPlayMode }

    internal static class EditorApplication
    {
        internal static bool isPlaying { get; set; }
        internal static event Action<PlayModeStateChange> playModeStateChanged;
        internal static event Action quitting { add { } remove { } }

        internal static void ExitPlayMode() => playModeStateChanged?.Invoke(PlayModeStateChange.ExitingPlayMode);
    }

    internal static class AssemblyReloadEvents
    {
        internal static event Action beforeAssemblyReload { add { } remove { } }
    }
}
