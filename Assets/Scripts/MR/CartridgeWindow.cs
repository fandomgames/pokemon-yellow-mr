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
    [DefaultExecutionOrder(-50)] // claims pinches before MapMode (see PinchInput.Owner)
    public class CartridgeWindow : MonoBehaviour
    {
        public const int InteractableLayer = 8;

        // Real DMG Game Boy cart: 57mm wide x 65mm tall x ~8mm deep (taller
        // than wide). Shown at 20cm tall = x3.08 scale. (Was 22.8 x 20cm:
        // width/height swapped.)
        const float CartScale = 0.20f / 0.065f;
        const float CartW = 0.057f * CartScale;  // 0.175
        const float CartH = 0.065f * CartScale;  // 0.200
        const float CartD = 0.0077f * CartScale; // 0.0237
        const float CartCornerCut = 0.0062f * CartScale; // top-right diagonal
        const float CartCornerSoft = 0.001f * CartScale; // other corners
        // Label: ~48.75 x 36.5mm (4:3, matches the baked texture), lower
        // part of the face, below the moulded top band.
        const float LabelW = 0.04875f * CartScale;
        const float LabelH = LabelW * 0.75f;
        const float LabelCY = -0.0052f * CartScale;
        const float ScreenH = 0.11f;
        const float FrameT = 0.009f;
        const float NearGrabR = 0.11f;
        const float NearTapR = 0.05f;
        // Pinch-on-button radius. Tighter than NearTapR: the buttons sit on
        // the frame, and a frame grab right beside one must not fire it.
        const float NearButtonR = 0.02f;
        // Seated-on-frame window buttons (meters, real size).
        static readonly Vector3 WinBtnSize = new Vector3(0.06f, 0.026f, 0.012f);
        const float WinBtnGap = 0.012f;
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
        readonly bool[] _confPrevA = new bool[2];
        readonly bool[] _confPrevTrig = new bool[2];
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
        float _twistFiltAng;
        bool _twistHasPrev;
        float _handleStartDist;
        float _handleStartSize;
        Vector3 _vel;
        float _startTimer;
        float _statusT;
        EmulatorRunner.BootState _lastBootState = (EmulatorRunner.BootState)(-1);
        float _stateSince;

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
            // Far-follow target tracking (speed-adaptive rate).
            public Vector3 lastTarget;
            public int lastFrame = -10;
            public float targetSpeed;
            // Loosened-pinch grace: time the pinch opened, -1 = none.
            public float releaseAt = -1f;
            public float startT;
        }

        // Far grab follow. Deadzone is angular, so it scales with grab
        // distance like the noise does (a fixed 5mm was ~0.15 deg at 2m,
        // well under hand-ray jitter). Soft deadzone: only the excess beyond
        // it is followed, so noise never triggers a catch-up step. Rate is
        // 4.5/s while she holds still and opens toward FarRateMoving as the
        // target really moves, so a deliberate move doesn't trail.
        const float FarDeadAngle = 0.0105f; // tan(0.6 deg)
        const float FarDeadMin = 0.005f;
        const float FarDeadMax = 0.02f;
        // Smash Bros 64 MR a629c8f tuning: quicker far settle (was 4.5/14),
        // near dead zone + calm-still/snappy-moving rate, loosened-pinch grace.
        const float FarRateStill = 6f;
        const float FarRateMoving = 18f;
        const float NearDead = 0.003f;        // m: above pinch-point jitter
        const float NearRateStill = 7f;
        const float NearRateMoving = 20f;
        const float HoldReleaseGrace = 0.15f; // s a loosened pinch keeps the window
        const float FarMoveSpeedLo = 0.15f; // m/s: below this = holding still
        const float FarMoveSpeedHi = 0.8f;  // m/s: at/above this = full rate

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

            // Grey DMG shell: one diagonal cut on the top-right corner (the
            // real cart's silhouette), other corners just softened.
            var body = new GameObject("CartBody");
            body.transform.SetParent(_cartGroup.transform, false);
            body.layer = InteractableLayer;
            var filter = body.AddComponent<MeshFilter>();
            filter.mesh = ChamferedCartMesh(CartProfile(), CartD);
            var renderer = body.AddComponent<MeshRenderer>();
            renderer.materials = new Material[]
            {
                Solid(new Color(0.60f, 0.60f, 0.62f)),
                Solid(new Color(0.52f, 0.52f, 0.55f)),
            };
            // Generous invisible grab volume so the cart is easy to catch
            // by ray at arm's length.
            var grabVol = new GameObject("CartGrabVolume");
            grabVol.transform.SetParent(_cartGroup.transform, false);
            grabVol.layer = InteractableLayer;
            var box = grabVol.AddComponent<BoxCollider>();
            box.size = new Vector3(CartW * 1.6f, CartH * 1.6f, 0.09f);
            _cartCollider = box;

            BuildMoldedDetail();

            float front = -CartD / 2f;
            // Label recess: a darker lip just around the label reads as the
            // sunken label area of the real shell.
            var recess = GameObject.CreatePrimitive(PrimitiveType.Quad);
            recess.name = "LabelRecess";
            recess.transform.SetParent(_cartGroup.transform, false);
            recess.transform.localPosition = new Vector3(0f, LabelCY, front - 0.0002f);
            recess.transform.localScale = new Vector3(LabelW + 0.006f, LabelH + 0.006f, 1f);
            Destroy(recess.GetComponent<Collider>());
            recess.GetComponent<MeshRenderer>().material = Solid(new Color(0.40f, 0.40f, 0.43f));

            // One baked label quad in the recess.
            var label = GameObject.CreatePrimitive(PrimitiveType.Quad);
            label.name = "Label";
            label.transform.SetParent(_cartGroup.transform, false);
            label.transform.localPosition = new Vector3(0f, LabelCY, front - 0.0005f);
            label.transform.localScale = new Vector3(LabelW, LabelH, 1f);
            Destroy(label.GetComponent<Collider>());
            var lm = new Material(Shader.Find("Standard"));
            lm.mainTexture = BakeLabelTexture();
            lm.SetFloat("_Glossiness", 0.4f);
            label.GetComponent<MeshRenderer>().material = lm;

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

        static readonly System.Collections.Generic.Dictionary<char, byte> LabelBytes =
            new System.Collections.Generic.Dictionary<char, byte>
            {
                { 'A', 0x80 }, { 'B', 0x81 }, { 'C', 0x82 }, { 'E', 0x84 },
                { 'G', 0x86 }, { 'I', 0x88 }, { 'L', 0x8B }, { 'M', 0x8C },
                { 'N', 0x8D }, { 'O', 0x8E }, { 'P', 0x8F }, { 'R', 0x91 },
                { 'S', 0x92 }, { 'V', 0x95 }, { 'W', 0x96 }, { 'Y', 0x98 },
                { 'a', 0xA0 }, { 'c', 0xA2 }, { 'd', 0xA3 }, { 'e', 0xA4 },
                { 'h', 0xA7 }, { 'i', 0xA8 }, { 'k', 0xAA }, { 'l', 0xAB },
                { 'm', 0xAC }, { 'n', 0xAD }, { 'o', 0xAE }, { 'p', 0xAF },
                { 't', 0xB3 }, { 'u', 0xB4 }, { 'é', 0xBA },
            };

        static Texture2D BakeLabelTexture()
        {
            const int TW = 512;
            const int TH = 384;
            var tex = new Texture2D(TW, TH, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            var px = new Color32[TW * TH];
            var edge = new Color32(82, 82, 87, 255);
            for (int i = 0; i < px.Length; i++)
                px[i] = edge;
            FillRect(px, TW, TH, 14, 14, TW - 28, TH - 28, new Color32(255, 204, 26, 255));
            byte[] font = PokemonYellowMR.Map.MapData.FontPixels();
            BlitGlyphs(px, TW, TH, font, "Pokémon", 60, 30, 7, new Color32(26, 38, 153, 255));
            BlitGlyphs(px, TW, TH, font, "YELLOW VERSION", 32, 102, 4, new Color32(179, 26, 26, 255));
            BlitGlyphs(px, TW, TH, font, "Special Pikachu Edition", 80, 142, 2,
                new Color32(38, 38, 51, 255));
            BlitPikachu(px, TW, TH, 176, 168, 4);
            FillRect(px, TW, TH, 150, 338, 340, 26, new Color32(13, 13, 20, 255));
            BlitGlyphs(px, TW, TH, font, "GAME BOY COLOR", 216, 341, 2,
                new Color32(255, 255, 255, 255));
            FillRect(px, TW, TH, 24, 334, 30, 30, new Color32(255, 255, 255, 255));
            BlitGlyphs(px, TW, TH, font, "E", 27, 337, 3, new Color32(26, 26, 26, 255));
            var cols = new Color32[TW * TH];
            for (int y = 0; y < TH; y++)
            {
                for (int x = 0; x < TW; x++)
                    cols[(TH - 1 - y) * TW + x] = px[y * TW + x];
            }
            tex.SetPixels32(cols);
            tex.Apply(false);
            return tex;
        }

        static void FillRect(Color32[] px, int tw, int th, int x0, int y0, int w, int h, Color32 c)
        {
            for (int y = y0; y < y0 + h; y++)
            {
                if (y < 0 || y >= th)
                    continue;
                for (int x = x0; x < x0 + w; x++)
                {
                    if (x < 0 || x >= tw)
                        continue;
                    px[y * tw + x] = c;
                }
            }
        }

        static void BlitGlyphs(Color32[] px, int tw, int th, byte[] font,
            string text, int x0, int y0, int scale, Color32 color)
        {
            if (font == null)
                return;
            int cx = x0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ')
                {
                    cx += 8 * scale;
                    continue;
                }
                byte b;
                if (!LabelBytes.TryGetValue(ch, out b) || b < 0x80)
                {
                    cx += 8 * scale;
                    continue;
                }
                int gi = (b - 0x80) * 64;
                if (gi < 0 || gi + 64 > font.Length)
                {
                    cx += 8 * scale;
                    continue;
                }
                for (int py = 0; py < 8; py++)
                {
                    for (int pxx = 0; pxx < 8; pxx++)
                    {
                        if (font[gi + py * 8 + pxx] == 0)
                            continue;
                        for (int sy = 0; sy < scale; sy++)
                        {
                            for (int sx = 0; sx < scale; sx++)
                            {
                                int dx = cx + pxx * scale + sx;
                                int dy = y0 + py * scale + sy;
                                if (dx >= 0 && dx < tw && dy >= 0 && dy < th)
                                    px[dy * tw + dx] = color;
                            }
                        }
                    }
                }
                cx += 8 * scale;
            }
        }

        static void BlitPikachu(Color32[] px, int tw, int th, int x0, int y0, int scale)
        {
            string[] rows = PikachuSprite.Rows;
            for (int y = 0; y < PikachuSprite.Height; y++)
            {
                for (int x = 0; x < PikachuSprite.Width; x++)
                {
                    char c = rows[y][x];
                    if (c == '.')
                        continue;
                    Color32 col = c == 'Y' ? new Color32(255, 255, 0, 255)
                        : c == 'O' ? new Color32(230, 115, 0, 255)
                        : c == 'K' ? new Color32(25, 25, 25, 255)
                        : c == 'R' ? new Color32(232, 50, 50, 255)
                        : c == 'W' ? new Color32(245, 245, 245, 255)
                        : new Color32(255, 255, 0, 255);
                    for (int sy = 0; sy < scale; sy++)
                    {
                        for (int sx = 0; sx < scale; sx++)
                        {
                            int dx = x0 + x * scale + sx;
                            int dy = y0 + y * scale + sy;
                            if (dx >= 0 && dx < tw && dy >= 0 && dy < th)
                                px[dy * tw + dx] = col;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Front-view outline of the DMG cart (counter-clockwise, convex):
        /// big diagonal cut at top-right, small softening elsewhere.
        /// </summary>
        static Vector2[] CartProfile()
        {
            float w = CartW / 2f;
            float h = CartH / 2f;
            float c = CartCornerCut;
            float r = CartCornerSoft;
            return new Vector2[]
            {
                new Vector2(-w + r, -h),
                new Vector2(w - r, -h),
                new Vector2(w, -h + r),
                new Vector2(w, h - c),
                new Vector2(w - c, h),
                new Vector2(-w + r, h),
                new Vector2(-w, h - r),
                new Vector2(-w, -h + r),
            };
        }

        static Mesh ChamferedCartMesh(Vector2[] p, float d)
        {
            // Convex profile (front view), fan-triangulated caps.
            // Winding verified outward (front = cross(b-a, c-a) direction).
            // Submesh 0 = viewer half, 1 = back half (darker plastic).
            var verts = new List<Vector3>();
            var front = new List<int>();
            var back = new List<int>();
            float z0 = -d / 2f;
            float z1 = d / 2f;
            for (int cap = 0; cap < 2; cap++)
            {
                float z = cap == 0 ? z1 : z0;
                List<int> tris = cap == 0 ? back : front;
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
                verts.Add(new Vector3(p[j].x, p[j].y, 0f));
                verts.Add(new Vector3(p[i].x, p[i].y, 0f));
                front.Add(a);
                front.Add(a + 1);
                front.Add(a + 2);
                front.Add(a);
                front.Add(a + 2);
                front.Add(a + 3);
                int b = verts.Count;
                verts.Add(new Vector3(p[i].x, p[i].y, 0f));
                verts.Add(new Vector3(p[j].x, p[j].y, 0f));
                verts.Add(new Vector3(p[j].x, p[j].y, z1));
                verts.Add(new Vector3(p[i].x, p[i].y, z1));
                back.Add(b);
                back.Add(b + 1);
                back.Add(b + 2);
                back.Add(b);
                back.Add(b + 2);
                back.Add(b + 3);
            }
            var mesh = new Mesh();
            mesh.name = "CartShell";
            mesh.SetVertices(verts);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(front, 0);
            mesh.SetTriangles(back, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// DMG shell detail: perimeter seam where the two halves meet,
        /// moulded insert arrow on the front, grip ridges + screw on the
        /// back, and the edge-connector slot with gold contacts at the
        /// bottom. Shared materials; cart form only.
        /// </summary>
        void BuildMoldedDetail()
        {
            Material seam = Solid(new Color(0.30f, 0.30f, 0.33f));
            Material ridge = Solid(new Color(0.47f, 0.47f, 0.50f));
            Material dark = Solid(new Color(0.07f, 0.07f, 0.09f));
            Material gold = Solid(new Color(0.83f, 0.66f, 0.25f));
            gold.SetFloat("_Metallic", 0.8f);
            float hw = CartW / 2f;
            float hh = CartH / 2f;
            float back = CartD / 2f;
            float sd = CartD + 0.0015f;

            // Seam (follows the outline except across the corner cut).
            MoldBox("SeamBottom", new Vector3(0f, -hh, 0f),
                new Vector3(CartW - 0.006f, 0.002f, sd), seam);
            MoldBox("SeamLeft", new Vector3(-hw, 0f, 0f),
                new Vector3(0.002f, CartH - 0.006f, sd), seam);
            MoldBox("SeamRight", new Vector3(hw, -CartCornerCut / 2f, 0f),
                new Vector3(0.002f, CartH - CartCornerCut - 0.006f, sd), seam);
            MoldBox("SeamTop", new Vector3(-CartCornerCut / 2f, hh, 0f),
                new Vector3(CartW - CartCornerCut - 0.006f, 0.002f, sd), seam);
            var cutSeam = MoldBox("SeamCut",
                new Vector3(hw - CartCornerCut / 2f, hh - CartCornerCut / 2f, 0f),
                new Vector3(CartCornerCut * 1.414f, 0.002f, sd), seam);
            cutSeam.transform.localRotation = Quaternion.Euler(0f, 0f, -45f);

            // Front: moulded down-arrow (insert direction), top-left band.
            var arrow = new GameObject("InsertArrow");
            arrow.transform.SetParent(_cartGroup.transform, false);
            arrow.transform.localPosition = new Vector3(-hw + 0.0055f * CartScale,
                hh - 0.006f * CartScale, -back - 0.0004f);
            arrow.AddComponent<MeshFilter>().mesh = DownArrowMesh(0.0045f * CartScale);
            arrow.AddComponent<MeshRenderer>().material = Solid(new Color(0.68f, 0.68f, 0.70f));

            // Back: horizontal grip ridges across the top.
            for (int i = 0; i < 6; i++)
            {
                float y = hh - 0.012f - i * 0.0065f;
                MoldBox("GripRidge", new Vector3(-CartCornerCut / 2f, y, back + 0.0006f),
                    new Vector3(CartW * 0.62f, 0.0022f, 0.0012f), ridge);
            }
            // Back: the shell screw.
            var screw = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            screw.name = "Screw";
            screw.transform.SetParent(_cartGroup.transform, false);
            screw.transform.localPosition = new Vector3(0f, -0.006f * CartScale, back + 0.0004f);
            screw.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            screw.transform.localScale = new Vector3(0.012f, 0.0006f, 0.012f);
            screw.layer = InteractableLayer;
            Destroy(screw.GetComponent<Collider>());
            screw.GetComponent<MeshRenderer>().material = dark;

            // Bottom: edge-connector slot, open on the back, gold contacts.
            float slotW = 0.047f * CartScale;
            float slotH = 0.0045f * CartScale;
            float slotY = -hh + slotH / 2f;
            MoldBox("ConnectorSlot", new Vector3(0f, slotY, back * 0.35f),
                new Vector3(slotW, slotH + 0.001f, CartD * 0.7f), dark);
            const int Pins = 16;
            float pitch = slotW * 0.92f / Pins;
            for (int i = 0; i < Pins; i++)
            {
                float x = -slotW * 0.46f + pitch * (i + 0.5f);
                MoldBox("Contact", new Vector3(x, slotY - 0.0008f, back + 0.0012f),
                    new Vector3(pitch * 0.6f, slotH * 0.8f, 0.0006f), gold);
            }
        }

        /// <summary>Flat down-pointing triangle, double-sided, centered.</summary>
        static Mesh DownArrowMesh(float size)
        {
            var mesh = new Mesh();
            mesh.name = "InsertArrow";
            mesh.vertices = new Vector3[]
            {
                new Vector3(-size / 2f, size * 0.43f, 0f),
                new Vector3(size / 2f, size * 0.43f, 0f),
                new Vector3(0f, -size * 0.43f, 0f),
            };
            mesh.triangles = new int[] { 0, 1, 2, 0, 2, 1 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        GameObject MoldBox(string name, Vector3 pos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_cartGroup.transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            go.layer = InteractableLayer;
            Destroy(go.GetComponent<Collider>());
            go.GetComponent<MeshRenderer>().material = mat;
            return go;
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
            // Unlit/Texture ignores .color and samples its default WHITE
            // texture when none is bound, so "color = black" left the screen
            // pure white until the emulator texture arrived. Bind real black.
            sm.mainTexture = Texture2D.blackTexture;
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

            Vector3 btnSize = WinBtnSize;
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
            // Seated on top of the frame, right end: the border (4mm) rests
            // on the frame's top edge, so nothing covers the game screen.
            // z = 0 keeps them in the frame plane (they used to sit at
            // +0.03, behind the screen, with depth-ignoring labels on top).
            float bw = WinBtnSize.x + 0.008f;
            float by = winH / 2f + 0.004f + WinBtnSize.y / 2f;
            float menuX = _winSize / 2f - bw / 2f;
            _menuButton.transform.localPosition = new Vector3(menuX, by, 0f);
            _mapButton.transform.localPosition =
                new Vector3(menuX - bw - WinBtnGap, by, 0f);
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
                // Only a saved WINDOW spot: a saved cartridge spot (now
                // spawned at arm's reach) would open the window in her face.
                if (AppSettings.LoadWindowPlacement(out pos, out rot, out savedSize, out wasWindow) &&
                    wasWindow && savedSize >= MinWinW - 0.01f &&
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
            // Aura: the Main Camera is the head (no OVRCameraRig).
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
            // Aura: a puck trackpad swipe turns the held window (no stick).
            if (_leftHold.active || _rightHold.active)
            {
                Vector2 sc = PinchInput.PuckScroll();
                if (Mathf.Abs(sc.x) > 0f)
                    RotateYaw(Mathf.Clamp(-sc.x * 1.5f, -10f, 10f) * Mathf.Deg2Rad);
            }
            UpdateStretch();
            UpdateFreeDrift();
            UpdateStartPulse();
            UpdateScreenTexture();
            UpdateButtonPoke();
            UpdateButtonConfirm();
            UpdateStatusLabel();
            UpdateMenuHover();
            UpdatePlacementSave();
        }

        void HandleHand(PinchInput.HandState hand, Hold hold)
        {
            // Loosened-pinch grace: moving the arm opens a pinch for a moment.
            // The window waits; a re-pinch resumes the same drag.
            if (hold.releaseAt >= 0f)
            {
                if (hand.DownThisFrame && !hand.OwnedByOther(this))
                {
                    hold.releaseAt = -1f;
                    hand.Claim(this);
                    ReAnchor(hand, hold);
                    if (hold.active && !_stretching)
                        Follow(hand, hold);
                    return;
                }
                if (Time.unscaledTime - hold.releaseAt > HoldReleaseGrace)
                {
                    hold.active = false;
                    hold.handle = false;
                    hold.releaseAt = -1f;
                    _vel = Vector3.zero;
                }
                else
                {
                    return; // window holds still while the pinch is open
                }
            }
            if (hand.DownThisFrame && !hand.OwnedByOther(this) && WindowsPinch(hand))
            {
                if (OnDown(hand, hold))
                    hand.Claim(this);
            }
            else if (hand.UpThisFrame)
                OnUp(hand, hold);

            if (hold.pendingTap && hand.IsPinching && !hand.UpThisFrame)
                MaybeConvertPending(hand, hold);
            if (hold.active && !_stretching)
                Follow(hand, hold);
        }

        /// <summary>
        /// A pinch is the window's only if the hand is at the window, or the
        /// ray's FIRST interactable hit is part of the window. Pinching the
        /// map in front of (or under) the window must not grab the window.
        /// </summary>
        bool WindowsPinch(PinchInput.HandState hand)
        {
            if (GrabHit(hand.PinchPoint, NearGrabR) ||
                NearHit(_screenCollider, hand.PinchPoint, NearTapR) ||
                NearHit(_handleCollider, hand.PinchPoint, NearTapR) ||
                (_menuButton != null && NearHit(_menuButton.Collider, hand.PinchPoint, NearButtonR)) ||
                (_mapButton != null && NearHit(_mapButton.Collider, hand.PinchPoint, NearButtonR)))
                return true;
            Vector3 o, d;
            if (!FarAllowed(hand) || !hand.GetRay(out o, out d))
                return false;
            RaycastHit hit;
            if (!Physics.Raycast(o, d, out hit, FarRayM, 1 << InteractableLayer))
                return false;
            return hit.collider.transform.IsChildOf(transform);
        }

        /// <returns>true if this pinch was used (tap, button, grab).</returns>
        bool OnDown(PinchInput.HandState hand, Hold hold)
        {
            // Tap targets first (menu/map buttons, then screen).
            if (IsWindow)
            {
                if (TryHandleGrab(hand, hold))
                    return true;
                if (TryFireButton(_menuButton, hand))
                    return true;
                if (TryFireButton(_mapButton, hand))
                    return true;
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
                    return true;
                }
            }


            // Grab: near sphere, else far ray.
            if (TryNearGrab(hand, hold))
                return true;
            return TryFarGrab(hand, hold);
        }

        void UpdateButtonPoke()
        {
            if (!IsWindow || PinchInput.I == null)
                return;
            PokeOne(_menuButton, PinchInput.I.Left, 0);
            PokeOne(_menuButton, PinchInput.I.Right, 1);
            PokeOne(_mapButton, PinchInput.I.Left, 0);
            PokeOne(_mapButton, PinchInput.I.Right, 1);
        }

        void PokeOne(Button3D btn, PinchInput.HandState hand, int idx)
        {
            if (btn == null)
                return;
            if (!hand.HasPokePoint)
            {
                btn.PokeReset(idx);
                return;
            }
            // While pinching, the pinch path owns the press (fired on down).
            btn.PokeCheck(idx, hand.PokePoint, !hand.IsPinching);
        }

        /// <summary>
        /// Controller confirm: while that controller's ray hovers MENU/MAP,
        /// a fresh trigger pull or face button (A right, X left) fires it at
        /// once. Each side checks only its own ray.
        /// </summary>
        void UpdateButtonConfirm()
        {
            if (!IsWindow || PinchInput.I == null)
                return;
            ConfirmSide(UnityEngine.XR.XRNode.LeftHand, PinchInput.I.Left, 0);
            ConfirmSide(UnityEngine.XR.XRNode.RightHand, PinchInput.I.Right, 1);
        }

        void ConfirmSide(UnityEngine.XR.XRNode node, PinchInput.HandState hand, int idx)
        {
            var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
            bool a = false;
            bool t = false;
            if (dev.isValid)
            {
                bool bv;
                float fv;
                if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bv) && bv)
                    a = true;
                if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bv) && bv)
                    t = true;
                else if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out fv) && fv > 0.6f)
                    t = true;
            }
            if ((a && !_confPrevA[idx]) || (t && !_confPrevTrig[idx]))
            {
                Button3D hit = ButtonUnderRay(hand);
                if (hit != null)
                    hit.TryFire();
            }
            _confPrevA[idx] = a;
            _confPrevTrig[idx] = t;
        }

        Button3D ButtonUnderRay(PinchInput.HandState hand)
        {
            if (_menuButton != null && RayHit(_menuButton.Collider, hand))
                return _menuButton;
            if (_mapButton != null && RayHit(_mapButton.Collider, hand))
                return _mapButton;
            return null;
        }

        /// <summary>
        /// True while this side's controller ray is on MENU/MAP. Controller
        /// input uses it so the trigger/A that presses a window button is
        /// not also sent to the game as GB A/B.
        /// </summary>
        public bool ControllerAimingAtButton(bool right)
        {
            if (!IsWindow || PinchInput.I == null)
                return false;
            return ButtonUnderRay(right ? PinchInput.I.Right : PinchInput.I.Left) != null;
        }

        bool TryFireButton(Button3D btn, PinchInput.HandState hand)
        {
            if (btn == null || !btn.gameObject.activeInHierarchy)
                return false;
            if (NearHit(btn.Collider, hand.PinchPoint, NearButtonR) ||
                RayHit(btn.Collider, hand))
            {
                btn.TryFire();
                return true;
            }
            return false;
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
            if (hold.active && !_stretching && !hold.handle && !hand.TappedThisFrame &&
                Time.unscaledTime - hold.startT > 0.25f)
            {
                // Keep the window briefly; a re-pinch resumes (see HandleHand).
                hold.releaseAt = Time.unscaledTime;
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

        /// <summary>Resume after a loosened pinch: keep the window where it is.</summary>
        void ReAnchor(PinchInput.HandState hand, Hold hold)
        {
            if (hold.far)
            {
                Vector3 o, d;
                if (hand.GetRay(out o, out d))
                    hold.offset = transform.position - (o + d * hold.dist);
            }
            else
            {
                hold.offset = transform.position - hand.PinchPoint;
            }
            hold.lastFrame = -10;
        }

        /// <summary>
        /// Remote (ray) grabs and taps are controller-only. Hands have no
        /// visible ray, so a pinch with the hand far from the window (in the
        /// lap, mid-gesture) grabbed it and dragged it around unseen. Hands
        /// work the window up close. (Port of Smash Bros 64 MR cbac234.)
        /// </summary>
        static bool FarAllowed(PinchInput.HandState hand)
        {
            // Aura: no controller laser, and the window opens out of arm's
            // reach -- hands must be able to point at it from a distance.
            // (Quest keeps remote grabs controller-only.)
            return true;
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
                if (!FarAllowed(hand) || !hand.GetRay(out o, out d))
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
            if (!FarAllowed(hand) || !hand.GetRay(out o, out d))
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
                hold.startT = Time.unscaledTime;
            }
        }

        bool TryNearGrab(PinchInput.HandState hand, Hold hold)
        {
            if (GrabHit(hand.PinchPoint, NearGrabR))
            {
                hold.active = true;
                hold.startT = Time.unscaledTime;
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
            if (!FarAllowed(hand) || !hand.GetRay(out o, out d))
                return false;
            RaycastHit hit;
            int mask = 1 << InteractableLayer;
            if (!Physics.Raycast(o, d, out hit, FarRayM, mask))
                return false;
            if (!IsGrabCollider(hit.collider))
                return false;
            hold.active = true;
            hold.startT = Time.unscaledTime;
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
            float dist = Vector3.Distance(prev, target);
            if (hold.far)
            {
                FollowFar(hold, prev, target, dist);
            }
            else
            {
                FollowNear(hold, prev, target, dist);
            }
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f)
                _vel = Vector3.Lerp(_vel, (transform.position - prev) / dt, 0.35f);
            ClampToRoom();
        }

        /// <summary>
        /// Near drag: a dead zone above fingertip jitter, and a rate that is
        /// calm while the hand holds still but snappy while it moves.
        /// (Port of Smash Bros 64 MR a629c8f; was a flat 13/s, 1.5mm.)
        /// </summary>
        void FollowNear(Hold hold, Vector3 prev, Vector3 target, float dist)
        {
            float dt = Time.unscaledDeltaTime;
            if (hold.lastFrame != Time.frameCount - 1)
                hold.targetSpeed = 0f;
            else if (dt > 0f)
            {
                float inst = Vector3.Distance(target, hold.lastTarget) / dt;
                hold.targetSpeed = Mathf.Lerp(hold.targetSpeed, inst, 1f - Mathf.Exp(-10f * dt));
            }
            hold.lastTarget = target;
            hold.lastFrame = Time.frameCount;
            float excess = dist - NearDead;
            if (excess <= 0f)
                return;
            float moving = Mathf.InverseLerp(0.05f, 0.5f, hold.targetSpeed);
            float k = 1f - Mathf.Exp(-Mathf.Lerp(NearRateStill, NearRateMoving, moving) * dt);
            Vector3 goal = prev + (target - prev) * (excess / dist);
            transform.position = Vector3.Lerp(prev, goal, k);
        }

        void FollowFar(Hold hold, Vector3 prev, Vector3 target, float dist)
        {
            float dt = Time.unscaledDeltaTime;
            if (hold.lastFrame != Time.frameCount - 1)
            {
                // New grab (or a gap): start from rest.
                hold.targetSpeed = 0f;
            }
            else if (dt > 0f)
            {
                float inst = Vector3.Distance(target, hold.lastTarget) / dt;
                hold.targetSpeed = Mathf.Lerp(hold.targetSpeed, inst,
                    1f - Mathf.Exp(-10f * dt));
            }
            hold.lastTarget = target;
            hold.lastFrame = Time.frameCount;

            float dead = Mathf.Clamp(hold.dist * FarDeadAngle, FarDeadMin, FarDeadMax);
            float excess = dist - dead;
            if (excess <= 0f)
                return;
            float moving = Mathf.InverseLerp(FarMoveSpeedLo, FarMoveSpeedHi, hold.targetSpeed);
            float rate = Mathf.Lerp(FarRateStill, FarRateMoving, moving);
            float k = 1f - Mathf.Exp(-rate * dt);
            Vector3 goal = prev + (target - prev) * (excess / dist);
            transform.position = Vector3.Lerp(prev, goal, k);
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
                    _twistFiltAng = _twistPrevAng;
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
            {
                _twistFiltAng += Mathf.DeltaAngle(_twistFiltAng, ang) * 0.5f;
                float dAng = Mathf.DeltaAngle(_twistPrevAng, _twistFiltAng);
                if (Mathf.Abs(dAng) > 0.15f)
                {
                    RotateYaw(dAng * Mathf.Deg2Rad);
                    _twistPrevAng = _twistFiltAng;
                }
            }
            else
            {
                _twistPrevAng = ang;
                _twistFiltAng = ang;
            }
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
            bool show = IsWindow && HudOn;
            if (_runner != null && _runner.State != _lastBootState)
            {
                _lastBootState = _runner.State;
                _stateSince = Time.unscaledTime;
            }
            if (show && _runner != null && _runner.State == EmulatorRunner.BootState.Running &&
                !AppSettings.Debug)
                show = Time.unscaledTime - _stateSince < 6f;
            _statusLabel.gameObject.SetActive(show);
            if (!show || _runner == null)
                return;
            _statusT -= Time.unscaledDeltaTime;
            if (_statusT > 0f)
                return;
            _statusT = 0.25f;
            string s = _runner.State.ToString();
            if (_runner.State == EmulatorRunner.BootState.Running)
            {
                if (AppSettings.Debug)
                    s += $"  {_runner.Fps:0}fps  {_runner.FramesEmulated}f\nSTICK L/R: TURN  U/D: SIZE";
            }
            else if (!string.IsNullOrEmpty(_runner.StatusMessage))
                s = _runner.StatusMessage.Split('\n')[0];
            _statusLabel.text = s;
            if (_handleKnob != null)
            {
                var knobRenderer = _handleKnob.GetComponent<MeshRenderer>();
                if (knobRenderer != null)
                    knobRenderer.enabled = IsWindow;
            }
        }

        void UpdateMenuHover()
        {
            if (!IsWindow)
                return;
            if (_menuButton != null)
                _menuButton.SetHover(_menuButton.PokeNear || ButtonHovered(_menuButton));
            if (_mapButton != null)
                _mapButton.SetHover(_mapButton.PokeNear || ButtonHovered(_mapButton));
        }

        bool ButtonHovered(Button3D button)
        {
            if (FarAllowed(PinchInput.I.Left) && PinchInput.I.Left.GetRay(out var o1, out var d1) &&
                RayHits(o1, d1, button.Collider))
                return true;
            return FarAllowed(PinchInput.I.Right) && PinchInput.I.Right.GetRay(out var o2, out var d2) &&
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
            if (c == null || !FarAllowed(hand) || !hand.GetRay(out o, out d))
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
