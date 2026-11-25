using System;
using System.Collections.Generic;
using System.Linq;
using Perrinn424;
using UnityEngine;
using VehiclePhysics.InputManagement;

namespace Perrinn.Drive424
{
    // Stable action names join the car and settings users through the existing saved input mapping.
    internal sealed class Drive424SetupButtons
    {
        internal sealed class Pair
        {
            public readonly string Id, Name;
            public readonly InputButton Minus, Plus;
            public Pair(string id,string name) {
                Id=id;Name=name;Minus=new InputButton(ActionName(id,-1));Plus=new InputButton(ActionName(id,1));
            }
        }
        public readonly List<Pair> Pairs = new List<Pair>();
        int lastFrame=-1;
        int configurationRevision=VehiclePhysics.UI.InputSetupDialog.ConfigurationRevision;
        bool waitingForRelease;
        public static string ActionName(string id,int direction) => "Setup_"+id+(direction>0?"_Increase":"_Decrease");
        public Drive424SetupButtons(InputUser user) {
            foreach(var parameter in SetupMenuDefinition.Shared.parameters.Where(p=>p.live))
                Add(user,new Pair(parameter.id,string.IsNullOrEmpty(parameter.accessibleName)?parameter.name:parameter.accessibleName));
            Add(user,new Pair("carColour","Car colour"));
        }
        void Add(InputUser user,Pair pair) {Pairs.Add(pair);user.actions.Add(pair.Minus);user.actions.Add(pair.Plus);}
        public void Tick(Perrinn424CarController car,bool configuring) {
            if(lastFrame==Time.frameCount)return;
            lastFrame=Time.frameCount;
            // Configuration can finish while physics is paused, without a Tick observing the dialog.
            int revision=VehiclePhysics.UI.InputSetupDialog.ConfigurationRevision;
            if(configurationRevision!=revision) {configurationRevision=revision;waitingForRelease=true;}
            var mailbox=car?car.GetComponent<Drive424SetupMailbox>():null;
            if(configuring || !car || !car.isActiveAndEnabled || (mailbox && mailbox.Pending)) {waitingForRelease=true;return;}
            if(waitingForRelease) {
                waitingForRelease=Pairs.Any(p=>p.Minus.Pressed() || p.Plus.Pressed());
                return;
            }
            Drive424CarSetupModel model=null;
            foreach(var pair in Pairs) {
                int direction=(pair.Plus.PressedThisFrame()?1:0)-(pair.Minus.PressedThisFrame()?1:0);
                if(direction==0)continue;
                if(model==null) {model=new Drive424CarSetupModel();if(!model.Load(car))return;}
                if(pair.Id=="carColour") {
                    var colours=SetupMenuDefinition.Shared.colours;
                    int index=Array.FindIndex(colours,c=>c.id==model.Colour);
                    model.SetColour(colours[(Math.Max(0,index)+direction+colours.Length)%colours.Length].id);
                } else {
                    var parameter=Array.Find(SetupMenuDefinition.Shared.parameters,p=>p.id==pair.Id);
                    model.Step(parameter,direction);
                }
            }
            if(model==null)return;
            // At a limit, a press must not invalidate a lap or rebuild torque delegates.
            var current=new Drive424CarSetupModel();
            if(current.Load(car) && current.Colour==model.Colour && current.Values.All(p=>p.Value==model.Values[p.Key]))return;
            if(!model.Apply())Debug.LogWarning(model.Error);
        }
    }
}
