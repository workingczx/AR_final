using UnityEngine;
using UnityEngine.XR;

public sealed partial class EndoscopeDemo
{
    readonly ScopePoseFilter controllerFilter = new ScopePoseFilter();
    ScopePoseFilter.Mode controllerMode = ScopePoseFilter.Mode.OneEuro;
    bool predictController, displayAvailable, measuredDisplay;
    Pose sampledTip, displayGrip, displayWorldTip;
    PhysicalCalibration displayCalibration;
    int displayFrame = -1;
    double displayTime;

    public string ControllerFilterLabel => controllerMode == ScopePoseFilter.Mode.OneEuro ? "One Euro" : controllerMode.ToString();
    public bool PredictionAvailable => controllerMode != ScopePoseFilter.Mode.Raw;
    public bool PredictionEnabled => PredictionAvailable && predictController;

    public void CycleControllerFilter()
    {
        controllerMode = controllerMode == ScopePoseFilter.Mode.OneEuro ? ScopePoseFilter.Mode.Kalman :
            controllerMode == ScopePoseFilter.Mode.Kalman ? ScopePoseFilter.Mode.Raw : ScopePoseFilter.Mode.OneEuro;
        ResetControllerDisplay();
    }

    public void ToggleControllerPrediction()
    {
        if (!PredictionAvailable) return;
        predictController = !predictController;
    }

    void ResetControllerDisplay()
    {
        controllerFilter.Reset();
        displayAvailable = false;
        displayFrame = -1;
        displayCalibration = null;
    }

    void SampleControllerDisplay(Pose grip, bool live, PhysicalCalibration calibration)
    {
        if (displayCalibration != calibration) ResetControllerDisplay();
        displayCalibration = calibration;
        measuredDisplay = calibration != null;
        Pose offset = measuredDisplay ? calibration.trackerToTip.ToPose() : toolFit.TrackerToTip;
        sampledTip = live ? PhysicalCalibration.Compose(grip,offset) : Pose.identity;
        displayFrame = Time.frameCount;
        displayTime = Time.realtimeSinceStartupAsDouble;
        displayAvailable = controllerFilter.Sample(sampledTip,live,displayTime,controllerMode,
            PredictionEnabled,out displayWorldTip);
        if (!displayAvailable) return;
        displayGrip = controllerMode == ScopePoseFilter.Mode.Raw ? grip :
            ScopePoseFilter.GripForTip(displayWorldTip,offset);
    }

    void SampleFittedOverlay()
    {
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool live = TryGripPose(right,out Pose grip);
        SampleControllerDisplay(grip,live,null);
    }
}
