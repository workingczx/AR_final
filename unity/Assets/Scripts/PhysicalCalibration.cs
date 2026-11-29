using System;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class ScopeDimensions
{
    public float shaftLengthM, radiusM, cameraOffsetM, horizontalFovDeg;

    public static ScopeDimensions SimulationDefaults() => new ScopeDimensions {
        shaftLengthM = .014f, radiusM = .0008f, cameraOffsetM = .0005f, horizontalFovDeg = 78
    };

    public void Validate()
    {
        if (!PhysicalCalibration.Finite(shaftLengthM) || shaftLengthM <= 0 ||
            !PhysicalCalibration.Finite(radiusM) || radiusM <= 0 || radiusM >= shaftLengthM ||
            !PhysicalCalibration.Finite(cameraOffsetM) || cameraOffsetM < 0 || cameraOffsetM > shaftLengthM ||
            !PhysicalCalibration.Finite(horizontalFovDeg) || horizontalFovDeg <= 0 || horizontalFovDeg >= 180)
            throw new InvalidDataException("Scope requires finite positive length/radius, radius < length, 0 <= camera offset <= length, and 0 < FOV < 180 degrees.");
    }
}

[Serializable]
public sealed class CalibrationPose
{
    public float[] position, rotationXyzw;

    public Pose ToPose()
    {
        if (position == null || position.Length != 3 || rotationXyzw == null || rotationXyzw.Length != 4)
            throw new InvalidDataException("Calibration poses require XYZ position and XYZW rotation arrays.");
        foreach (float value in position) if (!PhysicalCalibration.Finite(value)) throw new InvalidDataException("Nonfinite calibration position.");
        foreach (float value in rotationXyzw) if (!PhysicalCalibration.Finite(value)) throw new InvalidDataException("Nonfinite calibration rotation.");
        var rotation = new Quaternion(rotationXyzw[0],rotationXyzw[1],rotationXyzw[2],rotationXyzw[3]);
        if (!PhysicalCalibration.ValidRotation(rotation)) throw new InvalidDataException("Calibration rotation must be a unit quaternion (norm tolerance 0.001).");
        return new Pose(new Vector3(position[0],position[1],position[2]), rotation.normalized);
    }
}

[Serializable]
public sealed class PhysicalCalibration
{
    public int schemaVersion;
    public string units;
    public bool synthetic;
    public CalibrationPose patientToWorld, trackerToTip;
    public ScopeDimensions scope;
    public string provenance;

    public Pose PatientPose => patientToWorld.ToPose();

    public static PhysicalCalibration Load(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("Calibration file not found.", path);
        if (file.Length > 65536) throw new InvalidDataException("Calibration file exceeds 64 KiB.");
        return Parse(File.ReadAllText(path));
    }

    public static PhysicalCalibration Parse(string json)
    {
        var calibration = CalibrationJson.Read(json);
        calibration.Validate();
        return calibration;
    }
    public void Validate()
    {
        if (schemaVersion != 1 || units != "metres") throw new InvalidDataException("Expected calibration schemaVersion 1 and units metres.");
        if (patientToWorld == null || trackerToTip == null || scope == null || string.IsNullOrWhiteSpace(provenance))
            throw new InvalidDataException("Calibration requires both poses, scope dimensions, and provenance.");
        patientToWorld.ToPose();
        trackerToTip.ToPose();
        scope.Validate();
    }

    public Pose WorldTip(Pose trackerWorld) => Compose(trackerWorld, trackerToTip.ToPose());

    public Pose PatientTip(Pose worldTip)
    {
        Pose patient = PatientPose;
        var inverse = Quaternion.Inverse(patient.rotation);
        return new Pose(inverse * (worldTip.position - patient.position), inverse * worldTip.rotation);
    }

    public Pose CameraPose(Pose worldTip) => new Pose(
        worldTip.position + worldTip.rotation * Vector3.forward * scope.cameraOffsetM, worldTip.rotation);

    public static Pose Compose(Pose parent, Pose child) => new Pose(
        parent.position + parent.rotation * child.position, parent.rotation * child.rotation);

    public static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    public static bool ValidRotation(Quaternion rotation)
    {
        float norm = Mathf.Sqrt(rotation.x*rotation.x + rotation.y*rotation.y + rotation.z*rotation.z + rotation.w*rotation.w);
        return Finite(norm) && Mathf.Abs(norm-1) <= .001f;
    }
    public static bool ValidPose(Pose pose) => Finite(pose.position.x) && Finite(pose.position.y) && Finite(pose.position.z) && ValidRotation(pose.rotation);
}

public sealed class TrackedScopeState
{
    public PhysicalCalibration Calibration { get; private set; }
    public bool Active { get; private set; }
    public bool HasPose { get; private set; }
    public Pose WorldTip { get; private set; }

    public void Activate(PhysicalCalibration calibration)
    {
        calibration.Validate();
        if (calibration.synthetic) throw new InvalidOperationException("SIMULATION ONLY: synthetic calibration cannot activate physical tracking.");
        Calibration = calibration;
        Active = true;
        HasPose = false;
    }

    public void Observe(Pose trackerWorld, bool isTracked)
    {
        HasPose = Active && isTracked && PhysicalCalibration.ValidPose(trackerWorld);
        // Observations are never passed to the simulation's collision-rejecting motion integrator.
        if (HasPose)
        {
            trackerWorld.rotation = trackerWorld.rotation.normalized;
            WorldTip = Calibration.WorldTip(trackerWorld);
        }
    }

    public void InvalidateRegistration() { Active = false; HasPose = false; }
}

public sealed class EndoscopeViewState
{
    public bool AnatomyWindow { get; private set; } = true;
    public bool InternalSeeThrough { get; private set; }
    public void ToggleWindow() => AnatomyWindow = !AnatomyWindow;
    public void ToggleInternal() => InternalSeeThrough = !InternalSeeThrough;
}

public enum PhysicalBoundaryStatus { WithinModeledRegion, NearModeledBoundary, OutsideModeledCoverage }

public static class PhysicalBoundary
{
    public static bool IsWithinModeledRegion(PatientGeometry.SurfaceTree[] walls, Pose patientTip, ScopeDimensions scope) =>
        Evaluate(walls,patientTip,scope) == PhysicalBoundaryStatus.WithinModeledRegion;

    public static PhysicalBoundaryStatus Evaluate(PatientGeometry.SurfaceTree[] walls, Pose patientTip, ScopeDimensions scope)
    {
        if (!PhysicalCalibration.ValidPose(patientTip)) return PhysicalBoundaryStatus.OutsideModeledCoverage;
        // Samples plus a half-spacing clearance bound cover the complete cylindrical shaft.
        // An external shaft segment is unknown coverage, not evidence of tissue contact.
        int steps = Mathf.Clamp(Mathf.CeilToInt(scope.shaftLengthM / .0005f),1,2048);
        float clearance = scope.radiusM + .00005f + scope.shaftLengthM/(2*steps);
        Vector3 backward = patientTip.rotation * Vector3.back * scope.shaftLengthM;
        bool nearBoundary = false;
        for (int i = 0; i <= steps; i++)
        {
            Vector3 point = patientTip.position + backward * ((float)i/steps);
            foreach (var wall in walls)
            {
                if (!wall.ContainsPoint(point)) return PhysicalBoundaryStatus.OutsideModeledCoverage;
                if (!wall.IsClear(point,clearance)) nearBoundary = true;
            }
        }
        return nearBoundary ? PhysicalBoundaryStatus.NearModeledBoundary : PhysicalBoundaryStatus.WithinModeledRegion;
    }
}
