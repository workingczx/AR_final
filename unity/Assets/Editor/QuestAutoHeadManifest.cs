using System.IO;
using System.Xml;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;

public sealed class QuestAutoHeadManifest : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 1000;
    public void OnPostGenerateGradleAndroidProject(string path)
    {
        if (PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) !=
            "org.coursedemo.virtualendoscope.autoreg") return;
        string manifest = Path.Combine(path,"src/main/AndroidManifest.xml");
        var document = new XmlDocument();
        document.Load(manifest);
        const string android = "http://schemas.android.com/apk/res/android";
        const string permission = "com.oculus.permission.USE_SCENE";
        foreach (XmlElement element in document.DocumentElement.GetElementsByTagName("uses-permission"))
            if (element.GetAttribute("name",android) == permission) return;
        var entry = document.CreateElement("uses-permission");
        var name = document.CreateAttribute("android","name",android);
        name.Value = permission;
        entry.Attributes.Append(name);
        document.DocumentElement.AppendChild(entry);
        document.Save(manifest);
    }
}
