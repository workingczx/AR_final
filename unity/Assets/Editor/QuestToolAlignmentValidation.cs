using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class QuestToolAlignmentValidation
{
    [MenuItem("Endoscope/Validate Quest tool alignment")]
    public static void VerifyQuestToolAlignment()
    {
        CheckPrintedGeometry();
        CheckManualFit();
        CheckCommonHandMotion();
        CheckFineModes();
        CheckPreview();
        CheckPersistentOverlay();
        CheckSpatialPanel();
        Debug.Log("Quest tool-alignment validation passed in the Editor.");
    }

    static void CheckPrintedGeometry()
    {
        Mesh mount = null;
        Mesh dummy = null;
        try
        {
            mount = AlignmentToolMeshes.CreateMountMesh();
            dummy = AlignmentToolMeshes.CreateDummyMesh();
            Check(mount != null && dummy != null, "Both hardware meshes must load through the alignment renderer's resource path.");

            // Printed CAD dimensions distinguish the mount/dummy from a procedural tube and detect wrong import units.
            Near(mount.bounds.min, new Vector3(-.016756966f, -.014f, -.081f), .00005f, "Mount minimum corner in the tip frame");
            Near(mount.bounds.max, new Vector3(.018f, .014f, -.043f), .00005f, "Mount maximum corner in the tip frame");
            Near(dummy.bounds.min, new Vector3(-.005f, -.005f, -.079f), .00005f, "Dummy minimum corner in the tip frame");
            Near(dummy.bounds.max, new Vector3(.005f, .005f, 0f), .00005f, "Dummy maximum corner in the tip frame");
            bool hasApex = false;
            foreach (Vector3 vertex in dummy.vertices)
                if (vertex.sqrMagnitude < 1e-10f) hasApex = true;
            Check(hasApex, "The physical distal apex must coincide with the tip-frame mesh origin.");
        }
        finally
        {
            if (dummy != null) UnityEngine.Object.DestroyImmediate(dummy);
            if (mount != null) UnityEngine.Object.DestroyImmediate(mount);
        }
    }

    static void CheckManualFit()
    {
        var fit = new ToolAlignmentFit();
        Vector3 mountCenterInTip = new Vector3(0, 0, -.059f);
        Near(fit.RotationPivotTipLocal, mountCenterInTip, .000001f,
            "An unconfigured headset fit must rotate around the printed mount center");
        var right = new Pose(new Vector3(.3f, 1.2f, -.4f), Quaternion.Euler(18, 64, -11));
        var left = new Pose(new Vector3(-.2f, 1.3f, .5f), Quaternion.Euler(31, -8, 9));
        Check(!fit.HasConfirmedFit, "An unmeasured controller cannot start with a confirmed fit.");
        fit.BeginFit(right, left);
        fit.Update(right, true, left, true, true);
        Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Editing && !fit.HasConfirmedFit && fit.IsVisible, "The tool should be visible before any manikin is registered.");
        Pose initial = fit.TipWorld(right);
        var shift = new Vector3(.012f, -.008f, .003f);
        left.position += shift;
        fit.Update(right, true, left, true, true);
        Near(fit.TipWorld(right).position, initial.position + shift, .00005f, "Left-hand translation moves the tip in world space");

        Quaternion turn = Quaternion.Euler(10, 36, -24);
        left.rotation = turn * left.rotation;
        fit.Update(right, true, left, true, true);
        Pose turned = fit.TipWorld(right);
        Vector3 mountCenterWorld = initial.position + shift + initial.rotation * mountCenterInTip;
        Near(turned.position + turned.rotation * mountCenterInTip, mountCenterWorld, .00005f,
            "Left-hand rotation must keep the tool mount center fixed, not the distal tip");
        Near(turned.rotation, turn * initial.rotation, "Left-hand rotation changes the shaft orientation in world axes");

        left.position += new Vector3(-.04f, .03f, .01f);
        left.rotation = Quaternion.Euler(-33, 12, 75);
        fit.Update(right, true, left, true, false);
        Near(fit.TipWorld(right).position, turned.position, .00005f, "Moving the left hand after releasing the clutch must keep the offset");
        Near(fit.TipWorld(right).rotation, turned.rotation, "Releasing the clutch must hold the shaft orientation");
        var nudge = new Vector3(.001f, 0f, 0f);
        Check(fit.NudgeTipLocal(nudge, Vector3.zero), "Fine translation must be available while editing");
        Pose moved = fit.TipWorld(right);
        Near(moved.position, turned.position + turned.rotation * nudge, .00005f, "Fine translation follows tip axes");
        Near(moved.rotation, turned.rotation, "Fine translation must not turn the shaft");
        Vector3 finePivotWorld = moved.position + moved.rotation * mountCenterInTip;
        Check(fit.NudgeTipLocal(Vector3.zero, Vector3.up), "Fine rotation must be available while editing");
        Pose fineTurned = fit.TipWorld(right);
        Near(fineTurned.position + fineTurned.rotation * mountCenterInTip, finePivotWorld, .00005f,
            "Fine rotation must keep the mount center fixed");
        Near(fineTurned.rotation, moved.rotation * Quaternion.Euler(Vector3.up),
            "Fine rotation must change shaft orientation without moving the mount center");
        Check(fit.Confirm(true, true) && fit.CurrentPhase == ToolAlignmentFit.Phase.Confirmed && fit.HasConfirmedFit, "A live fit can be confirmed.");
        Pose retained = fit.TrackerToTip;
        CheckFitHandoff(fit, right);
        var regripped = new Pose(right.position + new Vector3(.18f, .09f, -.07f),
            Quaternion.Euler(27, -57, 33));
        left.position += Vector3.right * .20f;
        fit.Update(regripped, true, left, true, false);
        Pose observed = fit.TipWorld(regripped);
        Near(observed.position, regripped.position + regripped.rotation * retained.position, .00005f,
            "A confirmed tip must follow the moving right controller");
        Near(observed.rotation, regripped.rotation * retained.rotation, "A confirmed shaft must follow right-controller rotation");
        Near(fit.TrackerToTip.position, retained.position, .00005f, "Moving the free hand cannot edit a confirmed fit");
        fit.Update(regripped, true, left, true, true);
        Near(fit.TrackerToTip.position, retained.position, .00005f,
            "Holding the adjustment trigger must not edit a confirmed fit");
        Near(fit.TrackerToTip.rotation, retained.rotation,
            "Holding the adjustment trigger must not rotate a confirmed fit");
        fit.Update(regripped, false, left, true, true);
        Check(!fit.IsVisible, "Right-controller tracking loss must hide a confirmed overlay");
        fit.Update(regripped, true, left, true, true);
        Check(fit.IsVisible, "The confirmed overlay must resume when right-controller tracking recovers");
        Near(fit.TrackerToTip.position, retained.position, .00005f,
            "Tracking recovery must not change the confirmed fit");

        fit.Recheck(regripped, left);
        fit.Update(regripped, true, left, true, false);
        Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Editing, "Recheck must require operator confirmation after a mount shift.");
        Near(fit.TipWorld(regripped).position, observed.position, .00005f, "Recheck starts at the last fitted tip");
        Near(fit.TipWorld(regripped).rotation, observed.rotation, "Recheck starts at the last fitted shaft");
        fit.Update(regripped, false, left, true, true);
        Check(!fit.IsVisible && !fit.Confirm(false, true), "Loss of right-controller tracking hides stale tool geometry and blocks confirmation.");
        left.position += Vector3.forward * .25f;
        fit.Update(regripped, true, left, true, true);
        Near(fit.TrackerToTip.position, retained.position, .00005f, "Tracking reacquisition starts a new clutch baseline");
        fit.Update(regripped, true, left, false, true);
        Check(!fit.Confirm(true, false), "A missing adjustment controller must block confirmation.");
        fit.Update(regripped, true, left, true, true);
        Near(fit.TrackerToTip.position, retained.position, .00005f,
            "Left-controller reacquisition must start a fresh clutch baseline without a jump");
        bool previousOutline = fit.OutlineVisible;
        fit.ToggleOutline();
        Check(fit.OutlineVisible != previousOutline, "Outline visibility must be controllable independently.");
        fit.Cancel();
        Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Hidden && !fit.IsVisible, "Leaving a recheck hides both overlays.");
    }

    static void CheckCommonHandMotion()
    {
        var fit = new ToolAlignmentFit();
        var right = new Pose(new Vector3(.3f, 1.2f, -.4f), Quaternion.Euler(18, 64, -11));
        var left = new Pose(new Vector3(-.2f, 1.3f, .5f), Quaternion.Euler(31, -8, 9));
        fit.BeginFit(right, left);
        fit.Update(right, true, left, true, true);
        Pose initialOffset = fit.TrackerToTip;
        Pose initialTip = fit.TipWorld(right);

        Vector3 translation = new Vector3(.11f, -.07f, .05f);
        right.position += translation;
        left.position += translation;
        fit.Update(right, true, left, true, true);
        Near(fit.TrackerToTip.position, initialOffset.position, .00005f,
            "Moving both controllers together while clutching must not shift the tool fit");
        Near(fit.TrackerToTip.rotation, initialOffset.rotation,
            "Moving both controllers together while clutching must not turn the tool fit");
        Pose translatedTip = fit.TipWorld(right);
        Near(translatedTip.position, initialTip.position + translation, .00005f,
            "The overlay must follow right-controller translation only once");

        Quaternion commonTurn = Quaternion.Euler(19, -42, 27);
        Vector3 pivot = new Vector3(.1f, 1.1f, -.2f);
        right.position = pivot + commonTurn * (right.position - pivot);
        right.rotation = commonTurn * right.rotation;
        left.position = pivot + commonTurn * (left.position - pivot);
        left.rotation = commonTurn * left.rotation;
        fit.Update(right, true, left, true, true);
        Near(fit.TrackerToTip.position, initialOffset.position, .00005f,
            "Turning both controllers together while clutching must not shift the tool fit");
        Near(fit.TrackerToTip.rotation, initialOffset.rotation,
            "Turning both controllers together while clutching must not turn the tool fit");
        Pose rotatedTip = fit.TipWorld(right);
        Near(rotatedTip.position, pivot + commonTurn * (translatedTip.position - pivot), .00005f,
            "The overlay must follow right-controller rotation only once");
        Near(rotatedTip.rotation, commonTurn * translatedTip.rotation,
            "The shaft must follow right-controller rotation only once");
    }

    static void CheckFineModes()
    {
        var fit = new ToolAlignmentFit();
        Vector3 mountCenterInTip = new Vector3(0, 0, -.059f);
        var right = new Pose(new Vector3(.3f, 1.2f, -.4f), Quaternion.Euler(18, 64, -11));
        var left = new Pose(new Vector3(-.2f, 1.3f, .5f), Quaternion.Euler(31, -8, 9));
        fit.BeginFit(right, left);
        Check(fit.CurrentFineMode == ToolAlignmentFit.FineMode.Move, "Fine controls must start in MOVE mode");

        Pose beforeMove = fit.TrackerToTip;
        Check(fit.ApplyFineControls(new Vector2(1, 1), Vector2.zero, .05f), "MOVE mode must accept left-stick input");
        Pose moved = fit.TrackerToTip;
        Near(moved.position, beforeMove.position + beforeMove.rotation * new Vector3(.0004f, .0004f, 0),
            .000005f, "MOVE mode left stick must shift side and up at the stated rate");
        Near(moved.rotation, beforeMove.rotation, "MOVE mode left stick must not turn the shaft");

        fit.ToggleFineMode();
        Check(fit.CurrentFineMode == ToolAlignmentFit.FineMode.Turn, "Fine-mode toggle must enter TURN mode");
        Pose beforePitch = fit.TrackerToTip;
        Vector3 mountBefore = beforePitch.position + beforePitch.rotation * mountCenterInTip;
        Check(fit.ApplyFineControls(Vector2.up, Vector2.zero, .05f), "TURN mode must accept upward pitch input");
        Pose pitched = fit.TrackerToTip;
        Near(pitched.position + pitched.rotation * mountCenterInTip, mountBefore, .000005f,
            "TURN mode pitch must keep the mount center fixed");
        Vector3 pitchTipMotion = Quaternion.Inverse(beforePitch.rotation) * (pitched.position - beforePitch.position);
        Check(pitchTipMotion.y > .0005f, "Pushing the left stick up must lift the distal tip");

        Pose beforeYaw = fit.TrackerToTip;
        Vector3 mountBeforeYaw = beforeYaw.position + beforeYaw.rotation * mountCenterInTip;
        Check(fit.ApplyFineControls(Vector2.right, Vector2.zero, .05f), "TURN mode must accept rightward yaw input");
        Pose yawed = fit.TrackerToTip;
        Near(yawed.position + yawed.rotation * mountCenterInTip, mountBeforeYaw, .000005f,
            "TURN mode yaw must keep the mount center fixed");
        Vector3 yawTipMotion = Quaternion.Inverse(beforeYaw.rotation) * (yawed.position - beforeYaw.position);
        Check(yawTipMotion.x > .0005f, "Pushing the left stick right must move the distal tip right");

        Pose beforeDepth = fit.TrackerToTip;
        Check(fit.ApplyFineControls(Vector2.zero, Vector2.up, .05f), "Right-stick depth must work in TURN mode");
        Pose deepened = fit.TrackerToTip;
        Near(deepened.position, beforeDepth.position + beforeDepth.rotation * Vector3.forward * .0004f,
            .000005f, "Right-stick up must move the tool axially in TURN mode");
        Near(deepened.rotation, beforeDepth.rotation, "Axial motion must not turn the shaft");

        Check(fit.Confirm(true, true), "The edited fit must be confirmable");
        Pose confirmed = fit.TrackerToTip;
        fit.ToggleFineMode();
        Check(fit.CurrentFineMode == ToolAlignmentFit.FineMode.Turn, "A confirmed fit must ignore mode toggles");
        Check(!fit.ApplyFineControls(Vector2.right, Vector2.right, .05f), "A confirmed fit must reject fine input");
        Near(fit.TrackerToTip.position, confirmed.position, .000005f,
            "Rejected fine input must not shift a confirmed fit");
        Near(fit.TrackerToTip.rotation, confirmed.rotation,
            "Rejected fine input must not turn a confirmed fit");
    }

    static void CheckPreview()
    {
        var scene = new GameObject("Tool-only validation scene");
        var patient = new GameObject("Movable manikin fixture");
        patient.transform.SetParent(scene.transform, false);
        var preview = scene.AddComponent<ToolAlignmentPreview>();
        try
        {
            scene.transform.SetPositionAndRotation(new Vector3(.3f, 1, .1f), Quaternion.Euler(0, 40, 0));
            preview.Initialize(scene.transform);
            Check(preview.MountRoot.parent == preview.PoseRoot && preview.DummyRoot.parent == preview.PoseRoot,
                "The printed mount and dummy must move under one tip-frame parent.");
            var fit = new ToolAlignmentFit();
            var right = new Pose(new Vector3(-.2f, 1.3f, -.54f), Quaternion.Euler(-12, 88, 63));
            var left = new Pose(new Vector3(.25f, 1.5f, .32f), Quaternion.identity);
            fit.BeginFit(right, left);
            fit.Update(right, true, left, true, false);
            Pose tip = fit.TipWorld(right);
            preview.SetWorldPose(tip);
            preview.SetVisible(fit.IsVisible);
            patient.transform.SetPositionAndRotation(Vector3.one * 2f, Quaternion.Euler(10, 140, 45));
            foreach (Transform meshRoot in new[] { preview.MountRoot, preview.DummyRoot })
            {
                Near(meshRoot.position, tip.position, .00005f, "Mesh origin must stay at the observed world tip when the manikin moves");
                Near(meshRoot.rotation, tip.rotation, "Mesh must retain tip-frame axes");
                Near(meshRoot.lossyScale, Vector3.one, .00005f, "The printed hardware meshes must render in metres");
                Check(HasVisibleMesh(meshRoot), "Both physical CAD overlays must render while fitting.");
            }
            fit.Update(right, false, left, true, false);
            preview.SetVisible(fit.IsVisible);
            Check(!HasVisibleMesh(preview.MountRoot) && !HasVisibleMesh(preview.DummyRoot),
                "A lost right-controller pose must hide both overlays.");
        }
        finally
        {
            preview.Dispose();
            UnityEngine.Object.DestroyImmediate(scene);
        }
    }

    static void CheckPersistentOverlay()
    {
        var scene = new GameObject("Confirmed tool overlay fixture");
        var patient = new GameObject("Registered patient");
        patient.transform.SetParent(scene.transform, false);
        patient.transform.SetPositionAndRotation(new Vector3(.2f, 1.1f, -.3f), Quaternion.Euler(7, 32, -4));
        var demo = scene.AddComponent<EndoscopeDemo>();
        var camera = scene.AddComponent<Camera>();
        var preview = scene.AddComponent<ToolAlignmentPreview>();
        try
        {
            preview.Initialize(scene.transform);
            var panel = NavigationPanel.Create(demo, scene.transform, camera, null, true);
            PrivateField("toolPreview").SetValue(demo, preview);
            PrivateField("navigation").SetValue(demo, panel);
            PrivateField("patientRoot").SetValue(demo, patient.transform);
            PrivateField("placed").SetValue(demo, true);
            var fit = (ToolAlignmentFit)PrivateField("toolFit").GetValue(demo);
            var tracked = (TrackedScopeState)PrivateField("tracked").GetValue(demo);
            var right = new Pose(new Vector3(.3f, 1.2f, -.4f), Quaternion.Euler(18, 64, -11));
            var left = new Pose(new Vector3(-.2f, 1.3f, .5f), Quaternion.Euler(31, -8, 9));
            fit.BeginFit(right, left);
            fit.Update(right, true, left, true, false);
            demo.HandleToolFitConfirmEdge(true, true, true);
            Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Confirmed && demo.HasConfirmedToolFit,
                "A fresh X press must confirm the fit before it can change display choices");
            Check(demo.BracketOverlayEnabled && demo.DummyOverlayEnabled,
                "The first confirmation must leave both printed tool parts on");
            demo.UpdateToolOverlayTracking(right, true);
            Check(HasVisibleMesh(preview.MountRoot) && HasVisibleMesh(preview.DummyRoot),
                "Both printed tool parts must be visible after the first confirmation");
            Pose storedFit = fit.TrackerToTip;

            var measured = new PhysicalCalibration {
                schemaVersion = 1, units = "metres", synthetic = false,
                provenance = "Editor-only measured registration state fixture",
                patientToWorld = new CalibrationPose {
                    position = new[] { .2f, 1.1f, -.3f }, rotationXyzw = new[] { 0f, 0f, 0f, 1f }
                },
                trackerToTip = new CalibrationPose {
                    position = new[] { .01f, 0f, -.09f }, rotationXyzw = new[] { 0f, 0f, 0f, 1f }
                }, scope = ScopeDimensions.SimulationDefaults()
            };
            tracked.Activate(measured);
            PrivateField("physicalRequested").SetValue(demo, true);
            PrivateField("haveSessionProbe").SetValue(demo, true);
            PrivateField("oldProbeSuperseded").SetValue(demo, false);
            Pose patientPose = new Pose(patient.transform.position, patient.transform.rotation);
            void CheckNoRegistrationChange(string context)
            {
                Check(tracked.Active && ReferenceEquals(tracked.Calibration, measured) &&
                    (bool)PrivateField("physicalRequested").GetValue(demo) &&
                    (bool)PrivateField("haveSessionProbe").GetValue(demo) &&
                    !(bool)PrivateField("oldProbeSuperseded").GetValue(demo) &&
                    !demo.IsEditingManikinAlignment, context + ": display action changed registration state");
                Near(patient.transform.position, patientPose.position, .000001f,
                    context + ": display action moved the registered patient");
                Near(patient.transform.rotation, patientPose.rotation,
                    context + ": display action turned the registered patient");
                Near(fit.TrackerToTip.position, storedFit.position, .000001f,
                    context + ": display action changed the confirmed tool offset");
                Near(fit.TrackerToTip.rotation, storedFit.rotation,
                    context + ": display action changed the confirmed shaft orientation");
            }

            demo.HandleToolFitConfirmEdge(false, true, true);
            Check(demo.BracketOverlayEnabled && demo.DummyOverlayEnabled,
                "Holding X after confirmation must not consume another display choice");
            bool[] bracket = { true, false, false, true };
            bool[] dummy = { false, true, false, true };
            for (int i = 0; i < bracket.Length; i++)
            {
                demo.HandleToolFitConfirmEdge(false, true, true);
                demo.HandleToolFitConfirmEdge(true, true, true);
                demo.UpdateToolOverlayTracking(right, true);
                Check(demo.BracketOverlayEnabled == bracket[i] && demo.DummyOverlayEnabled == dummy[i],
                    "Fresh locked X presses must cycle Both, Bracket, Dummy, Hidden, Both");
                Check(HasVisibleMesh(preview.MountRoot) == bracket[i] &&
                    HasVisibleMesh(preview.DummyRoot) == dummy[i],
                    "Each display choice must affect only its named printed mesh");
                CheckNoRegistrationChange("Locked X cycle");
            }

            MethodInfo close = typeof(EndoscopeDemo).GetMethod("CloseToolAlignment",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(close != null, "The real Fit close path must be available to validate persistence");
            close.Invoke(demo, null);
            Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Hidden &&
                HasVisibleMesh(preview.MountRoot) && HasVisibleMesh(preview.DummyRoot),
                "Closing Fit must retain both displayed tool parts without a hidden frame");
            var movedRight = new Pose(right.position + new Vector3(.08f, -.03f, .06f),
                Quaternion.Euler(-24, 37, 15));
            demo.UpdateToolOverlayTracking(movedRight, true);
            Pose expectedTip = fit.TipWorld(movedRight);
            Near(preview.PoseRoot.position, expectedTip.position, .00005f,
                "Closed Fit mount must follow right-controller translation");
            Near(preview.PoseRoot.rotation, expectedTip.rotation,
                "Closed Fit mount must follow right-controller rotation");
            CheckNoRegistrationChange("Closed Fit tracking");

            demo.SetBracketOverlayEnabled(false);
            demo.UpdateToolOverlayTracking(movedRight, true);
            Check(!HasVisibleMesh(preview.MountRoot) && HasVisibleMesh(preview.DummyRoot),
                "Bracket OFF must leave the dummy visible");
            demo.UpdateToolOverlayTracking(movedRight, false);
            Check(!HasVisibleMesh(preview.MountRoot) && !HasVisibleMesh(preview.DummyRoot),
                "Right-controller loss must hide both parts, regardless of display toggles");
            demo.UpdateToolOverlayTracking(movedRight, true);
            Check(!HasVisibleMesh(preview.MountRoot) && HasVisibleMesh(preview.DummyRoot),
                "Tracking recovery must restore the independent display choices");
            demo.SetDummyOverlayEnabled(false);
            demo.SetBracketOverlayEnabled(true);
            demo.UpdateToolOverlayTracking(movedRight, true);
            Check(HasVisibleMesh(preview.MountRoot) && !HasVisibleMesh(preview.DummyRoot),
                "Bracket ON and Dummy OFF must remain independently selectable");
            CheckNoRegistrationChange("Panel display toggles and tracking loss");

            demo.SetBracketOverlayEnabled(false);
            demo.SetDummyOverlayEnabled(false);
            demo.UpdateToolOverlayTracking(movedRight, true);
            Check(!demo.BracketOverlayEnabled && !demo.DummyOverlayEnabled &&
                !HasVisibleMesh(preview.MountRoot) && !HasVisibleMesh(preview.DummyRoot),
                "Both-hidden choice must hide the mounted assembly before a recheck");
            fit.Recheck(movedRight, left);
            demo.UpdateToolOverlayTracking(movedRight, true);
            Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Editing &&
                !demo.BracketOverlayEnabled && !demo.DummyOverlayEnabled &&
                HasVisibleMesh(preview.MountRoot) && HasVisibleMesh(preview.DummyRoot),
                "Recheck must temporarily show both parts without overwriting hidden preferences");
            close.Invoke(demo, null);
            Check(fit.CurrentPhase == ToolAlignmentFit.Phase.Hidden &&
                !demo.BracketOverlayEnabled && !demo.DummyOverlayEnabled &&
                !HasVisibleMesh(preview.MountRoot) && !HasVisibleMesh(preview.DummyRoot),
                "Cancelling recheck must restore both-hidden preference and rendered state");
            CheckNoRegistrationChange("Cancelled tool recheck");
        }
        finally
        {
            preview.Dispose();
            UnityEngine.Object.DestroyImmediate(scene);
        }
    }

    static FieldInfo PrivateField(string name)
    {
        FieldInfo field = typeof(EndoscopeDemo).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Check(field != null, "Missing test fixture field: " + name);
        return field;
    }

    static void CheckSpatialPanel()
    {
        var root = new GameObject("Quest fit controls fixture");
        try
        {
            var demo = root.AddComponent<EndoscopeDemo>();
            var camera = root.AddComponent<Camera>();
            var panel = NavigationPanel.Create(demo, root.transform, camera, null, true);
            var entry = panel.GetComponentsInChildren<Button>().SingleOrDefault(button => button.name == "Fit tool");
            Check(entry != null && entry.interactable && entry.targetGraphic.raycastTarget,
                "The initial Quest panel must expose one selectable Fit tool entry.");
            panel.ShowToolAlignment(ToolAlignmentFit.Phase.Editing, "Test fit status");
            Check(!entry.gameObject.activeInHierarchy && panel.GetComponentsInChildren<Text>().Any(t => t.text == "Test fit status"),
                "The fit panel must replace navigation and show the live adjustment status.");
            panel.ShowToolAlignment(ToolAlignmentFit.Phase.Confirmed, "Test regrip status");
            Check(panel.GetComponentsInChildren<Text>().Any(t => t.text == "Test regrip status"),
                "The locked fit panel must update without leaving fitting mode.");
            panel.ShowToolAlignment(ToolAlignmentFit.Phase.Hidden, "");
            Check(entry.gameObject.activeInHierarchy, "Closing a fit must restore the original controls.");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    [Serializable]
    sealed class CandidateHeader
    {
        public string recordType = "", units = "", provenance = "", trackerFrame = "", tipFrame = "";
        public CalibrationPose trackerToTip = null;
    }

    static void CheckFitHandoff(ToolAlignmentFit fit, Pose right)
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-tool-fit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string measured = Path.Combine(directory, "physical-calibration.json");
        string candidate = Path.Combine(directory, "tool-alignment.json");
        const string sentinel = "Existing measured-file marker";
        try
        {
            File.WriteAllText(measured, sentinel);
            EndoscopeDemo.SaveToolAlignmentCandidate(directory, fit.TrackerToTip);
            EndoscopeDemo.SaveToolAlignmentCandidate(directory, fit.TrackerToTip);
            Check(File.ReadAllText(measured) == sentinel, "Confirming or repeating a visual fit must preserve measured calibration.");
            var saved = JsonUtility.FromJson<CandidateHeader>(File.ReadAllText(candidate));
            Check(saved.recordType == "visual-tool-fit" && saved.units == "metres" && saved.trackerToTip != null &&
                !string.IsNullOrEmpty(saved.provenance) && !string.IsNullOrEmpty(saved.trackerFrame) && !string.IsNullOrEmpty(saved.tipFrame),
                "Saved fit must identify its purpose, physical units, coordinate frames and provenance.");
            // Exercise the actual navigation composition from the serialized local pose and a rotated controller.
            var world = new PhysicalCalibration { trackerToTip = saved.trackerToTip }.WorldTip(right);
            Near(world.position, fit.TipWorld(right).position, .00001f, "Navigation and alignment must agree on exported position");
            Near(world.rotation, fit.TipWorld(right).rotation, "Navigation and alignment must agree on exported orientation");
            bool refused = false;
            try { PhysicalCalibration.Load(candidate); }
            catch (InvalidDataException) { refused = true; }
            Check(refused, "The measured calibration reader must reject a tool-only record.");
        }
        finally
        {
            File.Delete(candidate);
            File.Delete(measured);
            Directory.Delete(directory);
        }
    }

    static bool HasVisibleMesh(Transform root)
    {
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            if (renderer.enabled && renderer.gameObject.activeInHierarchy) return true;
        return false;
    }

    static void Near(Vector3 actual, Vector3 expected, float tolerance, string context)
    {
        Check(Vector3.Distance(actual, expected) <= tolerance,
            context + ": expected " + expected.ToString("F6") + ", got " + actual.ToString("F6"));
    }

    static void Near(Quaternion actual, Quaternion expected, string context)
    {
        Check(Quaternion.Angle(actual, expected) < .1f, context + ": unexpected rotation");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Tool-alignment validation: " + message);
    }
}
