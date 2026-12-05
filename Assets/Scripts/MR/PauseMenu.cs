using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.Inputs;
using PokemonYellowMR.Map;
using PokemonYellowMR.Saves;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Pause menu in the game's START-menu style: a vertical list with a
    /// red cursor, D-pad to move, trigger/A to confirm. Opens via left-palm
    /// gesture (palm facing the headset, held), left controller menu
    /// button, or M/Esc. Ray tap works too. The game pauses while open.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        const float PalmDotThreshold = 0.6f;
        const float PalmHoldSeconds = 0.5f;
        const float RowTop = 0.27f;
        const float RowStep = 0.042f;

        EmulatorRunner _runner;
        SaveManager _saves;
        CartridgeWindow _window;
        MapMode _mapMode;

        GameObject _panel;
        Button3D _btnResume;
        Button3D _btnMap;
        Button3D _btnRecenter;
        Button3D _btnRate;
        Button3D _btnRes;
        Button3D _btnVol;
        Button3D _btnHud;
        Button3D _btnSave;
        Button3D _btnBackup;
        Button3D _btnPika;
        Button3D _btnCore;
        Button3D _btnRom;
        Button3D _btnSpeed;
        Button3D _btnVoxel;
        Button3D _btnDebug;
        Button3D _btnHeight;
        Button3D _btnProfile;
        Button3D _btnQuit;
        GameObject _cursor;
        readonly List<Button3D> _buttons = new List<Button3D>();
        readonly List<float> _rowY = new List<float>();

        int _selected;
        float _navRepeatT;
        int _navHeldY;
        int _navHeldX;
        bool _trigPrev;
        float _tapCooldownUntil;
        bool _aPrev;
        bool _bPrev;
        bool _gripPrev;

        bool _open;
        int _openedFrame = -1;
        float[] _rates = new float[] { 72f };
        int _rateIdx;
        readonly float[] _scales = new float[] { 0.7f, 1.0f, 1.3f };
        int _scaleIdx = 1;
        float _palmT;
        float _cooldown;
        float _gestureLogT;
        bool _menuBtnPrev;
        readonly List<XRHandSubsystem> _subs = new List<XRHandSubsystem>();

        public bool IsOpen => _open;

        public void Initialize(EmulatorRunner runner, SaveManager saves,
            CartridgeWindow window, MapMode mapMode)
        {
            _runner = runner;
            _saves = saves;
            _window = window;
            _mapMode = mapMode;
            Build();
            QueryRates();
            RefreshLabels();
            _panel.SetActive(false);
        }

        void Build()
        {
            _panel = new GameObject("PausePanel");
            _panel.transform.SetParent(transform, false);

            // Game dialog-box look: dark border behind a cream card.
            var border = GameObject.CreatePrimitive(PrimitiveType.Quad);
            border.name = "MenuBorder";
            border.transform.SetParent(_panel.transform, false);
            border.transform.localScale = new Vector3(0.72f, 0.99f, 1f);
            border.transform.localPosition = new Vector3(0f, -0.03f, 0.001f);
            Destroy(border.GetComponent<Collider>());
            var dm = new Material(Shader.Find("Unlit/Color"));
            dm.color = new Color(0.09f, 0.09f, 0.14f);
            border.GetComponent<MeshRenderer>().material = dm;

            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "MenuBg";
            bg.transform.SetParent(_panel.transform, false);
            bg.transform.localScale = new Vector3(0.70f, 0.97f, 1f);
            bg.transform.localPosition = new Vector3(0f, -0.03f, 0f);
            Destroy(bg.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Custom/TintTransparent"));
            // Mid-tone card: the panel fills most of the view at 0.9m, and a
            // near-white card (was 0.86/0.84/0.76) read as a white flash on
            // open. Dark text and the red title stay readable on this tone.
            bm.color = new Color(0.58f, 0.56f, 0.49f, 0.94f);
            bg.GetComponent<MeshRenderer>().material = bm;

            var tgo = new GameObject("MenuTitle");
            tgo.transform.SetParent(_panel.transform, false);
            tgo.transform.localPosition = new Vector3(0f, 0.39f, -0.004f);
            var title = tgo.AddComponent<TextMesh>();
            title.fontSize = 64;
            title.characterSize = 0.011f;
            title.anchor = TextAnchor.MiddleCenter;
            title.alignment = TextAlignment.Center;
            title.color = new Color(0.75f, 0.12f, 0.12f);
            title.text = "PAUSED";
            Button3D.DepthTestText(title);

            // START-menu list rows, full width, top to bottom.
            Vector3 rs = new Vector3(0.58f, 0.042f, 0.02f);
            _btnResume = AddRow(0, rs, "RESUME", () => SetOpen(false));
            _btnMap = AddRow(1, rs, "MAP", () =>
            {
                if (_mapMode != null)
                    _mapMode.Toggle();
                RefreshLabels();
            });
            _btnRecenter = AddRow(2, rs, "RECENTER", () =>
            {
                if (Camera.main == null)
                    return;
                // Map and window are independent: recentring the map leaves
                // the window where she put it.
                if (_mapMode != null && _mapMode.IsActive)
                {
                    _mapMode.PlaceInFront();
                }
                else if (_window != null)
                {
                    _window.PlaceInFrontOf(Camera.main.transform);
                }
            });
            _btnRate = AddRow(3, rs, "RATE", CycleRate);
            _btnRes = AddRow(4, rs, "RES", CycleRes);
            _btnVol = AddRow(5, rs, "VOLUME", () => BumpVolume(10));
            _btnHud = AddRow(6, rs, "HUD", () =>
            {
                _window.HudOn = !_window.HudOn;
                RefreshLabels();
            });
            _btnSave = AddRow(7, rs, "EXPORT SAVE", () =>
            {
                _saves.ExportSram();
                RefreshLabels();
            });
            _btnBackup = AddRow(8, rs, "BACK UP", () => _saves.BackupNow());
            _btnPika = AddRow(9, rs, "PIKA", () =>
            {
                AppSettings.CompanionEnabled = !AppSettings.CompanionEnabled;
                RefreshLabels();
            });
            _btnCore = AddRow(10, rs, "CORE", () =>
            {
                AppSettings.CoreChoice = (AppSettings.CoreChoice + 1) % 3;
                RefreshLabels();
            });
            _btnRom = AddRow(11, rs, "ROM", () =>
            {
                if (_runner != null)
                    _runner.SwitchRom(!_runner.IsCustomRom);
                RefreshLabels();
            });
            _btnSpeed = AddRow(12, rs, "SPEED", () =>
            {
                int next = AppSettings.Speed >= 4 ? 1 : AppSettings.Speed >= 2 ? 4 : 2;
                AppSettings.Speed = next;
                if (_runner != null)
                    _runner.Speed = next;
                RefreshLabels();
            });
            _btnVoxel = AddRow(13, rs, "VOXEL", () =>
            {
                int next = (AppSettings.Voxel + 1) % 3;
                if (_mapMode != null)
                    _mapMode.SetQuality(next);
                else
                    AppSettings.Voxel = next;
                RefreshLabels();
            });
            _btnDebug = AddRow(14, rs, "DEBUG", () =>
            {
                AppSettings.Debug = !AppSettings.Debug;
                RefreshLabels();
            });
            _btnProfile = AddRow(16, rs, "PROFILE", () =>
            {
                // Phase 2 tile-profile switch. MapMode reads it in
                // BuildShell, and built meshes are cached per map, so the
                // change fully applies after an app restart.
                AppSettings.UseTileProfile = !AppSettings.UseTileProfile;
                RefreshLabels();
            });
            _btnQuit = AddRow(17, rs, "QUIT", () =>
            {
                // Exit to Home Space. Panel was grown one row (bg/border
                // above) so this bottom row stays on the card.
                Application.Quit();
            });
            _btnHeight = AddRow(15, rs, "HEIGHT", () =>
            {
                float[] stops = { 0f, 0.4f, 0.75f, 1.0f };
                float cur = AppSettings.MapHeight;
                int next = 0;
                for (int i = 0; i < stops.Length; i++)
                {
                    if (stops[i] > cur + 0.01f)
                    {
                        next = i;
                        break;
                    }
                }
                AppSettings.MapHeight = stops[next];
                if (_mapMode != null)
                    _mapMode.SetHeight(stops[next]);
                RefreshLabels();
            });

            _cursor = new GameObject("Cursor");
            _cursor.transform.SetParent(_panel.transform, false);
            var filter = _cursor.AddComponent<MeshFilter>();
            filter.mesh = CursorMesh();
            var renderer = _cursor.AddComponent<MeshRenderer>();
            var cm = new Material(Shader.Find("Unlit/Color"));
            cm.color = new Color(0.85f, 0.12f, 0.15f);
            renderer.material = cm;
            MoveCursor();

            AddLabel(new Vector3(0f, -0.43f, 0f), 0.004f,
                new Color(0.3f, 0.3f, 0.35f),
                "D-pad move, trigger confirm. Core switch (*) needs restart.");
        }

        static Mesh CursorMesh()
        {
            // Small right-pointing triangle facing the viewer (-Z).
            var mesh = new Mesh();
            mesh.name = "MenuCursor";
            mesh.SetVertices(new List<Vector3>
            {
                new Vector3(0f, 0.011f, 0f),
                new Vector3(0f, -0.011f, 0f),
                new Vector3(0.017f, 0f, 0f),
            });
            mesh.SetTriangles(new List<int> { 0, 2, 1 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        void MoveCursor()
        {
            if (_cursor == null || _selected < 0 || _selected >= _rowY.Count)
                return;
            _cursor.transform.localPosition = new Vector3(-0.252f, _rowY[_selected], -0.012f);
        }

        static string VoxelName(int v)
        {
            return v <= 0 ? "HIGH" : v == 1 ? "MEDIUM" : "LOW";
        }

        TextMesh AddLabel(Vector3 pos, float charSize, Color color, string text = "")
        {
            var go = new GameObject("MenuLabel");
            go.transform.SetParent(_panel.transform, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.fontSize = 48;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            tm.text = text;
            Button3D.DepthTestText(tm);
            return tm;
        }

        Button3D AddRow(int index, Vector3 size, string text, System.Action act)
        {
            float y = RowTop - index * RowStep;
            var b = Button3D.Create(_panel.transform, new Vector3(0f, y, 0f),
                size, text, Color.white, true);
            b.OnTapAction = act;
            _buttons.Add(b);
            _rowY.Add(y);
            return b;
        }

        public void Toggle()
        {
            SetOpen(!_open);
        }

        public void SetOpen(bool open)
        {
            _open = open;
            _panel.SetActive(open);
            if (_runner != null)
                _runner.Paused = open;
            if (open)
            {
                // The pinch that pressed the window's MENU button is still
                // "down this frame": never let it also tap a menu row.
                _openedFrame = Time.frameCount;
                Place();
                _selected = 0;
                _navHeldY = 0;
                _navHeldX = 0;
                _trigPrev = _aPrev = _bPrev = _gripPrev = true; // swallow held buttons
                MoveCursor();
                RefreshLabels();
            }
            else
            {
                _cooldown = 1f;
            }
        }

        const float MenuDist = 0.9f;         // default distance (unchanged)
        const float MinMenuDist = 0.3f;      // never closer than this
        const float WindowClearance = 0.12f; // gap kept in front of the window
        const float WindowOverlapDeg = 45f;  // window this close to centre = overlap

        void Place()
        {
            Camera head = Camera.main;
            if (head == null)
                return;
            Transform ht = head.transform;
            // Open in FRONT of the game window, never behind it: at a fixed
            // 0.9m the menu landed behind a window she had pulled closer, so
            // the two UIs overlapped (the "doubled" menu). If the window is in
            // view and not well behind the menu spot, come in just in front of
            // it and scale down so the menu keeps the same apparent size.
            float dist = MenuDist;
            if (_window != null && _window.isActiveAndEnabled)
            {
                Vector3 toWin = _window.transform.position - ht.position;
                float along = Vector3.Dot(toWin, ht.forward);
                bool inView = along > 0.05f &&
                              Vector3.Angle(ht.forward, toWin) < WindowOverlapDeg;
                if (inView && along < MenuDist + WindowClearance)
                    dist = Mathf.Max(MinMenuDist, along - WindowClearance);
            }
            transform.localScale = Vector3.one * (dist / MenuDist);
            transform.position = ht.position + ht.forward * dist - ht.up * (0.05f * dist / MenuDist);
            transform.rotation = ht.rotation;
        }

        void Update()
        {
            if (_cooldown > 0f)
                _cooldown -= Time.unscaledDeltaTime;

            if (!_open)
            {
                WatchPalmGesture();
                WatchMenuButton();
                if (UnityEngine.Input.GetKeyDown(KeyCode.M) ||
                    UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                {
                    SetOpen(true);
                }
                return;
            }

            UpdateListNav();
            UpdateHoverAndTap();
            WatchMenuButton();
            if (UnityEngine.Input.GetKeyDown(KeyCode.M) ||
                UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                SetOpen(false);
            }
        }

        void UpdateListNav()
        {
            Vector2 stick = RightStick();
            int wantY = stick.y > 0.6f ? -1 : stick.y < -0.6f ? 1 : 0;
            int wantX = stick.x < -0.6f ? -1 : stick.x > 0.6f ? 1 : 0;
            if (UnityEngine.Input.GetKeyDown(KeyCode.UpArrow))
                wantY = -1;
            if (UnityEngine.Input.GetKeyDown(KeyCode.DownArrow))
                wantY = 1;
            if (UnityEngine.Input.GetKeyDown(KeyCode.LeftArrow))
                wantX = -1;
            if (UnityEngine.Input.GetKeyDown(KeyCode.RightArrow))
                wantX = 1;

            if (wantY != 0)
            {
                if (wantY != _navHeldY)
                {
                    MoveSelection(wantY);
                    _navHeldY = wantY;
                    _navRepeatT = 0.35f;
                }
                else
                {
                    _navRepeatT -= Time.unscaledDeltaTime;
                    if (_navRepeatT <= 0f)
                    {
                        MoveSelection(wantY);
                        _navRepeatT = 0.18f;
                    }
                }
            }
            else
            {
                _navHeldY = 0;
            }

            if (wantX != 0 && wantX != _navHeldX &&
                _selected >= 0 && _selected < _buttons.Count &&
                _buttons[_selected] == _btnVol)
            {
                BumpVolume(wantX > 0 ? 10 : -10);
            }
            _navHeldX = wantX;

            InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            bool trig = FeatureBool(right, CommonUsages.triggerButton) ||
                        FeatureAxis(right, CommonUsages.trigger, 0.6f);
            bool aBtn = FeatureBool(right, CommonUsages.primaryButton);
            bool bBtn = FeatureBool(right, CommonUsages.secondaryButton) ||
                        FeatureBool(left, CommonUsages.secondaryButton);
            bool grip = FeatureBool(right, CommonUsages.gripButton) ||
                        FeatureAxis(right, CommonUsages.grip, 0.6f);

            if (((trig && !_trigPrev) || (aBtn && !_aPrev) ||
                UnityEngine.Input.GetKeyDown(KeyCode.Return) ||
                UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter) ||
                UnityEngine.Input.GetKeyDown(KeyCode.Z)) &&
                Time.unscaledTime >= _tapCooldownUntil)
            {
                if (_selected >= 0 && _selected < _buttons.Count)
                {
                    _tapCooldownUntil = Time.unscaledTime + 0.4f;
                    _buttons[_selected].TryFire();
                }
            }
            if ((bBtn && !_bPrev) || (grip && !_gripPrev))
                SetOpen(false);
            _trigPrev = trig;
            _aPrev = aBtn;
            _bPrev = bBtn;
            _gripPrev = grip;
        }

        void MoveSelection(int dir)
        {
            if (_buttons.Count == 0)
                return;
            _selected = (_selected + dir + _buttons.Count) % _buttons.Count;
            MoveCursor();
        }

        static Vector2 RightStick()
        {
            InputDevice dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            Vector2 ax;
            if (dev.isValid && dev.TryGetFeatureValue(CommonUsages.primary2DAxis, out ax))
                return ax;
            return Vector2.zero;
        }

        static bool FeatureBool(InputDevice dev, InputFeatureUsage<bool> usage)
        {
            bool v;
            return dev.isValid && dev.TryGetFeatureValue(usage, out v) && v;
        }

        static bool FeatureAxis(InputDevice dev, InputFeatureUsage<float> usage, float th)
        {
            float v;
            return dev.isValid && dev.TryGetFeatureValue(usage, out v) && v > th;
        }

        void UpdateHoverAndTap()
        {
            if (PinchInput.I == null)
                return;
            var hands = new PinchInput.HandState[] { PinchInput.I.Left, PinchInput.I.Right };
            foreach (var b in _buttons)
                b.SetHover(false);
            foreach (var h in hands)
            {
                Vector3 o, d;
                if (!h.GetRay(out o, out d))
                    continue;
                Button3D hit = RaycastButtons(o, d);
                if (hit != null)
                {
                    hit.SetHover(true);
                    if (h.DownThisFrame && Time.frameCount != _openedFrame &&
                        Time.unscaledTime >= _tapCooldownUntil)
                    {
                        _tapCooldownUntil = Time.unscaledTime + 0.4f;
                        int idx = _buttons.IndexOf(hit);
                        if (idx >= 0)
                        {
                            _selected = idx;
                            MoveCursor();
                        }
                        hit.TryFire();
                    }
                }
            }
        }

        Button3D RaycastButtons(Vector3 o, Vector3 d)
        {
            RaycastHit hit;
            int mask = 1 << CartridgeWindow.InteractableLayer;
            if (!Physics.Raycast(o, d, out hit, 10f, mask))
                return null;
            foreach (var b in _buttons)
            {
                if (b != null && hit.collider == b.Collider)
                    return b;
            }
            return null;
        }

        void WatchMenuButton()
        {
            bool down = false;
            InputDevice dev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            bool mb;
            if (dev.isValid && dev.TryGetFeatureValue(CommonUsages.menuButton, out mb))
                down = mb;
            if (down && !_menuBtnPrev && _cooldown <= 0f)
                Toggle();
            _menuBtnPrev = down;
        }

        void WatchPalmGesture()
        {
            if (_cooldown > 0f)
                return;
            _subs.Clear();
            SubsystemManager.GetSubsystems(_subs);
            XRHandSubsystem sys = null;
            foreach (var s in _subs)
            {
                if (s != null && s.running)
                {
                    sys = s;
                    break;
                }
            }
            if (sys == null)
                return;
            try
            {
                XRHand hand = sys.leftHand;
                if (!hand.isTracked)
                {
                    _palmT = 0f;
                    return;
                }
                XRHandJoint wrist = hand.GetJoint(XRHandJointID.Wrist);
                XRHandJoint index = hand.GetJoint(XRHandJointID.IndexTip);
                XRHandJoint middle = hand.GetJoint(XRHandJointID.MiddleTip);
                XRHandJoint palm = hand.GetJoint(XRHandJointID.Palm);
                Pose wp, ip, mp, pp;
                if (!PokemonYellowMR.Inputs.PinchInput.JointWorld(wrist, out wp) ||
                    !PokemonYellowMR.Inputs.PinchInput.JointWorld(index, out ip) ||
                    !PokemonYellowMR.Inputs.PinchInput.JointWorld(middle, out mp) ||
                    !PokemonYellowMR.Inputs.PinchInput.JointWorld(palm, out pp))
                {
                    _palmT = 0f;
                    return;
                }
                // Open palm: index + middle extended from the wrist.
                bool open = Vector3.Distance(ip.position, wp.position) > 0.10f &&
                            Vector3.Distance(mp.position, wp.position) > 0.10f;
                if (!open)
                {
                    _palmT = 0f;
                    return;
                }
                Camera head = Camera.main;
                if (head == null)
                    return;
                Vector3 toHead = (head.transform.position - pp.position).normalized;
                // Palm normal = opposite of the palm joint's up (XR Hands: up
                // is out of the back of the hand, forward toward the
                // fingertips). Using forward read the palm backwards on the
                // Aura (about -0.8 with the palm up), so it never opened.
                float dot = Vector3.Dot(-(pp.rotation * Vector3.up), toHead);
                _gestureLogT -= Time.unscaledDeltaTime;
                if (_gestureLogT <= 0f)
                {
                    _gestureLogT = 1f;
                    Debug.Log($"[PauseMenu] palm gesture probe: dot={dot:0.00}");
                }
                if (dot > PalmDotThreshold)
                {
                    _palmT += Time.unscaledDeltaTime;
                    if (_palmT >= PalmHoldSeconds)
                    {
                        _palmT = 0f;
                        SetOpen(true);
                    }
                }
                else
                {
                    _palmT = 0f;
                }
            }
            catch
            {
                _palmT = 0f;
            }
        }

        // ---------- options ----------

        void QueryRates()
        {
            try
            {
                // Aura: no OVRPlugin refresh control. Report the display's
                // rate; the RATE row does nothing on Android XR.
                _rates = new float[] { Screen.currentResolution.refreshRateRatio.numerator > 0
                    ? (float)Screen.currentResolution.refreshRateRatio.value : 0f };
                float cur = _rates[0];
                _rateIdx = 0;
                float best = float.MaxValue;
                for (int i = 0; i < _rates.Length; i++)
                {
                    float d = Mathf.Abs(_rates[i] - cur);
                    if (d < best)
                    {
                        best = d;
                        _rateIdx = i;
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[PauseMenu] refresh query failed: " + e.Message);
            }
        }

        void CycleRate()
        {
            if (_rates.Length == 0)
                return;
            _rateIdx = (_rateIdx + 1) % _rates.Length;
            Debug.Log("[PauseMenu] refresh rate is fixed on Aura");
            RefreshLabels();
        }

        void CycleRes()
        {
            _scaleIdx = (_scaleIdx + 1) % _scales.Length;
            try
            {
                UnityEngine.XR.XRSettings.eyeTextureResolutionScale = _scales[_scaleIdx];
                Debug.Log("[PauseMenu] eyeTextureResolutionScale -> " + _scales[_scaleIdx]);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[PauseMenu] renderScale failed: " + e.Message);
            }
            RefreshLabels();
        }

        /// <summary>
        /// P5: steps in whole percents (float 0.1 steps drifted: 90% + 10%
        /// = 100.00001% wrapped to 0, so 100% was unreachable). Going up
        /// past 100% wraps to 10%, never silently to mute (one tap at the
        /// default 100% used to mute and save 0%). D-pad left still reaches
        /// 0%; left from 0% wraps to 100%.
        /// </summary>
        void BumpVolume(int deltaPct)
        {
            if (_runner == null || _runner.Core == null)
                return;
            int pct = Mathf.RoundToInt(_runner.Core.Volume * 100f) + deltaPct;
            if (pct > 100)
                pct = 10;
            if (pct < 0)
                pct = 100;
            float v = pct / 100f;
            _runner.Core.Volume = v;
            AppSettings.Volume = v;
            RefreshLabels();
        }

        void RefreshLabels()
        {
            float actual = 0f;
            try
            {
                actual = (float)Screen.currentResolution.refreshRateRatio.value;
            }
            catch
            {
            }
            _btnRate.SetText(actual > 0f ? $"RATE {actual:0}Hz" : "RATE n/a");
            float rs = 0f;
            try
            {
                rs = UnityEngine.XR.XRSettings.eyeTextureResolutionScale;
            }
            catch
            {
            }
            _btnRes.SetText(rs > 0f ? $"RES {rs:0.0}" : "RES n/a");
            float v = (_runner != null && _runner.Core != null) ? _runner.Core.Volume : 1f;
            _btnVol.SetText($"VOLUME {Mathf.RoundToInt(v * 100f)}%");
            _btnHud.SetText(_window.HudOn ? "HUD ON" : "HUD OFF");
            _btnPika.SetText(AppSettings.CompanionEnabled ? "PIKA ON" : "PIKA OFF");
            _btnCore.SetText("CORE " + AppSettings.CoreName(AppSettings.CoreChoice) + "*");
            bool mod = _runner != null && _runner.IsCustomRom;
            _btnRom.SetText(mod ? "ROM: MOD" : "ROM: STOCK");
            _btnSpeed.SetText($"SPEED {AppSettings.Speed}X");
            _btnVoxel.SetText("VOXEL " + VoxelName(AppSettings.Voxel));
            _btnDebug.SetText(AppSettings.Debug ? "DEBUG ON" : "DEBUG OFF");
            _btnHeight.SetText($"HEIGHT {AppSettings.MapHeight:0.00}M");
            _btnProfile.SetText(AppSettings.UseTileProfile ? "PROFILE ON" : "PROFILE OFF");
            _btnMap.SetText(_mapMode != null && _mapMode.IsActive ? "MAP: ON" : "MAP: OFF");
            _btnRecenter.SetText("RECENTER");
            _btnResume.SetText("RESUME");
            _btnBackup.SetText("BACK UP");
            if (_saves != null)
            {
                var t = _saves.LastSaveTime;
                string tag = mod ? " (mod)" : "";
                _btnSave.SetText(t.HasValue ? $"EXPORT SAVE {t.Value:MMM d}{tag}" : "EXPORT SAVE" + tag);
            }
        }
    }
}
