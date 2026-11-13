using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Collections;
using UnityEngine;

namespace Perrinn.Drive424
{
    // All registrations are made on the main thread. Physics workers only read
    // published snapshots of clone hull IDs and their local owner's hull ID.
    public sealed class Drive424BodyContact : IDisposable
    {
        const float StaticFriction = .15f;
        const float DynamicFriction = .10f;
        const float InverseInertiaScale = .35f;
        static Dictionary<int, int> owners = new Dictionary<int, int>();

        readonly Collider clone;
        readonly int cloneId;
        readonly bool wasModifiable;
        bool disposed;

        public Drive424BodyContact(Collider owner, Collider clone)
        {
            this.clone = clone;
            cloneId = clone.GetInstanceID();
            wasModifiable = clone.hasModifiableContacts;
            var next = new Dictionary<int, int>(owners) { { cloneId, owner.GetInstanceID() } };
            if (owners.Count == 0) {
                Physics.ContactModifyEvent += Modify;
                Physics.ContactModifyEventCCD += Modify;
            }
            Volatile.Write(ref owners, next);
            clone.hasModifiableContacts = true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (clone) clone.hasModifiableContacts = wasModifiable;
            var next = new Dictionary<int, int>(owners);
            next.Remove(cloneId);
            Volatile.Write(ref owners, next);
            if (next.Count == 0) {
                Physics.ContactModifyEvent -= Modify;
                Physics.ContactModifyEventCCD -= Modify;
            }
        }

        static void Modify(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs)
        {
            var registered = Volatile.Read(ref owners);
            for (int index = 0; index < pairs.Length; index++) {
                var pair = pairs[index];
                int first = pair.colliderInstanceID, second = pair.otherColliderInstanceID;
                bool firstClone = registered.TryGetValue(first, out int firstOwner);
                bool secondClone = registered.TryGetValue(second, out int secondOwner);
                bool sharedOwner = firstClone && secondClone && firstOwner == secondOwner;
                if (!sharedOwner && !(firstClone && firstOwner == second) && !(secondClone && secondOwner == first))
                    continue;

                // Both cars still exchange linear momentum. Reduce the rotation
                // a corner strike can impart during the contact solve.
                var mass = pair.massProperties;
                mass.inverseInertiaScale *= InverseInertiaScale;
                mass.otherInverseInertiaScale *= InverseInertiaScale;
                pair.massProperties = mass;

                for (int i = 0; i < pair.contactCount; i++) {
                    pair.SetBounciness(i, 0);
                    pair.SetStaticFriction(i, Math.Min(pair.GetStaticFriction(i), StaticFriction));
                    pair.SetDynamicFriction(i, Math.Min(pair.GetDynamicFriction(i), DynamicFriction));
                }
            }
        }
    }
}
