using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// Run from the menu or Unity -executeMethod EndoscopePhysicalValidation.RunAll.
public static class EndoscopePhysicalValidation
{
    [MenuItem("Endoscope/Validate physical workflow")]
    public static void RunAll()
    {
        ValidateTransforms();
        ValidateCalibration();
        ValidateSimulationInput();
        ValidateViews();
        ValidateTracking();
        ScopePoseFilterValidation.Run();
        ValidateTopology();
        Debug.Log("Physical workflow validation passed: transforms, calibration, independent views, observed pose, tracking loss, registration invalidation, and mesh topology.");
    }

    static void ValidateSimulationInput()
    {
        var geometry = new PatientGeometry(Resources.Load<TextAsset>("P002").bytes);
        var motion = new ScopeMotion(geometry);
        Vector3 tip = motion.Tip;
        Quaternion orientation = motion.Rotation;
        Assert(!motion.Input(new Vector2(float.NaN,1),false,.1f), "Non-finite stick must be rejected");
        Assert(!motion.Input(Vector2.up,false,float.PositiveInfinity), "Non-finite frame time must be rejected");
        Assert(!motion.Request(new Vector3(float.NaN,0,0),Quaternion.identity), "Non-finite destination must be rejected");
        Assert(!motion.Request(Vector3.zero,new Quaternion(0,0,0,0)), "Zero-length orientation must be rejected");
        Near(motion.Tip,tip,"Rejected input must preserve tip position");
        RotationNear(motion.Rotation,orientation,"Rejected input must preserve orientation");
        Assert(motion.Input(Vector2.zero,false,.1f), "Neutral stick is a valid no-op");
        Assert(motion.Input(Vector2.up,false,.1f), "Valid insertion still works after invalid inputs");
    }

    static PhysicalCalibration Example(bool synthetic = false)
    {
        return PhysicalCalibration.Parse("{\"schemaVersion\":1,\"units\":\"metres\",\"synthetic\":" +
            (synthetic ? "true" : "false") + ",\"patientToWorld\":{\"position\":[1,2,3],\"rotationXyzw\":[0,0,0,1]}," +
            "\"trackerToTip\":{\"position\":[0.01,0.02,0.03],\"rotationXyzw\":[0,0,0,1]}," +
            "\"scope\":{\"shaftLengthM\":0.014,\"radiusM\":0.0008,\"cameraOffsetM\":0.0005,\"horizontalFovDeg\":78}," +
            "\"provenance\":\"Software test fixture only; not a real calibration\"}");
    }

    static void ValidateTransforms()
    {
        var calibration = Example();
        calibration.patientToWorld.rotationXyzw = new[] { 0f, Mathf.Sin(Mathf.PI/4), 0f, Mathf.Cos(Mathf.PI/4) };
        calibration.trackerToTip.rotationXyzw = new[] { Mathf.Sin(Mathf.PI/8), 0f, 0f, Mathf.Cos(Mathf.PI/8) };
        var tracker = new Pose(new Vector3(-.2f,.4f,.8f), Quaternion.Euler(10,30,-20));
        var worldTip = calibration.WorldTip(tracker);
        Near(worldTip.position, tracker.position + tracker.rotation * new Vector3(.01f,.02f,.03f), "Tracker offset rotates with controller");
        RotationNear(worldTip.rotation, tracker.rotation * Quaternion.AngleAxis(45,Vector3.right), "Tip orientation composition");
        var local = calibration.PatientTip(worldTip);
        Near(calibration.PatientPose.position + calibration.PatientPose.rotation * local.position, worldTip.position, "Patient/world position round trip");
        RotationNear(calibration.PatientPose.rotation * local.rotation, worldTip.rotation, "Patient/world rotation round trip");
        Near(calibration.CameraPose(worldTip).position, worldTip.position + worldTip.rotation * Vector3.forward * .0005f, "Camera offset is positive tip forward");
    }

    static void ValidateCalibration()
    {
        var valid = Example();
        valid.Validate();
        ExpectInvalid(() => PhysicalCalibration.Parse("{}"), "Missing calibration fields");
        string json = JsonUtility.ToJson(valid);
        ExpectInvalid(() => PhysicalCalibration.Parse(json.Replace("\"synthetic\":false,", "")), "Missing explicit synthetic marker");
        ExpectInvalid(() => PhysicalCalibration.Parse(json.Replace("metres", "millimetres")), "Wrong units");
        ExpectInvalid(() => PhysicalCalibration.Parse(json.Replace("\"synthetic\":false", "\"extension\":{\"synthetic\":true}")), "Nested synthetic marker must not count as top-level presence");
        ExpectInvalid(() => PhysicalCalibration.Parse(json.Replace("\"synthetic\":false", "\"synthetic\":\"false\"")), "Boolean string is not a boolean");
        ExpectInvalid(() => PhysicalCalibration.Parse(json.Replace("\"synthetic\":false", "\"synthetic\":false,\"synthetic\":true")), "Duplicate marker must be rejected");
        ExpectInvalid(() => PhysicalCalibration.Parse(json.Replace("\"schemaVersion\":1", "\"schemaVersion\":2")), "Unsupported schema");
        valid.trackerToTip.rotationXyzw = new[] { 0f, 0f, 0f, 2f };
        ExpectInvalid(valid.Validate, "Nonunit quaternion");
        valid = Example();
        valid.patientToWorld.position[0] = float.NaN;
        ExpectInvalid(valid.Validate, "Nonfinite position");
        valid = Example();
        valid.scope.radiusM = -.1f;
        ExpectInvalid(valid.Validate, "Negative radius");
        valid = Example();
        valid.scope.horizontalFovDeg = 180;
        ExpectInvalid(valid.Validate, "Invalid field of view");
    }

