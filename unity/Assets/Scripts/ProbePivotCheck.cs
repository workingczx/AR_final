using System.Collections.Generic;
using UnityEngine;

/// <summary>Controller-to-tip translation from four rotations about one fixed physical point.</summary>
public sealed class ProbePivotCheck
{
    const int FitSamples = 4;
    readonly List<Pose> samples = new List<Pose>(FitSamples + 1);
    Vector3 fixedPoint;
    public int Count => samples.Count;
    public bool Checked => Count == FitSamples + 1;
    public Vector3 TipLocal { get; private set; }
    public float CheckMm { get; private set; }

    public void Clear()
    {
        samples.Clear();
        fixedPoint = TipLocal = Vector3.zero;
        CheckMm = 0;
    }

    public void Undo()
    {
        if (Count == 0) return;
        samples.RemoveAt(Count - 1);
        CheckMm = 0;
    }

    public bool Record(Pose grip, out string reason)
    {
        reason = "";
        if (!PhysicalCalibration.ValidPose(grip) || Checked)
        {
            reason = "A live tracked grip and an open capture step are required.";
            return false;
        }
        foreach (var earlier in samples)
            if (Quaternion.Angle(earlier.rotation, grip.rotation) < 12f)
            {
                reason = "Keep the tip seated and tilt the shaft to a different angle (at least 12 degrees).";
                return false;
            }
        if (Count == FitSamples)
        {
            CheckMm = 1000f * Vector3.Distance(fixedPoint, grip.position + grip.rotation * TipLocal);
            samples.Add(grip);
            return true;
        }
        samples.Add(grip);
        if (Count == FitSamples && !Fit())
        {
            samples.RemoveAt(Count - 1);
            reason = "These tilts cannot determine the tip. Tilt around a second axis and record again.";
            return false;
        }
        return true;
    }

    bool Fit()
    {
        // R_i * tip + t_i = pivot. Subtract the sample mean to eliminate the unknown pivot.
        var mean = new Vector3[3];
        Vector3 center = Vector3.zero;
        foreach (var p in samples)
        {
            mean[0] += p.rotation * Vector3.right / Count;
            mean[1] += p.rotation * Vector3.up / Count;
            mean[2] += p.rotation * Vector3.forward / Count;
            center += p.position / Count;
        }
        Vector3 r0 = Vector3.zero, r1 = Vector3.zero, r2 = Vector3.zero, rhs = Vector3.zero;
        foreach (var p in samples)
        {
            Vector3 x = p.rotation * Vector3.right - mean[0];
            Vector3 y = p.rotation * Vector3.up - mean[1];
            Vector3 z = p.rotation * Vector3.forward - mean[2];
            Vector3 dt = center - p.position;
            r0 += new Vector3(Vector3.Dot(x,x), Vector3.Dot(x,y), Vector3.Dot(x,z));
            r1 += new Vector3(Vector3.Dot(y,x), Vector3.Dot(y,y), Vector3.Dot(y,z));
            r2 += new Vector3(Vector3.Dot(z,x), Vector3.Dot(z,y), Vector3.Dot(z,z));
            rhs += new Vector3(Vector3.Dot(x,dt), Vector3.Dot(y,dt), Vector3.Dot(z,dt));
        }
        float scale = (r0.x + r1.y + r2.z) / 3f;
        float det = Vector3.Dot(r0, Vector3.Cross(r1, r2));
        if (scale <= 0 || det <= .0001f * scale * scale * scale) return false;
        TipLocal = (rhs.x * Vector3.Cross(r1,r2) + rhs.y * Vector3.Cross(r2,r0) + rhs.z * Vector3.Cross(r0,r1)) / det;
        fixedPoint = center + mean[0] * TipLocal.x + mean[1] * TipLocal.y + mean[2] * TipLocal.z;
        return PhysicalCalibration.ValidPose(new Pose(TipLocal, Quaternion.identity));
    }
}
