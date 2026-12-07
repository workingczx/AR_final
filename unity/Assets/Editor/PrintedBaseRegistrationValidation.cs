using System;
using UnityEditor;
using UnityEngine;

public static class PrintedBaseRegistrationValidation
{
    [MenuItem("Endoscope/Validate printed-base landmark registration")]
    public static void Verify()
    {
        CheckCanonicalDatums();
        CheckProperFitAndHeldOutB4();
        CheckGuidedCaptureUndo();
        CheckDegeneracyNonfiniteAndReflection();
        Debug.Log("Printed-base landmark registration validation passed in the Editor.");
    }

    static void CheckCanonicalDatums()
    {
        Check(PrintedBaseLandmarks.LandmarkId(0) == "B1" && PrintedBaseLandmarks.LandmarkId(3) == "B4",
            "Canonical printed landmarks must be ordered B1 through B4.");
        Near(PrintedBaseLandmarks.AssemblyPositionMm(0), new Vector3(10, 10, 6.5f), 1e-5f, "B1 assembly mm");
        Near(PrintedBaseLandmarks.AssemblyPositionMm(1), new Vector3(190, 10, 6.5f), 1e-5f, "B2 assembly mm");
        Near(PrintedBaseLandmarks.AssemblyPositionMm(2), new Vector3(10, 210, 6.5f), 1e-5f, "B3 assembly mm");
        Near(PrintedBaseLandmarks.AssemblyPositionMm(3), new Vector3(190, 210, 35.5f), 1e-5f, "B4 assembly mm");
        Near(PrintedBaseLandmarks.PositionLocal(0),
            new Vector3(-.050582034f, -.031467436f, -.09992673f), 2e-7f, "B1 P002 local metres");
        Near(PrintedBaseLandmarks.PositionLocal(1),
            new Vector3(.10376669f, -.08601567f, -.025087165f), 2e-7f, "B2 P002 local metres");
        Near(PrintedBaseLandmarks.PositionLocal(2),
            new Vector3(-.15348119f, -.13248269f, .038665056f), 2e-7f, "B3 P002 local metres");
        Near(PrintedBaseLandmarks.PositionLocal(3),
            new Vector3(.00086754167f, -.16359539f, .13058606f), 2e-7f, "B4 P002 local metres");
        Check(PrintedBaseLandmarks.DataStatus.Contains("nominal") &&
              PrintedBaseLandmarks.DataStatus.Contains("physical"),
            "The datum provider must distinguish nominal CAD points from physical measurements.");
    }

    static void CheckProperFitAndHeldOutB4()
    {
        var session = new PrintedBaseRegistrationSession();
        Pose expected = new Pose(new Vector3(.21f, -.08f, .63f), Quaternion.Euler(23f, -37f, 11f));
        for (int i = 0; i < 3; i++)
        {
            Vector3 measurement = expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(i);
            Check(session.Record(measurement, out string reason), "Record " + PrintedBaseLandmarks.LandmarkId(i) + ": " + reason);
        }
        Check(session.Count == 3 && session.HasFit, "B3 must calculate the patient-to-world fit automatically.");
        Near(session.PatientToWorld.position, expected.position, .00002f, "Fitted patient origin");
        Near(session.PatientToWorld.rotation, expected.rotation, .02f, "Fitted patient rotation");
        Check(session.FitRmsMm < .02f, "Exact synthetic B1-B3 should have near-zero fit RMS.");
        Check(float.IsNaN(session.B4ErrorMm) && !session.HasB4Error,
            "The fit must not report a B4 error before B4 is measured.");

        Pose fittedBeforeB4 = session.PatientToWorld;
        Vector3 b4Measured = expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(3) + new Vector3(.0063f, 0, 0);
        Check(session.Record(b4Measured, out string b4Reason), "Record held-out B4: " + b4Reason);
        Check(session.Count == 4 && session.HasB4Error, "B4 should be stored separately after the fit.");
        Near(session.B4ErrorMm, 6.3f, .03f, "B4 held-out error in mm");
        Near(session.PatientToWorld.position, fittedBeforeB4.position, 1e-7f,
            "B4 must not change the fitted transform");
        Near(session.PatientToWorld.rotation, fittedBeforeB4.rotation, .001f,
            "B4 must not refit the rotation");
        Matrix4x4 fittedMatrix = Matrix4x4.TRS(session.PatientToWorld.position, session.PatientToWorld.rotation, Vector3.one);
        Check(PrintedBaseRegistrationMath.TryValidateProperRigidTransform(fittedMatrix, out _),
            "The fitted transform must be a proper rigid transform with determinant +1.");
    }

