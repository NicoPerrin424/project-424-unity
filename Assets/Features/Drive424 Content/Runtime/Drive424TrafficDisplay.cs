using System;
using System.Collections;
using System.Collections.Generic;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace Perrinn.Drive424
{
    /// <summary>Read-only four-car awareness list shared by VR and monitor driving.</summary>
    public sealed class Drive424TrafficDisplay : MonoBehaviour
    {
        const int MaxCars = 64;
        internal const int PanelWidth = 300;
        internal const int PanelHeight = 212;
        sealed class Car {
            public Transform Pose;
            public Drive424TrafficDriver Driver;
            public Func<bool> Fresh;
            public Texture2D Avatar;
            public bool AvatarAttempted;
        }
        readonly Dictionary<string, Car> cars = new Dictionary<string, Car>();
        readonly Dictionary<string, Texture2D> avatarCache = new Dictionary<string, Texture2D>();
        readonly HashSet<string> avatarAttempts = new HashSet<string>();
        readonly Drive424TrafficSelection selection = new Drive424TrafficSelection();
        readonly Text[] names = new Text[4], gaps = new Text[4], initials = new Text[4];
        readonly RawImage[] photos = new RawImage[4];
        readonly GameObject[] rows = new GameObject[4];
        readonly string[] rowIds = new string[4];
        UnityWebRequest avatarRequest;
        Transform owner;
        Autopilot autopilot;
        RecordedLap reference;
        Drive424TrafficTrace trace;
        Canvas canvas;
        RectTransform panel;
        float nextRefresh;
        bool vr;
        public void Initialize(Transform drivingCar) {
            owner = drivingCar;
            autopilot = owner.GetComponentInChildren<Autopilot>();
            Build();
        }
        // ID is the session's car slot, deliberately independent of the person's account ID.
        public void Register(string id, Transform pose, Drive424TrafficDriver driver, Func<bool> fresh) {
            Remove(id);
            if (cars.Count >= MaxCars || !pose || driver == null) return;
            var car = new Car { Pose = pose, Driver = driver, Fresh = fresh };
            if (!string.IsNullOrEmpty(driver.accountUid)) {
                avatarCache.TryGetValue(driver.accountUid, out car.Avatar);
                car.AvatarAttempted = avatarAttempts.Contains(driver.accountUid);
            }
            cars.Add(id, car);
        }
        public void Remove(string id) {
            if (!cars.TryGetValue(id, out var old)) return;
            cars.Remove(id);
        }
        void Update() {
            if (!canvas || !owner) return;
            // Hide stale entries immediately; calculation/text changes stay at 1 Hz.
            bool fresh = false;
            foreach (var car in cars.Values) if (car.Pose && car.Fresh != null && car.Fresh()) { fresh = true; break; }
            bool visible = fresh && Time.timeScale > 0;
            canvas.enabled = visible && !vr;
            panel.gameObject.SetActive(visible);
            for (int i = 0; i < rows.Length; i++)
                if (rowIds[i] != null && (!cars.TryGetValue(rowIds[i], out var shown) || !shown.Pose || shown.Fresh == null || !shown.Fresh())) rows[i].SetActive(false);
            if (!visible) return;
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 1; // Never catch up missed refreshes.
            var current = autopilot ? autopilot.recordedLap : null;
            if (current != reference) { reference = current; trace = current ? new Drive424TrafficTrace(current) : null; }
            selection.Clear();
            float ownTime = 0;
            bool ownValid = trace != null && trace.TryTime(owner.position, out ownTime);
            int unavailable = 0;
            foreach (var pair in cars) {
                var car = pair.Value;
                if (!car.Pose || car.Fresh == null || !car.Fresh()) continue;
                if (ownValid && trace.TryTime(car.Pose.position, out float otherTime))
                    selection.Consider(new Drive424TrafficEntry { Id = pair.Key, Driver = car.Driver, Gap = Drive424TrafficTrace.Gap(ownTime, otherTime, reference.lapTime) });
                else unavailable++;
            }
            for (int i = 0; i < 4; i++) {
                var entry = selection.Rows[i];
                rowIds[i] = entry.HasValue ? entry.Value.Id : null;
                rows[i].SetActive(entry.HasValue);
                if (!entry.HasValue) continue;
                var value = entry.Value;
                string name = string.IsNullOrWhiteSpace(value.Driver.displayName) ? "Driver" : value.Driver.displayName;
                names[i].text = name; gaps[i].text = Drive424TrafficTrace.FormatGap(value.Gap);
                initials[i].text = Initials(name);
                var car = cars[value.Id];
                if (!car.AvatarAttempted && avatarRequest == null && avatarAttempts.Count < MaxCars && !string.IsNullOrEmpty(car.Driver.accountUid) && SafeAvatar(car.Driver.avatarUrl)) {
                    car.AvatarAttempted = true; avatarAttempts.Add(car.Driver.accountUid); StartCoroutine(LoadAvatar(value.Id, car));
                }
                var avatar = car.Avatar;
                photos[i].texture = avatar; photos[i].enabled = avatar;
                initials[i].enabled = !avatar;
            }
            // No ordering is invented when the reference/projection is unavailable.
            status.text = unavailable > 0 ? "Gap unavailable" : "";
            status.gameObject.SetActive(unavailable > 0);
            if (vr) LayoutVrRows();
        }
        Text status;
        void Build() {
            var root = new GameObject("Relative traffic", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(owner, false);
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            canvas.enabled = false;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            var content = new GameObject("Traffic list", typeof(RectTransform));
            panel = (RectTransform)content.transform;
            content.SetActive(false);
            for (int i = 0; i < 4; i++) {
                var row = new GameObject("Traffic row " + i, typeof(RectTransform), typeof(Image));
                row.transform.SetParent(panel, false); rows[i] = row;
                var background = row.GetComponent<Image>(); background.color = new Color(.035f, .04f, .045f, .86f); background.raycastTarget = false;
                var photo = new GameObject("Avatar", typeof(RectTransform), typeof(RawImage)); photo.transform.SetParent(row.transform, false);
                Rect((RectTransform)photo.transform, 6, 4, 28, 28); photos[i] = photo.GetComponent<RawImage>(); photos[i].raycastTarget = false;
                initials[i] = Label(row.transform, "Initials", 6, 4, 28, 28, 14, TextAnchor.MiddleCenter);
                names[i] = Label(row.transform, "Driver", 42, 0, 166, 36, 17, TextAnchor.MiddleLeft);
                gaps[i] = Label(row.transform, "Gap", 210, 0, 82, 36, 19, TextAnchor.MiddleRight);
                row.SetActive(false);
            }
            status = Label(panel, "Unavailable", 0, 0, PanelWidth, 36, 17, TextAnchor.MiddleCenter);
            status.gameObject.SetActive(false);
            SetVrPresentation(null, null);
        }
        internal void SetVrPresentation(RectTransform mount, Material material) {
            if (!panel || !canvas) return;
            vr = mount != null;
            panel.SetParent(vr ? mount : canvas.transform, false);
            panel.localRotation = Quaternion.identity;
            panel.localScale = Vector3.one;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.one;
            panel.pivot = new Vector2(0, 1);
            panel.sizeDelta = Vector2.zero;
            panel.anchoredPosition3D = Vector3.zero;
            foreach (var graphic in panel.GetComponentsInChildren<Graphic>(true))
                graphic.material = material;
            canvas.enabled = !vr && panel.gameObject.activeSelf;
            if (vr) {
                LayoutVrRows();
                return;
            }
            for (int i = 0; i < rows.Length; i++)
                Rect((RectTransform)rows[i].transform, 20, 140 + i * 38 + (i >= 2 ? 12 : 0), PanelWidth, 36);
            Rect((RectTransform)status.transform, 20, 316, PanelWidth, 36);
        }
        void LayoutVrRows() {
            float y = PanelHeight - 36;
            Rect((RectTransform)status.transform, 0, y, PanelWidth, 36);
            if (status.gameObject.activeSelf) y -= 38;
            for (int i = rows.Length - 1; i >= 0; i--) {
                if (!rows[i].activeSelf) continue;
                Rect((RectTransform)rows[i].transform, 0, y, PanelWidth, 36);
                y -= 38;
            }
        }
        static Text Label(Transform parent, string name, float x, float y, float w, float h, int size, TextAnchor alignment) {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            Rect((RectTransform)go.transform, x, y, w, h);
            var text = go.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("Arial.ttf"); text.fontSize = size;
            text.alignment = alignment; text.color = Color.white; text.supportRichText = false; text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Truncate;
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
        IEnumerator LoadAvatar(string id, Car car) {
            try { using (var request = new UnityWebRequest(car.Driver.avatarUrl, "GET")) {
                avatarRequest = request;
                var download = new BoundedImage(); request.downloadHandler = download; request.timeout = 5; request.redirectLimit = 0;
                yield return request.SendWebRequest();
                Car current;
                if (request.result != UnityWebRequest.Result.Success || !cars.TryGetValue(id, out current) || current != car) yield break;
                var bytes = download.Bytes();
                if (!SmallImage(bytes)) yield break;
                var texture = new Texture2D(2, 2);
                if (!texture.LoadImage(bytes) || texture.width > 512 || texture.height > 512) { Destroy(texture); yield break; }
                car.Avatar = texture; avatarCache[car.Driver.accountUid] = texture;
            } } finally { avatarRequest = null; }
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
            if (avatarRequest != null) { avatarRequest.Abort(); avatarRequest.Dispose(); avatarRequest = null; }
            StopAllCoroutines(); if (canvas) canvas.enabled = false;
            if (panel) panel.gameObject.SetActive(false);
        }
        void OnDestroy() {
            foreach (var avatar in avatarCache.Values) if (avatar) Destroy(avatar);
            avatarCache.Clear(); avatarAttempts.Clear(); cars.Clear();
            if (vr && panel) Destroy(panel.gameObject);
            if (canvas) Destroy(canvas.gameObject);
        }
    }
}
