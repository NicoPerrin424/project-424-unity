using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.EventSystems;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using VersionCompatibility;
using VehiclePhysics;
namespace Perrinn.Drive424
{
    // Local input inventory only: no file scan, network access or changes to the mapping shape.
    public sealed class Drive424InputBindings
    {
        const int MaxBindings=4096, MaxComponents=8192, MaxFields=262144;
        readonly Dictionary<string,string> uiControllers=new Dictionary<string,string>(), uiDirections=new Dictionary<string,string>();
        readonly Dictionary<UnityKey,string> reserved=new Dictionary<UnityKey,string>();
        string inventoryError;
        public string InventoryError => inventoryError;
        public IReadOnlyDictionary<UnityKey,string> KeyboardReservations => reserved;
        static readonly HashSet<object> editors=new HashSet<object>(), captures=new HashSet<object>();
        static EventSystem capturedSystem;static bool navigationWasEnabled;
        public static bool Editing=>editors.Count>0;
        public static bool Capturing=>captures.Count>0;
        public static void Edit(object owner,bool active) {
            if(active?editors.Add(owner):editors.Remove(owner))InputSetupDialog.NotifyConfigurationChanged();
        }
        public static void Capture(object owner,bool active) {
            bool wasCapturing=Capturing;
            if(active?captures.Add(owner):captures.Remove(owner))InputSetupDialog.NotifyConfigurationChanged();
            if(!wasCapturing && Capturing) {
                capturedSystem=EventSystem.current;
                if(capturedSystem){navigationWasEnabled=capturedSystem.sendNavigationEvents;capturedSystem.sendNavigationEvents=false;}
            } else if(wasCapturing && !Capturing) {
                if(capturedSystem)capturedSystem.sendNavigationEvents=navigationWasEnabled;
                capturedSystem=null;
            }
            UnityInput.keyDownSuppressed=Capturing;
        }
        public Drive424InputBindings() {
            foreach(var entry in new[]{"E:Steering wheel","T:Cycle telemetry","P:PERRINN Radio",
                "C:Cycle camera","V:Onboard camera",

                "Space:Confirm selection","Enter:UI confirm","NumpadEnter:UI confirm",
                "LeftArrow:Steer left / menu left","RightArrow:Steer right / menu right","UpArrow:Accelerate / menu up","DownArrow:Brake / menu down",
                "LeftShift:Time scale ↑ / ↓","RightShift:Time scale ↑ / ↓","LeftCtrl:Shortcut modifier","RightCtrl:Shortcut modifier",
                "LeftAlt:Shortcut modifier","RightAlt:Shortcut modifier","Mouse0:UI pointer","Mouse1:Camera pointer","Mouse2:Camera pointer"}) {
                var parts=entry.Split(':');if(Enum.TryParse(parts[0],out UnityKey key))reserved[key]=parts[1];
            }
            foreach(var shortcut in Perrinn424.UI.DrivingMenuShortcuts.Reservations())
                if(shortcut.Key!=UnityKey.None)reserved[shortcut.Key]=shortcut.Value;
            #if ENABLE_INPUT_SYSTEM
            // UI action assets are independent of VPP mappings. Inventory their resolved local controls too.
            var modules=UnityEngine.Object.FindObjectsOfType<UnityEngine.InputSystem.UI.InputSystemUIInputModule>(true);
            if(modules.Length>64){inventoryError="UI control inventory exceeds its limit.";return;}
            int uiControls=0;
            foreach(var module in modules) {
                if(!module.actionsAsset)continue;
                var references=new[]{module.point,module.leftClick,module.rightClick,module.middleClick,module.scrollWheel,module.move,module.submit,module.cancel,module.trackedDevicePosition,module.trackedDeviceOrientation};
                foreach(var reference in references) {
                    if(!reference || reference.action==null)continue;
                    var action=reference.action;
                    foreach(var control in action.controls) {
                    if(++uiControls>4096){inventoryError="UI control inventory exceeds its limit.";return;}
                    if(control is UnityEngine.InputSystem.Controls.KeyControl keyControl && Enum.TryParse(keyControl.keyCode.ToString(),true,out UnityKey key)){ if(!reserved.ContainsKey(key))reserved[key]="UI · "+action.name; }
                    else if(!(control.device is UnityEngine.InputSystem.Keyboard) && !(control.device is UnityEngine.InputSystem.Mouse)) {
                        bool button=control is UnityEngine.InputSystem.Controls.ButtonControl || action.type==UnityEngine.InputSystem.InputActionType.Button || action.expectedControlType=="Button";
                        bool direction=control is UnityEngine.InputSystem.Controls.Vector2Control;
                        if(!button && !direction)continue;
                        var inventory=button?uiControllers:uiDirections;
                        foreach(var name in new[]{control.device.displayName,control.device.description.product,control.device.description.serial})
                            if(!string.IsNullOrWhiteSpace(name) && Identity(name).Length>0)inventory[Identity(name)]="UI · "+action.name;
                    }
                    }
                }
            }
            #endif
            // Once per dialog, bounded even for unusually large loaded scenes. Fail closed on overflow.
            var components=UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true);
            if(components.Length>MaxComponents){inventoryError="Control inventory exceeds its limit.";return;}
            int fields=0;
            foreach(var component in components) {
                if(!component)continue;
                foreach(var field in component.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)) {
                    if(++fields>MaxFields){inventoryError="Control inventory exceeds its limit.";return;}
                    if(field.FieldType!=typeof(UnityKey))continue;
                    var key=(UnityKey)field.GetValue(component);
                    if(key!=UnityKey.None && !reserved.ContainsKey(key))reserved[key]=KeyboardLabel(component,field);
                }
            }
        }
        static string KeyboardLabel(MonoBehaviour component,FieldInfo field) {
            if(component is VRCamera && field.Name=="recenterKey")return "Recenter VR";
            if(component is Perrinn424.Utilities.DriverCameraSettingsController) {
                switch(field.Name) {
                    case "increaseHeight":return "View height +";case "decreaseHeight":return "View height −";
                    case "increaseRotation":return "View angle +";case "decreaseRotation":return "View angle −";
                    case "increaseFOV":return "Field of view +";case "decreaseFOV":return "Field of view −";
                    case "increaseMiniDashboardPosition":return "Minidash height +";case "decreaseMiniDashboardPosition":return "Minidash height −";
                }
            }
            return Human(component.GetType().Name)+" · "+Human(field.Name);
        }
        static string Identity(string value)=>Regex.Replace(value??"","[^a-zA-Z0-9]","").ToLowerInvariant();
        static string Human(string value)=>Regex.Replace(value??"","([a-z])([A-Z])","$1 $2");
        public static string ActionLabel(string name) {
            name=SafeActionId(name);
            int setup=name.IndexOf("Setup_",StringComparison.Ordinal);
            if(setup>=0) {
                var parts=name.Substring(setup+6).Split('_');var p=Array.Find(SetupMenuDefinition.Shared.parameters,d=>d.id==parts[0]);
                return (p?.name??(parts[0]=="carColour"?"Car colour":Human(parts[0])))+(name.EndsWith("Increase",StringComparison.Ordinal)?" +":" −");
            }
            return Human(name.Substring(name.LastIndexOf('.')+1));
        }
        public static string SafeActionId(string name) {
            if(name==null || !name.Contains(".Setup."))return name;
            var match=Regex.Match(name,@"^(.*)\.Setup\.([A-Za-z][A-Za-z0-9]*)\.(Increase|Decrease)$");
            return match.Success?match.Groups[1].Value+".Setup_"+match.Groups[2].Value+"_"+match.Groups[3].Value:name;
        }
        public static void NormalizeLegacySetupActions(InputMapping mapping) {
            if(mapping==null)return;
            if(mapping.bindings==null || mapping.bindings.Count>MaxBindings || mapping.devices==null || mapping.devices.Count>MaxBindings)throw new InvalidOperationException("Control inventory exceeds its limit.");
            foreach(var binding in mapping.bindings)binding.action=SafeActionId(binding.action);
        }
        public static bool SameDevice(DeviceDefinition a,DeviceDefinition b) {
            if(!string.IsNullOrEmpty(a.instance)&&!string.IsNullOrEmpty(b.instance))return a.instance==b.instance;
            return a.Match(b)||b.Match(a);
        }
        public static bool Overlaps(ControlDefinition a,ControlDefinition b) {
            if(a.type!=b.type)return false;
            if(a.type==ControlType.Binary)return a.id0==b.id0 || (a.dualBinary&&a.id1==b.id0)
                || (b.dualBinary&&(a.id0==b.id1 || (a.dualBinary&&a.id1==b.id1)));
            if(a.type==ControlType.Dpad)return a.id0==b.id0 && (a.positiveAngle==b.positiveAngle
                || (a.dualBinary&&a.negativeAngle==b.positiveAngle) || (b.dualBinary&&(a.positiveAngle==b.negativeAngle || (a.dualBinary&&a.negativeAngle==b.negativeAngle))));
            return a.id0==b.id0;
        }
        public bool IsUiController(DeviceDefinition device, ControlDefinition control) => UiControllerAction(device, control) != null;
        string UiControllerAction(DeviceDefinition device, ControlDefinition control) {
            foreach(var identity in new[]{device.name,device.product,device.instance})
                if(uiControllers.TryGetValue(Identity(identity),out var uiAction) || (control.type==ControlType.Dpad && uiDirections.TryGetValue(Identity(identity),out uiAction)))return uiAction;
            return null;
        }
        public string Conflict(string target,DeviceDefinition device,ControlDefinition control) {
            if(inventoryError!=null)return inventoryError;
            if(device.Match(StandardDeviceProvider.defaultDeviceDefinition) && control.type==ControlType.Binary) {
                var key=StandardInputDevice.GetUnityKeyFromButton(control.id0);
                if(reserved.TryGetValue(key,out var label))return "Already used by "+label+". Press a different button.";
            }
            // Raw VPP button indices cannot safely identify individual controls on an Input System UI controller.
            // Reserve that matched physical device rather than guess and steal a UI action.
            var uiAction = UiControllerAction(device, control);
            if(uiAction != null)return "This controller is used by "+uiAction+". Use a wheel or keyboard input.";
            var manager=InputManager.instance;int count=0;
            foreach(var user in manager.users)foreach(var action in user.actions)foreach(var binding in action.bindings) {
                if(++count>MaxBindings)return "Control inventory exceeds its limit.";
                if(user.name+"."+action.name==target)continue;
                if(SameDevice(device,binding.deviceDefinition)&&Overlaps(control,binding.control))return "Already used by "+ActionLabel(action.name)+". Press a different button.";
            }
            // Includes saved disconnected devices and actions whose owning scene/user is not currently registered.
            var mapping=manager.customizableMapping;
            count=0;
            if(mapping!=null)foreach(var binding in mapping.bindings) {
                if(++count>MaxBindings)return "Control inventory exceeds its limit.";
                if(SafeActionId(binding.action)==target)continue;
                var otherDevice=new DeviceDefinition();var otherControl=new ControlDefinition();
                if(!mapping.ParseControl(binding.control,ref otherDevice,ref otherControl))return "Saved control inventory is unavailable.";
                if(SameDevice(device,otherDevice)&&Overlaps(control,otherControl))return "Already used by "+ActionLabel(binding.action)+". Press a different button.";
            }
            return null;
        }
        public static InputAction Find(string user,string id,int direction)=>InputManager.instance.FindAction(user,Drive424SetupButtons.ActionName(id,direction));
        public static string Badge(InputAction action) {
            if(action==null||action.bindings.Count==0)return "";
            var binding=action.bindings[0];
            if(binding.control.type==ControlType.Binary && !binding.deviceDefinition.Match(StandardDeviceProvider.defaultDeviceDefinition))return "B"+binding.control.id0;
            string name=binding.control.name;
            if(binding.control.type==ControlType.Binary)name=StandardInputDevice.GetUnityKeyFromButton(binding.control.id0).ToString().Replace("Digit","");
            if(string.IsNullOrEmpty(name))name="B"+binding.control.id0;
            if(name.StartsWith("Button ",StringComparison.OrdinalIgnoreCase))name="B"+name.Substring(7);
            name=name.Replace("Numpad","N");
            return name.Length>4?name.Substring(0,3)+"…":name;
        }
        public static void Store(string user,InputAction action) {
            var one=new InputUser(user);one.actions.Add(action);StoreUser(one);
        }
        public static void StoreUser(InputUser user) {
            var manager=InputManager.instance;var mapping=new InputMapping();
            if(manager.customizableMapping!=null)mapping.FromJson(manager.customizableMapping.ToJson());
            NormalizeLegacySetupActions(mapping);
            var keys=new HashSet<string>(user.actions.Select(action=>user.name+"."+action.name));
            mapping.bindings.RemoveAll(binding=>keys.Contains(binding.action));
            mapping.AppendFromUser(user);
            manager.customizableMapping=mapping;manager.ResetAllMappings();
        }
    }
}
