using System;
using UnityEngine;

/// <summary>Rigid point fitting and guided state for the printed-base datums.</summary>
public static class PrintedBaseRegistrationMath
{
    // Numerical collinearity/orthogonality guards only; there is no physical acceptance threshold.
    const float MinimumNormalizedTriangleArea = 1e-6f;
    const float RigidMatrixTolerance = 1e-4f;

    /// <summary>
    /// Fits P002 model-local metres to Unity tracking-world metres from B1-B3.
    /// A proper rotation (determinant +1) is always required. B1-B3 are coplanar,
    /// so only the independent B4 residual can expose a mirrored out-of-plane fit.
    /// </summary>
    public static bool TryFitPatientToWorld(Vector3[] measuredWorldMetres, out Pose patientToWorld,
        out float[] fitResidualsMm, out string reason)
    {
        patientToWorld = Pose.identity;
        fitResidualsMm = null;
        if (measuredWorldMetres == null || measuredWorldMetres.Length != 3)
        {
            reason = "A fit requires exactly B1, B2 and B3.";
            return false;
        }

        Vector3[] source = { PrintedBaseLandmarks.PositionLocal(0), PrintedBaseLandmarks.PositionLocal(1), PrintedBaseLandmarks.PositionLocal(2) };
        Vector3[] target = (Vector3[])measuredWorldMetres.Clone();
        for (int i = 0; i < 3; i++)
        {
            if (!Finite(source[i]) || !Finite(target[i]))
            {
                reason = "Fit points must be finite.";
                return false;
            }
        }

        if (!TryPlaneFrame(source, out Vector3 sourceU, out Vector3 sourceV, out Vector3 sourceN, out string sourceError))
        {
            reason = "Nominal B1-B3 geometry is degenerate: " + sourceError;
            return false;
        }
        if (!TryPlaneFrame(target, out Vector3 targetU, out Vector3 targetV, out Vector3 targetN, out string targetError))
        {
            reason = "Measured B1-B3 geometry is degenerate: " + targetError;
            return false;
        }

        Vector3 sourceCenter = (source[0] + source[1] + source[2]) / 3f;
        Vector3 targetCenter = (target[0] + target[1] + target[2]) / 3f;
        if (!Finite(sourceCenter) || !Finite(targetCenter))
        {
            reason = "Point centroids overflowed the supported numeric range.";
            return false;
        }

        // Rank-2 orthogonal Procrustes fit in the source/target point planes.
        float cosTerm = 0f, sinTerm = 0f, covarianceScale = 0f;
        for (int i = 0; i < 3; i++)
        {
            Vector3 s = source[i] - sourceCenter, t = target[i] - targetCenter;
            float sx = Vector3.Dot(s, sourceU), sy = Vector3.Dot(s, sourceV);
            float tx = Vector3.Dot(t, targetU), ty = Vector3.Dot(t, targetV);
            cosTerm += sx * tx + sy * ty;
            sinTerm += sx * ty - sy * tx;
            covarianceScale += Mathf.Sqrt((sx*sx + sy*sy) * (tx*tx + ty*ty));
        }
        if (!PhysicalCalibration.Finite(cosTerm) || !PhysicalCalibration.Finite(sinTerm) ||
            !PhysicalCalibration.Finite(covarianceScale) || covarianceScale <= 0f ||
            Mathf.Sqrt(cosTerm*cosTerm + sinTerm*sinTerm) <= covarianceScale * 1e-8f)
        {
            reason = "Measured points do not define a stable in-plane rotation.";
            return false;
        }

        float angleDegrees = Mathf.Atan2(sinTerm, cosTerm) * Mathf.Rad2Deg;
        Quaternion sourceBasis = Quaternion.LookRotation(sourceN, sourceV);
        Quaternion targetBasis = Quaternion.LookRotation(targetN, targetV);
        Quaternion rotation = Normalize(targetBasis * Quaternion.AngleAxis(angleDegrees, Vector3.forward) * Quaternion.Inverse(sourceBasis));
        Vector3 translation = targetCenter - rotation * sourceCenter;
        if (!Finite(translation) || !PhysicalCalibration.ValidRotation(rotation))
        {
            reason = "Fitted transform contains a nonfinite or invalid rotation.";
            return false;
        }

        var fitted = new Pose(translation, rotation);
        if (!TryValidateProperRigidTransform(Matrix4x4.TRS(fitted.position, fitted.rotation, Vector3.one), out reason))
        {
            patientToWorld = Pose.identity;
            return false;
        }

        var residuals = new float[3];
        double squared = 0d;
        for (int i = 0; i < 3; i++)
        {
            Vector3 predicted = fitted.position + fitted.rotation * source[i];
            float residual = Vector3.Distance(predicted, target[i]) * 1000f;
            if (!PhysicalCalibration.Finite(residual))
            {
                reason = "Fit residual is nonfinite.";
                return false;
            }
            residuals[i] = residual;
            squared += (double)residual * residual;
        }

        patientToWorld = fitted;
        fitResidualsMm = residuals;
        reason = "Proper rigid B1-B3 fit computed; inspect B4 separately. No acceptance threshold is applied.";
        return true;
    }

