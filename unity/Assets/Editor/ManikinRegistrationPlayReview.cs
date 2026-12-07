using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

// Exercise the same panel callbacks and pose consumers as the headset, using synthetic grip poses.
public static class ManikinRegistrationPlayReview
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Vector3[] Landmarks = {
        new Vector3(-.050582034f,-.031467436f,-.099926729f), new Vector3(.103766693f,-.086015673f,-.025087165f),
        new Vector3(-.153481185f,-.132482690f,.038665057f), new Vector3(.000867542f,-.163595388f,.130586059f)
    };

    public static void Run(EndoscopeDemo demo, Action<bool,string> require)
    {
        var fixture = new GameObject("Synthetic headset registration review");
        var original = Field<NavigationPanel>(demo,"navigation");
        var calibration = Field<PhysicalCalibration>(demo,"loadedCalibration");
        try
        {
            var panel = NavigationPanel.Create(demo,fixture.transform,Field<Camera>(demo,"mainCamera"),
                Field<RenderTexture>(demo,"tipImage"),true);
            typeof(EndoscopeDemo).GetField("navigation",Private).SetValue(demo,panel);
            typeof(EndoscopeDemo).GetField("loadedCalibration",Private).SetValue(demo,null);
            Click(panel,"Register manikin");
            require(panel.RegistrationPageOpen && ButtonOn(panel,"Align by eye").IsInteractable() &&
                    ButtonOn(panel,"Probe landmarks").IsInteractable(),
                "The spatial Registration page exposes both manual and probe alignment");
            CheckManual(demo,panel,require);
            CheckFileProbe(demo,panel,require);
            Vector3 tipOffset = new Vector3(.014f,-.032f,.109f);
            CheckProbe(demo,panel,tipOffset,require);
            CheckLandmarks(demo,panel,tipOffset,require);
            Call(demo,"TrackingOriginChanged",(object)null);
            require(!Field<bool>(demo,"physicalRequested") && !Field<Transform>(demo,"patientRoot").gameObject.activeSelf &&
                    demo.ActiveManikinAlignmentLabel.StartsWith("NO ACTIVE",StringComparison.Ordinal),
                "A tracking-origin change invalidates the registered pose and hides the old overlay");
        }
        finally
        {
            typeof(EndoscopeDemo).GetField("navigation",Private).SetValue(demo,original);
            typeof(EndoscopeDemo).GetField("loadedCalibration",Private).SetValue(demo,calibration);
            UnityEngine.Object.Destroy(fixture);
        }
    }

    static void CheckManual(EndoscopeDemo demo, NavigationPanel panel, Action<bool,string> require)
    {
        Click(panel,"Align by eye");
        require(demo.IsEditingManikinAlignment && demo.CanConfirmManikinAlignment, "Manual placement starts without a probe");
        var patient = Field<Transform>(demo,"patientRoot");
        var center = Field<PrintedBasePreview>(demo,"printedBase").BaseCenterLocal;
        Vector3 startCenter = patient.TransformPoint(center);
        Quaternion startRotation = patient.rotation;
        var start = new Pose(new Vector3(.12f,.53f,-.2f),Quaternion.identity);
        var shift = new Vector3(.06f,-.03f,.04f);
        var turn = Quaternion.Euler(18,-33,25);
        Call(demo,"ApplyManualGrip",start,true,true);
        Call(demo,"ApplyManualGrip",new Pose(start.position+shift,turn),true,true);
        require(Near(patient.TransformPoint(center),startCenter+shift) && SameRotation(patient.rotation,turn*startRotation),
            "Manual grip applies translation and three-axis rotation around the base center");
        Pose accepted = new Pose(patient.position,patient.rotation);
        Call(demo,"ApplyManualGrip",Pose.identity,true,false);
        require(AtPose(patient,accepted), "Releasing the grip holds the placed assembly");
        Click(panel,"Confirm");
        require(demo.ActiveManikinAlignmentLabel.StartsWith("BY EYE",StringComparison.Ordinal) &&
                !Field<bool>(demo,"physicalRequested"), "By-eye alignment keeps scope motion simulated without a calibrated probe");
        Click(panel,"Align by eye");
        Call(demo,"ApplyManualGrip",start,true,true);
        Call(demo,"ApplyManualGrip",new Pose(start.position+2*shift,turn),true,true);
        require(!AtPose(patient,accepted), "A second manual draft can be moved before cancellation");
        Click(panel,"Cancel");
        require(AtPose(patient,accepted) && !demo.IsEditingManikinAlignment && demo.ActiveManikinAlignmentLabel.StartsWith("BY EYE",StringComparison.Ordinal),
            "Cancelling restores the previous active by-eye placement");
    }

    static void CheckFileProbe(EndoscopeDemo demo, NavigationPanel panel, Action<bool,string> require)
    {
        var slot = typeof(EndoscopeDemo).GetField("loadedCalibration",Private);
        var original = (PhysicalCalibration)slot.GetValue(demo);
        var patient = Field<Transform>(demo,"patientRoot");
        Pose active = new Pose(patient.position,patient.rotation);
        var oldWorld = new Pose(new Vector3(2.1f,-1.3f,1.8f),Quaternion.Euler(-41,12,-18));
        var measuredTip = new Pose(new Vector3(-.015f,.023f,.094f),Quaternion.Euler(17,29,-11));
        var fixture = new PhysicalCalibration {
            schemaVersion=1, units="metres", synthetic=false, provenance="In-memory measured-file path test",
            patientToWorld=CalibrationPoseFor(oldWorld), trackerToTip=CalibrationPoseFor(measuredTip),
            scope=Field<ScopeMotion>(demo,"motion").Dimensions
        };
        fixture.Validate();
        try
        {
            slot.SetValue(demo,fixture);
            Click(panel,"Probe landmarks");
            require(demo.CanCaptureManikinLandmark && demo.ManikinAlignmentStatus.Contains("B1") &&
                    !demo.NeedsManikinProbeFit && AtPose(patient,active) && !AtPose(patient,oldWorld),
                "A measured calibration opens B1 directly and leaves its earlier patient-to-world pose unused");
            object[] probeArgument = { Pose.identity };
            bool available = (bool)typeof(EndoscopeDemo).GetMethod("GetProbe",Private).Invoke(demo,probeArgument);
            Pose actualTip = (Pose)probeArgument[0];
            require(available && Near(actualTip.position,measuredTip.position) && SameRotation(actualTip.rotation,measuredTip.rotation),
                "The measured-file path supplies both translation and rotation of the tracker-to-tip offset");
            var freshWorld = new Pose(new Vector3(.31f,.64f,-.28f),Quaternion.Euler(22,-17,31));
            for (int i=0;i<3;i++)
            {
                var gripRotation = Quaternion.Euler(9+18*i,-24+12*i,31-14*i);
                Record(demo,freshWorld.position+freshWorld.rotation*Landmarks[i],gripRotation,measuredTip.position);
            }
            require(AtPose(patient,freshWorld) && !demo.CanConfirmManikinAlignment && demo.ManikinAlignmentStatus.Contains("B4"),
                "Captures with the file tip recover the newly measured world pose and still require a held-out B4");
            Click(panel,"Cancel");

            fixture.synthetic=true;
            fixture.Validate();
            Click(panel,"Probe landmarks");
            require(demo.NeedsManikinProbeFit && !demo.CanCaptureManikinLandmark && AtPose(patient,active),
                "The same calibration marked synthetic requires Fit tool and cannot supply a physical probe");
        }
        finally
        {
            if (demo.IsEditingManikinAlignment) demo.CancelManikinAlignment();
            slot.SetValue(demo,original);
        }
        require(AtPose(patient,active) && demo.ActiveManikinAlignmentLabel.StartsWith("BY EYE",StringComparison.Ordinal),
            "The calibration-file trials restore the preexisting placement and method");
    }

    static CalibrationPose CalibrationPoseFor(Pose pose) => new CalibrationPose {
        position=new[]{pose.position.x,pose.position.y,pose.position.z},
        rotationXyzw=new[]{pose.rotation.x,pose.rotation.y,pose.rotation.z,pose.rotation.w}
    };

    static void CheckProbe(EndoscopeDemo demo, NavigationPanel panel, Vector3 tipOffset, Action<bool,string> require)
    {
        Click(panel,"Probe landmarks");
        require(demo.NeedsManikinProbeFit && ButtonOn(panel,"Fit tool").interactable && !demo.CanCaptureManikinLandmark,
            "A missing probe requests Fit tool and prevents landmark capture");
        Click(panel,"Cancel");
        var fit = Field<ToolAlignmentFit>(demo,"toolFit");
        fit.BeginFit(Pose.identity,new Pose(Vector3.left,Quaternion.identity));
        require(fit.Confirm(true,true), "Synthetic tracked controller poses can confirm a visual fit");
        fit.Close();
        Click(panel,"Probe landmarks");
        var pivot = new Vector3(.22f,.79f,-.38f);
        var orientations = new[] {Quaternion.identity,Quaternion.Euler(32,0,0),Quaternion.Euler(0,-45,0),
            Quaternion.Euler(12,28,20),Quaternion.Euler(-23,0,34)};
        for (int i = 0; i < 4; ++i) Record(demo,pivot,orientations[i],tipOffset);
        var check = Field<ProbePivotCheck>(demo,"probePivot");
        require(check.Count == 4 && !demo.CanConfirmManikinAlignment && Near(check.TipLocal,tipOffset),
            "Four multi-axis pivot samples recover the synthetic tip offset but still require an independent check");
        Record(demo,pivot+new Vector3(.0015f,0,0),orientations[4],tipOffset);
        require(check.Checked && Mathf.Abs(check.CheckMm-1.5f)<.03f && demo.CanConfirmManikinAlignment,
            "The fifth independent pivot angle reports the injected 1.5 mm tip-check error");
        Click(panel,"Confirm");
        require(demo.CanCaptureManikinLandmark && !demo.CanConfirmManikinAlignment && demo.ManikinAlignmentStatus.Contains("B1"),
            "Explicit acceptance of the checked tip opens the first base landmark");
    }

    static void CheckLandmarks(EndoscopeDemo demo, NavigationPanel panel, Vector3 tipOffset, Action<bool,string> require)
    {
        var expected = new Pose(new Vector3(-.27f,.84f,.43f),Quaternion.Euler(13,-38,29));
        var points = Landmarks.Select(p => expected.position+expected.rotation*p).ToArray();
        var rotation = Quaternion.Euler(21,37,-9);
        Record(demo,points[0],rotation,tipOffset);
        Record(demo,points[1]+Vector3.forward*.025f,rotation,tipOffset);
        var session = Field<PrintedBaseRegistrationSession>(demo,"basePoints");
        require(session.Count==2 && !demo.CanConfirmManikinAlignment,"The B2 capture advances the sequence without accepting a base pose");
        Click(panel,"Undo");
        require(session.Count==1 && demo.ManikinAlignmentStatus.Contains("Touch B2"),"Undo removes a mistaken B2 and prompts for B2 again");
        Record(demo,points[1],rotation,tipOffset);
        Record(demo,points[2],rotation,tipOffset);
        var patient = Field<Transform>(demo,"patientRoot");
        require(AtPose(patient,expected) && !demo.CanConfirmManikinAlignment && !session.HasB4Error,
            "B1–B3 reconstruct the known synthetic transform and leave B4 pending");
        var fitted = new Pose(patient.position,patient.rotation);
        Record(demo,points[3]+Vector3.right*.003f,rotation,tipOffset);
        require(session.HasB4Error && Mathf.Abs(session.B4ErrorMm-3f)<.03f && AtPose(patient,fitted) && demo.CanConfirmManikinAlignment,
            "B4 reports the injected 3 mm independent error without moving the B1–B3 fit");
        Click(panel,"Confirm");
        require(demo.ActiveManikinAlignmentLabel.StartsWith("PROBE MEASURED",StringComparison.Ordinal) && Field<bool>(demo,"physicalRequested") &&
                AtPose(patient,expected),"Confirm commits the probe-measured pose and activates tracked scope motion");
    }

    static void Record(EndoscopeDemo demo, Vector3 worldTip, Quaternion rotation, Vector3 localTip) =>
        Call(demo,"RecordManikinGrip",new Pose(worldTip-rotation*localTip,rotation));
    static T Field<T>(EndoscopeDemo demo,string name) => (T)typeof(EndoscopeDemo).GetField(name,Private).GetValue(demo);
    static void Call(EndoscopeDemo demo,string name,params object[] args) => typeof(EndoscopeDemo).GetMethod(name,Private).Invoke(demo,args);
    static bool Near(Vector3 a,Vector3 b) => Vector3.Distance(a,b)<.00005f;
    static bool SameRotation(Quaternion a,Quaternion b) => Quaternion.Angle(a,b)<.08f;
    static bool AtPose(Transform t,Pose p) => Near(t.position,p.position) && SameRotation(t.rotation,p.rotation);
    static Button ButtonOn(NavigationPanel panel,string name) => panel.GetComponentsInChildren<Button>().Single(b=>b.name==name);
    static void Click(NavigationPanel panel,string name)
    {
        panel.RefreshManikinRegistrationPage();
        Button button=ButtonOn(panel,name);
        if (!button.IsInteractable() || !button.targetGraphic.raycastTarget) throw new InvalidOperationException("Expected clickable headset button: "+name);
        button.onClick.Invoke();
    }
}
