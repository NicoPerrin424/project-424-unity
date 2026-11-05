using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VersionCompatibility;

/// <summary>Visual roof-hatch removal for the new car, including the driving sandbox.</summary>
public class Perrinn424CadHatch : MonoBehaviour
{
    public const UnityKey ToggleKey = UnityKey.K;
    public const string ShortcutLabel = "K - Roof hatch";
    [SerializeField] GameObject[] parts;
    [SerializeField] bool fitted = true;
    public bool Fitted { get { return fitted; } }

    public static Perrinn424CadHatch Ensure(GameObject car)
    {
        var controller = car.GetComponentInChildren<Perrinn424CadHatch>(true);
        if (controller == null) controller = car.AddComponent<Perrinn424CadHatch>();
        if (controller.parts == null || controller.parts.Length == 0)
            controller.Configure(car.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Roof Hatch ")).Select(t => t.gameObject).ToArray());
        return controller;
    }

    public void Configure(GameObject[] visuals) { parts = visuals; SetFitted(fitted); }
    void OnEnable() { SetFitted(fitted); }

    public void SetFitted(bool value)
    {
        fitted = value;
        if (parts != null) foreach (var part in parts) if (part != null) part.SetActive(fitted);
    }

    public void Toggle() { SetFitted(!fitted); }

    void Update()
    {
        if (!UnityInput.GetKeyDown(ToggleKey)) return;
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && selected.GetComponent<InputField>() != null) return;
        Toggle();
    }
}
