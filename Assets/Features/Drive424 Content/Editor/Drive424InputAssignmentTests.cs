using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using InputAction=VehiclePhysics.InputManagement.InputAction;
using VersionCompatibility;
using Object=UnityEngine.Object;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424InputAssignmentTests
    {
        #if ENABLE_INPUT_SYSTEM
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit,Size=4)]
        public struct UiControllerState : UnityEngine.InputSystem.LowLevel.IInputStateTypeInfo {
            public UnityEngine.InputSystem.Utilities.FourCC format=>new UnityEngine.InputSystem.Utilities.FourCC('U','I','C','P');
            [System.Runtime.InteropServices.FieldOffset(0)]
            [UnityEngine.InputSystem.Layouts.InputControl(name="select",layout="Button",bit=0)] public uint buttons;
        }
        [UnityEngine.InputSystem.Layouts.InputControlLayout(stateType=typeof(UiControllerState),displayName="Assignment UI Controller")]
        public class AssignmentUiController : UnityEngine.InputSystem.InputDevice {}
        #endif
        InputMapping saved;readonly List<InputUser> users=new List<InputUser>();
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static object Field(object value,string name)=>value.GetType().GetField(name,Flags).GetValue(value);
        static object Call(object value,string name,params object[] args)=>value.GetType().GetMethod(name,Flags).Invoke(value,args);
        static DeviceDefinition Wheel(string id)=>new DeviceDefinition{name="Test wheel",product="Test wheel",instance=id};
        static ControlDefinition Button(int id)=>new ControlDefinition{type=ControlType.Binary,id0=id,name="Button "+id};
        [SetUp] public void Before(){saved=InputManager.instance.customizableMapping;InputManager.instance.customizableMapping=new InputMapping();}
        [TearDown] public void After(){foreach(var user in users)InputManager.instance.UnregisterUser(user);users.Clear();InputManager.instance.customizableMapping=saved;InputManager.instance.ResetAllMappings();
            UnityInput.keyDownSuppressed=false;typeof(UnityInput).GetField("m_suppressedThroughFrame",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,-1);}
        InputUser User(string name,string action) {
            var type=typeof(Perrinn424Input).Assembly.GetType("Perrinn424.Perrinn424InputUser");
            var user=(InputUser)Activator.CreateInstance(type,new object[]{name});
            Assert.That(user.actions.Any(a=>a.name==action),Is.True);
            InputManager.instance.RegisterUser(user);users.Add(user);return user;
        }
        static InputAction Action(InputUser user,string name)=>user.actions.Single(a=>a.name==name);
        [Test] public void ConflictsCoverOtherUsersSavedDisconnectedControlsAndBothHalvesOfDualButtons() {
            var user=User("Other car","GearShiftUp");InputManager.instance.CreateBinding(Action(user,"GearShiftUp"),Wheel("one"),Button(4));
            var conflicts=new Drive424InputBindings();
            Assert.That(conflicts.Conflict("Perrinn424.Setup_brake_Increase",Wheel("one"),Button(4)),Does.Contain("Gear Shift Up"));
            Assert.That(conflicts.Conflict("Other car.GearShiftUp",Wheel("one"),Button(4)),Is.Null);
            Assert.That(conflicts.Conflict("Perrinn424.Setup_brake_Increase",Wheel("two"),Button(4)),Is.Null);
            var map=new InputMapping();map.FromUser(user);InputManager.instance.customizableMapping=map;InputManager.instance.UnregisterUser(user);users.Remove(user);
            Assert.That(conflicts.Conflict("Perrinn424.Setup_brake_Increase",Wheel("one"),Button(4)),Does.Contain("Gear Shift Up"));
            Assert.That(Drive424InputBindings.Overlaps(new ControlDefinition{type=ControlType.Binary,id0=1,id1=4,dualBinary=true},Button(4)),Is.True);
            Assert.That(Drive424InputBindings.Overlaps(Button(3),Button(4)),Is.False);
        }
        [Test] public void StoreKeepsUnrelatedAndDisconnectedMappingsWhenOneSetupActionChanges() {
            var other=User("Other","GearShiftUp");InputManager.instance.CreateBinding(Action(other,"GearShiftUp"),Wheel("offline"),Button(9));
            var map=new InputMapping();map.FromUser(other);InputManager.instance.customizableMapping=map;
            var user=User("Perrinn424","Setup_brake_Increase");InputManager.instance.CreateBinding(Action(user,"Setup_brake_Increase"),Wheel("one"),Button(4));
            Drive424InputBindings.Store(user.name,Action(user,"Setup_brake_Increase"));
            Assert.That(InputManager.instance.customizableMapping.bindings.Select(b=>b.action),Is.EquivalentTo(new[]{"Other.GearShiftUp","Perrinn424.Setup_brake_Increase"}));
            InputManager.instance.ClearActionBindings(Action(user,"Setup_brake_Increase"));Drive424InputBindings.Store(user.name,Action(user,"Setup_brake_Increase"));
            Assert.That(InputManager.instance.customizableMapping.bindings.Select(b=>b.action),Is.EquivalentTo(new[]{"Other.GearShiftUp"}));
        }
        [TestCase(false)] [TestCase(true)] public void SetupPageAssignsClearsShowsBadgesAndBlocksConflictsWithoutChangingValues(bool vr) {
            var root=PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
            var host=new GameObject("Assignment canvas",typeof(RectTransform),typeof(Canvas));
            var owner=new GameObject("Assignment settings");owner.SetActive(false);
            var handler=owner.AddComponent<InputSetupHandler>();handler.fileName=Path.Combine(Path.GetTempPath(),"drive424-assignment-"+Guid.NewGuid().ToString("N")+".json");
            Material material=vr?new Material(Resources.Load<Shader>("VRRecenterGuide")):null;object assignments=null;
            try {
                owner.SetActive(true);var car=root.GetComponent<Perrinn424CarController>();
                var user=User(car.GetComponentInChildren<Perrinn424Input>(true).inputUserName,"Setup_tcSlipTarget_Increase");
                var assembly=typeof(Drive424CarSetupModel).Assembly;
                var style=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.DrivingMenuStyle"),new object[]{material,1f});
                var view=Activator.CreateInstance(assembly.GetType("Perrinn424.UI.CarSetupView"),new object[]{style,host.transform,(UnityEngine.Events.UnityAction)(()=>{}),material});
                var model=(Drive424CarSetupModel)Field(view,"model");Assert.That(model.Load(car),Is.True);
                assignments=Field(view,"assignments");Call(assignments,"Bind",car);
                assignments.GetType().GetField("handler",Flags).SetValue(assignments,handler);
                var panel=(RectTransform)Field(view,"Root");panel.gameObject.SetActive(true);Call(view,"Build","driving");
                ((Button)Field(view,"assign")).onClick.Invoke();Assert.That((bool)assignments.GetType().GetProperty("Mode").GetValue(assignments),Is.True);
                var target=panel.GetComponentsInChildren<Button>().Single(b=>b.name=="Increase Acceleration slip target");
                target.onClick.Invoke();Assert.That(Drive424InputBindings.Capturing,Is.True);
                var dialog=(ButtonDetectDialog)Field(assignments,"dialog");
                Assert.That(view.GetType().GetProperty("Page").GetValue(view),Is.EqualTo(dialog.transform));
                dialog.device=Wheel("new");dialog.control=Button(17);
                typeof(ButtonDetectDialog).GetField("m_detected",Flags).SetValue(dialog,true);dialog.ValidateDetected();
                Assert.That(dialog.okButton.interactable,Is.True);Call(dialog,"OnAccept");Call(view,"Tick");
                Assert.That(model.Values["tcSlipTarget"],Is.EqualTo(10));Assert.That(car.tractionSlipTarget,Is.EqualTo(10));
                Assert.That(File.Exists(handler.fileName),Is.True);Assert.That(File.ReadAllText(handler.fileName),Does.Contain("Setup_tcSlipTarget_Increase"));
                Assert.That(target.GetComponentsInChildren<Text>().Select(t=>t.text),Does.Contain("B17"),"Bindings: "+string.Join("|",Action(user,"Setup_tcSlipTarget_Increase").bindings.Select(b=>b.control.name+":"+b.control.id0))+"; badge="+Drive424InputBindings.Badge(Action(user,"Setup_tcSlipTarget_Increase")));
                Assert.That(Drive424InputBindings.Capturing,Is.False);
                if(!vr)Capture(host,panel,"assignment-mode");
                target.onClick.Invoke();((Button)Field(assignments,"clear")).onClick.Invoke();Call(view,"Tick");
                Assert.That(InputManager.instance.FindAction(user.name,"Setup_tcSlipTarget_Increase").bindings,Is.Empty);
                Assert.That(target.GetComponentsInChildren<Text>().Any(t=>t.text=="B17"),Is.False);
                // An app-wide action on the same physical input cannot be overwritten, even by direct acceptance.
                var other=User("Other","GearShiftDown");InputManager.instance.CreateBinding(Action(other,"GearShiftDown"),Wheel("new"),Button(17));
                target.onClick.Invoke();dialog.device=Wheel("new");dialog.control=Button(17);
                typeof(ButtonDetectDialog).GetField("m_detected",Flags).SetValue(dialog,true);dialog.ValidateDetected();
                Assert.That(dialog.okButton.interactable,Is.False);Call(dialog,"OnAccept");Assert.That(dialog.gameObject.activeInHierarchy,Is.True);
                Assert.That(dialog.conflictText.text,Does.Contain("Gear Shift Down"));
                Call(assignments,"CancelMode");panel.gameObject.SetActive(false);Assert.That(Drive424InputBindings.Capturing,Is.False);Assert.That(Drive424InputBindings.Editing,Is.False);
            } finally {if(assignments!=null)Call(assignments,"CancelMode");Object.DestroyImmediate(host);Object.DestroyImmediate(owner);PrefabUtility.UnloadPrefabContents(root);if(material)Object.DestroyImmediate(material);File.Delete(handler.fileName);}
        }
        static void Capture(GameObject host,RectTransform panel,string name) {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
            var cameraObject=new GameObject("Setup preview camera",typeof(Camera));
            var camera=cameraObject.GetComponent<Camera>();camera.orthographic=true;camera.orthographicSize=.55f;
            cameraObject.transform.position=new Vector3(0,0,-3);camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color32(7,13,17,255);
            var canvas=host.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=camera;
            ((RectTransform)host.transform).sizeDelta=new Vector2(1600,1100);host.transform.localScale=Vector3.one*.001f;
            panel.anchorMin=panel.anchorMax=panel.pivot=Vector2.one*.5f;panel.anchoredPosition=Vector2.zero;panel.localScale=Vector3.one*1.2f;
            var texture=new RenderTexture(1600,1100,24);var pixels=new Texture2D(1600,1100,TextureFormat.RGB24,false);
            var previous=RenderTexture.active;
            try {camera.targetTexture=texture;Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=texture;
                pixels.ReadPixels(new Rect(0,0,1600,1100),0,0);pixels.Apply();
                var directory=Path.Combine(Path.GetTempPath(),"drive424-setup-assignment-preview");Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory,name+".png"),pixels.EncodeToPNG());
            } finally {RenderTexture.active=previous;camera.targetTexture=null;Object.DestroyImmediate(texture);Object.DestroyImmediate(pixels);Object.DestroyImmediate(cameraObject);}
        }
        [Test] public void LegacyActionNamesLoadIntoTheSdkWithoutWritingOrDroppingTheirBinding() {
            var user=User("Perrinn424","Setup_brake_Increase");
            var map=new InputMapping();InputManager.instance.CreateBinding(Action(user,"Setup_brake_Increase"),Wheel("one"),Button(17));map.FromUser(user);
            map.bindings.Single().action="Perrinn424.Setup.brake.Increase";
            Drive424InputBindings.NormalizeLegacySetupActions(map);
            InputManager.instance.customizableMapping=map;InputManager.instance.ResetAllMappings();
            Assert.That(Action(user,"Setup_brake_Increase").bindings.Count,Is.EqualTo(1));
            Assert.That(map.bindings.Single().action,Is.EqualTo("Perrinn424.Setup_brake_Increase"));
        }
        #if ENABLE_INPUT_SYSTEM
        [Test] public void InputSystemUiActionsReserveCustomKeysAndTheirUiControllers() {
            var host=new GameObject("UI control inventory");host.SetActive(false);
            var module=host.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            var asset=ScriptableObject.CreateInstance<UnityEngine.InputSystem.InputActionAsset>();
            var map=asset.AddActionMap("UI");var submit=map.AddAction("Submit",UnityEngine.InputSystem.InputActionType.Button,"<AssignmentUiController>/select");
            submit.AddBinding("<Keyboard>/z");var reference=UnityEngine.InputSystem.InputActionReference.Create(submit);
            module.actionsAsset=asset;module.submit=reference;
            var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            UnityEngine.InputSystem.InputSystem.RegisterLayout<AssignmentUiController>(name:"AssignmentUiController");
            var pad=UnityEngine.InputSystem.InputSystem.AddDevice("AssignmentUiController");asset.Enable();
            try {
                var conflicts=new Drive424InputBindings();
                var mapping=new InputMapping();var device=new DeviceDefinition();var control=new ControlDefinition();
                Assert.That(mapping.ParseControl("Z",ref device,ref control),Is.True);
                Assert.That(conflicts.Conflict("Perrinn424.Setup_brake_Increase",device,control),Does.Contain("UI · Submit"));
                Assert.That(conflicts.Conflict("Perrinn424.Setup_brake_Increase",new DeviceDefinition{name=pad.displayName},Button(1)),Does.Contain("UI · Submit"));
                Assert.That(conflicts.Conflict("Perrinn424.Setup_brake_Increase",Wheel("unrelated"),Button(1)),Is.Null);
                var uiDevice = new DeviceDefinition { name = pad.displayName };
                Assert.That(conflicts.IsUiController(uiDevice, Button(1)), Is.True);
                var detector = Detector(out var detectionHost); detectionHost.transform.SetParent(host.transform, false);
                detector.validation = (candidateDevice, candidateControl) => conflicts.Conflict("Perrinn424.Setup_brake_Increase", candidateDevice, candidateControl);
                detector.detectionFilter = (candidateDevice, candidateControl) => !conflicts.IsUiController(candidateDevice, candidateControl);
                detector.DetectButton(uiDevice, Button(1));
                Assert.That(detector.okButton.interactable, Is.False, "A menu controller is not an assignment candidate.");
                Assert.That(mapping.ParseControl("L", ref device, ref control), Is.True);
                detector.DetectButton(device, control);
                for (int sample = 0; sample < 8; sample++) detector.DetectButton(uiDevice, Button(sample % 2));
                Assert.That(detector.control.name, Is.EqualTo("L"), "Menu triggers cannot replace the keyboard selection before Confirm.");
                Assert.That(detector.okButton.interactable, Is.True);
                Call(detector, "OnAccept"); Assert.That(detector.assigned, Is.True);
            } finally {asset.Disable();UnityEngine.InputSystem.InputSystem.RemoveDevice(pad);UnityEngine.InputSystem.InputSystem.RemoveLayout("AssignmentUiController");UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);Object.DestroyImmediate(host);Object.DestroyImmediate(reference);Object.DestroyImmediate(asset);}
        }
        #endif
        static ButtonDetectDialog Detector(out GameObject host) {
            host = new GameObject("Stable assignment", typeof(RectTransform)); host.SetActive(false);
            var dialog = host.AddComponent<ButtonDetectDialog>();
            dialog.deviceText = host.AddComponent<Text>();
            var label = new GameObject("Detected control", typeof(RectTransform), typeof(Text)); label.transform.SetParent(host.transform, false);
            dialog.controlText = label.GetComponent<Text>();
            var button = new GameObject("Confirm", typeof(RectTransform), typeof(Button)); button.transform.SetParent(host.transform, false);
            dialog.okButton = button.GetComponent<Button>();
            dialog.okButton.interactable = false;
            return dialog;
        }

        [Test] public void IgnoredAnalogSamplesCannotReplaceDetectedKeyboardSelection() {
            var manager = InputManager.instance;
            manager.RegisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
            var hardware = manager.GetDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>().device;
            var dialog = Detector(out var host);
            try {
                var device = new DeviceDefinition(); var control = new ControlDefinition();
                Assert.That(new InputMapping().ParseControl("L", ref device, ref control), Is.True);
                dialog.DetectButton(device, control);
                manager.TakeControlSnapshot();
                hardware.state.analog[0] = 32767;
                Call(dialog, "Update");
                Assert.That(dialog.control.type, Is.EqualTo(ControlType.Binary), "An ignored analog sample must not mutate the selected key.");
                Assert.That(dialog.control.name, Is.EqualTo("L"));
                Assert.That(dialog.device.Match(StandardDeviceProvider.defaultDeviceDefinition), Is.True);
                Call(dialog, "OnAccept");
                Assert.That(dialog.assigned, Is.True);
                Assert.That(dialog.control.name, Is.EqualTo("L"));
            } finally { Object.DestroyImmediate(host); manager.UnregisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>(); }
        }

        [Test] public void ReservedKeyboardInputCannotBeAccepted() {
            var mapping=new InputMapping();DeviceDefinition device=new DeviceDefinition();ControlDefinition control=new ControlDefinition();
            Assert.That(mapping.ParseControl("M",ref device,ref control),Is.True);
            Assert.That(new Drive424InputBindings().Conflict("Perrinn424.Setup_brake_Increase",device,control),Does.Contain("Open menu"));
        }

        [TestCase(UnityKey.Mouse0)] [TestCase(UnityKey.Mouse1)] [TestCase(UnityKey.Mouse2)]
        public void MouseControlsCannotReplaceTheButtonBeingConfirmed(UnityKey key) {
            var dialog = Detector(out var host);
            try {
                var conflicts = new Drive424InputBindings();
                dialog.validation = (device, control) => conflicts.Conflict("Perrinn424.GearShiftUp", device, control);
                dialog.DetectButton(Wheel("selected-wheel"), Button(26));
                dialog.DetectButton(StandardDeviceProvider.defaultDeviceDefinition, new ControlDefinition {
                    type = ControlType.Binary, id0 = StandardInputDevice.GetButtonFromUnityKey(key), name = key.ToString()
                });
                Assert.That(dialog.device.instance, Is.EqualTo("selected-wheel"));
                Assert.That(dialog.control.id0, Is.EqualTo(26));
                Assert.That(dialog.okButton.interactable, Is.True);
                Call(dialog, "OnAccept");
                Assert.That(dialog.assigned, Is.True);
            } finally { Object.DestroyImmediate(host); }
        }

        [Test] public void AValidButtonClearsAnInvalidSelectionWithoutPointerInput() {
            var dialog = Detector(out var host);
            try {
                var conflicts = new Drive424InputBindings();
                dialog.validation = (device, control) => conflicts.Conflict("Perrinn424.GearShiftUp", device, control);
                var device = new DeviceDefinition(); var control = new ControlDefinition();
                var mapping = new InputMapping();
                Assert.That(mapping.ParseControl("P", ref device, ref control), Is.True);
                dialog.DetectButton(device, control);
                Assert.That(dialog.okButton.interactable, Is.False);
                device = new DeviceDefinition(); control = new ControlDefinition();
                Assert.That(mapping.ParseControl("L", ref device, ref control), Is.True);
                dialog.DetectButton(device, control);
                Assert.That(dialog.Conflict, Is.Null);
                Assert.That(dialog.okButton.interactable, Is.True);
                Call(dialog, "OnAccept"); Assert.That(dialog.assigned, Is.True);
            } finally { Object.DestroyImmediate(host); }
        }
    }
}