    public static bool TryHeldOutErrorMillimetres(Pose patientToWorld, Vector3 nominalPatientLocalMetres,
        Vector3 measuredWorldMetres, out float errorMm)
    {
        errorMm = float.NaN;
        if (!PhysicalCalibration.ValidPose(patientToWorld) || !Finite(nominalPatientLocalMetres) || !Finite(measuredWorldMetres))
            return false;
        Vector3 predictedWorld = patientToWorld.position + patientToWorld.rotation * nominalPatientLocalMetres;
        float error = Vector3.Distance(predictedWorld, measuredWorldMetres) * 1000f;
        if (!PhysicalCalibration.Finite(error)) return false;
        errorMm = error;
        return true;
    }

    /// <summary>Rejects reflections, scale, shear, perspective, and nonfinite matrices.</summary>
    public static bool TryValidateProperRigidTransform(Matrix4x4 matrix, out string reason)
    {
        for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
                if (!PhysicalCalibration.Finite(matrix[row, column]))
                {
                    reason = "Rigid transform contains a nonfinite value.";
                    return false;
                }

        if (Mathf.Abs(matrix.m30) > RigidMatrixTolerance || Mathf.Abs(matrix.m31) > RigidMatrixTolerance ||
            Mathf.Abs(matrix.m32) > RigidMatrixTolerance || Mathf.Abs(matrix.m33 - 1f) > RigidMatrixTolerance)
        {
            reason = "Rigid transform has a non-affine homogeneous row.";
            return false;
        }

        Vector3 c0 = new Vector3(matrix.m00, matrix.m10, matrix.m20);
        Vector3 c1 = new Vector3(matrix.m01, matrix.m11, matrix.m21);
        Vector3 c2 = new Vector3(matrix.m02, matrix.m12, matrix.m22);
        if (Mathf.Abs(c0.sqrMagnitude - 1f) > RigidMatrixTolerance ||
            Mathf.Abs(c1.sqrMagnitude - 1f) > RigidMatrixTolerance ||
            Mathf.Abs(c2.sqrMagnitude - 1f) > RigidMatrixTolerance ||
            Mathf.Abs(Vector3.Dot(c0, c1)) > RigidMatrixTolerance ||
            Mathf.Abs(Vector3.Dot(c0, c2)) > RigidMatrixTolerance ||
            Mathf.Abs(Vector3.Dot(c1, c2)) > RigidMatrixTolerance)
        {
            reason = "Rigid transform contains scale or shear.";
            return false;
        }

        float determinant = Vector3.Dot(c0, Vector3.Cross(c1, c2));
        if (!PhysicalCalibration.Finite(determinant))
        {
            reason = "Rigid transform determinant is nonfinite.";
            return false;
        }
        if (determinant < 0f)
        {
            reason = "Rigid transform is a reflection (determinant < 0).";
            return false;
        }
        if (Mathf.Abs(determinant - 1f) > 3f * RigidMatrixTolerance)
        {
            reason = "Rigid transform determinant is not +1.";
            return false;
        }

        reason = "Proper rigid transform.";
        return true;
    }

    static bool TryPlaneFrame(Vector3[] points, out Vector3 u, out Vector3 v, out Vector3 normal, out string reason)
    {
        u = v = normal = Vector3.zero;
        Vector3 a = points[1] - points[0], b = points[2] - points[0];
        float maxEdgeSquared = Mathf.Max(a.sqrMagnitude, b.sqrMagnitude, (points[2] - points[1]).sqrMagnitude);
        Vector3 cross = Vector3.Cross(a, b);
        float area = cross.magnitude;
        if (!Finite(a) || !Finite(b) || !PhysicalCalibration.Finite(maxEdgeSquared) ||
            !Finite(cross) || !PhysicalCalibration.Finite(area) || maxEdgeSquared <= 0f ||
            area <= maxEdgeSquared * MinimumNormalizedTriangleArea)
        {
            reason = "points are collinear, coincident, or outside numeric range.";
            return false;
        }
        u = a.normalized;
        normal = cross / area;
        v = Vector3.Cross(normal, u).normalized;
        if (!Finite(u) || !Finite(v) || !Finite(normal) ||
            u.sqrMagnitude < .99f || v.sqrMagnitude < .99f || normal.sqrMagnitude < .99f)
        {
            u = v = normal = Vector3.zero;
            reason = "could not form a finite orthonormal point frame.";
            return false;
        }
        reason = "valid point frame.";
        return true;
    }

