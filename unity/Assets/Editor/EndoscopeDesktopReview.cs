using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

// Editor-only checks drive the actual Play-mode Update loop with keyboard events.
// They do not exercise Quest hardware, passthrough, or physical registration.
[InitializeOnLoad]
public static class EndoscopeDesktopReview
{
    const string ScenePath = "Assets/Endoscope.unity";
    const string ActiveKey = "EndoscopeDesktopReview.Active";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static Keyboard testKeyboard, previousKeyboard;
    static EndoscopeDemo demo;
    static ScopeMotion motion;
    static EndoscopeViewState views;
    static int step, lastFrame;
    static double nextTime, deadline;
    static float previousZ, initialOpacity;
    static Quaternion previousRotation;
    static readonly List<string> checks = new List<string>();

    [Serializable] sealed class Report
    {
        public string editorVersion;
        public string scene = ScenePath;
        public bool actualPlayMode = true;
        public string inputMethod = "Queued Input System keyboard events processed by the running EndoscopeDemo.Update";
        public bool passed;
        public string[] checks;
        public string failure;
        public string hardwareStatus = "Quest, physical endoscope and printed-model validation pending";
        public string visualReview = "Automated behavior only; inspect the Game view separately for UI readability";
    }

    static EndoscopeDesktopReview()
    {
        EditorApplication.playModeStateChanged += PlayStateChanged;
        EditorApplication.update += Tick;
    }

    [MenuItem("Endoscope/Open demo scene")]
    public static void OpenScene() => TryOpenScene();

