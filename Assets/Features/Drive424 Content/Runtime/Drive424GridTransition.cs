using System;
using UnityEngine;
using UnityEngine.UI;

namespace Perrinn.Drive424
{
    // Shared placement and feedback transition; each caller owns its green deadline.
    public sealed class Drive424GridTransition : IDisposable
    {
        public const double FadeOutSeconds = .75, CoveredSeconds = .2, FadeInSeconds = 1;
        readonly GameObject root;
        readonly Canvas canvas;
        readonly Image cover;
        Perrinn424.Perrinn424Input input;
        Perrinn424CarController heldCar;
        readonly Drive424GridHold hold = new Drive424GridHold();
        public bool Held { get; private set; }
        double began, placedAt;
        int blackFrame = -1;
        bool placed;
        public bool Active { get; private set; }
        public float Opacity => cover.color.a;
        public Drive424GridTransition(Transform owner)
        {
            input = owner.GetComponentInChildren<Perrinn424.Perrinn424Input>(true);
            root = new GameObject("Grid transition", typeof(RectTransform), typeof(Canvas), typeof(Image));
            root.transform.SetParent(owner, false);
            canvas = root.GetComponent<Canvas>();
            canvas.sortingOrder = short.MaxValue;
            cover = root.GetComponent<Image>();
            cover.raycastTarget = false;
            Clear();
        }
        public void BindFeedback(Perrinn424CarController car)
        {
            if (input) input.RemoveTransitionFeedback(this);
            input = car ? car.GetComponentInChildren<Perrinn424.Perrinn424Input>(true) : null;
            SetOpacity(Opacity);
        }
        public void Cover()
        {
            Active = true; placed = false; blackFrame = Time.frameCount;
            began = Drive424PairClient.Now - FadeOutSeconds;
            SetOpacity(1); canvas.enabled = true;
        }
        public void Place(Perrinn424CarController car, Vector3 position, Quaternion rotation, double now)
        {
            hold.Place(car, position, rotation); heldCar = car; Held = true; Placed(now); SetOpacity(Opacity);
        }
        public void ReleaseHold() { Held = false; hold.Release(); heldCar = null; SetOpacity(Opacity); }
        public void ReleaseAtGreen()
        {
            var car = heldCar;
            ReleaseHold();
            if (car) car.ReleaseStandingStartAtGreen();
        }
        public void Cancel() { Clear(); ReleaseHold(); }
        public void Placed(double now) { placed = true; placedAt = now; }
        public void Clear()
        {
            Active = false; SetOpacity(0); canvas.enabled = false;
        }
        public void Dispose()
        {
            if (!root) return;
            Cancel();
            if (Application.isPlaying) UnityEngine.Object.Destroy(root);
            else UnityEngine.Object.DestroyImmediate(root);
        }
        void SetOpacity(float alpha)
        {
            cover.color = new Color(0, 0, 0, alpha);
            if (input) {
                if (Held || alpha > 0) input.SetTransitionFeedback(this, Held ? 0 : 1 - alpha);
                else input.RemoveTransitionFeedback(this);
            }
        }
        public void Begin(double now)
        {
            began = now; placed = false; blackFrame = -1; Active = true;
        }
        // Return true only after a fully covered frame has been presented.
        public bool Step(double now, int frame)
        {
            if (!Active) return false;
            var camera = Camera.main;
            canvas.worldCamera = camera;
            canvas.renderMode = camera ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
            if (camera) canvas.planeDistance = Mathf.Max(.1f, camera.nearClipPlane * 1.1f);
            if (placed && Held && !hold.SettlementComplete) placedAt = now;
            float alpha;
            if (!placed) {
                alpha = Mathf.SmoothStep(0, 1, (float)((now - began) / FadeOutSeconds));
            } else {
                double elapsed = now - placedAt - CoveredSeconds;
                if (elapsed >= FadeInSeconds) { Clear(); return false; }
                alpha = 1 - Mathf.SmoothStep(0, 1, (float)(elapsed / FadeInSeconds));
            }
            SetOpacity(alpha);
            canvas.enabled = alpha > 0;
            if (placed || alpha < 1) return false;
            if (blackFrame < 0) blackFrame = frame;
            return frame > blackFrame;
        }
    }
}
