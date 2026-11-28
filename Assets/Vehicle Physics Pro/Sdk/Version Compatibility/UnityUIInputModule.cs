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
		// PERRINN menus share the driving arrows; leave WASD available for assignments.
		var navigation = module.move.action;
		for (int i = 0; i < navigation.bindings.Count; i++)
			{
			string path = navigation.bindings[i].path.ToLowerInvariant();
			if (path == "<keyboard>/w" || path == "<keyboard>/a" || path == "<keyboard>/s" || path == "<keyboard>/d")
				navigation.ApplyBindingOverride(i, string.Empty);
			}
		#else
		gameObject.AddComponent<StandaloneInputModule>();
		#endif
		}
	}

}