    static bool TryOpenScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play mode before opening the demo scene.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
        if (!File.Exists(ScenePath)) throw new FileNotFoundException("Demo scene missing; open the repository's unity folder.", ScenePath);
        EditorSceneManager.OpenScene(ScenePath);
        return true;
    }

    [MenuItem("Endoscope/Start desktop demo")]
    public static void OpenAndPlay()
    {
        if (!TryOpenScene()) return;
        FocusGameView();
        EditorApplication.isPlaying = true;
    }

    [MenuItem("Endoscope/Run desktop Play-mode checks")]
    public static void RunChecks()
    {
        if (!TryOpenScene()) return;
        SessionState.SetBool(ActiveKey,true);
        FocusGameView();
        EditorApplication.isPlaying = true;
    }

    static void FocusGameView()
    {
        var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
        if (type == null) throw new InvalidOperationException("Unity Game view unavailable.");
        EditorWindow.GetWindow(type).Focus();
    }

    static void PlayStateChanged(PlayModeStateChange change)
    {
        if (!SessionState.GetBool(ActiveKey,false)) return;
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            checks.Clear(); step = 0; lastFrame = -1;
            previousKeyboard = Keyboard.current;
            testKeyboard = InputSystem.AddDevice<Keyboard>("AR desktop review keyboard");
            testKeyboard.MakeCurrent();
            nextTime = EditorApplication.timeSinceStartup + 2;
            deadline = EditorApplication.timeSinceStartup + 90;
        }
    }

    static T Field<T>(string name) => (T)typeof(EndoscopeDemo).GetField(name,Private).GetValue(demo);
    static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        checks.Add(message);
    }
    static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(testKeyboard,new KeyboardState(keys));

    static T Control<T>(string name) where T : Component
    {
        foreach (T control in Field<NavigationPanel>("navigation").GetComponentsInChildren<T>())
            if (control.name == name) return control;
        throw new InvalidOperationException("Navigation control missing: " + name);
    }

    static void Synchronized()
    {
        var camera = Field<Camera>("tipCamera");
        Require(Vector3.Distance(camera.transform.localPosition,motion.CameraPosition) < 1e-6f,
            "Tip camera follows accepted scope position");
        var actualRotation = camera.transform.localRotation;
        Require((actualRotation*Vector3.forward-motion.Rotation*Vector3.forward).sqrMagnitude < 1e-8f &&
            (actualRotation*Vector3.up-motion.Rotation*Vector3.up).sqrMagnitude < 1e-8f,
            "Tip camera follows accepted scope orientation");
        var marker = Field<Transform>("marker");
        Require(Vector3.Distance(marker.localPosition,motion.Tip) < 1e-6f,
            "External scope marker follows the same accepted pose");
    }

    static void Tick()
    {
        if (!SessionState.GetBool(ActiveKey,false) || !EditorApplication.isPlaying || testKeyboard == null) return;
        if (EditorApplication.timeSinceStartup > deadline) { Finish("Play-mode check timed out."); return; }
        if (EditorApplication.timeSinceStartup < nextTime || Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        nextTime = EditorApplication.timeSinceStartup + .18;
        try
        {
            switch (step++)
            {
                case 0:
                    demo = UnityEngine.Object.FindFirstObjectByType<EndoscopeDemo>();
                    Require(demo != null,"Correct scene starts the demo component");
                    motion = Field<ScopeMotion>("motion"); views = Field<EndoscopeViewState>("views");
                    Require(motion != null && Field<Camera>("mainCamera") != null,"External anatomy camera is initialized");
                    Require(Field<Camera>("tipCamera").targetTexture != null,"Internal camera has a live render target");
                    Require(views.AnatomyWindow && !views.InternalSeeThrough,"Independent views have their documented initial states");
                    initialOpacity = Field<float>("opacity");
                    previousZ = motion.Tip.z; Keys(Key.W); break;
                case 1:
                    Keys(); Require(motion.Tip.z > previousZ + 1e-5f,"W inserts the scope in Play mode"); Synchronized();
                    previousZ = motion.Tip.z; Keys(Key.S); break;
                case 2:
                    Keys(); Require(motion.Tip.z < previousZ - 1e-5f,"S withdraws the scope in Play mode");
                    previousRotation = motion.Rotation; Keys(Key.D); break;
                case 3:
                    Keys(); Require(Quaternion.Angle(previousRotation,motion.Rotation) > .1f,"D aims the scope in Play mode");
                    Synchronized(); Keys(Key.T); break;
                case 4:
                    Keys(); Require(!views.AnatomyWindow && !views.InternalSeeThrough,"T toggles only the external anatomy window");
                    Keys(Key.V); break;
                case 5:
                    Keys(); Require(!views.AnatomyWindow && views.InternalSeeThrough,"V toggles only internal see-through");
                    Synchronized(); Keys(Key.M); break;
                case 6:
                    Keys(); Require(Field<bool>("modified"),"M selects the controlled synthetic modification");
                    Require(motion.Request(motion.Tip,motion.Rotation),"The accepted simulated pose remains valid after model switching");
                    Keys(Key.Space); break;
                case 7:
                    Keys(); Require(motion.Tip.magnitude < 1e-6f && Quaternion.Angle(motion.Rotation,Quaternion.identity) < .02f,"Space resets the simulated scope");
                    Require(!views.AnatomyWindow && views.InternalSeeThrough,"Reset preserves independent view choices");
                    Synchronized(); Keys(Key.Equals); break;
                case 8:
                    Keys(); Require(Field<float>("opacity") > initialOpacity,"Plus raises window opacity"); Keys(Key.Minus); break;
                case 9:
                    Keys(); Require(Mathf.Abs(Field<float>("opacity")-initialOpacity) < 1e-5f,"Minus restores window opacity"); Keys(Key.T); break;
                case 10:
                    Keys(); Require(views.AnatomyWindow && views.InternalSeeThrough,"Both see-through views can be enabled together");
                    Synchronized();
                    Control<Button>("Global X-Ray").onClick.Invoke();
                    Control<Slider>("Window radius").value = 17;
                    Control<Button>("Camera frustum").onClick.Invoke();
                    Control<Button>("Highlight differences").onClick.Invoke();
                    break;
                case 11:
                    Require(Field<Material>("anatomyMaterial").GetFloat("_AnatomyDisplay") == 2,
                        "Global X-Ray control updates the external anatomy shader");
                    Require(Mathf.Abs(Field<float>("windowRadiusM") - .017f) < 1e-6f,
                        "Window radius control uses millimetres");
                    Require(!Field<LineRenderer>("frustum").enabled,
                        "Camera-frustum control changes only its visibility");
                    Require(!Field<MeshRenderer>("difference").enabled && !Field<MeshRenderer>("internalDifference").enabled,
                        "Difference highlight can be disabled independently");
                    Require(Field<bool>("modified") && views.InternalSeeThrough,
                        "Highlight and external mode preserve the selected model and internal view");
                    Control<Button>("Opaque").onClick.Invoke();
                    break;
                case 12:
                    Require(!views.AnatomyWindow && views.InternalSeeThrough,
                        "Opaque exterior leaves internal see-through enabled");
                    Control<Button>("Reset settings").onClick.Invoke();
                    break;
                case 13:
                    Require(views.AnatomyWindow && !views.InternalSeeThrough && !Field<bool>("modified"),
                        "Default settings restore Local X-Ray, opaque tip view, and Original CT");
                    Require(Field<LineRenderer>("frustum").enabled && Mathf.Abs(Field<float>("windowRadiusM") - .012f) < 1e-6f,
                        "Default settings restore the frustum and P002 window radius");
                    Synchronized();
                    Require(Field<float>("shaftClearance") >= 0, "Accepted simulation exposes a modeled clearance bound");
                    var cutaway = Control<Button>("View cutaway");
                    Require(cutaway.interactable && demo.ViewCutawayEnabled, "Local simulation enables the optional view cutaway");
                    var acceptedTip = motion.Tip;
                    cutaway.onClick.Invoke();
                    Require(!demo.ViewCutawayEnabled && motion.Tip == acceptedTip &&
                        Mathf.Abs(Field<float>("windowRadiusM") - .012f) < 1e-6f,
                        "The view cutaway toggle leaves the pose and true ROI radius unchanged");
                    Control<Button>("ROI boundary").onClick.Invoke();
                    Control<Button>("View shape").onClick.Invoke();
                    Keys(Key.F11); break;
                case 14:
                    Keys(); Require(Field<NavigationPanel>("navigation").Expanded, "F11 expands the live endoscope monitor");
                    var window = Field<Transform>("windowGuide");
                    Require(window.gameObject.activeSelf && (window.localPosition-motion.Tip).sqrMagnitude < 1e-10f,
                        "The optional window outline is centered on the accepted pose");
                    Require(Control<RawImage>("Expanded tip camera image").material.GetFloat("_Circular") == 1,
                        "Circular crop applies to the live render texture in the expanded monitor");
                    break;
                case 15:
                    Keys(Key.Escape); break;
                case 16:
                    Keys(); Require(!Field<NavigationPanel>("navigation").Expanded, "Escape returns to the navigation layout");
                    Control<Button>("Review tools").onClick.Invoke();
                    break;
                case 17:
                    Require(Field<NavigationPanel>("navigation").ReviewOpen, "Review tools opens the CT review");
                    var image = Control<RawImage>("P002 slice");
                    Require(image.texture != null, "The axial CT atlas loads from actual P002 data");
                    var axial = image.texture;
                    Control<Button>("Jump to scope tip").onClick.Invoke();
                    var grid = JsonUtility.FromJson<CtReviewGrid>(Resources.Load<TextAsset>("CTReview/P002-grid").text);
                    int expected = grid.NearestSample(0,motion.Tip,out float offset,out bool outside);
                    Require(Control<Slider>("Slice position").value == expected && Mathf.Abs(offset) <= 3 && !outside,
                        "Jump uses the accepted tip, physical grid and nearest sampled plane");
                    var projection = Control<RectTransform>("Tip projection");
                    bool inSlice = grid.TryProject(0,motion.Tip,out Vector2 uv);
                    Require(inSlice && projection.gameObject.activeInHierarchy &&
                        Vector2.Distance(projection.anchorMin,new Vector2(uv.x,1-uv.y)) < 1e-6f,
                        "CT crosshair follows the projected accepted tip in atlas coordinates");
                    Control<Button>("Sagittal").onClick.Invoke();
                    Require(image.texture != null && image.texture != axial, "Sagittal selection swaps the slice atlas");
                    Require(grid.orientationEdges[0] == "R" && grid.orientationEdges[1] == "L" &&
                        grid.orientationEdges[2] == "A", "P002 axial directions match its exported LPS axes");
                    var before = image.uvRect;
                    Control<Slider>("Slice position").value = 4;
                    Require(image.uvRect != before, "The CT slice slider changes the selected image");
                    Require(Control<RectTransform>("Tip projection").gameObject.activeInHierarchy,
                        "Manual CT slices retain the tip projection when it remains in range");
                    Require(!grid.Contains(grid.PatientToVoxel(Vector3.one)), "Out-of-volume tips are rejected by CT projection");
                    Control<Button>("Coronal").onClick.Invoke();
                    Require(image.texture != null && image.texture != axial, "Coronal selection loads data");
                    Control<Button>("Quick guide").onClick.Invoke();
                    break;
                case 18:
                    Require(Control<Text>("Start at the entry").gameObject.activeInHierarchy, "Quick guide shows the navigation workflow");
                    Control<Button>("Session").onClick.Invoke();
                    Control<Button>("Tip trail").onClick.Invoke();
                    Control<Button>("Anatomy labels").onClick.Invoke();
                    Control<Button>("Start recording").onClick.Invoke();
                    Require(demo.ScopeHistoryVisible && demo.AnatomyLabelsVisible && demo.SessionRecording, "Review controls enable trail, labels and recording");
                    Keys(Key.W);
                    break;
                case 19:
                    Keys();
                    Require(motion.Tip.magnitude < 1e-6f, "Scope input stays paused while the review tools are open");
                    Control<Button>("Start recording").onClick.Invoke();
                    Require(!demo.SessionRecording && demo.SessionStatus.Contains("samples ready"), "Stopping a recording retains sampled poses");
                    Control<Button>("Export CSV").onClick.Invoke();
                    Require(demo.SessionStatus.StartsWith("CSV saved"), "A session CSV is written to app storage");
                    string csv = demo.SessionStatus.Split('\n')[1];
                    var rows = File.ReadAllLines(csv);
                    Require(rows.Length >= 2, "Session CSV has a header and a pose sample");
                    Require(rows[0].Contains("proposed_qw") && rows[0].Contains("camera_x_m") &&
                        rows[0].Contains("window_z_m") && rows[0].Contains("frame_time_ms") &&
                        rows[1].Split(',').Length == rows[0].Split(',').Length,
                        "Experiment rows contain aligned proposed, accepted, camera, window and frame data");
                    File.Delete(csv);
                    Synchronized();
                    Require(!motion.CanKeepPose(new Pose(Vector3.one,Quaternion.identity)),
                        "Model switching rejects a pose outside permitted coverage");
                    Control<Button>("Camera").onClick.Invoke();
                    Require(!Control<Button>("Use calibrated FOV").interactable,
                        "No measured calibration disables the calibrated-FOV action");
                    Require(Control<RawImage>("Live lens preview").texture == Field<RenderTexture>("tipImage"),
                        "Settings use the same live render texture as navigation");
                    Control<Slider>("Horizontal FOV").value = 100;
                    Control<Slider>("Lens light").value = 1.3f;
                    Control<Button>("Center reticle").onClick.Invoke();
                    break;
                case 20:
                    var camera = Field<Camera>("tipCamera");
                    float expectedFov = 2*Mathf.Atan(Mathf.Tan(50*Mathf.Deg2Rad)*.75f)*Mathf.Rad2Deg;
                    Require(Mathf.Abs(camera.fieldOfView-expectedFov) < .02f &&
                        Mathf.Abs(demo.CurrentLensFov-100) < .02f, "Virtual lens slider uses horizontal field of view");
                    var frustum = Field<LineRenderer>("frustum");
                    Require(Mathf.Abs(frustum.GetPosition(1).x-frustum.GetPosition(0).x+
                        Mathf.Tan(50*Mathf.Deg2Rad)*.010f) < 1e-5f,
                        "External frustum uses the same adjustable lens projection");
                    Require(Mathf.Abs(Field<Material>("internalMaterial").GetFloat("_LensLight")-1.3f) < .001f,
                        "Lens intensity updates the rendering material");
                    Control<Button>("Back to navigation").onClick.Invoke();
                    Control<Button>("Switch to Demo").onClick.Invoke();
                    break;
                case 21:
                    Require(Control<Button>("Switch to Research").gameObject.activeInHierarchy,
                        "Demo Mode uses the compact presentation layout");
                    Control<Button>("Switch to Research").onClick.Invoke();
                    Require(Control<Button>("Switch to Demo").gameObject.activeInHierarchy,
                        "Research Mode restores the full navigation controls");
                    ManikinRegistrationPlayReview.Run(demo,Require);
                    Finish(null); break;
            }
        }
        catch (Exception error) { Finish(error.ToString()); }
    }

    static void Finish(string failure)
    {
        SessionState.SetBool(ActiveKey,false);
        if (testKeyboard != null) { InputSystem.RemoveDevice(testKeyboard); testKeyboard = null; }
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
        string path = Path.GetFullPath("Builds/Review");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path,"playmode-report.json"),JsonUtility.ToJson(new Report {
            editorVersion = Application.unityVersion, passed = failure == null,
            checks = checks.ToArray(), failure = failure
        },true));
        if (failure == null) Debug.Log("Desktop Play-mode checks passed: " + checks.Count + " assertions.");
        else Debug.LogError("Desktop Play-mode checks failed: " + failure);
        EditorApplication.isPlaying = false;
        if (Application.isBatchMode)
        {
            int code = failure == null ? 0 : 1;
            EditorApplication.delayCall += () => EditorApplication.Exit(code);
        }
    }
}
