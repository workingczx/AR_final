using System.IO;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Independent full-head orientation thumbnail. No patient transform or collision link.</summary>
public sealed class GenericHeadPreview : MonoBehaviour
{
    Camera preview;
    RenderTexture texture;
    RawImage view;
    Mesh mesh;
    Material material;

    public void Initialize(RawImage target, TextAsset asset)
    {
        view = target;
        using var reader = new BinaryReader(new MemoryStream(asset.bytes));
        var vertices = new Vector3[reader.ReadInt32()];
        var indices = new int[reader.ReadInt32()];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        for (int i = 0; i < indices.Length; i++) indices[i] = reader.ReadInt32();

        var scene = new GameObject("Generic reference thumbnail scene");
        scene.transform.SetParent(transform,false);
        scene.transform.position = new Vector3(30,0,0);
        var head = new GameObject("Unregistered MakeHuman head");
        head.layer = 9;
        head.transform.SetParent(scene.transform,false);
        mesh = new Mesh { vertices = vertices, triangles = indices };
        mesh.RecalculateNormals();
        head.AddComponent<MeshFilter>().sharedMesh = mesh;
        material = new Material(Resources.Load<Shader>("EndoscopeSurface"));
        material.SetColor("_Color",new Color(.72f,.54f,.47f));
        material.SetFloat("_DepthWrite",1);
        material.SetFloat("_AnatomyDisplay",0);
        material.renderQueue = 2000;
        head.AddComponent<MeshRenderer>().sharedMaterial = material;

        preview = new GameObject("Independent head preview camera").AddComponent<Camera>();
        preview.transform.SetParent(scene.transform,false);
        preview.transform.localPosition = new Vector3(.30f,.025f,.26f);
        preview.transform.LookAt(scene.transform.position,Vector3.up);
        preview.cullingMask = 1 << 9;
        preview.nearClipPlane = .03f;
        preview.farClipPlane = 1;
        preview.clearFlags = CameraClearFlags.SolidColor;
        preview.backgroundColor = new Color(.06f,.09f,.12f,1);
        preview.orthographic = true;
        preview.orthographicSize = .145f;
        preview.stereoTargetEye = StereoTargetEyeMask.None;
        texture = new RenderTexture(160,192,16);
        preview.targetTexture = texture;
        view.texture = texture;
    }

    void LateUpdate()
    {
        if (preview != null) preview.enabled = view != null && view.isActiveAndEnabled;
    }

    void OnDestroy()
    {
        if (texture != null) texture.Release();
        foreach (Object item in new Object[] {texture,mesh,material})
        {
            if (item == null) continue;
            if (Application.isPlaying) Destroy(item);
            else DestroyImmediate(item);
        }
    }
}
