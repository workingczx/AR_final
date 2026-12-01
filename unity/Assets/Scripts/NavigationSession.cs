using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>Optional visual history and local review exports.</summary>
public sealed class NavigationSession : MonoBehaviour
{
    const int MaxTrailPoints = 1024, MaxSamples = 36000;
    const float TrailSpacing = .0005f;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static readonly Color Cyan = new Color(.32f,.78f,.87f,.75f);
    readonly List<Vector3> points = new List<Vector3>(MaxTrailPoints);
    readonly List<string> samples = new List<string>();
    LineRenderer trail;
    Transform labels, tipLabel;
    bool recording, validPreviously, physicalPreviously;
    float recordStart, nextSample;
    int previousProposal;

    public bool ShowTrail { get; set; }
    public bool ShowLabels { get; set; }
    public bool Recording => recording;
    public string Status { get; private set; } = "Ready to record or export a screenshot.";

    public void Configure(Transform patient)
    {
        var history = new GameObject("Accepted scope tip trail");
        history.transform.SetParent(patient,false);
        trail = history.AddComponent<LineRenderer>();
        trail.useWorldSpace = false;
        trail.widthMultiplier = .00045f;
        var material = new Material(Resources.Load<Shader>("EndoscopeSurface")) { renderQueue = 3023 };
        material.SetFloat("_Mode",3);
        material.SetColor("_Color",Cyan);
        trail.sharedMaterial = material;
        trail.enabled = false;
        labels = new GameObject("Anatomy orientation labels").transform;
        labels.SetParent(patient,false);
        MakeLabel("P002 entry", new Vector3(-.003f,.007f,0), labels);
        MakeLabel("Selected nasal passage", new Vector3(.006f,.015f,.014f), labels);
        tipLabel = MakeLabel("Scope tip", Vector3.zero, labels);
        labels.gameObject.SetActive(false);
    }

    static Transform MakeLabel(string value, Vector3 position, Transform parent)
    {
        var obj = new GameObject(value);
        obj.transform.SetParent(parent,false);
        obj.transform.localPosition = position;
        var text = obj.AddComponent<TextMesh>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.GetComponent<Renderer>().sharedMaterial = text.font.material;
        text.fontSize = 40;
        text.characterSize = .0008f;
        text.anchor = TextAnchor.MiddleCenter;
        text.color = Cyan;
        text.text = value;
        return obj.transform;
    }

    public void UpdateReview(Pose tip, bool valid, bool physical, Camera viewer,
        bool modified, AnatomyDisplay display, float opacity, float radiusM,
        NavigationSignal signal, float clearance, ScopeMotion motion, Pose camera,
        Vector3 window, bool differenceVisible, string modelEvent)
    {
        if (!valid || !validPreviously || physical != physicalPreviously) ClearTrail();
        validPreviously = valid;
        physicalPreviously = physical;
        if (valid && (points.Count == 0 || (tip.position - points[points.Count-1]).sqrMagnitude >= TrailSpacing * TrailSpacing))
        {
            bool shifted = points.Count == MaxTrailPoints;
            if (shifted) points.RemoveAt(0);
            points.Add(tip.position);
            trail.positionCount = points.Count;
            if (shifted)
                for (int i = 0; i < points.Count; i++) trail.SetPosition(i,points[i]);
            else trail.SetPosition(points.Count-1,tip.position);
        }
        trail.enabled = ShowTrail && valid && points.Count > 1;
        labels.gameObject.SetActive(ShowLabels && valid);
        if (labels.gameObject.activeSelf)
        {
            tipLabel.localPosition = tip.position + new Vector3(.004f,.005f,0);
            foreach (Transform label in labels) label.rotation = viewer.transform.rotation;
        }
        bool proposed = !physical && motion.ProposalCount != previousProposal;
        previousProposal = motion.ProposalCount;
        if (!recording || (!proposed && modelEvent.Length == 0 && Time.unscaledTime < nextSample)) return;
        nextSample = Time.unscaledTime + .10f;
        string pose = PoseColumns(tip,valid);
        string candidate = PoseColumns(motion.Proposed,proposed);
        string lensPose = PoseColumns(camera,valid);
        string center = valid ? FormattableString.Invariant($"{window.x:R},{window.y:R},{window.z:R}") : ",,";
        string clearanceField = float.IsNaN(clearance) ? "" : (clearance*1000).ToString("F2",Invariant);
        string motionResult = proposed ? (motion.MotionAccepted ? "true" : "false") : "";
        string reason = proposed && !motion.MotionAccepted ? "swept_boundary_not_clear" : "";
        string insertion = valid ? Mathf.Max(0,tip.position.z*1000).ToString("F3",Invariant) : "";
        samples.Add(FormattableString.Invariant(
            $"{DateTime.UtcNow:O},{Time.unscaledTime-recordStart:F3},{(physical ? "tracked" : "simulation")},{valid},{signal},{display},{opacity:F3},{radiusM*1000:F1},{(modified ? "modified" : "original")},{clearanceField},{pose},{candidate},{lensPose},{center},{motionResult},{(physical ? "" : motion.BlockedMotionCount.ToString(Invariant))},{insertion},{differenceVisible},{Time.unscaledDeltaTime*1000:F3},{reason},{modelEvent}"));
        if (samples.Count >= MaxSamples)
        {
            recording = false;
            Status = "Recording limit reached. Export the captured rows as CSV.";
        }
    }

