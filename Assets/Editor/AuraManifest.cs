using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

namespace PokemonYellowMR.Editor
{
    /// <summary>
    /// Aura (Android XR): XR Hands only adds Meta's
    /// com.oculus.permission.HAND_TRACKING. Android XR hand tracking needs
    /// android.permission.HAND_TRACKING declared (and requested at runtime,
    /// see MRBootstrap). Injected into the generated unityLibrary manifest.
    /// </summary>
    public class AuraManifest : IPostGenerateGradleAndroidProject
    {
        const string AndroidNs = "http://schemas.android.com/apk/res/android";
        static readonly string[] Permissions = { "android.permission.HAND_TRACKING" };

        public int callbackOrder => 1000;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifest))
            {
                Debug.LogError("[AuraManifest] manifest not found: " + manifest);
                return;
            }
            var doc = new XmlDocument();
            doc.Load(manifest);
            XmlElement root = doc.DocumentElement;
            foreach (string perm in Permissions)
            {
                bool present = false;
                foreach (XmlNode n in root.SelectNodes("uses-permission"))
                {
                    var a = n.Attributes?["android:name"];
                    if (a != null && a.Value == perm)
                        present = true;
                }
                if (present)
                    continue;
                XmlElement el = doc.CreateElement("uses-permission");
                el.SetAttribute("name", AndroidNs, perm);
                root.PrependChild(el);
                Debug.Log("[AuraManifest] added uses-permission " + perm);
            }
            doc.Save(manifest);
        }
    }
}
