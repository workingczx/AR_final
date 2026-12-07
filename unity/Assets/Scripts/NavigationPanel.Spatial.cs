using UnityEngine;
using UnityEngine.UI;

public sealed partial class NavigationPanel
{
    RectTransform compactLayout, scale;
    Text compactState, compactMode, compactNoFeed, viewOrientation, windowCaption, registrationStatus, differenceBadge;
    RawImage compactFeed;
    readonly System.Collections.Generic.List<GameObject> reticles = new();
    GameObject[] compactControls;
    Material monitorMaterial;
    Vector3 lensEuler;
    CtReviewGrid viewGrid;

    Text compactXray, compactModel, compactAnatomy, compactHelpful;
    readonly System.Collections.Generic.List<(Button button, Text caption, bool bracket)> overlayControls = new();

    void AddToolOverlayButton(bool bracket, float x, float y, float width, float height)
    {
        var button = Button(bracket ? "Bracket overlay" : "Dummy overlay",x,y,width,height,() => {
            if (bracket) demo.SetBracketOverlayEnabled(!demo.BracketOverlayEnabled);
            else demo.SetDummyOverlayEnabled(!demo.DummyOverlayEnabled);
            RefreshToolOverlayControls();
        });
        var caption = Caption(button);
        caption.fontSize = 16;
        overlayControls.Add((button,caption,bracket));
        RefreshToolOverlayControls();
    }

    void RefreshToolOverlayControls()
    {
        foreach (var control in overlayControls)
        {
            control.button.interactable = demo.HasConfirmedToolFit;
            bool enabled = demo.HasConfirmedToolFit && (control.bracket ? demo.BracketOverlayEnabled : demo.DummyOverlayEnabled);
            Assign(control.caption,control.bracket ? (enabled ? "Bracket ON" : "Bracket OFF") : (enabled ? "Dummy ON" : "Dummy OFF"));
            Selected(control.button,enabled);
        }
    }

    void BuildCompact(RenderTexture image)
    {
        RectTransform research = layout;
        compactLayout = layout = CenteredFrame("Spatial monitor and quick controls",frameRoot);
        if (!spatial)
        {
            Panel("Demo header",24,20,1232,70);
            Label("SINUS AR NAVIGATION",48,29,740,34,25,Ink,true);
            Label("NasalSeg P002",48,62,650,20,14,Muted);
            Panel("External navigation heading",24,110,610,52);
            Panel("External navigation footer",24,570,610,68);
            Panel("External navigation left edge",24,162,24,408);
            Panel("External navigation right edge",612,162,22,408);
            Label("EXTERNAL NAVIGATION",48,118,570,28,21,Ink,true);
            compactAnatomy = Label("",48,587,560,23,17,Muted);
            compactHelpful = Label("",48,613,560,20,13,Muted);
        }

        float left = spatial ? 710 : 650;
        Panel("Spatial monitor",left,spatial ? 92 : 110,spatial ? 526 : 606,spatial ? 473 : 528);
        compactMode = Label("",spatial ? 730 : 944,spatial ? 98 : 43,spatial ? 484 : 284,23,13,Cyan,true);
        Label("ENDOSCOPIC VIEW",left+20,spatial ? 130 : 119,268,30,22,Ink,true);
        if (spatial) DragHandle = Button("Drag panel",1091,130,125,30,() => { }).gameObject;
        else Button("Switch to Research",1070,119,164,30,() => SetDemoMode(false));
        Button("Enlarge",spatial ? 996 : 974,spatial ? 130 : 119,86,30,() => SetScreen(focusLayout));
        var feedRect = spatial ? new Rect(757,174,432,324) : new Rect(681,162,544,408);
        Panel("Spatial feed backing",feedRect.x,feedRect.y,feedRect.width,feedRect.height,new Color32(10,16,22,255));
        compactFeed = Rect("Spatial tip feed",layout,feedRect.x,feedRect.y,feedRect.width,feedRect.height).gameObject.AddComponent<RawImage>();
        compactFeed.texture = image;
        compactFeed.material = monitorMaterial;
        compactFeed.raycastTarget = false;
        SetupReticle(compactFeed);
        compactNoFeed = Label("TIP FEED UNAVAILABLE",feedRect.x,feedRect.y,feedRect.width,feedRect.height,23,Muted,true,TextAnchor.MiddleCenter);
        compactState = Label("",left+20,spatial ? 510 : 574,560,28,15,Green,true);
        compactDifference = Label("",left+20,spatial ? 537 : 614,560,21,13,Muted);
        compactClearance = Label("",left+20,spatial ? 640 : 596,spatial ? 282 : 560,spatial ? 47 : 22,13,Muted);
        float actionsX = spatial ? 710 : 24;
        float actionsY = spatial ? 575 : 654;
        float size = spatial ? 119 : 215;
        var controlsBacking = Panel("Quick controls backing",actionsX,actionsY,spatial ? 526 : 1232,58);
        var xray = Button("X-Ray",actionsX+12,actionsY+11,size,34,demo.ToggleExternalFromPanel);
        var model = Button("Model",actionsX+24+size,actionsY+11,size,34,demo.SwitchModelFromPanel);
        compactXray = Caption(xray);
        compactModel = Caption(model);
        compactControls = new[] { controlsBacking.gameObject,xray.gameObject,model.gameObject,
            Button("Reset scope",actionsX+36+2*size,actionsY+11,size,34,demo.ResetFromPanel).gameObject,
            Button("Settings",actionsX+48+3*size,actionsY+11,size,34,() => SetDemoMode(false)).gameObject };
        if (spatial)
        {
            compactHelpful = Label("",730,692,502,51,13,Muted);
            Button("Controls",1125,638,108,31,ToggleCompactControls);
            Button("Reposition",1000,638,117,31,demo.RepositionNavigationPanel);
            var fit = Button("Fit tool",700,746,171,42,demo.ToggleToolAlignmentFromPanel);
            Caption(fit).text = "Fit tool / move bracket";
            AddToolOverlayButton(true,878,746,111,42);
            AddToolOverlayButton(false,996,746,103,42);
            Button("Register manikin",1106,746,130,42,OpenRegistrationPage);
        }
        layout = research;
        SetDemoMode(spatial);
    }

