using System;
using UnityEngine;

/// <summary>Translate the retained driver visuals by the measured eye displacement.</summary>
public class Perrinn424CadDriverPose : MonoBehaviour
{
    public static readonly Vector3 OriginalEye = new Vector3(0, .720f, -1.253f);
    public static readonly Vector3 NewEye = new Vector3(0, .744f, -1.328f);
    public static Vector3 Offset { get { return NewEye - OriginalEye; } }

    public static void Apply(Transform car)
    {
        var helmet = car.Find("Meshes/424_Helmet");
        var seat = car.Find("Meshes/Perrinn 424 V2/Cockpit/424_Seat_Low");
        if (helmet == null || seat == null)
            throw new InvalidOperationException("Cannot locate the retained helmet and seat.");
        // Absolute targets keep repeated initialization and scene rebuilds idempotent.
        SetCarPosition(car, helmet, new Vector3(0, .570f, -1.2542f) + Offset);
        SetCarPosition(car, seat, new Vector3(.150f, 0, 0) + Offset);
    }

    // Keep millimetre placement independent of the track's large world coordinates.
    public static Vector3 CarPosition(Transform car, Transform item)
    {
        return ParentToCar(car, item.parent).MultiplyPoint3x4(item.localPosition);
    }

    public static void SetCarPosition(Transform car, Transform item, Vector3 position)
    {
        item.localPosition = ParentToCar(car, item.parent).inverse.MultiplyPoint3x4(position);
    }

    static Matrix4x4 ParentToCar(Transform car, Transform parent)
    {
        var matrix = Matrix4x4.identity;
        for (var t = parent; t != car; t = t.parent)
        {
            if (t == null) throw new InvalidOperationException("Driver part is outside the car hierarchy.");
            matrix = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * matrix;
        }
        return matrix;
    }

    void OnEnable()
    {
        Apply(transform.name == "424 Onshape Body" ? transform.parent : transform);
    }
}
