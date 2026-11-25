using UnityEngine;
using Perrinn424.CameraSystem;
using Cinemachine;
namespace Perrinn.Drive424
{
    // Apply replay presentation after Cinemachine, including while playback is paused.
    [DefaultExecutionOrder(10000)]
    public sealed class Drive424ReplayCameraOutput : MonoBehaviour
    {
        public CameraController Controller;
        public Transform Followed;
        CinemachineBrain brain;
        bool ignoreTime;
        CinemachineBrain.UpdateMethod updateMethod;
        Transform mirror;
        Vector3 mirrorPosition,mirrorOffset;
        Quaternion mirrorRotation,mirrorRelative;
        public void Bind(CameraController controller,Transform source)
        {
            Controller=controller;brain=controller.tvCameraSystem.GetComponent<CinemachineBrain>();
            if(brain){ignoreTime=brain.m_IgnoreTimeScale;updateMethod=brain.m_UpdateMethod;brain.m_IgnoreTimeScale=true;brain.m_UpdateMethod=CinemachineBrain.UpdateMethod.LateUpdate;}
            foreach(var candidate in source.GetComponentsInChildren<Camera>(true)) {
                if(!candidate.targetTexture || !candidate.GetComponent<Perrinn424.CameraSystem.RearViewMirror>())continue;
                mirror=candidate.transform;mirrorPosition=mirror.position;mirrorRotation=mirror.rotation;
                mirrorOffset=source.InverseTransformPoint(mirror.position);mirrorRelative=Quaternion.Inverse(source.rotation)*mirror.rotation;break;
            }
        }
        void LateUpdate()
        {
            if(!Followed || !Controller)return;
            if(mirror)mirror.SetPositionAndRotation(Followed.TransformPoint(mirrorOffset),Followed.rotation*mirrorRelative);
            if(Controller.CurrentMode!=CameraController.Mode.Tv)return;
            var output=Controller.mainCamera;
            float distance=Vector3.Distance(output.transform.position,Followed.position);
            // Frame the selected car rather than inheriting a distant fixed lens.
            output.fieldOfView=Mathf.Clamp(2*Mathf.Atan2(6,Mathf.Max(1,distance))*Mathf.Rad2Deg,3,60);
        }
        void OnDestroy()
        {
            if(brain){brain.m_IgnoreTimeScale=ignoreTime;brain.m_UpdateMethod=updateMethod;}
            if(mirror)mirror.SetPositionAndRotation(mirrorPosition,mirrorRotation);
        }
    }
}
