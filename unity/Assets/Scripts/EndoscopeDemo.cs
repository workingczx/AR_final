using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;

public sealed class EndoscopeDemo : MonoBehaviour
{
    const int InternalLayer = 8;
    [SerializeField] ScopeDimensions simulationScope = ScopeDimensions.SimulationDefaults();
    [SerializeField] bool boundaryHaptics = true;
    [SerializeField, Min(.001f)] float windowRadiusM = .012f;
    readonly EndoscopeViewState views = new EndoscopeViewState();
    readonly TrackedScopeState tracked = new TrackedScopeState();
    readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
    ScopeMotion motion;
    PatientGeometry patient;
    Camera mainCamera, tipCamera;
    Transform patientRoot, shaft, marker, xrPanel, portalBacking;
    MeshFilter exteriorMesh, interiorMesh;
    MeshRenderer difference, internalDifference;
    Material anatomyMaterial, internalMaterial, differenceMaterial, internalDifferenceMaterial;
    RenderTexture tipImage;
    TextMesh xrStatus;
    PhysicalCalibration loadedCalibration;
    bool modified, placed, previousModel, previousReset, previousWindow, previousInternal, previousPhysical, previousReload;
    bool xrMode, physicalRequested;
    PhysicalBoundaryStatus boundaryStatus = PhysicalBoundaryStatus.WithinModeledRegion;
    float opacity = .22f, nextBoundaryCheck, nextHaptic;
    string status = "Ready", calibrationLabel = "No physical calibration loaded", calibrationPath;

    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        xrMode = true;
#endif
        patient = new PatientGeometry(Resources.Load<TextAsset>("P002").bytes);
        motion = new ScopeMotion(patient, simulationScope);
        calibrationPath = Path.Combine(Application.persistentDataPath,"physical-calibration.json");
#if !UNITY_ANDROID || UNITY_EDITOR
        string[] arguments = Environment.GetCommandLineArgs();
        for (int i = 0; i+1 < arguments.Length; i++)
            if (arguments[i] == "--physical-calibration") calibrationPath = arguments[i+1];
#endif
        LoadCalibration();
        Setup();
        SubsystemManager.GetSubsystems(inputSubsystems);
        foreach (var subsystem in inputSubsystems) subsystem.trackingOriginUpdated += TrackingOriginChanged;
        UpdatePose();
    }

    Material Material(string name, Color color, float mode, int queue = 3000)
    {
        var material = new Material(Resources.Load<Shader>("EndoscopeSurface")) { name = name, renderQueue = queue };
        material.SetColor("_Color", color);
        material.SetFloat("_Mode", mode);
        return material;
    }

    MeshFilter DisplayMesh(string name, Mesh mesh, Material material, int layer = 0)
    {
        var obj = new GameObject(name);
        obj.layer = layer;
        obj.transform.SetParent(patientRoot, false);
        var filter = obj.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        obj.AddComponent<MeshRenderer>().sharedMaterial = material;
        return filter;
    }

    Transform Primitive(PrimitiveType type, string name, Material material)
    {
        var obj = GameObject.CreatePrimitive(type);
        obj.name = name;
        ReleaseGeneratedObject(obj.GetComponent<Collider>());
        obj.transform.SetParent(patientRoot, false);
        obj.GetComponent<Renderer>().sharedMaterial = material;
        return obj.transform;
    }

    void Setup()
    {
        patientRoot = new GameObject("P002 patient").transform;
        patientRoot.SetParent(transform, false);
        anatomyMaterial = Material("Local anatomy window", new Color(.46f, .72f, .88f), 0);
        differenceMaterial = Material("Red synthetic difference", new Color(1, .07f, .035f, .94f), 1, 3010);
        exteriorMesh = DisplayMesh("CT anatomy", patient.Baseline, anatomyMaterial);
        difference = DisplayMesh("Synthetic difference", patient.Difference, differenceMaterial).GetComponent<MeshRenderer>();
        internalMaterial = Material("Endoscope tissue", new Color(.88f,.66f,.48f), 2, 2000);
        internalMaterial.SetFloat("_DepthWrite", 1);
        interiorMesh = DisplayMesh("Internal camera anatomy", patient.Baseline, internalMaterial, InternalLayer);
        internalDifferenceMaterial = Material("Internal synthetic difference", new Color(1,.07f,.035f,.94f), 1, 3010);
        internalDifference = DisplayMesh("Internal synthetic difference",patient.Difference,internalDifferenceMaterial,InternalLayer).GetComponent<MeshRenderer>();

        // Opaque color is written before anatomy, without depth, so passthrough is covered
        // inside this aperture while the clipped interior can still draw in front of it.
        var backing = Material("Physical portal backing",new Color(.035f,.025f,.025f,1),5,1990);
        backing.SetFloat("_DepthTest",(float)UnityEngine.Rendering.CompareFunction.Always);
        portalBacking = Primitive(PrimitiveType.Sphere,"Physical cutaway backing",backing);
        portalBacking.gameObject.SetActive(false);

        var scope = Material("Scope", new Color(.2f, .94f, 1), 3, 3020);
        shaft = Primitive(PrimitiveType.Cylinder, "Rigid shaft", scope);
        marker = Primitive(PrimitiveType.Sphere, "Scope tip", scope);

        tipImage = new RenderTexture(640, 480, 24) { name = "Tip camera", antiAliasing = 1 };
        tipCamera = new GameObject("Tip camera").AddComponent<Camera>();
        tipCamera.transform.SetParent(patientRoot, false);
        tipCamera.cullingMask = 1 << InternalLayer;
        tipCamera.clearFlags = CameraClearFlags.SolidColor;
        tipCamera.backgroundColor = new Color(.04f, .025f, .025f, 1);
        tipCamera.nearClipPlane = .00015f;
        tipCamera.farClipPlane = .5f;
        tipCamera.targetTexture = tipImage;
        tipCamera.stereoTargetEye = StereoTargetEyeMask.None;

        mainCamera = new GameObject("Viewer").AddComponent<Camera>();
        mainCamera.tag = "MainCamera";
        mainCamera.cullingMask = ~(1 << InternalLayer);
        mainCamera.clearFlags = CameraClearFlags.SolidColor;
        mainCamera.nearClipPlane = .015f;
        mainCamera.farClipPlane = 20;
        if (xrMode)
        {
            mainCamera.backgroundColor = Color.clear;
            mainCamera.gameObject.AddComponent<ARCameraManager>();
            var session = new GameObject("AR Session");
            session.transform.SetParent(transform, false);
            session.AddComponent<ARSession>();
            var panelMat = Material("Tip screen", Color.white, 4, 3030);
            panelMat.mainTexture = tipImage;
            xrPanel = Primitive(PrimitiveType.Quad, "Tip screen", panelMat);
            xrPanel.SetParent(transform, false);
            xrPanel.localScale = new Vector3(.23f, .1725f, 1);
            var label = new GameObject("Mode and tracking status");
            label.transform.SetParent(xrPanel,false);
            label.transform.localPosition = new Vector3(-.5f,.65f,-.001f);
            label.transform.localScale = new Vector3(1/.23f,1/.1725f,1);
            xrStatus = label.AddComponent<TextMesh>();
            xrStatus.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            xrStatus.GetComponent<Renderer>().sharedMaterial = xrStatus.font.material;
            xrStatus.fontSize = 36;
            xrStatus.characterSize = .0018f;
            xrStatus.anchor = TextAnchor.UpperLeft;
            xrStatus.color = Color.white;
            patientRoot.gameObject.SetActive(false);
            xrPanel.gameObject.SetActive(false);
            Application.onBeforeRender += TrackHead;
        }
        else
        {
            var background = new GameObject("Desktop background").AddComponent<Camera>();
            background.transform.SetParent(transform, false);
            background.cullingMask = 0;
            background.depth = -10;
            background.clearFlags = CameraClearFlags.SolidColor;
            background.backgroundColor = Color.black;
            mainCamera.backgroundColor = new Color(.055f,.085f,.12f);
            mainCamera.rect = new Rect(.035f,.2f,.54f,.58f);
            mainCamera.orthographic = true;
            Bounds bounds = patient.Baseline.bounds;
            mainCamera.orthographicSize = bounds.size.magnitude * .52f;
            mainCamera.transform.position = bounds.center + new Vector3(.21f,.045f,-.035f);
            mainCamera.transform.LookAt(bounds.center, Vector3.up);
        }
    }

    void TrackHead()
    {
        Vector3 position;
        Quaternion orientation;
        if (InputSystem.GetDevice<XRHMD>() is XRHMD hmd && hmd.isTracked.isPressed)
        {
            position = hmd.centerEyePosition.ReadValue();
            orientation = hmd.centerEyeRotation.ReadValue();
        }
        else
        {
            var head = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (!head.TryGetFeatureValue(CommonUsages.isTracked,out bool headTracked) || !headTracked ||
                !head.TryGetFeatureValue(CommonUsages.devicePosition, out position) ||
                !head.TryGetFeatureValue(CommonUsages.deviceRotation, out orientation)) return;
        }
        mainCamera.transform.SetPositionAndRotation(position, orientation);
        if (placed) return;
        Vector3 forward = Vector3.ProjectOnPlane(orientation * Vector3.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .5f) return;
        var anchorRotation = Quaternion.LookRotation(forward, Vector3.up);
        if (!physicalRequested)
            patientRoot.SetPositionAndRotation(position + anchorRotation * new Vector3(-.095f,-.06f,.48f),
                anchorRotation * Quaternion.Euler(0,-70,0));
        xrPanel.SetPositionAndRotation(position + anchorRotation * new Vector3(.15f,-.035f,.58f), anchorRotation);
        patientRoot.gameObject.SetActive(true);
        xrPanel.gameObject.SetActive(true);
        placed = true;
    }

    void Update()
    {
        if (motion == null) return;
        if (xrMode) ReadXRControls();
        if (Keyboard.current is Keyboard keyboard) ReadKeyboard(keyboard);
        if (physicalRequested) UpdateTracking();
        UpdatePose();
    }

    void ReadXRControls()
    {
        var right = XRController.rightHand;
        var left = XRController.leftHand;
        Vector2 stick = right?.TryGetChildControl<Vector2Control>("thumbstick")?.ReadValue() ?? Vector2.zero;
        Vector2 transparency = left?.TryGetChildControl<Vector2Control>("thumbstick")?.ReadValue() ?? Vector2.zero;
        bool aim = Pressed(right,"triggerPressed"), swap = Pressed(right,"primaryButton"), reset = Pressed(right,"secondaryButton");
        bool grip = Pressed(left,"gripPressed"), internalView = Pressed(left,"primaryButton"), modifier = Pressed(left,"secondaryButton");
        bool activate = modifier && grip, reload = modifier && reset;
        if (activate && !previousPhysical) TogglePhysical();
        if (reload && !previousReload) RegisterPhysical();
        if (grip && !previousWindow && !modifier) views.ToggleWindow();
        if (internalView && !previousInternal) views.ToggleInternal();
        if (Mathf.Abs(transparency.y) > .2f) opacity = Mathf.Clamp(opacity + transparency.y * Time.deltaTime * .6f, 0,.9f);
        if (swap && !previousModel) modified = !modified;
        if (reset && !previousReset && !modifier && !physicalRequested) ResetSimulation();
        previousPhysical = activate; previousReload = reload; previousWindow = grip; previousInternal = internalView;
        previousModel = swap; previousReset = reset;
        if (!physicalRequested) Move(stick,aim);
    }

    static bool Pressed(XRController device, string control) => device?.TryGetChildControl<ButtonControl>(control)?.isPressed ?? false;

    void ReadKeyboard(Keyboard keyboard)
    {
        if (keyboard.mKey.wasPressedThisFrame) modified = !modified;
        if (keyboard.tKey.wasPressedThisFrame) views.ToggleWindow();
        if (keyboard.vKey.wasPressedThisFrame) views.ToggleInternal();
        if (keyboard.pKey.wasPressedThisFrame) TogglePhysical();
        if (keyboard.cKey.wasPressedThisFrame) RegisterPhysical();
        if (keyboard.spaceKey.wasPressedThisFrame && !physicalRequested) ResetSimulation();
        if (keyboard.equalsKey.wasPressedThisFrame || keyboard.numpadPlusKey.wasPressedThisFrame) opacity = Mathf.Min(.9f, opacity + .06f);
        if (keyboard.minusKey.wasPressedThisFrame || keyboard.numpadMinusKey.wasPressedThisFrame) opacity = Mathf.Max(0, opacity - .06f);
        if (physicalRequested) return;
        var aiming = new Vector2(Axis(keyboard.dKey.isPressed,keyboard.aKey.isPressed),Axis(keyboard.fKey.isPressed,keyboard.rKey.isPressed));
        if (aiming != Vector2.zero) Move(aiming,true);
        else Move(new Vector2(0,Axis(keyboard.wKey.isPressed,keyboard.sKey.isPressed)),false);
    }

    static float Axis(bool positive, bool negative) => (positive ? 1 : 0) - (negative ? 1 : 0);
    void Move(Vector2 stick, bool aim)
    {
        if (stick.sqrMagnitude <= .15f * .15f || (!aim && Mathf.Abs(stick.y) <= .15f)) return;
        status = motion.Input(stick, aim, Time.deltaTime) ? "Moving" : "Motion blocked";
    }

    bool LoadCalibration()
    {
        try
        {
            loadedCalibration = PhysicalCalibration.Load(calibrationPath);
            calibrationLabel = loadedCalibration.synthetic ? "SIMULATION ONLY calibration" : "Measured calibration loaded; session registration required";
            return true;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
        {
            loadedCalibration = null;
            calibrationLabel = "Calibration unavailable: " + error.Message;
            return false;
        }
    }

    void TogglePhysical()
    {
        if (physicalRequested)
        {
            physicalRequested = false;
            tracked.InvalidateRegistration();
            calibrationLabel = loadedCalibration == null ? "No physical calibration loaded" :
                loadedCalibration.synthetic ? "SIMULATION ONLY calibration" : "Measured calibration loaded; session registration required";
            patientRoot.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            ResetSimulation();
        }
        else RegisterPhysical();
    }

    void RegisterPhysical()
    {
        // A reload is itself an explicit registration action. Never retain the old registration
        // when the requested file becomes missing, invalid, or synthetic.
        tracked.InvalidateRegistration();
        if (!LoadCalibration()) { status = calibrationLabel; return; }
        if (loadedCalibration.synthetic) { status = calibrationLabel + "; physical activation refused"; return; }
        tracked.Activate(loadedCalibration);
        calibrationLabel = "Measured calibration activated this session";
        physicalRequested = true;
        Pose patientPose = loadedCalibration.PatientPose;
        patientRoot.SetPositionAndRotation(patientPose.position,patientPose.rotation);
        nextBoundaryCheck = 0;
        status = "Physical registration activated this session; waiting for tracking";
    }

    void ResetSimulation()
    {
        motion.Reset();
        if (xrMode) placed = false;
        status = "Simulation reset";
    }

    void UpdateTracking()
    {
        if (!tracked.Active) { status = "REGISTRATION REQUIRED: reload current calibration (C / Y+B)"; return; }
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool valid = right.isValid && right.TryGetFeatureValue(CommonUsages.isTracked,out bool isTracked) && isTracked &&
            right.TryGetFeatureValue(CommonUsages.trackingState,out InputTrackingState trackingState) &&
            (trackingState & (InputTrackingState.Position|InputTrackingState.Rotation)) == (InputTrackingState.Position|InputTrackingState.Rotation);
        Vector3 position = Vector3.zero;
        Quaternion rotation = Quaternion.identity;
        valid = valid && right.TryGetFeatureValue(CommonUsages.devicePosition,out position) && right.TryGetFeatureValue(CommonUsages.deviceRotation,out rotation);
        // This app uses raw XR world coordinates for both the viewer and controller.
        tracked.Observe(new Pose(position,rotation),valid);
        if (!tracked.HasPose) { status = "TRACKING LOST: live scope, portal and tip feed hidden"; return; }
        if (Time.unscaledTime >= nextBoundaryCheck)
        {
            boundaryStatus = PhysicalBoundary.Evaluate(patient.Walls,tracked.Calibration.PatientTip(tracked.WorldTip),tracked.Calibration.scope);
            nextBoundaryCheck = Time.unscaledTime + .1f;
            if (boundaryStatus == PhysicalBoundaryStatus.NearModeledBoundary && boundaryHaptics && Time.unscaledTime >= nextHaptic)
            {
                if (right.TryGetHapticCapabilities(out HapticCapabilities capabilities) && capabilities.supportsImpulse)
                    right.SendHapticImpulse(0,.18f,.08f);
                nextHaptic = Time.unscaledTime + .6f;
            }
        }
        status = boundaryStatus == PhysicalBoundaryStatus.WithinModeledRegion ? "Observed pose; within modeled corridor (advisory)" :
            boundaryStatus == PhysicalBoundaryStatus.NearModeledBoundary ? "ADVISORY: near modeled boundary" :
            "OUTSIDE MODELED COVERAGE: clearance unknown; haptics suppressed";
    }

    void UpdatePose()
    {
        bool live = !physicalRequested || (tracked.Active && tracked.HasPose);
        ScopeDimensions dimensions = physicalRequested && tracked.Calibration != null ? tracked.Calibration.scope : motion.Dimensions;
        Pose tip = physicalRequested && live ? tracked.Calibration.PatientTip(tracked.WorldTip) : new Pose(motion.Tip,motion.Rotation);
        Vector3 forward = tip.rotation * Vector3.forward;
        shaft.gameObject.SetActive(live);
        marker.gameObject.SetActive(live);
        tipCamera.enabled = live;
        if (xrPanel != null) xrPanel.GetComponent<Renderer>().enabled = live;
        tipCamera.transform.SetLocalPositionAndRotation(tip.position + forward * dimensions.cameraOffsetM,tip.rotation);
        tipCamera.fieldOfView = 2 * Mathf.Atan(Mathf.Tan(dimensions.horizontalFovDeg * .5f * Mathf.Deg2Rad) * .75f) * Mathf.Rad2Deg;
        shaft.localScale = new Vector3(2*dimensions.radiusM,dimensions.shaftLengthM/2,2*dimensions.radiusM);
        shaft.localPosition = tip.position - forward * dimensions.shaftLengthM/2;
        shaft.localRotation = Quaternion.FromToRotation(Vector3.up,forward);
        marker.localPosition = tip.position;
        marker.localScale = Vector3.one * dimensions.radiusM * 2.75f;
        Vector3 window = patientRoot.TransformPoint(tip.position);
        bool portal = physicalRequested && views.AnatomyWindow && live;
        portalBacking.gameObject.SetActive(portal);
        portalBacking.position = window;
        portalBacking.localScale = Vector3.one * (2*windowRadiusM);
        anatomyMaterial.SetVector("_Tip",window);
        anatomyMaterial.SetFloat("_WindowRadius",windowRadiusM);
        anatomyMaterial.SetFloat("_WindowOpacity",opacity);
        anatomyMaterial.SetFloat("_WindowEnabled",views.AnatomyWindow ? 1 : 0);
        anatomyMaterial.SetFloat("_PhysicalPortal",physicalRequested ? 1 : 0);
        anatomyMaterial.SetFloat("_DepthWrite",physicalRequested ? 1 : 0);
        anatomyMaterial.renderQueue = physicalRequested ? 2000 : 3000;
        exteriorMesh.GetComponent<MeshRenderer>().enabled = !physicalRequested || portal;
        differenceMaterial.SetVector("_Tip",window);
        differenceMaterial.SetFloat("_WindowRadius",windowRadiusM);
        differenceMaterial.SetFloat("_WindowEnabled",views.AnatomyWindow ? 1 : 0);
        differenceMaterial.SetFloat("_PhysicalPortal",physicalRequested ? 1 : 0);
        internalMaterial.SetFloat("_InternalSeeThrough",views.InternalSeeThrough ? 1 : 0);
        internalMaterial.SetFloat("_DepthWrite",views.InternalSeeThrough ? 0 : 1);
        internalMaterial.renderQueue = views.InternalSeeThrough ? 3000 : 2000;
        internalDifferenceMaterial.SetVector("_Tip",window);
        internalDifferenceMaterial.SetFloat("_WindowRadius",windowRadiusM);
        exteriorMesh.sharedMesh = modified ? patient.Modified : patient.Baseline;
        interiorMesh.sharedMesh = exteriorMesh.sharedMesh;
        difference.enabled = modified && views.AnatomyWindow && (!physicalRequested || portal);
        internalDifference.enabled = modified && live;
        if (xrStatus != null)
        {
            xrStatus.text = ModeLabel + "\n" + (modified ? "Synthetic modification" : "Baseline") + " | Window " + (views.AnatomyWindow ? "ON" : "OFF") +
                " | Internal " + (views.InternalSeeThrough ? "SEE-THROUGH" : "OPAQUE") + "\n" + status;
            if (loadedCalibration != null && loadedCalibration.synthetic) xrStatus.text += "\nSIMULATION ONLY calibration";
            xrStatus.color = physicalRequested && (!live || boundaryStatus != PhysicalBoundaryStatus.WithinModeledRegion) ? new Color(1,.35f,.2f) : Color.white;
        }
    }

    string ModeLabel => physicalRequested ? "PHYSICAL TRACKING / UNVALIDATED HARDWARE" : "SIMULATION / VIRTUAL SCOPE";
    void TrackingOriginChanged(XRInputSubsystem subsystem) => InvalidatePhysicalRegistration();
    void OnApplicationPause(bool paused) { if (paused) InvalidatePhysicalRegistration(); }
    void InvalidatePhysicalRegistration()
    {
        tracked.InvalidateRegistration();
        if (physicalRequested)
        {
            calibrationLabel = "Tracking origin/session changed; registration required";
            status = "Tracking origin/session changed: re-registration required";
        }
    }

    static void ReleaseGeneratedObject(UnityEngine.Object value)
    {
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }
    void OnDestroy()
    {
        Application.onBeforeRender -= TrackHead;
        foreach (var subsystem in inputSubsystems) subsystem.trackingOriginUpdated -= TrackingOriginChanged;
        if (tipImage != null) { tipImage.Release(); ReleaseGeneratedObject(tipImage); }
    }

    void OnGUI()
    {
        if (xrMode || tipImage == null) return;
        float width = Screen.width, height = Screen.height;
        var heading = new GUIStyle(GUI.skin.label) {fontSize = 20, fontStyle = FontStyle.Bold};
        GUI.Label(new Rect(.035f*width,.045f*height,.94f*width,30),ModeLabel + "  /  NasalSeg P002",heading);
        GUI.Label(new Rect(.035f*width,.115f*height,.53f*width,22),"CT anatomy window: " + (views.AnatomyWindow ? "ON" : "OFF"));
        GUI.Label(new Rect(.60f*width,.115f*height,.38f*width,22),"Internal tip camera: " + (views.InternalSeeThrough ? "SEE-THROUGH" : "OPAQUE"));
        var panel = new Rect(.60f*width,.18f*height,.365f*width,.58f*height);
        if (!physicalRequested || (tracked.Active && tracked.HasPose)) GUI.DrawTexture(panel,tipImage,ScaleMode.ScaleToFit);
        else GUI.Label(panel,"No live tip feed: tracking / registration required",heading);
        GUI.Label(new Rect(.035f*width,.79f*height,.94f*width,24),(modified ? "Synthetic modification" : "Baseline") + $"  |  Window opacity {opacity:0.00}  |  {status}");
        GUI.Label(new Rect(.035f*width,.835f*height,.94f*width,24),calibrationLabel);
        GUI.Label(new Rect(.035f*width,.885f*height,.94f*width,24),"W/S insert    A/D/R/F aim    M model    +/- opacity    Space reset    T window    V internal see-through");
        GUI.Label(new Rect(.035f*width,.93f*height,.94f*width,24),"P physical mode    C reload calibration / re-register this session    Hardware alignment remains unvalidated");
    }
}
