using System;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

/// <summary>Editor checks for the exact reviewed print ghost in the P002 model frame.</summary>
public static class QuestPrintedBaseValidation
{
    [MenuItem("Endoscope/Validate printed assembly overlay")]
    public static void VerifyPrintedBasePreview()
    {
        var patient = new GameObject("Moved P002 patient frame");
        var owner = new GameObject("Ghost owner");
        var preview = owner.AddComponent<PrintedBasePreview>();
        try
        {
            patient.transform.SetPositionAndRotation(new Vector3(.3f, 1.1f, -.2f),
                Quaternion.Euler(12, 57, -8));
            preview.Initialize(patient.transform);
            Check(preview.Root.parent == patient.transform,
                "The reviewed print must follow the same patient root as CT anatomy.");
            Near(preview.Root.localPosition, Vector3.zero, .000001f, "Print root must not add a shift");
            Near(preview.Root.localScale, Vector3.one, .000001f, "Print root must not rescale the print");
            Check(Quaternion.Angle(preview.Root.localRotation, Quaternion.identity) < .001f,
                "Print root must not add a rotation");

            int[] expectedFaces = { 4006, 216604, 213676, 131352, 125618 };
            string[] resourceNames = {
                "PrintedBaseP002", "PrintedHeadLeftP002", "PrintedHeadRightP002",
                "PrintedInsertLeftP002", "PrintedInsertRightP002"
            };
            string[] expectedHashes = {
                "11b8f5e1895976893318e493fd7e8c377c606bba761a7243bd497e5391bfce46",
                "66cf4737b4dda706040cdfc63e5c1c226c38838c8c58add5a8ccd731edd5e228",
                "d669625e67ef2dc12f2a16fc026e8ef7ad8894376c260ff78b5ab6e55c742b0b",
                "179b49e025c2afe9c0e1ff9446ee24944aa494e400d4bc2c3c9cec777bf676a8",
                "37a510739d11365174e0ec6fb78bbd0704115943a35d9e006e5d999887067362",
            };
            Vector3[] expectedMin = {
                new Vector3(-.17491850f, -.20642586f, -.11484267f),
                new Vector3(-.07696213f, -.15388048f, -.01925213f),
                new Vector3(-.10988986f, -.14369814f, -.02191309f),
                new Vector3(-.02400000f, -.02400001f, -.00400000f),
                new Vector3(0f, -.02400001f, -.00400000f),
            };
            Vector3[] expectedMax = {
                new Vector3(.11319911f, .01700000f, .13881044f),
                new Vector3(.04096029f, .08722273f, .19088073f),
                new Vector3(.01009055f, .09098049f, .18277311f),
                new Vector3(0f, .02400001f, .03600001f),
                new Vector3(.02400000f, .02400001f, .03600001f),
            };
            for (int i = 0; i < expectedFaces.Length; i++)
            {
                TextAsset resource = Resources.Load<TextAsset>(resourceNames[i]);
                Check(resource != null, "The selected print resource must be present: " + resourceNames[i]);
                using (var digest = SHA256.Create())
                {
                    string actualHash = BitConverter.ToString(digest.ComputeHash(resource.bytes))
                        .Replace("-", "").ToLowerInvariant();
                    Check(actualHash == expectedHashes[i],
                        "The selected print resource must exactly match the reviewed export: " + resourceNames[i]);
                }
                Transform part = preview.PartRoot(i);
                Check(part.parent == preview.Root, "Print part must share one patient-local ghost frame: " + i);
                Near(part.localPosition, Vector3.zero, .000001f, "Print part must retain exported coordinates");
                Near(part.localScale, Vector3.one, .000001f, "Print part must retain metric scale");
                Mesh mesh = part.GetComponent<MeshFilter>().sharedMesh;
                Check(mesh.triangles.Length / 3 == expectedFaces[i],
                    "Ghost part triangle count must match the selected reviewed STL: " + i);
                Near(mesh.bounds.min, expectedMin[i], .00002f,
                    "Ghost part minimum bound must match the selected print in P002 metres: " + i);
                Near(mesh.bounds.max, expectedMax[i], .00002f,
                    "Ghost part maximum bound must match the selected print in P002 metres: " + i);
            }

            Vector3[] expectedDatums = {
                new Vector3(-.050582034f, -.031467436f, -.099926729f),
                new Vector3(.103766693f, -.086015673f, -.025087165f),
                new Vector3(-.153481185f, -.132482690f, .038665057f),
                new Vector3(.000867542f, -.163595388f, .130586059f),
            };
            for (int i = 0; i < expectedDatums.Length; i++)
            {
                Near(PrintedBaseLandmarks.PositionLocal(i), expectedDatums[i], .000002f,
                    "B" + (i + 1) + " must match the reviewed handoff");
                Near(preview.LandmarkTransform(i).localPosition, expectedDatums[i], .000002f,
                    "B" + (i + 1) + " marker must occupy its printed well");
                Transform label = preview.Root.Find("B" + (i + 1) + " label");
                Check(label != null && label.GetComponent<TextMesh>() != null,
                    "Each physical datum must have a visible B1-B4 label");
                TextMesh text = label.GetComponent<TextMesh>();
                Check(text.font != null && text.font.material != null &&
                    label.GetComponent<MeshRenderer>().sharedMaterial == text.font.material,
                    "Each B1-B4 label must use Unity's runtime font atlas material");
            }
            Near(preview.BaseCenterLocal, new Vector3(-.030859697f, -.114299944f, .009474162f),
                .000002f, "Manual grab center must be the actual base plate center");
            Check(Mathf.Abs(Vector3.Distance(expectedDatums[0], expectedDatums[1]) - .180f) < .000002f &&
                  Mathf.Abs(Vector3.Distance(expectedDatums[0], expectedDatums[2]) - .200f) < .000002f,
                "B1-B2 and B1-B3 must retain their 180 mm and 200 mm printed spacing");

            preview.SetGuide(true, 2);
            Check(preview.Root.gameObject.activeSelf, "Guide should show the complete printed ghost");
            Check(preview.LandmarkTransform(2).localScale.x > preview.LandmarkTransform(1).localScale.x,
                "Guide should emphasize the selected B3 well");
            Mesh inactiveSphere = preview.LandmarkTransform(0).GetComponent<MeshFilter>().sharedMesh;
            Mesh activeRing = preview.LandmarkTransform(2).GetComponent<MeshFilter>().sharedMesh;
            Check(activeRing != inactiveSphere && HasClearCenter(activeRing),
                "The active highlight must be a hollow ring with the recess center clear");
            Color active = preview.LandmarkTransform(2).GetComponent<MeshRenderer>().sharedMaterial.GetColor("_Color");
            Color inactive = preview.LandmarkTransform(1).GetComponent<MeshRenderer>().sharedMaterial.GetColor("_Color");
            Check(active.r > .95f && active.g > .85f && active.b < .2f && active.a > .95f &&
                inactive.a < .5f, "The selected physical well must be bright yellow over subdued inactive wells");
            var viewer = new GameObject("Oblique viewer");
            try
            {
                viewer.transform.SetPositionAndRotation(new Vector3(.4f, 1.4f, -.6f),
                    Quaternion.Euler(13, -28, 21));
                preview.FaceViewer(viewer.transform);
                Check(Quaternion.Angle(preview.LandmarkTransform(2).rotation, viewer.transform.rotation) < .01f,
                    "The hollow target must face the viewer");
                Transform activeLabel = preview.Root.Find("B3 label");
                Near(activeLabel.position, preview.LandmarkTransform(2).position + viewer.transform.up * .019f,
                    .000002f, "The B3 label must clear the well in the viewer-up direction");
                preview.SetGuide(true, 3);
                preview.FaceViewer(viewer.transform);
                Transform b4Label = preview.Root.Find("B4 label");
                Near(b4Label.position, preview.LandmarkTransform(3).position + viewer.transform.up * .019f,
                    .000002f, "The raised B4 label must clear its well at an oblique view");
            }
            finally { UnityEngine.Object.DestroyImmediate(viewer); }
            preview.SetGuide(true, 0);
            Check(preview.LandmarkTransform(2).GetComponent<MeshFilter>().sharedMesh != activeRing &&
                  preview.LandmarkTransform(0).GetComponent<MeshFilter>().sharedMesh == activeRing,
                "Changing the next landmark must restore the previous sphere and move the hollow ring");
            preview.SetGuide(true, -1);
            Check(preview.LandmarkTransform(0).GetComponent<MeshFilter>().sharedMesh == inactiveSphere &&
                  preview.LandmarkTransform(2).GetComponent<MeshFilter>().sharedMesh != activeRing,
                "Manual guide mode must restore subdued solid markers with no active ring");
            patient.transform.SetPositionAndRotation(new Vector3(-.4f, .7f, .5f),
                Quaternion.Euler(-21, 12, 33));
            Near(preview.LandmarkTransform(3).position,
                patient.transform.TransformPoint(expectedDatums[3]), .000002f,
                "B4 and the printed geometry must co-move with the patient root");
            preview.SetGuide(false, -1);
            Check(!preview.Root.gameObject.activeSelf, "The print ghost must hide when the guide closes");
        }
        finally
        {
            preview.Dispose();
            UnityEngine.Object.DestroyImmediate(owner);
            UnityEngine.Object.DestroyImmediate(patient);
        }
        Debug.Log("Reviewed printed assembly overlay validation passed in the Editor.");
    }

    static void Near(Vector3 actual, Vector3 expected, float tolerance, string context)
    {
        Check(Vector3.Distance(actual, expected) <= tolerance,
            context + ": expected " + expected.ToString("F6") + ", got " + actual.ToString("F6"));
    }

    static bool HasClearCenter(Mesh mesh)
    {
        Vector3[] v = mesh.vertices;
        foreach (Vector3 point in v)
            if (point.x * point.x + point.y * point.y < .30f * .30f) return false;
        int[] triangles = mesh.triangles;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector3 a = v[triangles[i]], b = v[triangles[i + 1]], c = v[triangles[i + 2]];
            float ab = b.y * a.x - b.x * a.y;
            float bc = (c.x - b.x) * -b.y - (c.y - b.y) * -b.x;
            float ca = (a.x - c.x) * -c.y - (a.y - c.y) * -c.x;
            if ((ab >= 0 && bc >= 0 && ca >= 0) || (ab <= 0 && bc <= 0 && ca <= 0))
                return false;
        }
        return true;
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Printed assembly overlay: " + message);
    }
}
