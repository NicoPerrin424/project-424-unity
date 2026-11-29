using System;
using System.IO;
using System.Linq;
using Perrinn424.AerodynamicsSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Perrinn424.EditorTools
{
    public static class CircuitAltitudeReport
    {
        [Serializable] class Row
        {
            public string track, location, source, note;
            public float worldY, before, after, beforeDensity, afterDensity;
        }
        [Serializable] class Report { public string checkedOn = "2026-11-29", reference = "Road surface, metres above sea level. Game telemetry uses centre of mass above this surface. Standard atmosphere, delta ISA 0."; public Row[] rows; }
        // Run in the disposable audit copy; opening scenes does not save them.
        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run this review in a disposable batch-mode project.");
            var rows = new System.Collections.Generic.List<Row>();
            foreach (var entry in CircuitAltitudeTools.Read())
            {
                EditorSceneManager.OpenScene("Assets/Scenes/" + entry.scene + ".unity");
                Physics.SyncTransforms();
                var aero = Object.FindObjectOfType<Perrinn424Aerodynamics>();
                string prefix = entry.id == "silverstone" ? "PH_TRACK_" : entry.id == "le-mans" ? "01ASPH" : entry.id == "goodwood" ? "GunnarRoad" : entry.id == "spa-francorchamps" ? "1ROAD_" : "ROAD_PHYSICS_";
                Add(entry.line, entry.id == "goodwood" ? "Start" : "Control / finish");
                if (entry.id == "goodwood") Add(Object.FindObjectOfType<Perrinn424.GoodwoodRun>().gates[3].position, "Finish");
                void Add(Vector3 point, string location)
                {
                    var hits = Physics.RaycastAll(point + Vector3.up * 15, Vector3.down, 30, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        .Where(h => !h.collider.attachedRigidbody && h.collider.name.StartsWith(prefix) && h.normal.y > .7f).OrderBy(h => h.distance).ToArray();
                    if (hits.Length == 0) throw new InvalidDataException(entry.id + " road surface not found.");
                    float y = hits[0].point.y, before = y + entry.beforeOffset, after = aero.altitudeConverter.ToAltitude(y);
                    rows.Add(new Row { track = entry.id, location = location, worldY = y, before = before, after = after,
                        beforeDensity = (float)new Atmosphere().UpdateAtmosphere(before, 0), afterDensity = (float)new Atmosphere().UpdateAtmosphere(after, 0), source = entry.source, note = entry.note });
                }
            }
            string path = Environment.GetEnvironmentVariable("ALTITUDE_REPORT_PATH") ?? "Private/AltitudeReview/altitude-comparison.json";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(new Report { rows = rows.ToArray() }, true));
        }
    }
}
