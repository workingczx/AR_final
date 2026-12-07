using System;
using UnityEditor;
using UnityEngine;

public static class ProbePivotValidation
{
    [MenuItem("Endoscope/Validate physical tip calibration")]
    public static void Verify()
    {
        var pivot = new ProbePivotCheck();
        var tip = new Vector3(.027f, -.014f, -.092f);
        var fixedPoint = new Vector3(.24f, .8f, .41f);
        var orientations = new[] { Vector3.zero, new Vector3(22, -18, 3), new Vector3(-24, 16, 28),
                                   new Vector3(12, 42, -17), new Vector3(-8, -32, 17) };
        foreach (var rotation in orientations)
        {
            var q = Quaternion.Euler(rotation);
            var heldOutOffset = pivot.Count == 4 ? new Vector3(.003f, 0, 0) : Vector3.zero;
            var pose = new Pose(fixedPoint + heldOutOffset - q * tip, q);
            if (!pivot.Record(pose, out string reason)) throw new Exception("Pivot fixture: " + reason);
        }
        if (!pivot.Checked || Vector3.Distance(pivot.TipLocal, tip) > .00001f ||
            Mathf.Abs(pivot.CheckMm - 3f) > .02f) throw new Exception("Fixed pivot fit or independent error incorrect");
        pivot.Undo();
        if (pivot.Checked || pivot.Count != 4) throw new Exception("Failed to undo a check");
        pivot.Clear();
        for (int i = 0; i < 4; i++)
        {
            var q = Quaternion.AngleAxis(i * 24f, Vector3.up);
            if (pivot.Record(new Pose(fixedPoint - q * tip, q), out _) != (i < 3))
                throw new Exception("Single-axis rotations do not identify the tip offset");
        }
        if (pivot.Count != 3) throw new Exception("Degenerate last sample should be repeatable");
        Debug.Log("Physical probe pivot validation passed, including a 3.0 mm held-out perturbation.");
    }
}
