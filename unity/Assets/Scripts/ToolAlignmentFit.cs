using UnityEngine;

/// <summary>
/// Session-only 6-DoF visual fit of the printed tool to the right XR controller.
/// This fit does not include patient registration and is not a physical measurement.
/// </summary>
public sealed class ToolAlignmentFit
{
    public enum Phase { Hidden, Editing, Confirmed }
    public enum FineMode { Move, Turn }

    const float TranslationSpeedMetresPerSecond = .008f;
    const float RotationSpeedDegreesPerSecond = 18f;
    const float StickDeadzone = .22f;
    const float MaxControlStepSeconds = .05f;

    // CAD-derived starting guess only; confirm only after a visual fit to the assembled mount.
    static readonly Pose CadSeed = new Pose(
        new Vector3(.036528f, .003867f, -.103765f),
        new Quaternion(.999721f, -.000264f, .013814f, -.019140f).normalized);

    Pose trackerToTip = CadSeed;
    Pose confirmedTrackerToTip = CadSeed;
    Pose candidateTrackerToTip = CadSeed;
    Pose clutchLeftInRightStart;
    Pose clutchTrackerToTipStart;
    Vector3 rotationPivotTipLocal = AlignmentToolMeshes.MountFitPivotTipLocal;
    bool hasConfirmedFit;
    bool hasCandidateSeed;
    bool rightTracked, leftTracked;
    bool visible;
    bool clutchActive, clutchNeedsRebase = true;
    bool outlineVisible = true;
    string status = "CAD starting guess only; not confirmed";

    public Phase CurrentPhase { get; private set; } = Phase.Hidden;
    public FineMode CurrentFineMode { get; private set; } = FineMode.Move;
    public bool IsVisible => visible && CurrentPhase != Phase.Hidden;
    public bool OutlineVisible => outlineVisible;
    public bool HasConfirmedFit => hasConfirmedFit;
    public bool HasUnconfirmedCandidate => hasCandidateSeed && !hasConfirmedFit;
    public Pose TrackerToTip => trackerToTip;
    public Vector3 RotationPivotTipLocal => rotationPivotTipLocal;
    public string Status => status;

    public void SetRotationPivotTipLocal(Vector3 pivotTipLocal)
    {
        if (!Finite(pivotTipLocal)) throw new System.ArgumentException("Rotation pivot must be finite.");
        rotationPivotTipLocal = pivotTipLocal;
    }

    /// <summary>Seeds an editable, unconfirmed candidate loaded from tool-alignment.json.</summary>
    public bool SeedFromUnconfirmedCandidate(Pose candidate)
    {
        if (CurrentPhase != Phase.Hidden || hasConfirmedFit || !Valid(candidate)) return false;
        candidateTrackerToTip = NormalizePose(candidate);
        trackerToTip = candidateTrackerToTip;
        hasCandidateSeed = true;
        status = "Prior visual fit loaded as an unconfirmed starting guess";
        return true;
    }

    public void BeginFit(Pose rightWorld, Pose leftWorld)
    {
        if (!Valid(rightWorld) || !Valid(leftWorld))
        {
            status = "Fit requires tracked right and left controllers";
            return;
        }

        trackerToTip = hasConfirmedFit ? confirmedTrackerToTip :
            (hasCandidateSeed ? candidateTrackerToTip : CadSeed);
        CurrentPhase = Phase.Editing;
        CurrentFineMode = FineMode.Move;
        rightTracked = leftTracked = visible = true;
        clutchActive = false;
        clutchNeedsRebase = true;
        status = hasCandidateSeed && !hasConfirmedFit
            ? "Prior visual fit loaded; check the physical mount and adjust if needed"
            : "Adjust the virtual tool; patient registration is separate";
    }

    public void Recheck(Pose rightWorld, Pose leftWorld)
    {
        if (!hasConfirmedFit)
        {
            BeginFit(rightWorld, leftWorld);
            return;
        }
        if (!Valid(rightWorld) || !Valid(leftWorld))
        {
            status = "Recheck requires tracked right and left controllers";
            return;
        }

        trackerToTip = confirmedTrackerToTip;
        CurrentPhase = Phase.Editing;
        CurrentFineMode = FineMode.Move;
        rightTracked = leftTracked = visible = true;
        clutchActive = false;
        clutchNeedsRebase = true;
        status = "Rechecking the prior visual fit; confirm again to replace it";
    }

