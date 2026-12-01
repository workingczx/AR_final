using System;
using UnityEngine;

[Serializable]
public sealed class CtReviewGrid
{
    public int[] atlasX, atlasY, atlasZ, dimensions;
    public string[] orientationEdges;
    public float[] spacingMm, patientToVoxel, voxelOffset;

    public Vector3 PatientToVoxel(Vector3 patientMetres)
    {
        var value = Vector3.zero;
        for (int axis = 0; axis < 3; axis++)
        {
            int row = axis * 3;
            value[axis] = voxelOffset[axis] + patientToVoxel[row] * patientMetres.x +
                patientToVoxel[row+1] * patientMetres.y + patientToVoxel[row+2] * patientMetres.z;
        }
        return value;
    }

    public bool TryProject(int plane, Vector3 patientMetres, out Vector2 uv)
    {
        Vector3 voxel = PatientToVoxel(patientMetres);
        int horizontal = plane == 2 ? 1 : 0;
        int vertical = plane == 0 ? 1 : 2;
        Vector2 extent = new Vector2(dimensions[horizontal]*spacingMm[horizontal],
            dimensions[vertical]*spacingMm[vertical]);
        int w = Mathf.Max(1,Mathf.RoundToInt(extent.x*152/Mathf.Max(extent.x,extent.y)));
        int h = Mathf.Max(1,Mathf.RoundToInt(extent.y*152/Mathf.Max(extent.x,extent.y)));
        float x = (voxel[horizontal]+.5f)/dimensions[horizontal];
        float y = (voxel[vertical]+.5f)/dimensions[vertical];
        if (vertical == 2) y = 1-y;
        uv = new Vector2(((160-w)/2+x*w)/160,((160-h)/2+y*h)/160);
        return x >= 0 && x <= 1 && y >= 0 && y <= 1;
    }

    public bool Contains(Vector3 voxel)
    {
        for (int i = 0; i < 3; i++)
            if (voxel[i] < 0 || voxel[i] > dimensions[i]-1) return false;
        return true;
    }

    int[] Samples(int plane) => plane == 0 ? atlasZ : plane == 1 ? atlasY : atlasX;

    public float OffsetFromSlice(int plane,int sample,Vector3 voxel)
    {
        int axis = 2-plane;
        return (Samples(plane)[sample]-voxel[axis])*spacingMm[axis];
    }

    public int NearestSample(int plane, Vector3 patientMetres, out float offsetMm, out bool outside)
    {
        int axis = 2 - plane;
        int[] slices = Samples(plane);
        Vector3 voxel = PatientToVoxel(patientMetres);
        outside = !Contains(voxel);
        int nearest = 0;
        for (int i = 1; i < slices.Length; i++)
            if (Mathf.Abs(slices[i]-voxel[axis]) < Mathf.Abs(slices[nearest]-voxel[axis])) nearest = i;
        offsetMm = (slices[nearest]-voxel[axis])*spacingMm[axis];
        return nearest;
    }
}
