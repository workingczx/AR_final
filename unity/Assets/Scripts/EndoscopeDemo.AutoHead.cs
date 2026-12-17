using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

public sealed partial class EndoscopeDemo
{
    const string AutoPackage = "org.coursedemo.virtualendoscope.autoreg";
    const string ScenePermission = "com.oculus.permission.USE_SCENE";
    AROcclusionManager autoDepthManager;
    ComputeShader autoDepthShader;
    double nextDepthCapture, nextCandidateCheck;
    bool depthSetupRequested, depthPending;
    string depthSession = Guid.NewGuid().ToString("N");
    int depthFrame, lastCandidateFrame;

    [Serializable]
    sealed class AutoHeadCandidate
    {
        public string session;
        public int frame;
        public Vector3 position;
        public Quaternion rotation;
        public float overlap, rmseMm;
        public bool ambiguous;
    }

    public bool HybridBuild => Application.identifier == AutoPackage;
    string hybridId, hybridLabel = "";
    bool followDepth = true;
    int lastHybridFrame;
    double lastHybridTime;
    public bool FollowingDepth => followDepth;
    public bool ManualDraft => baseStep == BaseStep.Manual;
    public bool HybridLandmarksOK => !HybridBuild || (basePoints.HasB4Error &&
        basePoints.FitRmsMm <= 8 && basePoints.B4ErrorMm <= 12 &&
        Vector3.Dot(basePoints.PatientToWorld.rotation * PrintUp, Vector3.up) > .96f);
    string DepthLabel => !HybridBuild || baseMethod == BaseMethod.None ? "" :
        !followDepth ? "Depth paused" : Time.realtimeSinceStartupAsDouble-lastHybridTime > 1.5 ?
        "Depth hold · check USB / view" : hybridLabel;

    static Vector3 PrintAxis(Vector3 delta) =>
        (PrintedBaseLandmarks.AssemblyMillimetresToPatientLocalMetres(delta) -
        PrintedBaseLandmarks.AssemblyMillimetresToPatientLocalMetres(Vector3.zero)).normalized;
    static Vector3 PrintUp => PrintAxis(Vector3.forward * 100);
    // Assembly -Y points toward the nose. Construct a proper rotation from two
    // directions; the assembly-to-model matrix itself has negative determinant.
    static Quaternion FaceRotation(Vector3 direction) =>
        Quaternion.LookRotation(direction,Vector3.up) *
        Quaternion.Inverse(Quaternion.LookRotation(PrintAxis(Vector3.down * 100), PrintUp));

    public void FacePrintTowardMe()
    {
        if (!ManualDraft) return;
        Vector3 local = PrintedBaseLandmarks.BaseCenterLocal;
        Vector3 center = patientRoot.TransformPoint(local);
        Vector3 facing = Vector3.ProjectOnPlane(mainCamera.transform.position-center,Vector3.up);
        if (facing.sqrMagnitude < .0001f) return;
        Quaternion rotation = FaceRotation(facing.normalized);
        SetPatientPose(new Pose(center-rotation*local,rotation));
        grippingBase = false;
    }

    [Serializable] sealed class HybridSeed
    {
        public string session, id, mode;
        public int frame;
        public Vector3 position, center;
        public Quaternion rotation;
        public Vector3[] model, measured;
        public float b4, rms;
    }
    [Serializable] sealed class HybridUpdate
    {
        public string session,id;
        public int frame,points;
        public Vector3 position;
        public Quaternion rotation;
        public float support,medianMm;
        public bool valid;
    }

    Vector3[] confirmedDatums;
    float confirmedB4, confirmedRms;
    void WriteHybridState()
    {
        if (!HybridBuild || patientRoot == null) return;
        hybridId = Guid.NewGuid().ToString("N");
        lastHybridFrame = depthFrame;
        lastHybridTime = -100;
        bool enabledNow = followDepth && !IsEditingManikinAlignment && baseMethod != BaseMethod.None;
        var seed = new HybridSeed {
            id=hybridId,session=depthSession,frame=depthFrame,
            mode=!enabledNow ? "off" : baseMethod==BaseMethod.Probe ? "probe" : "manual",
            position=patientRoot.position,rotation=patientRoot.rotation,
            center=PrintedBaseLandmarks.BaseCenterLocal,model=PrintedBaseLandmarks.PositionsLocal,
            measured=confirmedDatums, b4=confirmedB4, rms=confirmedRms
        };
        string file=Path.Combine(Application.persistentDataPath,"hybrid-state.json");
        try {
            File.WriteAllText(file+".tmp",JsonUtility.ToJson(seed));
            if (File.Exists(file)) File.Delete(file);
            File.Move(file+".tmp",file);
            Debug.Log($"AR_HYBRID: mode={seed.mode} frame={depthFrame} B4={seed.b4:F1} mm");
        } catch (Exception ex) { Debug.LogWarning("AR_HYBRID: seed error " + ex.Message); }
    }
    public void ToggleDepthFollow()
    {
        if (IsEditingManikinAlignment || !HybridBuild) return;
        followDepth = !followDepth;
        WriteHybridState();
        navigation.RefreshManikinRegistrationPage();
    }