    static void ValidateViews()
    {
        var views = new EndoscopeViewState();
        Assert(views.AnatomyWindow && !views.InternalSeeThrough, "Default views");
        views.ToggleInternal();
        Assert(views.AnatomyWindow && views.InternalSeeThrough, "Internal toggle must preserve anatomy window");
        views.ToggleWindow();
        Assert(!views.AnatomyWindow && views.InternalSeeThrough, "Window toggle must preserve internal view");
        views.ToggleInternal();
        Assert(!views.AnatomyWindow && !views.InternalSeeThrough, "Internal toggle must not turn window on");
    }

    static void ValidateTracking()
    {
        var state = new TrackedScopeState();
        Assert(!state.Active && !state.HasPose, "Physical mode must not autoactivate");
        ExpectInvalid(() => state.Activate(Example(true)), "Synthetic calibration cannot activate physical tracking");
        var calibration = Example();
        state.Activate(calibration);
        Assert(state.Active && !state.HasPose, "Activation must wait for a real pose");
        var first = new Pose(new Vector3(1,2,3), Quaternion.Euler(0,40,0));
        state.Observe(first, true);
        Near(state.WorldTip.position, calibration.WorldTip(first).position, "First tracked observation");
        var farOutside = new Pose(new Vector3(8,9,10), Quaternion.Euler(20,100,-10));
        state.Observe(farOutside, true);
        Near(state.WorldTip.position, calibration.WorldTip(farOutside).position, "Out-of-region physical pose must never freeze at last accepted pose");
        state.Observe(farOutside, false);
        Assert(!state.HasPose && state.Active, "Tracking loss hides the pose without inventing a replacement");
        state.Observe(first, true);
        Assert(state.HasPose, "Tracking reacquisition");
        state.InvalidateRegistration();
        state.Observe(first, true);
        Assert(!state.Active && !state.HasPose, "Tracking-origin changes require explicit re-registration");
        state.Activate(calibration);
        state.Observe(new Pose(new Vector3(float.NaN,0,0), Quaternion.identity), true);
        Assert(!state.HasPose, "Invalid reported pose is treated as lost tracking");
    }

    static void ValidateTopology()
    {
        // Closed cube surface exercises inside/outside semantics without any P002 simplification.
        Vector3[] v = { new Vector3(-1,-1,-1),new Vector3(1,-1,-1),new Vector3(1,1,-1),new Vector3(-1,1,-1),
            new Vector3(-1,-1,1),new Vector3(1,-1,1),new Vector3(1,1,1),new Vector3(-1,1,1) };
        int[] faces = {0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,3,7,6,3,6,2,0,4,7,0,7,3,1,2,6,1,6,5};
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(1); writer.Write(faces.Length/3);
            foreach (float f in new[] {-1f,-1f,-1f,1f,1f,1f}) writer.Write(f);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(faces.Length/3);
            foreach (int index in faces) { writer.Write(v[index].x); writer.Write(v[index].y); writer.Write(v[index].z); }
        }
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var wall = new PatientGeometry.SurfaceTree(reader);
        Assert(wall.ContainsPoint(Vector3.zero), "Closed surface contains center");
        Assert(!wall.ContainsPoint(new Vector3(3,0,0)), "Far outside is not an interior point even with large surface clearance");
        Assert(wall.IsClear(new Vector3(3,0,0),.1f), "Outside fixture must demonstrate why clearance alone is insufficient");
        Assert(!wall.IsClear(new Vector3(.99f,0,0),.02f), "Near-wall clearance");
        Assert(!PhysicalBoundary.IsWithinModeledRegion(new[] { wall }, new Pose(new Vector3(3,0,0),Quaternion.identity), Example().scope), "Boundary warning must classify outside topology");
        Assert(PhysicalBoundary.IsWithinModeledRegion(new[] { wall }, new Pose(Vector3.zero,Quaternion.identity), Example().scope), "Contained shaft classification");
        Assert(PhysicalBoundary.Evaluate(new[] { wall },new Pose(new Vector3(.9995f,0,0),Quaternion.identity),Example().scope) == PhysicalBoundaryStatus.NearModeledBoundary, "Near modeled surface with complete shaft coverage");
        var longScope = Example().scope;
        longScope.shaftLengthM = 3;
        Assert(PhysicalBoundary.Evaluate(new[] { wall },new Pose(Vector3.zero,Quaternion.identity),longScope) == PhysicalBoundaryStatus.OutsideModeledCoverage, "External shaft tail is unknown coverage rather than contact");
    }

    static void ExpectInvalid(Action action, string message)
    {
        bool rejected = false;
        try { action(); }
        catch (ArgumentException) { rejected = true; }
        catch (InvalidDataException) { rejected = true; }
        catch (InvalidOperationException) { rejected = true; }
        Assert(rejected, message);
    }

    static void Near(Vector3 actual, Vector3 expected, string message) => Assert(Vector3.Distance(actual,expected) < .000001f, message);
    static void RotationNear(Quaternion actual, Quaternion expected, string message) => Assert(Quaternion.Angle(actual,expected) < .02f, message);
    static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
