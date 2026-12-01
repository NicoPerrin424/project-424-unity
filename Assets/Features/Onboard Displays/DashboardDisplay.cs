
﻿using Perrinn424.AutopilotSystem;
using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics;
using VehiclePhysics.Timing;


namespace Perrinn424
{
    public class DashboardDisplay : VehicleBehaviour
    {
        public float screenFPS = 5f;

        [Header("Min Speed Display")]
        public bool enableMinSpeedDisplay = false;
        public float windowSeconds = 4.0f;
        public float setMinSpeed = 10.0f;

        [Header("Display Channel")]
        public Text speedMps;
        public Text speedKph;
        public Text gear;
        //public Text frontMGURpm;
        //public Text rearMGURpm;
        public Text totalElecPower;
        public Image drsImage;
        public Image frontPowerCutImage;
        public Image rearPowerCutImage;
        public Image autopilotImage;
        public Text minIndicator;
        //public Text elecTorqueBal;
        //public Text mechTorqueBal;
        public Text timeDifference;
        public Text batterySOC;
        public Text batteryCapacity;

        [Header("Collision Display")]
        // Only the lap delta group; speed, gear and DRS stay active during a penalty.
        public GameObject normalDisplay;
        public GameObject collisionDisplay;
        public Image collisionBar;
        public Text collisionCountdown;
        public Text drsLabel;
        public Image deltaBar;
        public Image deltaZeroMarker;
        [Min(.01f)] public float deltaBarRangeSeconds = 1f;

        [Header("Race start")]
        public Image[] raceLights = new Image[0];
        public GameObject drivingIndicators;
        Rigidbody m_raceBody;
        const float RaceLightDismissSpeedMps = 10f / 3.6f;
        int m_raceReds;
        bool m_raceGreen, m_raceLightsDismissed;

        // Updated by the same presentation call as the race HUD, without the
        // numeric readouts' refresh interval or a second countdown clock.
        public void ShowRaceLights(int reds, bool green)
        {
            m_raceReds = reds;
            m_raceGreen = green;
            if (reds <= 0 && !green) m_raceLightsDismissed = false;
            RefreshRaceLights();
        }

        void RefreshRaceLights()
        {
            bool active = m_raceReds > 0 || m_raceGreen;
            // Allow settling and creeping through green. Latch departure above
            // 10 km/h so braking back to a stop cannot bring the lights back.
            if (active && m_raceBody && Vector3.ProjectOnPlane(m_raceBody.velocity, Vector3.up).sqrMagnitude
                > RaceLightDismissSpeedMps * RaceLightDismissSpeedMps)
                m_raceLightsDismissed = true;
            bool visible = active && !m_raceLightsDismissed;
            if (drivingIndicators && drivingIndicators.activeSelf == visible)
            {
                drivingIndicators.SetActive(!visible);
                m_elapsed = float.MaxValue;
            }
            for (int i = 0; i < raceLights.Length; i++)
            {
                var light = raceLights[i];
                if (!light) continue;
                light.enabled = visible;
                light.color = m_raceGreen ? new Color32(16, 220, 80, 255)
                    : i < m_raceReds ? new Color32(255, 64, 80, 255) : new Color32(52, 69, 82, 255);
            }
        }

        static readonly Color DeltaAhead = new Color32(16, 220, 80, 255);
        static readonly Color DeltaBehind = new Color32(255, 64, 80, 255);
        static readonly Color DeltaNeutral = new Color32(244, 246, 248, 255);


        float m_maxSpeed = float.MinValue;
        float m_minSpeed = float.MaxValue;
        float m_minSpdTime;
        bool m_minSpdWindow = false;
        bool m_setMinSpdTrigger = false;

        float m_elapsed;
        bool m_lapStarted;
        LapTimer m_lapTimer = null;
        BaseAutopilot m_autopilot;
        Battery m_battery;
        Perrinn424CollisionPenalty m_collisionPenalty;
        Text m_penaltyLabel;
        bool m_showingCollision;
        Perrinn424CarController m_car;
        float m_frontCutPhase;
        float m_rearCutPhase;
        int m_penaltyTenths = -1;

        public override void OnEnableVehicle ()
        {
            m_raceBody = vehicle.GetComponent<Rigidbody>();
            ShowRaceLights(0, false);
            m_car = vehicle as Perrinn424CarController;
            m_lapTimer = FindObjectOfType<LapTimer>();
            m_autopilot = vehicle.GetComponentInChildren<BaseAutopilot>();
            m_battery = vehicle.GetComponentInChildren<Battery>();
            m_collisionPenalty = vehicle.GetComponent<Perrinn424CollisionPenalty>();
            m_penaltyLabel = collisionDisplay ? collisionDisplay.transform.Find("Collision")?.GetComponent<Text>() : null;

            if (m_lapTimer != null)
            {
                m_lapTimer.onBeginLap += BeginLap;
                m_lapStarted = false;
            }
            else
            {
                m_lapStarted = true;
            }
        }

