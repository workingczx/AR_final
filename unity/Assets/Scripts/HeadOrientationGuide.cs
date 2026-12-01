using UnityEngine;
using UnityEngine.UI;

/// <summary>A lateral orientation sketch, displayed beside the registered geometry.</summary>
public sealed class HeadOrientationGuide : MaskableGraphic
{
    static readonly Vector2[] Contour = {
        new(.24f,.07f), new(.31f,.25f), new(.22f,.37f), new(.16f,.55f), new(.17f,.74f),
        new(.27f,.87f), new(.42f,.94f), new(.59f,.93f), new(.71f,.83f), new(.75f,.71f),
        new(.77f,.61f), new(.89f,.49f), new(.77f,.46f), new(.75f,.40f), new(.79f,.36f),
        new(.74f,.33f), new(.74f,.26f), new(.68f,.21f), new(.56f,.22f), new(.53f,.09f)
    };

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect bounds = rectTransform.rect;
        for (int i = 1; i < Contour.Length; i++)
            Segment(mesh,Point(bounds,Contour[i-1]),Point(bounds,Contour[i]),2,color);
        var nasal = new Color32(82,200,222,255);
        Vector2 point = Point(bounds,new Vector2(.77f,.49f));
        Segment(mesh,point+Vector2.left*8,point+Vector2.right*8,3,nasal);
        Segment(mesh,point+Vector2.down*6,point+Vector2.up*6,3,nasal);
    }

    static Vector2 Point(Rect rect, Vector2 p) => new(rect.xMin+p.x*rect.width,rect.yMin+p.y*rect.height);

    static void Segment(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color32 tint)
    {
        Vector2 direction = (b-a).normalized;
        Vector2 normal = new Vector2(-direction.y,direction.x)*width*.5f;
        int i = mesh.currentVertCount;
        mesh.AddVert(a+normal,tint,Vector2.zero);
        mesh.AddVert(a-normal,tint,Vector2.zero);
        mesh.AddVert(b-normal,tint,Vector2.zero);
        mesh.AddVert(b+normal,tint,Vector2.zero);
        mesh.AddTriangle(i,i+1,i+2);
        mesh.AddTriangle(i,i+2,i+3);
    }
}
