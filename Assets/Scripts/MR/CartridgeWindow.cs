using System.Collections.Generic;
using UnityEngine;
using PokemonYellowMR.Companion;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.Inputs;
using PokemonYellowMR.Map;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// The shell object. A Game Boy cartridge that stretches (two-hand pull)
    /// into the game window and squeezes back. Single-hand hold moves it;
    /// thumbstick while holding resizes the window. Screen tap = Start.
    /// Zero-G room toy: thrown objects drift to a stop, clamped to the room.
    /// </summary>
    public class CartridgeWindow : MonoBehaviour
    {
        public const int InteractableLayer = 8;

        const float CartW = 0.228f; // real cart 65x57x8mm, ~20cm tall
        const float CartH = 0.20f;
        const float CartD = 0.028f;
        const float ScreenH = 0.11f;
        const float FrameT = 0.009f;
        const float NearGrabR = 0.11f;
        const float NearTapR = 0.05f;
        const float FarRayM = 10f;
        const float ToWindowF = 2.0f;
        const float ToCartF = 1.3f;
        const float MinF = 1f;
        const float MaxF = 8f;
        // Window size model (meters wide, independent of cart stretch).
        const float DefaultWinW = 1.0f;
        const float MinWinW = 0.4f;
        const float MaxWinW = 2.5f;
        const float OpenDist = 1.35f; // open 1.2-1.5m out, eye level
        const float StickResizeRate = 1.0f; // meters per second at full tilt
        public const float StickTurnRate = 1.8f; // radians per second at full tilt

        public bool IsWindow { get; private set; }
        public bool IsHeldByRight => _rightHold.active && !_stretching;
        public bool IsHeld => (_leftHold.active || _rightHold.active) && !_stretching;
        public bool HudOn { get; set; } = true;

        EmulatorRunner _runner;
        PauseMenu _menu;
        MapMode _mapMode;

        GameObject _cartGroup;
        GameObject _winGroup;
        Collider _cartCollider;
        Collider[] _frameColliders;
        Collider _screenCollider;
        Collider _backingCollider;
        Collider _handleCollider;
        GameObject _handleKnob;
        MeshRenderer _screenRenderer;
        TextMesh _statusLabel;
        Button3D _menuButton;
        Button3D _mapButton;
        GameObject _hintLabel;
        Texture2D _boundTexture;

        float _scaleF = 1f;
        float _winSize = DefaultWinW;
        float _baseFw = 0.14f;
        float _baseFh = 0.128f;
        bool _placementReady;
        float _placeSaveT;
        Vector3 _placeSavedPos;
        float _placeSavedF = -1f;
        Hold _leftHold = new Hold();
        Hold _rightHold = new Hold();
        bool _stretching;
        float _stretchStartDist;
        float _stretchStartF;
        float _stretchStartSize;
        float _twistPrevAng;
        bool _twistHasPrev;
        float _handleStartDist;
        float _handleStartSize;
        Vector3 _vel;
        float _startTimer;
        float _statusT;

        class Hold
        {
            public bool active;
            public bool far;
            public bool handle;
            public float dist;
            public Vector3 offset;
            public bool pendingTap;
            public Vector3 pendingPoint;
            public float pendingTime;
        }

        public void Initialize(EmulatorRunner runner)
        {
            _runner = runner;
            BuildCart();
            BuildWindow();
            ToCart();
        }

        public void BindMenu(PauseMenu menu)
        {
            _menu = menu;
        }

        public void BindMapMode(MapMode mapMode)
        {
            _mapMode = mapMode;
        }

        // ---------- construction ----------

        static Material Solid(Color c)
        {
            var m = new Material(Shader.Find("Standard"));
            m.color = c;
            m.SetFloat("_Glossiness", 0.3f);
            return m;
        }

        void BuildCart()
        {
            _cartGroup = new GameObject("Cart");
            _cartGroup.transform.SetParent(transform, false);

            // Grey shell: flat Game Boy cart with chamfered top corners.
            var body = new GameObject("CartBody");
            body.transform.SetParent(_cartGroup.transform, false);
            body.layer = InteractableLayer;
            var filter = body.AddComponent<MeshFilter>();
            filter.mesh = ChamferedCartMesh(CartW, CartH, CartD, 0.02f);
            var renderer = body.AddComponent<MeshRenderer>();
            renderer.material = Solid(new Color(0.60f, 0.60f, 0.62f));
            // Generous invisible grab volume so the cart is easy to catch
            // by ray at arm's length.
            var grabVol = new GameObject("CartGrabVolume");
            grabVol.transform.SetParent(_cartGroup.transform, false);
            grabVol.layer = InteractableLayer;
            var box = grabVol.AddComponent<BoxCollider>();
            box.size = new Vector3(CartW * 1.6f, CartH * 1.6f, 0.09f);
            _cartCollider = box;

            // Top-edge notch, faked with a sunk dark inset.
            var notch = GameObject.CreatePrimitive(PrimitiveType.Cube);
            notch.name = "Notch";
            notch.transform.SetParent(_cartGroup.transform, false);
            notch.transform.localPosition = new Vector3(0f, CartH / 2f - 0.004f, 0f);
            notch.transform.localScale = new Vector3(0.035f, 0.014f, CartD * 0.7f);
            notch.layer = InteractableLayer;
            Destroy(notch.GetComponent<Collider>());
            notch.GetComponent<MeshRenderer>().material = Solid(new Color(0.08f, 0.08f, 0.10f));

            // Yellow label in a recessed well on the viewer face (-Z).
            // Pikachu art comes from her own ROM data (PikachuSprite rows).
            LabelQuad("LabelRecess", new Vector3(0f, -0.008f, -0.0143f),
                new Vector3(0.20f, 0.155f, 1f), new Color(0.32f, 0.32f, 0.34f));
            LabelQuad("LabelBg", new Vector3(0f, -0.008f, -0.0146f),
                new Vector3(0.19f, 0.145f, 1f), new Color(1f, 0.80f, 0.10f));
            LabelText("LabelTitle", new Vector3(0f, 0.052f, -0.0149f), 0.011f,
                new Color(0.10f, 0.15f, 0.60f), "Pok\u00e9mon");
            LabelText("LabelGame", new Vector3(0f, 0.038f, -0.0149f), 0.0075f,
                new Color(0.70f, 0.10f, 0.10f), "YELLOW VERSION");
            LabelText("LabelEdition", new Vector3(0f, 0.028f, -0.0149f), 0.0045f,
                new Color(0.15f, 0.15f, 0.20f), "Special Pikachu Edition");
            LabelArt("LabelPikachu", new Vector3(0f, -0.018f, -0.0149f), 0.075f);
            LabelQuad("LabelGbcBar", new Vector3(0.02f, -0.068f, -0.0149f),
                new Vector3(0.15f, 0.014f, 1f), new Color(0.05f, 0.05f, 0.08f));
            LabelText("LabelGbc", new Vector3(0.02f, -0.068f, -0.0151f), 0.006f,
                Color.white, "GAME BOY COLOR");
            LabelQuad("LabelEsrb", new Vector3(-0.078f, -0.068f, -0.0149f),
                new Vector3(0.02f, 0.02f, 1f), Color.white);
            LabelText("LabelEsrbE", new Vector3(-0.078f, -0.068f, -0.0151f), 0.008f,
                new Color(0.1f, 0.1f, 0.1f), "E");

            // How-to hint under the cartridge; gone after the first open.
            var hgo = new GameObject("CartHint");
            hgo.transform.SetParent(_cartGroup.transform, false);
            hgo.transform.localPosition = new Vector3(0f, -0.135f, -0.01f);
            var htm = hgo.AddComponent<TextMesh>();
            htm.fontSize = 48;
            htm.characterSize = 0.004f;
            htm.anchor = TextAnchor.MiddleCenter;
            htm.alignment = TextAlignment.Center;
            htm.color = new Color(0.9f, 0.9f, 0.9f);
            htm.text = "PINCH BOTH ENDS + PULL\nOR HOLD TRIGGER + STICK UP";
            _hintLabel = hgo;
        }

        void LabelQuad(string name, Vector3 pos, Vector3 size, Color color)
        {
            // Identity rotation: quads and text read correctly from the
            // viewer side (-Z), same as the game screen.
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            q.transform.SetParent(_cartGroup.transform, false);
            q.transform.localPosition = pos;
            q.transform.localScale = size;
            Destroy(q.GetComponent<Collider>());
            var m = new Material(Shader.Find("Unlit/Color"));
            m.color = color;
            q.GetComponent<MeshRenderer>().material = m;
        }

        void LabelText(string name, Vector3 pos, float charSize, Color color, string text)
        {
            var tgo = new GameObject(name);
            tgo.transform.SetParent(_cartGroup.transform, false);
            tgo.transform.localPosition = pos;
            var tm = tgo.AddComponent<TextMesh>();
            tm.fontSize = 48;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            tm.text = text;
        }

        void LabelArt(string name, Vector3 pos, float size)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            q.transform.SetParent(_cartGroup.transform, false);
            q.transform.localPosition = pos;
            q.transform.localScale = new Vector3(size, size, 1f);
            Destroy(q.GetComponent<Collider>());
            var m = new Material(Shader.Find("Unlit/Transparent"));
            m.mainTexture = PikachuLabelTexture();
            q.GetComponent<MeshRenderer>().material = m;
        }

        static Texture2D PikachuLabelTexture()
        {
            // Same source as the Phase 3 companion: the front-sprite rows
            // baked from gfx/pokemon/front/pikachu.png, same vivid palette.
            string[] rows = PikachuSprite.Rows;
            int w = PikachuSprite.Width;
            int h = PikachuSprite.Height;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    char c = rows[y][x];
                    Color32 col = c == 'Y' ? new Color32(255, 255, 0, 255)
                        : c == 'O' ? new Color32(230, 115, 0, 255)
                        : c == 'K' ? new Color32(25, 25, 25, 255)
                        : new Color32(0, 0, 0, 0);
                    tex.SetPixel(x, h - 1 - y, col);
                }
            }
            tex.Apply(false);
            return tex;
        }

        static Mesh ChamferedCartMesh(float w, float h, float d, float c)
        {
            // Convex hexagon profile (front view), fan-triangulated caps.
            // Winding verified outward (front = cross(b-a, c-a) direction).
            Vector2[] p = new Vector2[]
            {
                new Vector2(-w / 2f, -h / 2f),
                new Vector2(w / 2f, -h / 2f),
                new Vector2(w / 2f, h / 2f - c),
                new Vector2(w / 2f - c, h / 2f),
                new Vector2(-w / 2f + c, h / 2f),
                new Vector2(-w / 2f, h / 2f - c),
            };
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float z0 = -d / 2f;
            float z1 = d / 2f;
            for (int cap = 0; cap < 2; cap++)
            {
                float z = cap == 0 ? z1 : z0;
                int center = verts.Count;
                verts.Add(new Vector3(0f, 0f, z));
                int[] ring = new int[p.Length];
                for (int i = 0; i < p.Length; i++)
                {
                    ring[i] = verts.Count;
                    verts.Add(new Vector3(p[i].x, p[i].y, z));
                }
                for (int i = 0; i < p.Length; i++)
                {
                    int j = (i + 1) % p.Length;
                    if (cap == 0)
                    {
                        tris.Add(center);
                        tris.Add(ring[i]);
                        tris.Add(ring[j]);
                    }
                    else
                    {
                        tris.Add(center);
                        tris.Add(ring[j]);
                        tris.Add(ring[i]);
                    }
                }
            }
            for (int i = 0; i < p.Length; i++)
            {
                int j = (i + 1) % p.Length;
                int a = verts.Count;
                verts.Add(new Vector3(p[i].x, p[i].y, z0));
                verts.Add(new Vector3(p[j].x, p[j].y, z0));
                verts.Add(new Vector3(p[j].x, p[j].y, z1));
                verts.Add(new Vector3(p[i].x, p[i].y, z1));
                tris.Add(a);
                tris.Add(a + 1);
                tris.Add(a + 2);
                tris.Add(a);
                tris.Add(a + 2);
                tris.Add(a + 3);
            }
            var mesh = new Mesh();
            mesh.name = "CartShell";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        void BuildWindow()
        {
            _winGroup = new GameObject("Window");
            _winGroup.transform.SetParent(transform, false);

            float sw = ScreenH * 160f / 144f;
            float fw = sw + FrameT * 2f;
            float fh = ScreenH + FrameT * 2f;
            _baseFw = fw;
            _baseFh = fh;
            var frameMat = Solid(new Color(0.12f, 0.12f, 0.16f));
            _frameColliders = new Collider[4];
            _frameColliders[0] = FrameBar(new Vector3(0f, fh / 2f - FrameT / 2f, 0f),
                new Vector3(fw, FrameT, 0.012f), frameMat, "FrameTop");
            _frameColliders[1] = FrameBar(new Vector3(0f, -fh / 2f + FrameT / 2f, 0f),
                new Vector3(fw, FrameT, 0.012f), frameMat, "FrameBottom");
            _frameColliders[2] = FrameBar(new Vector3(-fw / 2f + FrameT / 2f, 0f, 0f),
                new Vector3(FrameT, ScreenH, 0.012f), frameMat, "FrameLeft");
            _frameColliders[3] = FrameBar(new Vector3(fw / 2f - FrameT / 2f, 0f, 0f),
                new Vector3(FrameT, ScreenH, 0.012f), frameMat, "FrameRight");

            var screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            screen.name = "Screen";
            screen.transform.SetParent(_winGroup.transform, false);
            screen.transform.localScale = new Vector3(sw, ScreenH, 1f);
            screen.layer = InteractableLayer;
            Destroy(screen.GetComponent<MeshCollider>());
            var sbox = screen.AddComponent<BoxCollider>();
            sbox.size = new Vector3(1f, 1f, 0.05f);
            _screenCollider = sbox;

            // Generous invisible grab volume so the window is easy to catch
            // by ray. Screen/buttons keep tap priority (checked first).
            var backing = new GameObject("GrabBacking");
            backing.transform.SetParent(_winGroup.transform, false);
            backing.layer = InteractableLayer;
            var bbox = backing.AddComponent<BoxCollider>();
            bbox.size = new Vector3(fw + 0.09f, fh + 0.09f, 0.05f);
            _backingCollider = bbox;
            var sm = new Material(Shader.Find("Unlit/Texture"));
            sm.color = Color.black;
            _screenRenderer = screen.GetComponent<MeshRenderer>();
            _screenRenderer.material = sm;

            // Chrome lives on the root in real meters so it never scales
            // with the window; LayoutChrome positions it from _winSize.
            var sgo = new GameObject("StatusLabel");
            sgo.transform.SetParent(transform, false);
            _statusLabel = sgo.AddComponent<TextMesh>();
            _statusLabel.fontSize = 48;
            _statusLabel.characterSize = 0.012f;
            _statusLabel.anchor = TextAnchor.UpperCenter;
            _statusLabel.alignment = TextAlignment.Center;
            _statusLabel.color = new Color(0.7f, 0.9f, 0.7f);

            Vector3 btnSize = new Vector3(0.09f, 0.05f, 0.02f);
            _menuButton = Button3D.Create(transform, Vector3.zero, btnSize,
                "MENU", Color.white);
            _menuButton.OnTapAction = () =>
            {
                if (_menu != null)
                    _menu.Toggle();
            };
            _mapButton = Button3D.Create(transform, Vector3.zero, btnSize,
                "MAP", Color.white);
            _mapButton.OnTapAction = () =>
            {
                if (_mapMode != null)
                    _mapMode.Toggle();
            };

            _handleKnob = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _handleKnob.name = "ResizeHandle";
            _handleKnob.transform.SetParent(transform, false);
            _handleKnob.transform.localScale = new Vector3(0.045f, 0.045f, 0.045f);
            _handleKnob.layer = InteractableLayer;
            var hm = new Material(Shader.Find("Unlit/Color"));
            hm.color = new Color(0.85f, 0.12f, 0.15f);
            _handleKnob.GetComponent<MeshRenderer>().material = hm;
            var hcol = _handleKnob.GetComponent<SphereCollider>();
            hcol.radius = 0.9f; // generous: 0.045m knob, ~0.08m catch
            _handleCollider = hcol;
            LayoutChrome();
        }

        /// <summary>Positions fixed-size chrome from the current window size.</summary>
        void LayoutChrome()
        {
            float winH = _winSize * _baseFh / _baseFw;
            _menuButton.transform.localPosition =
                new Vector3(_winSize / 2f + 0.075f, winH / 2f - 0.05f, 0f);
            _mapButton.transform.localPosition =
                new Vector3(_winSize / 2f + 0.075f, winH / 2f - 0.115f, 0f);
            _handleKnob.transform.localPosition =
                new Vector3(_winSize / 2f, -winH / 2f, 0f);
            _statusLabel.transform.localPosition =
                new Vector3(0f, -winH / 2f - 0.05f, 0f);
        }

        Collider FrameBar(Vector3 pos, Vector3 size, Material mat, string name)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name;
            bar.transform.SetParent(_winGroup.transform, false);
            bar.transform.localPosition = pos;
            bar.transform.localScale = size;
            bar.layer = InteractableLayer;
            bar.GetComponent<MeshRenderer>().material = mat;
            return bar.GetComponent<Collider>();
        }

        // ---------- morph ----------

        void ToWindow()
        {
            if (IsWindow)
                return;
            ClearHolds();
            IsWindow = true;
            if (_hintLabel != null)
            {
                Destroy(_hintLabel);
                _hintLabel = null;
            }
            _cartGroup.SetActive(false);
            _winGroup.SetActive(true);
            SetChromeVisible(true);
            ApplyWindowSize();
            PlaceWindowOnOpen();
            SavePlacement();
            Debug.Log("[CartridgeWindow] -> window");
        }

        /// <summary>
        /// Fresh input state across the morph. Stale hold offsets from the
        /// stretch (plus leaked velocity) were the open drift: on asymmetric
        /// release the surviving hold yanked the window, and the yank's
        /// velocity survived into free drift because OnUp only zeroed it
        /// while still stretching.
        /// </summary>
        void ClearHolds()
        {
            _leftHold.active = false;
            _leftHold.handle = false;
            _leftHold.dist = 0f;
            _rightHold.active = false;
            _rightHold.handle = false;
            _rightHold.dist = 0f;
            _stretching = false;
            _vel = Vector3.zero;
        }

        /// <summary>Force cartridge form (boot always starts here).</summary>
        public void ShowCartridge()
        {
            if (IsWindow)
                ToCart();
        }

        void ToCart()
        {
            if (!IsWindow && _winGroup.activeSelf == false && _cartGroup.activeSelf)
            {
                ApplyScale();
                return;
            }
            ClearHolds();
            IsWindow = false;
            _scaleF = MinF;
            _winGroup.SetActive(false);
            _cartGroup.SetActive(true);
            SetChromeVisible(false);
            ApplyScale();
            SavePlacement();
            Debug.Log("[CartridgeWindow] -> cartridge");
        }

        void SetChromeVisible(bool visible)
        {
            if (_menuButton != null)
                _menuButton.gameObject.SetActive(visible);
            if (_mapButton != null)
                _mapButton.gameObject.SetActive(visible);
            if (_handleKnob != null)
                _handleKnob.SetActive(visible);
        }

        void ApplyScale()
        {
            _cartGroup.transform.localScale = Vector3.one * _scaleF;
            ApplyWindowSize();
        }

        void ApplyWindowSize()
        {
            _winGroup.transform.localScale = Vector3.one * (_winSize / _baseFw);
            LayoutChrome();
        }

        /// <summary>
        /// Thumbstick scaling while held: grows the cartridge into the
        /// window (morph at 2x); in window form resizes in meters, and
        /// pushing below minimum shrinks back into the cartridge.
        /// </summary>
        public void AdjustScale(float dy)
        {
            if (!IsWindow)
            {
                _scaleF = Mathf.Clamp(_scaleF + dy * 3f, MinF, MaxF);
                ApplyScale();
                if (_scaleF >= ToWindowF)
                    ToWindow();
                return;
            }
            if (dy < 0f && _winSize <= MinWinW + 1e-4f)
            {
                ToCart();
                return;
            }
            _winSize = Mathf.Clamp(_winSize + dy * StickResizeRate, MinWinW, MaxWinW);
            ApplyWindowSize();
        }

        /// <summary>Yaw the shell around world-up (stays upright).</summary>
        public void RotateYaw(float radians)
        {
            transform.Rotate(0f, radians * Mathf.Rad2Deg, 0f, Space.World);
        }

        /// <summary>
        /// Stable open placement: the saved pose when one exists and is
        /// still in front of the user, else head-forward at eye level.
        /// Never inherits velocity: the window stays put until moved.
        /// </summary>
        void PlaceWindowOnOpen()
        {
            Transform head = HeadTransform();
            if (head != null)
            {
                Vector3 pos;
                Quaternion rot;
                float savedSize;
                bool wasWindow;
                if (AppSettings.LoadWindowPlacement(out pos, out rot, out savedSize, out wasWindow) &&
                    savedSize >= MinWinW - 0.01f &&
                    WindowPlacement.IsInFrontOfUser(head.position, head.forward, pos))
                {
                    transform.position = pos;
                    transform.rotation = rot;
                    Debug.Log("[CartridgeWindow] window restored at " + pos);
                    return;
                }
                Vector3 fwd = head.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f)
                    fwd = Vector3.forward;
                fwd.Normalize();
                transform.position = head.position + fwd * OpenDist;
                transform.position = new Vector3(
                    transform.position.x, head.position.y, transform.position.z);
                transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
                Debug.Log("[CartridgeWindow] window placed at " + transform.position);
            }
        }

        static Transform HeadTransform()
        {
            var rig = Object.FindObjectOfType<OVRCameraRig>();
            if (rig != null && rig.centerEyeAnchor != null)
                return rig.centerEyeAnchor;
            if (Camera.main != null)
                return Camera.main.transform;
            return null;
        }

        /// <summary>Phase 5: reopen where she left it (called once at boot).</summary>
        public void RestorePlacement(Vector3 pos, Quaternion rot, float scaleF, bool isWindow)
        {
            transform.position = pos;
            transform.rotation = rot;
            if (isWindow)
                _winSize = Mathf.Clamp(scaleF, MinWinW, MaxWinW);
            else
                _scaleF = Mathf.Clamp(scaleF, MinF, MaxF);
            ApplyScale();
            if (isWindow)
                ToWindow();
            else
                ToCart();
            _placeSavedPos = pos;
            _placeSavedF = CurrentSize();
            _placementReady = true;
            Debug.Log("[CartridgeWindow] placement restored.");
        }

        float CurrentSize()
        {
            return IsWindow ? _winSize : _scaleF;
        }

        /// <summary>
        /// Spawn/reset the shell directly in front of the headset, facing
        /// the user. Used at boot and by recenter (pause menu / R key).
        /// The window recenters at viewing distance and eye level.
        /// </summary>
        public void PlaceInFrontOf(Transform head)
        {
            if (head == null)
                return;
            ClearHolds();
            Vector3 fwd = head.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                fwd = Vector3.forward;
            fwd.Normalize();
            if (IsWindow)
            {
                transform.position = head.position + fwd * OpenDist;
                transform.position = new Vector3(
                    transform.position.x, head.position.y, transform.position.z);
            }
            else
            {
                Vector3 pos;
                Quaternion rot;
                WindowPlacement.ComputeFrontPlacement(head.position, head.forward,
                    out pos, out rot);
                transform.position = pos;
            }
            transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            _placeSavedPos = transform.position;
            _placeSavedF = CurrentSize();
            _placementReady = true;
            Debug.Log("[CartridgeWindow] placed in front at " + transform.position);
        }

        public void PlaceAbove(Vector3 mapPos, Transform head)
        {
            ClearHolds();
            transform.position = mapPos + Vector3.up * 1.0f;
            Vector3 fwd = head != null ? head.forward : Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                fwd = Vector3.forward;
            transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            _placeSavedPos = transform.position;
            _placeSavedF = CurrentSize();
            _placementReady = true;
            Debug.Log("[CartridgeWindow] placed above map at " + transform.position);
        }

        public void SavePlacement()
        {
            if (!_placementReady)
                return;
            AppSettings.SaveWindowPlacement(transform.position, transform.rotation, CurrentSize(), IsWindow);
            _placeSavedPos = transform.position;
            _placeSavedF = CurrentSize();
        }

        void OnApplicationQuit()
        {
            SavePlacement();
        }

        void UpdatePlacementSave()
        {
            // Never persist before the first real placement: the window
            // sits at the origin until boot puts it in front of the user,
            // and saving that origin would pin it to the floor forever.
            if (!_placementReady)
                return;
            // Cheap insurance alongside quit-save: persist if moved/resized.
            _placeSaveT -= Time.unscaledDeltaTime;
            if (_placeSaveT > 0f)
                return;
            _placeSaveT = 5f;
            if (Vector3.Distance(transform.position, _placeSavedPos) > 0.02f ||
                Mathf.Abs(CurrentSize() - _placeSavedF) > 0.01f)
            {
                SavePlacement();
            }
        }

        // ---------- per-frame ----------

        void Update()
        {
            if (PinchInput.I == null)
                return;

            HandleHand(PinchInput.I.Left, _leftHold);
            HandleHand(PinchInput.I.Right, _rightHold);
            UpdateStretch();
            UpdateFreeDrift();
            UpdateStartPulse();
            UpdateScreenTexture();
            UpdateStatusLabel();
            UpdateMenuHover();
            UpdatePlacementSave();
        }

        void HandleHand(PinchInput.HandState hand, Hold hold)
        {
            if (hand.DownThisFrame)
                OnDown(hand, hold);
            else if (hand.UpThisFrame)
                OnUp(hand, hold);

            if (hold.pendingTap && hand.IsPinching && !hand.UpThisFrame)
                MaybeConvertPending(hand, hold);
            if (hold.active && !_stretching)
                Follow(hand, hold);
        }

        void OnDown(PinchInput.HandState hand, Hold hold)
        {
            // Tap targets first (screen, menu button).
            if (IsWindow)
            {
                if (TryHandleGrab(hand, hold))
                    return;
                Vector3 tapPoint;
                bool tapFar;
                float tapDist;
                if (TryScreenPoint(hand, out tapPoint, out tapFar, out tapDist))
                {
                    // Screen press starts undecided: quick still release =
                    // tap (Start); move or hold = grab. Pointing at the
                    // screen used to only ever tap, which made far-ray
                    // grabs (and stick turning) nearly impossible.
                    hold.active = false;
                    hold.far = tapFar;
                    hold.dist = tapDist;
                    hold.offset = transform.position - tapPoint;
                    hold.pendingTap = true;
                    hold.pendingPoint = tapPoint;
                    hold.pendingTime = Time.unscaledTime;
                    return;
                }
                if (_menuButton != null &&
                    (NearHit(_menuButton.Collider, hand.PinchPoint, NearTapR) ||
                     RayHit(_menuButton.Collider, hand)))
                {
                    hold.active = false;
                    hold.far = true;
                    hold.dist = -2f; // marker: pending menu tap
                    return;
                }
                if (_mapButton != null &&
                    (NearHit(_mapButton.Collider, hand.PinchPoint, NearTapR) ||
                     RayHit(_mapButton.Collider, hand)))
                {
                    hold.active = false;
                    hold.far = true;
                    hold.dist = -3f; // marker: pending map tap
                    return;
                }
            }

            // Grab: near sphere, else far ray.
            if (TryNearGrab(hand, hold))
                return;
            TryFarGrab(hand, hold);
        }

        void OnUp(PinchInput.HandState hand, Hold hold)
        {
            if (hold.pendingTap)
            {
                hold.pendingTap = false;
                if (hand.TappedThisFrame)
                    PulseStart();
                return;
            }
            if (hold.dist == -2f)
            {
                hold.dist = 0f;
                if (hand.TappedThisFrame && _menuButton != null)
                    _menuButton.Tap();
                return;
            }
            if (hold.dist == -3f)
            {
                hold.dist = 0f;
                if (hand.TappedThisFrame && _mapButton != null)
                    _mapButton.Tap();
                return;
            }
            if (hold.active)
            {
                hold.active = false;
                hold.handle = false;
                if (_stretching)
                    _stretching = false;
                _vel = Vector3.zero;
            }
        }

        /// <summary>Corner handle: grab + drag radially to resize (Step 4).</summary>
        bool TryHandleGrab(PinchInput.HandState hand, Hold hold)
        {
            Vector3 anchor;
            bool far;
            if (NearHit(_handleCollider, hand.PinchPoint, NearTapR))
            {
                anchor = hand.PinchPoint;
                far = false;
            }
            else
            {
                Vector3 o, d;
                if (!hand.GetRay(out o, out d))
                    return false;
                // RaycastAll: the grab backing is hit first, the knob after.
                RaycastHit[] hits = Physics.RaycastAll(o, d, FarRayM, 1 << InteractableLayer);
                bool found = false;
                float hdist = 0f;
                foreach (RaycastHit h in hits)
                {
                    if (h.collider == _handleCollider)
                    {
                        found = true;
                        hdist = h.distance;
                        break;
                    }
                }
                if (!found)
                    return false;
                anchor = o + d * hdist;
                far = true;
                hold.dist = hdist;
            }
            float dist = Vector3.Distance(anchor, transform.position);
            if (dist <= 0.05f)
                return false;
            hold.active = true;
            hold.handle = true;
            hold.far = far;
            if (!far)
                hold.dist = 0f;
            hold.offset = Vector3.zero;
            _handleStartDist = dist;
            _handleStartSize = _winSize;
            _vel = Vector3.zero;
            return true;
        }

        bool TryScreenPoint(PinchInput.HandState hand, out Vector3 point,
            out bool far, out float dist)
        {
            point = hand.PinchPoint;
            far = false;
            dist = 0f;
            if (NearHit(_screenCollider, hand.PinchPoint, NearTapR))
                return true;
            Vector3 o, d;
            if (!hand.GetRay(out o, out d))
                return false;
            RaycastHit[] hits = Physics.RaycastAll(o, d, FarRayM, 1 << InteractableLayer);
            foreach (RaycastHit h in hits)
            {
                if (h.collider == _screenCollider)
                {
                    point = h.point;
                    far = true;
                    dist = h.distance;
                    return true;
                }
            }
            return false;
        }

        void MaybeConvertPending(PinchInput.HandState hand, Hold hold)
        {
            Vector3 cur;
            if (hold.far)
            {
                Vector3 o, d;
                if (!hand.GetRay(out o, out d))
                    return;
                cur = o + d * hold.dist;
            }
            else
            {
                cur = hand.PinchPoint;
            }
            if (Vector3.Distance(cur, hold.pendingPoint) > PinchInput.HandState.TapMaxMove ||
                Time.unscaledTime - hold.pendingTime > 0.30f)
            {
                hold.pendingTap = false;
                hold.active = true;
            }
        }

        bool TryNearGrab(PinchInput.HandState hand, Hold hold)
        {
            if (GrabHit(hand.PinchPoint, NearGrabR))
            {
                hold.active = true;
                hold.far = false;
                hold.dist = 0f;
                hold.offset = transform.position - hand.PinchPoint;
                _vel = Vector3.zero;
                return true;
            }
            return false;
        }

        bool TryFarGrab(PinchInput.HandState hand, Hold hold)
        {
            Vector3 o, d;
            if (!hand.GetRay(out o, out d))
                return false;
            RaycastHit hit;
            int mask = 1 << InteractableLayer;
            if (!Physics.Raycast(o, d, out hit, FarRayM, mask))
                return false;
            if (!IsGrabCollider(hit.collider))
                return false;
            hold.active = true;
            hold.far = true;
            hold.dist = hit.distance;
            hold.offset = transform.position - hit.point;
            _vel = Vector3.zero;
            return true;
        }

        void Follow(PinchInput.HandState hand, Hold hold)
        {
            if (hold.handle)
            {
                DragHandle(hand, hold);
                return;
            }
            Vector3 target;
            if (hold.far)
            {
                Vector3 o, d;
                if (!hand.GetRay(out o, out d))
                    return;
                target = o + d * hold.dist + hold.offset;
            }
            else
            {
                target = hand.PinchPoint + hold.offset;
            }
            Vector3 prev = transform.position;
            float k = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);
            transform.position = Vector3.Lerp(prev, target, k);
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f)
                _vel = Vector3.Lerp(_vel, (transform.position - prev) / dt, 0.35f);
            ClampToRoom();
        }

        void DragHandle(PinchInput.HandState hand, Hold hold)
        {
            Vector3 p;
            if (hold.far)
            {
                Vector3 o, d;
                if (!hand.GetRay(out o, out d))
                    return;
                p = o + d * hold.dist;
            }
            else
            {
                p = hand.PinchPoint;
            }
            float dist = Vector3.Distance(p, transform.position);
            if (dist <= 0.05f || _handleStartDist <= 0.05f)
                return;
            float raw = _handleStartSize * dist / _handleStartDist;
            if (raw < MinWinW)
            {
                ToCart();
                return;
            }
            _winSize = Mathf.Clamp(raw, MinWinW, MaxWinW);
            ApplyWindowSize();
            _vel = Vector3.zero;
        }

        /// <summary>Yaw of the left-to-right hand axis, for twist turning.</summary>
        static float HandsYaw()
        {
            Vector3 d = PinchInput.I.Right.PinchPoint - PinchInput.I.Left.PinchPoint;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        void UpdateStretch()
        {
            // Handle drags resize on their own; never stretch with them.
            bool both = _leftHold.active && _rightHold.active &&
                        !_leftHold.handle && !_rightHold.handle;
            if (both && !_stretching)
            {
                float d = Vector3.Distance(PinchInput.I.Left.PinchPoint,
                    PinchInput.I.Right.PinchPoint);
                if (d > 0.05f)
                {
                    _stretching = true;
                    _stretchStartDist = d;
                    _stretchStartF = _scaleF;
                    _stretchStartSize = _winSize;
                    _twistPrevAng = HandsYaw();
                    _twistHasPrev = true;
                    _vel = Vector3.zero;
                }
            }
            else if (!both && _stretching)
            {
                _stretching = false;
                _twistHasPrev = false;
                _vel = Vector3.zero;
            }

            if (!_stretching)
                return;
            float dist = Vector3.Distance(PinchInput.I.Left.PinchPoint,
                PinchInput.I.Right.PinchPoint);
            if (dist <= 0.05f || _stretchStartDist <= 0.05f)
                return;
            // Two-hand twist turns the shell (works in both forms).
            float ang = HandsYaw();
            if (_twistHasPrev)
                RotateYaw(Mathf.DeltaAngle(_twistPrevAng, ang) * Mathf.Deg2Rad);
            _twistPrevAng = ang;
            _twistHasPrev = true;
            if (!IsWindow)
            {
                _scaleF = Mathf.Clamp(_stretchStartF * dist / _stretchStartDist, MinF, MaxF);
                ApplyScale();
                if (_scaleF >= ToWindowF)
                    ToWindow();
                return;
            }
            float raw = _stretchStartSize * dist / _stretchStartDist;
            if (raw < MinWinW)
            {
                ToCart();
                return;
            }
            _winSize = Mathf.Clamp(raw, MinWinW, MaxWinW);
            ApplyWindowSize();
        }

        void UpdateFreeDrift()
        {
            // Zero-G throw is a cartridge toy. The window never self-moves.
            if (IsWindow)
                return;
            if (_leftHold.active || _rightHold.active || _stretching)
                return;
            if (_vel.sqrMagnitude < 0.0001f)
                return;
            transform.position += _vel * Time.unscaledDeltaTime;
            _vel *= Mathf.Exp(-1.5f * Time.unscaledDeltaTime);
            ClampToRoom();
        }

        void ClampToRoom()
        {
            Vector3 p = transform.position;
            p.y = Mathf.Clamp(p.y, 0.05f, 2.6f);
            Camera head = Camera.main;
            if (head != null)
            {
                Vector3 hp = head.transform.position;
                Vector3 flat = new Vector3(p.x - hp.x, 0f, p.z - hp.z);
                if (flat.magnitude > 3f)
                {
                    flat = flat.normalized * 3f;
                    p.x = hp.x + flat.x;
                    p.z = hp.z + flat.z;
                }
            }
            transform.position = p;
        }

        void UpdateStartPulse()
        {
            if (_startTimer <= 0f)
                return;
            _startTimer -= Time.unscaledDeltaTime;
            if (_startTimer <= 0f && _runner != null && _runner.Core != null)
                _runner.Core.SetButton(GBButton.Start, false);
        }

        void PulseStart()
        {
            if (_runner == null || _runner.Core == null ||
                _runner.State != EmulatorRunner.BootState.Running || _runner.Paused)
            {
                return;
            }
            _runner.Core.SetButton(GBButton.Start, true);
            _startTimer = 0.12f;
        }

        void UpdateScreenTexture()
        {
            if (!IsWindow || _runner == null || _screenRenderer == null)
                return;
            Texture2D t = _runner.ScreenTexture;
            if (t != null && t != _boundTexture)
            {
                _boundTexture = t;
                _screenRenderer.material.mainTexture = t;
                _screenRenderer.material.color = Color.white;
            }
        }

        void UpdateStatusLabel()
        {
            if (_statusLabel == null)
                return;
            _statusLabel.gameObject.SetActive(IsWindow && HudOn);
            if (!IsWindow || !HudOn || _runner == null)
                return;
            _statusT -= Time.unscaledDeltaTime;
            if (_statusT > 0f)
                return;
            _statusT = 0.25f;
            string s = _runner.State.ToString();
            if (_runner.State == EmulatorRunner.BootState.Running && AppSettings.Debug)
                s += $"  {_runner.Fps:0}fps  {_runner.FramesEmulated}f\nSTICK L/R: TURN  U/D: SIZE";
            else if (!string.IsNullOrEmpty(_runner.StatusMessage))
                s = _runner.StatusMessage.Split('\n')[0];
            _statusLabel.text = s;
            if (_handleKnob != null)
            {
                var knobRenderer = _handleKnob.GetComponent<MeshRenderer>();
                if (knobRenderer != null)
                    knobRenderer.enabled = AppSettings.Debug;
            }
        }

        void UpdateMenuHover()
        {
            if (!IsWindow)
                return;
            if (_menuButton != null)
                _menuButton.SetHover(ButtonHovered(_menuButton));
            if (_mapButton != null)
                _mapButton.SetHover(ButtonHovered(_mapButton));
        }

        bool ButtonHovered(Button3D button)
        {
            if (PinchInput.I.Left.GetRay(out var o1, out var d1) &&
                RayHits(o1, d1, button.Collider))
                return true;
            return PinchInput.I.Right.GetRay(out var o2, out var d2) &&
                   RayHits(o2, d2, button.Collider);
        }

        // ---------- hit helpers ----------

        bool IsGrabCollider(Collider c)
        {
            if (c == null)
                return false;
            if (!IsWindow)
                return c == _cartCollider;
            if (c == _screenCollider)
                return false;
            if (_menuButton != null && c == _menuButton.Collider)
                return false;
            if (_mapButton != null && c == _mapButton.Collider)
                return false;
            if (_handleCollider != null && c == _handleCollider)
                return false;
            return true; // frame bars + grab backing (all interactable)
        }

        bool GrabHit(Vector3 point, float r)
        {
            if (!IsWindow)
                return NearHit(_cartCollider, point, r);
            if (NearHit(_backingCollider, point, r))
                return true;
            if (_frameColliders == null)
                return false;
            foreach (var c in _frameColliders)
            {
                if (NearHit(c, point, r))
                    return true;
            }
            return false;
        }

        static bool NearHit(Collider c, Vector3 point, float r)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy)
                return false;
            return Vector3.Distance(c.ClosestPoint(point), point) <= r;
        }

        static bool RayHit(Collider c, PinchInput.HandState hand)
        {
            Vector3 o, d;
            if (c == null || !hand.GetRay(out o, out d))
                return false;
            return RayHits(o, d, c);
        }

        static bool RayHits(Vector3 o, Vector3 d, Collider c)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy)
                return false;
            // RaycastAll: the grab backing surrounds the screen/buttons, so
            // a first-hit test would never see them.
            int mask = 1 << InteractableLayer;
            RaycastHit[] hits = Physics.RaycastAll(o, d, FarRayM, mask);
            foreach (RaycastHit h in hits)
            {
                if (h.collider == c)
                    return true;
            }
            return false;
        }
    }
}
