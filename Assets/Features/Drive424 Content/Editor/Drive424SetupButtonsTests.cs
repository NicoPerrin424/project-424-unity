using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using VehiclePhysics.InputManagement;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SetupButtonsTests
    {
        sealed class Press : InputBinding {
            public bool held,edge;
            public override float Value()=>held?1:0;
            public override int RawValue()=>held?1:0;
            public override bool Pressed()=>held;
            public override bool PressedThisFrame()=>edge;
            public override bool ReleasedThisFrame()=>false;
        }
        [Test] public void EveryAdjustableParameterHasStableIndependentActionsAndFrozenFieldsHaveNone() {
            var user=new InputUser("Setup binding test");var type=typeof(Drive424CarSetupModel).Assembly.GetType("Perrinn.Drive424.Drive424SetupButtons");
            Activator.CreateInstance(type,new object[]{user});
            foreach(var p in SetupMenuDefinition.Shared.parameters) {
                Assert.That(user.actions.Any(a=>a.name=="Setup_"+p.id+"_Increase"),Is.EqualTo(p.live),p.id);
                Assert.That(user.actions.Any(a=>a.name=="Setup_"+p.id+"_Decrease"),Is.EqualTo(p.live),p.id);
            }
            Assert.That(user.actions.Select(a=>a.name).Distinct().Count(),Is.EqualTo(user.actions.Count));
            Assert.That(user.actions.Any(a=>a.name=="Setup_carColour_Increase"),Is.True);
        }
        [Test] public void PressesStepCurrentValuesClampCancelAndWaitForReleaseWithoutSaving() {
            var root=PrefabUtility.LoadPrefabContents("Assets/424 Setups/PERRINN 424 base.prefab");
            int applications=0;Action<Perrinn424CarController> count=c=>applications++;
            Drive424CarSetupModel.Applying+=count;
            try {
                var car=root.GetComponent<Perrinn424CarController>();var user=new InputUser("Setup test");
                var type=typeof(Drive424CarSetupModel).Assembly.GetType("Perrinn.Drive424.Drive424SetupButtons");
                var buttons=Activator.CreateInstance(type,new object[]{user});
                var plus=new Press();var minus=new Press();
                ((System.Collections.Generic.ICollection<InputBinding>)user.actions.Single(a=>a.name=="Setup_tcSlipTarget_Increase").activeBindings).Add(plus);
                ((System.Collections.Generic.ICollection<InputBinding>)user.actions.Single(a=>a.name=="Setup_tcSlipTarget_Decrease").activeBindings).Add(minus);
                Action<bool> tick=blocked=>{type.GetField("lastFrame",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(buttons,-1);type.GetMethod("Tick").Invoke(buttons,new object[]{car,blocked});};
                plus.held=plus.edge=true;tick(false);Assert.That(car.tractionSlipTarget,Is.EqualTo(11));Assert.That(applications,Is.EqualTo(1));
                plus.edge=false;tick(false);Assert.That(car.tractionSlipTarget,Is.EqualTo(11));
                plus.edge=minus.edge=true;tick(false);Assert.That(applications,Is.EqualTo(1));
                minus.edge=false;car.tractionSlipTarget=20;tick(false);Assert.That(car.tractionSlipTarget,Is.EqualTo(20));Assert.That(applications,Is.EqualTo(1));
                car.tractionSlipTarget=12;tick(true);tick(false);Assert.That(car.tractionSlipTarget,Is.EqualTo(12));
                plus.held=plus.edge=false;tick(false);plus.held=plus.edge=true;tick(false);Assert.That(car.tractionSlipTarget,Is.EqualTo(13));
                var revision=typeof(VehiclePhysics.UI.InputSetupDialog).GetProperty("ConfigurationRevision");
                revision.SetValue(null,(int)revision.GetValue(null)+1);
                tick(false);Assert.That(car.tractionSlipTarget,Is.EqualTo(13),"A settings close between physics ticks still requires release");
                plus.held=plus.edge=false;tick(false);plus.held=plus.edge=true;tick(false);
                Assert.That(car.tractionSlipTarget,Is.EqualTo(14));
                Assert.That(root.GetComponent<Drive424SetupMailbox>(),Is.Null);
                root.GetComponent<Drive424UserSetup>().Dispose();Assert.That(car.tractionSlipTarget,Is.EqualTo(10));
            } finally {Drive424CarSetupModel.Applying-=count;PrefabUtility.UnloadPrefabContents(root);}
        }
    }
}
