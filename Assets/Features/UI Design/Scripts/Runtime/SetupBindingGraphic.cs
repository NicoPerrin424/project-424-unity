using UnityEngine;
using UnityEngine.UI;
namespace Perrinn424.UI
{
    // Border and controller mark share the original button hit area; this graphic never receives input.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class SetupBindingGraphic : MaskableGraphic
    {
        public bool Assigning,Bound;
        protected override void OnPopulateMesh(VertexHelper vh) {
            vh.Clear();if(!Assigning)return;
            var r=rectTransform.rect;Color ink=Bound?Perrinn.Drive424.SetupMenuDefinition.Shared.Accent:(Color)new Color32(118,185,194,255);
            for(float x=r.xMin;x<r.xMax;x+=6) {
                float w=Bound?r.width:Mathf.Min(3,r.xMax-x);
                Quad(vh,x,r.yMin,w,1,ink);Quad(vh,x,r.yMax-1,w,1,ink);if(Bound)break;
            }
            for(float y=r.yMin;y<r.yMax;y+=6) {
                float h=Bound?r.height:Mathf.Min(3,r.yMax-y);
                Quad(vh,r.xMin,y,1,h,ink);Quad(vh,r.xMax-1,y,1,h,ink);if(Bound)break;
            }
            float left=r.xMax-12,top=r.yMax-5;
            Quad(vh,left,top-5,9,1,ink);Quad(vh,left,top,9,1,ink);
            Quad(vh,left,top-5,1,5,ink);Quad(vh,left+8,top-5,1,5,ink);
            Quad(vh,left+2,top-4,1,3,ink);Quad(vh,left+1,top-3,3,1,ink);Quad(vh,left+6,top-3,1,1,ink);
        }
        static void Quad(VertexHelper vh,float x,float y,float w,float h,Color c) {
            int i=vh.currentVertCount;vh.AddVert(new Vector3(x,y),c,Vector2.zero);vh.AddVert(new Vector3(x+w,y),c,Vector2.zero);
            vh.AddVert(new Vector3(x+w,y+h),c,Vector2.zero);vh.AddVert(new Vector3(x,y+h),c,Vector2.zero);vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
        }
    }
}
