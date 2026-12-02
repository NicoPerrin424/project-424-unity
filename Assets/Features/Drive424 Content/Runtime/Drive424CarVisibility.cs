using System;
using System.Collections.Generic;
using UnityEngine;

namespace Perrinn.Drive424
{
    // One observer-relative visual rule for every shared car, independent of its
    // driver/bot/recording identity and the physics or playback clock.
    [DefaultExecutionOrder(10000)]
    public sealed class Drive424CarVisibility : MonoBehaviour
    {
        public const int MaximumClones = 10;
        sealed class Car
        {
            public Perrinn424CarController Vehicle, Observer;
            public Drive424CloneDetail Detail;
            public Drive424CarOverlap Overlap;
            public Drive424CloneRendering SourceRendering;
            public Drive424CarAudioFade Audio;
            public bool Visible => Vehicle && Vehicle.gameObject.activeInHierarchy
                && (Detail != null ? Detail.PresentationVisible : !Vehicle.paused);
            public void Apply(float opacity)
            {
                if (Audio == null && opacity < 1) Audio = new Drive424CarAudioFade(Vehicle.gameObject, opacity);
                Audio?.SetGain(opacity);
                if (Detail != null) Detail.SetOverlapOpacity(opacity);
                else {
                    if (SourceRendering == null && opacity < 1) SourceRendering = new Drive424CloneRendering(Vehicle.gameObject);
                    SourceRendering?.SetOpacity(opacity);
                    // Owned paint/setup can change between remote-camera visits.
                    // Recapture its current materials/overrides on the next overlap.
                    if (opacity == 1 && SourceRendering != null) { SourceRendering.Dispose(); SourceRendering = null; }
                }
            }
            public void SetObserver(Perrinn424CarController observer)
            {
                if (Observer == observer) return;
                Overlap?.Dispose(); Overlap = null; Observer = observer;
                if (observer && observer != Vehicle) Overlap = new Drive424CarOverlap(observer, Vehicle);
            }
            public void Dispose()
            {
                Apply(1); Overlap?.Dispose(); Overlap = null; Observer = null;
                SourceRendering?.Dispose(); SourceRendering = null;
                Audio?.Dispose(); Audio = null;
            }
        }
        readonly List<Car> cars = new List<Car>(MaximumClones);
        Car source;
        Perrinn424CarController viewed;

        internal static Drive424CarVisibility Register(Perrinn424CarController owner, Perrinn424CarController car, Drive424CloneDetail detail)
        {
            if (!owner) return null;
            var visibility = owner.GetComponent<Drive424CarVisibility>();
            if (!visibility) visibility = owner.gameObject.AddComponent<Drive424CarVisibility>();
            if (visibility.source == null) visibility.source = new Car { Vehicle = owner };
            if (visibility.cars.Count >= MaximumClones) throw new InvalidOperationException("Car visibility budget exceeded.");
            visibility.cars.Add(new Car { Vehicle = car, Detail = detail });
            return visibility;
        }
        internal void Unregister(Drive424CloneDetail detail)
        {
            for (int i = cars.Count - 1; i >= 0; i--) {
                if (cars[i].Detail != detail) continue;
                if (viewed == cars[i].Vehicle) viewed = null;
                cars[i].Dispose(); cars.RemoveAt(i);
            }
            if (cars.Count == 0) { source?.Dispose(); viewed = null; }
        }
        // Restore the next viewed car before Physics/Photo captures its materials.
        // The camera binding supplies the same contract for replay and Editor viewing.
        public static void PrepareView(Transform owner, Transform target)
        {
            var visibility = owner ? owner.GetComponent<Drive424CarVisibility>() : null;
            var car = target ? target.GetComponent<Perrinn424CarController>() : null;
            if (!visibility || visibility.viewed == car) return;
            visibility.Restore(); visibility.viewed = car;
        }
        public static void ReleaseView(Transform owner)
        {
            var visibility = owner ? owner.GetComponent<Drive424CarVisibility>() : null;
            if (!visibility) return;
            visibility.Restore(); visibility.viewed = null;
        }
        Perrinn424CarController Observer()
        {
            foreach (var car in cars) if (car.Vehicle == viewed && car.Visible) return viewed;
            foreach (var car in cars) if (car.Detail.CameraObserved && car.Visible) return car.Vehicle;
            return source != null && source.Visible ? source.Vehicle : null;
        }
        void LateUpdate() { Refresh(); }
        public void Refresh()
        {
            if (cars.Count == 0) return;
            var observer = Observer();
            Apply(source, observer);
            foreach (var car in cars) Apply(car, observer);
        }
        static void Apply(Car car, Perrinn424CarController observer)
        {
            if (car == null) return;
            if (!car.Visible || !observer || car.Vehicle == observer) { car.SetObserver(null); car.Apply(1); return; }
            car.SetObserver(observer);
            car.Apply(car.Overlap.Opacity);
        }
        void Restore()
        {
            source?.Apply(1);
            foreach (var car in cars) car.Apply(1);
        }
        void OnDisable()
        {
            source?.Dispose();
            foreach (var car in cars) { car.Apply(1); car.SetObserver(null); }
            viewed = null;
        }
    }
}