    static void CheckGuidedCaptureUndo()
    {
        var session = new PrintedBaseRegistrationSession();
        Check(session.Count == 0 && session.NextLandmarkId == "B1", "The first guided capture should request B1.");
        Pose expected = new Pose(new Vector3(-.1f, .2f, .4f), Quaternion.Euler(-12, 28, 7));
        Check(session.Record(expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(0), out _), "Capture B1");
        Check(session.Count == 1 && session.NextLandmarkId == "B2", "Capture order should advance to B2.");
        Check(session.Record(expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(1), out _), "Capture B2");
        Check(session.Count == 2 && session.NextLandmarkId == "B3", "Capture order should advance to B3.");
        session.Undo();
        Check(session.Count == 1 && session.NextLandmarkId == "B2" && !session.HasFit,
            "Undo should remove only the latest captured fit point.");
        Check(session.Record(expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(1), out _), "Recapture B2");
        Check(session.Record(expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(2), out _), "Capture B3");
        Check(session.HasFit && session.NextLandmarkId == "B4", "B3 should fit and make held-out B4 the next capture.");
        session.Undo();
        Check(session.Count == 2 && !session.HasFit && session.NextLandmarkId == "B3",
            "Undo after fit should remove B3 and invalidate the fit.");
        session.Reset();
        Check(session.Count == 0 && !session.HasFit && session.NextLandmarkId == "B1",
            "Reset should clear all measured points and derived state.");
    }

    static void CheckDegeneracyNonfiniteAndReflection()
    {
        var session = new PrintedBaseRegistrationSession();
        Check(!session.Record(new Vector3(float.NaN, 0, 0), out _) && session.Count == 0,
            "Nonfinite measurements must be rejected without advancing the capture sequence.");
        Pose expected = new Pose(new Vector3(.1f, .2f, .3f), Quaternion.identity);
        Check(session.Record(expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(0), out _), "Capture B1 for degenerate test");
        Check(session.Record(expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(1), out _), "Capture B2 for degenerate test");
        Vector3 b1 = expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(0);
        Vector3 b2 = expected.position + expected.rotation * PrintedBaseLandmarks.PositionLocal(1);
        Vector3 b3OnLine = b1 + (b2 - b1) * .5f;
        Check(!session.Record(b3OnLine, out string reason) && session.Count == 2 && !session.HasFit,
            "Collinear B1-B3 must be rejected without consuming the B3 slot: " + reason);

        Matrix4x4 reflection = Matrix4x4.Scale(new Vector3(-1, 1, 1));
        Check(!PrintedBaseRegistrationMath.TryValidateProperRigidTransform(reflection, out string reflectionReason) &&
              reflectionReason.Contains("reflection"),
            "A reflection matrix must be rejected rather than treated as a rigid pose.");
        Matrix4x4 nonfinite = Matrix4x4.identity;
        nonfinite.m01 = float.PositiveInfinity;
        Check(!PrintedBaseRegistrationMath.TryValidateProperRigidTransform(nonfinite, out _),
            "Nonfinite transform components must be rejected.");
    }

    static void Near(Vector3 actual, Vector3 expected, float tolerance, string label)
    {
        Check(Vector3.Distance(actual, expected) <= tolerance,
            label + " expected " + expected + " but got " + actual);
    }

    static void Near(Quaternion actual, Quaternion expected, float toleranceDegrees, string label)
    {
        Check(Quaternion.Angle(actual, expected) <= toleranceDegrees,
            label + " expected " + expected + " but got " + actual);
    }

    static void Near(float actual, float expected, float tolerance, string label)
    {
        Check(!float.IsNaN(actual) && Mathf.Abs(actual - expected) <= tolerance,
            label + " expected " + expected + " but got " + actual);
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
