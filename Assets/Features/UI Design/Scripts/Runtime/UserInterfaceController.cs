using UnityEngine;
using Perrinn.Drive424;
using VehiclePhysics.UI;

namespace Perrinn424.UI
{
    public class UserInterfaceController : MonoBehaviour
    {
        [SerializeField]
        private RectTransform drivingMenuAnchor;
        [SerializeField]
        private InputSetupHandler drivingMenuInputSettings;

        private DesktopDrivingMenu drivingMenu;
        private float nextDrivingHud;

        internal bool BindTraffic(Drive424TrafficDisplay display) => drivingMenu?.BindTraffic(display) == true;

        private void OnEnable()
        {
            if (drivingMenuAnchor && drivingMenuInputSettings)
                drivingMenu = new DesktopDrivingMenu(drivingMenuAnchor, drivingMenuInputSettings);
        }

        private void OnDisable()
        {
            drivingMenu?.Dispose();
            drivingMenu = null;
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextDrivingHud) {
                nextDrivingHud=Time.unscaledTime+1;
                var car=Drive424DrivingVehicle.Resolve(Camera.main);
                if(car is Perrinn424CarController && car.isActiveAndEnabled)Drive424TrafficDisplay.Ensure(car.transform);
            }
            drivingMenu?.Update();
        }

    }
}
