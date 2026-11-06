using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VersionCompatibility;

/// <summary>Cycle roof-hatch and headrest removal for the new car, including the driving sandbox.</summary>
public class Perrinn424CadHatch : MonoBehaviour
{
    public const UnityKey ToggleKey = UnityKey.K;
    public const string ShortcutLabel = "K - Roof hatch / headrest";
    [SerializeField] GameObject[] parts;
    [SerializeField] bool fitted = true;
    [SerializeField] GameObject[] headrestParts;
    [SerializeField] bool headrestFitted = true;
    public bool Fitted { get { return fitted; } }
    public bool HeadrestFitted { get { return headrestFitted; } }

    public static Perrinn424CadHatch Ensure(GameObject car)
    {
        var controller = car.GetComponentInChildren<Perrinn424CadHatch>(true);
        if (controller == null) controller = car.AddComponent<Perrinn424CadHatch>();
        if (controller.parts == null || controller.parts.Length == 0)
            controller.Configure(car.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Roof Hatch ")).Select(t => t.gameObject).ToArray());
        if (controller.headrestParts == null || controller.headrestParts.Length == 0)
            controller.headrestParts = car.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Headrest_LOD")).Select(t => t.gameObject).ToArray();
        controller.SetHeadrestFitted(controller.headrestFitted);
        return controller;
    }

    public void Configure(GameObject[] visuals) { parts = visuals; SetFitted(fitted); }
    void OnEnable() { SetFitted(fitted); SetHeadrestFitted(headrestFitted); }

    public void SetFitted(bool value)
    {
        fitted = value;
        if (parts != null) foreach (var part in parts) if (part != null) part.SetActive(fitted);
    }

    public void SetHeadrestFitted(bool value)
    {
        headrestFitted = value;
        if (headrestParts != null) foreach (var part in headrestParts) if (part != null) part.SetActive(headrestFitted);
    }

    public void Toggle()
    {
        if (fitted) SetFitted(false);
        else if (headrestFitted) SetHeadrestFitted(false);
        else { SetFitted(true); SetHeadrestFitted(true); }
    }

    void Update()
    {
        if (!UnityInput.GetKeyDown(ToggleKey)) return;
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && selected.GetComponent<InputField>() != null) return;
        Toggle();
    }
}
