using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public enum AnatomyDisplay { Opaque, Local, Global }
public enum NavigationSignal { Permitted, NearBoundary, Blocked, Advisory, TrackingUnavailable }

/// <summary>Desktop and spatial views of the same navigation controls.</summary>
public sealed partial class NavigationPanel : MonoBehaviour
{
    static readonly Color Surface = new Color32(31, 47, 58, 249);
    static readonly Color ButtonFace = new Color32(48, 70, 83, 255);
    static readonly Color Ink = new Color32(235, 242, 246, 255);
    static readonly Color Muted = new Color32(166, 189, 201, 255);
    static readonly Color Cyan = new Color32(82, 200, 222, 255);
    static readonly Color Green = new Color32(71, 187, 145, 255);
    static readonly Color Amber = new Color32(255, 193, 106, 255);
    const float Width = 1280, Height = 800;

    RectTransform layout, frameRoot;
    GraphicRaycaster raycaster;
    Camera viewer;
    Font font;
    bool spatial;
    int fittedWidth, fittedHeight;
    bool fittedDemoMode;
    EndoscopeDemo demo;
    Text ctContextCaption, shellDisclosure, cutawayCaption;
    Button cutawayButton;
    Text depth, orientation, motion, model, mode, detail, opacityValue, radiusValue;
    Text internalView, shaftView, frustumView, differencesView, physicalView;
    RawImage feed;
    Text noFeed;
    Slider opacity, radius;
    Button[] displays;
    Button[] models;
    Button globalDisplay;
    Image signalFill;

