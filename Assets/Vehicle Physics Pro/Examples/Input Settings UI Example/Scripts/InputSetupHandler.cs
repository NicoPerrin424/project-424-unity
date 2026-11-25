//--------------------------------------------------------------
//      Vehicle Physics Pro: advanced vehicle physics kit
//          Copyright © 2011-2020 Angel Garcia "Edy"
//        http://vehiclephysics.com | @VehiclePhysics
//--------------------------------------------------------------

// InputSetupDialogHandler: configures input, shows input setup dialog, saves/loads input setup to file


using UnityEngine;
using System;
using System.IO;
using VehiclePhysics.InputManagement;
using VersionCompatibility;


namespace VehiclePhysics.UI
{

public class InputSetupHandler : MonoBehaviour
	{
	// Reference to the input dialog to be handled

	public InputSetupDialog inputSetupDialog;

	// Apply this input mapping file when no valid setup file is found

	public InputMappingAsset defaultMapping;

	// Filename to save/read the input settings to/from.
	// Saved in the folder given by Application.persistentDataPath.

	public string fileName = "InputSetup.json";

	// Optional hot key to show the input dialog

	[Space(5)]
	public bool enableHotKey = false;
	public UnityKey hotKey = UnityKey.I;

	// Both desktop and VR use this lifecycle, including saving on every close path.
	public InputSetupDialog presentationOverride { get; set; }
	internal InputSetupDialog desktopPresentation { get; set; }
	public InputSetupDialog activeDialog { get; private set; }
	public bool hasSavedSetup { get; private set; }
	public string saveError { get; private set; }
	public bool isSetupOpen => !ReferenceEquals(activeDialog, null);


	[Serializable]
	class InputSetupData
		{
		public InputMapping mapping = new InputMapping();
		public InputSettings settings = new InputSettings();
		}


	void OnEnable ()
		{
		UITools.Disable(inputSetupDialog);
		hasSavedSetup = false;
		var vr = GetComponent<VRInputSettings>();
		if (vr != null) vr.enabled = true;

		// Look for existing input file and read the json text

		string json;
		try
		 	{
			json = File.ReadAllText(Path.Combine(Application.persistentDataPath, fileName));
			}
		catch (Exception)
			{
			json = "";
			}

		// Convert the json to settings and apply them

		if (!string.IsNullOrEmpty(json))
			{
			try
				{
				InputSetupData data = JsonUtility.FromJson<InputSetupData>(json);
				if (data == null || data.mapping == null || data.settings == null)
					throw new FormatException("Missing input mapping or settings");

				// Copy settings to preserve current reference
				EdyCommonTools.ObjectUtility.CopyObjectOverwrite<InputSettings>(data.settings, ref InputManager.instance.settings);

				// Apply mapping
				Perrinn.Drive424.Drive424InputBindings.NormalizeLegacySetupActions(data.mapping);
                InputManager.instance.customizableMapping = data.mapping;
				InputManager.instance.ResetAllMappings();
				hasSavedSetup = data.mapping.bindings.Count > 0;
				}
			catch (Exception e)
				{
				Debug.LogWarning($"Could not load input settings: {e.Message}");
				}
			}

		// Apply default mapping if no actual bindings have been set

		if (InputManager.instance.customizableMapping == null || InputManager.instance.customizableMapping.bindings.Count == 0)
			{
			if (defaultMapping != null)
				{
				InputManager.instance.customizableMapping = defaultMapping.mapping;
				InputManager.instance.ResetAllMappings();
				}
			}
		}


	void Start ()
		{
		// Runtime installation also covers scenes delivered through Drive 424 content.
		if (GetComponent<VRInputSettings>() == null)
			gameObject.AddComponent<VRInputSettings>();
		}


	void Update ()
		{
		// Monitor hotkey

		if (enableHotKey && UnityInput.GetKeyDown(hotKey))
			OpenInputSetup();
		}


	void LateUpdate ()
		{
		if (isSetupOpen && !UITools.IsEnabled(activeDialog))
			FinishSetup();
		}


	public bool OpenInputSetup ()
		{
		if (!isActiveAndEnabled || isSetupOpen) return false;
		var dialog = presentationOverride ? presentationOverride : desktopPresentation ? desktopPresentation : inputSetupDialog;
		if (dialog == null || (dialog.transform.parent != null && !dialog.transform.parent.gameObject.activeInHierarchy)) return false;
		saveError = null;
		activeDialog = dialog;
		UITools.Enable(dialog);
		return true;
		}


	public void CloseInputSetup ()
		{
		if (!isSetupOpen) return;
		UITools.Disable(activeDialog);
		FinishSetup();
		}


	void OnDisable ()
		{
		CloseInputSetup();
		var vr = GetComponent<VRInputSettings>();
		if (vr != null) vr.enabled = false;
		}


	void FinishSetup ()
		{
		activeDialog = null;
        SaveCurrentInputSettings();
        }

    public void SaveCurrentInputSettings() {
        saveError=null;
		InputSetupData data = new InputSetupData()
			{
			mapping = InputManager.instance.customizableMapping,
			settings = InputManager.instance.settings,
			};

		string json = JsonUtility.ToJson(data, prettyPrint: true);
		string path = Path.Combine(Application.persistentDataPath, fileName);
		try
			{
			File.WriteAllText(path, json);
			hasSavedSetup = true;
			}
		catch (Exception e)
			{
			saveError = "Couldn't save controls. Check that your settings folder is writable, then try again.";
			Debug.LogWarning($"Error writing input settings to file: {e.Message}\nPath: [{path}]");
			}
		}
	}

}
