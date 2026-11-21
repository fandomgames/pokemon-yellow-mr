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

        TextMesh _label;
        MeshRenderer _plate;
        GameObject _cursor;
        Collider _collider;
        float _cooldownUntil;
        float _flashT;
        bool _wasInside;
        bool _hover;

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
            return b;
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

        public void TryFire()
        {
            if (Time.unscaledTime < _cooldownUntil)
                return;
            _cooldownUntil = Time.unscaledTime + 0.4f;
            _flashT = 0.15f;
            Tap();
        }

        public void PokeCheck(Vector3 tipWorld, bool canFire)
        {
            if (_collider == null || !gameObject.activeInHierarchy)
            {
                _wasInside = false;
                return;
            }
            Vector3 local = transform.InverseTransformPoint(tipWorld);
            Vector3 half = _plate != null
                ? _plate.transform.localScale * 0.5f
                : new Vector3(0.05f, 0.03f, 0.02f);
            bool inside = Mathf.Abs(local.x) <= half.x + 0.01f &&
                          Mathf.Abs(local.y) <= half.y + 0.01f &&
                          Mathf.Abs(local.z) <= half.z + 0.03f;
            if (inside && !_wasInside && canFire)
                TryFire();
            _wasInside = inside;
        }

        void Update()
        {
            if (_flashT <= 0f)
                return;
            _flashT -= Time.unscaledDeltaTime;
            if (_plate == null)
                return;
            if (_flashT > 0f)
            {
                var t = _plate.transform;
                t.localPosition = new Vector3(t.localPosition.x, t.localPosition.y, 0.004f);
                _plate.material.color = new Color(0.75f, 0.70f, 0.55f);
            }
            else
            {
                var t = _plate.transform;
                t.localPosition = new Vector3(t.localPosition.x, t.localPosition.y, 0f);
                _plate.material.color = _hover ? PlateHover : PlateColor;
            }
        }

        public Collider Collider => _collider;
    }
}
