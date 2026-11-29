using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Aura diagnosis: content follows the user when they walk (rotation is
    /// tracked, position apparently not). Every 2s log the camera pose, the
    /// raw XR centre-eye pose + tracking state (bypassing TrackedPoseDriver),
    /// and the tracking origin modes the runtime supports.
    /// </summary>
    public class HeadTrackingDiag : MonoBehaviour
    {
        float _t;
        bool _originsLogged;
        readonly List<XRInputSubsystem> _subs = new List<XRInputSubsystem>();

        void Update()
        {
            _t += Time.unscaledDeltaTime;
            if (_t < 2f)
                return;
            _t = 0f;
            Camera cam = Camera.main;
            Vector3 cp = cam != null ? cam.transform.position : Vector3.zero;
            Vector3 cl = cam != null ? cam.transform.localPosition : Vector3.zero;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            Vector3 rawPos = Vector3.zero;
            InputTrackingState ts = InputTrackingState.None;
            bool tracked = false;
            if (head.isValid)
            {
                head.TryGetFeatureValue(CommonUsages.centerEyePosition, out rawPos);
                head.TryGetFeatureValue(CommonUsages.trackingState, out ts);
                head.TryGetFeatureValue(CommonUsages.isTracked, out tracked);
            }
            Debug.Log($"[HeadDiag] cam world={cp:F3} local={cl:F3} | xr centerEye valid={head.isValid} pos={rawPos:F3} state={ts} tracked={tracked}");
            if (!_originsLogged)
            {
                _originsLogged = true;
                _subs.Clear();
                SubsystemManager.GetSubsystems(_subs);
                foreach (var s in _subs)
                    Debug.Log($"[HeadDiag] origin mode={s.GetTrackingOriginMode()} supported={s.GetSupportedTrackingOriginModes()} running={s.running}");
            }
        }
    }
}
