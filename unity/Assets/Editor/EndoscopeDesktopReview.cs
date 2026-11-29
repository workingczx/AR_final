using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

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

    static void Synchronized()
    {
        var camera = Field<Camera>("tipCamera");
        Require(Vector3.Distance(camera.transform.localPosition,motion.CameraPosition) < 1e-6f,
            "Tip camera follows accepted scope position");
        Require(Quaternion.Angle(camera.transform.localRotation,motion.Rotation) < .02f,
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
                    Keys(); Require(Field<bool>("modified"),"M selects the controlled synthetic modification"); Keys(Key.Space); break;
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
                    Synchronized(); Finish(null); break;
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
