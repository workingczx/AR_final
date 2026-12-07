using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Nominal ghost of the exact reviewed print parts in P002 patient-local metres.
/// This is a placement guide, not a measured physical registration.
/// </summary>
public sealed class PrintedBasePreview : MonoBehaviour
{
    static readonly string[] ResourceNames = {
        "PrintedBaseP002", "PrintedHeadLeftP002", "PrintedHeadRightP002",
        "PrintedInsertLeftP002", "PrintedInsertRightP002"
    };
    static readonly string[] PartNames = {
        "Printed base", "Printed head left", "Printed head right",
        "Printed nasal insert left", "Printed nasal insert right"
    };
    static readonly Color[] PartColors = {
        new Color(.20f, .75f, .90f, .26f),
        new Color(.72f, .85f, .91f, .16f), new Color(.72f, .85f, .91f, .16f),
        new Color(.95f, .67f, .36f, .24f), new Color(.95f, .67f, .36f, .24f)
    };

    Transform root;
    readonly Transform[] parts = new Transform[5];
    readonly Transform[] markers = new Transform[4];
    readonly Transform[] labels = new Transform[4];
    readonly Mesh[] inactiveMarkerMeshes = new Mesh[4];
    readonly Mesh[] meshes = new Mesh[5];
    readonly Material[] materials = new Material[9];
    Mesh activeRingMesh;
    int nextLandmark = -1;

    public Transform Root => root;
    public Vector3 BaseCenterLocal => PrintedBaseLandmarks.BaseCenterLocal;
    public Transform PartRoot(int index) => index >= 0 && index < parts.Length
        ? parts[index] : throw new ArgumentOutOfRangeException(nameof(index));
    public Transform LandmarkTransform(int index) => index >= 0 && index < markers.Length
        ? markers[index] : throw new ArgumentOutOfRangeException(nameof(index));

    public void Initialize(Transform patientRoot)
    {
        if (patientRoot == null) throw new ArgumentNullException(nameof(patientRoot));
        if (root != null)
        {
            if (root.parent == patientRoot) return;
            Dispose();
        }
        Vector3 scale = patientRoot.lossyScale;
        if (Vector3.Distance(scale, Vector3.one) > .001f)
            throw new InvalidOperationException("Printed ghost requires a unit-scale patient frame.");
        Shader shader = Resources.Load<Shader>("EndoscopeSurface");
        if (shader == null) throw new InvalidOperationException("Missing EndoscopeSurface shader.");
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null || font.material == null)
            throw new InvalidOperationException("Missing Unity LegacyRuntime.ttf font or atlas material.");

