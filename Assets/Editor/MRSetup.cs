using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using PokemonYellowMR.MR;

namespace PokemonYellowMR.Editor
{
    /// <summary>
    /// Idempotent headless project setup + build. Run from the shell:
    ///   Unity -batchmode -projectPath . -executeMethod PokemonYellowMR.Editor.MRSetup.SetupAll -quit
    /// Also available as menu items when the editor is open.
    /// </summary>
    public static class MRSetup
    {
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string RigPrefabPath = "Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab";
        const string AppId = "com.Farrah.PokemonYellowMR";

        static readonly string[] RequiredAndroidFeatures = new string[]
        {
            "com.unity.openxr.feature.input.oculustouch",
            "com.meta.openxr.feature.subsampledLayout",
            "com.meta.openxr.feature.foveation",
            "com.meta.openxr.feature.metaxr",
            "com.unity.openxr.feature.input.metahandtrackingaim",
            "com.unity.openxr.feature.input.handtracking",
        };

        [MenuItem("PokemonYellowMR/Setup All")]
        public static void SetupAll()
        {
            MapDataImporter.Import();
            PlayerSettingsStep();
            ProjectConfigStep();
            BuildSceneStep();
            VerifyXRStep();
            AssetDatabase.SaveAssets();
            Debug.Log("[MRSetup] VERIFY-SETUP-ALL complete.");
        }

        public static void PlayerSettingsStep()
        {
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, AppId);
            PlayerSettings.productName = "Pokemon Yellow MR";
            PlayerSettings.companyName = "Farrah";
            PlayerSettings.bundleVersion = "0.1.0";
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,
                new GraphicsDeviceType[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.virtualRealitySplashScreen = null;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Debug.Log("[MRSetup] VERIFY-PLAYER app=" + AppId + " min=32 target=34 vulkan arm64 splash=off");
        }

        public static void ProjectConfigStep()
        {
            var cfg = OVRProjectConfig.CachedProjectConfig;
            cfg.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            cfg.handTrackingFrequency = OVRProjectConfig.HandTrackingFrequency.HIGH;
            cfg.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Supported;
            cfg.systemLoadingScreenBackground =
                OVRProjectConfig.SystemLoadingScreenBackground.ContextualPassthrough;
            OVRProjectConfig.CommitProjectConfig(cfg);
            var check = OVRProjectConfig.CachedProjectConfig;
            Debug.Log("[MRSetup] VERIFY-CONFIG hands=" + check.handTrackingSupport +
                      " freq=" + check.handTrackingFrequency +
                      " passthrough=" + check.insightPassthroughSupport +
                      " splashBg=" + check.systemLoadingScreenBackground);
            EnsureRuntimeShaders();
        }

        /// <summary>
        /// Everything visual is code-built and looks shaders up by name at
        /// runtime (Shader.Find). Name-looked-up shaders are NOT auto-included
        /// in the build — without this step Shader.Find returns null and the
        /// first `new Material` in MessagePanel.Initialize throws, killing
        /// the whole bootstrap (black/passthrough-only app). Keep this list
        /// in sync with every Shader.Find call in Assets/Scripts.
        /// </summary>
        public static void EnsureRuntimeShaders()
        {
            string[] needed = new string[]
            {
                "Standard",
                "Unlit/Color",
                "Unlit/Texture",
                "Unlit/Transparent",
                "Custom/DepthOnly",
                "Custom/BillboardOnTop",
                "Custom/BubbleInk",
                "Custom/AtlasVC",
                "Custom/VoxelVC",
                "Custom/Text3D",
                "Custom/TintTransparent"
            };
            var gfx = AssetDatabase.LoadAssetAtPath<GraphicsSettings>(
                "ProjectSettings/GraphicsSettings.asset");
            if (gfx == null)
                throw new System.Exception("GraphicsSettings.asset not found");
            var so = new SerializedObject(gfx);
            var arr = so.FindProperty("m_AlwaysIncludedShaders");
            int added = 0;
            foreach (string name in needed)
            {
                Shader s = Shader.Find(name);
                if (s == null)
                    throw new System.Exception("editor missing shader: " + name);
                bool present = false;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    if (arr.GetArrayElementAtIndex(i).objectReferenceValue == s)
                    {
                        present = true;
                        break;
                    }
                }
                if (!present)
                {
                    arr.InsertArrayElementAtIndex(arr.arraySize);
                    arr.GetArrayElementAtIndex(arr.arraySize - 1).objectReferenceValue = s;
                    added++;
                }
            }
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log("[MRSetup] VERIFY-SHADERS included=" + arr.arraySize + " added=" + added);
        }

        public static void BuildSceneStep()
        {
            string full = Path.Combine(Directory.GetCurrentDirectory(), ScenePath);
            Scene scene = File.Exists(full)
                ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefabPath);
            if (rigPrefab == null)
                throw new System.Exception("rig prefab missing: " + RigPrefabPath);

