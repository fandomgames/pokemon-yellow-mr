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
        const string AppId = "com.Farrah.PokemonYellowMR";

        // Aura (Android XR) branch: no Meta features. Hand tracking for
        // pinch/grab/poke; the Android XR feature IDs are added once read
        // from the resolved com.unity.xr.androidxr-openxr package.
        static readonly string[] RequiredAndroidFeatures = new string[]
        {
            "com.unity.openxr.feature.input.handtracking",
        };

        [MenuItem("PokemonYellowMR/Setup All")]
        public static void SetupAll()
        {
            MapDataImporter.Import();
            PlayerSettingsStep();
            EnsureRuntimeShaders();
            BuildSceneStep();
            VerifyXRStep();
            AssetDatabase.SaveAssets();
            Debug.Log("[MRSetup] VERIFY-SETUP-ALL complete.");
        }

        public static void PlayerSettingsStep()
        {
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, AppId);
            PlayerSettings.productName = "Pokemon Yellow MR (Aura)";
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

        /// <summary>
        /// Aura scene, rebuilt from scratch each run (the Quest scene held a
        /// Meta OVRCameraRig prefab that no longer exists here): an "XRRig"
        /// tracking-space root with a Main Camera driven by the Input
        /// System's TrackedPoseDriver (XR HMD centre eye), a light, and the
        /// MRBootstrap. Camera clears to transparent black (see-through on
        /// the Aura's additive display).
        /// </summary>
        public static void BuildSceneStep()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var rig = new GameObject("XRRig");
            SceneManager.MoveGameObjectToScene(rig, scene);
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(rig.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 100f;
            camGo.AddComponent<AudioListener>();
            var tpd = camGo.AddComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>();
            var pos = new UnityEngine.InputSystem.InputAction("HeadPosition",
                UnityEngine.InputSystem.InputActionType.Value, "<XRHMD>/centerEyePosition");
            var rot = new UnityEngine.InputSystem.InputAction("HeadRotation",
                UnityEngine.InputSystem.InputActionType.Value, "<XRHMD>/centerEyeRotation");
            tpd.positionInput = new UnityEngine.InputSystem.InputActionProperty(pos);
            tpd.rotationInput = new UnityEngine.InputSystem.InputActionProperty(rot);

            var lightGo = new GameObject("Directional Light");
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Directional;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            SceneManager.MoveGameObjectToScene(lightGo, scene);

            var boot = new GameObject("MRBootstrap");
            boot.AddComponent<MRBootstrap>();
            SceneManager.MoveGameObjectToScene(boot, scene);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes =
                new EditorBuildSettingsScene[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log("[MRSetup] VERIFY-SCENE aura rig=XRRig camera=TrackedPoseDriver bootstrap=1");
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

            ConfigureAuraOpenXR();
        }

        /// <summary>
        /// Aura OpenXR features via the public settings API: Android XR
        /// support, the puck (Android Mouse Interaction Profile), hand
        /// interaction + XR Hands tracking, and our see-through blend mode
        /// request. Any leftover Meta/Oculus profile is switched off.
        /// </summary>
        static void ConfigureAuraOpenXR()
        {
            UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
            var settings = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (settings == null)
                throw new System.Exception("no OpenXR settings for Android");
            var want = new System.Collections.Generic.HashSet<System.Type>
            {
                typeof(UnityEngine.XR.OpenXR.Features.Android.AndroidXRSupportFeature),
                typeof(UnityEngine.XR.OpenXR.Features.Interactions.AndroidMouseInteractionProfile),
                typeof(UnityEngine.XR.OpenXR.Features.Interactions.HandInteractionProfile),
                typeof(UnityEngine.XR.Hands.OpenXR.HandTracking),
                typeof(AuraSeeThroughFeature),
            };
            int on = 0;
            foreach (var f in settings.GetFeatures())
            {
                if (f == null)
                    continue;
                string n = f.GetType().FullName;
                bool isMeta = n.Contains("Oculus") || n.Contains(".Meta") || n.Contains("Meta");
                if (want.Contains(f.GetType()))
                    f.enabled = true;
                else if (isMeta && f.enabled)
                    f.enabled = false;
                if (f.enabled)
                {
                    on++;
                    Debug.Log("[MRSetup] VERIFY-XR feature on: " + n);
                }
            }
            foreach (var t in want)
            {
                if (settings.GetFeature(t) == null)
                    throw new System.Exception("OpenXR feature not found for Android: " + t.FullName);
            }
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log($"[MRSetup] VERIFY-XR aura features enabled={on}");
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
            string apk = Path.Combine(dir, "PokemonYellowMR-Aura.apk");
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
