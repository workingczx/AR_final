using System;
using UnityEngine;

/// <summary>Physical CAD in a common, metre-scale tip frame (+Z distal).</summary>
public static class AlignmentToolMeshes
{
    // Midpoint between scope strap stations at tip-local z=-59 mm; fine turns pivot here.
    public static readonly Vector3 MountFitPivotTipLocal = new Vector3(0f, 0f, -.059f);

    public static Mesh CreateMountMesh() => Load("AlignmentMount", "Right controller mount");

    public static Mesh CreateDummyMesh() => Load("AlignmentDummy", "Dummy endoscope");

    static Mesh Load(string resource, string meshName)
    {
        var data = Resources.Load<TextAsset>(resource);
        if (data == null)
            throw new InvalidOperationException("Missing tool-alignment mesh resource: " + resource);
        return PatientGeometry.ReadDisplayMesh(data.bytes, meshName);
    }
}
