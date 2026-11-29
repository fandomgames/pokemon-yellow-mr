using UnityEngine;
using UnityEngine.XR;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.MR;

namespace PokemonYellowMR.Inputs
{
    /// <summary>
    /// Right Touch controller plays the game:
    ///   thumbstick -> D-pad | trigger -> A | A button -> B |
    ///   stick click -> Start | grip -> Select.
    /// B held + thumbstick is reserved (D-pad swallowed). While the right
    /// hand holds the cartridge or window: thumbstick up/down scales it
    /// (up opens the cartridge into the window, down shrinks it back),
    /// thumbstick left/right turns it.
    /// Keyboard mirror (arrows/Z/X/Enter/Shift) for fallback, R recenters
    /// the window in front of the headset.
    /// </summary>
    public class ControllerInput : MonoBehaviour
    {
        const float StickDeadzone = 0.5f;

        EmulatorRunner _runner;
        CartridgeWindow _window;
        readonly bool[] _gb = new bool[8];
        bool _rawTrigPrev;
        bool _rawAPrev;
        bool _swallowTrig;
        bool _swallowA;
        // Game input is held back until the window is open and not being
        // held, then until every controller input has been let go once.
        // The cartridge-opening gesture (hold trigger + stick up) reached
        // the game as A + Up during the Game Boy Color boot logo -- the
        // GBC's palette picker -- and turned the game red.
        bool _needRelease = true;
        float _comboT;
        bool _comboFired;

        public void Initialize(EmulatorRunner runner, CartridgeWindow window)
        {
            _runner = runner;
            _window = window;
        }

        void Update()
        {
            // Lost-window recovery, always available (even while paused).
            if (UnityEngine.Input.GetKeyDown(KeyCode.R))
            {
                if (_window != null && Camera.main != null)
                    _window.PlaceInFrontOf(Camera.main.transform);
            }

            IEmulatorCore core = _runner != null ? _runner.Core : null;
            bool active = core != null && _runner.State == EmulatorRunner.BootState.Running
                          && !_runner.Paused;
            if (!active)
            {
                ReleaseAll();
                return;
            }

            InputDevice dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            bool haveDev = dev.isValid;

            Vector2 stick = Vector2.zero;
            bool trig = false, aBtn = false, click = false, grip = false, bBtn = false;
            if (haveDev)
            {
                Vector2 ax;
                if (dev.TryGetFeatureValue(CommonUsages.primary2DAxis, out ax))
                    stick = ax;
                bool tb;
                float ta;
                if (dev.TryGetFeatureValue(CommonUsages.triggerButton, out tb))
                    trig = tb;
                else if (dev.TryGetFeatureValue(CommonUsages.trigger, out ta))
                    trig = ta > 0.5f;
                bool pb;
                if (dev.TryGetFeatureValue(CommonUsages.primaryButton, out pb))
                    aBtn = pb;
                bool ck;
                if (dev.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out ck))
                    click = ck;
                bool gb;
                float ga;
                if (dev.TryGetFeatureValue(CommonUsages.gripButton, out gb))
                    grip = gb;
                else if (dev.TryGetFeatureValue(CommonUsages.grip, out ga))
                    grip = ga > 0.5f;
                bool sb;
                if (dev.TryGetFeatureValue(CommonUsages.secondaryButton, out sb))
                    bBtn = sb;
            }

            // Aura: Bluetooth gamepad (8BitDo Lite 2, D-input) via the Input
            // System, merged into the same path as the Touch controller --
            // so the same "window open, all released once" gate applies.
            // In D-input mode its D-pad arrives as the left stick: both count.
            bool padA = false, padB = false;
#if ENABLE_INPUT_SYSTEM
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if (pad != null)
            {
                Vector2 dp = pad.dpad.ReadValue();
                Vector2 ls = pad.leftStick.ReadValue();
                Vector2 pv = dp.sqrMagnitude > ls.sqrMagnitude ? dp : ls;
                if (pv.sqrMagnitude > stick.sqrMagnitude)
                    stick = pv;
                // Game Boy A is the right face button, B the bottom/left one
                // (Nintendo layout, as on the Lite 2).
                padA = pad.buttonEast.isPressed || pad.buttonNorth.isPressed;
                padB = pad.buttonSouth.isPressed || pad.buttonWest.isPressed;
                click |= pad.startButton.isPressed;
                grip |= pad.selectButton.isPressed;
            }
#endif
            trig |= padA;
            aBtn |= padB;

