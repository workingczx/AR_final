using System;
using UnityEngine;

/// <summary>
/// Nominal datums from the reviewed 2026-12-01 print package. Assembly positions
/// are in Assembly_LPS_RH_mm; PositionLocal is the same datum transformed into
/// the P002 model-local metre frame used by the Unity anatomy mesh.
/// These are CAD coordinates, not physical measurements or an accepted registration.
/// </summary>
public static class PrintedBaseLandmarks
{
    public const string CoordinateFrame = "P002 model-local metres";
    public const string AssemblyFrame = "Assembly_LPS_RH_mm";
    public const string SourceManifest = "print-preparation/2026-12-01-head-base/combined-handoff.json";
    public const string DataStatus = "nominal print CAD datums; assembly and physical registration remain unmeasured.";

    // Manifest transform rows for assembly_mm_to_p002_model_m, kept as doubles
    // and applied to points. This reflected/rotated matrix is never converted to a quaternion.
    static readonly double[,] AssemblyMillimetresToPatientLocal = {
        { 0.0008574929257125442, -0.0005144957554275264, -3.2368285245694684e-20, -0.05401200557466709 },
        { -0.00030304576336566316, -0.0005050762722761053, 0.0008081220356417686, -0.0286390084105684 },
        { 0.0004157753572051421, 0.0006929589286752370, 0.0005890150893739514, -0.11484266995841355 }
    };

    public static string LandmarkId(int index) => index switch {
        0 => "B1", 1 => "B2", 2 => "B3", 3 => "B4",
        _ => throw new ArgumentOutOfRangeException(nameof(index), "Expected landmark index 0 through 3.")
    };

    public static Vector3 AssemblyPositionMm(int index) => index switch {
        0 => new Vector3(10f, 10f, 6.5f),
        1 => new Vector3(190f, 10f, 6.5f),
        2 => new Vector3(10f, 210f, 6.5f),
        3 => new Vector3(190f, 210f, 35.5f),
        _ => throw new ArgumentOutOfRangeException(nameof(index), "Expected landmark index 0 through 3.")
    };

    public static Vector3 PositionLocal(int index) => AssemblyMillimetresToPatientLocalMetres(AssemblyPositionMm(index));

    /// <summary>Returns a new array ordered B1, B2, B3, B4 so callers cannot mutate the canonical data.</summary>
    public static Vector3[] PositionsLocal => new[] { PositionLocal(0), PositionLocal(1), PositionLocal(2), PositionLocal(3) };

    public static float FeatureRadiusMm(int index) => index == 3 ? 4f :
        (index >= 0 && index <= 2 ? 3f : throw new ArgumentOutOfRangeException(nameof(index)));

    public static Vector3 ApproachUnitAssembly(int index)
    {
        if (index < 0 || index > 3) throw new ArgumentOutOfRangeException(nameof(index));
        return new Vector3(0f, 0f, -1f);
    }

    public static Vector3 BaseCenterLocal => AssemblyMillimetresToPatientLocalMetres(new Vector3(97.5f, 117.5f, 4f));

    public static Vector3 AssemblyMillimetresToPatientLocalMetres(Vector3 assemblyMm)
    {
        if (!Finite(assemblyMm)) throw new ArgumentException("Assembly coordinate must be finite.", nameof(assemblyMm));
        double x = assemblyMm.x, y = assemblyMm.y, z = assemblyMm.z;
        return new Vector3(
            (float)(AssemblyMillimetresToPatientLocal[0,0]*x + AssemblyMillimetresToPatientLocal[0,1]*y + AssemblyMillimetresToPatientLocal[0,2]*z + AssemblyMillimetresToPatientLocal[0,3]),
            (float)(AssemblyMillimetresToPatientLocal[1,0]*x + AssemblyMillimetresToPatientLocal[1,1]*y + AssemblyMillimetresToPatientLocal[1,2]*z + AssemblyMillimetresToPatientLocal[1,3]),
            (float)(AssemblyMillimetresToPatientLocal[2,0]*x + AssemblyMillimetresToPatientLocal[2,1]*y + AssemblyMillimetresToPatientLocal[2,2]*z + AssemblyMillimetresToPatientLocal[2,3]));
    }

    static bool Finite(Vector3 p) => PhysicalCalibration.Finite(p.x) && PhysicalCalibration.Finite(p.y) && PhysicalCalibration.Finite(p.z);
}
