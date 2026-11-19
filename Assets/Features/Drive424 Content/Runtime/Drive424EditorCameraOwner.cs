#if UNITY_EDITOR
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Viewing a remote car never transfers the local driving menu/session owner.
    public sealed class Drive424EditorCameraOwner : MonoBehaviour
    {
        public VehicleBase Owner;
        public static VehicleBase Resolve(Camera camera) => camera
            ? camera.GetComponent<Drive424EditorCameraOwner>()?.Owner : null;
    }
}
#endif