            // Aura: hold Select + Start on the gamepad = bring the window
            // back in front of you (no controller recenter button here).
#if ENABLE_INPUT_SYSTEM
            var rp = UnityEngine.InputSystem.Gamepad.current;
            bool combo = rp != null && rp.selectButton.isPressed && rp.startButton.isPressed;
            if (combo)
            {
                _comboT += Time.unscaledDeltaTime;
                if (_comboT > 0.6f && !_comboFired && _window != null && Camera.main != null)
                {
                    _comboFired = true;
                    _window.PlaceInFrontOf(Camera.main.transform);
                    Debug.Log("[ControllerInput] gamepad Select+Start: window recentred");
                }
            }
            else
            {
                _comboT = 0f;
                _comboFired = false;
            }
#endif

            bool anyHeld = trig || aBtn || click || grip || bBtn || stick.magnitude > StickDeadzone;
            bool gameReady = _window == null || (_window.IsWindow && !_window.IsHeldByRight);
            if (!gameReady)
                _needRelease = true;
            else if (_needRelease && !anyHeld)
                _needRelease = false;
            if (_needRelease)
            {
                // Still let a held cartridge/window use the stick to open/scale/turn.
                if (_window != null && _window.IsHeldByRight)
                {
                    _window.AdjustScale(stick.y * Time.unscaledDeltaTime);
                    _window.RotateYaw(-stick.x * CartridgeWindow.StickTurnRate * Time.unscaledDeltaTime);
                }
                _rawTrigPrev = trig;
                _rawAPrev = aBtn;
                ReleaseAll();
                return;
            }

            // A trigger/A press that starts on a window button (MENU/MAP)
            // belongs to the button: keep it out of the game until released.
            bool aiming = _window != null && _window.ControllerAimingAtButton(true);
            if (trig && !_rawTrigPrev && aiming)
                _swallowTrig = true;
            if (aBtn && !_rawAPrev && aiming)
                _swallowA = true;
            if (!trig)
                _swallowTrig = false;
            if (!aBtn)
                _swallowA = false;
            _rawTrigPrev = trig;
            _rawAPrev = aBtn;
            if (_swallowTrig)
                trig = false;
            if (_swallowA)
                aBtn = false;

            // Keyboard mirror.
            bool kUp = UnityEngine.Input.GetKey(KeyCode.UpArrow);
            bool kDown = UnityEngine.Input.GetKey(KeyCode.DownArrow);
            bool kLeft = UnityEngine.Input.GetKey(KeyCode.LeftArrow);
            bool kRight = UnityEngine.Input.GetKey(KeyCode.RightArrow);
            bool kA = UnityEngine.Input.GetKey(KeyCode.Z);
            bool kB = UnityEngine.Input.GetKey(KeyCode.X);
            bool kStart = UnityEngine.Input.GetKey(KeyCode.Return) ||
                          UnityEngine.Input.GetKey(KeyCode.KeypadEnter);
            bool kSelect = UnityEngine.Input.GetKey(KeyCode.RightShift) ||
                           UnityEngine.Input.GetKey(KeyCode.LeftShift);

            // Held in either form: the stick scales instead of D-pads —
            // push up to open the cartridge into the window.
            bool resizing = _window != null && _window.IsHeldByRight;
            if (resizing)
            {
                _window.AdjustScale(stick.y * Time.unscaledDeltaTime);
                _window.RotateYaw(-stick.x * CartridgeWindow.StickTurnRate * Time.unscaledDeltaTime);
                Set(GBButton.Up, false);
                Set(GBButton.Down, false);
                Set(GBButton.Left, false);
                Set(GBButton.Right, false);
            }
            else if (bBtn)
            {
                // Reserved combo: swallow the D-pad for now.
                Set(GBButton.Up, false);
                Set(GBButton.Down, false);
                Set(GBButton.Left, false);
                Set(GBButton.Right, false);
            }
            else
            {
                Set(GBButton.Up, stick.y > StickDeadzone || kUp);
                Set(GBButton.Down, stick.y < -StickDeadzone || kDown);
                Set(GBButton.Left, stick.x < -StickDeadzone || kLeft);
                Set(GBButton.Right, stick.x > StickDeadzone || kRight);
            }

            Set(GBButton.A, trig || kA);
            Set(GBButton.B, aBtn || kB);
            Set(GBButton.Start, click || kStart);
            Set(GBButton.Select, grip || kSelect);
        }

        void Set(GBButton b, bool pressed)
        {
            if (_gb[(int)b] == pressed)
                return;
            _gb[(int)b] = pressed;
            if (_runner != null && _runner.Core != null)
                _runner.Core.SetButton(b, pressed);
        }

        void ReleaseAll()
        {
            for (int i = 0; i < _gb.Length; i++)
            {
                if (_gb[i])
                {
                    _gb[i] = false;
                    if (_runner != null && _runner.Core != null)
                        _runner.Core.SetButton((GBButton)i, false);
                }
            }
        }
    }
}
