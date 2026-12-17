using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

public sealed partial class EndoscopeDemo
{
    readonly ToolAlignmentFit toolFit = new ToolAlignmentFit();
    ToolAlignmentPreview toolPreview;
    bool previousFitClick, previousFitConfirm, previousFitCancel, previousFitOutline;
    string fitSaveStatus = "";
    bool bracketOverlayEnabled = true, dummyOverlayEnabled = true;
    bool overlayTrackingLive;
    Pose overlayRightPose = Pose.identity;
    bool FittingTool => toolFit.CurrentPhase != ToolAlignmentFit.Phase.Hidden;

    public bool HasConfirmedToolFit => toolFit.HasConfirmedFit;
    public bool BracketOverlayEnabled => bracketOverlayEnabled;
    public bool DummyOverlayEnabled => dummyOverlayEnabled;
    public string ToolOverlayStatus
    {
        get
        {
            string selection = bracketOverlayEnabled
                ? (dummyOverlayEnabled ? "Both" : "Bracket only")
                : (dummyOverlayEnabled ? "Dummy only" : "Hidden");
            return overlayTrackingLive ? selection : selection + " - waiting for right controller tracking";
        }
    }

    // Use the same XR grip/device pose as the physical navigation path.
    static bool TryGripPose(UnityEngine.XR.InputDevice device, out Pose pose)
    {
        pose = Pose.identity;
        const InputTrackingState required = InputTrackingState.Position | InputTrackingState.Rotation;
        if (!device.isValid ||
            !device.TryGetFeatureValue(CommonUsages.isTracked, out bool trackedNow) || !trackedNow ||
            !device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) ||
            (state & required) != required ||
            !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position) ||
            !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation)) return false;
        pose = new Pose(position, rotation);
        return PhysicalCalibration.ValidPose(pose);
    }

    public void ToggleToolAlignmentFromPanel()
    {
        if (!xrMode || toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing) return;
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (!TryGripPose(right, out Pose rightPose) || !TryGripPose(left, out Pose leftPose))
        {
            status = "Fit tool requires both controllers to be tracked";
            return;
        }
        if (toolPreview == null)
        {
            toolPreview = gameObject.AddComponent<ToolAlignmentPreview>();
            toolPreview.Initialize(transform);
        }

        // A saved visual fit is only an editable starting guess. It never becomes physical calibration.
        if (!toolFit.HasConfirmedFit && !toolFit.HasUnconfirmedCandidate &&
            TryLoadToolAlignmentCandidate(Application.persistentDataPath, out Pose priorCandidate))
            toolFit.SeedFromUnconfirmedCandidate(priorCandidate);

        if (toolFit.HasConfirmedFit) toolFit.Recheck(rightPose, leftPose);
        else toolFit.BeginFit(rightPose, leftPose);
        ResetControllerDisplay();
        overlayRightPose = rightPose;
        overlayTrackingLive = true;
        fitSaveStatus = "";
        hasPatientTip = false;
        patientRoot.gameObject.SetActive(false);
        ApplyToolOverlayState();
        navigation.ShowToolAlignment(toolFit.CurrentPhase, toolFit.Status, toolFit.CurrentFineMode);
    }

    void CloseToolAlignment()
    {
        toolFit.Close();
        ApplyToolOverlayState();
        navigation.ShowToolAlignment(toolFit.CurrentPhase, "", toolFit.CurrentFineMode);
        patientRoot.gameObject.SetActive(placed && (!expiredFileAlignment || IsEditingManikinAlignment));
        status = toolFit.Status;
        ReturnFromManikinProbeFit();
    }

    static bool ReadButton(UnityEngine.XR.InputDevice controller, InputFeatureUsage<bool> button) =>
        controller.TryGetFeatureValue(button, out bool down) && down;

    // Button edges are sampled in all phases; pressing X outside a fit cannot confirm a new fit.
    bool ReadToolAlignmentControls()
    {
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        bool click = ReadButton(left, CommonUsages.primary2DAxisClick);
        bool confirm = ReadButton(left, CommonUsages.primaryButton);
        bool cancel = ReadButton(left, CommonUsages.secondaryButton);
        bool outline = ReadButton(left, CommonUsages.gripButton);
        bool start = click && !previousFitClick, accept = confirm && !previousFitConfirm;
        bool exit = cancel && !previousFitCancel, guide = outline && !previousFitOutline;
        previousFitClick = click; previousFitConfirm = confirm;
        previousFitCancel = cancel; previousFitOutline = outline;
        if (start)
        {
            if (toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing) toolFit.ToggleFineMode();
            else ToggleToolAlignmentFromPanel(); // The entry press is consumed; it does not also change mode.
        }
        if (!FittingTool) return false;
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        questPointer.Suspend(ReadButton(right, CommonUsages.triggerButton));
        // Reconcile normal-mode shortcut latches so a held button cannot trigger on exit.
        previousInternal = confirm; previousWindow = outline;
        previousModel = ReadButton(right, CommonUsages.primaryButton);
        previousReset = ReadButton(right, CommonUsages.secondaryButton);
        previousPhysical = cancel && outline; previousReload = cancel && previousReset;
        if (exit)
        {
            CloseToolAlignment();
            return true;
        }
        bool haveRight = TryGripPose(right, out Pose rightPose);
        bool haveLeft = TryGripPose(left, out Pose leftPose);
        bool clutch = ReadButton(left, CommonUsages.triggerButton);
        toolFit.Update(rightPose, haveRight, leftPose, haveLeft, clutch);
        if (guide) toolFit.ToggleOutline();
        if (!start && haveRight && haveLeft && !clutch && toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing)
        {
            left.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 leftStick);
            right.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 rightStick);
            toolFit.ApplyFineControls(leftStick, rightStick, Time.unscaledDeltaTime);
        }
        ToolAlignmentFit.Phase phaseBeforeConfirm = toolFit.CurrentPhase;
        if (accept && HandleToolFitConfirmEdge(true, haveRight, haveLeft) &&
            phaseBeforeConfirm == ToolAlignmentFit.Phase.Editing &&
            toolFit.CurrentPhase == ToolAlignmentFit.Phase.Confirmed)
        {
            ToolFitWasConfirmed();
            try
            {
                SaveToolAlignmentCandidate(Application.persistentDataPath, toolFit.TrackerToTip);
                fitSaveStatus = "Candidate saved. Check the tip against a known point.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is NotSupportedException || error is ArgumentException)
            {
                fitSaveStatus = "Held in this session only. Recheck and confirm to retry saving.";
                Debug.LogWarning("Could not save visual tool fit: " + error.Message);
            }
        }
        UpdateToolOverlayTracking(rightPose, haveRight);
        string message = haveRight && toolFit.CurrentPhase == ToolAlignmentFit.Phase.Confirmed
                         ? fitSaveStatus : toolFit.Status;
        navigation.ShowToolAlignment(toolFit.CurrentPhase, message, toolFit.CurrentFineMode);
        return true;
    }

    void RefreshToolBeforeRender()
    {
        if (toolPreview == null || (!FittingTool && !toolFit.HasConfirmedFit)) return;
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool haveRight = TryGripPose(right, out Pose rightPose);
        if (FittingTool && toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing)
        {
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            bool haveLeft = TryGripPose(left, out Pose leftPose);
            bool clutch = ReadButton(left, CommonUsages.triggerButton);
            // Update is baseline-relative, so Update and this late matched-pose sample are idempotent.
            toolFit.Update(rightPose, haveRight, leftPose, haveLeft, clutch);
        }
        // Calibration and landmark acquisition always use the current measured grip.
        // During navigation reuse the same sample as the camera, once per frame.
        if (!FittingTool && !IsEditingManikinAlignment)
        {
            haveRight &= displayFrame == Time.frameCount && displayAvailable;
            rightPose = displayGrip;
        }
        UpdateToolOverlayTracking(rightPose, haveRight);
    }

    // Shared by the XR before-render sampler and deterministic validation pose injection.
    public void UpdateToolOverlayTracking(Pose rightControllerPose, bool rightTracked)
    {
        if (toolPreview == null) return;
        if (!FittingTool && !toolFit.HasConfirmedFit)
        {
            overlayTrackingLive = false;
            ApplyToolOverlayState();
            return;
        }

        overlayTrackingLive = rightTracked && PhysicalCalibration.ValidPose(rightControllerPose);
        if (overlayTrackingLive)
            overlayRightPose = new Pose(rightControllerPose.position, rightControllerPose.rotation.normalized);
        ApplyToolOverlayState();
    }

    void ApplyToolOverlayState()
    {
        if (toolPreview == null) return;
        bool phaseActive = FittingTool || toolFit.HasConfirmedFit;
        // A recheck temporarily shows the whole assembly and keeps the operator's display choice.
        bool editing = toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing;
        bool bracketVisible = editing || bracketOverlayEnabled;
        bool dummyVisible = editing || dummyOverlayEnabled;
        toolPreview.SetMountVisible(bracketVisible);
        toolPreview.SetDummyVisible(dummyVisible);
        toolPreview.SetOutlineVisible(toolFit.OutlineVisible && dummyVisible);
        bool show = phaseActive && overlayTrackingLive && (bracketVisible || dummyVisible);
        if (show) toolPreview.SetWorldPose(toolFit.TipWorld(overlayRightPose));
        toolPreview.SetVisible(show);
    }

    public void SetBracketOverlayEnabled(bool enabled)
    {
        if (!toolFit.HasConfirmedFit || toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing) return;
        bracketOverlayEnabled = enabled;
        ApplyToolOverlayState();
    }

    public void SetDummyOverlayEnabled(bool enabled)
    {
        if (!toolFit.HasConfirmedFit || toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing) return;
        dummyOverlayEnabled = enabled;
        ApplyToolOverlayState();
    }

    public void ToggleBracketOverlay() => SetBracketOverlayEnabled(!bracketOverlayEnabled);
    public void ToggleDummyOverlay() => SetDummyOverlayEnabled(!dummyOverlayEnabled);

    // A fresh X action while the fit is locked cycles the display only. It never changes the fit.
    public void ToggleToolOverlayVisibility()
    {
        if (!toolFit.HasConfirmedFit || toolFit.CurrentPhase != ToolAlignmentFit.Phase.Confirmed) return;
        if (bracketOverlayEnabled && dummyOverlayEnabled)
        {
            bracketOverlayEnabled = true;
            dummyOverlayEnabled = false;
        }
        else if (bracketOverlayEnabled)
        {
            bracketOverlayEnabled = false;
            dummyOverlayEnabled = true;
        }
        else if (dummyOverlayEnabled)
        {
            bracketOverlayEnabled = false;
            dummyOverlayEnabled = false;
        }
        else
        {
            bracketOverlayEnabled = dummyOverlayEnabled = true;
        }
        ApplyToolOverlayState();
    }

    // Production calls this only on a fresh left-X edge. Saving and registration effects stay outside.
    public bool HandleToolFitConfirmEdge(bool freshPress, bool rightTracked, bool leftTracked)
    {
        if (!freshPress || !FittingTool) return false;
        if (toolFit.CurrentPhase == ToolAlignmentFit.Phase.Confirmed)
        {
            ToggleToolOverlayVisibility();
            return true;
        }
        return toolFit.CurrentPhase == ToolAlignmentFit.Phase.Editing &&
               toolFit.Confirm(rightTracked, leftTracked);
    }

    [Serializable]
    sealed class ToolFitCandidate
    {
        public int schemaVersion = 1;
        public string recordType = "visual-tool-fit", units = "metres";
        public string trackerFrame = "XRNode.RightHand devicePosition and deviceRotation (grip pose)";
        public string tipFrame = "Unity local +Z shaft forward, +Y nominal camera up; tip pose expressed in right tracker frame";
        public string provenance = "Operator visual fit of printed bracket and dummy in passthrough; independent physical verification pending";
        public string confirmedUtc;
        public CalibrationPose trackerToTip;
    }

    public static bool TryLoadToolAlignmentCandidate(string directory, out Pose trackerToTip)
    {
        trackerToTip = Pose.identity;
        if (string.IsNullOrWhiteSpace(directory)) return false;
        string path;
        try { path = Path.Combine(directory, "tool-alignment.json"); }
        catch (ArgumentException) { return false; }
        if (!File.Exists(path)) return false;
        try
        {
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > 16 * 1024) return false;
            var candidate = JsonUtility.FromJson<ToolFitCandidate>(File.ReadAllText(path));
            if (candidate == null || candidate.schemaVersion != 1 ||
                candidate.recordType != "visual-tool-fit" || candidate.units != "metres" ||
                candidate.trackerFrame != "XRNode.RightHand devicePosition and deviceRotation (grip pose)" ||
                candidate.tipFrame != "Unity local +Z shaft forward, +Y nominal camera up; tip pose expressed in right tracker frame" ||
                string.IsNullOrWhiteSpace(candidate.provenance) || candidate.trackerToTip == null ||
                candidate.trackerToTip.position == null || candidate.trackerToTip.position.Length != 3 ||
                candidate.trackerToTip.rotationXyzw == null || candidate.trackerToTip.rotationXyzw.Length != 4)
                return false;

            var position = candidate.trackerToTip.position;
            var rotation = candidate.trackerToTip.rotationXyzw;
            var pose = new Pose(new Vector3(position[0], position[1], position[2]),
                new Quaternion(rotation[0], rotation[1], rotation[2], rotation[3]));
            if (!PhysicalCalibration.ValidPose(pose)) return false;
            trackerToTip = new Pose(pose.position, pose.rotation.normalized);
            return true;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                      error is NotSupportedException || error is ArgumentException ||
                                      error is System.Security.SecurityException)
        {
            return false;
        }
    }

    public static void SaveToolAlignmentCandidate(string directory, Pose trackerToTip)
    {
        if (!PhysicalCalibration.ValidPose(trackerToTip)) throw new ArgumentException("Invalid controller-to-tip pose.");
        string path = Path.Combine(directory, "tool-alignment.json");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var p = trackerToTip.position;
        var q = trackerToTip.rotation;
        var candidate = new ToolFitCandidate {
            confirmedUtc = DateTime.UtcNow.ToString("O"),
            trackerToTip = new CalibrationPose {
                position = new[] { p.x, p.y, p.z }, rotationXyzw = new[] { q.x, q.y, q.z, q.w }
            }
        };
        try
        {
            File.WriteAllText(temp, JsonUtility.ToJson(candidate, true));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