    static Quaternion Normalize(Quaternion q)
    {
        float norm = Mathf.Sqrt(q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w);
        return norm > 1e-8f && PhysicalCalibration.Finite(norm)
            ? new Quaternion(q.x/norm, q.y/norm, q.z/norm, q.w/norm)
            : Quaternion.identity;
    }

    static bool Finite(Vector3 p) => PhysicalCalibration.Finite(p.x) && PhysicalCalibration.Finite(p.y) && PhysicalCalibration.Finite(p.z);
}

/// <summary>
/// Guided capture state: B1-B3 fit PatientToWorld; B4 is measured afterward and never enters the fit.
/// Inputs and output pose translations are Unity tracking-world metres; fit and held-out errors are mm.
/// </summary>
public sealed class PrintedBaseRegistrationSession
{
    readonly Vector3[] measuredWorldMetres = new Vector3[4];
    int count;
    float[] fitResidualsMm;

    public int Count => count;
    public string NextLandmarkId => count < 4 ? PrintedBaseLandmarks.LandmarkId(count) : null;
    public bool HasFit { get; private set; }
    public bool HasB4Error => count == 4 && PhysicalCalibration.Finite(B4ErrorMm);
    public Pose PatientToWorld { get; private set; } = Pose.identity;
    public float FitRmsMm { get; private set; } = float.NaN;
    public float B4ErrorMm { get; private set; } = float.NaN;
    public Vector3[] CapturedWorldPoints => count == 4 ? (Vector3[])measuredWorldMetres.Clone() : null;
    public float[] FitResidualsMm => fitResidualsMm == null ? null : (float[])fitResidualsMm.Clone();

    /// <summary>Records the next landmark in order B1, B2, B3, then held-out B4.</summary>
    public bool Record(Vector3 worldMetres, out string reason)
    {
        if (!Finite(worldMetres))
        {
            reason = "Measured world point must be finite; capture was not advanced.";
            return false;
        }
        if (count >= 4)
        {
            reason = "B1-B4 are already recorded; undo before replacing a point.";
            return false;
        }

        if (count < 2)
        {
            measuredWorldMetres[count++] = worldMetres;
            reason = "Recorded " + PrintedBaseLandmarks.LandmarkId(count - 1) + "; next: " + NextLandmarkId + ".";
            return true;
        }

        if (count == 2)
        {
            var proposed = new[] { measuredWorldMetres[0], measuredWorldMetres[1], worldMetres };
            if (!PrintedBaseRegistrationMath.TryFitPatientToWorld(proposed, out Pose fit, out float[] residuals, out reason))
                return false; // Keep B3 as the next requested landmark so the operator can reposition and recapture.
            measuredWorldMetres[2] = worldMetres;
            count = 3;
            PatientToWorld = fit;
            fitResidualsMm = residuals;
            FitRmsMm = Rms(residuals);
            HasFit = true;
            reason = "Recorded B3 and computed the B1-B3 rigid fit. Next: measure held-out B4.";
            return true;
        }

        if (!HasFit || !PrintedBaseRegistrationMath.TryHeldOutErrorMillimetres(
                PatientToWorld, PrintedBaseLandmarks.PositionLocal(3), worldMetres, out float b4Error))
        {
            reason = "Could not calculate a finite held-out B4 error; fit was not changed.";
            return false;
        }
        measuredWorldMetres[3] = worldMetres;
        B4ErrorMm = b4Error;
        count = 4;
        reason = "Recorded held-out B4; error " + B4ErrorMm.ToString("F2") + " mm. No acceptance threshold is applied.";
        return true;
    }

    /// <summary>Undo B4 first; otherwise undo the last fit landmark and discard the derived fit.</summary>
    public void Undo()
    {
        if (count <= 0) return;
        count--;
        measuredWorldMetres[count] = Vector3.zero;
        if (count < 3) ClearFit();
        if (count < 4) B4ErrorMm = float.NaN;
    }

    public void Reset()
    {
        Array.Clear(measuredWorldMetres, 0, measuredWorldMetres.Length);
        count = 0;
        ClearFit();
        B4ErrorMm = float.NaN;
    }

    void ClearFit()
    {
        HasFit = false;
        PatientToWorld = Pose.identity;
        FitRmsMm = float.NaN;
        fitResidualsMm = null;
    }

    static float Rms(float[] residuals)
    {
        if (residuals == null || residuals.Length != 3) return float.NaN;
        double sum = 0d;
        for (int i = 0; i < residuals.Length; i++) sum += (double)residuals[i] * residuals[i];
        return (float)Math.Sqrt(sum / residuals.Length);
    }

    static bool Finite(Vector3 p) => PhysicalCalibration.Finite(p.x) && PhysicalCalibration.Finite(p.y) && PhysicalCalibration.Finite(p.z);
}
