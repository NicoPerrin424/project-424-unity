using System;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn424.EditorTools
{
    public static class Perrinn424CollisionPenaltySetup
    {
        const string BasePath = "Assets/424 Setups/PERRINN 424 base.prefab";
        const string DashPath = "Assets/Features/Onboard Displays/Mini Dash Display.prefab";

        [MenuItem("PERRINN 424/Development/Car/Collisions/Configure penalty", priority = 184)]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before authoring the collision penalty.");
            var car = PrefabUtility.LoadPrefabContents(BasePath);
            try
            {
                var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
                if (penalty == null) penalty = car.AddComponent<Perrinn424CollisionPenalty>();
                penalty.bodyCollider = car.transform.Find("Collider").GetComponent<Collider>();
                if (penalty.bodyCollider == null) throw new InvalidOperationException("Approved body collider is missing.");
                penalty.limiter = .4f;
                PrefabUtility.SaveAsPrefabAsset(car, BasePath);
            }
            finally { PrefabUtility.UnloadPrefabContents(car); }

            ConfigureMiniDash();
            Perrinn424CollisionBoundarySetup.Validate();
            Perrinn424CadProductionValidator.Run();
            Debug.Log("424_COLLISION_PENALTY_SETUP_PASS");
        }

        public static void ConfigureMiniDash()
        {
            Perrinn424MiniDashSetup.ConfigureMiniDash();
        }
    }
}