namespace Perrinn.Drive424.EditorTools
{
    public class Drive424InputCaptureTests
    {
        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator DefaultMenusLeaveWheelAndButtonBoxControlsAvailable() {
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            yield return new UnityEngine.TestTools.EnterPlayMode();
            foreach (string product in new[] { "Simucube 2 Pro", "USB button box" }) {
            var host = new GameObject("Default menu controls", typeof(UnityEngine.EventSystems.EventSystem));
            UnityEngine.InputSystem.InputSystem.RegisterLayout("{\"name\":\"AssignmentDrivingDevice\",\"extend\":\"Joystick\",\"displayName\":\"" + product + "\"}");
            var joystick = UnityEngine.InputSystem.InputSystem.AddDevice("AssignmentDrivingDevice");
            UnityEngine.InputSystem.InputActionAsset asset = null;
            try {
                host.AddComponent<UnityUIInputModule>();
                var module = host.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
                asset = module.actionsAsset;
                Assert.That(module.move.action.controls.Any(c => c.device == joystick), Is.False,
                    "Generic joystick axes belong to driving hardware, including wheels and button boxes.");
                Assert.That(module.submit.action.controls.Any(c => c.device == joystick), Is.False,
                    "The joystick trigger must not be claimed by wildcard Submit.");
                Assert.That(module.cancel.action.controls.Any(c => c.device == joystick), Is.False);
                Assert.That(module.move.action.bindings.Any(b => b.effectivePath.StartsWith("<Gamepad>/")), Is.True);
                var conflicts = new Drive424InputBindings();
                var wheel = new DeviceDefinition { name = joystick.displayName };
                Assert.That(conflicts.Conflict("Perrinn424.GearShiftUp", wheel, new ControlDefinition { type = ControlType.Binary, id0 = 26 }), Is.Null);
                Assert.That(conflicts.IsUiController(wheel, new ControlDefinition { type = ControlType.Binary, id0 = 26 }), Is.False);
            } finally {
                Object.DestroyImmediate(host); if (asset) Object.DestroyImmediate(asset);
                UnityEngine.InputSystem.InputSystem.RemoveDevice(joystick);
                UnityEngine.InputSystem.InputSystem.RemoveLayout("AssignmentDrivingDevice");
            }
            }
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }

        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator DesktopDetectionButtonsReceivePointerClicks() {
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            yield return new UnityEngine.TestTools.EnterPlayMode();
            yield return DetectionButtonsBody();
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }

