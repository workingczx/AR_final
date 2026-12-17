using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Meta;

public static class QuestAutoHeadBuild
{
    [MenuItem("Endoscope/Build Quest automatic head registration APK")]
    public static void BuildQuest()
    {
        EndoscopeBuild.PrepareAndValidate();
        QuestPrintedBaseValidation.VerifyPrintedBasePreview();
        var android = NamedBuildTarget.Android;
        var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        var feature = settings.GetFeature<AROcclusionFeature>();
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldName = PlayerSettings.productName;
        bool oldFeature = feature.enabled;
        try
        {
            feature.enabled = true;
            EditorUtility.SetDirty(feature);
            PlayerSettings.SetApplicationIdentifier(android,"org.coursedemo.virtualendoscope.autoreg");
            PlayerSettings.productName = "Virtual Endoscope Auto Registration";
            Directory.CreateDirectory("Builds");
            var result = BuildPipeline.BuildPlayer(new[] {"Assets/Endoscope.unity"},
                "Builds/VirtualEndoscope-Quest-AutoRegistration.apk",BuildTarget.Android,BuildOptions.Development);
            if (result.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Automatic registration build " + result.summary.result);
        }
        finally
        {
            feature.enabled = oldFeature;
            EditorUtility.SetDirty(feature);
            PlayerSettings.SetApplicationIdentifier(android,oldId);
            PlayerSettings.productName = oldName;
            AssetDatabase.SaveAssets();
        }
    }
}
