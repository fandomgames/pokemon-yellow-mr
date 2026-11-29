using UnityEngine;
using PokemonYellowMR.Inputs;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Aura: a visible pointer for the right-side ray while it is driven by
    /// the puck (or any controller-style source). Bright yellow, because the
    /// Aura's additive display turns dark colours see-through. A line from
    /// just right-below the eyes to the first interactable hit (or 2.5m),
    /// and a dot at the hit point.
    /// </summary>
    public class PuckPointerVisual : MonoBehaviour
    {
        const float MaxLen = 2.5f;
        static readonly Color Bright = new Color(1f, 0.92f, 0.25f, 1f);
        LineRenderer _line;
        GameObject _dot;

        void Start()
        {
            _line = gameObject.AddComponent<LineRenderer>();
            _line.positionCount = 2;
            _line.useWorldSpace = true;
            _line.startWidth = 0.004f;
            _line.endWidth = 0.002f;
            var m = new Material(Shader.Find("Unlit/Color"));
            m.color = Bright;
            _line.material = m;
            _line.enabled = false;
            _dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _dot.name = "PuckDot";
            Destroy(_dot.GetComponent<Collider>());
            _dot.transform.localScale = Vector3.one * 0.02f;
            var dm = new Material(Shader.Find("Unlit/Color"));
            dm.color = Bright;
            _dot.GetComponent<MeshRenderer>().material = dm;
            _dot.SetActive(false);
        }

        readonly System.Collections.Generic.List<UnityEngine.XR.Hands.XRHandSubsystem> _subs =
            new System.Collections.Generic.List<UnityEngine.XR.Hands.XRHandSubsystem>();

        bool RightHandPoint(out Vector3 p)
        {
            p = Vector3.zero;
            _subs.Clear();
            SubsystemManager.GetSubsystems(_subs);
            foreach (var s in _subs)
            {
                if (s == null || !s.running || !s.rightHand.isTracked)
                    continue;
                Pose pose;
                if (PinchInput.JointWorld(s.rightHand.GetJoint(UnityEngine.XR.Hands.XRHandJointID.IndexProximal), out pose) ||
                    PinchInput.JointWorld(s.rightHand.GetJoint(UnityEngine.XR.Hands.XRHandJointID.Palm), out pose))
                {
                    p = pose.position;
                    return true;
                }
            }
            return false;
        }

        void LateUpdate()
        {
            var pi = PinchInput.I;
            Vector3 o, d;
            bool show = pi != null && pi.Right.IsController && pi.Right.HasPose && pi.Right.GetRay(out o, out d);
            if (!show)
            {
                _line.enabled = false;
                _dot.SetActive(false);
                return;
            }
            pi.Right.GetRay(out o, out d);
            Vector3 end = o + d * MaxLen;
            RaycastHit hit;
            bool hitSomething = Physics.Raycast(o, d, out hit, MaxLen, 1 << CartridgeWindow.InteractableLayer);
            if (hitSomething)
                end = hit.point;
            // Android XR anchors the puck's aim at the head (the Aura doesn't
            // track the puck's position). Draw the line from the right hand
            // holding it when hand tracking sees it; else right-below the eyes.
            Vector3 start = o;
            Vector3 hand;
            Camera cam = Camera.main;
            if (RightHandPoint(out hand))
                start = hand;
            else if (cam != null)
                start = cam.transform.position + cam.transform.right * 0.10f - cam.transform.up * 0.12f;
            _line.SetPosition(0, start);
            _line.SetPosition(1, end);
            _line.enabled = true;
            _dot.transform.position = end;
            _dot.transform.localScale = Vector3.one * (pi.Right.IsPinching ? 0.03f : 0.02f);
            _dot.SetActive(true);
        }
    }
}
