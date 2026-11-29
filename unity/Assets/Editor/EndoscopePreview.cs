using System;
using System.IO;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;

// Batch only: renders the real demo cameras without changing the user's open scene.
public static class EndoscopePreview
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Capture()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run preview capture in a separate Unity batch process.");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var demo = new GameObject("Preview demo").AddComponent<EndoscopeDemo>();
        Invoke(demo,"Start");
        var motion = Field<ScopeMotion>(demo,"motion");
        for (int i = 0; i < 10; i++) motion.Input(Vector2.up,false,.1f);
        var views = Field<EndoscopeViewState>(demo,"views");
        var external = Field<Camera>(demo,"mainCamera");
        var internalCamera = Field<Camera>(demo,"tipCamera");
        external.rect = new Rect(0,0,1,1);
        string output = Path.GetFullPath("Builds/Preview");
        Directory.CreateDirectory(output);

        Invoke(demo,"UpdatePose");
        var externalOn = Render(external,800,700);
        var internalOpaque = Render(internalCamera,640,480);
        Save(externalOn,output,"external-window-on.png");
        Save(internalOpaque,output,"internal-opaque.png");

        views.ToggleWindow();
        Invoke(demo,"UpdatePose");
        var externalOff = Render(external,800,700);
        var unchangedInternal = Render(internalCamera,640,480);
        AssertSame(internalOpaque,unchangedInternal,"External window toggle changed the internal camera");
        AssertDifferent(externalOn,externalOff,"External window toggle did not alter the rendered anatomy");
        Save(externalOff,output,"external-window-off.png");

        views.ToggleInternal();
        Invoke(demo,"UpdatePose");
        var internalSeeThrough = Render(internalCamera,640,480);
        var unchangedExternal = Render(external,800,700);
        AssertSame(externalOff,unchangedExternal,"Internal toggle changed the external camera");
        AssertDifferent(internalOpaque,internalSeeThrough,"Internal toggle did not alter the rendered tip view");
        Save(internalSeeThrough,output,"internal-see-through.png");

        // Preview the physical compositing pass using virtual anatomy only. This does not
        // load, approve, or activate a physical calibration or claim a hardware result.
        views.ToggleWindow();
        Invoke(demo,"UpdatePose");
        var anatomy = Field<Material>(demo,"anatomyMaterial");
        anatomy.SetFloat("_PhysicalPortal",1);
        anatomy.SetFloat("_DepthWrite",1);
        anatomy.renderQueue = 2000;
        Field<Transform>(demo,"portalBacking").gameObject.SetActive(true);
        external.orthographic = false;
        external.fieldOfView = 35;
        var portal = Render(external,800,700);
        Save(portal,output,"synthetic-portal-preview.png");
        File.WriteAllText(Path.Combine(output,"preview-info.txt"),
            "Software camera renders only. Synthetic virtual anatomy; no physical calibration or hardware validation.\n" +
            "Render checks passed: external toggle changes external image only; internal toggle changes internal image only.\n" +
            "Portal image previews the opaque backing and cutaway mesh pass against a virtual background. Quest stereo/passthrough remains unvalidated.\n");
        Debug.Log("Camera preview and rendered-toggle independence checks passed: " + output);
        foreach (var image in new[] {externalOn,internalOpaque,externalOff,unchangedInternal,internalSeeThrough,unchangedExternal,portal}) UnityEngine.Object.DestroyImmediate(image);
    }

    static Texture2D Render(Camera camera, int width, int height)
    {
        var target = new RenderTexture(width,height,24);
        RenderTexture priorTarget = camera.targetTexture, priorActive = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(width,height,TextureFormat.RGBA32,false);
            image.ReadPixels(new Rect(0,0,width,height),0,0);
            image.Apply();
            return image;
        }
        finally
        {
            camera.targetTexture = priorTarget;
            RenderTexture.active = priorActive;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    static void Save(Texture2D image, string directory, string name) => File.WriteAllBytes(Path.Combine(directory,name),image.EncodeToPNG());
    static T Field<T>(EndoscopeDemo demo, string field) => (T)typeof(EndoscopeDemo).GetField(field,Fields).GetValue(demo);
    static void Invoke(EndoscopeDemo demo, string method) => typeof(EndoscopeDemo).GetMethod(method,Fields).Invoke(demo,null);
    static bool Equal(Texture2D first, Texture2D second)
    {
        Color32[] a = first.GetPixels32(), b = second.GetPixels32();
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;
        return true;
    }
    static void AssertSame(Texture2D first, Texture2D second, string message) { if (!Equal(first,second)) throw new InvalidOperationException(message); }
    static void AssertDifferent(Texture2D first, Texture2D second, string message) { if (Equal(first,second)) throw new InvalidOperationException(message); }
}