        public override void OnDisableVehicle ()
        {
            ShowRaceLights(0, false);
            m_raceBody = null;
            if (m_lapTimer != null)
                m_lapTimer.onBeginLap -= BeginLap;
            ShowCollision(false);
            UpdatePowerCutBars(0f, 0f);
        }

        public override void UpdateVehicle ()
        {
            RefreshRaceLights();
            float remaining = m_collisionPenalty != null ? m_collisionPenalty.RemainingSeconds : 0;
            ShowCollision(remaining > 0);
            bool showCut = !m_showingCollision && m_car != null;
            UpdatePowerCutBars(showCut ? m_car.FrontPowerCutFraction : 0f, showCut ? m_car.RearPowerCutFraction : 0f);
            if (m_showingCollision)
            {
                UpdatePenaltyBar(remaining);
                if (m_penaltyLabel) m_penaltyLabel.text = m_collisionPenalty.PenaltyLabel;
            }
            m_elapsed += Time.deltaTime;
            if (m_elapsed > 1 / screenFPS)
            {
                m_elapsed = 0;

                int[] vehicleData = vehicle.data.Get(Channel.Vehicle);
                int[] custom = vehicle.data.Get(Channel.Custom);
                float speed = vehicleData[VehicleData.Speed] / 1000.0f;

                if (speed > setMinSpeed)
                {
                    m_setMinSpdTrigger = true;
                }
                else
                {
                    m_setMinSpdTrigger = false;
                    m_minSpdWindow = false;
                    m_maxSpeed = float.MinValue;
                    m_minSpeed = float.MaxValue;
                }

                // Speed in m/s & minimum speed window
                if (IsAvailable(speedMps))
                {
                    if (m_minSpeed > speed && m_setMinSpdTrigger)
                    {
                        m_minSpeed = speed;
                        StartTimer();
                        m_minSpdWindow = true;

                        if (minIndicator != null)
                            minIndicator.enabled = false;
                    }

                    if (m_maxSpeed < speed)
                    {
                        m_maxSpeed = speed;
                    }

                    if (m_minSpdWindow && enableMinSpeedDisplay)
                    {
                        float systemTime = Time.time;
                        if (systemTime - m_minSpdTime > windowSeconds)
                        {
                            m_minSpdWindow = false;
                            m_maxSpeed = float.MinValue;
                        }
                        else
                        {
                            speedMps.text = m_minSpeed.ToString("0");
                        }

                        if (systemTime - m_minSpdTime > 0.02f)
                        {
                            if (minIndicator != null)
                                minIndicator.enabled = true;
                        }
                    }
                    else
                    {
                        m_minSpeed = m_maxSpeed - 1;
                        speedMps.text = speed.ToString("0");
                        if (minIndicator != null)
                            minIndicator.enabled = false;
                    }
                }

                // Speed in kph
                if (IsAvailable(speedKph)) // km/hour
                    speedKph.text = (speed * 3.6f).ToString("0");

                // Gear
                if (IsAvailable(gear))
                {
                    int gearId = vehicleData[VehicleData.GearboxGear];
                    bool switchingGear = vehicleData[VehicleData.GearboxShifting] != 0;

                    if (gearId == 0)
                        gear.text = switchingGear && !m_showingCollision ? " " : "N";
                    else
                    if (gearId > 0)
                        gear.text = "D"; //gearId.ToString();
                    else
                    {
                        if (gearId == -1)
                            gear.text = "R";
                        else
                            gear.text = "R" + (-gearId).ToString();
                    }
                }

                // DRS signal

                if (IsAvailable(drsImage))
                {
                    // drsImage.color = new Color32(255, 255, 255, (byte) (m_drsPosition * 255));
                    float drsPosition = vehicle.data.Get(Channel.Custom, Perrinn424Data.DrsPosition) / 1000.0f;
                    if (drsLabel != null)
                        drsLabel.color = drsPosition > 0f ? new Color32(8, 24, 40, 255) : new Color32(170, 183, 197, 255);
                    if (drsPosition > 0f)
                        drsImage.color = new Color32(255, 255, 255, 255);
                    else
                        drsImage.color = new Color32(255, 255, 255, 0);
                }

                // AUTOPILOT signal
                if (IsAvailable(autopilotImage) && m_autopilot != null)
                {
                    byte alpha = (m_autopilot != null && m_autopilot.IsOn) ? (byte)255 : (byte)0;
                    autopilotImage.color = new Color32(255, 255, 255, alpha);
                }

                // Power and battery data
                if (m_battery != null)
                {
                    if (IsAvailable(totalElecPower))
                        totalElecPower.text = m_battery.Power.ToString("+0;-0");

                    if (IsAvailable(batterySOC))
                        batterySOC.text = string.Format("{0:0.00}", m_battery.StateOfCharge * 100f);

                    if (IsAvailable(batteryCapacity))
                        batteryCapacity.text = m_battery.NetEnergy.ToString("0.00");
                }

                // Time Difference with the Best Lap
                if (IsAvailable(timeDifference))
                {
                    if (m_lapStarted)
                    {
                        if (m_autopilot != null && m_autopilot.HasReference)
                        {
                            float deltaTime = Mathf.Clamp(m_autopilot.DeltaTime, -42.4f, 42.4f);
                            UpdateDelta(deltaTime);
                        }
                        else
                        {
                            UpdateDelta(null);
                        }
                    }
                    else
                    {
                        UpdateDelta(null);
                        timeDifference.text = " 0.00";
                    }
                }
            }
        }

