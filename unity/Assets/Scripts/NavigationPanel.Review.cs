using UnityEngine;
using UnityEngine.UI;

public sealed partial class NavigationPanel
{
    enum ReviewPage { Slices, Session, Guide, Registration, Camera }
    static readonly string[] Planes = { "Axial", "Coronal", "Sagittal" };
    readonly Texture2D[] atlases = new Texture2D[3];
    RectTransform focusLayout, reviewLayout, slicesPage, sessionPage, guidePage, registrationPage, cameraPage;
    RectTransform toolFitLayout, previousToolFitScreen;
    RectTransform reviewBackground;
    Text activeManikinAlignment;
    Button frontPose, depthFollow, controllerFilterButton, predictionButton;
    Button beginManual, beginLandmarks, fitProbe, undoLandmark, cancelAlignment, confirmAlignment;
    Button fileTracking, reloadCalibration;
    Text toolFitTitle, toolFitMessage, fitFirstHeading, fitFirstHelp, fitFineHeading, fitFineHelp, fitFinishHelp;
    RawImage focusFeed, sliceImage;
    Text focusStatus, focusBadge, focusClearance, focusUnavailable, sliceIndex, recordingCaption, historyCaption, labelsCaption, reviewStatus;
    Button[] reviewTabs, planeTabs;
    ReviewPage currentPage;
    int plane, sample = 10;
    Slider sliceSlider;
    Text sliceOffset;
    CtReviewGrid ctGrid;
    RectTransform tipCrosshair;
    Text lensSettings, reticleSetting;
    Slider fieldOfView, lensLight;
    bool reticleOn, demoMode;
    readonly Text[] directions = new Text[4];
    Text fovValue, lightValue;
    Button calibratedFov;
    RawImage lensPreview;
    Text lensUnavailable;

    public GameObject DragHandle { get; private set; }
    public bool ReviewOpen => reviewLayout != null && reviewLayout.gameObject.activeSelf;
    public bool Expanded => focusLayout != null && focusLayout.gameObject.activeSelf;
    public bool RegistrationPageOpen => ReviewOpen && currentPage == ReviewPage.Registration;

