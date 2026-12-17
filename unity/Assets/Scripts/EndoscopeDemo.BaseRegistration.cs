using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using Buttons = UnityEngine.XR.CommonUsages;

public sealed partial class EndoscopeDemo
{
    enum BaseStep { Idle, Manual, NeedProbe, Pivot, Landmarks }
    enum BaseMethod { None, ByEye, Probe }
    BaseStep baseStep;
    BaseMethod baseMethod;
    readonly PrintedBaseRegistrationSession basePoints = new PrintedBaseRegistrationSession();
    readonly ProbePivotCheck probePivot = new ProbePivotCheck();
    PrintedBasePreview printedBase;
    readonly List<Renderer> temporarilyHidden = new List<Renderer>();
    Renderer[] normalPatientRenderers;
    Pose previousPatientPose, grabStart, heldPatientPose, sessionProbe;
    bool releasedWithTracking, expiredFileAlignment;
    bool previousPlaced, previousVisible, grippingBase, triggerLatch, undoLatch, confirmLatch, cancelLatch;
    bool returningFromFit, haveSessionProbe, oldProbeSuperseded;
    string baseNotice = "", activeDetails = "";

    public bool IsEditingManikinAlignment => baseStep != BaseStep.Idle;
    public bool NeedsManikinProbeFit => baseStep == BaseStep.NeedProbe;
    public bool CanUndoManikinLandmark => baseStep == BaseStep.Landmarks && basePoints.Count > 0 ||
                                        baseStep == BaseStep.Pivot && probePivot.Count > 0;
    public bool CanCaptureManikinLandmark => baseStep == BaseStep.Landmarks && basePoints.Count < 4 ||
                                            baseStep == BaseStep.Pivot && !probePivot.Checked;
    public bool CanConfirmManikinAlignment => baseStep == BaseStep.Manual ||
        baseStep == BaseStep.Landmarks && basePoints.Count == 4 && HybridLandmarksOK || baseStep == BaseStep.Pivot && probePivot.Checked;
    string ScopeTrackingLabel => physicalRequested && tracked.Active ? "tracked tip" : "simulated tip";
    public string ActiveManikinAlignmentLabel => baseMethod == BaseMethod.ByEye ? "BY EYE   " + ScopeTrackingLabel :
        baseMethod == BaseMethod.Probe ? "PROBE MEASURED   " + activeDetails + " · " + ScopeTrackingLabel :
        physicalRequested && tracked.Active ? "FILE REGISTRATION   Measured file" : "NO ACTIVE BASE ALIGNMENT";
    public string ManikinAlignmentStatus
    {
        get
        {
            string step;
            switch (baseStep)
            {
                case BaseStep.Manual:
                    step = "Hold right grip to move and turn the base.\nRelease, check front and side, then Confirm.";
                    break;
                case BaseStep.NeedProbe:
                    step = "A calibrated physical tip is required.\nChoose Fit tool. Match the dummy, press X, then Y.";
                    break;
                case BaseStep.Pivot:
                    step = probePivot.Checked ? $"Independent tip check: {probePivot.CheckMm:F1} mm.\nConfirm to use this tip, or Undo to repeat." :
                        probePivot.Count == 4 ? "Tip check 5/5: reseat at the same point\nat a new angle. Press the right trigger." :
                        $"Tip calibration {probePivot.Count + 1}/4: keep the tip in one recess.\nTilt about two axes. Right trigger records.";
                    break;
                case BaseStep.Landmarks:
                    step = basePoints.Count == 4 && !HybridLandmarksOK ?
                        $"Check failed: RMS {basePoints.FitRmsMm:F1}, B4 {basePoints.B4ErrorMm:F1} mm.\nCheck level and point order. Undo and recapture." :
                        basePoints.Count == 4 ? $"B4 independent error: {basePoints.B4ErrorMm:F1} mm.\nConfirm this alignment, or Undo to repeat." :
                        basePoints.Count == 3 ? $"B1–B3 fitted (RMS {basePoints.FitRmsMm:F1} mm).\nTouch B4 and press the right trigger." :
                        $"Touch B{basePoints.Count + 1} and press the right trigger.\nKeep the calibrated tip in the recess.";
                    break;
                default:
                    step = baseMethod == BaseMethod.None ? "Choose an alignment method." : HybridBuild ? DepthLabel : "The base, head and insert share this session pose.";
                    break;
            }
            return string.IsNullOrEmpty(baseNotice) ? step : baseNotice + "\n" + step;
        }
    }

