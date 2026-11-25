using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424.CameraSystem;
using UnityEngine;
using VehiclePhysics.InputManagement;

public sealed class DesktopCockpitLookTests
{
    static readonly Type StateType = typeof(CameraController).Assembly.GetType("Perrinn424.CameraSystem.CockpitLookState");
    static object State() => Activator.CreateInstance(StateType, true);
    static void Step(object state, bool left, bool right, bool blocked = false, float seconds = .12f) =>
        StateType.GetMethod("Step").Invoke(state, new object[] { left, right, blocked, seconds });
    static float Yaw(object state) => (float)StateType.GetProperty("Yaw").GetValue(state);

    [Test]
    public void InputActionsUseIndependentStableNamesAndPreserveOtherActions()
    {
        foreach (string typeName in new[] { "Perrinn424.Perrinn424InputUser", "VehiclePhysics.UI.InputSetupDialog+InputSetupDialogUser" }) {
            var type = typeof(CameraController).Assembly.GetType(typeName);
            var user = (InputUser)Activator.CreateInstance(type, new object[] { "Cockpit look test" });
            var left = user.actions.Single(a => a.name == "LookLeft");
            var right = user.actions.Single(a => a.name == "LookRight");
            Assert.That(left, Is.Not.SameAs(right));
            Assert.That(user.actions.Any(a => a.name == "Steer"), Is.True);
            Assert.That(user.actions.Any(a => a.name == "Throttle"), Is.True);
            Assert.That(user.actions.Select(a=>a.name).Distinct().Count(), Is.EqualTo(user.actions.Count));
        }
    }

    sealed class HeldButton : InputBinding {
        public bool held;
        public override float Value() => held ? 1 : 0;
        public override int RawValue() => held ? 1 : 0;
        public override bool Pressed() => held;
        public override bool PressedThisFrame() => false;
        public override bool ReleasedThisFrame() => false;
    }

