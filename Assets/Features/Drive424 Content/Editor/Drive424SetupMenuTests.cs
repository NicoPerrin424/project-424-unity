using System;
using NUnit.Framework;
using Perrinn.Drive424;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424SetupMenuTests
    {
        [Test] public void GeneratedGraphsMatchWebSamplesAndRetainUndefinedGaps()
        {
            var model=new Drive424CarSetupModel();
            foreach(var p in SetupMenuDefinition.Shared.parameters)model.Values[p.id]=p.value;
            Assert.That(SetupMenuDefinition.Shared.areas.Length,Is.EqualTo(8));
            foreach(var graph in SetupMenuDefinition.Shared.graphs)
                for(int series=0;series<graph.series.Length;series++)foreach(var point in graph.series[series].points) {
                    float actual=model.Sample(graph,series,point.x);
                    if(!point.valid){Assert.That(float.IsNaN(actual),Is.True,graph.kind);continue;}
                    Assert.That(actual,Is.EqualTo(point.y).Within(Math.Max(.001,Math.Abs(point.y)*.00001)),graph.kind+" at "+point.x);
                }
        }
        [Test] public void GeneratedControlsMatchTheLiveReaderAndRespectBounds()
        {
            var model=new Drive424CarSetupModel();int editable=0;
            foreach(var p in SetupMenuDefinition.Shared.parameters) {
                model.Values[p.id]=p.value;
                int index=Array.FindIndex(Drive424SetupCatalogue.All,d=>d.Id==p.id);
                Assert.That(index,Is.GreaterThanOrEqualTo(0),p.id);
                Assert.That(Drive424SetupCatalogue.All[index].Default,Is.EqualTo(p.value));
                Assert.That(Drive424SetupCatalogue.All[index].Permitted,Is.EqualTo(p.live));
                for(int n=0;n<128;n++)model.Step(p,1);
                Assert.That(model.Values[p.id],p.live?Is.LessThanOrEqualTo(p.max):Is.EqualTo(p.value));
                if(p.live)editable++;
            }
            Assert.That(editable,Is.EqualTo(9));
        }
    }
}
