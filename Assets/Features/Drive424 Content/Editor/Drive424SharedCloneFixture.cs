#if UNITY_EDITOR
using Perrinn.Drive424;
using UnityEngine;

// Test setup only: instantiate the real production class, then remove its peer
// snapshot so aero/contact tests retain their explicitly unconnected conditions.
public static class Drive424SharedCloneFixture
{
    public static Drive424PairClone Create(Perrinn424CarController source)
    {
        using var echo = Drive424LiveConnection.CreateEditorEcho();
        var body = source.GetComponent<Rigidbody>(); double now = Drive424PairClient.Now;
        echo.AcceptEditorEcho(new Drive424PairProtocol.State { sequence = 1, sentAt = now,
            sourceTime = Time.fixedTimeAsDouble, simulationRate = 1, timed = true, slot = 1,
            position = body.position, rotation = body.rotation, velocity = body.velocity }, now);
        return new Drive424PairClone(source, echo.Peer(1));
    }
}
#endif