    public static NavigationPanel Create(EndoscopeDemo source, Transform parent, Camera camera,
        RenderTexture image, bool worldSpace)
    {
        var obj = new GameObject("Navigation interface", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        obj.transform.SetParent(parent, false);
        var panel = obj.AddComponent<NavigationPanel>();
        panel.Build(source, camera, image, worldSpace);
        return panel;
    }

    void Build(EndoscopeDemo source, Camera camera, RenderTexture image, bool worldSpace)
    {
        demo = source;
        viewer = camera;
        spatial = worldSpace;
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = spatial ? RenderMode.WorldSpace : RenderMode.ScreenSpaceOverlay;
        canvas.worldCamera = spatial ? viewer : null;
        raycaster = GetComponent<GraphicRaycaster>();
        raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
        var root = (RectTransform)transform;
        frameRoot = CenteredFrame("Navigation frame", root);
        layout = CenteredFrame("Navigation layout", frameRoot);
        if (spatial)
        {
            root.sizeDelta = new Vector2(Width, Height);
            root.localScale = Vector3.one * .00048f;
        }
        if (EventSystem.current == null)
        {
            var events = new GameObject("Navigation input", typeof(EventSystem));
            events.transform.SetParent(parent: transform.parent, worldPositionStays: false);
            if (!spatial) events.AddComponent<InputSystemUIInputModule>();
        }

        if (!spatial)
        {
            Panel("Header", 24, 20, 1232, 76);
            Label("ENDOSCOPIC SURGICAL NAVIGATION", 48, 30, 888, 34, 26, Ink, true);
            Button("Switch to Demo",665,40,157,33,() => SetDemoMode(true));
            Label("NasalSeg P002  /  Virtual tip camera", 48, 64, 650, 22, 15, Muted);
            mode = Label("", 834, 42, 391, 25, 14, Cyan, true, TextAnchor.MiddleRight);
            Label("EXTERNAL NAVIGATION", 48, 106, 575, 29, 18, Ink, true);
            viewOrientation = Label("",48,142,575,22,15,Muted);
            Button("Reset view",513,111,115,27,demo.ResetNavigationView);
            ctContextCaption = Caption(Button("CT layers",279,111,96,27,demo.ToggleCtContext));
            scale = Panel("10 mm scale bar",48,443,44,2,Cyan).rectTransform;
            Label("10 mm",48,418,72,20,13,Ink);
            Label("Cyan: airway   •   Red: synthetic change",320,434,295,23,13,Ink,false,TextAnchor.MiddleRight);
        }
        else
        {
            Panel("External navigation label", 39, 66, 348, 61);
            Label("EXTERNAL NAVIGATION", 56, 73, 316, 22, 18, Ink, true);
            mode = Label("", 56, 99, 322, 18, 13, Cyan, true);
            ctContextCaption = Caption(Button("CT layers",401,76,123,28,demo.ToggleCtContext));
        }

        shellDisclosure = Label("",49,400,561,19,13,Muted);
        const float monitorX = 658, monitorW = 598;
        Panel("Endoscopic monitor", monitorX, 108, monitorW, 388);
        Label("ENDOSCOPIC VIEW", 680, 119, 270, 27, 21, Ink, true);
        Button("View shape",1006,118,111,26,demo.ToggleCircularMonitor);
        Button("Enlarge", 1126, 118, 105, 26, () => SetScreen(focusLayout));
        Panel("Camera image backing", 791.33f, 153, 329.33f, 247, new Color32(10, 16, 22, 255));
        var frame = Rect("Tip camera image", layout, 791.33f, 153, 329.33f, 247);
        feed = frame.gameObject.AddComponent<RawImage>();
        feed.texture = image;
        feed.raycastTarget = false;
        monitorMaterial = new Material(Resources.Load<Shader>("EndoscopeMonitor"));
        feed.material = monitorMaterial;
        SetupReticle(feed);
        differenceBadge = Label("",1128,153,103,91,13,Muted,true);
        differenceBadge.alignment = TextAnchor.UpperLeft;
        noFeed = Label("TIP FEED UNAVAILABLE", 680, 153, 552, 247, 19, Muted, true, TextAnchor.MiddleCenter);

        Label("INSERTION DEPTH", 680, 410, 143, 17, 13, Muted, true);
        Label("ORIENTATION", 835, 410, 132, 17, 13, Muted, true);
        Label("MODEL", 984, 410, 224, 17, 13, Muted, true);
        depth = Label("", 680, 429, 147, 23, 19, Ink, true);
        orientation = Label("", 835, 429, 137, 23, 19, Ink, true);
        model = Label("", 984, 429, 230, 23, 19, Ink, true);
        signalFill = Panel("Motion status strip", 680, 456, 552, 29, ButtonFace);
        motion = Label("", 691, 456, 525, 29, 16, Green, true);
        detail = Label("", 48, 473, 580, 55, 15, Muted);
        detail.alignment = TextAnchor.UpperLeft;

        Panel("Navigation controls", 24, 519, 1232, 256);
        Label("NAVIGATION CONTROLS", 48, 530, 312, 27, 19, Ink, true);
        Button("Review tools", 676, 530, 132, 28, () => SetScreen(reviewLayout));
        Button("Registration", 817, 530, 130, 28, OpenRegistrationPage);
        Button("Reset settings", 957, 530, 142, 28, demo.RestoreNavigationSettings);
        Button(spatial ? "Reposition" : "Reset scope", 1109, 530, 121, 28,
            spatial ? demo.RepositionNavigationPanel : demo.ResetFromPanel);
        Panel("Column divider", 460, 568, 1, 141, ButtonFace);
        Panel("Column divider", 843, 568, 1, 141, ButtonFace);

        Label("ANATOMY VISUALIZATION", 48, 568, 405, 20, 14, Cyan, true);
        displays = new[] {
            Button("Opaque", 48, 594, 118, 31, () => demo.SetAnatomyDisplay(AnatomyDisplay.Opaque)),
            Button("Local X-Ray", 174, 594, 128, 31, () => demo.SetAnatomyDisplay(AnatomyDisplay.Local)),
            Button("Global X-Ray", 310, 594, 129, 31, () => demo.SetAnatomyDisplay(AnatomyDisplay.Global))
        };
        globalDisplay = displays[2];
        Label("Opacity", 48, 638, 106, 20, 15, Ink);
        Label("Window radius", 48, 676, 114, 20, 15, Ink);
        opacity = Slider("Window opacity", 173, 634, 196, 26, 0, .9f, demo.SetNavigationOpacity);
        radius = Slider("Window radius", 173, 673, 196, 26, 6, 20, demo.SetNavigationRadius);
        opacityValue = Label("", 377, 636, 63, 21, 15, Muted, false, TextAnchor.MiddleRight);
        radiusValue = Label("", 377, 676, 63, 21, 15, Muted, false, TextAnchor.MiddleRight);

        Label("MODEL COMPARISON", 480, 568, 340, 20, 14, Cyan, true);
        models = new[] {
            Button("Original CT", 480, 594, 159, 31, () => demo.SetNavigationModel(false)),
            Button("Modified CT", 649, 594, 174, 31, () => demo.SetNavigationModel(true))
        };
        differencesView = Caption(Button("Highlight differences", 480, 635, 343, 31, demo.ToggleNavigationDifferences));
        Label("Known anatomical differences · Simulation only", 480, 677, 345, 21, 13, Muted);

        Label("SCOPE AND TIP VIEW", 864, 568, 342, 20, 14, Cyan, true);
        shaftView = Caption(Button("Show shaft", 864, 594, 171, 31, demo.ToggleNavigationShaft));
        frustumView = Caption(Button("Camera frustum", 1045, 594, 185, 31, demo.ToggleNavigationFrustum));
        internalView = Caption(Button("Internal see-through", 864, 635, 366, 31, demo.ToggleNavigationInternal));
        windowCaption = Caption(Button("ROI boundary",864,674,174,31,demo.ToggleWindowGuide));
        cutawayButton = Button("View cutaway",1046,674,184,31,demo.ToggleViewCutaway);
        cutawayCaption = Caption(cutawayButton);
        Panel("Footer rule", 48, 719, 1182, 1, ButtonFace);
        Label(spatial ? "Right stick: move   •   Trigger + stick: aim   •   Point + trigger: UI   •   A: model   •   B: reset"
            : "W/S: move   •   A/D/R/F: aim   •   M: model   •   T/V: view toggles   •   Space: reset scope   •   P/C: tracking or registration",
            48, 730, 1182, 26, 15, Muted);
        if (spatial)
        {
            Button("Compact view",935,72,143,27,() => SetDemoMode(true));
            DragHandle = Button("Drag panel",1088,72,143,27,() => { }).gameObject;
        }
        BuildReview(image);
        BuildCompact(image);

    }

    public void FitDesktop()
    {
        if (spatial || (Screen.width == fittedWidth && Screen.height == fittedHeight && fittedDemoMode == demoMode)) return;
        fittedDemoMode = demoMode;
        fittedWidth = Screen.width;
        fittedHeight = Screen.height;
        float scale = Mathf.Min(Screen.width / Width, Screen.height / Height);
        frameRoot.localScale = Vector3.one * scale;
        float dx = (Screen.width - Width * scale) * .5f;
        float dy = (Screen.height - Height * scale) * .5f;
        // Pixel positions use the same reference layout as the overlay.
        Rect panel = demoMode ? new Rect(48,162,564,408) : new Rect(24,173,604,292);
        viewer.rect = new Rect((dx+panel.x*scale)/Screen.width,
            (dy+(Height-panel.yMax)*scale)/Screen.height,
            panel.width*scale/Screen.width,panel.height*scale/Screen.height);
    }

    public void Refresh(bool live, bool physical, bool modified, AnatomyDisplay display,
        float depthMm, float angle, float alpha, float radiusMm, bool differencesVisible,
        bool shaftVisible, bool frustumVisible, bool internalVisible, NavigationSignal signal, string details, string clearance)
    {
        Assign(mode, physical ? "RESEARCH MODE · PHYSICAL TRACKING" : "RESEARCH MODE · SIMULATION");
        if (ctContextCaption != null) Assign(ctContextCaption,demo.CtContextVisible ? "Layers: ON" : "Layers: OFF");
        Assign(shellDisclosure,demo.IllustrativeShellVisible ? "Illustrative head shell · not patient-registered" : "");
        cutawayButton.interactable = demo.IllustrativeShellVisible && display == AnatomyDisplay.Local;
        Assign(cutawayCaption,cutawayButton.interactable ? "View cutaway  " + Flag(demo.ViewCutawayEnabled) : "View cutaway  —");
        Assign(depth, live ? $"{depthMm:0.0} mm" : "—");
        Assign(orientation, live ? $"P {lensEuler.x:+0;-0;0}°  Y {lensEuler.y:+0;-0;0}°" : "—");
        Assign(model, modified ? "Modified CT" : "Original CT");
        bool established = clearance.StartsWith("≥",System.StringComparison.Ordinal);
        Assign(detail,"POSITIVE CLEARANCE BOUND   " +
            (established ? clearance : clearance == "Unavailable" ? clearance : "Not established · 0.1 mm evaluation") +
            (string.IsNullOrEmpty(details) ? "" : "\n" + details));
        detail.color = established ? Muted : Amber;
        feed.enabled = live;
        noFeed.enabled = !live;
        string motionText = signal switch {
            NavigationSignal.Blocked => "■  Motion blocked  ·  pose held",
            NavigationSignal.NearBoundary => "▲  Near modeled boundary",
            NavigationSignal.TrackingUnavailable => "▲  Tracking or registration unavailable",
            NavigationSignal.Advisory => "▲  Outside modeled coverage",
            _ => physical ? "●  Within modeled corridor  ·  advisory" : "●  Modeled motion permitted"
        };
        Assign(motion, motionText);
        Color color = signal == NavigationSignal.Permitted ? Green : Amber;
        motion.color = color;
        signalFill.color = Color.Lerp(Surface, color, .14f);
        Assign(focusStatus, $"{depth.text}   /   {orientation.text}   /   {model.text}   /   {motionText}");
        focusStatus.color = color;
        Assign(focusClearance,"Modeled shaft clearance   " + clearance);
        focusFeed.enabled = live;
        focusUnavailable.enabled = !live;
        if (ReviewOpen) RefreshReview();
        if (spatial && !RegistrationPageOpen) RefreshToolOverlayControls();
        for (int i = 0; i < displays.Length; i++) Selected(displays[i], i == (int)display);
        Selected(models[0], !modified);
        Selected(models[1], modified);
        globalDisplay.interactable = !physical;
        opacity.interactable = !physical;
        radius.interactable = display == AnatomyDisplay.Local;
        opacity.SetValueWithoutNotify(alpha);
        radius.SetValueWithoutNotify(radiusMm);
        Assign(opacityValue, physical ? "Portal" : $"{alpha:P0}");
        Assign(radiusValue, $"{radiusMm:0} mm");
        Assign(differencesView, "Highlight differences  " + Flag(differencesVisible));
        Assign(shaftView, "Show shaft  " + Flag(shaftVisible));
        Assign(frustumView, "Camera frustum  " + Flag(frustumVisible));
        Assign(internalView, "Internal see-through  " + Flag(internalVisible));
        if (physicalView != null) Assign(physicalView, "Physical tracking  " + Flag(physical));
        if (compactLayout != null)
        {
            compactFeed.enabled = live;
            compactNoFeed.enabled = !live;
            Assign(compactState,$"{depth.text}   /   {model.text}   /   {motionText}");
            compactState.color = color;
            Assign(compactClearance,(spatial ? "Positive clearance bound\n" : "Positive clearance bound: ") +
                (established || clearance == "Unavailable" ? clearance : "Not established · 0.1 mm"));
            compactClearance.color = established ? Muted : Amber;
            Assign(compactMode,physical ? "DEMO MODE · PHYSICAL TRACKING" : "DEMO MODE · SIMULATION");
            Assign(compactXray,"X-Ray: " + display);
            Assign(compactModel,modified ? "Model: Modified" : "Model: Original");
            if (compactAnatomy != null)
            {
                Assign(compactAnatomy,$"{display} X-Ray  ·  {radiusMm:0} mm" + (demo.IllustrativeShellVisible ? "  ·  Generic head (unregistered)" + (display == AnatomyDisplay.Local && demo.ViewCutawayEnabled ? "  ·  View cutaway" : "") : demo.CtContextVisible ? "  ·  Cropped P002 CT layers" : ""));
            }
            Assign(compactHelpful,spatial && demo.HasConfirmedToolFit && compactLayout.gameObject.activeSelf
                ? demo.ToolOverlayStatus + "\n" + details : details);
        }
    }

    public GraphicRaycaster Raycaster => raycaster;

    static string Flag(bool on) => on ? "ON" : "OFF";
    static void Assign(Text text, string value) { if (text.text != value) text.text = value; }
    static Text Caption(Button button) => button.GetComponentInChildren<Text>();
    static void Selected(Button button, bool selected)
    {
        var colors = button.colors;
        Color normal = selected ? (Color)new Color32(36, 110, 126, 255) : ButtonFace;
        if (colors.normalColor == normal) return;
        colors.normalColor = normal;
        button.colors = colors;
    }

    static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var item = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        item.SetParent(parent, false);
        item.anchorMin = item.anchorMax = item.pivot = new Vector2(0, 1);
        item.anchoredPosition = new Vector2(x, -y);
        item.sizeDelta = new Vector2(w, h);
        return item;
    }

