using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using PokemonYellowMR.Inputs;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Tracked-hand presence, two halves. (1) Occlusion: joint-driven
    /// capsule segments with a depth-only material, so the real hand hides
    /// virtual content in front of it and is hidden by content ahead of it.
    /// (2) Cursor: a chunky Game Boy-style pixel hand at the pinch point
    /// while pinching, so grabbing has a visible target. Driven by the same
    /// XRHandSubsystem as PinchInput; nothing shows without tracking.
    /// In map mode the cursor also shows whenever the hand is over the
    /// diorama, with a soft drop shadow on the map floor below it, so
    /// her hand never "disappears" relative to the map.
    /// </summary>
    public class HandVisuals : MonoBehaviour
    {
        struct Bone
        {
            public XRHandJointID A;
            public XRHandJointID B;
            public float Radius;
            public Bone(XRHandJointID a, XRHandJointID b, float r)
            {
                A = a;
                B = b;
                Radius = r;
            }
        }

        static readonly Bone[] Bones = new Bone[]
        {
            new Bone(XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, 0.011f),
            new Bone(XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, 0.010f),
            new Bone(XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip, 0.009f),
            new Bone(XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, 0.010f),
            new Bone(XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, 0.009f),
            new Bone(XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, 0.008f),
            new Bone(XRHandJointID.IndexDistal, XRHandJointID.IndexTip, 0.008f),
            new Bone(XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, 0.010f),
            new Bone(XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, 0.009f),
            new Bone(XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, 0.008f),
            new Bone(XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip, 0.008f),
            new Bone(XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, 0.010f),
            new Bone(XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, 0.009f),
            new Bone(XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, 0.008f),
            new Bone(XRHandJointID.RingDistal, XRHandJointID.RingTip, 0.008f),
            new Bone(XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, 0.009f),
            new Bone(XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, 0.008f),
            new Bone(XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, 0.007f),
            new Bone(XRHandJointID.LittleDistal, XRHandJointID.LittleTip, 0.007f),
        };

        class Side
        {
            public bool IsLeft;
            public GameObject Root;
            public GameObject[] Segs = new GameObject[Bones.Length];
            public GameObject Palm;
            public GameObject Cursor;
            public GameObject Shadow;
        }

        const float MapPresenceHeight = 0.6f; // m above the map floor
        Material _shadowMat;

        readonly List<XRHandSubsystem> _subs = new List<XRHandSubsystem>();
        Side _left;
        Side _right;
        Material _depthMat;
        Mesh _sphereMesh;
        PokemonYellowMR.Map.MapMode _map;
        GameObject _ctrlL;
        GameObject _ctrlR;

        public void BindMapMode(PokemonYellowMR.Map.MapMode mapMode)
        {
            _map = mapMode;
        }

        void Awake()
        {
            var depthShader = Shader.Find("Custom/DepthOnly");
            if (depthShader == null)
            {
                Debug.LogError("[HandVisuals] Custom/DepthOnly missing; occlusion off.");
                enabled = false;
                return;
            }
            _depthMat = new Material(depthShader);
            var template = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _sphereMesh = template.GetComponent<MeshFilter>().sharedMesh;
            Destroy(template);
            _left = BuildSide(true);
            _right = BuildSide(false);
            _ctrlL = BuildBlob("CtrlL");
            _ctrlR = BuildBlob("CtrlR");
        }

        GameObject BuildShadow(string name)
        {
            if (_shadowMat == null)
            {
                _shadowMat = new Material(Shader.Find("Custom/TintTransparent"));
                _shadowMat.mainTexture = PokemonYellowMR.Map.MapMode.BlobTexture();
                // Game Boy darkest shade, soft.
                _shadowMat.color = new Color(8f / 255f, 24f / 255f, 32f / 255f, 0.55f);
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(transform, false);
            Destroy(go.GetComponent<Collider>());
            go.GetComponent<MeshRenderer>().material = _shadowMat;
            go.SetActive(false);
            return go;
        }

        GameObject BuildBlob(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var filter = go.AddComponent<MeshFilter>();
            filter.mesh = _sphereMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.material = _depthMat;
            go.SetActive(false);
            return go;
        }

        Side BuildSide(bool isLeft)
        {
            var s = new Side { IsLeft = isLeft };
            s.Root = new GameObject(isLeft ? "HandL" : "HandR");
            s.Root.transform.SetParent(transform, false);
            for (int i = 0; i < Bones.Length; i++)
            {
                var go = new GameObject("Seg" + i);
                go.transform.SetParent(s.Root.transform, false);
                var filter = go.AddComponent<MeshFilter>();
                filter.mesh = _sphereMesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.material = _depthMat;
                go.SetActive(false);
                s.Segs[i] = go;
            }
            s.Palm = new GameObject("Palm");
            s.Palm.transform.SetParent(s.Root.transform, false);
            var pfilter = s.Palm.AddComponent<MeshFilter>();
            pfilter.mesh = _sphereMesh;
            var prenderer = s.Palm.AddComponent<MeshRenderer>();
            prenderer.material = _depthMat;
            s.Palm.SetActive(false);
            s.Cursor = PixelHand.Build();
            s.Cursor.transform.SetParent(transform, false);
            s.Cursor.SetActive(false);
            s.Shadow = BuildShadow(isLeft ? "HandShadowL" : "HandShadowR");
            return s;
        }

        void Update()
        {
            XRHandSubsystem sys = RunningSubsystem();
            UpdateSide(_left, sys, true);
            UpdateSide(_right, sys, false);
            UpdateControllerBlob(_ctrlL, XRNode.LeftHand);
            UpdateControllerBlob(_ctrlR, XRNode.RightHand);
        }

        void UpdateControllerBlob(GameObject blob, XRNode node)
        {
            if (blob == null)
                return;
            var dev = InputDevices.GetDeviceAtXRNode(node);
            Vector3 pos;
            Quaternion rot;
            if (dev.TryGetFeatureValue(CommonUsages.devicePosition, out pos) &&
                dev.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
            {
                blob.transform.position = pos;
                blob.transform.rotation = rot;
                blob.transform.localScale = new Vector3(0.11f, 0.11f, 0.11f);
                blob.SetActive(true);
            }
            else
            {
                blob.SetActive(false);
            }
        }

        void UpdateSide(Side s, XRHandSubsystem sys, bool isLeft)
        {
            bool tracked = false;
            if (sys != null)
            {
                try
                {
                    XRHand hand = isLeft ? sys.leftHand : sys.rightHand;
                    tracked = hand.isTracked;
                    if (tracked)
                    {
                        for (int i = 0; i < Bones.Length; i++)
                        {
                            Pose pa, pb;
                            if (PokemonYellowMR.Inputs.PinchInput.JointWorld(hand.GetJoint(Bones[i].A), out pa) &&
                                PokemonYellowMR.Inputs.PinchInput.JointWorld(hand.GetJoint(Bones[i].B), out pb))
                            {
                                PlaceSegment(s.Segs[i], pa.position, pb.position, Bones[i].Radius);
                                s.Segs[i].SetActive(true);
                            }
                            else
                            {
                                s.Segs[i].SetActive(false);
                            }
                        }
                        Pose pp;
                        if (PokemonYellowMR.Inputs.PinchInput.JointWorld(hand.GetJoint(XRHandJointID.Palm), out pp))
                        {
                            s.Palm.transform.position = pp.position;
                            s.Palm.transform.rotation = pp.rotation;
                            s.Palm.transform.localScale = new Vector3(0.045f, 0.016f, 0.055f);
                            s.Palm.SetActive(true);
                        }
                        else
                        {
                            s.Palm.SetActive(false);
                        }
                    }
                }
                catch
                {
                    tracked = false;
                }
            }
            if (!tracked)
            {
                foreach (var seg in s.Segs)
                    seg.SetActive(false);
                s.Palm.SetActive(false);
            }

            var hs = PinchInput.I != null ? (isLeft ? PinchInput.I.Left : PinchInput.I.Right) : null;
            bool pinching = tracked && hs != null && hs.IsPinching;

            // Map mode: hand over the diorama -> cursor at the hand plus a
            // drop shadow straight below it on the map floor.
            Vector3 mapSurface = Vector3.zero;
            bool overMap = tracked && hs != null && hs.HasPose && _map != null &&
                           _map.PointOverMap(hs.PinchPoint, MapPresenceHeight, out mapSurface);

            Vector3 hoverHit = Vector3.zero;
            bool hovering = false;
            if (!pinching && !overMap && hs != null && _map != null)
            {
                Vector3 o;
                Vector3 d;
                if (hs.GetRay(out o, out d))
                    hovering = _map.RaycastMap(o, d, out hoverHit);
            }
            bool atHand = pinching || overMap;
            s.Cursor.SetActive(atHand || hovering);
            if (atHand || hovering)
            {
                Vector3 p = atHand ? hs.PinchPoint : hoverHit;
                Camera head = Camera.main;
                if (head != null)
                {
                    Vector3 toHead = (head.transform.position - p).normalized;
                    p += toHead * (atHand ? 0.008f : 0.02f);
                    Vector3 flat = new Vector3(toHead.x, 0f, toHead.z);
                    if (flat.sqrMagnitude > 1e-6f)
                        s.Cursor.transform.rotation =
                            Quaternion.LookRotation(-flat.normalized, Vector3.up);
                }
                s.Cursor.transform.position = p;
            }

            s.Shadow.SetActive(overMap);
            if (overMap)
            {
                // Tighter as the hand nears the map: a direct height cue.
                float h = Mathf.Clamp01((hs.PinchPoint.y - mapSurface.y) / MapPresenceHeight);
                float size = Mathf.Lerp(0.05f, 0.11f, h);
                s.Shadow.transform.position = mapSurface + Vector3.up * 0.003f;
                s.Shadow.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                s.Shadow.transform.localScale = new Vector3(size, size, 1f);
            }
        }

        static void PlaceSegment(GameObject seg, Vector3 a, Vector3 b, float r)
        {
            Vector3 d = b - a;
            float len = d.magnitude + r * 2f;
            seg.transform.position = (a + b) * 0.5f;
            if (d.sqrMagnitude > 1e-8f)
                seg.transform.rotation = Quaternion.FromToRotation(Vector3.up, d.normalized);
            seg.transform.localScale = new Vector3(r * 2f, len, r * 2f);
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
    }
}