        static System.Collections.IEnumerator DetectionButtonsBody() {
            UnityEngine.InputSystem.InputSystem.RegisterLayout("{\"name\":\"AssignmentWheel\",\"extend\":\"Joystick\",\"displayName\":\"Simucube 2 Pro\"}");
            var wheel = UnityEngine.InputSystem.InputSystem.AddDevice("AssignmentWheel");
            var savedMapping = InputManager.instance.customizableMapping;
            InputManager.instance.customizableMapping = new InputMapping();
            var manager = InputManager.instance;
            bool existingStandard = manager.GetDeviceProvider<StandardDeviceProvider>() != null;
            if (!existingStandard) manager.RegisterDeviceProvider<StandardDeviceProvider>();
            var standard = manager.GetDeviceProvider<StandardDeviceProvider>().GetDeviceByIndex(0);
            manager.RegisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
            var hardware = manager.GetDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>().device;
            var events = new GameObject("Assignment events", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityUIInputModule));
            var host = new GameObject("Assignment overlay", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.GraphicRaycaster));
            var template = PrefabUtility.LoadPrefabContents("Assets/Vehicle Physics Pro/Examples/Input Settings UI Example/Prefabs/Input Settings Dialog UI.prefab");
            Assert.That(template, Is.Not.Null, "The settings template must load.");
            var source = template.GetComponentInChildren<InputSetupDialog>(true);
            Assert.That(source, Is.Not.Null, "The settings template must contain its dialog.");
            var viewType = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
            Assert.That(viewType, Is.Not.Null, "The generated presentation must be available.");
            var view = (IDisposable)Activator.CreateInstance(viewType, new object[] { source, host.transform, null, null, 1f, 1f });
            var dialogField = viewType.GetField("dialog", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(dialogField, Is.Not.Null, "The generated view must expose its dialog.");
            var dialog = (InputSetupDialog)dialogField.GetValue(view);
            Assert.That(dialog, Is.Not.Null, "The generated dialog must exist.");
            var canvas = host.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            void PointerSample(InputDetectionDialogBase active) {
                int id = StandardInputDevice.GetButtonFromUnityKey(UnityKey.Mouse0);
                standard.state.button[id] = 1;
                active.SendMessage("Update");
                standard.state.button[id] = 0;
                manager.TakeControlSnapshot();
            }
            void Calibrate(InputDetectionDialogBase active) {
                hardware.state.analog[0] = 32767; active.SendMessage("Update");
                hardware.state.analog[0] = 0; active.SendMessage("Update"); active.SendMessage("Update");
            }
            try {
                dialog.gameObject.SetActive(true);
                foreach (var assign in new[] { dialog.gearUpSetup.button, dialog.throttleSetup.button, dialog.steeringSetup.button }) {
                    hardware.state.analog[0] = 0;
                    assign.onClick.Invoke(); yield return null;
                    viewType.GetMethod("Refresh").Invoke(view, null);
                    var detection = dialog.buttonDetectDialog.gameObject.activeSelf ? (InputDetectionDialogBase)dialog.buttonDetectDialog
                        : dialog.pedalDetectDialog.gameObject.activeSelf ? dialog.pedalDetectDialog : (InputDetectionDialogBase)dialog.wheelDetectDialog;
                    var flags = BindingFlags.Instance | BindingFlags.Public;
                    var restart = (Button)detection.GetType().GetField("restartButton", flags).GetValue(detection);
                    var cancel = (Button)detection.GetType().GetField("cancelButton", flags).GetValue(detection);
                    if (detection is ButtonDetectDialog buttonDialog) {
                        buttonDialog.DetectButton(new DeviceDefinition { name = "Simucube 2 Pro", instance = "test-wheel" },
                            new ControlDefinition { type = ControlType.Binary, id0 = 26, name = "BTN26" });
                        CaptureDetection(viewType, view, buttonDialog);
                        Assert.That(buttonDialog.okButton.interactable, Is.True);
                    } else Calibrate(detection);
                    var selected = detection.control;
                    ClickVisible(restart, () => PointerSample(detection));
                    if (detection is ButtonDetectDialog restarted) Assert.That(restarted.okButton.interactable, Is.False, "Restart clears the candidate.");
                    ClickVisible(cancel, () => PointerSample(detection)); yield return null;
                    Assert.That(detection.gameObject.activeSelf, Is.False, "Cancel closes " + detection.GetType().Name);
                    Assert.That(Drive424InputBindings.Capturing, Is.False);
                    Assert.That(dialog.GetComponent<GraphicRaycaster>().enabled, Is.True);
                    if (detection is ButtonDetectDialog confirmed) {
                        assign.onClick.Invoke(); yield return null;
                        viewType.GetMethod("Refresh").Invoke(view, null);
                        confirmed.DetectButton(new DeviceDefinition { name = "Simucube 2 Pro", instance = "test-wheel" },
                            new ControlDefinition { type = ControlType.Binary, id0 = 26, name = "BTN26" });
                        ClickVisible(confirmed.okButton, () => {
                            confirmed.DetectButton(StandardDeviceProvider.defaultDeviceDefinition,
                                new ControlDefinition { type = ControlType.Binary,
                                    id0 = StandardInputDevice.GetButtonFromUnityKey(UnityKey.Mouse0), name = "Mouse0" });
                            CaptureDetection(viewType, view, confirmed);
                        });
                        yield return null;
                        Assert.That(confirmed.gameObject.activeSelf, Is.False, "The mouse click must confirm the selected wheel button.");
                        Assert.That(confirmed.assigned, Is.True);
                        var binding = InputManager.instance.users.Single(user => user.name == dialog.carInputUser)
                            .actions.Single(action => action.name == "GearShiftUp").bindings.Single();
                        Assert.That(binding.deviceDefinition.instance, Is.EqualTo("test-wheel"));
                        Assert.That(binding.control.id0, Is.EqualTo(26));
                        Assert.That(Drive424InputBindings.Capturing, Is.False);
                    } else {
                        assign.onClick.Invoke(); yield return null;
                        viewType.GetMethod("Refresh").Invoke(view, null);
                        Calibrate(detection);
                        selected = detection.control;
                        if (detection is PedalDetectDialog pedal) {
                            ClickVisible(pedal.reverseButton, () => PointerSample(pedal));
                            ClickVisible(pedal.moreDeadZoneButton, () => PointerSample(pedal));
                            Assert.That(pedal.deadZoneText.text, Does.Contain("1%"));
                            ClickVisible(pedal.lessDeadZoneButton, () => PointerSample(pedal));
                            Assert.That(pedal.deadZoneText.text, Does.Contain("0%"));
                        } else if (detection is WheelDetectDialog steering) {
                            ClickVisible(steering.checkButton, () => PointerSample(steering));
                            yield return null;
                            ClickVisible(steering.reverseButton, () => PointerSample(steering));
                        }
                        var confirm = (Button)detection.GetType().GetField("okButton", flags).GetValue(detection);
                        Assert.That(confirm.interactable, Is.True);
                        ClickVisible(confirm, () => PointerSample(detection)); yield return null;
                        Assert.That(detection.assigned, Is.True);
                        Assert.That(detection.control, Is.EqualTo(selected), "UI clicks cannot replace calibration.");
                        Assert.That(detection.gameObject.activeSelf, Is.False);
                        Assert.That(Drive424InputBindings.Capturing, Is.False);
                    }
                }
                dialog.gameObject.SetActive(false);
            } finally {
                view.Dispose(); Object.DestroyImmediate(host); Object.DestroyImmediate(events);
                PrefabUtility.UnloadPrefabContents(template);
                InputManager.instance.customizableMapping = savedMapping; InputManager.instance.ResetAllMappings();
                manager.UnregisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
                if (!existingStandard) manager.UnregisterDeviceProvider<StandardDeviceProvider>();
                UnityEngine.InputSystem.InputSystem.RemoveDevice(wheel);
                UnityEngine.InputSystem.InputSystem.RemoveLayout("AssignmentWheel");
            }
        }