    static Pose PoseOf(Transform t) => new Pose(t.position, t.rotation);
    void SetPatientPose(Pose pose) => patientRoot.SetPositionAndRotation(pose.position, pose.rotation);

    void EnsurePrintedBase()
    {
        if (printedBase != null) return;
        printedBase = gameObject.AddComponent<PrintedBasePreview>();
        printedBase.Initialize(patientRoot);
        printedBase.SetGuide(false, -1);
    }

    void StartBaseDraft(BaseStep step)
    {
        if (IsEditingManikinAlignment || FittingTool || patientRoot == null) return;
        previousPatientPose = PoseOf(patientRoot);
        previousPlaced = placed;
        previousVisible = patientRoot.gameObject.activeSelf;
        if (normalPatientRenderers == null) normalPatientRenderers = patientRoot.GetComponentsInChildren<Renderer>(true);
        try { EnsurePrintedBase(); }
        catch (System.Exception error)
        {
            if (printedBase != null) ReleaseGeneratedObject(printedBase);
            printedBase = null;
            baseNotice = "Printed assembly unavailable. Check the build resources.";
            Debug.LogError("Registration preview could not open: " + error);
            navigation.RefreshManikinRegistrationPage();
            return;
        }
        foreach (var child in normalPatientRenderers)
        {
            if (child == null || child.forceRenderingOff) continue;
            child.forceRenderingOff = true;
            temporarilyHidden.Add(child);
        }
        ResetControllerDisplay();
        baseStep = step;
        WriteHybridState();
        baseNotice = "";
        grippingBase = false;
        basePoints.Reset();
        probePivot.Clear();
        placed = true;
        patientRoot.gameObject.SetActive(true);
        printedBase.SetGuide(true, step == BaseStep.Landmarks ? 0 : -1);
        LatchRegistrationButtons();
        navigation.OpenRegistrationPage();
    }

    void LatchRegistrationButtons()
    {
        var r = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        var l = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        triggerLatch = ReadButton(r, Buttons.triggerButton);
        releasedWithTracking = !triggerLatch && TryGripPose(r, out _);
        undoLatch = ReadButton(l, Buttons.gripButton);
        confirmLatch = ReadButton(l, Buttons.primaryButton);
        cancelLatch = ReadButton(l, Buttons.secondaryButton);
    }

    void RestoreNormalRenderers()
    {
        foreach (var r in temporarilyHidden) if (r != null) r.forceRenderingOff = false;
        temporarilyHidden.Clear();
    }

    public void BeginManualManikinAlignment() => StartBaseDraft(BaseStep.Manual);

    bool GetProbe(out Pose probe)
    {
        probe = Pose.identity;
        if (haveSessionProbe) { probe = sessionProbe; return true; }
        if (!oldProbeSuperseded && loadedCalibration != null && !loadedCalibration.synthetic)
        {
            probe = loadedCalibration.trackerToTip.ToPose();
            return true;
        }
        return false;
    }

    public void BeginLandmarkManikinAlignment()
    {
        if (IsEditingManikinAlignment) return;
        BaseStep first = GetProbe(out _) ? BaseStep.Landmarks :
            toolFit.HasConfirmedFit ? BaseStep.Pivot : BaseStep.NeedProbe;
        StartBaseDraft(first);
    }

    public void FitManikinProbe()
    {
        if (!xrMode || IsEditingManikinAlignment && !NeedsManikinProbeFit) return;
        if (!IsEditingManikinAlignment) StartBaseDraft(BaseStep.NeedProbe);
        if (!NeedsManikinProbeFit) return;
        ToggleToolAlignmentFromPanel();
        returningFromFit = FittingTool;
        if (!returningFromFit) baseNotice = "Both controllers must be tracked to open Fit tool.";
    }

    void ToolFitWasConfirmed()
    {
        // A changed mounting invalidates the previous tracker-to-tip measurement.
        haveSessionProbe = false;
        oldProbeSuperseded = true;
        if (physicalRequested)
        {
            physicalRequested = false;
            tracked.InvalidateRegistration();
            status = "Mount changed. Check the new tool tip before physical tracking.";
            baseNotice = "Base pose retained. Scope is simulated until the new tip is checked.";
            calibrationLabel = ActiveManikinAlignmentLabel;
        }
    }