    static RectTransform CenteredFrame(string name, Transform parent)
    {
        var frame = Rect(name,parent,0,0,Width,Height);
        frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f,.5f);
        frame.anchoredPosition = Vector2.zero;
        return frame;
    }

    void BuildReview(RenderTexture image)
    {
        RectTransform normal = layout;
        focusLayout = layout = CenteredFrame("Expanded monitor",frameRoot);
        Panel("Monitor background",24,20,1232,756,Surface);
        Label("ENDOSCOPIC VIEW",48,30,560,40,26,Ink,true);
        Label("VIRTUAL TIP CAMERA",48,70,230,24,15,Cyan,true);
        focusBadge = Label("",300,70,530,24,15,Muted,true);
        Button("View shape",890,38,133,34,demo.ToggleCircularMonitor);
        Button("Back to navigation",1039,38,191,34,CloseExtraView);
        Panel("Feed background",48,108,1182,586,new Color32(10,16,22,255));
        focusFeed = Rect("Expanded tip camera image",layout,248.33f,108,781.33f,586)
            .gameObject.AddComponent<RawImage>();
        focusFeed.texture = image;
        focusFeed.raycastTarget = false;
        focusFeed.material = monitorMaterial;
        SetupReticle(focusFeed);
        focusUnavailable = Label("TIP FEED UNAVAILABLE",48,108,1182,586,25,Muted,true,TextAnchor.MiddleCenter);
        focusStatus = Label("",48,713,750,34,19,Green,true);
        focusClearance = Label("",814,713,416,34,16,Muted,false,TextAnchor.MiddleRight);
        focusLayout.gameObject.SetActive(false);

        reviewLayout = layout = CenteredFrame("Review tools",frameRoot);
        reviewBackground = Panel("Review background",24,20,1232,756,new Color(Surface.r,Surface.g,Surface.b,1)).rectTransform;
        Label("DEMO REVIEW",48,33,650,39,26,Ink,true);
        Button("Back to navigation",1039,38,191,34,CloseExtraView);
        reviewTabs = new[] {
            Button("CT slices",48,85,175,37,() => ShowPage(ReviewPage.Slices)),
            Button("Session",233,85,175,37,() => ShowPage(ReviewPage.Session)),
            Button("Quick guide",418,85,175,37,() => ShowPage(ReviewPage.Guide)),
            Button("Registration",603,85,175,37,() => ShowPage(ReviewPage.Registration)),
            Button("Camera",788,85,175,37,() => ShowPage(ReviewPage.Camera))
        };

        slicesPage = layout = CenteredFrame("CT slices page",reviewLayout);
        Panel("CT image backing",48,141,578,601,new Color32(10,16,22,255));
        sliceImage = Rect("P002 slice",layout,48,151,578,578).gameObject.AddComponent<RawImage>();
        sliceImage.raycastTarget = false;
        tipCrosshair = Crosshair(sliceImage.rectTransform,"Tip projection",Cyan);
        tipCrosshair.gameObject.SetActive(false);
        directions[0] = Label("",56,419,24,33,18,Cyan,true,TextAnchor.MiddleCenter);
        directions[1] = Label("",594,419,24,33,18,Cyan,true,TextAnchor.MiddleCenter);
        directions[2] = Label("",325,151,24,28,18,Cyan,true,TextAnchor.MiddleCenter);
        directions[3] = Label("",325,701,24,28,18,Cyan,true,TextAnchor.MiddleCenter);
        Label("ORIGINAL P002 CT",660,151,540,34,22,Ink,true);
        Label("Cyan marks the selected nasal passage.",660,195,540,30,18,Muted);
        planeTabs = new[] {
            Button("Axial",660,248,166,38,() => SelectPlane(0)),
            Button("Coronal",838,248,166,38,() => SelectPlane(1)),
            Button("Sagittal",1016,248,166,38,() => SelectPlane(2))
        };
        sliceSlider = Slider("Slice position",660,319,518,31,0,19,
            value => { sample = Mathf.RoundToInt(value); UpdateSlice(); UpdateTipCrosshair(); });
        sliceSlider.SetValueWithoutNotify(sample);
        sliceIndex = Label("",660,361,518,34,20,Ink,true);
        Label("20 evenly spaced review slices per plane",660,414,518,28,16,Muted);
        Button("Jump to scope tip",660,451,228,38,JumpToTip);
        sliceOffset = Label("",660,502,518,72,16,Muted);
        sliceOffset.alignment = TextAnchor.UpperLeft;

        sessionPage = layout = CenteredFrame("Session page",reviewLayout);
        Label("SESSION REVIEW",48,153,1150,35,22,Ink,true);
        historyCaption = Caption(Button("Tip trail",48,222,352,46,demo.ToggleScopeHistory));
        labelsCaption = Caption(Button("Anatomy labels",414,222,352,46,demo.ToggleAnatomyLabels));
        Button("Clear tip trail",780,222,352,46,demo.ClearScopeHistory);
        recordingCaption = Caption(Button("Start recording",48,291,352,46,demo.ToggleSessionRecording));
        Button("Export CSV",414,291,352,46,demo.ExportSessionRecording);
        Button("Save screenshot",780,291,352,46,() => {
            CloseExtraView();
            demo.SaveNavigationScreenshot();
        });
        Label("Recording captures timestamped accepted or tracked poses, display settings and motion state.",48,365,1140,36,18,Muted);
        Label("Exports are stored under the app's persistent data directory.",48,407,1140,36,18,Muted);
        reviewStatus = Label("",48,489,1140,140,18,Cyan);
        reviewStatus.alignment = TextAnchor.UpperLeft;

        guidePage = layout = CenteredFrame("Guide page",reviewLayout);
        Label("QUICK GUIDE",48,151,1160,40,24,Ink,true);
        GuideLine(216,"Start at the entry","Advance slowly while watching the external tip and the internal camera together.");
        GuideLine(320,"Compare the views","Try Local X-Ray and the frustum. Then switch to Modified CT to show the synthetic difference.");
        GuideLine(424,"Read motion feedback","Amber indicates a rejected simulated move or an advisory. Rejected simulation keeps the last pose.");
        GuideLine(528,"Review or reset","Use the session tools for trails and exports. Back to navigation returns to the live combined view.");
        Label(spatial ? "Right stick: insert / retract   •   Hold right trigger + stick: aim   •   Point and trigger: select"
            : "W/S: insert / retract   •   A/D/R/F: aim   •   F11: enlarge feed   •   Tab: review   •   Esc: return",
            48,656,1182,38,16,Muted);

        registrationPage = layout = CenteredFrame("Registration page",reviewLayout);
        if (spatial) BuildManikinRegistrationCard();
        else
        {
            Label("PHYSICAL REGISTRATION",48,151,1160,40,24,Ink,true);
            physicalView = Caption(Button("Physical tracking",48,221,325,46,demo.ToggleNavigationPhysical));
            Button("Reload / re-register",389,221,280,46,demo.RegisterFromPanel);
            Label("Use a measured calibration in the current tracking session.",48,309,1150,30,18,Muted);
            Label("The virtual case remains available without a registered physical model.",48,351,1150,30,18,Muted);
            registrationStatus = Label("",48,410,1150,85,18,Cyan,false,TextAnchor.UpperLeft);
        }
        cameraPage = layout = CenteredFrame("Camera page",reviewLayout);
        Label("VIRTUAL LENS SETTINGS",48,151,1160,40,24,Ink,true);
        Label("Horizontal FOV",48,232,175,35,19,Ink);
        fieldOfView = Slider("Horizontal FOV",229,231,255,32,45,110,demo.SetLensFov);
        fovValue = Label("",496,232,70,35,18,Cyan,true);
        Label("Light intensity",48,296,175,35,19,Ink);
        lensLight = Slider("Lens light",229,294,255,32,.35f,1.65f,demo.SetLensLight,false);
        lightValue = Label("",496,296,70,35,18,Cyan,true);
        lensSettings = Label("",48,356,530,56,17,Muted);
        reticleSetting = Caption(Button("Center reticle",48,422,249,40,() => reticleOn = !reticleOn));
        Button("Reset to virtual default",48,479,226,39,demo.ResetLensToVirtualDefault);
        calibratedFov = Button("Use calibrated FOV",288,479,226,39,demo.UseCalibratedLensFov);
        Label("The center reticle marks the optical axis.",48,543,545,34,16,Muted);
        Label("LIVE LENS PREVIEW",628,225,570,31,18,Cyan,true);
        Panel("Lens preview background",628,265,584,438,new Color32(10,16,22,255));
        lensPreview = Rect("Live lens preview",layout,628,265,584,438).gameObject.AddComponent<RawImage>();
        lensPreview.texture = image;
        lensPreview.material = monitorMaterial;
        lensPreview.raycastTarget = false;
        SetupReticle(lensPreview);
        lensUnavailable = Label("TIP FEED UNAVAILABLE",628,265,584,438,20,Muted,true,TextAnchor.MiddleCenter);
        lensUnavailable.enabled = false;

        if (spatial)
        {
            toolFitLayout = layout = CenteredFrame("Tool fitting", frameRoot);
            Panel("Tool fit prompt", 676, 80, 568, 487, Surface);
            toolFitTitle = Label("", 698, 94, 524, 41, 28, Ink, true);
            toolFitMessage = Label("", 698, 138, 524, 66, 19, Cyan, false, TextAnchor.UpperLeft);
            fitFirstHeading = Label("", 698, 210, 524, 32, 23, Ink, true);
            fitFirstHelp = Label("", 698, 245, 524, 60, 20, Ink, false, TextAnchor.UpperLeft);
            fitFineHeading = Label("", 698, 309, 524, 32, 23, Cyan, true);
            fitFineHelp = Label("", 698, 345, 524, 116, 20, Ink, false, TextAnchor.UpperLeft);
            Panel("Fit controls divider", 698, 473, 524, 1, ButtonFace);
            fitFinishHelp = Label("", 698, 485, 524, 68, 20, Ink, false, TextAnchor.UpperLeft);
            toolFitLayout.gameObject.SetActive(false);
        }
        layout = normal;
        reviewLayout.gameObject.SetActive(false);
        ShowPage(ReviewPage.Slices);
    }

    void GuideLine(float y, string heading, string text)
    {
        Label(heading,48,y,1160,31,21,Cyan,true);
        Label(text,48,y+34,1160,31,17,Ink);
    }

    void BuildManikinRegistrationCard()
    {
        // Keep the opposite half of the headset view open for the physical print.
        Panel("Manikin registration card",650,140,592,640,Surface);
        Label("Register the printed manikin",672,152,548,38,26,Ink,true);
        activeManikinAlignment = Label("",672,194,548,56,19,Cyan,true,TextAnchor.UpperLeft);

        beginManual = Button("Align by eye",672,254,254,44,demo.BeginManualManikinAlignment);
        beginLandmarks = Button("Probe landmarks",940,254,280,44,demo.BeginLandmarkManikinAlignment);
        if (demo.HybridBuild)
        {
            frontPose = Button("Face me",672,308,254,40,demo.FacePrintTowardMe);
            depthFollow = Button("Depth follow: ON",940,308,280,40,demo.ToggleDepthFollow);
            Label("Align by eye: right grip moves or turns the whole print.\nFace me: point the nose toward you. Confirm to follow.",672,352,548,50,18,Ink,false,TextAnchor.UpperLeft);
        }
        else {
        Label("By eye",672,310,548,25,19,Ink,true);
        Label("Hold the right grip and move or turn the controller.\nRelease and compare the print from the front and side.",
            672,338,548,55,19,Ink,false,TextAnchor.UpperLeft);
        }
        Label(demo.HybridBuild ? "Hybrid · probe B1–B4, then follow depth via USB" : "With the probe",672,400,548,25,19,Ink,true);
        Label("Seat the tip on B1, B2, then B3. Squeeze the right trigger\naway from the panel at each point. Use B4 to check the fit.",
            672,428,548,55,19,Ink,false,TextAnchor.UpperLeft);

        Panel("Registration status divider",672,492,548,1,ButtonFace);
        registrationStatus = Label("",672,498,548,84,18,Cyan,false,TextAnchor.UpperLeft);
        controllerFilterButton = Button("Filter",672,584,254,39,demo.CycleControllerFilter);
        predictionButton = Button("Lead",940,584,280,39,demo.ToggleControllerPrediction);
        Caption(controllerFilterButton).fontSize = Caption(predictionButton).fontSize = 18;
        fitProbe = Button("Fit tool",672,631,121,43,demo.FitManikinProbe);
        undoLandmark = Button("Undo",802,631,113,43,demo.UndoManikinLandmark);
        cancelAlignment = Button("Cancel",924,631,127,43,demo.CancelManikinAlignment);
        confirmAlignment = Button("Confirm",1060,631,160,43,demo.ConfirmManikinAlignment);
        Label("Fitted tool overlays",672,681,172,39,17,Muted);
        AddToolOverlayButton(true,847,681,178,39);
        AddToolOverlayButton(false,1034,681,186,39);
        Panel("Calibration file divider",672,727,548,1,ButtonFace);
        fileTracking = Button("Physical tracking",672,734,240,36,demo.ToggleNavigationPhysical);
        physicalView = Caption(fileTracking);
        reloadCalibration = Button("Reload from file",924,734,296,36,demo.RegisterFromPanel);
        Caption(undoLandmark).text = "Undo · L grip";
        Caption(cancelAlignment).text = "Cancel · Y";
        Caption(confirmAlignment).text = "Confirm · X";
        foreach (var action in new[] { beginManual, beginLandmarks, fitProbe, undoLandmark, cancelAlignment, confirmAlignment })
            Caption(action).fontSize = 18;
    }

    public void RefreshManikinRegistrationPage()
    {
        if (!RegistrationPageOpen) return;
        if (!spatial) { Assign(registrationStatus,demo.RegistrationStatus); return; }
        RefreshToolOverlayControls();
        Assign(activeManikinAlignment,demo.ActiveManikinAlignmentLabel);
        Assign(registrationStatus,demo.ManikinAlignmentStatus);
        bool editing = demo.IsEditingManikinAlignment;
        Assign(Caption(controllerFilterButton),"Filter · " + demo.ControllerFilterLabel);
        Assign(Caption(predictionButton),demo.PredictionEnabled ? "Lead · 8 ms max" : "Lead · Off");
        controllerFilterButton.interactable = !editing;
        predictionButton.interactable = !editing && demo.PredictionAvailable;
        beginManual.interactable = beginLandmarks.interactable = !editing;
        if (frontPose!=null)
        {
            frontPose.interactable=demo.ManualDraft;
            depthFollow.interactable=!editing;
            Assign(Caption(depthFollow),demo.FollowingDepth ? "Depth follow: ON" : "Depth follow: OFF");
        }
        fitProbe.interactable = !editing || demo.NeedsManikinProbeFit;
        undoLandmark.interactable = demo.CanUndoManikinLandmark;
        cancelAlignment.interactable = editing;
        confirmAlignment.interactable = demo.CanConfirmManikinAlignment;
        fileTracking.interactable = reloadCalibration.interactable = !editing;
    }

    public void ShowToolAlignment(ToolAlignmentFit.Phase phase, string message)
        => ShowToolAlignment(phase, message, ToolAlignmentFit.FineMode.Move);

    public void ShowToolAlignment(ToolAlignmentFit.Phase phase, string message, ToolAlignmentFit.FineMode mode)
    {
        if (toolFitLayout == null) return;
        if (phase == ToolAlignmentFit.Phase.Hidden)
        {
            if (toolFitLayout.gameObject.activeSelf) SetScreen(previousToolFitScreen ?? NormalScreen);
            previousToolFitScreen = null;
            return;
        }
        if (!toolFitLayout.gameObject.activeSelf)
        {
            previousToolFitScreen = ReviewOpen ? reviewLayout : Expanded ? focusLayout : NormalScreen;
            SetScreen(toolFitLayout);
        }
        bool locked = phase == ToolAlignmentFit.Phase.Confirmed;
        bool turn = mode == ToolAlignmentFit.FineMode.Turn;
        Assign(toolFitTitle, locked ? "Check the fit" : "Fit the mount and scope");
        Assign(toolFitMessage, message);
        Assign(fitFirstHeading, locked ? "1. Relax and regrip" : "1. Move the bracket and dummy together");
        Assign(fitFirstHelp, locked
            ? "Turn the real tool slowly. Check the bracket, tip and\nshaft from a second angle."
            : "Keep the right hand still. Hold the left trigger and\nmove or turn your left hand. Release to keep the fit.");
        string overlay = demo.BracketOverlayEnabled ? (demo.DummyOverlayEnabled ? "Both" : "Bracket only") :
            (demo.DummyOverlayEnabled ? "Dummy only" : "Hidden");
        Assign(fitFineHeading, locked ? "2. Choose an overlay   ·   " + overlay : turn ? "2. Fine adjustment   TURN" : "2. Fine adjustment   MOVE");
        Assign(fitFineHelp, locked
            ? "Press X again to change the overlay.\nBoth → Bracket → Dummy → Hidden"
            : turn
                ? "Left stick sideways turns the shaft left or right.\nUp/down tilts it about the center of the mount.\nRight stick up/down adjusts depth. Sideways rolls.\nClick the left stick for MOVE."
                : "Left stick moves the bracket sideways or up/down.\nRight stick up/down adjusts depth. Sideways rolls.\nClick the left stick for TURN.");
        Assign(fitFinishHelp, locked
            ? "Click the left stick to move both parts again.\nPress Y to close and keep this display setting."
            : "Left grip toggles the tip and shaft guide.\nPress X to confirm or Y to cancel.");
    }

    void SetScreen(RectTransform screen)
    {
        if (toolFitLayout != null) toolFitLayout.gameObject.SetActive(screen == toolFitLayout);
        layout.gameObject.SetActive(screen == layout);
        focusLayout.gameObject.SetActive(screen == focusLayout);
        reviewLayout.gameObject.SetActive(screen == reviewLayout);
        if (compactLayout != null) compactLayout.gameObject.SetActive(screen == compactLayout);
        if (screen == reviewLayout && currentPage == ReviewPage.Slices) UpdateSlice();
    }

    RectTransform NormalScreen => demoMode ? compactLayout : layout;
    public void ToggleExpanded() => SetScreen(Expanded ? NormalScreen : focusLayout);
    public void ToggleReview() => SetScreen(ReviewOpen ? NormalScreen : reviewLayout);
    public void CloseExtraView() => SetScreen(NormalScreen);
    void SetDemoMode(bool enabled)
    {
        demoMode = enabled;
        CloseExtraView();
    }

    public void OpenRegistrationPage() { SetScreen(reviewLayout); ShowPage(ReviewPage.Registration); }

    void ShowPage(ReviewPage page)
    {
        currentPage = page;
        slicesPage.gameObject.SetActive(page == ReviewPage.Slices);
        sessionPage.gameObject.SetActive(page == ReviewPage.Session);
        guidePage.gameObject.SetActive(page == ReviewPage.Guide);
        registrationPage.gameObject.SetActive(page == ReviewPage.Registration);
        if (spatial) reviewBackground.sizeDelta = new Vector2(1232,page == ReviewPage.Registration ? 110 : 756);
        cameraPage.gameObject.SetActive(page == ReviewPage.Camera);
        for (int i = 0; i < reviewTabs.Length; i++) Selected(reviewTabs[i],i == (int)page);
        if (ReviewOpen && page == ReviewPage.Slices) UpdateSlice();
        if (ReviewOpen && page == ReviewPage.Camera) RefreshReview();
        if (page == ReviewPage.Registration) RefreshManikinRegistrationPage();
    }

    void SelectPlane(int value)
    {
        plane = value;
        if (demo.TryGetPatientTip(out _)) JumpToTip();
        else UpdateSlice();
    }

    bool LoadCtGrid()
    {
        if (ctGrid != null) return true;
        var metadata = Resources.Load<TextAsset>("CTReview/P002-grid");
        if (metadata != null) ctGrid = JsonUtility.FromJson<CtReviewGrid>(metadata.text);
        return ctGrid != null;
    }

    void JumpToTip()
    {
        if (!LoadCtGrid() || !demo.TryGetPatientTip(out Vector3 tip))
        {
            UpdateTipCrosshair();
            return;
        }
        sample = ctGrid.NearestSample(plane,tip,out _,out _);
        sliceSlider.SetValueWithoutNotify(sample);
        UpdateSlice();
        UpdateTipCrosshair();
    }

    void UpdateSlice()
    {
        if (atlases[plane] == null)
        {
            TextAsset asset = Resources.Load<TextAsset>("CTReview/P002-" + Planes[plane]);
            if (asset == null) { Assign(sliceIndex,"Slice atlas unavailable"); return; }
            var texture = new Texture2D(2,2) { wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(asset.bytes,true)) { Destroy(texture); return; }
            atlases[plane] = texture;
        }
        sliceImage.texture = atlases[plane];
        sliceImage.uvRect = new Rect((sample % 5) / 5f, (3 - sample / 5) / 4f, .2f, .25f);
        Assign(sliceIndex,$"{Planes[plane]}  /  {sample + 1:00} of 20");
        for (int i = 0; i < planeTabs.Length; i++) Selected(planeTabs[i],i == plane);
        if (LoadCtGrid() && ctGrid.orientationEdges?.Length == 12)
            for (int i = 0; i < directions.Length; i++) Assign(directions[i],ctGrid.orientationEdges[plane*4+i]);
    }

    void UpdateTipCrosshair()
    {
        if (!LoadCtGrid() || !demo.TryGetPatientTip(out Vector3 tip))
        {
            tipCrosshair.gameObject.SetActive(false);
            Assign(sliceOffset,"Tip projection unavailable.");
            return;
        }
        Vector3 voxel = ctGrid.PatientToVoxel(tip);
        if (!ctGrid.Contains(voxel) || !ctGrid.TryProject(plane,tip,out Vector2 uv))
        {
            tipCrosshair.gameObject.SetActive(false);
            Assign(sliceOffset,"Tip is outside the P002 CT volume.");
            return;
        }
        tipCrosshair.anchorMin = tipCrosshair.anchorMax = new Vector2(uv.x,1-uv.y);
        tipCrosshair.anchoredPosition = Vector2.zero;
        tipCrosshair.gameObject.SetActive(true);
        float offset = Mathf.Abs(ctGrid.OffsetFromSlice(plane,sample,voxel));
        Assign(sliceOffset,$"Tip projection · {offset:0.00} mm to the displayed preview plane.");
    }

    void RefreshReview()
    {
        if (currentPage == ReviewPage.Slices) UpdateTipCrosshair();
        if (currentPage == ReviewPage.Camera)
        {
            fieldOfView.SetValueWithoutNotify(demo.CurrentLensFov);
            lensLight.SetValueWithoutNotify(demo.LensLight);
            Assign(fovValue,$"{demo.CurrentLensFov:0}°");
            Assign(lightValue,$"{demo.LensLight:P0}");
            Assign(lensSettings,"FOV source: " + demo.LensFovSource);
            calibratedFov.interactable = demo.HasMeasuredFov;
            bool live = demo.TryGetPatientTip(out _);
            lensPreview.enabled = live;
            lensUnavailable.enabled = !live;
            Assign(reticleSetting,"Center reticle  " + Flag(reticleOn));
        }
        if (currentPage == ReviewPage.Registration) RefreshManikinRegistrationPage();
        if (currentPage != ReviewPage.Session) return;
        Assign(historyCaption,"Tip trail  " + Flag(demo.ScopeHistoryVisible));
        Assign(labelsCaption,"Anatomy labels  " + Flag(demo.AnatomyLabelsVisible));
        Assign(recordingCaption,demo.SessionRecording ? "Stop recording" : "Start recording");
        Assign(reviewStatus,demo.SessionStatus);
    }

    void OnDestroy()
    {
        if (monitorMaterial != null)
        {
            if (Application.isPlaying) Destroy(monitorMaterial);
            else DestroyImmediate(monitorMaterial);
        }
        foreach (var texture in atlases)
            if (texture != null) Destroy(texture);
    }
}
