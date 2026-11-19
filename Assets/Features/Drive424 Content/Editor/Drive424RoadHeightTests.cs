using System.Collections.Generic;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424RoadHeightTests
{
    readonly List<GameObject> objects = new List<GameObject>();
    GameObject Box(Vector3 position, Vector3 scale)
    {
        var go=GameObject.CreatePrimitive(PrimitiveType.Cube);objects.Add(go);
        go.transform.position=position;go.transform.localScale=scale;return go;
    }
    void Floor() => Box(new Vector3(0,-.1f,0),new Vector3(40,.2f,40));
    static Drive424PairProtocol.State Pose(float y=.05f) => new Drive424PairProtocol.State {
        sequence=1,position=new Vector3(0,y,0),rotation=Quaternion.identity,velocity=new Vector3(10,0,0)
    };
    [TearDown] public void Cleanup() {foreach(var go in objects)Object.DestroyImmediate(go);objects.Clear();Physics.SyncTransforms();}
    [Test] public void GroundedHeightRetainsReceivedClearanceAndChangesOnlyY()
    {
        Floor();Physics.SyncTransforms();var helper=new Drive424RoadHeight();var input=new Vector3(5,.8f,2);
        Assert.That(helper.TryAdjust(Pose(),0,0,input,out var result),Is.True);
        Assert.That(result.y,Is.EqualTo(.05f).Within(.0001));Assert.That(result.x,Is.EqualTo(input.x));Assert.That(result.z,Is.EqualTo(input.z));
    }
    [Test] public void RoadGradeIsAdvancedInsteadOfHoldingTheDelayedWorldHeight()
    {
        var floor=Box(new Vector3(0,-.1f,0),new Vector3(40,.2f,40));floor.transform.rotation=Quaternion.Euler(10,0,0);
        Physics.SyncTransforms();var normal=floor.transform.up;var anchor=floor.transform.TransformPoint(Vector3.up*.5f);
        float heightAtSource=anchor.y-normal.z*(0-anchor.z)/normal.y;
        var pose=Pose(heightAtSource+.05f);pose.velocity=new Vector3(0,-normal.z*10/normal.y,10);
        var target=new Vector3(0,-.3f,5);var helper=new Drive424RoadHeight();
        Assert.That(helper.TryAdjust(pose,0,0,target,out var result),Is.True);
        float expected=anchor.y-normal.z*(5-anchor.z)/normal.y+.05f;
        Assert.That(result.y,Is.EqualTo(expected).Within(.001));
    }
    [Test] public void CarsAndTriggersCannotBecomeTheSupportSurface()
    {
        Floor();Box(new Vector3(0,.4f,0),new Vector3(20,.2f,20)).AddComponent<Rigidbody>().isKinematic=true;
        Box(new Vector3(0,.8f,0),new Vector3(20,.2f,20)).GetComponent<Collider>().isTrigger=true;
        Physics.SyncTransforms();var helper=new Drive424RoadHeight();
        Assert.That(helper.TryAdjust(Pose(),0,0,new Vector3(5,.6f,0),out var result),Is.True);
        Assert.That(result.y,Is.EqualTo(.05f).Within(.0001));
    }
    [TestCase(.3f,0)] [TestCase(-.2f,0)] [TestCase(.05f,4)] [TestCase(.05f,-4)]
    public void AirbornePenetratingAndFastVerticalPosesKeepOriginalPrediction(float height,float speed)
    {
        Floor();Physics.SyncTransforms();var pose=Pose(height);pose.velocity=new Vector3(10,speed,0);
        var input=new Vector3(5,.6f,0);var helper=new Drive424RoadHeight();
        Assert.That(helper.TryAdjust(pose,0,0,input,out var result),Is.False);Assert.That(result,Is.EqualTo(input));
    }
    [Test] public void MissingOrSaturatedSurfacesKeepOriginalPrediction()
    {
        var helper=new Drive424RoadHeight();var input=new Vector3(5,.6f,0);
        Assert.That(helper.TryAdjust(Pose(),0,0,input,out var result),Is.False);Assert.That(result,Is.EqualTo(input));
        for(int i=0;i<20;i++)Box(new Vector3(0,-.01f-i*.025f,0),new Vector3(40,.01f,40));
        Physics.SyncTransforms();helper.Reset();
        Assert.That(helper.TryAdjust(Pose(),0,.01,input,out result),Is.False);Assert.That(result,Is.EqualTo(input));
    }
    [Test] public void QueryCadenceIsBoundedAndEpochChangeClearsTheCachedSupportImmediately()
    {
        Floor();Physics.SyncTransforms();var helper=new Drive424RoadHeight();var target=new Vector3(5,.6f,0);
        Assert.That(helper.TryAdjust(Pose(),1,0,target,out _),Is.True);
        Box(new Vector3(5,.05f,0),new Vector3(2,.1f,2));Physics.SyncTransforms();
        Assert.That(helper.TryAdjust(Pose(),1,.001,target,out var cached),Is.True);Assert.That(cached.y,Is.EqualTo(.05f).Within(.0001));
        Assert.That(helper.TryAdjust(Pose(),2,.001,target,out var changed),Is.True);Assert.That(changed.y,Is.EqualTo(.15f).Within(.0001));
        helper.Reset();Assert.That(helper.TryAdjust(Pose(),2,.02,target,out changed),Is.True);
    }
    [TestCase(30)] [TestCase(-30)]
    public void IsolatedKerbNormalCannotInventALargeVerticalVelocity(float tilt)
    {
        Floor();var kerb=Box(new Vector3(5,0,0),new Vector3(2,.1f,2));
        kerb.transform.rotation=Quaternion.Euler(0,0,tilt);Physics.SyncTransforms();
        var pose=Pose();pose.velocity=Vector3.right*40;
        var input=new Vector3(5,.05f,0);var helper=new Drive424RoadHeight();
        Assert.That(helper.TryAdjust(pose,0,0,input,out var result),Is.False);
        Assert.That(result,Is.EqualTo(input),"Keep the received-motion prediction when a small bevel implies an unrelated vertical speed");
    }

}