    void ReturnFromManikinProbeFit()
    {
        if (!returningFromFit) return;
        returningFromFit = false;
        baseStep = toolFit.HasConfirmedFit ? BaseStep.Pivot : BaseStep.NeedProbe;
        probePivot.Clear();
        baseNotice = "";
        patientRoot.gameObject.SetActive(true);
        printedBase.SetGuide(true, -1);
        navigation.OpenRegistrationPage();
        LatchRegistrationButtons();
    }

    public void CaptureManikinLandmark()
    {
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (!TryGripPose(right, out Pose grip))
        { baseNotice = "Right controller tracking lost. Capture paused."; return; }
        RecordManikinGrip(grip);
    }

    void RecordManikinGrip(Pose grip)
    {
        if (!CanCaptureManikinLandmark || !PhysicalCalibration.ValidPose(grip)) return;
        if (baseStep == BaseStep.Pivot)
        {
            if (probePivot.Record(grip, out string reason))
            {
                LogTrackingCapture(grip);
                baseNotice = probePivot.Checked ? "" : $"Recorded tip sample {probePivot.Count}.";
            }
            else baseNotice = reason;
            return;
        }
        if (!GetProbe(out Pose probe)) { baseStep = BaseStep.NeedProbe; return; }
        Vector3 tip = grip.position + grip.rotation * probe.position;
        if (!basePoints.Record(tip, out string message)) { baseNotice = message; return; }
        LogTrackingCapture(grip);
        baseNotice = $"Recorded B{basePoints.Count}.";
        RefreshLandmarkPreview();
    }

    void RefreshLandmarkPreview()
    {
        SetPatientPose(basePoints.Count >= 3 ? basePoints.PatientToWorld : previousPatientPose);
        printedBase.SetGuide(true, basePoints.Count < 4 ? basePoints.Count : -1);
    }

    public void UndoManikinLandmark()
    {
        if (!CanUndoManikinLandmark) return;
        if (baseStep == BaseStep.Pivot)
        { probePivot.Undo(); baseNotice = "Last tip sample removed."; return; }
        basePoints.Undo();
        RefreshLandmarkPreview();
        baseNotice = $"Removed B{basePoints.Count + 1}.";
    }

    void ApplyManualGrip(Pose grip, bool trackedNow, bool held)
    {
        if (baseStep != BaseStep.Manual) return;
        if (!held || !trackedNow || !PhysicalCalibration.ValidPose(grip))
        {
            grippingBase = false;
            baseNotice = trackedNow ? "" : "Tracking lost. The base stays where you left it.";
            return;
        }
        baseNotice = "";
        if (!grippingBase)
        {
            grabStart = grip;
            heldPatientPose = PoseOf(patientRoot);
            grippingBase = true;
            return;
        }
        Quaternion delta = grip.rotation * Quaternion.Inverse(grabStart.rotation);
        Vector3 center = heldPatientPose.position + heldPatientPose.rotation * printedBase.BaseCenterLocal;
        Quaternion rotated = delta * heldPatientPose.rotation;
        SetPatientPose(new Pose(center + (grip.position - grabStart.position) - rotated * printedBase.BaseCenterLocal, rotated));
    }

    public void ConfirmManikinAlignment()
    {
        if (!CanConfirmManikinAlignment) return;
        if (baseStep == BaseStep.Pivot)
        {
            sessionProbe = new Pose(probePivot.TipLocal, toolFit.TrackerToTip.rotation);
            haveSessionProbe = true;
            baseStep = BaseStep.Landmarks;
            baseNotice = $"Tip check accepted ({probePivot.CheckMm:F1} mm).";
            printedBase.SetGuide(true, 0);
            return;
        }
        confirmedDatums = baseStep==BaseStep.Landmarks ? basePoints.CapturedWorldPoints : null;
        confirmedB4 = confirmedDatums!=null ? basePoints.B4ErrorMm : 0;
        confirmedRms = confirmedDatums!=null ? basePoints.FitRmsMm : 0;
        baseMethod = baseStep == BaseStep.Manual ? BaseMethod.ByEye : BaseMethod.Probe;
        activeDetails = baseMethod == BaseMethod.ByEye ? "Manual overlay" :
            $"B4 check {basePoints.B4ErrorMm:F1} mm";
        baseStep = BaseStep.Idle;
        grippingBase = false;
        RestoreNormalRenderers();
        printedBase.SetGuide(true, -1);
        placed = true;
        expiredFileAlignment = false;
        physicalRequested = GetProbe(out Pose probe);
        tracked.InvalidateRegistration();
        if (physicalRequested)
        {
            var cal = new PhysicalCalibration
            {
                schemaVersion = 1, units = "metres", synthetic = false,
                patientToWorld = CalibrationPoseFrom(PoseOf(patientRoot)), trackerToTip = CalibrationPoseFrom(probe),
                scope = HasMeasuredFov ? loadedCalibration.scope : motion.Dimensions,
                provenance = activeDetails + (haveSessionProbe ? "; session pivot tip / visual shaft orientation" : "; measured file tip")
            };
            tracked.Activate(cal);
            nextBoundaryCheck = 0;
        }
        review.ClearTrail();
        calibrationLabel = ActiveManikinAlignmentLabel;
        baseNotice = physicalRequested ? "Tracked scope enabled." : "Base placed. Scope motion is simulated.";
        status = calibrationLabel;
        WriteHybridState();
        navigation.RefreshManikinRegistrationPage();
    }

