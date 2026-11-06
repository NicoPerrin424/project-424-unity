//--------------------------------------------------------------
//      Vehicle Physics Pro: advanced vehicle physics kit
//          Copyright © 2011-2020 Angel Garcia "Edy"
//        http://vehiclephysics.com | @VehiclePhysics
//--------------------------------------------------------------

using UnityEngine;
using EdyCommonTools;
using VersionCompatibility;


namespace VehiclePhysics.Utility
{

public class ResetVR : MonoBehaviour
	{
	public UnityKey recenterKey = UnityKey.H;

	void Update ()
		{
		if (!UnityInput.GetKeyUp(recenterKey)) return;
		#if UNITY_2020_3_OR_NEWER
		// The modern camera owns the hold guide and captures its offset on release.
		// A second subsystem reset would invalidate that freshly captured offset.
		foreach (var camera in FindObjectsOfType<VRCamera>())
			if (camera.isActiveAndEnabled && camera.recenterKey == recenterKey) return;
		#endif
		VrUtility.Recenter();
		}
	}

}