    /// <summary>
    /// A held clutch applies the left controller's motion relative to the right controller.
    /// Rotation is about the configured mount pivot, so shared world motion cancels.
    /// </summary>
    public void Update(Pose rightWorld, bool rightIsTracked, Pose leftWorld, bool leftIsTracked, bool clutchHeld)
    {
        rightTracked = rightIsTracked && Valid(rightWorld);
        leftTracked = leftIsTracked && Valid(leftWorld);
        visible = CurrentPhase != Phase.Hidden && rightTracked;

        if (CurrentPhase == Phase.Hidden)
        {
            clutchActive = false;
            clutchNeedsRebase = true;
            return;
        }

        if (!rightTracked)
        {
            clutchActive = false;
            clutchNeedsRebase = true;
            status = "Right controller tracking lost; tool overlay hidden";
            return;
        }

        if (CurrentPhase == Phase.Confirmed)
        {
            clutchActive = false;
            status = "Visual fit locked for this session; recheck before reuse after a mount shift";
            return;
        }

        if (!leftTracked)
        {
            clutchActive = false;
            clutchNeedsRebase = true;
            status = "Left controller tracking lost; adjustment paused";
            return;
        }

        if (!clutchHeld)
        {
            clutchActive = false;
            clutchNeedsRebase = true;
            status = "Fit ready; hold left trigger to adjust";
            return;
        }

        Pose leftInRight = Relative(rightWorld, leftWorld);
        if (!clutchActive || clutchNeedsRebase)
        {
            clutchLeftInRightStart = leftInRight;
            clutchTrackerToTipStart = trackerToTip;
            clutchActive = true;
            clutchNeedsRebase = false;
            status = "Adjusting virtual tool; release trigger to hold offset";
            return;
        }

        Vector3 relativeTranslation = leftInRight.position - clutchLeftInRightStart.position;
        Quaternion relativeRotation = Normalize(leftInRight.rotation * Quaternion.Inverse(clutchLeftInRightStart.rotation));
        trackerToTip = ApplyParentMotionAroundPivot(
            clutchTrackerToTipStart, relativeTranslation, relativeRotation, rotationPivotTipLocal);
        status = "Adjusting virtual tool; release trigger to hold offset";
    }

    public bool Confirm(bool rightIsTracked, bool leftIsTracked)
    {
        if (CurrentPhase != Phase.Editing || !rightIsTracked || !leftIsTracked ||
            !rightTracked || !leftTracked || !visible)
        {
            status = "Cannot confirm while either controller is untracked";
            return false;
        }

        confirmedTrackerToTip = trackerToTip;
        hasConfirmedFit = true;
        hasCandidateSeed = true;
        candidateTrackerToTip = trackerToTip;
        CurrentPhase = Phase.Confirmed;
        visible = true;
        clutchActive = false;
        clutchNeedsRebase = true;
        status = "Visual tool fit confirmed for this session; patient registration is separate";
        return true;
    }

    /// <summary>Cancel editing and hide the preview, retaining the prior fit/candidate.</summary>
    public void Cancel()
    {
        trackerToTip = hasConfirmedFit ? confirmedTrackerToTip :
            (hasCandidateSeed ? candidateTrackerToTip : CadSeed);
        CurrentPhase = Phase.Hidden;
        visible = false;
        clutchActive = false;
        clutchNeedsRebase = true;
        status = hasConfirmedFit
            ? "Recheck cancelled; previous session fit retained"
            : (hasCandidateSeed ? "Fit cancelled; saved unconfirmed candidate retained" : "Unconfirmed fit cancelled");
    }

    /// <summary>Close a locked preview without deleting its session-only fit.</summary>
    public void Close()
    {
        if (CurrentPhase == Phase.Editing)
        {
            Cancel();
            return;
        }
        CurrentPhase = Phase.Hidden;
        visible = false;
        clutchActive = false;
        clutchNeedsRebase = true;
        status = hasConfirmedFit ? "Locked preview closed; session fit retained" : "Tool fit closed";
    }

    public void ToggleFineMode()
    {
        if (CurrentPhase != Phase.Editing) return;
        CurrentFineMode = CurrentFineMode == FineMode.Move ? FineMode.Turn : FineMode.Move;
        clutchActive = false;
        clutchNeedsRebase = true;
        status = CurrentFineMode == FineMode.Move
            ? "MOVE mode; left stick shifts side/up, right stick controls depth/roll"
            : "TURN mode; left stick pitches/yaws about mount center, right stick controls depth/roll";
    }