    static CalibrationPose CalibrationPoseFrom(Pose pose) => new CalibrationPose
    {
        position = new[] { pose.position.x, pose.position.y, pose.position.z },
        rotationXyzw = new[] { pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w }
    };

    public void CancelManikinAlignment()
    {
        if (!IsEditingManikinAlignment) return;
        baseStep = BaseStep.Idle;
        grippingBase = returningFromFit = false;
        SetPatientPose(previousPatientPose);
        placed = previousPlaced;
        patientRoot.gameObject.SetActive(previousVisible);
        RestoreNormalRenderers();
        printedBase.SetGuide(baseMethod != BaseMethod.None, -1);
        WriteHybridState();
        baseNotice = "Draft cancelled.";
        navigation.RefreshManikinRegistrationPage();
    }

    bool ProcessBaseRegistration()
    {
        if (!IsEditingManikinAlignment || FittingTool) return false;
        if (!navigation.RegistrationPageOpen) { CancelManikinAlignment(); return true; }
        var r = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        var l = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        bool trigger = ReadButton(r, Buttons.triggerButton), grab = ReadButton(r, Buttons.gripButton);
        bool undo = ReadButton(l, Buttons.gripButton), confirm = ReadButton(l, Buttons.primaryButton);
        bool cancel = ReadButton(l, Buttons.secondaryButton);
        bool live = TryGripPose(r, out Pose grip);
        if (!live) releasedWithTracking = false;
        else if (!trigger)
        {
            releasedWithTracking = true;
            if (baseNotice.StartsWith("Tracking lost.")) baseNotice = "";
        }
        bool press = trigger && !triggerLatch && releasedWithTracking;
        bool go = confirm && !confirmLatch, back = cancel && !cancelLatch;
        bool unrec = undo && !undoLatch;
        triggerLatch = trigger; undoLatch = undo; confirmLatch = confirm; cancelLatch = cancel;
        previousFitConfirm = previousInternal = confirm; previousFitCancel = cancel;
        previousFitOutline = previousWindow = undo;
        previousFitClick = ReadButton(l, Buttons.primary2DAxisClick);
        var phaseAtEntry = baseStep;
        bool usingPanel = questPointer.Process(trigger);
        if (baseStep != phaseAtEntry || FittingTool) return true;
        if (!navigation.RegistrationPageOpen || back) { CancelManikinAlignment(); return true; }
        if (unrec) UndoManikinLandmark();
        else if (go) ConfirmManikinAlignment();
        else
        {
            if (baseStep == BaseStep.Manual) ApplyManualGrip(grip, live, grab);
            else if (!live && CanCaptureManikinLandmark)
                baseNotice = "Tracking lost. Release the trigger before recording.";
            else if (press && !usingPanel && CanCaptureManikinLandmark)
                RecordManikinGrip(grip);
        }
        navigation.RefreshManikinRegistrationPage();
        return true;
    }

    void ClearBaseSession()
    {
        if (IsEditingManikinAlignment) CancelManikinAlignment();
        if (baseMethod == BaseMethod.None) return;
        baseMethod = BaseMethod.None;
        confirmedDatums=null;
        WriteHybridState();
        activeDetails = "";
        baseNotice = "Tracking origin changed. Align the printed base again.";
        printedBase.SetGuide(false, -1);
        tracked.InvalidateRegistration();
        physicalRequested = false;
        placed = false;
        patientRoot.gameObject.SetActive(false);
        calibrationLabel = baseNotice;
        review.ClearTrail();
    }
}