        static void ClickVisible(Button button, Action duringPress = null) {
            Canvas.ForceUpdateCanvases();
            var system = UnityEngine.EventSystems.EventSystem.current;
            var rect = (RectTransform)button.transform;
            var pointer = new UnityEngine.EventSystems.PointerEventData(system) {
                position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)),
                button = UnityEngine.EventSystems.PointerEventData.InputButton.Left
            };
            var hits = new List<UnityEngine.EventSystems.RaycastResult>(); system.RaycastAll(pointer, hits);
            Assert.That(hits.Count, Is.GreaterThan(0), button.name + " must receive a pointer hit.");
            Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(button),
                button.name + " is blocked by " + hits[0].gameObject.name);
            UnityEngine.EventSystems.ExecuteEvents.Execute(button.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
            duringPress?.Invoke();
            UnityEngine.EventSystems.ExecuteEvents.Execute(button.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
            UnityEngine.EventSystems.ExecuteEvents.Execute(button.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
        }

        static void CaptureDetection(Type viewType, IDisposable view, ButtonDetectDialog dialog) {
            string output = Environment.GetEnvironmentVariable("DRIVE424_ASSIGNMENT_PROOF");
            if (string.IsNullOrEmpty(output)) return;
            Directory.CreateDirectory(output);
            var root = (RectTransform)viewType.GetField("root").GetValue(view);
            var parent = root.parent; var position = root.localPosition; var scale = root.localScale;
            root.SetParent(null, false); root.localScale = Vector3.one;
            var canvases = root.GetComponentsInChildren<Canvas>(true);
            var scaler = root.GetComponent<CanvasScaler>();
            var oldMode = scaler.uiScaleMode; var oldScale = scaler.scaleFactor;
            var cameraObject = new GameObject("Assignment capture", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color32(14,20,25,255);
            var previous = RenderTexture.active;
            try {
                foreach (var size in new[] { new Vector2Int(1440,1000), new Vector2Int(390,844) }) {
                    var texture = new RenderTexture(size.x, size.y, 24);
                    var pixels = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                    try {
                        foreach (var canvas in canvases) { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 1; }
                        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                        scaler.scaleFactor = Mathf.Min((size.x - 32) / 820f, (size.y - 32) / 570f);
                        camera.targetTexture = texture; Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = texture;
                        pixels.ReadPixels(new Rect(0,0,size.x,size.y),0,0); pixels.Apply();
                        File.WriteAllBytes(Path.Combine(output,"assignment-" + size.x + ".png"),pixels.EncodeToPNG());
                    } finally { camera.targetTexture = null; RenderTexture.active = previous; Object.DestroyImmediate(pixels); texture.Release(); Object.DestroyImmediate(texture); }
                }
            } finally {
                foreach (var canvas in canvases) { canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.worldCamera = null; }
                scaler.uiScaleMode = oldMode; scaler.scaleFactor = oldScale;
                root.SetParent(parent, false); root.localPosition = position; root.localScale = scale;
                Object.DestroyImmediate(cameraObject); Canvas.ForceUpdateCanvases();
            }
        }

        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator ClosingThePageRestoresKeyboardNavigationAndReleasesCapture() {
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,UnityEditor.SceneManagement.NewSceneMode.Single);
            yield return new UnityEngine.TestTools.EnterPlayMode();
            var events=new GameObject("Assignment event system",typeof(UnityEngine.EventSystems.EventSystem));
            var host=new GameObject("Setup capture scope");
            var type=typeof(Drive424CarSetupModel).Assembly.GetType("Perrinn424.UI.CarSetupAssignments");
            var component=host.AddComponent(type);
            #if ENABLE_INPUT_SYSTEM
            var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            var previousMode=UnityEngine.InputSystem.InputSystem.settings.updateMode;
            UnityEngine.InputSystem.InputSystem.settings.updateMode=UnityEngine.InputSystem.InputSettings.UpdateMode.ProcessEventsManually;
            #endif
            try {
                yield return null;
                #if ENABLE_INPUT_SYSTEM
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.M));
                UnityEngine.InputSystem.InputSystem.Update();
                keyboard.MakeCurrent();
                typeof(UnityInput).GetMethod("DoUpdate",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
                Assert.That(UnityInput.GetKey(UnityKey.M),Is.True,"The detector must retain raw keyboard sampling during capture");
                #endif
                Drive424InputBindings.Edit(component,true);Drive424InputBindings.Capture(component,true);
                Assert.That(UnityInput.keyDownSuppressed,Is.True);Assert.That(UnityInput.GetKeyDown(UnityKey.M),Is.False);
                Assert.That(events.GetComponent<UnityEngine.EventSystems.EventSystem>().sendNavigationEvents,Is.False);
                host.SetActive(false);
                Assert.That(Drive424InputBindings.Capturing,Is.False);Assert.That(Drive424InputBindings.Editing,Is.False);
                Assert.That(events.GetComponent<UnityEngine.EventSystems.EventSystem>().sendNavigationEvents,Is.True);
                Assert.That(UnityInput.keyDownSuppressed,Is.True,"The closing frame cannot leak the captured shortcut");
                yield return null;Assert.That(UnityInput.keyDownSuppressed,Is.False);
            } finally {
                Drive424InputBindings.Capture(component,false);Drive424InputBindings.Edit(component,false);
                Object.DestroyImmediate(host);Object.DestroyImmediate(events);
                #if ENABLE_INPUT_SYSTEM
                UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
                UnityEngine.InputSystem.InputSystem.settings.updateMode=previousMode;
                #endif
            }
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }
    }
}
