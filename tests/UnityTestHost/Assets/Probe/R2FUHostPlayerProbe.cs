using System;
using ROS2;
using UnityEngine;

// Player probe built by Editor/R2FUHostPlayerBuilder. It logs the same markers as the release repo's
// Player acceptance probe (Scripts/smoke/smoke_r2fu_windows_player.py) and adds a UTF-8 round trip.
public sealed class R2FUHostPlayerProbe : MonoBehaviour
{
    private const string Payload = "r2fu-host-probe-汉字-こんにちは-🚀";
    private const float TimeoutSeconds = 60.0f;
    private ROS2UnityComponent ros2Unity;
    private ROS2Node node;
    private IPublisher<std_msgs.msg.String> publisher;
    private readonly object receivedMutex = new object();
    private string received;
    private bool lifecyclePass;
    private float quitAt;
    private float nextPublishTime;

    private void Start()
    {
        Debug.Log("R2FU_UNITY_PLAYER_RUN_PASS");
        quitAt = Time.realtimeSinceStartup + TimeoutSeconds;
        // Runs before any ROS2UnityComponent exists, so each DestroyNow releases the last context reference.
        lifecyclePass = RunSameProcessLifecycleProbe();
        if (lifecyclePass)
        {
            Debug.Log("R2FU_SAME_PROCESS_INIT_SHUTDOWN_INIT_PASS");
        }
        ros2Unity = gameObject.AddComponent<ROS2UnityComponent>();
    }

    private void Update()
    {
        try
        {
            if (node == null && ros2Unity.Ok())
            {
                // An absolute topic name also checks that string arguments reach rcl intact.
                string topic = "/r2fu_host_probe_" + Guid.NewGuid().ToString("N");
                Debug.Log("R2FU_HOST_PROBE_TOPIC " + topic);
                node = ros2Unity.CreateNode("r2fu_host_probe");
                node.CreateSubscription<std_msgs.msg.String>(topic, message =>
                {
                    lock (receivedMutex)
                    {
                        received = message.Data;
                    }
                });
                publisher = node.CreatePublisher<std_msgs.msg.String>(topic);
            }

            if (publisher != null && Time.realtimeSinceStartup >= nextPublishTime)
            {
                using (var message = new std_msgs.msg.String { Data = Payload })
                {
                    publisher.Publish(message);
                }
                nextPublishTime = Time.realtimeSinceStartup + 0.2f;
            }

            string data;
            lock (receivedMutex)
            {
                data = received;
            }
            if (data != null)
            {
                Debug.Log("R2FU_INTERNAL_PUBSUB_PASS");
                if (data == Payload)
                {
                    Debug.Log("R2FU_UTF8_ROUNDTRIP_PASS");
                }
                else
                {
                    Debug.LogError("UTF-8 round trip mismatch: " + data);
                }
                Application.Quit(lifecyclePass && data == Payload ? 0 : 2);
                enabled = false;
            }
            else if (Time.realtimeSinceStartup >= quitAt)
            {
                Debug.LogError("No message received before the timeout");
                Application.Quit(2);
                enabled = false;
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Application.Quit(3);
            enabled = false;
        }
    }

    // Init, Shutdown, Init, Shutdown in one process. Each shutdown must report Succeeded: a context that is still
    // referenced elsewhere is not shut down and keeps reporting AlreadyReleased.
    private static bool RunSameProcessLifecycleProbe()
    {
        return InitAndShutdown("first") && InitAndShutdown("second");
    }

    private static bool InitAndShutdown(string label)
    {
        var core = new ROS2UnityCore();
        bool ok = core.Ok();
        core.DestroyNow();
        float deadline = Time.realtimeSinceStartup + 5.0f;
        while (ROS2UnityCore.LastContextShutdownResult == NativeReleaseResult.RetryableFailure
               && Time.realtimeSinceStartup < deadline)
        {
            System.Threading.Thread.Sleep(10);
        }
        NativeReleaseResult shutdown = ROS2UnityCore.LastContextShutdownResult;
        Debug.Log("R2FU_HOST_PROBE_LIFECYCLE " + label + " init=" + ok + " shutdown=" + shutdown);
        return ok && shutdown == NativeReleaseResult.Succeeded;
    }
}
