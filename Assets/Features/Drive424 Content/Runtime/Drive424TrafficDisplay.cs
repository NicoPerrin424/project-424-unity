using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace Perrinn.Drive424
{
    /// <summary>Read-only nine-car awareness list shared by VR and monitor driving.</summary>
    [DefaultExecutionOrder(1000)]
    public sealed class Drive424TrafficDisplay : MonoBehaviour
    {
        const int MaxCars = Drive424LiveConnection.Capacity - 1;
        const int DriverNameX = 42, DriverNameWidth = 144;
        internal const int PanelWidth = 346;
        internal const int PanelHeight = 900;
        sealed class Car {
            public Transform Pose;
            public Drive424PairClient Peer;
            public uint PeerEpoch;
            public Drive424TrafficDriver Driver;
            public Func<bool> Fresh;
            public Drive424PairCollisions Collisions;
            public Drive424PairInput Input;
            public Texture2D Avatar;
            public string AvatarIdentity;
            public string GapText = "—";
            public float GapSeconds = float.NaN;
            public double GapAt;
        }
        readonly Dictionary<string, Car> cars = new Dictionary<string, Car>();
        readonly Dictionary<string, Texture2D> avatarCache = new Dictionary<string, Texture2D>();
        readonly HashSet<string> avatarAttempts = new HashSet<string>();
        readonly Dictionary<string,Texture2D> replayAvatars=new Dictionary<string,Texture2D>();
        readonly HashSet<string> replayAvatarAttempts=new HashSet<string>();
        Func<bool> replayAvatarBudget;
        Dictionary<string,Texture2D> CurrentAvatars=>replayClock!=null?replayAvatars:avatarCache;
        HashSet<string> CurrentAvatarAttempts=>replayClock!=null?replayAvatarAttempts:avatarAttempts;
        static string AvatarKey(Drive424TrafficDriver driver) => !string.IsNullOrEmpty(driver.liveLeaseId)
            ? "live\n" + driver.liveSessionId + "\n" + driver.liveSlot + "\n" + driver.liveLeaseId
            : "photo\n" + driver.accountUid + "\n" + driver.avatarUrl;
        void RefreshAvatar(Car car) {
            car.AvatarIdentity = AvatarKey(car.Driver);
            CurrentAvatars.TryGetValue(car.AvatarIdentity, out car.Avatar);
        }

        readonly Drive424TrafficSelection selection = new Drive424TrafficSelection();
        readonly Text[] names = new Text[MaxCars], gaps = new Text[MaxCars], initials = new Text[MaxCars];
        readonly Drive424TrafficStatusIcon[][] indicators = new Drive424TrafficStatusIcon[MaxCars][];
        readonly RawImage[] photos = new RawImage[MaxCars];
        readonly GameObject[] rows = new GameObject[MaxCars];
        readonly string[] rowIds = new string[MaxCars];
        readonly int[] rowSides = new int[MaxCars];
        Action<string> replaySelect;
        public void SetReplaySelection(Action<string> select) { replaySelect=select; }
        void SelectReplayRow(int row) { if(replayClock!=null && rowIds[row]!=null)replaySelect?.Invoke(rowIds[row]); }
        string ownName;
        UnityWebRequest avatarRequest;
        Drive424RecordingAccess avatarAccess;
        Text sessionLabel;
        Image sessionIndicator;
        string sessionPhase = "solo";
        Drive424SetupDisplay setupDisplay;
        float sessionNoticeUntil;
        Transform owner;
        DashboardDisplay raceDashboard;
        Transform replayObserver;
        Func<double> replayClock;
        string drivingName;
        double CurrentTime => replayClock?.Invoke() ?? Drive424PairClient.Now;
        public void SetReplayObserver(Transform pose,string name,Func<double> clock,Func<bool> avatarBudget=null) {
            if(replayObserver!=pose || (replayClock==null)!=(clock==null))nextGapRefresh=0;
            string nextName=pose?name:drivingName;
            bool changed=ownName!=nextName || (replayClock==null)!=(clock==null);
            if ((replayClock == null) != (clock == null) && avatarRequest != null) avatarRequest.Abort();
            replayObserver=pose;replayClock=clock;replayAvatarBudget=avatarBudget;ownName=nextName;
            foreach(var row in rows)if(row) {
                row.GetComponent<Button>().interactable=clock!=null;
                row.GetComponent<Image>().raycastTarget=clock!=null;
            }
            if(ownPositionText)ownPositionText.color=clock!=null?DrivingMenuStyle.Accent:new Color32(203,212,222,255);
            if(changed)RefreshOwnPosition();ShowSession(sessionPhase);
        }
        Autopilot autopilot;
        RecordedLap reference;
        Drive424TrafficTrace trace;
        Canvas canvas;
        RectTransform panel;
        float nextRefresh;
        double nextGapRefresh;
        public const double GapRefreshSeconds=.2, GapMaximumAge=.45;
        RectTransform desktopMount, vrMount;
        Material vrMaterial;
        bool Mounted => vrMount || desktopMount;
        public static Drive424TrafficDisplay Ensure(Transform drivingCar) {
            var display=drivingCar.GetComponent<Drive424TrafficDisplay>();
            if(display){if(!display.canvas && display.enabled)display.Initialize(drivingCar);return display;}
            var created=drivingCar.gameObject.AddComponent<Drive424TrafficDisplay>();created.Initialize(drivingCar);return created;
        }
        public void ShowSession(string phase) {
            sessionPhase = phase;
            if (!sessionLabel) return;
            if(replayObserver){sessionLabel.text="Replay";sessionIndicator.color=new Color32(0,235,235,255);return;}
            sessionLabel.text = phase == "active" ? "Session connected"
                : phase == "joining" ? "Joining session…"
                : phase == "reconnecting" ? "Reconnecting…"
                : phase == "disconnected" ? "Session disconnected" : "Driving solo";
            sessionIndicator.color = phase == "active" ? new Color32(16,185,129,255)
                : phase == "joining" || phase == "reconnecting" ? new Color32(229,196,119,255)
                : phase == "disconnected" ? new Color32(252,165,165,255) : new Color32(170,183,197,255);
        }
        public void EndSession(bool showCancellation) {
            if (raceDashboard) raceDashboard.ShowRaceLights(0, false);
            ShowSession("disconnected");
            if(showCancellation)sessionNoticeUntil=Time.unscaledTime+5;
            else ShowRace(null,0,false);
        }
        public void Initialize(Transform drivingCar, string displayName = null) {
            owner = drivingCar;
            raceDashboard = drivingCar.GetComponentInChildren<DashboardDisplay>(true);
            ownName = displayName ?? drivingCar.GetComponent<Drive424DriverLabel>()?.DisplayName;drivingName=ownName;
            autopilot = owner.GetComponentInChildren<Autopilot>();
            Build();
            BindDesktop();
        }

        void Start()
        {
            if (!desktopMount) BindDesktop();
        }

        void BindDesktop()
        {
            var ui = FindObjectOfType<UserInterfaceController>();
            if (ui) ui.BindTraffic(this);
        }
        // ID is the session's car slot, deliberately independent of the person's account ID.
        public void Register(string id, Transform pose, Drive424TrafficDriver driver, Func<bool> fresh) {
            Remove(id);
            if (cars.Count >= MaxCars || !pose || driver == null) return;
            var car = new Car { Pose = pose, Driver = driver, Fresh = fresh, Collisions = pose.GetComponent<Drive424PairCollisions>(), Input=pose.GetComponent<Drive424PairInput>() };
            RefreshAvatar(car);
            cars.Add(id, car);
        }
        public void RegisterPeer(string id, Drive424PairClient peer, Drive424TrafficDriver driver) {
            if(peer==null || !peer.HasSnapshot)return;
            if(!cars.TryGetValue(id,out var car)) {
                if(cars.Count>=MaxCars)return;
                car=new Car();cars.Add(id,car);
            }
            if(car.Peer!=peer || car.PeerEpoch!=peer.ReferenceEpoch) {
                car.GapSeconds=float.NaN;car.GapText="—";car.GapAt=0;
            }
            car.PeerEpoch=peer.ReferenceEpoch;
            car.Peer=peer;car.Driver=driver??new Drive424TrafficDriver{displayName="Driver"};
            RefreshAvatar(car);
            car.Fresh=()=>peer.Running && peer.HasFreshSnapshot;
        }
        public void BindClone(string id, Transform pose) {
            if(!cars.TryGetValue(id,out var car))return;
            car.Pose=pose;car.Input=pose?pose.GetComponent<Drive424PairInput>():null;
            car.Collisions=pose?pose.GetComponent<Drive424PairCollisions>():null;
        }
        static bool Present(Car car) => car.Peer!=null ? car.Peer.Running && car.Peer.HasSnapshot : car.Pose;
        static bool MotionAvailable(Car car,double now) => car.Peer!=null
            ?car.Peer.Presentation.Resolve(car.Peer,now).Available:car.Fresh?.Invoke()==true;
        public void Remove(string id) {
            if (!cars.TryGetValue(id, out var old)) return;
            cars.Remove(id);
        }
        public bool TryGetGap(string id, double now, out float gap)
        {
            gap=float.NaN;
            if(!cars.TryGetValue(id,out var car) || !Present(car) || car.Fresh?.Invoke()!=true
                || (autopilot?autopilot.recordedLap:null)!=reference || now<car.GapAt || now-car.GapAt>GapMaximumAge
                || float.IsNaN(car.GapSeconds) || float.IsInfinity(car.GapSeconds))return false;
            gap=car.GapSeconds;return true;
        }
        void Update() {
            if (!canvas || !owner) return;
            if (!ReferenceEquals(avatarAccess, Drive424RecordingAccess.Current)) {
                if (avatarRequest != null) avatarRequest.Abort();
                ClearAvatars(); avatarAccess = Drive424RecordingAccess.Current; nextRefresh = 0;
            }
            if (avatarRequest != null && avatarAccess != null && !avatarAccess.Valid) avatarRequest.Abort();
            if(sessionNoticeUntil>0 && Time.unscaledTime>=sessionNoticeUntil){sessionNoticeUntil=0;ShowRace(null,0,false);}
            // Peer presence is independent of clone creation and presentation.
            bool present = false;
            foreach (var car in cars.Values) if (Present(car)) { present = true; break; }
            bool visible = sessionLabel != null || setupDisplay != null || raceStatus != null || present && Time.timeScale > 0;
            canvas.enabled = visible && !Mounted;
            panel.gameObject.SetActive(visible);
            bool removed = false;
            for (int i = 0; i < rows.Length; i++)
                if (rowIds[i] != null && (!cars.TryGetValue(rowIds[i], out var shown) || !Present(shown))) {
                    removed |= rows[i].activeSelf;
                    rows[i].SetActive(false);
                }
            if (!visible) return;
            if (Time.unscaledTime < nextRefresh) {
                if (removed) LayoutRows();
                UpdateRowStatus();
                UpdateAvailabilityIndicators();
                return;
            }
            setupDisplay?.Refresh();
            nextRefresh = Time.unscaledTime + 1; // Never catch up missed refreshes.
            selection.Clear();
            foreach(var pair in cars) {
                var car=pair.Value;if(!Present(car))continue;
                selection.Consider(new Drive424TrafficEntry {Id=pair.Key,Driver=car.Driver,Gap=car.GapSeconds});
            }
            selection.Complete();
            for (int i = 0; i < MaxCars; i++) {
                var entry = selection.Rows[i];
                string id = entry.HasValue ? entry.Value.Id : null;
                if(rowIds[i]!=id)rowSides[i]=0;
                rowIds[i] = id;
                rows[i].SetActive(entry.HasValue);
                if (!entry.HasValue) continue;
                var value = entry.Value;
                string name = string.IsNullOrWhiteSpace(value.Driver.displayName) ? "Driver" : value.Driver.displayName;
                names[i].text = name;
                initials[i].text = Initials(name);
                var car = cars[value.Id];
                RefreshAvatar(car);
                var access = Drive424RecordingAccess.Current;
                bool livePhoto = !string.IsNullOrEmpty(car.Driver.liveLeaseId);
                bool permitted = access != null && access.Valid && (!livePhoto || access.trackId == car.Driver.liveTrackId);
                bool hasSource = (access == null || access.Valid) && (livePhoto ? permitted : SafeAvatar(car.Driver.avatarUrl));
                if (hasSource && !car.Avatar && avatarRequest == null && !CurrentAvatarAttempts.Contains(car.AvatarIdentity)
                    && CurrentAvatarAttempts.Count < (permitted || replayClock != null ? 320 : MaxCars)) {
                    // Reserve once per immutable identity, including failures and in-flight downloads.
                    CurrentAvatarAttempts.Add(car.AvatarIdentity);
                    bool budget = replayClock != null && replayAvatarBudget != null ? replayAvatarBudget()
                        : !permitted || access.TakeAvatarRead();
                    if (budget) StartCoroutine(LoadAvatar(car.Driver, car.AvatarIdentity, permitted ? access : null));
                }
                var avatar = car.Avatar;
                photos[i].texture = avatar; photos[i].enabled = avatar;
                initials[i].enabled = !avatar;
            }
            UpdateRowStatus();
            LayoutRows();
            UpdateAvailabilityIndicators();
        }

        void LateUpdate() => RefreshGaps(CurrentTime);
        void RefreshGaps(double now)
        {
            if(double.IsNaN(now)||double.IsInfinity(now))return;
            if(!owner || cars.Count==0 || Time.timeScale<=0 && !replayObserver)return;
            if(now<nextGapRefresh)return;
            nextGapRefresh=now+GapRefreshSeconds; // 5 Hz, no catch-up; UI layout/avatar work remains 1 Hz.
            var current=autopilot?autopilot.recordedLap:null;
            if(current!=reference){reference=current;trace=current?new Drive424TrafficTrace(current):null;}
            float ownTime=0;
            bool ownValid=trace!=null && trace.TryTime(replayObserver?replayObserver.position:owner.position,out ownTime);
            foreach(var car in cars.Values) {
                float gap=float.NaN;
                Vector3 position=car.Pose?car.Pose.position:Vector3.zero;
                bool available=car.Fresh?.Invoke()==true;
                if(car.Peer!=null) {
                    var motion=car.Peer.Presentation.Resolve(car.Peer,now);
                    available=motion.Available;position=motion.Target.position;
                }
                if(available && ownValid && trace.TryTime(position,out float otherTime))
                    gap=Drive424TrafficTrace.Gap(ownTime,otherTime,reference.lapTime);
                car.GapSeconds=gap;car.GapAt=now;car.GapText=Drive424TrafficTrace.FormatGap(gap);
            }
        }

        void UpdateRowStatus() {
            bool regroup = false;
            for (int i = 0; i < rows.Length; i++) {
                if (!rows[i].activeSelf) continue;
                var car = cars[rowIds[i]];
                bool fresh = (sessionPhase == "active" || sessionPhase == "solo") && MotionAvailable(car,CurrentTime);
                // Never show an old numeric gap after a stale interval, even if
                // fresh packets return before the next bounded gap projection.
                if (!fresh) {car.GapText = "—";car.GapSeconds=float.NaN;}
                bool coasting=car.Peer!=null && !car.Peer.HasFreshSnapshot && fresh;
                gaps[i].text = fresh ? (coasting && car.GapText!="—"?"≈ ":"")+car.GapText : "…";
                int side = fresh && !float.IsNaN(car.GapSeconds) && !float.IsInfinity(car.GapSeconds)
                    ? (Mathf.Abs(car.GapSeconds)<.05f && rowSides[i]!=0 ? rowSides[i] : car.GapSeconds<0 ? -1 : 1) : 0;
                regroup |= side!=rowSides[i];rowSides[i]=side;
            }
            if(regroup)LayoutRows();
        }

        void UpdateAvailabilityIndicators() {
            double now = Time.unscaledTimeAsDouble;
            for (int i = 0; i < rows.Length; i++) {
                if (!rows[i].activeSelf) continue;
                var car=cars[rowIds[i]];var gate=car.Collisions;var input=car.Input;
                bool physics=input && input.PhysicsActive;
                indicators[i][0].enabled=physics && gate && gate.IsColliding && !gate.ShowCollisionDisabled(now);
                indicators[i][1].enabled=physics;
                indicators[i][2].enabled=car.Pose && (!input || input.PresentationVisible);
            }
        }

        Text raceLabel;
        readonly Image[] raceLights = new Image[5];
        GameObject racePanel;
        Texture2D lightTexture;
        Sprite lightSprite;
        string raceStatus;
        Drive424RaceAudio raceAudio;
        public void ShowRace(string label, int reds, bool green, string cue = null, bool showUnlitLights = false) {
            if (raceDashboard) raceDashboard.ShowRaceLights(label != null ? reds : 0, label != null && green, label != null && showUnlitLights);
            sessionNoticeUntil=0;
            bool relayout = (raceStatus == null) != (label == null);
            raceStatus = label;
            raceAudio?.Step(cue, green);
            if (!racePanel) return;
            racePanel.SetActive(label != null);
            raceLabel.text = label ?? "";
            if (relayout) LayoutRows();
            for (int i = 0; i < raceLights.Length; i++)
                raceLights[i].color = green ? new Color32(16,185,129,255)
                    : i < reds ? new Color32(239,68,68,255) : new Color32(52,69,82,255);
        }
        Text ownPositionText;
        GameObject ownPosition, unknownDivider;
        void RefreshOwnPosition()
        {
            if(!ownPositionText)return;
            var nameInfo=new System.Globalization.StringInfo((ownName??"").Trim());
            string name=nameInfo.LengthInTextElements>18?nameInfo.SubstringByTextElements(0,18)+"…":nameInfo.String;
            ownPositionText.text=replayClock!=null?(string.IsNullOrWhiteSpace(name)?"Driver":name)
                :string.IsNullOrWhiteSpace(name)?"You":name+" · You";
            float width=Mathf.Min(PanelWidth-32,Mathf.Ceil(ownPositionText.preferredWidth)+20);
            float line=(PanelWidth-width)*.5f-8;
            Rect(ownPositionText.rectTransform,(PanelWidth-width)*.5f,0,width,24);
            var left=ownPosition.transform.Find("Left rule") as RectTransform;
            var right=ownPosition.transform.Find("Right rule") as RectTransform;
            if(left)Rect(left,8,11,line,1);if(right)Rect(right,PanelWidth-8-line,11,line,1);
        }
        void Build() {
            var root = new GameObject("Relative traffic", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(owner, false);
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            canvas.enabled = false;
            raceAudio = new Drive424RaceAudio(root);
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            var content = new GameObject("Traffic list", typeof(RectTransform));
            panel = (RectTransform)content.transform;
            content.SetActive(false);
            ownPosition = new GameObject("Your position", typeof(RectTransform), typeof(Image));
            ownPosition.transform.SetParent(panel,false);
            var markerBackground=ownPosition.GetComponent<Image>();
            markerBackground.color=new Color32(24,35,43,255);markerBackground.raycastTarget=false;
            ownPositionText=Label(ownPosition.transform,"You",0,0,PanelWidth,24,14,TextAnchor.MiddleCenter);
            ownPositionText.color=new Color32(203,212,222,255);
            Divider(ownPosition.transform,"Left rule",8,11,0);
            Divider(ownPosition.transform,"Right rule",PanelWidth-8,11,0);
            RefreshOwnPosition();
            ownPosition.SetActive(false);
            unknownDivider=Divider(panel,"Unplaced opponents",0,0,PanelWidth);unknownDivider.SetActive(false);
            for (int i = 0; i < MaxCars; i++) {
                var row = new GameObject("Traffic row " + i, typeof(RectTransform), typeof(Image));
                row.transform.SetParent(panel, false); rows[i] = row;
                var rowBackground = row.GetComponent<Image>(); rowBackground.color = DrivingMenuStyle.Background; rowBackground.raycastTarget = false;
                int rowIndex=i;
                var button=row.AddComponent<Button>();button.targetGraphic=rowBackground;button.interactable=false;
                button.colors=new ColorBlock {normalColor=Color.white,highlightedColor=new Color32(110,210,220,255),pressedColor=new Color32(70,160,180,255),selectedColor=new Color32(110,210,220,255),disabledColor=Color.white,colorMultiplier=1,fadeDuration=.1f};
                button.onClick.AddListener(()=>SelectReplayRow(rowIndex));
                var photo = new GameObject("Avatar", typeof(RectTransform), typeof(RawImage)); photo.transform.SetParent(row.transform, false);
                Rect((RectTransform)photo.transform, 6, 4, 28, 28); photos[i] = photo.GetComponent<RawImage>(); photos[i].raycastTarget = false;
                initials[i] = Label(row.transform, "Initials", 6, 4, 28, 28, 16, TextAnchor.MiddleCenter);
                var nameMask=new GameObject("Driver name clipping",typeof(RectTransform),typeof(RectMask2D));
                nameMask.transform.SetParent(row.transform,false);Rect((RectTransform)nameMask.transform,DriverNameX,0,DriverNameWidth,36);
                names[i] = Label(nameMask.transform,"Driver",0,0,DriverNameWidth,36,19,TextAnchor.MiddleLeft);
                indicators[i]=new Drive424TrafficStatusIcon[3];
                string[] labels={"Collision enabled","Physics enabled","Rendering visible"};
                for(int symbol=0;symbol<3;symbol++) {
                    var indicator=new GameObject(labels[symbol],typeof(RectTransform),typeof(Drive424TrafficStatusIcon));
                    indicator.transform.SetParent(row.transform,false);
                    var icon=indicator.GetComponent<Drive424TrafficStatusIcon>();
                    icon.Symbol=(Drive424TrafficStatusIcon.Kind)symbol;
                    Rect(icon.rectTransform,190+(2-symbol)*20,0,20,36);
                    icon.color=new Color32(240,184,95,255);icon.raycastTarget=false;icon.enabled=false;
                    indicators[i][symbol]=icon;
                }
                gaps[i] = Label(row.transform, "Gap", 252, 0, 84, 36, 21, TextAnchor.MiddleRight);
                row.SetActive(false);
            }
            racePanel = new GameObject("Race start", typeof(RectTransform), typeof(Image));
            racePanel.transform.SetParent(panel, false);
            racePanel.GetComponent<Image>().color = DrivingMenuStyle.Background;
            racePanel.GetComponent<Image>().raycastTarget = false;
            raceLabel = Label(racePanel.transform, "Countdown", 8, 6, PanelWidth - 16, 34, 22, TextAnchor.MiddleCenter);
            lightTexture = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            var pixels = new Color32[1024];
            for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++)
                pixels[y * 32 + x] = new Color32(255,255,255,(byte)((new Vector2(x-15.5f,y-15.5f)).sqrMagnitude <= 240 ? 255 : 0));
            lightTexture.SetPixels32(pixels); lightTexture.Apply();
            lightSprite = Sprite.Create(lightTexture, new Rect(0,0,32,32), new Vector2(.5f,.5f));
            for (int i = 0; i < raceLights.Length; i++) {
                var lamp = new GameObject("Start light " + (i + 1), typeof(RectTransform), typeof(Image));
                lamp.transform.SetParent(racePanel.transform, false);
                Rect((RectTransform)lamp.transform, 48 + i * 52, 48, 32, 32);
                raceLights[i] = lamp.GetComponent<Image>(); raceLights[i].sprite = lightSprite; raceLights[i].raycastTarget = false;
            }
            racePanel.SetActive(false);
            sessionLabel = Label(panel,"Session connection",26,0,PanelWidth-26,28,20,TextAnchor.MiddleLeft);
            var sessionDot = new GameObject("Session indicator",typeof(RectTransform),typeof(Image));
            sessionDot.transform.SetParent(panel,false);
            sessionIndicator = sessionDot.GetComponent<Image>();
            sessionIndicator.sprite = lightSprite; sessionIndicator.raycastTarget = false;
            ShowSession(sessionPhase);
            var car=owner.GetComponent<Perrinn424CarController>();
            if(car)setupDisplay=new Drive424SetupDisplay(panel,car);
            SetVrPresentation(null, null);
        }
        internal void SetDesktopPresentation(RectTransform mount) {
            desktopMount = mount;
            if (!vrMount) ApplyPresentation();
        }

        internal void SetVrPresentation(RectTransform mount, Material material) {
            vrMount = mount;
            vrMaterial = material;
            ApplyPresentation();
        }

        void ApplyPresentation() {
            if (!panel || !canvas) return;
            var mount = vrMount ? vrMount : desktopMount;
            panel.SetParent(mount ? mount : canvas.transform, false);
            panel.localRotation = Quaternion.identity;
            panel.localScale = Vector3.one;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.one;
            panel.pivot = new Vector2(0, 1);
            panel.sizeDelta = Vector2.zero;
            panel.anchoredPosition3D = Vector3.zero;
            foreach (var graphic in panel.GetComponentsInChildren<Graphic>(true))
                graphic.material = vrMount ? vrMaterial : null;
            canvas.enabled = !Mounted && panel.gameObject.activeSelf;
            setupDisplay?.SetMaterial(vrMount ? vrMaterial : null);
            LayoutRows();
        }

        void LayoutRows() {
            float x = Mounted ? 0 : 20;
            float y = Mounted ? 0 : 140;
            if (sessionLabel) {
                Rect(sessionLabel.rectTransform,x+26,y,PanelWidth-26,28);
                Rect(sessionIndicator.rectTransform,x+8,y+9,10,10);
                y += 36;
            }
            if (racePanel) Rect((RectTransform)racePanel.transform, x, y, PanelWidth, 88);
            if (raceStatus != null) y += 96;
            bool measured=false,unknown=false;
            for(int i=0;i<rows.Length;i++)if(rows[i].activeSelf) {
                measured|=rowSides[i]!=0;unknown|=rowSides[i]==0;
            }
            ownPosition.SetActive(measured || replayObserver);unknownDivider.SetActive(measured && unknown);
            float firstRowY=y;
            PlaceRows(-1,x,ref y);
            if(measured || replayObserver) {
                if(y>firstRowY)y+=8;
                Rect((RectTransform)ownPosition.transform,x,y,PanelWidth,24);y+=34;
            }
            PlaceRows(1,x,ref y);
            if(measured && unknown) {
                y+=10;Rect((RectTransform)unknownDivider.transform,x,y,PanelWidth,1);y+=9;
            }
            PlaceRows(0,x,ref y);
            setupDisplay?.Place(x,y+(y>firstRowY?12:0));
        }
        void PlaceRows(int side,float x,ref float y) {
            for(int i=0;i<rows.Length;i++)if(rows[i].activeSelf && rowSides[i]==side) {
                Rect((RectTransform)rows[i].transform,x,y,PanelWidth,36);y+=38;
            }
        }
        static GameObject Divider(Transform parent,string name,float x,float y,float width) {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image));go.transform.SetParent(parent,false);
            Rect((RectTransform)go.transform,x,y,Mathf.Max(0,width),1);
            var image=go.GetComponent<Image>();image.color=new Color32(96,113,124,255);image.raycastTarget=false;return go;
        }

        static Text Label(Transform parent, string name, float x, float y, float w, float h, int size, TextAnchor alignment) {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            Rect((RectTransform)go.transform, x, y, w, h);
            var text = go.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("Arial.ttf"); text.fontSize = size;
            text.alignment = alignment; text.color = Color.white; text.supportRichText = false; text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow; text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }
        static void Rect(RectTransform rect, float x, float y, float w, float h) {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1); rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(w, h);
        }
        public static string Initials(string name) {
            string result = "";
            foreach (string word in (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) {
                result += System.Globalization.StringInfo.GetNextTextElement(word).ToUpperInvariant();
                if (new System.Globalization.StringInfo(result).LengthInTextElements >= 2) break;
            }
            return result.Length > 0 ? result : "?";
        }
        public static bool SafeAvatar(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && url.Length <= 2048
            && uri.Scheme == "https" && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo)
            && (uri.Host == "firebasestorage.googleapis.com" || uri.Host == "storage.googleapis.com");
        [Serializable] sealed class AvatarPhotoRequest { public string avatarUrl; }
        [Serializable] sealed class AvatarSeatRequest { public string sessionId, leaseId; public int slot; }
        static UnityWebRequest CreateAvatarRequest(Drive424TrafficDriver driver, Drive424RecordingAccess access) {
            string url = access != null ? "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424Avatar" : driver.avatarUrl;
            var request = new UnityWebRequest(url, access != null ? "POST" : "GET");
            if (access != null) {
                string body = !string.IsNullOrEmpty(driver.liveLeaseId)
                    ? JsonUtility.ToJson(new AvatarSeatRequest { sessionId = driver.liveSessionId, leaseId = driver.liveLeaseId, slot = driver.liveSlot })
                    : JsonUtility.ToJson(new AvatarPhotoRequest { avatarUrl = driver.avatarUrl });
                request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", "Replay " + access.token);
            }
            request.downloadHandler = new BoundedImage(); request.timeout = 5; request.redirectLimit = 0;
            return request;
        }
        IEnumerator LoadAvatar(Drive424TrafficDriver driver, string key, Drive424RecordingAccess access) {
            bool replay = replayClock != null;
            try { using (var request = CreateAvatarRequest(driver, access)) {
                avatarRequest = request;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                    StoreAvatar(replay, key, access, ((BoundedImage)request.downloadHandler).Bytes());
            } } finally { avatarRequest = null; }
        }
        void StoreAvatar(bool replay, string key, Drive424RecordingAccess access, byte[] bytes) {
            if (replay != (replayClock != null) || !ReferenceEquals(access, Drive424RecordingAccess.Current)
                || access != null && !access.Valid || !SmallImage(bytes)) return;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes) || texture.width > 512 || texture.height > 512) { Destroy(texture); return; }
            var cache = replay ? replayAvatars : avatarCache;
            if (avatarCache.Count + replayAvatars.Count >= 32) {
                foreach (var candidates in new[] { replay ? avatarCache : replayAvatars, cache }) {
                    string discard = null;
                    foreach (var pair in candidates) if (!cars.Values.Any(shown => shown.Avatar == pair.Value)) { discard = pair.Key; break; }
                    if (discard == null) continue;
                    Destroy(candidates[discard]); candidates.Remove(discard); break;
                }
            }
            // A followed-driver switch may remove its row during the download. Keep
            // the result for that identity, and never attach it to a reused seat.
            cache[key] = texture;
            foreach (var shown in cars.Values) if (AvatarKey(shown.Driver) == key) RefreshAvatar(shown);
        }
        // Validate dimensions before decoding a public thumbnail into a texture.
        public static bool SmallImage(byte[] bytes) {
            if (bytes == null || bytes.Length < 24) return false;
            if (bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71) {
                int w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
                int h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
                return w > 0 && w <= 512 && h > 0 && h <= 512;
            }
            if (bytes[0] != 255 || bytes[1] != 216) return false;
            int offset = 2;
            for (int markers = 0; markers < 128 && offset + 4 <= bytes.Length; markers++) {
                if (bytes[offset++] != 255) return false;
                while (offset < bytes.Length && bytes[offset] == 255) offset++;
                if (offset + 3 > bytes.Length) return false;
                int marker = bytes[offset++], size = (bytes[offset] << 8) | bytes[offset + 1];
                if (size < 2 || offset + size > bytes.Length) return false;
                if (marker == 192 || marker == 193 || marker == 194) {
                    if (size < 7) return false;
                    int h = (bytes[offset + 3] << 8) | bytes[offset + 4], w = (bytes[offset + 5] << 8) | bytes[offset + 6];
                    return w > 0 && w <= 512 && h > 0 && h <= 512;
                }
                offset += size;
            }
            return false;
        }
        sealed class BoundedImage : DownloadHandlerScript {
            readonly byte[] bytes = new byte[131072];
            int count;
            public BoundedImage() : base(new byte[8192]) { }
            protected override bool ReceiveData(byte[] data, int length) {
                if (data == null || length < 0 || count + length > bytes.Length) return false;
                Array.Copy(data, 0, bytes, count, length); count += length; return true;
            }
            public byte[] Bytes() { var result = new byte[count]; Array.Copy(bytes, result, count); return result; }
        }
        void OnDisable() {
            if (raceDashboard) raceDashboard.ShowRaceLights(0, false);
            raceAudio?.Stop();
            if (avatarRequest != null) { avatarRequest.Abort(); avatarRequest.Dispose(); avatarRequest = null; }
            StopAllCoroutines(); if (canvas) canvas.enabled = false;
            if (panel) panel.gameObject.SetActive(false);
        }
        void ClearAvatars() {
            foreach (var avatar in avatarCache.Values) if (avatar) Destroy(avatar);
            foreach (var avatar in replayAvatars.Values) if (avatar) Destroy(avatar);
            replayAvatars.Clear(); replayAvatarAttempts.Clear(); avatarCache.Clear(); avatarAttempts.Clear();
            foreach (var car in cars.Values) car.Avatar = null;
        }
        void OnDestroy() {
            raceAudio?.Dispose();
            if (lightSprite) Destroy(lightSprite);
            if (lightTexture) Destroy(lightTexture);
            ClearAvatars(); cars.Clear();
            if (Mounted && panel) Destroy(panel.gameObject);
            if (canvas) Destroy(canvas.gameObject);
        }
    }
}
