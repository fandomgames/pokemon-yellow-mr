using UnityEngine;

namespace PokemonYellowMR.UI
{
    /// <summary>
    /// Head-anchored message panel (legacy TextMesh: zero font assets needed).
    /// Transient messages fade after a few seconds; persistent ones (ROM gate
    /// failures) stay until replaced. Errors render red.
    ///
    /// P4: the visuals live on a child (_view) that is shown/hidden; this
    /// object stays active. It used to SetActive(false) ITSELF, which stops
    /// Update for good -- no message (not even errors) could ever show again.
    /// </summary>
    public class MessagePanel : MonoBehaviour
    {
        const float TransientSeconds = 5f; // on screen, including the fade
        const float FadeSeconds = 1f;      // fade-out at the end of that time

        GameObject _view;
        Material _bgMat;
        Color _bgColor = new Color(0.02f, 0.02f, 0.03f, 0.85f);

        TextMesh _text;
        GameObject _bg;
        string _persistent = "";
        Color _persistentColor = Color.white;
        string _transient = "";
        Color _transientColor = Color.white;
        float _transientUntil;
        Transform _head;

        public void Initialize()
        {
            _view = new GameObject("MessageView");
            _view.transform.SetParent(transform, false);
            _bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _bg.name = "MessageBg";
            _bg.transform.SetParent(_view.transform, false);
            _bg.transform.localPosition = Vector3.zero;
            _bg.transform.localScale = new Vector3(1.0f, 0.55f, 1f);
            Destroy(_bg.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Custom/TintTransparent"));
            bm.color = _bgColor;
            _bg.GetComponent<MeshRenderer>().material = bm;
            _bgMat = bm;

            var tgo = new GameObject("MessageText");
            tgo.transform.SetParent(_view.transform, false);
            tgo.transform.localPosition = new Vector3(0f, 0f, -0.005f);
            _text = tgo.AddComponent<TextMesh>();
            _text.fontSize = 48;
            _text.characterSize = 0.011f;
            _text.anchor = TextAnchor.MiddleCenter;
            _text.alignment = TextAlignment.Center;
            _text.color = Color.white;
            _view.SetActive(false); // hide the visuals, never this object
        }

        public void Show(string text, bool persistent = false, bool isError = false)
        {
            Color c = isError ? new Color(1f, 0.45f, 0.4f) : Color.white;
            if (persistent)
            {
                _persistent = text;
                _persistentColor = c;
            }
            else
            {
                _transient = text;
                _transientColor = c;
                _transientUntil = Time.unscaledTime + TransientSeconds;
            }
            Debug.Log("[MessagePanel] " + text);
        }

        public void ClearPersistent()
        {
            _persistent = "";
        }

        void Update()
        {
            if (_head == null)
            {
                Camera cam = Camera.main;
                if (cam == null)
                    return;
                _head = cam.transform;
            }

            string msg;
            Color c;
            float alpha = 1f;
            if (!string.IsNullOrEmpty(_persistent))
            {
                msg = _persistent;
                c = _persistentColor;
            }
            else if (!string.IsNullOrEmpty(_transient) && Time.unscaledTime < _transientUntil)
            {
                msg = _transient;
                c = _transientColor;
                alpha = Mathf.Clamp01((_transientUntil - Time.unscaledTime) / FadeSeconds);
            }
            else
            {
                _transient = ""; // expired: gone for good, never comes back
                if (_view.activeSelf)
                    _view.SetActive(false);
                return;
            }

            if (!_view.activeSelf)
                _view.SetActive(true);
            if (_text.text != msg)
                _text.text = msg;
            c.a = alpha;
            _text.color = c;
            Color bg = _bgColor;
            bg.a *= alpha;
            _bgMat.color = bg;

            transform.position = _head.position + _head.forward * 1.3f + _head.up * 0.15f;
            transform.rotation = _head.rotation;
        }
    }
}