    Image Panel(string name, float x, float y, float w, float h, Color? color = null)
    {
        var image = Rect(name, layout, x, y, w, h).gameObject.AddComponent<Image>();
        image.color = color ?? Surface;
        image.raycastTarget = false;
        return image;
    }

    Text Label(string value, float x, float y, float w, float h, int size, Color color,
        bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        return MakeText(Rect(value.Length == 0 ? "Value" : value, layout, x, y, w, h),
            value, size, color, bold, anchor);
    }

    Text MakeText(RectTransform rect, string value, int size, Color color, bool bold, TextAnchor anchor)
    {
        var text = rect.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.color = color;
        text.alignment = anchor;
        text.text = value;
        text.raycastTarget = false;
        return text;
    }

    Button Button(string title, float x, float y, float w, float h, UnityEngine.Events.UnityAction action)
    {
        var graphic = Panel(title, x, y, w, h, ButtonFace);
        graphic.raycastTarget = true;
        var button = graphic.gameObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        button.transition = Selectable.Transition.ColorTint;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.colors = new ColorBlock { normalColor = ButtonFace, highlightedColor = new Color32(71, 105, 121, 255),
            pressedColor = new Color32(41, 126, 146, 255), selectedColor = ButtonFace, disabledColor = new Color32(44, 54, 61, 160),
            colorMultiplier = 1, fadeDuration = .08f };
        // Tint colors are absolute; the image itself is white.
        graphic.color = Color.white;
        MakeText(Rect("Label", graphic.transform, 1, 0, w - 2, h), title, 15, Ink, true, TextAnchor.MiddleCenter);
        button.onClick.AddListener(action);
        return button;
    }

    Slider Slider(string title, float x, float y, float w, float h, float low, float high,
        UnityEngine.Events.UnityAction<float> action, bool? wholeNumbers = null)
    {
        var hit = Panel(title, x, y, w, h, new Color32(45, 65, 76, 255));
        hit.raycastTarget = true;
        var handleSpace = Rect("Slider track", hit.transform, 7, 2, w - 14, h - 4);
        var handle = Rect("Slider handle", handleSpace, 0, 0, 14, h - 4);
        handle.anchorMin = new Vector2(0,0);
        handle.anchorMax = new Vector2(0,1);
        handle.pivot = new Vector2(.5f,.5f);
        handle.sizeDelta = new Vector2(14,0);
        handle.anchoredPosition = Vector2.zero;
        var grip = handle.gameObject.AddComponent<Image>();
        grip.color = Cyan;
        grip.raycastTarget = false;
        var slider = hit.gameObject.AddComponent<Slider>();
        slider.minValue = low;
        slider.maxValue = high;
        slider.wholeNumbers = wholeNumbers ?? high > 1;
        slider.handleRect = handle;
        slider.targetGraphic = grip;
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.onValueChanged.AddListener(action);
        return slider;
    }
}