    static string PoseColumns(Pose pose, bool valid) => valid ? FormattableString.Invariant(
        $"{pose.position.x:R},{pose.position.y:R},{pose.position.z:R},{pose.rotation.x:R},{pose.rotation.y:R},{pose.rotation.z:R},{pose.rotation.w:R}") : ",,,,,,";

    public void ClearTrail()
    {
        points.Clear();
        trail.positionCount = 0;
    }

    public void ToggleRecording()
    {
        if (recording)
        {
            recording = false;
            Status = $"Recording stopped. {samples.Count} samples ready for export.";
        }
        else
        {
            samples.Clear();
            recordStart = nextSample = Time.unscaledTime;
            recording = true;
            Status = "Recording motion requests and idle snapshots at 10 Hz.";
        }
    }

    public void ExportRecording()
    {
        if (samples.Count == 0) { Status = "Start recording before exporting a CSV."; return; }
        try
        {
            string path = ExportPath("scope-session", ".csv");
            using var stream = new StreamWriter(path);
            stream.WriteLine("timestamp_utc,time_s,mode,pose_valid,motion,anatomy_display,opacity,window_radius_mm,model,clearance_lower_bound_mm,accepted_or_observed_x_m,accepted_or_observed_y_m,accepted_or_observed_z_m,accepted_or_observed_qx,accepted_or_observed_qy,accepted_or_observed_qz,accepted_or_observed_qw,proposed_x_m,proposed_y_m,proposed_z_m,proposed_qx,proposed_qy,proposed_qz,proposed_qw,camera_x_m,camera_y_m,camera_z_m,camera_qx,camera_qy,camera_qz,camera_qw,window_x_m,window_y_m,window_z_m,motion_accepted,blocked_motion_count,insertion_mm,difference_visible,frame_time_ms,motion_rejection_reason,model_event");
            foreach (var row in samples) stream.WriteLine(row);
            Status = "CSV saved\n" + path;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            Status = "CSV could not be saved: " + error.Message;
        }
    }

    public void SaveScreenshot() => StartCoroutine(Capture());

    IEnumerator Capture()
    {
        yield return new WaitForEndOfFrame();
        var screenshot = new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
        try
        {
            screenshot.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
            screenshot.Apply();
            string path = ExportPath("navigation", ".png");
            File.WriteAllBytes(path,screenshot.EncodeToPNG());
            Status = "Screenshot saved\n" + path;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is UnityException)
        {
            Status = "Screenshot unavailable: " + error.Message;
        }
        finally { Destroy(screenshot); }
    }

    static string ExportPath(string stem, string extension)
    {
        string folder = Path.Combine(Application.persistentDataPath,"NavigationReview");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder,stem+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",Invariant)+extension);
    }

    void OnDestroy()
    {
        if (trail == null || trail.sharedMaterial == null) return;
        if (Application.isPlaying) Destroy(trail.sharedMaterial);
        else DestroyImmediate(trail.sharedMaterial);
    }
}
