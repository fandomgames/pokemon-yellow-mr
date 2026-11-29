using UnityEngine;
using PokemonYellowMR.Companion;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.Inputs;
using PokemonYellowMR.Map;
using PokemonYellowMR.Saves;
using PokemonYellowMR.UI;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Scene entry point (placed in Main.unity by the setup script).
    /// Verifies the rig/passthrough the setup script configured, builds the
    /// room contents (grid, cartridge, menu, messages), wires the emulator,
    /// and boots. The editor scene holds the rig; everything else is code.
    /// </summary>
    public class MRBootstrap : MonoBehaviour
    {
        EmulatorRunner _runner;
        bool _placed;
        float _placeT;
        float _steadyT;

        void Awake()
        {
            EnsureRig();
            RequestHandTracking();

            var messages = new GameObject("Messages").AddComponent<MessagePanel>();
            messages.Initialize();

            var saves = new GameObject("Saves").AddComponent<SaveManager>();
            saves.Initialize(messages);

            gameObject.AddComponent<PinchInput>();
            var hands = new GameObject("Hands").AddComponent<HandVisuals>();
            new GameObject("PuckPointer").AddComponent<PuckPointerVisual>(); // Aura: visible puck ray
            new GameObject("HeadDiag").AddComponent<HeadTrackingDiag>();     // Aura: 6DoF diagnosis

            _runner = new GameObject("Emulator").AddComponent<EmulatorRunner>();
            _runner.Initialize(saves, messages);

            var window = new GameObject("CartridgeWindow").AddComponent<CartridgeWindow>();
            window.Initialize(_runner);

            var controller = new GameObject("Controller").AddComponent<ControllerInput>();
            controller.Initialize(_runner, window);

            // Phase 4: room-scale map mode (toggle; window keeps running).
            var mapBridge = new GameObject("MapBridge").AddComponent<MapBridge>();
            mapBridge.Initialize(_runner);
            var mapMode = new GameObject("MapMode").AddComponent<MapMode>();
            mapMode.Initialize(mapBridge, _runner);
            hands.BindMapMode(mapMode);

            var menu = new GameObject("PauseMenu").AddComponent<PauseMenu>();
            menu.Initialize(_runner, saves, window, mapMode);
            window.BindMenu(menu);
            window.BindMapMode(mapMode);

            // Phase 3: desk Pikachu (read-only mirror; never touches the game).
            var bridge = new GameObject("PikachuBridge").AddComponent<PikachuBridge>();
            bridge.Initialize(_runner);
            var pika = new GameObject("Pikachu").AddComponent<PikachuCompanion>();
            pika.Initialize(_runner, bridge, window);
            pika.BindMap(mapMode);

            _runner.Boot();
        }

        void Update()
        {
            if (_placed)
                return;
            // Aura (Android XR): plain XR camera rig, no OVRCameraRig.
            Transform head = Camera.main != null ? Camera.main.transform : null;
            if (head == null)
                return;

            // Aura: the first frames report the head at ~(0,0,0) before the
            // floor origin applies -- placing then put the cartridge at the
            // user's feet. Wait for real position tracking at a plausible
            // height, steady for 0.5s (fallback after 15s).
            _placeT += Time.unscaledDeltaTime;
            var hd = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.CenterEye);
            UnityEngine.XR.InputTrackingState ts = UnityEngine.XR.InputTrackingState.None;
            hd.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trackingState, out ts);
            bool tracked = (ts & UnityEngine.XR.InputTrackingState.Position) != 0 && head.position.y > 0.5f;
            _steadyT = tracked ? _steadyT + Time.unscaledDeltaTime : 0f;
            if (_steadyT < 0.5f && _placeT < 15f)
                return;
            Debug.Log($"[MRBootstrap] placing at head {head.position:F2} (tracked={tracked}, t={_placeT:0.0}s)");

            var window = FindObjectOfType<CartridgeWindow>();
            if (window != null)
            {
                Vector3 pos;
                Quaternion rot;
                float scaleF;
                bool isWindow;
                if (AppSettings.LoadWindowPlacement(out pos, out rot, out scaleF, out isWindow) &&
                    WindowPlacement.IsInFrontOfUser(head.position, head.forward, pos))
                {
                    // Restores the remembered window size; the window
                    // itself reopens at its saved spot on the next open.
                    window.RestorePlacement(pos, rot, scaleF, isWindow);
                }
                // Always boot to the cartridge: opening it into the window
                // is the ritual, never skipped by a saved window mode.
                window.ShowCartridge();
                // ...and the cartridge always spawns close, within reach.
                // Restoring the saved spot put it wherever the window was
                // last left (~1.35m+ away).
                window.PlaceInFrontOf(head);
            }
            _placed = true;
        }

        /// <summary>
        /// Android XR hand tracking is a runtime permission (declared in the
        /// manifest by Editor/AuraManifest). Without it XR Hands gets no
        /// joints and pinch/grab/poke do nothing.
        /// </summary>
        void RequestHandTracking()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            const string perm = "android.permission.HAND_TRACKING";
            if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(perm))
            {
                Debug.Log("[MRBootstrap] hand tracking permission: granted");
                return;
            }
            var cb = new UnityEngine.Android.PermissionCallbacks();
            cb.PermissionGranted += p => Debug.Log("[MRBootstrap] hand tracking permission: granted");
            cb.PermissionDenied += p => Debug.LogWarning("[MRBootstrap] hand tracking permission: DENIED");
            UnityEngine.Android.Permission.RequestUserPermission(perm, cb);
#endif
        }

        /// <summary>
        /// Aura (Android XR) rig: the scene's Main Camera under an "XRRig"
        /// tracking-space root (MRSetup builds it). Floor-level tracking via
        /// the generic XR input subsystem; the camera clears to transparent
        /// black, which is see-through on the Aura's additive display.
        /// </summary>
        void EnsureRig()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                Debug.LogError("[MRBootstrap] NO Main Camera in scene; setup script must add the XR rig.");
                return;
            }
            var subs = new System.Collections.Generic.List<UnityEngine.XR.XRInputSubsystem>();
            SubsystemManager.GetSubsystems(subs);
            bool floor = false;
            foreach (var s in subs)
            {
                if (s != null && s.TrySetTrackingOriginMode(UnityEngine.XR.TrackingOriginModeFlags.Floor))
                    floor = true;
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            var skybox = cam.GetComponent<Skybox>();
            if (skybox != null)
                Destroy(skybox);
            Debug.Log("[MRBootstrap] Aura rig OK (floor=" + floor + ", transparent camera).");
        }

    }
}
