using System;
using System.Collections.Generic;
using UnityEngine;
using Perrinn424;
namespace Perrinn.Drive424
{
    // Keep the original session/menu owner alive while its parked car is hidden and cannot drive hardware.
    public sealed class Drive424ReplaySourceHold : IDisposable
    {
        readonly Perrinn424CarController source;
        readonly Renderer[] renderers;readonly bool[] rendered;
        readonly Drive424CloneRendering rendering;
        readonly Collider[] colliders;readonly bool[] collided;
        readonly Rigidbody[] bodies;readonly bool[] kinematic;
        readonly AudioSource[] audio;readonly bool[] muted;
        readonly MGUAudioUpdater[] motors;readonly bool[] motorActive;
        readonly Perrinn424Input[] inputs;readonly bool[] enabled;
        readonly bool paused;readonly CollisionDetectionMode[] collisionModes;
        public Drive424ReplaySourceHold(Perrinn424CarController source)
        {
            Drive424CarVisibility.ReleaseView(source.transform);
            this.source=source;paused=source.paused;
            rendering=new Drive424CloneRendering(source.gameObject);
            renderers=source.GetComponentsInChildren<Renderer>(true);rendered=new bool[renderers.Length];
            for(int i=0;i<renderers.Length;i++)rendered[i]=renderers[i].enabled;
            colliders=source.GetComponentsInChildren<Collider>(true);collided=new bool[colliders.Length];
            for(int i=0;i<colliders.Length;i++)collided[i]=colliders[i].enabled;
            bodies=source.GetComponentsInChildren<Rigidbody>(true);kinematic=new bool[bodies.Length];collisionModes=new CollisionDetectionMode[bodies.Length];
            for(int i=0;i<bodies.Length;i++){kinematic[i]=bodies[i].isKinematic;collisionModes[i]=bodies[i].collisionDetectionMode;bodies[i].velocity=Vector3.zero;bodies[i].angularVelocity=Vector3.zero;}
            inputs=source.GetComponentsInChildren<Perrinn424Input>(true);enabled=new bool[inputs.Length];
            for(int i=0;i<inputs.Length;i++){enabled[i]=inputs[i].enabled;inputs[i].enabled=false;}
            motors=source.GetComponentsInChildren<MGUAudioUpdater>(true);motorActive=new bool[motors.Length];
            for(int i=0;i<motors.Length;i++)motorActive[i]=motors[i].gameObject.activeSelf;
            audio=source.GetComponentsInChildren<AudioSource>(true);muted=new bool[audio.Length];
            for(int i=0;i<audio.Length;i++){muted[i]=audio[i].mute;audio[i].mute=true;}
            Hold();
        }
        void Hold()
        {
            source.paused=true;
            // Renderer.enabled is animated by lamp controllers even while parked.
            // Suppress their output as well as independent lights and the blob shadow.
            rendering.SetEnabled(false);
            for(int i=0;i<renderers.Length;i++)if(renderers[i])renderers[i].enabled=false;
            for(int i=0;i<colliders.Length;i++)if(colliders[i])colliders[i].enabled=false;
            foreach(var body in bodies)if(body){body.collisionDetectionMode=CollisionDetectionMode.Discrete;body.isKinematic=true;}
        }
        public Drive424PairClone Create(Drive424PairClient peer)
        {
            // Copy the authored collider/visual state, then hide the source again before the next frame.
            source.paused=false;
            rendering.SetEnabled(true);
            for(int i=0;i<renderers.Length;i++)if(renderers[i])renderers[i].enabled=rendered[i];
            for(int i=0;i<colliders.Length;i++)if(colliders[i])colliders[i].enabled=collided[i];
            for(int i=0;i<audio.Length;i++)if(audio[i])audio[i].mute=muted[i];
            try {return new Drive424PairClone(source,peer,false,replaySlipControl:true);}
            finally {Hold();foreach(var item in audio)if(item)item.mute=true;}
        }
        public void Dispose()
        {
            if(!source)return;
            source.paused=paused;
            rendering.SetEnabled(true);
            for(int i=0;i<motors.Length;i++)if(motors[i])motors[i].gameObject.SetActive(motorActive[i]);
            for(int i=0;i<renderers.Length;i++)if(renderers[i])renderers[i].enabled=rendered[i];
            for(int i=0;i<colliders.Length;i++)if(colliders[i])colliders[i].enabled=collided[i];
            for(int i=0;i<bodies.Length;i++)if(bodies[i]){bodies[i].isKinematic=kinematic[i];bodies[i].collisionDetectionMode=collisionModes[i];}
            for(int i=0;i<inputs.Length;i++)if(inputs[i])inputs[i].enabled=enabled[i];
            for(int i=0;i<audio.Length;i++)if(audio[i])audio[i].mute=muted[i];
        }
    }
}