    /// <summary>
    /// Applies joystick fine controls. Left XY translates in MOVE or pitches/yaws in TURN;
    /// right Y always moves along the shaft and right X always rolls it.
    /// </summary>
    public bool ApplyFineControls(Vector2 leftStick, Vector2 rightStick, float deltaTime)
    {
        if (CurrentPhase != Phase.Editing || !Finite(leftStick.x) || !Finite(leftStick.y) ||
            !Finite(rightStick.x) || !Finite(rightStick.y) || !Finite(deltaTime) || deltaTime <= 0f)
            return false;

        float step = Mathf.Min(deltaTime, MaxControlStepSeconds);
        float lx = Deadzone(leftStick.x), ly = Deadzone(leftStick.y);
        float rx = Deadzone(rightStick.x), ry = Deadzone(rightStick.y);
        Vector3 translation;
        Vector3 rotation;
        if (CurrentFineMode == FineMode.Move)
        {
            translation = new Vector3(lx, ly, ry) * (TranslationSpeedMetresPerSecond * step);
            rotation = Vector3.forward * (RotationSpeedDegreesPerSecond * step * rx);
        }
        else
        {
            translation = Vector3.forward * (TranslationSpeedMetresPerSecond * step * ry);
            rotation = new Vector3(-ly, lx, rx) * (RotationSpeedDegreesPerSecond * step);
        }
        if (translation == Vector3.zero && rotation == Vector3.zero) return true;
        return NudgeTipLocal(translation, rotation);
    }

    /// <summary>Fine nudge; rotations preserve the configured mount pivot in controller space.</summary>
    public bool NudgeTipLocal(Vector3 translationMetres, Vector3 rotationDegrees)
    {
        if (CurrentPhase != Phase.Editing || !Finite(translationMetres) || !Finite(rotationDegrees))
            return false;

        Quaternion localDelta = Normalize(
            Quaternion.AngleAxis(rotationDegrees.x, Vector3.right) *
            Quaternion.AngleAxis(rotationDegrees.y, Vector3.up) *
            Quaternion.AngleAxis(rotationDegrees.z, Vector3.forward));
        Quaternion oldRotation = trackerToTip.rotation;
        Quaternion newRotation = Normalize(oldRotation * localDelta);
        Vector3 oldPivot = trackerToTip.position + oldRotation * rotationPivotTipLocal;
        Vector3 newPivot = oldPivot + oldRotation * translationMetres;
        trackerToTip = new Pose(newPivot - newRotation * rotationPivotTipLocal, newRotation);
        clutchActive = false;
        clutchNeedsRebase = true;
        status = "Tool offset nudged; confirm the visual fit";
        return true;
    }

    public void ToggleOutline() => outlineVisible = !outlineVisible;

    public Pose TipWorld(Pose rightWorld) => Compose(rightWorld, trackerToTip);

    static Pose ApplyParentMotionAroundPivot(Pose original, Vector3 parentTranslation,
        Quaternion parentRotation, Vector3 pivotTipLocal)
    {
        Quaternion oldRotation = Normalize(original.rotation);
        Quaternion newRotation = Normalize(parentRotation * oldRotation);
        Vector3 oldPivot = original.position + oldRotation * pivotTipLocal;
        Vector3 newPivot = oldPivot + parentTranslation;
        return new Pose(newPivot - newRotation * pivotTipLocal, newRotation);
    }

    static float Deadzone(float value) => Mathf.Abs(value) > StickDeadzone ? value : 0f;

    static Pose NormalizePose(Pose value) => new Pose(value.position, Normalize(value.rotation));

    static Pose Compose(Pose parent, Pose child) =>
        new Pose(parent.position + parent.rotation * child.position, Normalize(parent.rotation * child.rotation));

    static Pose Relative(Pose parent, Pose worldChild)
    {
        Quaternion inverse = Quaternion.Inverse(parent.rotation);
        return new Pose(inverse * (worldChild.position - parent.position),
            Normalize(inverse * worldChild.rotation));
    }

    static Quaternion Normalize(Quaternion value)
    {
        float norm = Mathf.Sqrt(value.x*value.x + value.y*value.y + value.z*value.z + value.w*value.w);
        return norm > 1e-8f ? new Quaternion(value.x/norm,value.y/norm,value.z/norm,value.w/norm) : Quaternion.identity;
    }

    static bool Valid(Pose pose) => PhysicalCalibration.ValidPose(pose);
    static bool Finite(Vector3 value) =>
        PhysicalCalibration.Finite(value.x) && PhysicalCalibration.Finite(value.y) && PhysicalCalibration.Finite(value.z);
    static bool Finite(float value) => PhysicalCalibration.Finite(value);
}
