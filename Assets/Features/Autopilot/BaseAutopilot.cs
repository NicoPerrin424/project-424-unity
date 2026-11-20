using System;
using VehiclePhysics;

namespace Perrinn424.AutopilotSystem
{
    public abstract class BaseAutopilot : VehicleBehaviour, IPIDInfo
    {
        public bool CanActivate => Perrinn.Drive424.Drive424AutopilotPermission.Allowed(vehicle);

        public void RefreshAvailability()
        {
            if (IsOn && !CanActivate) SetStatus(false);
        }

        public bool IsOn { get; private set; }
        public event Action<bool> OnStatusChanged;

        public abstract bool IsStartup { get; }

        public abstract float Error { get; }

        public abstract float P { get; }
        public abstract float I { get; }

        public abstract float D { get; }

        public abstract float PID { get; }

        public abstract float MaxForceP { get; }

        public abstract float MaxForceD { get; }
        public virtual bool HasReference => true;
        public abstract float DeltaTime { get;}
        public abstract float PlayingTime { get; }
        public abstract float Duration { get; }
        public abstract long Timestamp { get; }

        public void ToggleStatus()
        {
            SetStatus(!IsOn);
        }

        protected virtual void SetStatus(bool isOn)
        {
            IsOn = isOn;
            OnStatusChanged?.Invoke(IsOn);
        }
    } 
}