        void UpdatePowerCutBars(float frontCut, float rearCut)
        {
            UpdatePowerCutBar(frontPowerCutImage, frontCut, ref m_frontCutPhase);
            UpdatePowerCutBar(rearPowerCutImage, rearCut, ref m_rearCutPhase);
        }

        static void UpdatePowerCutBar(Image bar, float cut, ref float phase)
        {
            if (bar == null) return;

            if (cut > 0f && cut < 1f)
            {
                float frequency = Mathf.Lerp(0.8f, 2.8f, cut);
                bar.enabled = phase < 0.5f;
                phase = Mathf.Repeat(phase + Time.deltaTime * frequency, 1f);
            }
            else
            {
                phase = 0f;
                bar.enabled = cut >= 1f;
            }
        }

        // A missing reference never leaves a stale signed delta or coloured bar.
        void UpdateDelta(float? delta)
        {
            bool available = delta.HasValue && !float.IsNaN(delta.Value) && !float.IsInfinity(delta.Value);
            float value = available ? delta.Value : 0f;
            timeDifference.text = available ? value.ToString("+0.00;-0.00") : "--.--";
            timeDifference.color = value < 0 ? DeltaAhead : value > 0 ? DeltaBehind : DeltaNeutral;
            if (deltaZeroMarker != null) deltaZeroMarker.enabled = available;
            if (deltaBar == null) return;
            deltaBar.enabled = available && value != 0;
            float extent = Mathf.Clamp01(Mathf.Abs(value) / Mathf.Max(.01f, deltaBarRangeSeconds)) * .5f;
            var rect = deltaBar.rectTransform;
            rect.anchorMin = new Vector2(value < 0 ? .5f - extent : .5f, 0);
            rect.anchorMax = new Vector2(value > 0 ? .5f + extent : .5f, 1);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            deltaBar.color = timeDifference.color;
        }

        void UpdatePenaltyBar(float remaining)
        {
            int tenths = Mathf.RoundToInt(Mathf.Max(0, remaining) * 10);
            if (collisionCountdown != null && tenths != m_penaltyTenths)
            {
                m_penaltyTenths = tenths;
                collisionCountdown.text = (tenths / 10f).ToString("0.0");
            }
            if (collisionBar == null) return;
            float fraction = Mathf.Clamp01(remaining / Perrinn424CollisionPenalty.MaximumTrackPenaltySeconds);
            collisionBar.rectTransform.anchorMax = new Vector2(fraction, 1f);
        }

        void ShowCollision(bool show)
        {
            if (normalDisplay == null || collisionDisplay == null || collisionBar == null) return;
            if (m_showingCollision != show)
                m_elapsed = float.MaxValue; // Refresh normal values immediately when the warning ends.
            m_showingCollision = show;
            if (normalDisplay.activeSelf == show) normalDisplay.SetActive(!show);
            if (collisionDisplay.activeSelf != show) collisionDisplay.SetActive(show);
        }

        void StartTimer()
        {
            m_minSpdTime = Time.time;
        }

        void BeginLap ()
        {
            m_lapStarted = true;
        }

        string GetBalanceStr(float front, float rear)
        {
            // This also covers front == rear == 0
            if (front == rear) return "50.0";
            if (front != 0.0f && rear != 0.0f && Mathf.Sign(front) != Mathf.Sign(rear)) return "-  ";

            return (front / (front + rear) * 100).ToString("0.0");
        }

        static bool IsAvailable(Behaviour element)
        {
            return element != null && element.isActiveAndEnabled;
        }
    }

}
