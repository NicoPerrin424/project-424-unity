using System;
using System.IO;
using UnityEngine;
using VehiclePhysics.Timing;

public static class SpaTimingAuthoring
{
    [Serializable] public class Pose { public Vector3 position, forward; }
    [Serializable] public class Gate : Pose { public string name; public int sector; public float chainage; }
    [Serializable] public class Layout { public string source, note; public float officialLength, modelLength; public Gate[] gates; public Pose raceStart, spawn; }

    public static Layout Apply(LapTimer timer, Transform physics)
    {
        var layout = JsonUtility.FromJson<Layout>(File.ReadAllText(SetupSpaScene.Root + "circuit-layout.json"));
        if (layout == null || layout.gates == null || layout.gates.Length != 3 || layout.officialLength != 7004)
            throw new InvalidDataException("Missing Spa timing layout.");
        timer.sectors = 3; timer.minLapTime = 60; timer.startCounting = false;
        foreach (var gate in layout.gates)
        {
            var mark = new GameObject(gate.name);
            mark.transform.SetParent(timer.transform, false);
            // The detection plane is the entry face of the one-metre trigger.
            mark.transform.SetPositionAndRotation(gate.position + gate.forward * .5f + Vector3.up * 2,
                Quaternion.LookRotation(gate.forward));
            var box = mark.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(gate.sector == 0 ? 48 : 28, 8, 1);
            mark.AddComponent<LapSectorMark>().sector = gate.sector;
        }
        AddPose(timer.transform, "Race Start", layout.raceStart);
        AddPose(timer.transform, "Normal Spawn", layout.spawn);
        return layout;
    }

    static void AddPose(Transform parent, string name, Pose pose)
    {
        var marker = new GameObject(name).transform; marker.SetParent(parent, false);
        marker.SetPositionAndRotation(pose.position, Quaternion.LookRotation(pose.forward));
    }
}
