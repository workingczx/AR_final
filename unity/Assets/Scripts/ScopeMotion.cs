using UnityEngine;

public sealed class ScopeMotion
{
    public const float ShaftLength = 0.014f;
    public const float Radius = 0.0008f;
    public const float CameraOffset = 0.0005f;
    public const float WindowRadius = 0.012f;
    const float SampleSpacing = 0.00025f;
    const float Margin = 0.00005f;
    readonly PatientGeometry.SurfaceTree[] walls;
    public ScopeDimensions Dimensions { get; }

    public Vector3 Tip { get; private set; }
    public Pose Proposed { get; private set; }
    public bool MotionAccepted { get; private set; }
    public int ProposalCount { get; private set; }
    public int BlockedMotionCount { get; private set; }
    public Quaternion Rotation { get; private set; } = Quaternion.identity;
    public Vector3 Forward => Rotation * Vector3.forward;
    public Vector3 Tail => Tip - Forward * Dimensions.shaftLengthM;
    public Vector3 CameraPosition => Tip + Forward * Dimensions.cameraOffsetM;

    public ScopeMotion(PatientGeometry geometry, ScopeDimensions dimensions = null)
    {
        // The exported P002 origin is the Python-certified interior seed of
        // both permitted-space meshes. An accepted continuous sweep cannot
        // leave either volume without crossing its surface.
        Dimensions = dimensions ?? ScopeDimensions.SimulationDefaults();
        Dimensions.Validate();
        walls = geometry.Walls;
        if (!Sweep(Tip, Rotation)) throw new System.InvalidOperationException("P002 entry clearance");
    }

    public bool CanKeepCurrentPose() => CanKeepPose(new Pose(Tip,Rotation));

    public bool CanKeepPose(Pose pose)
    {
        if (!PhysicalCalibration.ValidPose(pose)) return false;
        foreach (var wall in walls)
            if (!wall.ContainsPoint(pose.position)) return false;
        return SweepBetween(pose.position,pose.rotation,pose.position,pose.rotation);
    }

    public void Reset()
    {
        Tip = Vector3.zero;
        Rotation = Quaternion.identity;
    }

    public bool Request(Vector3 destination, Quaternion orientation)
    {
        // Invalid device samples must not corrupt the pose shared by both views.
        if (!PhysicalCalibration.ValidPose(new Pose(destination,orientation))) return false;
        Proposed = new Pose(destination,orientation);
        ProposalCount++;
        MotionAccepted = Sweep(destination, orientation);
        if (!MotionAccepted)
        {
            BlockedMotionCount++;
            return false;
        }
        Tip = destination;
        Rotation = orientation;
        return true;
    }

    public bool Input(Vector2 stick, bool aim, float seconds)
    {
        // Retain AR_final's right-controller mapping, speeds and deadzone.
        // The original Quest prototype also rejected non-finite input samples.
        if (!Finite(stick.x) || !Finite(stick.y) || !Finite(seconds) || seconds < 0) return false;
        float strength = Mathf.Clamp01((stick.magnitude - .15f) / .85f);
        if (strength == 0) return true;
        stick = stick.normalized * strength * Mathf.Clamp(seconds, 0, .1f);
        if (aim)
        {
            var yaw = Quaternion.AngleAxis(stick.x * 24, Vector3.up);
            var pitch = Quaternion.AngleAxis(-stick.y * 24, Vector3.right);
            return Request(Tip, Rotation * yaw * pitch);
        }
        return Request(Tip + Forward * (stick.y * .006f), Rotation);
    }

    // Show a conservative bound of capsule clearance in the exported model.
    // Accepted simulated poses and covered tracked poses are classified upstream.
    public static float ClearanceLowerBound(PatientGeometry.SurfaceTree[] walls, Pose pose, ScopeDimensions dimensions)
    {
        int samples = Mathf.Clamp(Mathf.CeilToInt(dimensions.shaftLengthM / .001f),1,256);
        float halfSpacing = dimensions.shaftLengthM / (samples * 2);
        Vector3 backward = pose.rotation * Vector3.back * dimensions.shaftLengthM;
        float low = 0, high = .025f;
        for (int search = 0; search < 9; search++)
        {
            float distance = (low + high) * .5f;
            bool clear = true;
            for (int i = 0; i <= samples && clear; i++)
            {
                Vector3 point = pose.position + backward * (i / (float)samples);
                foreach (var wall in walls)
                    if (!wall.IsClear(point,distance)) { clear = false; break; }
            }
            if (clear) low = distance;
            else high = distance;
        }
        return Mathf.Max(0,low - dimensions.radiusM - halfSpacing);
    }

    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    bool Sweep(Vector3 destination, Quaternion orientation) => SweepBetween(Tip,Rotation,destination,orientation);

    bool SweepBetween(Vector3 from, Quaternion initial, Vector3 destination, Quaternion orientation)
    {
        float arc = Quaternion.Angle(initial, orientation) * Mathf.Deg2Rad;
        float bound = Vector3.Distance(from, destination) + Dimensions.shaftLengthM * arc;
        int timeSteps = Mathf.Max(1, Mathf.CeilToInt(bound / SampleSpacing));
        int axisSteps = Mathf.CeilToInt(Dimensions.shaftLengthM / SampleSpacing);
        float threshold = Dimensions.radiusM + Margin + .5f * (bound / timeSteps + Dimensions.shaftLengthM / axisSteps);

        for (int t = 0; t <= timeSteps; t++)
        {
            float fraction = (float)t / timeSteps;
            var center = Vector3.Lerp(from,destination,fraction);
            var shaft = Quaternion.Slerp(initial,orientation,fraction) * Vector3.back * Dimensions.shaftLengthM;
            for (int i = 0; i <= axisSteps; i++)
            {
                var point = center + shaft * ((float)i / axisSteps);
                foreach (var wall in walls)
                    if (!wall.IsClear(point, threshold)) return false;
            }
        }
        return true;
    }
}
