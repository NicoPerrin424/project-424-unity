using System;
using System.Linq;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using VersionCompatibility;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using InputAction = VehiclePhysics.InputManagement.InputAction;
#endif
namespace Perrinn424.UI
{
    // Assignment owns the existing local input mapping, independently of car-setup drafts and account saves.
    internal sealed class CarSetupAssignments : MonoBehaviour
    {
        public bool Mode {get;private set;}
        public bool Listening=>target!=null;
        public Transform Page=>Listening?dialog.transform:transform;
        public string Error {get;private set;}
        public bool Available=>input && handler && handler.isActiveAndEnabled;
        Perrinn424Input input;
        InputSetupHandler handler;
        RectTransform shade;
        ButtonDetectDialog dialog;
        Text title,current;
        Button clear;
        InputAction target;
        Drive424InputBindings conflicts;
        Action changed;
        UnityKey pendingKey;
        static CarSetupAssignments diagnosticOwner;
        int openedDialogs, keyboardEvents, bufferedPresses, filteredUiInputs;
        [Serializable] public sealed class InputDiagnostic
        {
            public bool available, mode, listening, dialogVisible, candidate, keyboardCandidate, confirmEnabled, conflict;
            public int openedDialogs, keyboardEvents, bufferedPresses, filteredUiInputs;
            public int badgeCount, enabledBadges, culledBadges;
            public bool graphicScanLimited;
        }
        internal static InputDiagnostic GetInputDiagnostic()
        {
            var owner = diagnosticOwner;
            if (!owner || !owner.isActiveAndEnabled) return new InputDiagnostic();
            var dialog = owner.dialog;
            bool candidate = owner.Listening && dialog && !string.IsNullOrEmpty(dialog.controlText.text);
            var sample = new InputDiagnostic {
                available = owner.Available, mode = owner.Mode, listening = owner.Listening,
                dialogVisible = dialog && dialog.gameObject.activeInHierarchy, candidate = candidate,
                keyboardCandidate = candidate && dialog.device.Match(StandardDeviceProvider.defaultDeviceDefinition),
                confirmEnabled = owner.Listening && dialog && dialog.okButton.IsInteractable(), conflict = owner.Listening && dialog && !string.IsNullOrEmpty(dialog.Conflict),
                openedDialogs = owner.openedDialogs, keyboardEvents = owner.keyboardEvents,
                bufferedPresses = owner.bufferedPresses, filteredUiInputs = owner.filteredUiInputs };
            var graphics = owner.GetComponentsInChildren<Graphic>(true);
            sample.graphicScanLimited = graphics.Length > 1024;
            for (int i = 0; i < Math.Min(graphics.Length, 1024); i++) {
                var graphic = graphics[i];
                if (graphic.name != "Binding badge" || !graphic.gameObject.activeInHierarchy) continue;
                sample.badgeCount++;
                if (graphic.enabled) sample.enabledBadges++;
                if (graphic.canvasRenderer.cull) sample.culledBadges++;
            }
            return sample;
        }

#if ENABLE_INPUT_SYSTEM
        void ReadKeyboard(InputEventPtr inputEvent, UnityEngine.InputSystem.InputDevice device) {
            if (!Listening || !dialog.gameObject.activeInHierarchy
                || !(device is UnityEngine.InputSystem.Keyboard keyboard) || !keyboard.enabled
                || (inputEvent.type != StateEvent.Type && inputEvent.type != DeltaStateEvent.Type)) return;
            keyboardEvents = Math.Min(keyboardEvents + 1, 1000000);
            if (pendingKey != UnityKey.None) return;
            // Retain only the first new key while this explicit assignment owns input.
            // A press/release between rendered frames must still be assignable.
            foreach (var key in keyboard.allKeys) {
                if (key.isPressed || !key.ReadValueFromEvent(inputEvent, out float value) || value <= .5f) continue;
                if (Enum.TryParse(key.keyCode.ToString(), out UnityKey candidate) && candidate != UnityKey.Escape) {
                    pendingKey = candidate; bufferedPresses = Math.Min(bufferedPresses + 1, 1000000); return;
                }
            }
        }
#endif
        public void Initialize(DrivingMenuStyle style,Action refresh) {
            changed=refresh;
            shade=DrivingMenuStyle.Rect(transform,"Setup assignment overlay",0,0,820,800);
            style.Fill(shade,new Color(0,0,0,.78f),true);shade.gameObject.SetActive(false);
            var panel=DrivingMenuStyle.Rect(shade,"Assign setup button",80,190,660,444);
            style.Fill(panel,DrivingMenuStyle.Background,true);
            dialog=panel.gameObject.AddComponent<ButtonDetectDialog>();
            title=style.Label(panel,"",24,24,320,52,25,Color.white);
            title.resizeTextForBestFit=true;title.resizeTextMinSize=18;title.resizeTextMaxSize=25;
            style.Label(panel,"Press a wheel or keyboard button.",24,92,612,30,19,DrivingMenuStyle.Muted);
            current=style.Label(panel,"",24,130,612,26,16,DrivingMenuStyle.Muted);
            dialog.deviceText=style.Label(panel,"",24,174,612,28,18,DrivingMenuStyle.Muted);
            dialog.controlText=style.Label(panel,"",24,209,612,42,29,Color.white);
            dialog.buttonImage=style.Fill(DrivingMenuStyle.Rect(panel,"Button response",24,264,612,4),DrivingMenuStyle.Accent);
            dialog.buttonImage.type=Image.Type.Filled;dialog.buttonImage.fillMethod=Image.FillMethod.Horizontal;
            dialog.conflictText=style.Label(panel,"",24,284,612,64,18,new Color32(239,172,150,255));
            dialog.conflictText.horizontalOverflow=HorizontalWrapMode.Wrap;
            dialog.cancelButton=DrivingMenuBackButton.Create(style,panel,()=>{},"Cancel");
            clear=style.Button(panel,"Clear assignment",208,374,224,48,Clear);
            dialog.okButton=style.Button(panel,"Confirm",444,374,192,48,()=>{},true);
            var colors=dialog.okButton.colors;colors.normalColor=SetupMenuDefinition.Shared.Accent;
            colors.disabledColor=Color.Lerp(colors.normalColor,DrivingMenuStyle.Background,.6f);dialog.okButton.colors=colors;
            dialog.okButton.targetGraphic.color=Color.white;
            dialog.okButton.GetComponentInChildren<Text>().color=SetupMenuDefinition.Shared.AccentInk;
        }
        public void Bind(Perrinn424CarController car) {
            diagnosticOwner = this;
            VRInputDiagnostics.RequestCarSetupCapture();
            CancelMode();input=car?car.GetComponentInChildren<Perrinn424Input>(true):null;
            handler=UnityEngine.Object.FindObjectOfType<InputSetupHandler>();Error=null;
        }
        public void Toggle() {
            if(!Available)return;
            Mode=!Mode;Drive424InputBindings.Edit(this,Mode);Error=null;changed?.Invoke();
        }
        public InputAction Action(string id,int direction)=>input?Drive424InputBindings.Find(input.inputUserName,id,direction):null;
        public void Open(string id,int direction,string name) {
            if(!Mode||Listening||!Available)return;
            dialog.assigned=false;target=Action(id,direction);
            if(target==null){Error="This control is unavailable.";changed?.Invoke();return;}
            conflicts=new Drive424InputBindings();
            openedDialogs = Math.Min(openedDialogs + 1, 1000000);
            dialog.detectionFilter=(device,control)=> {
                bool ignored = conflicts.IsUiController(device,control);
                if (ignored) filteredUiInputs = Math.Min(filteredUiInputs + 1, 1000000);
                return !ignored;
            };
            dialog.validation=(device,control)=>conflicts.Conflict(input.inputUserName+"."+target.name,device,control);
            title.text=name+(direction>0?"  +":"  −");
            current.text="Current · "+(target.bindings.Count>0?target.bindings[0].control.name:"Unassigned");
            clear.interactable=target.bindings.Count>0;
            Drive424InputBindings.Capture(this,true);
            if (VehiclePhysics.VRCamera.IsVRActive()) VRWindowFocus.TryFocus();
            shade.gameObject.SetActive(true);dialog.gameObject.SetActive(true);shade.SetAsLastSibling();
#if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.InputSystem.onEvent += ReadKeyboard;
#endif
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(dialog.cancelButton.gameObject);
        }
        public void Tick() {
            if (target != null && dialog.gameObject.activeSelf && pendingKey != UnityKey.None) {
                var key = pendingKey; pendingKey = UnityKey.None;
                dialog.DetectButton(StandardDeviceProvider.defaultDeviceDefinition,
                    new ControlDefinition { type = ControlType.Binary, id0 = StandardInputDevice.GetButtonFromUnityKey(key), name = key.ToString() });
                InputManager.instance.TakeControlSnapshot();
            }
            if(target==null||dialog.gameObject.activeSelf)return;
            if(dialog.assigned) {
                // Revalidate immediately before mutation; another mapping change cannot steal this input.
                var latest=new Drive424InputBindings();
                Error=latest.Conflict(input.inputUserName+"."+target.name,dialog.device,dialog.control);
                if(Error==null) {
                    InputManager.instance.ClearActionBindings(target);
                    InputManager.instance.CreateBinding(target,dialog.device,dialog.control,dialog.settings);
                    InputManager.instance.RefreshActionBindings(target);Persist();
                }
            }
            CloseDialog();changed?.Invoke();
        }
        void Persist() {
            try {Drive424InputBindings.Store(input.inputUserName,target);handler.SaveCurrentInputSettings();Error=handler.saveError;}
            catch(Exception) {Error="Controls changed, but could not be saved. Reopen assignment and try again.";}
        }
        void Clear() {
            if(target==null)return;
            InputManager.instance.ClearActionBindings(target);InputManager.instance.RefreshActionBindings(target);
            Persist();CloseDialog();changed?.Invoke();
        }
        void CloseDialog() {
#if ENABLE_INPUT_SYSTEM
            UnityEngine.InputSystem.InputSystem.onEvent -= ReadKeyboard;
#endif
            pendingKey = UnityKey.None;
            target=null;
            if(shade)shade.gameObject.SetActive(false);
            if(dialog) { dialog.validation=null; dialog.detectionFilter=null; }
            Drive424InputBindings.Capture(this,false);
        }
        public void RefreshPresentation(Button hovered, bool vr) {
            if(!Listening)return;
            dialog.okButton.GetComponentInChildren<Text>().color=SetupMenuDefinition.Shared.AccentInk;
            if(vr)dialog.okButton.targetGraphic.color=!dialog.okButton.interactable?dialog.okButton.colors.disabledColor:
                hovered==dialog.okButton?dialog.okButton.colors.highlightedColor:dialog.okButton.colors.normalColor;
        }
        public void CancelMode() {CloseDialog();Mode=false;Drive424InputBindings.Edit(this,false);}
        void OnApplicationFocus(bool focused) { if (!focused) pendingKey = UnityKey.None; }
        void OnDisable()=>CancelMode();
    }
}
