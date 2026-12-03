using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using ROS2;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public class TestPressureSensor : Sensor<sensor_msgs.msg.FluidPressure>
{
    public readonly List<sensor_msgs.msg.FluidPressure> Acquired = new List<sensor_msgs.msg.FluidPressure>();
    public int DisableHookCalls;
    public int DestroyHookCalls;

    protected override bool HasNewData()
    {
        return true;
    }

    protected override sensor_msgs.msg.FluidPressure AcquireValue()
    {
        var reading = new sensor_msgs.msg.FluidPressure();
        lock (Acquired)
        {
            Acquired.Add(reading);
        }
        return reading;
    }

    protected override void OnSensorDisable()
    {
        DisableHookCalls++;
    }

    protected override void OnSensorDestroy()
    {
        DestroyHookCalls++;
    }
}

public class LifecyclePlayModeTests
{
    private const float TimeoutSeconds = 5.0f;
    private GameObject rosObject;
    private ROS2UnityComponent ros2Unity;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        Time.timeScale = 1.0f;
        rosObject = new GameObject("ros2");
        ros2Unity = rosObject.AddComponent<ROS2UnityComponent>();
        yield return null;
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Time.timeScale = 1.0f;
        if (rosObject != null)
        {
            Object.Destroy(rosObject);
        }
        yield return null;
    }

    [UnityTest]
    public IEnumerator ExecutorRunsWhenTimeScaleIsZero()
    {
        // FixedUpdate never runs at timeScale 0, so the component must start its executor from Update.
        Time.timeScale = 0.0f;
        var pausedObject = new GameObject("ros2_paused");
        pausedObject.transform.SetParent(rosObject.transform);
        var pausedRos2Unity = pausedObject.AddComponent<ROS2UnityComponent>();
        pausedRos2Unity.CreateNode("r2fu_test_timescale");
        int calls = 0;
        pausedRos2Unity.RegisterExecutable(() => Interlocked.Increment(ref calls));

        yield return WaitUntil(() => Volatile.Read(ref calls) > 0);

        Assert.That(Volatile.Read(ref calls), Is.GreaterThan(0), "executor did not run at timeScale 0");
    }

    [UnityTest]
    public IEnumerator DeferredNodeReleaseRunsWhenTimeScaleIsZero()
    {
        Time.timeScale = 0.0f;
        var pausedObject = new GameObject("ros2_paused_node_release");
        pausedObject.transform.SetParent(rosObject.transform);
        var pausedRos2Unity = pausedObject.AddComponent<ROS2UnityComponent>();
        ROS2Node node = pausedRos2Unity.CreateNode("r2fu_test_timescale_release");
        var actionEntered = new ManualResetEventSlim();
        var releaseAction = new ManualResetEventSlim();
        int calls = 0;
        pausedRos2Unity.RegisterExecutable(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                actionEntered.Set();
                releaseAction.Wait();
            }
        });

        try
        {
            yield return WaitUntil(() => actionEntered.IsSet);
            Assert.That(actionEntered.IsSet, Is.True, "executor action did not run at timeScale 0");
            // The in-flight snapshot contains the node, so TryRemoveNode only queues the release.
            Assert.That(pausedRos2Unity.TryRemoveNode(node), Is.True);
            Assert.That(IsDisposed(node), Is.False, "node was released synchronously, not deferred");
            // Update() completes the queued release at timeScale 0. The spin gate is free while actions run, so it
            // does not wait for the blocked action.
            yield return WaitUntil(() => IsReleasedSuccessfully(node));
            Assert.That(IsReleasedSuccessfully(node), Is.True, "deferred node release did not complete at timeScale 0");
        }
        finally
        {
            releaseAction.Set();
        }

        // The released node is still in the finishing snapshot; the executor must keep running after it.
        yield return WaitUntil(() => Volatile.Read(ref calls) > 2);
        Assert.That(Volatile.Read(ref calls), Is.GreaterThan(2), "executor stopped after the deferred node release");
    }

    [UnityTest]
    public IEnumerator InternalPubSubRoundTripsUtf8()
    {
        ROS2Node node = ros2Unity.CreateNode("r2fu_test_utf8");
        string expected = "汉字-こんにちは-🚀";
        object receivedMutex = new object();
        string received = null;
        node.CreateSubscription<std_msgs.msg.String>(
            "r2fu_test/utf8", message =>
            {
                lock (receivedMutex)
                {
                    received = message.Data;
                }
            });
        var publisher = node.CreatePublisher<std_msgs.msg.String>("r2fu_test/utf8");

        float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            using (var message = new std_msgs.msg.String { Data = expected })
            {
                publisher.Publish(message);
            }
            yield return null;
            lock (receivedMutex)
            {
                if (received != null)
                {
                    break;
                }
            }
        }

        lock (receivedMutex)
        {
            Assert.That(received, Is.EqualTo(expected));
        }
    }

    [UnityTest]
    public IEnumerator SensorPublishesAfterCreatingParticipants()
    {
        ROS2Node node = ros2Unity.CreateNode("r2fu_test_sensor_pub");
        int received = 0;
        using (var qos = new QualityOfServiceProfile(QosPresetProfile.SENSOR_DATA))
        {
            node.CreateSubscription<sensor_msgs.msg.FluidPressure>(
                "r2fu_test/pressure", _ => Interlocked.Increment(ref received), qos);
        }
        TestPressureSensor sensor = CreateSensor();

        sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test");

        Assert.That(sensor.publishing, Is.True);
        yield return WaitUntil(() => Volatile.Read(ref received) > 0);
        Assert.That(Volatile.Read(ref received), Is.GreaterThan(0), "no sensor message received");
    }

    [UnityTest]
    public IEnumerator SensorRejectsSecondCreateAndAllowsCreateAfterDisable()
    {
        ROS2Node node = ros2Unity.CreateNode("r2fu_test_sensor_owner");
        TestPressureSensor sensor = CreateSensor();
        sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test");
        IPublisherBase firstPublisher = CurrentPublisher(sensor);
        Assert.That(firstPublisher, Is.Not.Null);

        Assert.Throws<InvalidOperationException>(() => sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test"));

        sensor.enabled = false;
        yield return WaitUntil(() => firstPublisher.IsDisposed);
        Assert.That(firstPublisher.IsDisposed, Is.True, "publisher was not removed from the node");
        Assert.That(sensor.DisableHookCalls, Is.EqualTo(1));

        sensor.enabled = true;
        sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test");
        Assert.That(CurrentPublisher(sensor), Is.Not.Null.And.Not.SameAs(firstPublisher));
    }

    [UnityTest]
    public IEnumerator SensorDisposesEveryReading()
    {
        ROS2Node node = ros2Unity.CreateNode("r2fu_test_sensor_dispose");
        TestPressureSensor sensor = CreateSensor();
        sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test");

        for (int frame = 0; frame < 30; frame++)
        {
            yield return null;
        }

        Object.Destroy(sensor.gameObject);
        yield return null;
        yield return WaitUntil(() => AllDisposed(sensor));

        Assert.That(sensor.Acquired.Count, Is.GreaterThan(1));
        Assert.That(AllDisposed(sensor), Is.True, "undisposed readings remain");
        Assert.That(sensor.DestroyHookCalls, Is.EqualTo(1));
    }

    [UnityTest]
    public IEnumerator SensorKeepsInFlightReadingAliveUntilPublishReturns()
    {
        ROS2Node node = ros2Unity.CreateNode("r2fu_test_sensor_inflight");
        TestPressureSensor sensor = CreateSensor();
        sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test");
        IPublisherBase publisher = CurrentPublisher(sensor);
        object publisherMutex = typeof(Publisher<sensor_msgs.msg.FluidPressure>)
            .GetField("mutex", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(publisher);
        Monitor.Enter(publisherMutex);
        try
        {
            yield return WaitUntil(() => ActivePublishCalls(sensor) > 0);
            Assert.That(ActivePublishCalls(sensor), Is.GreaterThan(0), "publish did not enter the blocked call");
            sensor.enabled = false;
            yield return null;
            Assert.That(publisher.IsDisposed, Is.False, "publisher was disposed while Publish was blocked");
            Assert.That(HasUndisposedReading(sensor), Is.True, "in-flight reading was disposed too early");
        }
        finally
        {
            Monitor.Exit(publisherMutex);
        }

        yield return WaitUntil(() => publisher.IsDisposed && AllDisposed(sensor));
        Assert.That(publisher.IsDisposed, Is.True, "publisher was not disposed after Publish returned");
        Assert.That(AllDisposed(sensor), Is.True, "reading remained undisposed after Publish returned");
    }

    [UnityTest]
    public IEnumerator SensorPublisherRemovalCompletesAfterDisableWithBusySpinGate()
    {
        yield return AssertPublisherRemovedAfterSpinGateRelease(sensor => sensor.enabled = false);
    }

    [UnityTest]
    public IEnumerator SensorPublisherRemovalCompletesAfterDestroyWithBusySpinGate()
    {
        yield return AssertPublisherRemovedAfterSpinGateRelease(sensor => Object.Destroy(sensor.gameObject));
    }

    [UnityTest]
    public IEnumerator SensorPublisherRemovalCompletesWhenComponentIsAlsoDisabled()
    {
        // Deactivating the shared parent disables the sensor and ROS2UnityComponent, so neither gets Update().
        yield return AssertPublisherRemovedAfterSpinGateRelease(sensor => rosObject.SetActive(false));
    }

    // Holds the node's spin gate on another thread, so RemovePublisher times out while the sensor releases its
    // participants. The released sensor gets no Update(), so only ROS2UnityComponent can finish the removal.
    private IEnumerator AssertPublisherRemovedAfterSpinGateRelease(Action<TestPressureSensor> releaseSensor)
    {
        ROS2Node node = ros2Unity.CreateNode("r2fu_test_sensor_gate");
        TestPressureSensor sensor = CreateSensor();
        sensor.CreateROSParticipants(ros2Unity, node, "r2fu_test");
        IPublisherBase publisher = CurrentPublisher(sensor);
        object spinGate = typeof(ROS2Node).GetField("spinGate", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(node);
        Assert.That(spinGate, Is.Not.Null, "node has no spin gate");

        var gateHeld = new ManualResetEventSlim();
        var gateRelease = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            lock (spinGate)
            {
                gateHeld.Set();
                gateRelease.Wait();
            }
        });
        holder.Start();
        try
        {
            Assert.That(gateHeld.Wait(TimeSpan.FromSeconds(TimeoutSeconds)), Is.True, "could not take the spin gate");
            releaseSensor(sensor);
            yield return null;
            yield return null;
            Assert.That(publisher.IsDisposed, Is.False, "publisher was removed while the spin gate was held");
        }
        finally
        {
            gateRelease.Set();
            holder.Join();
        }

        yield return WaitUntil(() => publisher.IsDisposed);
        Assert.That(publisher.IsDisposed, Is.True, "publisher was not removed after the spin gate was released");
    }

    private TestPressureSensor CreateSensor()
    {
        var sensorObject = new GameObject("sensor");
        sensorObject.transform.SetParent(rosObject.transform);
        var sensor = sensorObject.AddComponent<TestPressureSensor>();
        sensor.topicName = "pressure";
        return sensor;
    }

    private static bool AllDisposed(TestPressureSensor sensor)
    {
        lock (sensor.Acquired)
        {
            foreach (var reading in sensor.Acquired)
            {
                if (!reading.IsDisposed)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool HasUndisposedReading(TestPressureSensor sensor)
    {
        lock (sensor.Acquired)
        {
            foreach (var reading in sensor.Acquired)
            {
                if (!reading.IsDisposed)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static int ActivePublishCalls(TestPressureSensor sensor)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type sensorType = typeof(Sensor<sensor_msgs.msg.FluidPressure>);
        FieldInfo mutexField = sensorType.GetField("readingsMutex", flags);
        FieldInfo ownershipField = sensorType.GetField("publisherOwnership", flags);
        if (mutexField == null || ownershipField == null)
        {
            return -1;
        }
        object readingsMutex = mutexField.GetValue(sensor);
        lock (readingsMutex)
        {
            object ownership = ownershipField.GetValue(sensor);
            if (ownership == null)
            {
                return 0;
            }
            return (int)ownership.GetType().GetProperty("ActiveCalls", flags).GetValue(ownership);
        }
    }

    private static bool IsDisposed(ROS2Node node)
    {
        return GetNodeFlag(node, "IsDisposed");
    }

    private static bool IsReleasedSuccessfully(ROS2Node node)
    {
        return GetNodeFlag(node, "IsReleasedSuccessfully");
    }

    private static bool GetNodeFlag(ROS2Node node, string name)
    {
        PropertyInfo property = typeof(ROS2Node).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(property, Is.Not.Null, "ROS2Node has no " + name + " property");
        return (bool)property.GetValue(node);
    }

    // Reads the sensor's live publisher from either field layout: publisherOwnership (Plan30 B2) or publisher (before B2).
    private static IPublisherBase CurrentPublisher(TestPressureSensor sensor)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type sensorType = typeof(Sensor<sensor_msgs.msg.FluidPressure>);
        FieldInfo ownershipField = sensorType.GetField("publisherOwnership", flags);
        if (ownershipField != null)
        {
            object ownership = ownershipField.GetValue(sensor);
            return ownership == null
                ? null
                : (IPublisherBase)ownership.GetType().GetProperty("Publisher", flags).GetValue(ownership);
        }

        FieldInfo publisherField = sensorType.GetField("publisher", flags);
        Assert.That(publisherField, Is.Not.Null, "Sensor<T> has neither publisherOwnership nor publisher");
        return (IPublisherBase)publisherField.GetValue(sensor);
    }

    private static IEnumerator WaitUntil(Func<bool> condition)
    {
        float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
        while (!condition() && Time.realtimeSinceStartup < deadline)
        {
            yield return null;
        }
    }
}
