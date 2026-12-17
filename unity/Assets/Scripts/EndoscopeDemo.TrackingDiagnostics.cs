using System.Globalization;
using UnityEngine;
using UnityEngine.XR;

public sealed partial class EndoscopeDemo
{
    double nextTrackingDiagnostic;

    // Sample the same grip-pose reader used by the physical alignment workflow.
    // Invalid poses have empty coordinates so a lost sample cannot look like an origin pose.
    void LateUpdate()
    {
        if (!xrMode || motion == null) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (now < nextTrackingDiagnostic) return;
        nextTrackingDiagnostic = now + .05;
        if (displayFrame == Time.frameCount)
        {
            // Paired diagnostics use the exact same timestamp and mount for both poses.
            string prefix = string.Format(CultureInfo.InvariantCulture,
                "AR_FILTER,{0:F6},{1},{2},{3},{4},{5},{6:F3},{7:F3}",
                displayTime,controllerMode,PredictionEnabled ? 1 : 0,measuredDisplay ? "probe" : "visual",
                displayAvailable ? 1 : 0,controllerFilter.Recovering ? 1 : 0,
                controllerFilter.AppliedLeadMm,controllerFilter.AppliedLeadDeg);
            Debug.Log(displayAvailable ? prefix + "," + DiagnosticPose(sampledTip) + "," +
                DiagnosticPose(displayWorldTip) : prefix);
        }

        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool valid = TryGripPose(right, out Pose grip);
        bool hasProbe = GetProbe(out Pose probe);
        string gripFields = valid ? DiagnosticPose(grip) : ",,,,,,";
        string tipFields = valid && hasProbe
            ? DiagnosticVector(grip.position + grip.rotation * probe.position) : ",,";
        string b4 = basePoints.HasB4Error
            ? basePoints.B4ErrorMm.ToString("F3", CultureInfo.InvariantCulture) : "";
        string pivot = probePivot.Checked
            ? probePivot.CheckMm.ToString("F3", CultureInfo.InvariantCulture) : "";

        Debug.Log(string.Format(CultureInfo.InvariantCulture,
            "AR_TRACK,{0:F3},{1},{2},{3},{4},{5},{6},{7},{8},{9}",
            now, valid ? 1 : 0, baseStep, toolFit.CurrentPhase,
            gripFields, tipFields, probePivot.Count, basePoints.Count, pivot, b4));
    }

    void LogTrackingCapture(Pose grip)
    {
        Debug.Log(string.Format(CultureInfo.InvariantCulture,
            "AR_CAPTURE,{0:F3},{1},{2},{3},{4}",
            Time.realtimeSinceStartupAsDouble, baseStep, probePivot.Count,
            basePoints.Count, DiagnosticPose(grip)));
    }

    static string DiagnosticVector(Vector3 value) => string.Format(CultureInfo.InvariantCulture,
        "{0:F6},{1:F6},{2:F6}", value.x, value.y, value.z);

    static string DiagnosticPose(Pose pose) => string.Format(CultureInfo.InvariantCulture,
        "{0},{1:F7},{2:F7},{3:F7},{4:F7}", DiagnosticVector(pose.position),
        pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w);
}
