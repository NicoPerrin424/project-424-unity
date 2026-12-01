//==================================================================================================
// (c) Angel Garcia "Edy" - Oviedo, Spain
// http://www.edy.es
//
// Replacement for Unity UI's StandaloneInputModule and InputSystemUIInputModule.
// Allows UIs based in Unity UI to work regardless the active input method.
//==================================================================================================


using UnityEngine;
#if !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#else
using UnityEngine.EventSystems;
#endif


namespace VersionCompatibility
{

public class UnityUIInputModule : MonoBehaviour
	{
	void Awake ()
		{
		#if !ENABLE_LEGACY_INPUT_MANAGER
		var module = gameObject.AddComponent<InputSystemUIInputModule>();
		// Keep driving hardware out of menu navigation. The default joystick
		// composite claims wheel axes and reserves every button on that device.
		// Keyboard arrows, gamepads and VR pointers retain their menu bindings.
		var navigation = module.move.action;
		for (int i = 0; i < navigation.bindings.Count; i++)
			{
			string path = navigation.bindings[i].path.ToLowerInvariant();
			if (path.StartsWith("<joystick>/") || path == "<keyboard>/w" || path == "<keyboard>/a" || path == "<keyboard>/s" || path == "<keyboard>/d")
				navigation.ApplyBindingOverride(i, string.Empty);
			}
		// Wildcard Submit/Cancel also match a joystick's primary button.
		// Limit these shortcuts to menu devices so wheel buttons remain assignable.
		var map = navigation.actionMap;
		bool enabled = map.enabled;
		map.Disable();
		RestrictMenuShortcut(module.submit.action, "Submit");
		RestrictMenuShortcut(module.cancel.action, "Cancel");
		if (enabled) map.Enable();
		#else
		gameObject.AddComponent<StandaloneInputModule>();
		#endif
		}

	#if !ENABLE_LEGACY_INPUT_MANAGER
	static void RestrictMenuShortcut (InputAction action, string usage)
		{
		for (int i = 0; i < action.bindings.Count; i++)
			if (action.bindings[i].path == "*/{" + usage + "}")
				action.ApplyBindingOverride(i, "<Keyboard>/{" + usage + "}");
		action.AddBinding("<Gamepad>/{" + usage + "}");
		action.AddBinding("<XRController>/{" + usage + "}");
		}
	#endif
	}

}
