using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

namespace PokemonYellowMR.Inputs
{
    /// <summary>
    /// Unified pinch state for both hands. Hand tracking (XRHandSubsystem)
    /// when a hand is tracked, otherwise the controller on that side
    /// (trigger value = pinch strength, device pose = ray).
    /// Pinch calibration: 8cm thumb-index = 0, 2cm = 1.
    /// </summary>
    public class PinchInput : MonoBehaviour
    {
        public static PinchInput I { get; private set; }

        public HandState Left { get; private set; }
        public HandState Right { get; private set; }

        readonly List<XRHandSubsystem> _subs = new List<XRHandSubsystem>();

        void Awake()
        {
            if (I != null && I != this)
            {
                Destroy(gameObject);
                return;
            }
            I = this;
            Left = new HandState(true);
            Right = new HandState(false);
        }

        void Update()
        {
            XRHandSubsystem sys = RunningSubsystem();
            Left.UpdateState(sys);
            Right.UpdateState(sys);
        }

        XRHandSubsystem RunningSubsystem()
        {
            _subs.Clear();
            SubsystemManager.GetInstances(_subs);
            foreach (var s in _subs)
            {
                if (s != null && s.running)
                    return s;
            }
            return _subs.Count > 0 ? _subs[0] : null;
        }

        public class HandState
        {
            public readonly bool IsLeft;
            public bool IsPinching;
            public float Strength;
            public Vector3 PinchPoint;
            public bool DownThisFrame;
            public bool UpThisFrame;
            public bool TappedThisFrame;
            public bool HasPose;
            /// <summary>
            /// Unfiltered poke point: index fingertip when hand-tracked,
            /// a point just ahead of the controller otherwise. Buttons poke
            /// with this, not the thumb-index midpoint (PinchPoint), which
            /// sits several cm behind the fingertip in a pointing pose.
            /// </summary>
            public Vector3 PokePoint;
            public bool HasPokePoint;

            Vector3 _rayO;
            Vector3 _rayD = Vector3.forward;
            bool _rayValid;
            Vector3 _fPinch;
            bool _fPinchInit;
            Vector3 _fRayO;
            Vector3 _fRayD = Vector3.forward;
            bool _fRayInit;
            float _downTime;
            Vector3 _downPoint;

            const float DownThreshold = 0.6f;
            const float UpThreshold = 0.4f;
            public const float TapMaxTime = 0.35f;
            public const float TapMaxMove = 0.04f;

            public HandState(bool isLeft)
            {
                IsLeft = isLeft;
            }

            public bool GetRay(out Vector3 o, out Vector3 d)
            {
                o = _rayO;
                d = _rayD;
                return _rayValid;
            }

            void SetPinch(Vector3 raw)
            {
                if (!_fPinchInit)
                {
                    _fPinch = raw;
                    _fPinchInit = true;
                }
                else
                {
                    float k = 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime);
                    _fPinch = Vector3.Lerp(_fPinch, raw, k);
                }
                PinchPoint = _fPinch;
            }

            void SetRay(Vector3 o, Vector3 d)
            {
                Vector3 dn = d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.forward;
                if (!_fRayInit)
                {
                    _fRayO = o;
                    _fRayD = dn;
                    _fRayInit = true;
                }
                else
                {
                    float dt = Time.unscaledDeltaTime;
                    float ko = 1f - Mathf.Exp(-20f * dt);
                    float kd = 1f - Mathf.Exp(-12f * dt);
                    _fRayO = Vector3.Lerp(_fRayO, o, ko);
                    Vector3 nd = Vector3.Lerp(_fRayD, dn, kd);
                    _fRayD = nd.sqrMagnitude > 1e-8f ? nd.normalized : dn;
                }
                _rayO = _fRayO;
                _rayD = _fRayD;
            }

            public void UpdateState(XRHandSubsystem sys)
            {
                DownThisFrame = false;
                UpThisFrame = false;
                TappedThisFrame = false;

                float strength = 0f;
                bool havePinch = false;

                if (TryHandPinch(sys, out strength))
                {
                    havePinch = true;
                }
                else if (TryControllerPinch(out strength))
                {
                    havePinch = true;
                }

                if (!havePinch)
                {
                    strength = 0f;
                    HasPose = false;
                    HasPokePoint = false;
                    _rayValid = false;
                    _fPinchInit = false;
                    _fRayInit = false;
                }

                Strength = strength;

                if (!IsPinching && strength >= DownThreshold)
                {
                    IsPinching = true;
                    DownThisFrame = true;
                    _downTime = Time.unscaledTime;
                    _downPoint = PinchPoint;
                }
                else if (IsPinching && strength <= UpThreshold)
                {
                    IsPinching = false;
                    UpThisFrame = true;
                    if (Time.unscaledTime - _downTime <= TapMaxTime &&
                        Vector3.Distance(PinchPoint, _downPoint) <= TapMaxMove)
                    {
                        TappedThisFrame = true;
                    }
                }
            }

            bool TryHandPinch(XRHandSubsystem sys, out float strength)
            {
                strength = 0f;
                if (sys == null)
                    return false;
                try
                {
                    XRHand hand = IsLeft ? sys.leftHand : sys.rightHand;
                    if (!hand.isTracked)
                        return false;
                    XRHandJoint index = hand.GetJoint(XRHandJointID.IndexTip);
                    XRHandJoint thumb = hand.GetJoint(XRHandJointID.ThumbTip);
                    Pose ip, tp;
                    if (!index.TryGetPose(out ip) || !thumb.TryGetPose(out tp))
                        return false;

                    float dist = Vector3.Distance(ip.position, tp.position);
                    strength = Mathf.Clamp01(1f - (dist - 0.02f) / 0.06f);
                    SetPinch((ip.position + tp.position) * 0.5f);
                    HasPose = true;
                    PokePoint = ip.position;
                    HasPokePoint = true;

                    // Pointing ray: palm -> index tip.
                    XRHandJoint palm = hand.GetJoint(XRHandJointID.Palm);
                    Pose pp;
                    if (palm.TryGetPose(out pp))
                    {
                        SetRay(ip.position, ip.position - pp.position);
                        _rayValid = true;
                    }
                    else
                    {
                        SetRay(PinchPoint, HeadForward());
                        _rayValid = true;
                    }
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            bool TryControllerPinch(out float strength)
            {
                strength = 0f;
                try
                {
                    InputDevice dev = InputDevices.GetDeviceAtXRNode(
                        IsLeft ? XRNode.LeftHand : XRNode.RightHand);
                    if (!dev.isValid)
                        return false;

                    float t;
                    if (dev.TryGetFeatureValue(CommonUsages.trigger, out t))
                        strength = Mathf.Clamp01(t);
                    else if (dev.TryGetFeatureValue(CommonUsages.grip, out t))
                        strength = Mathf.Clamp01(t);
                    else
                        return false;

                    Vector3 pos;
                    Quaternion rot;
                    if (dev.TryGetFeatureValue(CommonUsages.devicePosition, out pos) &&
                        dev.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
                    {
                        SetPinch(pos);
                        SetRay(pos, rot * Vector3.forward);
                        HasPose = true;
                        PokePoint = pos + rot * new Vector3(0f, -0.01f, 0.05f);
                        HasPokePoint = true;
                        _rayValid = true;
                    }
                    else
                    {
                        HasPose = false;
                        HasPokePoint = false;
                        _rayValid = false;
                    }
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            static Vector3 HeadForward()
            {
                Camera cam = Camera.main;
                if (cam != null)
                    return cam.transform.forward;
                return Vector3.forward;
            }
        }
    }
}