            var rig = Object.FindObjectOfType<OVRCameraRig>();
            if (rig == null)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, scene);
                go.name = "OVRCameraRig";
                rig = go.GetComponent<OVRCameraRig>();
            }

            // The template's default camera would render an opaque skybox over passthrough.
            foreach (var cam in Object.FindObjectsOfType<Camera>())
            {
                if (cam.GetComponentInParent<OVRCameraRig>() == null)
                    Object.DestroyImmediate(cam.gameObject);
            }
            if (Object.FindObjectOfType<Light>() == null)
            {
                var lightGo = new GameObject("Directional Light");
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Directional;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                SceneManager.MoveGameObjectToScene(lightGo, scene);
            }

            var manager = rig.GetComponent<OVRManager>();
            manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            manager.isInsightPassthroughEnabled = true;

            var layer = rig.GetComponent<OVRPassthroughLayer>();
            if (layer == null)
                layer = rig.gameObject.AddComponent<OVRPassthroughLayer>();
            layer.enabled = true;
            layer.hidden = false;

            int cams = 0;
            foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                var sky = cam.GetComponent<Skybox>();
                if (sky != null)
                    Object.DestroyImmediate(sky);
                cams++;
            }

            if (Object.FindObjectOfType<MRBootstrap>() == null)
            {
                var boot = new GameObject("MRBootstrap");
                boot.AddComponent<MRBootstrap>();
                SceneManager.MoveGameObjectToScene(boot, scene);
            }

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes =
                new EditorBuildSettingsScene[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log($"[MRSetup] VERIFY-SCENE rig=1 layer=1 cameras={cams} bootstrap=1");
        }

        public static void VerifyXRStep()
        {
            // Loader assignment (SerializedObject: no API-shape gamble).
            string gsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
            bool loaderOk = false;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(gsPath))
            {
                if (asset == null)
                    continue;
                var so = new SerializedObject(asset);
                var loaders = so.FindProperty("m_Loaders");
                if (loaders == null || !loaders.isArray)
                    continue;
                for (int i = 0; i < loaders.arraySize; i++)
                {
                    var el = loaders.GetArrayElementAtIndex(i);
                    var target = el.objectReferenceValue;
                    if (target != null)
                    {
                        Debug.Log("[MRSetup] VERIFY-XR loader: " + target.GetType().Name +
                                  " (" + target.name + ")");
                        if (target.GetType().Name.Contains("OpenXR"))
                            loaderOk = true;
                    }
                }
            }
            if (!loaderOk)
                FixLoader(gsPath);

            // OpenXR features, read + self-heal.
            string fxPath = "Assets/XR/Settings/OpenXR Package Settings.asset";
            int enabledCount = 0;
            var found = new System.Collections.Generic.HashSet<string>();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(fxPath))
            {
                if (asset == null)
                    continue;
                var so = new SerializedObject(asset);
                var fid = so.FindProperty("featureIdInternal");
                var en = so.FindProperty("m_enabled");
                if (fid == null || en == null)
                    continue;
                string id = fid.stringValue + " " + asset.name;
                if (en.boolValue)
                {
                    enabledCount++;
                    found.Add(id);
                }
            }
            foreach (string req in RequiredAndroidFeatures)
            {
                bool ok = false;
                foreach (string f in found)
                {
                    if (f.StartsWith(req) && f.Contains("Android"))
                        ok = true;
                }
                if (!ok)
                    EnableFeature(fxPath, req);
            }
            Debug.Log($"[MRSetup] VERIFY-XR features enabled={enabledCount}");
            foreach (string f in found)
                Debug.Log("[MRSetup] VERIFY-XR feature: " + f);
        }

        static void FixLoader(string gsPath)
        {
            var loader = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(
                "Assets/XR/Loaders/OpenXRLoader.asset");
            if (loader == null)
                throw new System.Exception("OpenXRLoader.asset missing");
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(gsPath))
            {
                if (asset == null)
                    continue;
                var so = new SerializedObject(asset);
                var loaders = so.FindProperty("m_Loaders");
                if (loaders == null || !loaders.isArray)
                    continue;
                loaders.arraySize = 1;
                loaders.GetArrayElementAtIndex(0).objectReferenceValue = loader;
                so.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[MRSetup] VERIFY-XR loader FIXED to OpenXRLoader");
            }
        }

        static void EnableFeature(string fxPath, string featureId)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(fxPath))
            {
                if (asset == null)
                    continue;
                var so = new SerializedObject(asset);
                var fid = so.FindProperty("featureIdInternal");
                var en = so.FindProperty("m_enabled");
                if (fid == null || en == null)
                    continue;
                if (fid.stringValue == featureId && asset.name.Contains("Android") && !en.boolValue)
                {
                    en.boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    Debug.Log("[MRSetup] VERIFY-XR feature FIXED on: " + featureId);
                }
            }
        }

        static void WarmOpenXRSettings()
        {
            // OpenXRPackageSettings is internal; its Instance getter throws once
            // a build has started ("found but not yet loaded"). Register it first.
            System.Type t = null;
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType("UnityEditor.XR.OpenXR.OpenXRPackageSettings");
                if (t != null)
                    break;
            }
            if (t == null)
                throw new System.Exception("OpenXRPackageSettings type not found");
            var m = t.GetMethod("GetOrCreateInstance",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (m == null)
                throw new System.Exception("GetOrCreateInstance not found");
            object inst = m.Invoke(null, null);
            Debug.Log("[MRSetup] VERIFY-XR warm settings: " + (inst != null ? "ok" : "NULL"));
        }

        [MenuItem("PokemonYellowMR/Build APK")]
        public static void BuildApk()
        {
            SetupAll();
            WarmOpenXRSettings();
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "Builds");
            Directory.CreateDirectory(dir);
            string apk = Path.Combine(dir, "PokemonYellowMR.apk");
            var opts = new BuildPlayerOptions
            {
                scenes = new string[] { ScenePath },
                locationPathName = apk,
                target = BuildTarget.Android,
                options = BuildOptions.Development | BuildOptions.AllowDebugging
            };
            BuildReport report = BuildPipeline.BuildPlayer(opts);
            Debug.Log("[MRSetup] VERIFY-BUILD result=" + report.summary.result +
                      " size=" + report.summary.totalSize);
            if (report.summary.result != BuildResult.Succeeded)
                throw new System.Exception("BUILD FAILED: " + report.summary.result);
        }
    }
}
