using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class QuestToolAlignmentBuild
{
    const string PackageId = "org.coursedemo.virtualendoscope.alignment";
    const string ProductName = "Virtual Endoscope Alignment";
    const string ApkPath = "Builds/VirtualEndoscope-Quest-Alignment.apk";

    [MenuItem("Endoscope/Build Quest tool-alignment APK")]
    public static void BuildQuest()
    {
        // The checked-in scene and Android/OpenXR settings are already configured for V6.
        EndoscopeBuild.Validate();
        EndoscopePhysicalValidation.RunAll();
        QuestToolAlignmentValidation.VerifyQuestToolAlignment();
        PrintedBaseRegistrationValidation.Verify();
        ProbePivotValidation.Verify();
        QuestPrintedBaseValidation.VerifyPrintedBasePreview();

        var android = NamedBuildTarget.Android;
        string oldProduct = PlayerSettings.productName;
        string oldVersion = PlayerSettings.bundleVersion;
        int oldVersionCode = PlayerSettings.Android.bundleVersionCode;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        bool oldBundle = EditorUserBuildSettings.buildAppBundle;
        bool oldExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
        try
        {
            PlayerSettings.productName = ProductName;
            PlayerSettings.bundleVersion = "1.3";
            PlayerSettings.Android.bundleVersionCode = Math.Max(4, oldVersionCode);
            PlayerSettings.SetApplicationIdentifier(android, PackageId);
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            Directory.CreateDirectory("Builds");
            var result = BuildPipeline.BuildPlayer(new[] { "Assets/Endoscope.unity" },
                ApkPath, BuildTarget.Android, BuildOptions.None);
            if (result.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Tool-alignment APK build " + result.summary.result);
            Debug.Log("Built " + ApkPath + " (" + PackageId + ")");
        }
        finally
        {
            EditorUserBuildSettings.exportAsGoogleAndroidProject = oldExport;
            EditorUserBuildSettings.buildAppBundle = oldBundle;
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldProduct;
            PlayerSettings.bundleVersion = oldVersion;
            PlayerSettings.Android.bundleVersionCode = oldVersionCode;
        }
    }
}