        try
        {
            activeRingMesh = CreateRingMesh();
            root = new GameObject("Reviewed printed assembly ghost").transform;
            root.SetParent(patientRoot, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one;
            for (int i = 0; i < parts.Length; i++)
            {
                TextAsset asset = Resources.Load<TextAsset>(ResourceNames[i]);
                if (asset == null) throw new InvalidOperationException("Missing reviewed print mesh: " + ResourceNames[i]);
                meshes[i] = PatientGeometry.ReadDisplayMesh(asset.bytes, PartNames[i]);
                materials[i] = GhostMaterial(shader, PartNames[i], PartColors[i], 3000 + i);
                var part = new GameObject(PartNames[i]).transform;
                part.SetParent(root, false);
                part.localPosition = Vector3.zero;
                part.localRotation = Quaternion.identity;
                part.localScale = Vector3.one;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = meshes[i];
                var renderer = part.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = materials[i];
                Configure(renderer);
                parts[i] = part;
            }
            for (int i = 0; i < markers.Length; i++)
            {
                string id = PrintedBaseLandmarks.LandmarkId(i);
                var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
                marker.name = id + " nominal print datum";
                marker.SetParent(root, false);
                marker.localPosition = PrintedBaseLandmarks.PositionLocal(i);
                DestroyOwned(marker.GetComponent<Collider>());
                inactiveMarkerMeshes[i] = marker.GetComponent<MeshFilter>().sharedMesh;
                materials[5 + i] = GhostMaterial(shader, id + " highlight",
                    i == 3 ? new Color(1f, .58f, .18f, .94f) : new Color(.12f, .96f, .92f, .94f), 3050 + i);
                materials[5 + i].SetFloat("_DepthTest", (float)CompareFunction.Always);
                var renderer = marker.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = materials[5 + i];
                Configure(renderer);
                markers[i] = marker;

                var label = new GameObject(id + " label").AddComponent<TextMesh>();
                label.text = id;
                label.font = font;
                label.fontSize = 32;
                label.characterSize = .006f;
                label.anchor = TextAnchor.MiddleCenter;
                label.color = i == 3 ? new Color(1f, .7f, .35f) : Color.cyan;
                label.transform.SetParent(root, false);
                label.transform.localPosition = PrintedBaseLandmarks.PositionLocal(i) + Vector3.up * .019f;
                var textRenderer = label.GetComponent<MeshRenderer>();
                if (textRenderer == null) textRenderer = label.gameObject.AddComponent<MeshRenderer>();
                textRenderer.sharedMaterial = font.material;
                Configure(textRenderer);
                labels[i] = label.transform;
            }
            SetGuide(false, -1);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Show the ghost and B1-B4; emphasize one target, or -1 for none.</summary>
    public void SetGuide(bool visible, int nextLandmark)
    {
        if (nextLandmark < -1 || nextLandmark > 3)
            throw new ArgumentOutOfRangeException(nameof(nextLandmark));
        this.nextLandmark = nextLandmark;
        for (int i = 0; i < markers.Length; i++)
            if (markers[i] != null)
            {
                bool active = i == nextLandmark;
                markers[i].GetComponent<MeshFilter>().sharedMesh = active ? activeRingMesh : inactiveMarkerMeshes[i];
                markers[i].localRotation = Quaternion.identity;
                markers[i].localScale = Vector3.one *
                    (PrintedBaseLandmarks.FeatureRadiusMm(i) * .002f * (active ? 2.7f : 1f));
                materials[5 + i].SetColor("_Color", active ? new Color(1f, .94f, .08f, 1f) :
                    (i == 3 ? new Color(1f, .52f, .20f, .42f) : new Color(.12f, .9f, .85f, .42f)));
                materials[5 + i].SetFloat("_Cull", (float)(active ? CullMode.Off : CullMode.Back));
                TextMesh label = labels[i] != null ? labels[i].GetComponent<TextMesh>() : null;
                if (label != null)
                {
                    label.color = active ? new Color(1f, .96f, .12f, 1f) :
                        (i == 3 ? new Color(1f, .66f, .34f, .65f) : new Color(.55f, .88f, .88f, .65f));
                    label.characterSize = active ? .009f : .006f;
                }
            }
        if (root != null) root.gameObject.SetActive(visible);
    }

    void LateUpdate()
    {
        if (root == null || !root.gameObject.activeInHierarchy || Camera.main == null) return;
        FaceViewer(Camera.main.transform);
    }

    /// <summary>Orient the active hollow target and labels for this viewer.</summary>
    public void FaceViewer(Transform viewer)
    {
        if (viewer == null) throw new ArgumentNullException(nameof(viewer));
        if (root == null) return;
        if (nextLandmark >= 0 && markers[nextLandmark] != null)
            markers[nextLandmark].rotation = viewer.rotation;
        for (int i = 0; i < labels.Length; i++)
            if (labels[i] != null && markers[i] != null)
            {
                labels[i].position = markers[i].position + viewer.up * .019f;
                labels[i].rotation = viewer.rotation;
            }
    }

    static Mesh CreateRingMesh()
    {
        const int segments = 40;
        var vertices = new Vector3[segments * 2];
        var indices = new int[segments * 6];
        for (int i = 0; i < segments; i++)
        {
            float angle = 2f * Mathf.PI * i / segments;
            float x = Mathf.Cos(angle), y = Mathf.Sin(angle);
            vertices[2 * i] = new Vector3(x * .5f, y * .5f, 0);
            vertices[2 * i + 1] = new Vector3(x * .325f, y * .325f, 0);
            int next = (i + 1) % segments, k = i * 6;
            indices[k] = 2 * i;
            indices[k + 1] = 2 * next;
            indices[k + 2] = 2 * i + 1;
            indices[k + 3] = 2 * i + 1;
            indices[k + 4] = 2 * next;
            indices[k + 5] = 2 * next + 1;
        }
        var ring = new Mesh { name = "Open-center registration target", vertices = vertices, triangles = indices };
        ring.RecalculateNormals();
        return ring;
    }

    static Material GhostMaterial(Shader shader, string name, Color color, int queue)
    {
        var material = new Material(shader) { name = name, renderQueue = queue };
        material.SetFloat("_Mode", 3);
        material.SetFloat("_Cull", (float)CullMode.Back);
        material.SetFloat("_DepthWrite", 0);
        material.SetColor("_Color", color);
        return material;
    }

    static void Configure(MeshRenderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    public void Dispose()
    {
        if (root != null) DestroyOwned(root.gameObject);
        root = null;
        Array.Clear(parts, 0, parts.Length);
        Array.Clear(markers, 0, markers.Length);
        Array.Clear(labels, 0, labels.Length);
        foreach (Mesh mesh in meshes) DestroyOwned(mesh);
        DestroyOwned(activeRingMesh);
        foreach (Material material in materials) DestroyOwned(material);
        Array.Clear(meshes, 0, meshes.Length);
        Array.Clear(materials, 0, materials.Length);
        Array.Clear(inactiveMarkerMeshes, 0, inactiveMarkerMeshes.Length);
        activeRingMesh = null;
        nextLandmark = -1;
    }

    void OnDestroy() => Dispose();

    static void DestroyOwned(UnityEngine.Object value)
    {
        if (value == null) return;
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }
}
