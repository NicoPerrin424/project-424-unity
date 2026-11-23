using UnityEngine;
using UnityEngine.UI;
using Perrinn.Drive424;
namespace Perrinn424.UI
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class CarSetupPlot : MaskableGraphic
    {
        public SetupMenuGraph Definition;public Drive424CarSetupModel Model;
        static readonly Color Gold=SetupMenuDefinition.Shared.Accent,Blue=SetupMenuDefinition.Shared.Comparison;
        protected override void OnPopulateMesh(VertexHelper mesh) {
            mesh.Clear();if(Definition==null || Model==null)return;
            var d=Definition;
            for(int i=0;i<=4;i++) {float y=i*rectTransform.rect.height/4;Line(mesh,new Vector2(0,-y),new Vector2(rectTransform.rect.width,-y),new Color32(49,66,75,255),1);}
            for(int series=0;series<d.series.Length;series++) {
                var points=d.series[series].points;Color color=series==0?Gold:Blue;
                for(int baseline=1;baseline>=0;baseline--) {
                    Color c=color;if(baseline==1)c.a=.35f;
                    for(int i=1;i<points.Length;i++) {
                        if(baseline==1 && (i%6>=3 || !points[i-1].valid || !points[i].valid))continue;
                        bool fixedCurve=d.kind.StartsWith("tyre-");
                        float a=baseline==1 || fixedCurve?points[i-1].y:Model.Sample(d,series,points[i-1].x);
                        float b=baseline==1 || fixedCurve?points[i].y:Model.Sample(d,series,points[i].x);
                        if(!Finite(a)||!Finite(b))continue;
                        Line(mesh,Point(points[i-1].x,a),Point(points[i].x,b),c,baseline==1?1.2f:2);
                    }
                }
            }
            for(int series=0;series<d.series.Length;series++) {
                float x=0,y=0;bool marker=false;
                if(d.kind=="driver-balance"){x=-100;y=Model.Sample(d,0,x);marker=Finite(y);}
                else if(d.kind=="tyre-longitudinal"||d.kind=="tyre-lateral") {
                    foreach(var point in d.series[series].points)if(point.y>y){x=point.x;y=point.y;}marker=true;
                }
                if(marker){var point=Point(x,y);Line(mesh,point-new Vector2(2,0),point+new Vector2(2,0),series==0?Gold:Blue,6);}
            }
        }
        Vector2 Point(float x,float y)=>new Vector2((x-Definition.xMin)/(Definition.xMax-Definition.xMin)*rectTransform.rect.width,
            -rectTransform.rect.height+Mathf.Clamp01((y-Definition.yMin)/(Definition.yMax-Definition.yMin))*rectTransform.rect.height);
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static void Line(VertexHelper mesh,Vector2 a,Vector2 b,Color color,float width) {
            var normal=new Vector2(-(b-a).y,(b-a).x).normalized*width*.5f;int start=mesh.currentVertCount;
            mesh.AddVert(a-normal,color,Vector2.zero);mesh.AddVert(a+normal,color,Vector2.zero);
            mesh.AddVert(b+normal,color,Vector2.zero);mesh.AddVert(b-normal,color,Vector2.zero);
            mesh.AddTriangle(start,start+1,start+2);mesh.AddTriangle(start,start+2,start+3);
        }
    }
}
