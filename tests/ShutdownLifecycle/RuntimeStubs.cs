using System;

namespace ROS2
{
    internal static class ROS2UnityComponent
    {
        internal static Func<bool> StopAll = () => true;
        internal static bool StopAllExecutorsForRosShutdown() => StopAll();
    }

    internal static class Ros2cs
    {
        private static bool initialized;
        internal static int ShutdownCalls;
        internal static Action OnShutdown = () => { };

        internal static void Init() => initialized = true;
        internal static bool Ok() => initialized;
        internal static string GetRMWImplementation() => "test";

        internal static void Shutdown()
        {
            ShutdownCalls++;
            if (!initialized)
            {
                return;
            }

            initialized = false;
            OnShutdown();
        }
    }

    internal static class Ros2ForUnityNativePluginBootstrap
    {
        internal static int ResetCalls;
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
        internal static event Action<PlayModeStateChange> playModeStateChanged { add { } remove { } }
        internal static event Action quitting { add { } remove { } }
    }
}
