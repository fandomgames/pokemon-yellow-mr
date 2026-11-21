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

        void Awake()
        {
            EnsureRig();

            var messages = new GameObject("Messages").AddComponent<MessagePanel>();
            messages.Initialize();

            var saves = new GameObject("Saves").AddComponent<SaveManager>();
            saves.Initialize(messages);

            gameObject.AddComponent<PinchInput>();
            var hands = new GameObject("Hands").AddComponent<HandVisuals>();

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
            var rig = FindObjectOfType<OVRCameraRig>();
            Transform head = null;
            if (rig != null && rig.centerEyeAnchor != null)
                head = rig.centerEyeAnchor;
            else if (Camera.main != null)
                head = Camera.main.transform;
            if (head == null)
                return;

            // Place once tracking is live (eye off origin) or after a timeout.
            _placeT += Time.unscaledDeltaTime;
            bool tracked = head.position.sqrMagnitude > 1e-4f;
            if (!tracked && _placeT < 6f)
                return;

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

        void EnsureRig()
        {
            var rig = FindObjectOfType<OVRCameraRig>();
            if (rig == null)
            {
                Debug.LogError("[MRBootstrap] NO OVRCameraRig in scene; setup script must add it.");
                return;
            }

            var manager = rig.GetComponent<OVRManager>();
            if (manager != null)
            {
                manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
                manager.isInsightPassthroughEnabled = true;
            }
            else
            {
                Debug.LogError("[MRBootstrap] OVRCameraRig has no OVRManager.");
            }

            var layer = rig.GetComponent<OVRPassthroughLayer>();
            if (layer == null)
            {
                Debug.LogWarning("[MRBootstrap] no scene passthrough layer; adding at runtime " +
                                 "(manifest entry may be missing — fix the scene).");
                layer = rig.gameObject.AddComponent<OVRPassthroughLayer>();
            }
            layer.enabled = true;
            layer.hidden = false;

            foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                var skybox = cam.GetComponent<Skybox>();
                if (skybox != null)
                    Destroy(skybox);
            }
            Debug.Log("[MRBootstrap] rig OK (FloorLevel, passthrough, transparent cameras).");
        }

    }
}
