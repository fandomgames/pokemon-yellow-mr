using UnityEngine;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.Inputs;
using PokemonYellowMR.UI;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// 3D push button in the game's menu style: cream plate, dark border,
    /// near-black text, red cursor bar on hover. Lives on the interactable
    /// layer. The owning menu does the raycasts and calls SetHover/Tap.
    /// The color argument is kept for API compatibility and ignored.
    /// </summary>
    public class Button3D : MonoBehaviour
    {
        public System.Action OnTapAction;

        static readonly Color PlateColor = new Color(0.96f, 0.94f, 0.86f);
        static readonly Color PlateHover = new Color(1f, 0.9f, 0.62f);
        static readonly Color BorderColor = new Color(0.09f, 0.09f, 0.14f);
        static readonly Color TextColor = new Color(0.08f, 0.08f, 0.12f);
        static readonly Color CursorColor = new Color(0.85f, 0.12f, 0.15f);
        // Game Boy light green: unmistakable "it fired" against cream/yellow.
        static readonly Color PressColor = new Color(0.55f, 0.74f, 0.06f);

        const float FireCooldown = 0.5f;
        const float PressTime = 0.22f;
        const float PokeMarginXY = 0.012f; // forgiving edges for a fingertip
        const float PokeArmZ = 0.004f;     // fire plane, just in front of the face
        const float PokeDepthZ = 0.05f;    // how far through still counts
        const float PokeHoverZ = 0.06f;    // fingertip this close = hover

        TextMesh _label;
        MeshRenderer _plate;
        GameObject _cursor;
        Collider _collider;
        Vector3 _size;
        Vector3 _plateBase;
        Vector3 _labelBase;
        Vector3 _cursorBase;
        float _cooldownUntil;
        float _flashT;
        bool _hover;
        // Per-hand poke state (0 = left, 1 = right). One shared flag let
        // the idle hand reset it every frame, so a fingertip resting in
        // the button re-fired it every cooldown.
        readonly float[] _prevZ = new float[2];
        readonly bool[] _prevValid = new bool[2];
        readonly bool[] _pokeNear = new bool[2];

        public static Button3D Create(Transform parent, Vector3 localPos, Vector3 size,
            string text, Color color, bool leftAlign = false)
        {
            var go = new GameObject("Button3D");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.layer = CartridgeWindow.InteractableLayer;

            var border = GameObject.CreatePrimitive(PrimitiveType.Cube);
            border.name = "Border";
            border.transform.SetParent(go.transform, false);
            border.transform.localScale = new Vector3(
                size.x + 0.008f, size.y + 0.008f, size.z * 0.6f);
            border.transform.localPosition = new Vector3(0f, 0f, size.z * 0.2f);
            border.layer = CartridgeWindow.InteractableLayer;
            Object.Destroy(border.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Standard"));
            bm.color = BorderColor;
            bm.SetFloat("_Glossiness", 0.2f);
            border.GetComponent<MeshRenderer>().material = bm;

            var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plate.name = "Plate";
            plate.transform.SetParent(go.transform, false);
            plate.transform.localScale = size;
            plate.layer = CartridgeWindow.InteractableLayer;

            var b = go.AddComponent<Button3D>();
            b._size = size;
            b._plate = plate.GetComponent<MeshRenderer>();
            var m = new Material(Shader.Find("Standard"));
            m.color = PlateColor;
            m.SetFloat("_Glossiness", 0.2f);
            b._plate.material = m;
            b._collider = plate.GetComponent<Collider>();

            b._cursor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            b._cursor.name = "Cursor";
            b._cursor.transform.SetParent(go.transform, false);
            b._cursor.transform.localPosition = new Vector3(
                -size.x / 2f + 0.008f, 0f, -size.z * 0.5f - 0.001f);
            b._cursor.transform.localScale = new Vector3(0.006f, size.y * 0.55f, 0.002f);
            b._cursor.layer = CartridgeWindow.InteractableLayer;
            Object.Destroy(b._cursor.GetComponent<Collider>());
            var cm = new Material(Shader.Find("Unlit/Color"));
            cm.color = CursorColor;
            b._cursor.GetComponent<MeshRenderer>().material = cm;
            b._cursor.SetActive(false);

            var tgo = new GameObject("Label");
            tgo.transform.SetParent(go.transform, false);
            tgo.transform.localPosition = leftAlign
                ? new Vector3(-size.x / 2f + 0.055f, 0f, -size.z * 0.5f - 0.002f)
                : new Vector3(0.004f, 0f, -size.z * 0.5f - 0.002f);
            b._label = tgo.AddComponent<TextMesh>();
            b._label.fontSize = 64;
            b._label.characterSize = size.y * 0.16f;
            b._label.anchor = leftAlign ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
            b._label.alignment = leftAlign ? TextAlignment.Left : TextAlignment.Center;
            b._label.color = TextColor;
            b._label.text = text;
            DepthTestText(b._label);
            b._plateBase = plate.transform.localPosition;
            b._labelBase = tgo.transform.localPosition;
            b._cursorBase = b._cursor.transform.localPosition;
            return b;
        }

        /// <summary>
        /// Swap a TextMesh onto Custom/Text3D (depth-tested). The default
        /// font material draws through everything: the pause menu's rows
        /// printed over the game screen in front of them ("doubled" menu),
        /// and the window's MAP/MENU labels printed over the menu card.
        /// </summary>
        public static void DepthTestText(TextMesh tm)
        {
            if (tm == null)
                return;
            if (tm.font == null)
                tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var shader = Shader.Find("Custom/Text3D");
            var mr = tm.GetComponent<MeshRenderer>();
            if (shader == null || mr == null || tm.font == null || tm.font.material == null)
                return;
            var m = new Material(shader);
            m.mainTexture = tm.font.material.mainTexture;
            mr.material = m;
        }

        public void SetText(string s)
        {
            if (_label != null && _label.text != s)
                _label.text = s;
        }

        public void SetHover(bool hover)
        {
            _hover = hover;
            if (_flashT <= 0f && _plate != null)
                _plate.material.color = hover ? PlateHover : PlateColor;
            if (_cursor != null)
                _cursor.SetActive(hover);
        }

        public void Tap()
        {
            if (OnTapAction != null)
                OnTapAction();
        }

        /// <summary>
        /// Fire now (with a short anti-double-fire cooldown) and play the
        /// press: plate, label and cursor sink in and the plate flashes green.
        /// </summary>
        public void TryFire()
        {
            if (Time.unscaledTime < _cooldownUntil)
                return;
            _cooldownUntil = Time.unscaledTime + FireCooldown;
            _flashT = PressTime;
            ApplyPress(true);
            Tap();
        }

        /// <summary>True while a fingertip/controller tip hovers just in front.</summary>
        public bool PokeNear => _pokeNear[0] || _pokeNear[1];

        public void PokeReset(int hand)
        {
            _prevValid[hand] = false;
            _pokeNear[hand] = false;
        }

        /// <summary>
        /// Poke-in: fires when the tip crosses the front face from in front,
        /// inside the button's footprint. Entering from the side or back
        /// (e.g. reaching past to grab the frame) does not fire.
        /// </summary>
        public void PokeCheck(int hand, Vector3 tipWorld, bool canFire)
        {
            if (_collider == null || !gameObject.activeInHierarchy)
            {
                PokeReset(hand);
                return;
            }
            Vector3 local = transform.InverseTransformPoint(tipWorld);
            Vector3 half = _size * 0.5f;
            float front = -half.z; // viewer side is local -z
            bool inXY = Mathf.Abs(local.x) <= half.x + PokeMarginXY &&
                        Mathf.Abs(local.y) <= half.y + PokeMarginXY;
            float armZ = front - PokeArmZ;
            bool through = local.z >= armZ && local.z <= half.z + PokeDepthZ;
            _pokeNear[hand] = inXY && local.z >= front - PokeHoverZ &&
                              local.z <= half.z + PokeDepthZ;
            if (canFire && inXY && through && _prevValid[hand] && _prevZ[hand] < armZ)
                TryFire();
            _prevZ[hand] = local.z;
            _prevValid[hand] = true;
        }

        void ApplyPress(bool pressed)
        {
            Vector3 push = new Vector3(0f, 0f, pressed ? _size.z * 0.6f : 0f);
            if (_plate != null)
            {
                _plate.transform.localPosition = _plateBase + push;
                _plate.material.color = pressed ? PressColor : (_hover ? PlateHover : PlateColor);
            }
            if (_label != null)
                _label.transform.localPosition = _labelBase + push;
            if (_cursor != null)
                _cursor.transform.localPosition = _cursorBase + push;
        }

        void Update()
        {
            if (_flashT <= 0f)
                return;
            _flashT -= Time.unscaledDeltaTime;
            if (_flashT <= 0f)
                ApplyPress(false);
        }

        void OnDisable()
        {
            // Never leave a button stuck pressed-in when chrome hides mid-flash.
            _flashT = 0f;
            ApplyPress(false);
            PokeReset(0);
            PokeReset(1);
        }

        public Collider Collider => _collider;
    }
}