    void ReadHybridUpdate()
    {
        if (!followDepth || FittingTool || IsEditingManikinAlignment || baseMethod==BaseMethod.None) return;
        string path=Path.Combine(Application.persistentDataPath,"hybrid-update.json");
        if (!File.Exists(path)) return;
        var update=JsonUtility.FromJson<HybridUpdate>(File.ReadAllText(path));
        if (update==null || update.session!=depthSession || update.id!=hybridId ||
            update.frame<=lastHybridFrame || update.frame>depthFrame || depthFrame-update.frame>4) return;
        lastHybridFrame=update.frame;
        Pose pose=new Pose(update.position,update.rotation);
        if (!update.valid || update.points<80 || !(update.support>=.65f && update.support<=1) ||
            !(update.medianMm>=0 && update.medianMm<=10) || !PhysicalCalibration.ValidPose(pose)) return;
        Vector3 c=PrintedBaseLandmarks.BaseCenterLocal;
        if (Quaternion.Angle(patientRoot.rotation,pose.rotation)>12 ||
            Vector3.Distance(patientRoot.TransformPoint(c),pose.position+pose.rotation*c)>.03f ||
            Vector3.Dot(pose.rotation*PrintUp,Vector3.up)<.96f) return;
        SetPatientPose(pose);
        if (physicalRequested && tracked.Active)
        {
            tracked.Calibration.patientToWorld=CalibrationPoseFrom(pose);
            nextBoundaryCheck=0;
        }
        lastHybridTime=Time.realtimeSinceStartupAsDouble;
        hybridLabel=$"Depth live · median {update.medianMm:F1} mm";
        Debug.Log($"AR_HYBRID: applied frame={update.frame} support={update.support:F2} median={update.medianMm:F1}mm");
    }

    void UpdateAutoHead()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (Application.identifier != AutoPackage) return;
        if (!depthSetupRequested)
        {
            depthSetupRequested = true;
            WriteHybridState();
            Debug.Log("AR_AUTO: requesting spatial data permission");
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(ScenePermission))
                UnityEngine.Android.Permission.RequestUserPermission(ScenePermission);
        }
        if (autoDepthManager == null && UnityEngine.Android.Permission.HasUserAuthorizedPermission(ScenePermission))
        {
            autoDepthShader = Resources.Load<ComputeShader>("AutoHeadDepth");
            if (autoDepthShader == null) { Debug.LogError("AR_AUTO: depth compute shader missing"); return; }
            autoDepthManager = mainCamera.gameObject.AddComponent<AROcclusionManager>();
            autoDepthManager.requestedEnvironmentDepthMode = EnvironmentDepthMode.Fastest;
            autoDepthManager.frameReceived += CaptureAutoDepth;
            Debug.Log("AR_AUTO: depth manager initialized; look at print");
        }
        if (Time.realtimeSinceStartupAsDouble < nextCandidateCheck) return;
        nextCandidateCheck = Time.realtimeSinceStartupAsDouble + .10;
        if (baseMethod!=BaseMethod.None || IsEditingManikinAlignment || FittingTool)
        {
            try { ReadHybridUpdate(); }
            catch (Exception ex) { Debug.LogWarning("AR_HYBRID: update error " + ex.Message); }
            return;
        }
        string path = Path.Combine(Application.persistentDataPath, "auto-candidate.json");
        if (!File.Exists(path)) return;
        try
        {
            var candidate = JsonUtility.FromJson<AutoHeadCandidate>(File.ReadAllText(path));
            if (candidate == null || candidate.session != depthSession || candidate.frame <= lastCandidateFrame ||
                candidate.frame > depthFrame || depthFrame-candidate.frame>6) return;
            lastCandidateFrame = candidate.frame;
            if (candidate.ambiguous || candidate.overlap < .65f || candidate.rmseMm > 5f ||
                !PhysicalCalibration.ValidPose(new Pose(candidate.position,candidate.rotation)))
            {
                Debug.LogWarning("AR_AUTO: candidate rejected; insufficient or ambiguous surface fit");
                return;
            }
            if (FittingTool || (IsEditingManikinAlignment && baseStep != BaseStep.Manual)) return;
            if (!IsEditingManikinAlignment) StartBaseDraft(BaseStep.Manual);
            if (baseStep != BaseStep.Manual) return;
            SetPatientPose(new Pose(candidate.position,candidate.rotation.normalized));
            baseNotice = $"Automatic preview · surface {candidate.overlap:P0}, {candidate.rmseMm:F1} mm RMS. Check physical fit, then Confirm.";
            navigation.RefreshManikinRegistrationPage();
            Debug.Log("AR_AUTO: candidate preview applied " + baseNotice);
        }
        catch (Exception e) { Debug.LogWarning("AR_AUTO: candidate read failed " + e.Message); }
