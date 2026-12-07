using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Renders the printed mount and dummy as one controller-relative tip-frame assembly.</summary>
public sealed class ToolAlignmentPreview : MonoBehaviour
{
    Transform poseRoot, mountRoot, dummyRoot;
    Mesh mountMesh, dummyMesh, guideMesh;
    Material mountMaterial, dummyMaterial, outlineMaterial;
    MeshRenderer guideRenderer;
    bool visible, outlineVisible = true, mountVisible = true, dummyVisible = true;

    public Transform PoseRoot => poseRoot;
    public Transform MountRoot => mountRoot;
    public Transform DummyRoot => dummyRoot;
    public bool IsVisible => visible;
    public bool OutlineVisible => outlineVisible;
    public bool MountVisible => mountVisible;
    public bool DummyVisible => dummyVisible;

    public void Initialize(Transform sceneRoot)
    {
        if (sceneRoot == null) throw new System.ArgumentNullException(nameof(sceneRoot));
        if (poseRoot != null)
        {
            if (poseRoot.parent == sceneRoot) return;
            Dispose();
        }

        Shader shader = Resources.Load<Shader>("EndoscopeSurface");
        if (shader == null) throw new System.InvalidOperationException("Resources/EndoscopeSurface shader is required for the Quest tool overlay.");

        try
        {
            mountMesh = AlignmentToolMeshes.CreateMountMesh();
            dummyMesh = AlignmentToolMeshes.CreateDummyMesh();
            poseRoot = new GameObject("Session-only virtual tool fit (tip frame)").transform;
            poseRoot.SetParent(sceneRoot, false);
            poseRoot.localPosition = Vector3.zero;
            poseRoot.localRotation = Quaternion.identity;
            poseRoot.localScale = Vector3.one;

            // Uniform alpha lets the operator see the real tool through the metrically sized CAD.
            mountMaterial = CreateGhostMaterial(shader, "Virtual controller mount", new Color(.10f,.83f,.78f,.36f), 3000);
            dummyMaterial = CreateGhostMaterial(shader, "Virtual dummy endoscope", new Color(.98f,.55f,.19f,.58f), 3001);
            outlineMaterial = CreateGhostMaterial(shader, "Tip and shaft alignment guide", new Color(.97f,.98f,.72f,.95f), 3002);

            mountRoot = CreateMeshRoot("Printed controller mount", mountMesh, mountMaterial);
            dummyRoot = CreateMeshRoot("Printed dummy endoscope", dummyMesh, dummyMaterial);
            guideMesh = CreateShaftGuide();
            var guide = CreateMeshRoot("Tip ring and exposed shaft centerline", guideMesh, outlineMaterial);
            guide.SetParent(dummyRoot, false);
            guideRenderer = guide.GetComponent<MeshRenderer>();
            SetMountVisible(mountVisible);
            SetDummyVisible(dummyVisible);
            guideRenderer.enabled = outlineVisible && dummyVisible;
            SetVisible(false);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    Transform CreateMeshRoot(string name, Mesh mesh, Material material)
    {
        var root = new GameObject(name).transform;
        root.SetParent(poseRoot, false);
        root.localPosition = Vector3.zero;
        root.localRotation = Quaternion.identity;
        root.localScale = Vector3.one;
        var filter = root.gameObject.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var renderer = root.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        ConfigureRenderer(renderer);
        return root;
    }

    static Mesh CreateShaftGuide()
    {
        // Three unscaled 4 mm sight rings share the exact tip position. The line extends
        // proximally to the front of the physical stop collar, 23 mm behind the tip.
        const int segments = 32;
        const float radius = .002f;
        var vertices = new Vector3[2 + 3 * segments];
        var lines = new int[2 + 6 * segments];
        vertices[1] = Vector3.back * .023f;
        lines[1] = 1;
        for (int ring=0; ring<3; ring++)
        {
            int first = 2 + ring * segments;
            for (int i=0; i<segments; i++)
            {
                float a = Mathf.PI * 2 * i / segments;
                float u = radius * Mathf.Cos(a), v = radius * Mathf.Sin(a);
                vertices[first+i] = ring == 0 ? new Vector3(u,v,0) :
                    ring == 1 ? new Vector3(u,0,v) : new Vector3(0,u,v);
                int line = 2 + 2 * (ring * segments + i);
                lines[line] = first+i;
                lines[line+1] = first+(i+1)%segments;
            }
        }
        var mesh = new Mesh { name = "Tip ring and shaft guide", vertices = vertices };
        mesh.SetIndices(lines,MeshTopology.Lines,0);
        return mesh;
    }

    static Material CreateGhostMaterial(Shader shader, string name, Color color, int queue)
    {
        var material = new Material(shader) { name = name, renderQueue = queue };
        // EndoscopeSurface mode 3 outputs _Color RGBA and supports stereo instancing.
        material.SetFloat("_Mode",3);
        material.SetColor("_Color",color);
        material.SetFloat("_Cull",(float)CullMode.Back);
        material.SetFloat("_DepthWrite",0);
        return material;
    }

    static void ConfigureRenderer(MeshRenderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    public void SetWorldPose(Pose tipWorld)
    {
        if (poseRoot == null) throw new System.InvalidOperationException("Call Initialize before setting the tool pose.");
        poseRoot.SetPositionAndRotation(tipWorld.position,tipWorld.rotation);
        poseRoot.localScale = Vector3.one;
    }

    public void SetVisible(bool value)
    {
        visible = value;
        if (poseRoot != null) poseRoot.gameObject.SetActive(value);
    }

    public void SetMountVisible(bool value)
    {
        mountVisible = value;
        if (mountRoot != null) mountRoot.gameObject.SetActive(value);
    }

    public void SetDummyVisible(bool value)
    {
        dummyVisible = value;
        if (dummyRoot != null) dummyRoot.gameObject.SetActive(value);
        if (guideRenderer != null) guideRenderer.enabled = outlineVisible && dummyVisible;
    }

    public void SetOutlineVisible(bool value)
    {
        outlineVisible = value;
        // The guide belongs to the dummy view and cannot appear by itself.
        if (guideRenderer != null) guideRenderer.enabled = outlineVisible && dummyVisible;
    }

    public void Dispose()
    {
        SetVisible(false);
        DestroyOwned(mountMesh);
        DestroyOwned(dummyMesh);
        DestroyOwned(guideMesh);
        DestroyOwned(mountMaterial);
        DestroyOwned(dummyMaterial);
        DestroyOwned(outlineMaterial);
        DestroyOwned(poseRoot != null ? poseRoot.gameObject : null);
        mountMesh = dummyMesh = guideMesh = null;
        mountMaterial = dummyMaterial = outlineMaterial = null;
        poseRoot = mountRoot = dummyRoot = null;
        guideRenderer = null;
    }

    void OnDestroy() => Dispose();

    static void DestroyOwned(Object item)
    {
        if (item == null) return;
        if (Application.isPlaying) Object.Destroy(item);
        else Object.DestroyImmediate(item);
    }
}