    Text compactDifference, compactClearance;

    static RectTransform Crosshair(RectTransform parent, string title, Color tint)
    {
        var root = Rect(title,parent,0,0,1,1);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f,.5f);
        root.anchoredPosition = Vector2.zero;
        foreach (var dimensions in new[] { new Vector2(34,2),new Vector2(2,34) })
        {
            var part = Rect("Crosshair line",root,0,0,dimensions.x,dimensions.y);
            part.anchorMin = part.anchorMax = part.pivot = new Vector2(.5f,.5f);
            part.anchoredPosition = Vector2.zero;
            var image = part.gameObject.AddComponent<Image>();
            image.color = tint;
            image.raycastTarget = false;
        }
        return root;
    }

    void SetupReticle(RawImage image)
    {
        var cross = Crosshair(image.rectTransform,"Center reticle",new Color(1,1,1,.62f));
        cross.gameObject.SetActive(false);
        reticles.Add(cross.gameObject);
    }

    public bool IsDragHandle(GameObject obj) => obj == DragHandle || obj.name == "Drag panel";

    void ToggleCompactControls()
    {
        bool visible = !compactControls[0].activeSelf;
        foreach (var control in compactControls) control.SetActive(visible);
    }

    public void RefreshLens(bool circular, bool differenceVisible, bool guideVisible,
        Vector3 euler, float orthoSize, Vector3 viewFromPatient, bool live, bool nearLens)
    {
        lensEuler = euler;
        monitorMaterial.SetFloat("_Circular",circular ? 1 : 0);
        var badge = differenceVisible ? "Known difference in view\nSimulation only" : "";
        string warning = nearLens ? "Near modeled surface" : "";
        Assign(differenceBadge,badge + (nearLens ? "\n" + warning : ""));
        foreach (var reticle in reticles) reticle.SetActive(reticleOn && live);
        Assign(focusBadge,(badge+"  "+warning).Replace('\n',' '));
        if (compactDifference != null) Assign(compactDifference,(badge+"  "+warning).Replace('\n',' '));
        Assign(windowCaption,"ROI boundary  " + Flag(guideVisible));
        if (spatial || orthoSize <= 0) return;
        scale.sizeDelta = new Vector2(.01f/(2*orthoSize)*292,2);
        if (viewGrid == null)
        {
            var meta = Resources.Load<TextAsset>("CTReview/P002-grid");
            if (meta != null) viewGrid = JsonUtility.FromJson<CtReviewGrid>(meta.text);
        }
        if (viewGrid == null) return;
        Vector3 from = viewGrid.PatientToVoxel(viewFromPatient) -
            viewGrid.PatientToVoxel(Vector3.zero);
        var x = from.x*viewGrid.spacingMm[0];
        var y = from.y*viewGrid.spacingMm[1];
        var z = from.z*viewGrid.spacingMm[2];
        Assign(viewOrientation,$"View from {(x >= 0 ? "L" : "R")} · {(y >= 0 ? "P" : "A")} · {(z >= 0 ? "S" : "I")}    |    Right-drag to rotate · Scroll to zoom");
    }
}
