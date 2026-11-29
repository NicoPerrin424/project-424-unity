#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Perrinn424;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Editor driving has no native recording handoff. Derive the same competition identity locally.
    internal static class Drive424ReplayEditorReference
    {
        [Serializable] sealed class Definitions { public Drive424Competition[] circuits; }
        internal static string Identity(Perrinn424CarController car)
        {
            if (!car) return null;
            string track;
            switch (car.gameObject.scene.name) {
                case "424 Nordschleife Scene": track = "nordschleife"; break;
                case "424 Silverstone Scene": track = "silverstone"; break;
                case "424 Le Mans Scene": track = "le-mans"; break;
                case "424 Spa Scene": track = "spa-francorchamps"; break;
                default: return null;
            }
            try {
                var definitions = JsonUtility.FromJson<Definitions>(File.ReadAllText("Assets/Features/Drive424 Content/competition-definitions.json"));
                var definition = definitions.circuits.Single(value => value.trackId == track);
                var setup = new Drive424OfficialSetup { runtimeSetup = new Perrinn424RuntimeSetup.Setup(), reverseGearLimiter = car.reverseGearLimiter };
                if (!Perrinn424RuntimeSetup.CaptureSetup(car, setup.runtimeSetup)) return null;
                definition.setupJson = JsonUtility.ToJson(setup);
                definition.setupFingerprint = Drive424Competition.Hash(definition.setupJson);
                definition.id = definition.Identity(); definition.Validate();
                return definition.id;
            } catch (Exception error) when (error is IOException || error is InvalidOperationException || error is ArgumentException) { return null; }
        }
    }
}
#endif