#endif
    }

    void ResetAutoHead()
    {
        depthSession = Guid.NewGuid().ToString("N");
        depthFrame = lastCandidateFrame = 0;
        hybridId=null; lastHybridTime=-100;
    }

    void CaptureAutoDepth(AROcclusionFrameEventArgs frame)
    {
        if (depthPending || Time.realtimeSinceStartupAsDouble < nextDepthCapture) return;
        if (!frame.TryGetPoses(out var poses) || poses.Count == 0 ||
            !frame.TryGetFovs(out var fovs) || fovs.Count == 0 ||
            !frame.TryGetNearFarPlanes(out var planes) || frame.externalTextures.Count == 0) return;
        Texture texture = frame.externalTextures[0].texture;
        if (texture == null || texture.dimension != TextureDimension.Tex2DArray) return;
        if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback) return;

        int width = texture.width, height = texture.height;
        int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(width,height) / 120f));
        int columns = (width + step - 1) / step, rows = (height + step - 1) / step;
        var samples = new ComputeBuffer(columns * rows, sizeof(float));
        int kernel = autoDepthShader.FindKernel("Capture");
        autoDepthShader.SetTexture(kernel,"_Depth",texture);
        autoDepthShader.SetBuffer(kernel,"_Samples",samples);
        autoDepthShader.SetInt("_Width",width);
        autoDepthShader.SetInt("_Height",height);
        autoDepthShader.SetInt("_Step",step);
        autoDepthShader.SetInt("_Columns",columns);
        autoDepthShader.SetInt("_Rows",rows);
        autoDepthShader.Dispatch(kernel,(columns+7)/8,(rows+7)/8,1);
        Pose eye = poses[0];
        XRFov fov = fovs[0];
        string session = depthSession;
        int number = ++depthFrame;
        depthPending = true;
        nextDepthCapture = Time.realtimeSinceStartupAsDouble + (baseMethod!=BaseMethod.None && followDepth && !IsEditingManikinAlignment ? .20 : 1.0);
        AsyncGPUReadback.Request(samples, request => {
            try
            {
                if (request.hasError || session != depthSession) return;
                var values = request.GetData<float>();
                string temp = Path.Combine(Application.persistentDataPath,"auto-depth.tmp");
                string file = Path.Combine(Application.persistentDataPath,"auto-depth.bin");
                using (var writer = new BinaryWriter(File.Create(temp)))
                {
                    writer.Write(session);
                    writer.Write(number);
                    writer.Write(width); writer.Write(height); writer.Write(step);
                    writer.Write(columns); writer.Write(rows);
                    writer.Write(planes.nearZ); writer.Write(planes.farZ);
                    writer.Write(fov.angleLeft); writer.Write(fov.angleRight);
                    writer.Write(fov.angleDown); writer.Write(fov.angleUp);
                    writer.Write(eye.position.x); writer.Write(eye.position.y); writer.Write(eye.position.z);
                    writer.Write(eye.rotation.x); writer.Write(eye.rotation.y);
                    writer.Write(eye.rotation.z); writer.Write(eye.rotation.w);
                    foreach (float value in values) writer.Write(value);
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(temp,file);
                Debug.Log($"AR_AUTO: depth frame {number} ({columns}x{rows}), session {session}");
            }
            catch (Exception e) { Debug.LogWarning("AR_AUTO: depth write failed " + e.Message); }
            finally { samples.Release(); depthPending = false; }
        });
    }
}
