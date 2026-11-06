using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VersionCompatibility;

/// <summary>Cycle roof-hatch and headrest removal for the new car, including the driving sandbox.</summary>
public class Perrinn424CadHatch : MonoBehaviour
{
    public const UnityKey ToggleKey = UnityKey.K;
    public const float RemovalSpeedLimitKph = 5f;
    const float RemovalSpeedLimit = RemovalSpeedLimitKph / 3.6f;
    public const string ShortcutLabel = "K - Roof hatch / headrest (below 5 km/h)";
    [SerializeField] GameObject[] parts;
    [SerializeField] bool fitted = true;
    [SerializeField] GameObject[] headrestParts;
    [SerializeField] bool headrestFitted = true;
    Rigidbody carBody;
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
    void OnEnable()
    {
        carBody = GetComponentInParent<Rigidbody>();
        SetFitted(fitted);
        SetHeadrestFitted(headrestFitted);
    }

    void OnDisable() { RestoreBoth(); }

    // Allow low-speed physics noise, including reverse and sideways movement, using
    // the rounded dashboard speed. A missing body locks removal during Play.
    bool RestoreWhileMoving()
    {
        if (!Application.isPlaying) return false;
        if (carBody == null) carBody = GetComponentInParent<Rigidbody>();
        if (carBody != null && carBody.velocity.sqrMagnitude < RemovalSpeedLimit * RemovalSpeedLimit) return false;
        if (!fitted || !headrestFitted) RestoreBoth();
        return true;
    }

    void RestoreBoth()
    {
        fitted = true;
        headrestFitted = true;
        ApplyParts();
    }

    void ApplyParts()
    {
        if (parts != null) foreach (var part in parts) if (part != null) part.SetActive(fitted);
        if (headrestParts != null) foreach (var part in headrestParts) if (part != null) part.SetActive(headrestFitted);
    }

    void FixedUpdate() { RestoreWhileMoving(); }

    public void SetFitted(bool value)
    {
        if (RestoreWhileMoving()) return;
        fitted = value;
        ApplyParts();
    }

    public void SetHeadrestFitted(bool value)
    {
        if (RestoreWhileMoving()) return;
        headrestFitted = value;
        ApplyParts();
    }

    public void Toggle()
    {
        if (RestoreWhileMoving()) return;
        if (fitted) SetFitted(false);
        else if (headrestFitted) SetHeadrestFitted(false);
        else { SetFitted(true); SetHeadrestFitted(true); }
    }

    void Update()
    {
        if (RestoreWhileMoving()) return;
        if (!UnityInput.GetKeyDown(ToggleKey)) return;
        var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected != null && selected.GetComponent<InputField>() != null) return;
        Toggle();
    }
}
