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

public sealed partial class EndoscopeDemo : MonoBehaviour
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
    MeshRenderer envelope, denseContext, headShell, internalOutline;
    Material shellMaterial, outlineMaterial;
    Mesh shellGeometry;
    Material envelopeMaterial, denseMaterial;
    bool showCtContext = true;
    Material anatomyMaterial, internalMaterial, differenceMaterial, internalDifferenceMaterial;
    RenderTexture tipImage;
    NavigationPanel navigation;
    DifferenceVisibility differenceVisibility;
    MeshFilter internalDepthMesh;
    MeshRenderer internalDepth;
    Transform windowGuide;
    bool showWindowGuide, circularMonitor;
    Vector3 desktopCenter, viewDirection;
    Quaternion desktopOrbit = Quaternion.identity;
    float desktopSize, desktopZoom = 1;
    bool hasPatientTip, nearLens;
    float overrideFov, lensLight = 1, nextLensCheck;
    string fovOverrideSource, modelChangeFeedback = "", modelEvent = "";
    Vector3 lastPatientTip;
    NavigationSession review;
    float nextClearanceSample, shaftClearance = float.NaN;
    QuestPanelPointer questPointer;
    LineRenderer frustum;
    readonly Vector3[] frustumPoints = new Vector3[11];
    bool viewCutaway = true;
    bool showShaft = true, showFrustum = true, showDifferences = true, simulationBlocked;
    bool repositionPanel;
    AnatomyDisplay anatomyDisplay = AnatomyDisplay.Local;
    float initialWindowRadius;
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
        var visual = Resources.Load<TextAsset>("P002-Visual");
        if (visual != null) patient.ApplyVisualAnatomy(visual.bytes);
        motion = new ScopeMotion(patient, simulationScope);
        calibrationPath = Path.Combine(Application.persistentDataPath,"physical-calibration.json");
#if !UNITY_ANDROID || UNITY_EDITOR
        string[] arguments = Environment.GetCommandLineArgs();
        for (int i = 0; i+1 < arguments.Length; i++)
            if (arguments[i] == "--physical-calibration") calibrationPath = arguments[i+1];
