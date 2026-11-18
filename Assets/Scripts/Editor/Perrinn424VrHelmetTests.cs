using System.Reflection;
using Cinemachine;
using EdyCommonTools;
using NUnit.Framework;
using Perrinn424.CameraSystem;
using UnityEngine;
using VehiclePhysics;

public class Perrinn424VrHelmetTests
{
    [Test]
    public void OnlyViewedHelmetIsHiddenAndPriorVisibilityIsRestored()
    {
        var host = new GameObject("Helmet test controller");
        host.SetActive(false);
        var rig = new GameObject("Inactive camera rig");
        rig.SetActive(false);
        var car = new GameObject("Viewed car");
        car.SetActive(false);
        var other = new GameObject("Other car");
        other.SetActive(false);
        try
        {
            car.AddComponent<Perrinn424CarController>();
            other.AddComponent<Perrinn424CarController>();
            var helmet = Helmet(car.transform);
            var otherHelmet = Helmet(other.transform);
            var vp = rig.AddComponent<VPCameraController>();
            rig.AddComponent<CinemachineBrain>();
            vp.target = car.transform;
            var camera = rig.AddComponent<Camera>();
            rig.AddComponent<CameraFovController>();
            var controller = host.AddComponent<CameraController>();
            controller.tvCameraSystem = rig.transform;
            controller.mainCamera = camera;
            Invoke(controller, "OnEnable");

            Invoke(controller, "SetHelmetVisibility", camera, false);
            Assert.That(helmet.forceRenderingOff, Is.False, "Desktop retains helmet");
            Invoke(controller, "SetHelmetVisibility", camera, true);
            Assert.That(helmet.forceRenderingOff, Is.True);
            Assert.That(otherHelmet.forceRenderingOff, Is.False);
            Invoke(controller, "AfterCameraRender", camera);
            Assert.That(helmet.forceRenderingOff, Is.False, "Render cleanup restores helmet");

            helmet.forceRenderingOff = true;
            Invoke(controller, "SetHelmetVisibility", camera, true);
            Invoke(controller, "AfterCameraRender", camera);
            Assert.That(helmet.forceRenderingOff, Is.True, "Preserve an existing suppression");
            helmet.forceRenderingOff = false;

            Invoke(controller, "SetHelmetVisibility", camera, true);
            Invoke(controller, "SetHelmetVisibility", camera, false);
            Assert.That(helmet.forceRenderingOff, Is.False, "Leaving VR restores helmet");
            vp.target = other.transform;
            Invoke(controller, "SetHelmetVisibility", camera, true);
            Assert.That(helmet.forceRenderingOff, Is.False);
            Assert.That(otherHelmet.forceRenderingOff, Is.True, "Follow camera target changes");
            Invoke(controller, "OnDisable");
            Assert.That(otherHelmet.forceRenderingOff, Is.False, "Disabling restores helmet");
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(rig);
            Object.DestroyImmediate(car);
            Object.DestroyImmediate(other);
        }
    }

    static Renderer Helmet(Transform car)
    {
        var meshes = new GameObject("Meshes");
        meshes.transform.SetParent(car, false);
        var helmet = new GameObject("424_Helmet");
        helmet.transform.SetParent(meshes.transform, false);
        return helmet.AddComponent<MeshRenderer>();
    }

    static void Invoke(CameraController controller, string method, params object[] args)
    {
        typeof(CameraController).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(controller, args);
    }
}