    [Test]
    public void CameraReadsTheExistingDriverActionsWithoutRegisteringAnotherUser()
    {
        var owner = new GameObject("Inactive look input test"); owner.SetActive(false);
        try {
            var input = owner.AddComponent<Perrinn424.Perrinn424Input>();
            Assert.That(input.CockpitLookLeftHeld, Is.False);
            var type = typeof(CameraController).Assembly.GetType("Perrinn424.Perrinn424InputUser");
            var user = (InputUser)Activator.CreateInstance(type,new object[]{"Look input test"});
            typeof(Perrinn424.Perrinn424Input).GetField("m_input",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(input,user);
            var press = new HeldButton { held=true };
            ((System.Collections.Generic.ICollection<InputBinding>)user.actions.Single(a=>a.name=="LookLeft").activeBindings).Add(press);
            Assert.That(input.CockpitLookLeftHeld, Is.True);
            Assert.That(input.CockpitLookRightHeld, Is.False);
            press.held=false; Assert.That(input.CockpitLookLeftHeld, Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(owner); }
    }

    [Test]
    public void CameraFindsTheExistingInputOnTheActualCarsChildAndClearsItOnTargetLoss()
    {
        var root=UnityEditor.PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
        var cameraObject=new GameObject("Child-input look camera",typeof(Camera));
        var type=typeof(CameraController).Assembly.GetType("Perrinn424.CameraSystem.DesktopCockpitLook");
        var look=Activator.CreateInstance(type,true);
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        try {
            var car=root.GetComponent<VehiclePhysics.VehicleBase>();
            var input=root.GetComponentInChildren<Perrinn424.Perrinn424Input>(true);
            Assert.That(input,Is.Not.Null);Assert.That(input.gameObject,Is.Not.SameAs(root),"The authored car keeps input on a child");
            var userType=typeof(CameraController).Assembly.GetType("Perrinn424.Perrinn424InputUser");
            var user=(InputUser)Activator.CreateInstance(userType,new object[]{input.inputUserName});
            typeof(Perrinn424.Perrinn424Input).GetField("m_input",flags).SetValue(input,user);
            var press=new HeldButton{held=true};
            ((System.Collections.Generic.ICollection<InputBinding>)user.actions.Single(a=>a.name=="LookLeft").activeBindings).Add(press);
            Assert.That(input.CockpitLookLeftHeld,Is.True);
            int usersBefore=InputManager.instance.users.Count;
            type.GetMethod("BeforeRender").Invoke(look,new object[]{cameraObject.GetComponent<Camera>(),car.centerOfMass,true});
            Assert.That(type.GetField("input",flags).GetValue(look),Is.SameAs(input),"The camera must resolve the input on the viewed car's child");
            Assert.That(InputManager.instance.users.Count,Is.EqualTo(usersBefore),"Use the already assigned driver actions");
            type.GetMethod("BeforeRender").Invoke(look,new object[]{cameraObject.GetComponent<Camera>(),null,false});
            Assert.That(type.GetField("input",flags).GetValue(look),Is.Null,"Leaving the car releases its input context");
        } finally {
            ((IDisposable)look).Dispose();UnityEngine.Object.DestroyImmediate(cameraObject);UnityEditor.PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [Test]
    public void HoldLooksBothWaysAndReleaseReturnsToCentreWithBoundedTransition()
    {
        var state = State(); Step(state, false, false);
        Step(state, true, false, seconds:.06f); Assert.That(Yaw(state), Is.EqualTo(-27.5f).Within(.001f));
        Step(state, true, false); Assert.That(Yaw(state), Is.EqualTo(-55));
        Step(state, false, false); Assert.That(Yaw(state), Is.Zero);
        Step(state, false, true); Assert.That(Yaw(state), Is.EqualTo(55));
        Step(state, true, true); Assert.That(Yaw(state), Is.Zero, "Opposed inputs centre the camera");
        Step(state, true, false, seconds:10); Assert.That(Yaw(state), Is.EqualTo(-55), "Long frame never overshoots");
    }

    [Test]
    public void ContextLossAndReassignmentDiscardHeldButtonsUntilRelease()
    {
        var state = State(); Step(state, true, false);
        Assert.That(Yaw(state), Is.Zero, "A button held on discovery must not turn the view");
        Step(state, false, false); Step(state, true, false);
        Assert.That(Yaw(state), Is.EqualTo(-55));
        Step(state, true, false, blocked:true); Assert.That(Yaw(state), Is.Zero);
        Step(state, true, false); Assert.That(Yaw(state), Is.Zero);
        Step(state, false, false); Step(state, false, true); Assert.That(Yaw(state), Is.EqualTo(55));
        StateType.GetMethod("Reset").Invoke(state, null);
        Step(state, false, true); Assert.That(Yaw(state), Is.Zero);
        Step(state, false, false); Step(state, false, true); Assert.That(Yaw(state), Is.EqualTo(55));
    }

    [Test]
    public void RenderCleanupRestoresTheExactBaseRotationAndDoesNotMoveTheEye()
    {
        var camera = new GameObject("Look render camera").AddComponent<Camera>();
        try {
            var type = typeof(CameraController).Assembly.GetType("Perrinn424.CameraSystem.DesktopCockpitLook");
            var look = Activator.CreateInstance(type, true);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var position = new Vector3(3,4,5); var rotation = Quaternion.Euler(4,25,2);
            camera.transform.SetPositionAndRotation(position, Quaternion.Euler(4,80,2));
            type.GetField("renderedCamera", flags).SetValue(look,camera);
            type.GetField("originalRotation", flags).SetValue(look,rotation);
            type.GetMethod("AfterRender").Invoke(look,new object[]{camera});
            Assert.That(Quaternion.Angle(camera.transform.rotation,rotation),Is.LessThan(.001));
            Assert.That(camera.transform.position,Is.EqualTo(position));
            ((IDisposable)look).Dispose();
        } finally { UnityEngine.Object.DestroyImmediate(camera.gameObject); }
    }
}