#endif
        LoadCalibration();
        initialWindowRadius = windowRadiusM;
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
        review = gameObject.AddComponent<NavigationSession>();
        review.Configure(patientRoot);
        anatomyMaterial = Material("Selected airway surface", new Color(.47f,.71f,.76f), 0);
        differenceMaterial = Material("Red synthetic difference", new Color(.89f, .25f, .25f, .94f), 1, 3010);
        exteriorMesh = DisplayMesh("CT anatomy", patient.Baseline, anatomyMaterial);
        if (patient.Envelope != null)
        {
            envelopeMaterial = Material("Simulated skin tone on cropped CT envelope",new Color(.78f,.58f,.50f),0,2985);
            envelopeMaterial.SetFloat("_ContextLayer",1);
            envelope = DisplayMesh("CT exterior tissue envelope",patient.Envelope,envelopeMaterial).GetComponent<MeshRenderer>();
            denseMaterial = Material("High-density CT proxy",new Color(.89f,.84f,.70f),0,2990);
            denseMaterial.SetFloat("_ContextLayer",2);
            denseMaterial.SetFloat("_Cull",2);
            denseContext = DisplayMesh("High-density CT bone and teeth proxy",patient.DenseContext,denseMaterial).GetComponent<MeshRenderer>();
        }
        var headAsset = Resources.Load<TextAsset>("GenericHeadShell");
        if (headAsset != null)
        {
            shellGeometry = PatientGeometry.ReadDisplayMesh(headAsset.bytes,"Generic display shell");
            var headReference = PatientGeometry.ReadDisplayMesh(Resources.Load<TextAsset>("GenericHead").bytes,"Generic head shading coordinates");
            shellGeometry.SetUVs(1, System.Array.ConvertAll(headReference.vertices, v => v * 1000));
            if (Application.isPlaying) Destroy(headReference);
            else DestroyImmediate(headReference);
            shellMaterial = Material("Illustrative unregistered head",new Color(.79f,.61f,.54f),0,1992);
            shellMaterial.SetFloat("_ContextLayer",4);
            shellMaterial.SetFloat("_Cull",2);
            shellMaterial.SetFloat("_DepthWrite",1);
            headShell = DisplayMesh("Illustrative head shell",shellGeometry,shellMaterial).GetComponent<MeshRenderer>();
        }
        difference = DisplayMesh("Synthetic difference", patient.Difference, differenceMaterial).GetComponent<MeshRenderer>();
        internalMaterial = Material("Endoscope tissue", new Color(.79f,.55f,.53f), 2, 2000);
        internalMaterial.SetFloat("_DepthWrite", 1);
        interiorMesh = DisplayMesh("Internal camera anatomy", patient.Baseline, internalMaterial, InternalLayer);
        internalDifferenceMaterial = Material("Internal synthetic difference", new Color(.98f,.012f,.025f,.19f), 1, 3010);
        internalDifference = DisplayMesh("Internal synthetic difference",patient.Difference,internalDifferenceMaterial,InternalLayer).GetComponent<MeshRenderer>();
        outlineMaterial = Material("Internal synthetic difference border",new Color(.97f,.075f,.11f,.78f),1,3011);
        internalDifferenceMaterial.SetFloat("_AnatomyDisplay",(float)AnatomyDisplay.Global);
        outlineMaterial.SetFloat("_AnatomyDisplay",(float)AnatomyDisplay.Global);
        internalOutline = DisplayMesh("Synthetic difference border",patient.CreateDifferenceOutline(),
            outlineMaterial,InternalLayer).GetComponent<MeshRenderer>();
        // Apply the opaque anatomy depth only after drawing transparent tissue.
        // This keeps the difference layer occluded even in internal see-through mode.
        var depthMaterial = Material("Difference depth occlusion",Color.clear,3,3005);
        depthMaterial.SetFloat("_DepthWrite",1);
        depthMaterial.SetFloat("_ColorMask",0);
        internalDepthMesh = DisplayMesh("Depth for synthetic difference",patient.Modified,depthMaterial,InternalLayer);
        internalDepth = internalDepthMesh.GetComponent<MeshRenderer>();

        // Opaque color is written before anatomy, without depth, so passthrough is covered
        // inside this aperture while the clipped interior can still draw in front of it.
        var backing = Material("Physical portal backing",new Color(.035f,.025f,.025f,1),5,1990);
        backing.SetFloat("_DepthTest",(float)UnityEngine.Rendering.CompareFunction.Always);
        portalBacking = Primitive(PrimitiveType.Sphere,"Physical cutaway backing",backing);
        portalBacking.gameObject.SetActive(false);

        var shaftColor = Material("Silver shaft", new Color(.68f,.73f,.77f), 3, 3020);
        var tipColor = Material("Cyan tip", new Color(.25f,.85f,.97f), 3, 3021);
        shaft = Primitive(PrimitiveType.Cylinder, "Rigid shaft", shaftColor);
        marker = Primitive(PrimitiveType.Sphere, "Scope tip", tipColor);
        var outline = new GameObject("Tip camera frustum");
        outline.transform.SetParent(patientRoot, false);
        frustum = outline.AddComponent<LineRenderer>();
        frustum.useWorldSpace = false;
        frustum.positionCount = frustumPoints.Length;
        frustum.widthMultiplier = .00038f;
        frustum.sharedMaterial = Material("Cyan frustum", new Color(.32f,.78f,.87f,.70f), 3, 3022);


        CreateWindowGuide();
        tipImage = new RenderTexture(640, 480, 24) { name = "Tip camera", antiAliasing = 1 };
        differenceVisibility = gameObject.AddComponent<DifferenceVisibility>();
        differenceVisibility.Configure(tipImage);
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
            navigation = NavigationPanel.Create(this, transform, mainCamera, tipImage, true);
            xrPanel = navigation.transform;
            questPointer = new QuestPanelPointer(navigation, mainCamera);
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
            FitAnatomyBounds();
            viewDirection = new Vector3(.21f,.045f,-.035f);
            ResetNavigationView();
            navigation = NavigationPanel.Create(this, transform, mainCamera, tipImage, false);
            navigation.FitDesktop();
        }
    }

    void TrackHead()
    {
        // The mounted tool follows the grip even when a headset pose sample is unavailable.
        RefreshToolBeforeRender();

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
        if (placed && !repositionPanel) return;
        Vector3 forward = Vector3.ProjectOnPlane(orientation * Vector3.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .5f) return;
        var anchorRotation = Quaternion.LookRotation(forward, Vector3.up);
        if (!placed && !physicalRequested)
        {
            if (HybridBuild)
            {
                Vector3 center = position + anchorRotation * new Vector3(-.145f,-.28f,.52f);
                Quaternion face = FaceRotation(Vector3.ProjectOnPlane(position-center,Vector3.up).normalized);
                patientRoot.SetPositionAndRotation(center-face*PrintedBaseLandmarks.BaseCenterLocal,face);
            }
            else patientRoot.SetPositionAndRotation(position + anchorRotation * new Vector3(-.145f,.018f,.52f),
                anchorRotation * Quaternion.Euler(0,-70,0));
        }
        xrPanel.SetPositionAndRotation(position + anchorRotation * new Vector3(0,-.025f,.64f), anchorRotation);
        patientRoot.gameObject.SetActive(!FittingTool && (!expiredFileAlignment || IsEditingManikinAlignment));
        xrPanel.gameObject.SetActive(true);
        placed = true;
        repositionPanel = false;
    }

    void Update()
    {
        if (motion == null) return;
        UpdateAutoHead();
        if (xrMode)
        {
            if (ProcessBaseRegistration() || ReadToolAlignmentControls()) return;
            ReadXRControls();
            if (FittingTool || IsEditingManikinAlignment) return;
        }
        if (IsEditingManikinAlignment) { navigation.RefreshManikinRegistrationPage(); return; }
        if (Keyboard.current is Keyboard keyboard) ReadKeyboard(keyboard);
        if (!xrMode) ReadDesktopView();
        if (physicalRequested) UpdateTracking();
        else if (xrMode && toolFit.HasConfirmedFit) SampleFittedOverlay();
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
        if (grip && !previousWindow && !modifier) ToggleExternalShortcut();
        if (internalView && !previousInternal) views.ToggleInternal();
        if (Mathf.Abs(transparency.y) > .2f) opacity = Mathf.Clamp(opacity + transparency.y * Time.deltaTime * .6f, 0,.9f);
        if (swap && !previousModel) SwitchModelFromPanel();
        if (reset && !previousReset && !modifier && !physicalRequested) ResetSimulation();
        previousPhysical = activate; previousReload = reload; previousWindow = grip; previousInternal = internalView;
        previousModel = swap; previousReset = reset;
        bool usingPanel = questPointer.Process(aim);
        if (!FittingTool && !physicalRequested && !usingPanel && !modifier && !navigation.ReviewOpen) Move(stick,aim);
    }

    static bool Pressed(XRController device, string control) => device?.TryGetChildControl<ButtonControl>(control)?.isPressed ?? false;

    void ReadKeyboard(Keyboard keyboard)
    {
        if (keyboard.f11Key.wasPressedThisFrame) navigation.ToggleExpanded();
        if (keyboard.tabKey.wasPressedThisFrame) navigation.ToggleReview();
        if (keyboard.escapeKey.wasPressedThisFrame) navigation.CloseExtraView();
        if (keyboard.f12Key.wasPressedThisFrame) SaveNavigationScreenshot();
        if (navigation.ReviewOpen) return;
        if (keyboard.mKey.wasPressedThisFrame) SwitchModelFromPanel();
        if (keyboard.tKey.wasPressedThisFrame) ToggleExternalShortcut();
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
        bool wasBlocked = simulationBlocked;
        simulationBlocked = !motion.Input(stick, aim, Time.deltaTime);
        status = simulationBlocked ? "Motion blocked" : "Moving";
        if (simulationBlocked && !wasBlocked && xrMode && boundaryHaptics)
        {
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (right.TryGetHapticCapabilities(out HapticCapabilities capabilities) && capabilities.supportsImpulse)
                right.SendHapticImpulse(0,.28f,.085f);
        }
    }

    bool LoadCalibration()
    {
        try
        {
            loadedCalibration = PhysicalCalibration.Load(calibrationPath);
            if (fovOverrideSource == "Measured calibration")
            {
                if (HasMeasuredFov) UseCalibratedLensFov();
                else ResetLensFov();
            }
            calibrationLabel = loadedCalibration.synthetic ? "SIMULATION ONLY calibration" : "Measured calibration loaded; session registration required";
            return true;
        }
        catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is ArgumentException)
        {
            loadedCalibration = null;
            if (fovOverrideSource == "Measured calibration") ResetLensFov();
            calibrationLabel = "Calibration unavailable: " + error.Message;
            return false;
        }
    }

    void TogglePhysical()
    {
        if (IsEditingManikinAlignment) return;
        if (physicalRequested)
        {
            if (baseMethod != BaseMethod.None) ClearBaseSession();
            physicalRequested = false;
            expiredFileAlignment = false;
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
        if (IsEditingManikinAlignment) return;
        if (baseMethod != BaseMethod.None) ClearBaseSession();
        // A reload is itself an explicit registration action. Never retain the old registration
        // when the requested file becomes missing, invalid, or synthetic.
        tracked.InvalidateRegistration();
        if (!LoadCalibration() || loadedCalibration.synthetic)
        {
            status = calibrationLabel;
            if (physicalRequested)
            {
                expiredFileAlignment = true;
                patientRoot.gameObject.SetActive(false);
            }
            return;
        }
        tracked.Activate(loadedCalibration);
        expiredFileAlignment = false;
        placed = true;
        patientRoot.gameObject.SetActive(true);
        calibrationLabel = "Measured calibration activated this session";
        physicalRequested = true;
        Pose patientPose = loadedCalibration.PatientPose;
        patientRoot.SetPositionAndRotation(patientPose.position,patientPose.rotation);
        nextBoundaryCheck = 0;
        review.ClearTrail();
        status = "Physical registration activated this session; waiting for tracking";
    }

    void ResetSimulation()
    {
        motion.Reset();
        modelChangeFeedback = "";
        simulationBlocked = false;
        review.ClearTrail();
        if (xrMode && baseMethod == BaseMethod.None) placed = false;
        status = "Simulation reset";
    }

    void UpdateTracking()
    {
        if (!tracked.Active) { status = "REGISTRATION REQUIRED: reload current calibration (C / Y+B)"; return; }
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool valid = TryGripPose(right, out Pose pose);
        tracked.Observe(pose, valid);
        SampleControllerDisplay(pose,tracked.HasPose,tracked.Calibration);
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
        bool live = !physicalRequested || (tracked.Active && tracked.HasPose &&
            (!xrMode || (displayFrame == Time.frameCount && displayAvailable)));
        ScopeDimensions dimensions = physicalRequested && tracked.Calibration != null ? tracked.Calibration.scope : motion.Dimensions;
        Pose observed = physicalRequested && live ? tracked.Calibration.PatientTip(tracked.WorldTip) : new Pose(motion.Tip,motion.Rotation);
        Pose tip = physicalRequested && live && xrMode ? tracked.Calibration.PatientTip(displayWorldTip) : observed;
        hasPatientTip = live;
        lastPatientTip = tip.position;
        Vector3 forward = tip.rotation * Vector3.forward;
        shaft.gameObject.SetActive(live && showShaft);
        marker.gameObject.SetActive(live);
        tipCamera.enabled = live;
        tipCamera.transform.SetLocalPositionAndRotation(tip.position + forward * dimensions.cameraOffsetM,tip.rotation);
        CurrentLensFov = overrideFov > 0 ? overrideFov : dimensions.horizontalFovDeg;
        tipCamera.fieldOfView = 2 * Mathf.Atan(Mathf.Tan(CurrentLensFov*.5f*Mathf.Deg2Rad)*.75f)*Mathf.Rad2Deg;
        shaft.localScale = new Vector3(2*dimensions.radiusM,dimensions.shaftLengthM/2,2*dimensions.radiusM);
        shaft.localPosition = tip.position - forward * dimensions.shaftLengthM/2;
        shaft.localRotation = Quaternion.FromToRotation(Vector3.up,forward);
        marker.localPosition = tip.position;
        marker.localScale = Vector3.one * dimensions.radiusM * 2.75f;
        UpdateFrustum(live,tipCamera.transform.localPosition,tip.rotation,CurrentLensFov);
        Vector3 window = patientRoot.TransformPoint(tip.position);
        bool portal = physicalRequested && views.AnatomyWindow && live;
        portalBacking.gameObject.SetActive(portal);
        portalBacking.position = window;
        portalBacking.localScale = Vector3.one * (2*windowRadiusM);
        windowGuide.gameObject.SetActive(live && showWindowGuide && views.AnatomyWindow &&
            (physicalRequested || anatomyDisplay == AnatomyDisplay.Local));
        windowGuide.localPosition = tip.position;
        windowGuide.localScale = Vector3.one * windowRadiusM;
        anatomyMaterial.SetVector("_Tip",window);
        anatomyMaterial.SetFloat("_WindowRadius",windowRadiusM);
        anatomyMaterial.SetFloat("_WindowOpacity",opacity);
        var effectiveDisplay = !views.AnatomyWindow ? AnatomyDisplay.Opaque :
            physicalRequested ? AnatomyDisplay.Local : anatomyDisplay;
        anatomyMaterial.SetFloat("_AnatomyDisplay",(float)effectiveDisplay);
        bool useContext = showCtContext && !physicalRequested && envelope != null;
        bool shell = useContext && headShell != null;
        anatomyMaterial.SetFloat("_ContextLayer",useContext ? 3 : 0);
        if (headShell != null)
        {
            headShell.enabled = shell;
            UpdateContextLayer(shellMaterial,window,effectiveDisplay);
            shellMaterial.SetFloat("_ViewCutaway",viewCutaway ? 1 : 0);
            bool global = effectiveDisplay == AnatomyDisplay.Global;
            shellMaterial.SetFloat("_DepthWrite",global ? 0 : 1);
            shellMaterial.renderQueue = global ? 2984 : 1992;
        }
        if (envelope != null)
        {
            envelope.enabled = useContext && !shell;
            denseContext.enabled = useContext && effectiveDisplay != AnatomyDisplay.Opaque;
            UpdateContextLayer(envelopeMaterial,window,effectiveDisplay);
            UpdateContextLayer(denseMaterial,window,effectiveDisplay);
            denseMaterial.SetFloat("_ViewCutaway",shell && viewCutaway ? 1 : 0);
        }
        anatomyMaterial.SetFloat("_WindowEnabled",views.AnatomyWindow ? 1 : 0);
        anatomyMaterial.SetFloat("_PhysicalPortal",physicalRequested ? 1 : 0);
        anatomyMaterial.SetFloat("_DepthWrite",physicalRequested ? 1 : 0);
        anatomyMaterial.renderQueue = physicalRequested ? 2000 : 3000;
        exteriorMesh.GetComponent<MeshRenderer>().enabled = !physicalRequested || portal;
        differenceMaterial.SetVector("_Tip",window);
        differenceMaterial.SetFloat("_WindowRadius",windowRadiusM);
        differenceMaterial.SetFloat("_WindowEnabled",views.AnatomyWindow ? 1 : 0);
        differenceMaterial.SetFloat("_PhysicalPortal",physicalRequested ? 1 : 0);
        differenceMaterial.SetFloat("_AnatomyDisplay", (float)effectiveDisplay);
        internalMaterial.SetVector("_LensForward",tipCamera.transform.forward);
        internalMaterial.SetFloat("_LensLight",lensLight);
        internalMaterial.SetFloat("_InternalSeeThrough",views.InternalSeeThrough ? 1 : 0);
        internalMaterial.SetFloat("_DepthWrite",views.InternalSeeThrough ? 0 : 1);
        internalMaterial.renderQueue = views.InternalSeeThrough ? 3000 : 2000;
        exteriorMesh.sharedMesh = modified ? patient.Modified : patient.Baseline;
        interiorMesh.sharedMesh = exteriorMesh.sharedMesh;
        difference.enabled = modified && showDifferences && views.AnatomyWindow && (!physicalRequested || portal);
        internalDifference.enabled = modified && showDifferences && live;
        internalOutline.enabled = internalDifference.enabled;
        internalDepth.enabled = internalDifference.enabled && views.InternalSeeThrough;
        differenceVisibility.SetEligibility(internalDifference.enabled,circularMonitor);
        if (!live) nearLens = false;
        else if (Time.unscaledTime >= nextLensCheck)
        {
            nextLensCheck = Time.unscaledTime + .12f;
            bool covered = true, clear = true;
            foreach (var wall in patient.Walls)
            {
                covered &= wall.ContainsPoint(tipCamera.transform.localPosition);
                clear &= wall.IsClear(tipCamera.transform.localPosition,.0015f);
            }
            nearLens = covered && !clear;
        }
        navigation.RefreshLens(circularMonitor,differenceVisibility.Visible,showWindowGuide,
            QuaternionToSignedEuler(tip.rotation),desktopSize*desktopZoom,
            patientRoot.InverseTransformDirection(-mainCamera.transform.forward),live,nearLens);

        var signal = !live ? NavigationSignal.TrackingUnavailable :
            physicalRequested ? boundaryStatus switch {
                PhysicalBoundaryStatus.NearModeledBoundary => NavigationSignal.NearBoundary,
                PhysicalBoundaryStatus.OutsideModeledCoverage => NavigationSignal.Advisory,
                _ => NavigationSignal.Permitted
            } : simulationBlocked ? NavigationSignal.Blocked : NavigationSignal.Permitted;
        string detail = physicalRequested ? status :
            loadedCalibration?.synthetic == true ? "Simulation-only calibration" :
            status.StartsWith("Calibration unavailable", StringComparison.Ordinal) ? "Measured calibration unavailable" : "";
        if (modelChangeFeedback.Length != 0) detail = modelChangeFeedback;
        bool clearanceAvailable = live && (!physicalRequested || boundaryStatus != PhysicalBoundaryStatus.OutsideModeledCoverage);
        if (!clearanceAvailable) shaftClearance = float.NaN;
        else if (Time.unscaledTime >= nextClearanceSample || float.IsNaN(shaftClearance))
        {
            shaftClearance = ScopeMotion.ClearanceLowerBound(patient.Walls,observed,dimensions);
            nextClearanceSample = Time.unscaledTime + .15f;
        }
        string clearanceText = float.IsNaN(shaftClearance) ? "Unavailable" :
            shaftClearance < .0001f ? "No positive bound at 0.1 mm" : $"≥ {Mathf.Floor(shaftClearance*10000)/10:0.0} mm";
        review.UpdateReview(tip,live,physicalRequested,mainCamera,modified,effectiveDisplay,
            opacity,windowRadiusM,signal,shaftClearance,motion,
            new Pose(tipCamera.transform.localPosition,tipCamera.transform.localRotation),
            patientRoot.InverseTransformPoint(window),differenceVisibility.Visible,modelEvent);
        modelEvent = "";
        navigation.FitDesktop();
        navigation.Refresh(live,physicalRequested,modified,effectiveDisplay,
            Mathf.Max(0,tip.position.z * 1000), Quaternion.Angle(Quaternion.identity,tip.rotation),
            opacity,windowRadiusM * 1000,showDifferences,showShaft,showFrustum,views.InternalSeeThrough,signal,detail,clearanceText);
    }

    public bool TryGetPatientTip(out Vector3 position)
    {
        position = lastPatientTip;
        return hasPatientTip;
    }

    public void ToggleExternalFromPanel() => ToggleExternalShortcut();
    public void SwitchModelFromPanel() => SetNavigationModel(!modified);
    public float CurrentLensFov { get; private set; }
    public float LensLight => lensLight;
    public bool HasMeasuredFov => loadedCalibration != null && !loadedCalibration.synthetic;
    public string LensFovSource => fovOverrideSource ??
        (physicalRequested && HasMeasuredFov ? "Measured calibration" : "Virtual default");
    public void SetLensFov(float degrees)
    {
        overrideFov = Mathf.Clamp(degrees,45,110);
        fovOverrideSource = "Manual override";
    }
    public void ResetLensFov()
    {
        overrideFov = 0;
        fovOverrideSource = null;
    }
    public void ResetLensToVirtualDefault()
    {
        overrideFov = simulationScope.horizontalFovDeg;
        fovOverrideSource = "Virtual default";
    }
    public void UseCalibratedLensFov()
    {
        if (!HasMeasuredFov) return;
        overrideFov = loadedCalibration.scope.horizontalFovDeg;
        fovOverrideSource = "Measured calibration";
    }
    public void SetLensLight(float intensity) => lensLight = Mathf.Clamp(intensity,.35f,1.65f);
    public void ToggleWindowGuide() => showWindowGuide = !showWindowGuide;
    public void ToggleCircularMonitor() => circularMonitor = !circularMonitor;

    void UpdateContextLayer(Material layer,Vector3 tip,AnatomyDisplay display)
    {
        layer.SetVector("_Tip",tip);
        layer.SetFloat("_WindowRadius",windowRadiusM);
        layer.SetFloat("_WindowOpacity",opacity);
        layer.SetFloat("_AnatomyDisplay",(float)display);
        layer.SetFloat("_WindowEnabled",views.AnatomyWindow ? 1 : 0);
    }

    public bool ViewCutawayEnabled => viewCutaway;
    public void ToggleViewCutaway() => viewCutaway = !viewCutaway;
    public bool IllustrativeShellVisible => headShell != null && CtContextVisible;
    public bool CtContextVisible => envelope != null && showCtContext && !physicalRequested;
    public void ToggleCtContext()
    {
        showCtContext = !showCtContext;
        if (!xrMode)
        {
            FitAnatomyBounds();
            ResetNavigationView();
        }
    }

    void FitAnatomyBounds()
    {
        Bounds bounds = IllustrativeShellVisible ? shellGeometry.bounds :
            CtContextVisible ? patient.Envelope.bounds : patient.Baseline.bounds;
        desktopCenter = bounds.center;
        desktopSize = bounds.size.magnitude * (IllustrativeShellVisible ? .44f : CtContextVisible ? .41f : .30f);
    }

    public void ResetNavigationView()
    {
        if (xrMode) return;
        desktopZoom = 1;
        desktopOrbit = Quaternion.identity;
        ApplyDesktopView();
    }

    void ReadDesktopView()
    {
        var mouse = Mouse.current;
        if (mouse == null || navigation.Expanded || navigation.ReviewOpen ||
            !mainCamera.pixelRect.Contains(mouse.position.ReadValue())) return;
        float scroll = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) > .01f)
            desktopZoom = Mathf.Clamp(desktopZoom*Mathf.Exp(-scroll*.002f),.5f,2);
        if (mouse.rightButton.isPressed)
        {
            var delta = mouse.delta.ReadValue();
            var pitchAxis = mainCamera.transform.right;
            desktopOrbit = Quaternion.AngleAxis(delta.x*.32f,Vector3.up) *
                Quaternion.AngleAxis(-delta.y*.32f,pitchAxis) * desktopOrbit;
        }
        if (Mathf.Abs(scroll) > .01f || mouse.rightButton.isPressed) ApplyDesktopView();
    }

    void ApplyDesktopView()
    {
        mainCamera.orthographicSize = desktopSize*desktopZoom;
        mainCamera.transform.position = desktopCenter + desktopOrbit*viewDirection;
        mainCamera.transform.LookAt(desktopCenter,desktopOrbit*Vector3.up);
    }

    static Vector3 QuaternionToSignedEuler(Quaternion rotation)
    {
        Vector3 euler = rotation.eulerAngles;
        return new Vector3(Mathf.DeltaAngle(0,euler.x),Mathf.DeltaAngle(0,euler.y),Mathf.DeltaAngle(0,euler.z));
    }

    void CreateWindowGuide()
    {
        windowGuide = new GameObject("Tip-centered window boundary").transform;
        windowGuide.SetParent(patientRoot,false);
        var material = Material("Window boundary",new Color(.32f,.79f,.87f,.32f),3,3021);
        for (int axis = 0; axis < 3; axis++)
        {
            var ring = new GameObject("Boundary ring").AddComponent<LineRenderer>();
            ring.transform.SetParent(windowGuide,false);
            ring.useWorldSpace = false;
            ring.positionCount = 64;
            ring.loop = true;
            ring.widthMultiplier = .00025f;
            ring.sharedMaterial = material;
            for (int i = 0; i < ring.positionCount; i++)
            {
                float angle = i*2*Mathf.PI/ring.positionCount;
                var point = Vector3.zero;
                point[(axis+1)%3] = Mathf.Cos(angle);
                point[(axis+2)%3] = Mathf.Sin(angle);
                ring.SetPosition(i,point);
            }
        }
        windowGuide.gameObject.SetActive(false);
    }

    void UpdateFrustum(bool live, Vector3 lens, Quaternion rotation, float horizontalFov)
    {
        frustum.enabled = live && showFrustum;
        if (!frustum.enabled) return;
        const float distance = .010f;
        float x = Mathf.Tan(horizontalFov*.5f*Mathf.Deg2Rad)*distance;
        float y = x * .75f;
        Vector3 a = lens + rotation * new Vector3(-x,-y,distance);
        Vector3 b = lens + rotation * new Vector3(x,-y,distance);
        Vector3 c = lens + rotation * new Vector3(x,y,distance);
        Vector3 d = lens + rotation * new Vector3(-x,y,distance);
        frustumPoints[0] = lens; frustumPoints[1] = a; frustumPoints[2] = b;
        frustumPoints[3] = lens; frustumPoints[4] = c; frustumPoints[5] = b;
        frustumPoints[6] = a; frustumPoints[7] = d; frustumPoints[8] = c; frustumPoints[9] = d; frustumPoints[10] = lens;
        frustum.SetPositions(frustumPoints);
    }

    void ToggleExternalShortcut()
    {
        // The branch's external window shortcut remains independent of the tip view.
        views.ToggleWindow();
        if (views.AnatomyWindow) anatomyDisplay = AnatomyDisplay.Local;
    }

    public void SetAnatomyDisplay(AnatomyDisplay display)
    {
        if (physicalRequested && display == AnatomyDisplay.Global) return;
        anatomyDisplay = display;
        bool enabled = display != AnatomyDisplay.Opaque;
        if (views.AnatomyWindow != enabled) views.ToggleWindow();
    }

    public void SetNavigationOpacity(float value) => opacity = Mathf.Clamp(value, 0, .9f);
    public void SetNavigationRadius(float millimetres) => windowRadiusM = Mathf.Clamp(millimetres, 6, 20) / 1000;
    public void SetNavigationModel(bool value)
    {
        if (value == modified) return;
        bool valid = physicalRequested
            ? tracked.Active && tracked.HasPose &&
              PhysicalBoundary.Evaluate(patient.Walls,tracked.Calibration.PatientTip(tracked.WorldTip),
                  tracked.Calibration.scope) == PhysicalBoundaryStatus.WithinModeledRegion
            : motion.CanKeepCurrentPose();
        if (!valid)
        {
            modelEvent = "model_switch_declined_pose_unvalidated";
            modelChangeFeedback = "Model unchanged: current pose could not be validated. Restore coverage or reset the simulated scope.";
            return;
        }
        modified = value;
        modelEvent = value ? "model_switched_modified" : "model_switched_original";
        modelChangeFeedback = "";
    }
    public void ToggleNavigationDifferences() => showDifferences = !showDifferences;
    public void ToggleNavigationShaft() => showShaft = !showShaft;
    public void ToggleNavigationFrustum() => showFrustum = !showFrustum;
    public void ToggleNavigationInternal() => views.ToggleInternal();
    public void ToggleNavigationPhysical() => TogglePhysical();
    public void RegisterFromPanel() => RegisterPhysical();
    public void RepositionNavigationPanel() { if (xrMode) repositionPanel = true; }
    public bool ScopeHistoryVisible => review.ShowTrail;
    public bool AnatomyLabelsVisible => review.ShowLabels;
    public bool SessionRecording => review.Recording;
    public string SessionStatus => review.Status;
    public string RegistrationStatus => calibrationLabel;
    public void ToggleScopeHistory() => review.ShowTrail = !review.ShowTrail;
    public void ToggleAnatomyLabels() => review.ShowLabels = !review.ShowLabels;
    public void ClearScopeHistory() => review.ClearTrail();
    public void ToggleSessionRecording() => review.ToggleRecording();
    public void ExportSessionRecording() => review.ExportRecording();
    public void SaveNavigationScreenshot() => review.SaveScreenshot();
    public void ResetFromPanel() { if (!physicalRequested) ResetSimulation(); }

    public void RestoreNavigationSettings()
    {
        SetAnatomyDisplay(AnatomyDisplay.Local);
        SetNavigationModel(false);
        showShaft = showFrustum = showDifferences = true;
        showWindowGuide = circularMonitor = false;
        viewCutaway = true;
        ResetLensFov();
        lensLight = 1;
        ResetNavigationView();
        windowRadiusM = initialWindowRadius;
        opacity = .22f;
        if (views.InternalSeeThrough) views.ToggleInternal();
    }

    void TrackingOriginChanged(XRInputSubsystem subsystem) => InvalidatePhysicalRegistration();
    void OnApplicationPause(bool paused) { if (paused) InvalidatePhysicalRegistration(); }
    void InvalidatePhysicalRegistration()
    {
        ResetControllerDisplay();
        ResetAutoHead();
        if (FittingTool) CloseToolAlignment();
        ClearBaseSession();
        tracked.InvalidateRegistration();
        if (physicalRequested)
        {
            expiredFileAlignment = true;
            patientRoot.gameObject.SetActive(false);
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

}
