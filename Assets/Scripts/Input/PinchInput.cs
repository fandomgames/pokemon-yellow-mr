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
    // Input before its consumers; the window (-50) then decides before the map.
    [DefaultExecutionOrder(-100)]
    public class PinchInput : MonoBehaviour
    {
        public static PinchInput I { get; private set; }

        public HandState Left { get; private set; }
        public HandState Right { get; private set; }

        readonly List<XRHandSubsystem> _subs = new List<XRHandSubsystem>();

        static Transform _trackingSpace;
        static float s_scrollLogT;

        /// <summary>Aura puck trackpad swipe (OpenXR mouse scroll), zero if none.</summary>
        public static Vector2 PuckScroll()
        {
#if ENABLE_INPUT_SYSTEM
            var puck = UnityEngine.InputSystem.InputSystem.GetDevice<
                UnityEngine.XR.OpenXR.Features.Interactions.AndroidMouseInteractionProfile.AndroidMouseInteraction>();
            if (puck == null || !puck.added)
                return Vector2.zero;
            Vector2 v = puck.scroll.ReadValue();
            if (v.sqrMagnitude > 0f && Time.unscaledTime - s_scrollLogT > 0.5f)
            {
                s_scrollLogT = Time.unscaledTime;
                Debug.Log("[PinchInput] puck scroll " + v);
            }
            return v;
#else
            return Vector2.zero;
#endif
        }

        /// <summary>
        /// XRHandSubsystem joint poses are in tracking space, not world. The
        /// rig's TrackingSpace can move (recenter, floor-level origin), so raw
        /// poses drift off the real hand. Every joint pose goes through here.
        /// (Port of Smash Bros 64 MR 7dcb22e.)
        /// </summary>
        public static Pose ToWorld(Pose p)
        {
            if (_trackingSpace == null)
            {
                // Aura: hand joints are relative to the XR rig root, the
                // Main Camera's parent (no OVRCameraRig on Android XR).
                if (Camera.main != null)
                    _trackingSpace = Camera.main.transform.parent;
            }
            if (_trackingSpace == null)
                return p;
            return new Pose(_trackingSpace.TransformPoint(p.position),
                _trackingSpace.rotation * p.rotation);
        }

        /// <summary>TryGetPose, converted to world space.</summary>
        public static bool JointWorld(XRHandJoint joint, out Pose pose)
        {
            if (!joint.TryGetPose(out pose))
                return false;
            pose = ToWorld(pose);
            return true;
        }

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
            SubsystemManager.GetSubsystems(_subs);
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
            /// <summary>This side is a controller (not a tracked hand) right now.</summary>
            public bool IsController;
            /// <summary>
            /// Who took this pinch (window, map, ...). Cleared on each new
            /// pinch. One pinch moves ONE thing: the window and the map used
            /// to both grab it and move together ("tethered").
            /// </summary>
            public object Owner;

            /// <summary>Take this pinch unless someone else already has it.</summary>
            public bool Claim(object who)
            {
                if (Owner != null && !ReferenceEquals(Owner, who))
                    return false;
                Owner = who;
                return true;
            }

            public bool OwnedByOther(object who)
            {
                return Owner != null && !ReferenceEquals(Owner, who);
            }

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

            // Pinch must hold above 0.75 for 0.12s before it counts: brushing
            // thumb and index together (typing, gesturing) grabbed the window.
            // (Port of Smash Bros 64 MR 7dcb22e; was 0.6, instant.)
            const float DownThreshold = 0.75f;
            const float PinchDwell = 0.12f;
            float _aboveSince = -1f;
            // Wider hysteresis (was 0.4): a pinch hovering near the threshold
            // no longer drops and re-grabs (the window jumped to a new offset).
            const float UpThreshold = 0.3f;
            // Hand tracking can drop a frame or two (fingers overlapping):
            // while pinching, hold the last state this long instead of
            // treating the gap as a release.
            const float TrackingGraceSeconds = 0.25f;
            float _lastSeenTime;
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

            // Speed-adaptive (One-Euro style) ray filter. The ray is the
            // lever arm for far grabs: direction comes from two joints ~8cm
            // apart (palm -> index tip), so fractions of a degree of tracking
            // noise become centimeters at 1.35-2.5m. Heavy smoothing while
            // the hand is still; the cutoff opens with real motion so a
            // deliberate move doesn't trail. (Was fixed rates 20/s origin,
            // 12/s direction: ~1.9Hz on direction even at rest.)
            const float DirMinCutoff = 0.7f;  // Hz at rest
            const float DirBeta = 0.03f;      // Hz per deg/s of motion
            const float OrgMinCutoff = 1.2f;  // Hz at rest
            const float OrgBeta = 4f;         // Hz per m/s of motion
            const float SpeedCutoff = 1.0f;   // Hz, smoothing of the speed estimate
            float _dirSpeed;                  // deg/s, filtered
            float _orgSpeed;                  // m/s, filtered

            static float Alpha(float cutoffHz, float dt)
            {
                float tau = 1f / (2f * Mathf.PI * cutoffHz);
                return 1f / (1f + tau / dt);
            }

            void SetRay(Vector3 o, Vector3 d)
            {
                Vector3 dn = d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.forward;
                float dt = Time.unscaledDeltaTime;
                if (!_fRayInit || dt <= 0f)
                {
                    if (!_fRayInit)
                    {
                        _fRayO = o;
                        _fRayD = dn;
                        _dirSpeed = 0f;
                        _orgSpeed = 0f;
                        _fRayInit = true;
                    }
                }
                else
                {
                    float aS = Alpha(SpeedCutoff, dt);
                    float rawDirSpeed = Vector3.Angle(_fRayD, dn) / dt;
                    _dirSpeed = Mathf.Lerp(_dirSpeed, rawDirSpeed, aS);
                    float rawOrgSpeed = Vector3.Distance(_fRayO, o) / dt;
                    _orgSpeed = Mathf.Lerp(_orgSpeed, rawOrgSpeed, aS);

                    float ad = Alpha(DirMinCutoff + DirBeta * _dirSpeed, dt);
                    float ao = Alpha(OrgMinCutoff + OrgBeta * _orgSpeed, dt);
                    _fRayO = Vector3.Lerp(_fRayO, o, ao);
                    Vector3 nd = Vector3.Slerp(_fRayD, dn, ad);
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

                // Aura: the puck wins the right side while it is in use --
                // the hand holding it is still tracked, and used to always
                // take priority, so the puck was ignored.
                if (!IsLeft && PuckActive() && TryPuckPinch(out strength))
                {
                    havePinch = true;
                }
                else if (TryHandPinch(sys, out strength))
                {
                    havePinch = true;
                }
                else if (TryControllerPinch(out strength))
                {
                    havePinch = true;
                }
                else if (!IsLeft && TryPuckPinch(out strength))
                {
                    havePinch = true; // hand not tracked: puck as fallback
                }

                if (havePinch)
                {
                    _lastSeenTime = Time.unscaledTime;
                }
                else if (IsPinching && Time.unscaledTime - _lastSeenTime < TrackingGraceSeconds)
                {
                    // Brief tracking gap mid-pinch: keep the pinch, pose and
                    // ray exactly as they were. Not a release.
                    return;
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
                    if (_aboveSince < 0f)
                        _aboveSince = Time.unscaledTime;
                }
                else
                {
                    _aboveSince = -1f;
                }

                if (!IsPinching && _aboveSince >= 0f &&
                    Time.unscaledTime - _aboveSince >= PinchDwell)
                {
                    _aboveSince = -1f;
                    IsPinching = true;
                    DownThisFrame = true;
                    Owner = null;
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
                    if (!JointWorld(index, out ip) || !JointWorld(thumb, out tp))
                        return false;
                    IsController = false;

                    float dist = Vector3.Distance(ip.position, tp.position);
                    strength = Mathf.Clamp01(1f - (dist - 0.02f) / 0.06f);
                    SetPinch((ip.position + tp.position) * 0.5f);
                    HasPose = true;
                    PokePoint = ip.position;
                    HasPokePoint = true;

                    // Pointing ray: estimated shoulder -> index knuckle, the
                    // way the Quest system pointer aims. Was palm -> index
                    // TIP, and the tip is what moves when you pinch: the ray
                    // swung with every squeeze, centimeters at window range.
                    // The knuckle barely moves during a pinch.
                    Pose kp;
                    Vector3 knuckle;
                    if (JointWorld(hand.GetJoint(XRHandJointID.IndexProximal), out kp))
                        knuckle = kp.position;
                    else if (JointWorld(hand.GetJoint(XRHandJointID.Palm), out kp))
                        knuckle = kp.position;
                    else
                        knuckle = PinchPoint;
                    Vector3 shoulder = ShoulderEstimate(IsLeft);
                    Vector3 dir = knuckle - shoulder;
                    SetRay(knuckle, dir.sqrMagnitude > 1e-6f ? dir : HeadForward());
                    _rayValid = true;
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>
            /// Aura puck trackpad (OpenXR Android Mouse Interaction Profile):
            /// a 3D pointer ray (aim pose) plus click. Drives the right-side
            /// "controller" path: ray grabs/taps on the window, map and
            /// buttons, like the Quest controller laser (IsController = true).
            /// </summary>
            static bool s_devicesLogged;
            static float s_puckActiveUntil = -1f;
            static Quaternion s_puckLastRot;
            const float PuckActiveSeconds = 2.5f;

            /// <summary>Puck clicked, scrolled or aimed (rotated) recently.</summary>
            static bool PuckActive()
            {
#if ENABLE_INPUT_SYSTEM
                var puck = UnityEngine.InputSystem.InputSystem.GetDevice<
                    UnityEngine.XR.OpenXR.Features.Interactions.AndroidMouseInteractionProfile.AndroidMouseInteraction>();
                if (puck == null || !puck.added)
                    return false;
                Quaternion r = puck.aim.rotation.ReadValue();
                bool moved = Quaternion.Angle(r, s_puckLastRot) > 0.5f;
                s_puckLastRot = r;
                var m = UnityEngine.InputSystem.Mouse.current;
                bool mouseUsed = m != null && (m.leftButton.isPressed || m.delta.ReadValue().sqrMagnitude > 0f);
                if (puck.click.isPressed || puck.secondaryClick.isPressed ||
                    puck.scroll.ReadValue().sqrMagnitude > 0f || moved || mouseUsed)
                {
                    if (s_puckActiveUntil < 0f)
                        Debug.Log("[PinchInput] Aura puck active (pointer)");
                    s_puckActiveUntil = Time.unscaledTime + PuckActiveSeconds;
                }
                return Time.unscaledTime < s_puckActiveUntil;
#else
                return false;
#endif
            }

            static float s_puckLogT;
            static float s_mouseYaw, s_mousePitch;
            const float MouseDegPerPx = 0.12f;

            bool TryPuckPinch(out float strength)
            {
                strength = 0f;
#if ENABLE_INPUT_SYSTEM
                if (!s_devicesLogged && Time.unscaledTime > 8f)
                {
                    // Aura diagnosis: which Input System devices exist (puck?).
                    s_devicesLogged = true;
                    foreach (var d in UnityEngine.InputSystem.InputSystem.devices)
                        Debug.Log("[PinchInput] input device: " + d.layout + " '" + d.displayName + "' (" + d.GetType().Name + ")");
                }
                try
                {
                    var puck = UnityEngine.InputSystem.InputSystem.GetDevice<
                        UnityEngine.XR.OpenXR.Features.Interactions.AndroidMouseInteractionProfile.AndroidMouseInteraction>();
                    var mouse = UnityEngine.InputSystem.Mouse.current;
                    Vector3 xrPos = puck != null ? puck.aim.position.ReadValue() : Vector3.zero;
                    Quaternion xrRot = puck != null ? puck.aim.rotation.ReadValue() : Quaternion.identity;
                    bool xrClick = puck != null && puck.click.isPressed;
                    Vector2 md = mouse != null ? mouse.delta.ReadValue() : Vector2.zero;
                    bool mClick = mouse != null && mouse.leftButton.isPressed;

                    if (puck != null && puck.click.wasPressedThisFrame)
                        Debug.Log("[PinchInput] puck CLICK down (OpenXR)");
                    if (puck != null && puck.secondaryClick.wasPressedThisFrame)
                        Debug.Log("[PinchInput] puck SECONDARY click down (OpenXR)");
                    if (mouse != null && mouse.leftButton.wasPressedThisFrame)
                        Debug.Log("[PinchInput] puck CLICK down (Android mouse)");
                    if (Time.unscaledTime - s_puckLogT > 1f)
                    {
                        s_puckLogT = Time.unscaledTime;
                        Debug.Log($"[PinchInput] puck xr: pos={xrPos} rot={xrRot.eulerAngles} click={xrClick} | mouse: delta={md} left={mClick} yaw={s_mouseYaw:0} pitch={s_mousePitch:0}");
                    }

                    // Prefer the OpenXR pointer when it reports a real pose;
                    // otherwise steer a head-anchored ray with the trackpad
                    // (the puck also shows up as a plain Android mouse).
                    bool xrValid = puck != null && puck.added &&
                                   (xrPos.sqrMagnitude > 1e-6f || Quaternion.Angle(xrRot, Quaternion.identity) > 0.01f);
                    Camera cam = Camera.main;
                    if (xrValid)
                    {
                        strength = (xrClick || mClick) ? 1f : 0f;
                        Pose p = ToWorld(new Pose(xrPos, xrRot));
                        IsController = true;
                        SetPinch(p.position);
                        SetRay(p.position, p.rotation * Vector3.forward);
                    }
                    else if (mouse != null && cam != null)
                    {
                        s_mouseYaw = Mathf.Clamp(s_mouseYaw + md.x * MouseDegPerPx, -50f, 50f);
                        s_mousePitch = Mathf.Clamp(s_mousePitch - md.y * MouseDegPerPx, -40f, 40f);
                        strength = mClick ? 1f : 0f;
                        Transform h = cam.transform;
                        Vector3 dir = h.rotation * Quaternion.Euler(s_mousePitch, s_mouseYaw, 0f) * Vector3.forward;
                        Vector3 o = h.position + h.right * 0.12f - h.up * 0.15f; // ray starts off to the right-low
                        IsController = true;
                        SetPinch(o);
                        SetRay(o, dir);
                    }
                    else
                    {
                        return false;
                    }
                    HasPose = true;
                    HasPokePoint = false;
                    _rayValid = true;
                    return true;
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[PinchInput] puck read failed: " + e.Message);
                    return false;
                }
#else
                return false;
#endif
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

                    IsController = true;
                    Vector3 pos;
                    Quaternion rot;
                    if (dev.TryGetFeatureValue(CommonUsages.devicePosition, out pos) &&
                        dev.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
                    {
                        SetPinch(pos);
                        // Laser from the aim (pointer) pose, where the Quest
                        // pointer points -- the grip pose aims low and to one
                        // side. Falls back to grip. (Port of Smash 1cfc053.)
                        Vector3 ap;
                        Quaternion ar;
                        if (dev.TryGetFeatureValue(PointerPos, out ap) &&
                            dev.TryGetFeatureValue(PointerRot, out ar))
                            SetRay(ap, ar * Vector3.forward);
                        else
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

            /// <summary>Shoulder from the head pose: down 15cm, out 17cm, back 5cm (yaw only).</summary>
            static Vector3 ShoulderEstimate(bool left)
            {
                Camera cam = Camera.main;
                if (cam == null)
                    return Vector3.zero;
                Transform h = cam.transform;
                Vector3 f = h.forward;
                f.y = 0f;
                f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
                Vector3 r = Vector3.Cross(Vector3.up, f);
                return h.position + Vector3.down * 0.15f + r * (left ? -0.17f : 0.17f) - f * 0.05f;
            }

            static readonly InputFeatureUsage<Vector3> PointerPos =
                new InputFeatureUsage<Vector3>("PointerPosition");
            static readonly InputFeatureUsage<Quaternion> PointerRot =
                new InputFeatureUsage<Quaternion>("PointerRotation");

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
