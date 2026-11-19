using UnityEngine;
using UnityEngine.UI;
namespace Perrinn.Drive424
{
    // Small vector icons avoid font-dependent symbols on desktop and VR.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class Drive424TrafficStatusIcon : MaskableGraphic
    {
        public enum Kind { Collision, Physics, Visibility }
        public Kind Symbol;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var bounds=rectTransform.rect;var center=bounds.center;
            float radius=Mathf.Min(bounds.width,bounds.height)*.32f;
            if(Symbol==Kind.Visibility) {
                for(int side=-1;side<=1;side+=2) {
                    Vector2 previous=center+new Vector2(-radius,0);
                    for(int i=1;i<=12;i++) {
                        float t=i/12f;var point=center+new Vector2((2*t-1)*radius,side*Mathf.Sin(t*Mathf.PI)*radius*.6f);
                        Line(mesh,previous,point);previous=point;
                    }
                }
                Circle(mesh,center,radius*.25f);
            } else {
                Circle(mesh,center,radius*(Symbol==Kind.Physics?.7f:1));
                if(Symbol==Kind.Physics) {
                    Circle(mesh,center,radius*.23f);
                    for(int i=0;i<8;i++) {float angle=i*Mathf.PI/4;var direction=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));Line(mesh,center+direction*radius*.65f,center+direction*radius);}
                }
            }
            Line(mesh,center+new Vector2(-radius,radius),center+new Vector2(radius,-radius));
        }
        void Circle(VertexHelper mesh,Vector2 center,float radius)
        {
            for(int i=0;i<20;i++) {
                float a=i*Mathf.PI/10,b=(i+1)*Mathf.PI/10;
                Line(mesh,center+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius,center+new Vector2(Mathf.Cos(b),Mathf.Sin(b))*radius);
            }
        }
        void Line(VertexHelper mesh,Vector2 a,Vector2 b)
        {
            var perpendicular=new Vector2(a.y-b.y,b.x-a.x).normalized*.75f;
            int start=mesh.currentVertCount;
            mesh.AddVert(a-perpendicular,color,Vector2.zero);mesh.AddVert(a+perpendicular,color,Vector2.zero);
            mesh.AddVert(b+perpendicular,color,Vector2.zero);mesh.AddVert(b-perpendicular,color,Vector2.zero);
            mesh.AddTriangle(start,start+1,start+2);mesh.AddTriangle(start,start+2,start+3);
        }
    }
}
