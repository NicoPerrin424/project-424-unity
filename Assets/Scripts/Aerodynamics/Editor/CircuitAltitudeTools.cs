using System;
using System.IO;
using System.Linq;
using Perrinn424.AerodynamicsSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Perrinn424.EditorTools
{
    // Authoring only: runtime density and telemetry use the saved scene converter.
    public static class CircuitAltitudeTools
    {
        public const string DataPath = "Assets/Scripts/Aerodynamics/circuit-altitudes.json";
        [Serializable] public class Calibration
        {
            public string id, scene, source, note;
            public float altitudeReference, unityReference, beforeOffset;
            public Vector3 line;
        }
        [Serializable] class Data { public Calibration[] tracks; }
        public static Calibration[] Read()
        {
            var data = JsonUtility.FromJson<Data>(File.ReadAllText(DataPath));
            if (data?.tracks == null || data.tracks.Length != 5 || data.tracks.Select(t => t.id).Distinct().Count() != 5)
                throw new InvalidDataException("Expected five circuit altitude calibrations.");
            return data.tracks;
        }
        public static void Apply(Perrinn424Aerodynamics aero, string id)
        {
            if (!aero) throw new ArgumentNullException(nameof(aero));
            var entry = Read().Single(t => t.id == id);
            aero.altitudeConverter = new AltitudeConverter(entry.altitudeReference, entry.unityReference);
            EditorUtility.SetDirty(aero);
            PrefabUtility.RecordPrefabInstancePropertyModifications(aero);
        }
        [MenuItem("PERRINN 424/Circuits/Apply altitude calibration to current scene")]
        public static void ApplyCurrentScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var entry = Read().Single(t => t.scene == scene.name);
            var aero = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Perrinn424Aerodynamics>(true)).Single();
            Apply(aero, entry.id);
            if (!EditorApplication.isPlaying) EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}
