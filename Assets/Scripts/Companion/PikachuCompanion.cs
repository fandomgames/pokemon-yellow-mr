using UnityEngine;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.Inputs;
using PokemonYellowMR.Map;
using PokemonYellowMR.MR;

namespace PokemonYellowMR.Companion
{
    /// <summary>
    /// Desk Pikachu: a mirror with a body. Pops out of the window when the
    /// real Pikachu follows in-game (bridge FOLLOWING bit), mirrors its
    /// happiness/mood/level/HP through expressions and movement, and jumps
    /// back through the window when following stops. He is not the game:
    /// he can't battle, can't be controlled, never pauses it, never writes
    /// to memory, never touches the save.
    ///
    /// Honest limitations (no room mesh in this phase): there is NO surface
    /// detection. He pops out onto the floor (y=0, matching the FloorLevel
    /// grid) beside her and follows when she moves; the player pinch-drags him to a desk
    /// or palm where he stays put (zero-G hold). Thrown, he falls to the
    /// floor plane and runs back. Arms-crossed is approximated by a hunch +
    /// turn-away (voxel limbs don't articulate).
    /// </summary>
    public class PikachuCompanion : MonoBehaviour
    {
        enum Mode { Hidden, PoppingOut, Out, Held, Thrown, Returning }

        const float GrabRadius = 0.14f;
        const float FarRayM = 10f;
        const float WalkSpeed = 0.25f;
        const float RunSpeed = 0.8f;
        const float WanderRadius = 0.8f;
        const float HoldToReturnTime = 0.9f;
        const float HoldStillRadius = 0.03f;
        const float ThrowMinSpeed = 1.2f;
        const float Gravity = 9.8f;
        // Companion spot: on the floor at her side (she plays on the
        // floor), a little ahead so he's in view, clear of the play space.
        const float BesideSide = 0.45f;   // m to her right
        const float BesideAhead = 0.30f;  // m ahead
        const float BesideWander = 0.2f;  // potter radius at her side
        const float RefollowDist = 0.45f; // she moves this far -> he follows
        const float HomeSlack = 0.35f;    // farther than this from home -> go home

        PikachuBridge _bridge;
        CartridgeWindow _window;
        MapMode _map;
        bool _wasOnMap;
        GameObject _blob;

        // All visuals live under _vis. Hiding deactivates _vis, never this
        // GameObject: Unity skips Update on an inactive object, and Update
        // is what pops him out, so self-deactivation hid him forever.
        GameObject _vis;
        // Diorama Pikachu (P1): a SECOND instance that lives under the map's
        // scale root. The room instance never moves into the diorama.
        // Height = his 16px overworld sprite (half a block, Red's height) in
        // diorama world pixels; the 40px front sprite is fitted onto that.
        const float DioramaSpriteWorldPx = 16f;
        const float DioramaRunSpeed = 1.2f; // diorama-local units/s (~4 blocks/s)
        const float BattleFoeTurn = 0.35f;  // 0 = faces her, 1 = faces the foe (edge-on)
        GameObject _dioPika;
        GameObject _dioBody;
        bool _dioPlaced;
        bool _dioLogged;
        GameObject _body;
        Collider _bodyCollider;
        GameObject _iconA; // hearts / bolt / sweat (expression)
        GameObject _iconB; // second heart (Love only)
        GameObject[] _sparkles = new GameObject[3];
        Material _heartMat;
        Material _boltMat;
        Material _sweatMat;
        Material _sparkleMat;

        Mode _mode = Mode.Hidden;
        Vector3 _anchor;          // home spot (floor beside her, or where she put him)
        bool _placedByUser;       // she set him down somewhere: stay there
        Vector3 _besideFrom;      // her floor position when the anchor was set
        Vector3 _walkTarget;
        float _walkIdleT;
        bool _hasWalkTarget;
        float _animT;
        float _popT;
        Vector3 _popFrom;
        Vector3 _popTo;
        float _celebrateT;

        // Hold state (one hand at a time).
        PinchInput.HandState _heldBy;
        Vector3 _holdOffset;
        Vector3 _holdStillAt;
        float _holdStillT;
        Vector3 _throwVel;
        Vector3 _lastPinchPoint;
        // Thrown state.
        Vector3 _fallVel;
        bool _bounced;

        PikachuBridge.Expression _expression = PikachuBridge.Expression.Neutral;

        public bool IsOut => _mode != Mode.Hidden;
        public string DebugState => _mode.ToString() + "/" + _expression;

        public void BindMap(MapMode map)
        {
            _map = map;
        }

        public void Initialize(EmulatorRunner runner, PikachuBridge bridge, CartridgeWindow window)
        {
            _bridge = bridge;
            _window = window;
            _vis = new GameObject("Visual");
            _vis.transform.SetParent(transform, false);
            _body = PikachuModel.Build(PikachuModel.PixelSize); // room: 0.32m, unchanged
            _body.transform.SetParent(_vis.transform, false);
            _bodyCollider = _body.GetComponentInChildren<Collider>();
            _body.layer = 0; // default layer: window raycasts (layer 8) ignore him

            _heartMat = IconMaterial(PikachuIcons.Heart());
            _boltMat = IconMaterial(PikachuIcons.AngryBolt());
            _sweatMat = IconMaterial(PikachuIcons.Sweat());
            _sparkleMat = IconMaterial(PikachuIcons.Sparkle());
            _iconA = MakeIcon("IconA", 0.07f);
            _iconB = MakeIcon("IconB", 0.055f);
            for (int i = 0; i < _sparkles.Length; i++)
            {
                _sparkles[i] = MakeIcon("Sparkle" + i, 0.05f);
                SetIcon(_sparkles[i], _sparkleMat, false);
            }
            SetIcon(_iconA, _heartMat, false);
            SetIcon(_iconB, _heartMat, false);

            if (_bridge != null)
                _bridge.OnLevelUp += HandleLevelUp;

            _blob = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _blob.name = "Blob";
            _blob.transform.SetParent(_vis.transform, false);
            _blob.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            _blob.transform.localScale = new Vector3(0.30f, 0.30f, 1f);
            Object.Destroy(_blob.GetComponent<Collider>());
            var blobMat = new Material(Shader.Find("Custom/TintTransparent"));
            blobMat.mainTexture = MapMode.BlobTexture();
            blobMat.color = new Color(0f, 0f, 0f, 0.38f);
            _blob.GetComponent<MeshRenderer>().material = blobMat;

            _vis.SetActive(false);
            Debug.Log("[PikachuCompanion] built (voxel body + icons), hidden.");
        }

        static Material IconMaterial(Texture2D tex)
        {
            var m = new Material(Shader.Find("Custom/TintTransparent"));
            m.mainTexture = tex;
            return m;
        }

        GameObject MakeIcon(string name, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(_vis.transform, false);
            go.transform.localScale = new Vector3(size, size, 1f);
            Destroy(go.GetComponent<Collider>());
            return go;
        }

        static void SetIcon(GameObject icon, Material mat, bool visible)
        {
            icon.GetComponent<MeshRenderer>().material = mat;
            icon.SetActive(visible);
        }

        void HandleLevelUp(int level)
        {
            if (_mode == Mode.Out || _mode == Mode.Held)
            {
                _celebrateT = 1.6f;
                Debug.Log($"[PikachuCompanion] celebrating level {level}");
            }
        }

        void Update()
        {
            _animT += Time.unscaledDeltaTime;
            if (_bridge == null || PinchInput.I == null)
                return;

            if (_map != null)
                _map.CompanionOut = _mode != Mode.Hidden && _mode != Mode.Returning;

            PikachuBridge.Snapshot s = _bridge.Current;
            // Phase 5: companion on/off (default on). Off = he stays hidden;
            // if out when switched off, he returns through the window.
            bool windowOk = _window != null && _window.IsWindow;
            bool mapOk = _map != null && _map.IsActive;
            bool shouldBeOut = PokemonYellowMR.MR.AppSettings.CompanionEnabled &&
                               s.readable && s.slot1IsPikachu && s.following &&
                               (windowOk || mapOk);

            if (shouldBeOut && _mode == Mode.Hidden)
                PopOut();
            else if (!shouldBeOut && _mode != Mode.Hidden && _mode != Mode.Returning)
            {
                // Unreadable alone must NOT recall him (neutral idle instead:
                // we don't KNOW he stopped following).
                bool lostFollowing = s.readable && s.slot1IsPikachu && !s.following;
                bool lostSlot = s.readable && !s.slot1IsPikachu;
                bool windowGone = !windowOk && !mapOk;
                bool switchedOff = !PokemonYellowMR.MR.AppSettings.CompanionEnabled;
                if (lostFollowing || lostSlot || windowGone || switchedOff)
                    ReturnToWindow();
            }

            if (s.readable && s.slot1IsPikachu)
                _expression = s.expression;
            else if (!s.readable && _mode != Mode.Hidden)
                _expression = PikachuBridge.Expression.Neutral;

            // Diorama instance shows only while he's out AND the map is up;
            // the map root's own active state hides it with the map.
            bool dioVisible = _mode == Mode.Out && _map != null && _map.IsActive;
            if (_dioPika != null && _dioPika.activeSelf != dioVisible)
            {
                _dioPika.SetActive(dioVisible);
                if (!dioVisible)
                    _dioPlaced = false;
            }

            switch (_mode)
            {
                case Mode.PoppingOut: UpdatePopOut(); break;
                case Mode.Out: UpdateOut(s); break;
                case Mode.Held: UpdateHeld(); break;
                case Mode.Thrown: UpdateThrown(); break;
                case Mode.Returning: UpdateReturn(); break;
            }

            if (_mode != Mode.Hidden && _mode != Mode.Returning)
            {
                HandleGrab(PinchInput.I.Left);
                HandleGrab(PinchInput.I.Right);
            }

            UpdateIcons();
            if (_celebrateT > 0f)
                UpdateCelebrate();
        }

        // ---------- transit ----------

        Vector3 WindowScreenPos()
        {
            if (_window == null)
                return transform.position;
            Transform screen = _window.transform.Find("Window/Screen");
            if (screen != null)
                return screen.position;
            return _window.transform.position;
        }

        /// <summary>
        /// Floor spot beside her: right of her, a little ahead. (Was 0.45m
        /// along the window's forward, which points AWAY from her, so he
        /// landed behind the window ~1.8m off.)
        /// </summary>
        Vector3 BesideUserSpot()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return new Vector3(transform.position.x, 0f, transform.position.z);
            Vector3 f = cam.transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.01f)
                f = Vector3.forward;
            f.Normalize();
            Vector3 right = new Vector3(f.z, 0f, -f.x);
            Vector3 h = UserFloorPos();
            return h + right * BesideSide + f * BesideAhead;
        }

        static Vector3 UserFloorPos()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return Vector3.zero;
            Vector3 h = cam.transform.position;
            return new Vector3(h.x, 0f, h.z);
        }

        void AnchorBesideUser()
        {
            _anchor = BesideUserSpot();
            _besideFrom = UserFloorPos();
            _placedByUser = false;
        }

        /// <summary>
        /// Stay with her: if she moves away, re-anchor beside her; if he is
        /// away from home (any mood), go home first. Returns true while
        /// he's travelling. Placed-by-her or off the floor: stays put.
        /// </summary>
        bool KeepBesideUser()
        {
            if (_placedByUser || transform.position.y > 0.05f)
                return false;
            if (Vector3.Distance(UserFloorPos(), _besideFrom) > RefollowDist)
                AnchorBesideUser();
            Vector3 to = _anchor - transform.position;
            to.y = 0f;
            float d = to.magnitude;
            if (d <= HomeSlack)
                return false;
            FaceDir(to / d);
            float speed = d > 1f ? RunSpeed : RunSpeed * 0.6f;
            transform.position += to / d * Mathf.Min(d, speed * Time.unscaledDeltaTime);
            WalkBob();
            _hasWalkTarget = false;
            return true;
        }

        void PopOut()
        {
            _vis.SetActive(true);
            _mode = Mode.PoppingOut;
            _popT = 0f;
            _popFrom = WindowScreenPos();
            AnchorBesideUser();
            _popTo = (_map != null && _map.IsActive) ? _map.TrailWorldPos() : _anchor;
            _anchor = new Vector3(_popTo.x, 0f, _popTo.z);
            _hasWalkTarget = false;
            _expression = PikachuBridge.Expression.Neutral;
            Debug.Log("[PikachuCompanion] popping out to " + _popTo);
        }

        void UpdatePopOut()
        {
            _popT += Time.unscaledDeltaTime / 0.9f;
            float t = Mathf.Clamp01(_popT);
            float e = 1f - (1f - t) * (1f - t); // ease-out
            Vector3 p = Vector3.Lerp(_popFrom, _popTo, e);
            p.y += Mathf.Sin(t * Mathf.PI) * 0.35f; // arc out of the screen
            transform.position = p;
            float sc = Mathf.Lerp(0.2f, 1f, e);
            transform.localScale = Vector3.one * sc;
            FaceHead();
            if (t >= 1f)
            {
                _mode = Mode.Out;
                transform.localScale = Vector3.one;
                Transform vox = _body.transform.Find("Voxels");
                float h = PikachuModel.SharedMesh.bounds.size.y * (vox != null ? vox.lossyScale.y : 0f);
                Debug.Log("[PikachuCompanion] out at " + _popTo + " (her floor pos " + UserFloorPos() +
                          $") height={h:F3} m");
            }
        }

        void ReturnToWindow()
        {
            if (_mode == Mode.Hidden || _mode == Mode.Returning)
                return;
            _heldBy = null;
            _mode = Mode.Returning;
            _popT = 0f;
            _popFrom = transform.position;
            _popTo = WindowScreenPos();
            HideIcons();
            Debug.Log("[PikachuCompanion] returning to window");
        }

        void UpdateReturn()
        {
            _popT += Time.unscaledDeltaTime / 0.8f;
            float t = Mathf.Clamp01(_popT);
            float e = t * t; // ease-in: dives back through the screen
            Vector3 p = Vector3.Lerp(_popFrom, _popTo, e);
            p.y += Mathf.Sin(t * Mathf.PI) * 0.3f;
            transform.position = p;
            transform.localScale = Vector3.one * Mathf.Lerp(1f, 0.15f, e);
            if (t >= 1f)
            {
                _mode = Mode.Hidden;
                transform.localScale = Vector3.one;
                _vis.SetActive(false);
            }
        }

        // ---------- out & about ----------

        void UpdateOut(PikachuBridge.Snapshot s)
        {
            if (_celebrateT > 0f)
                return; // celebration drives the body
            if (TryMapFollow())
                return;
            if (KeepBesideUser())
                return;

            switch (_expression)
            {
                case PikachuBridge.Expression.Angry:
                    // Bolt + shake + turn away. Arms-crossed approximated by
                    // a hunch (voxel limbs don't articulate).
                    Shake(0.012f, 30f);
                    Hunch(0.12f);
                    FaceAwayFromHead();
                    _hasWalkTarget = false;
                    break;
                case PikachuBridge.Expression.Sad:
                    Droop();
                    FaceAwayFromHead();
                    _hasWalkTarget = false;
                    break;
                case PikachuBridge.Expression.Worried:
                    Sit();
                    FaceHead();
                    _hasWalkTarget = false;
                    break;
                case PikachuBridge.Expression.Happy:
                case PikachuBridge.Expression.Joy:
                case PikachuBridge.Expression.Love:
                    Bounce(0.05f, 6f);
                    Wander(RunSpeed * 0.5f);
                    break;
                default:
                    IdleBob();
                    Wander(WalkSpeed);
                    break;
            }
        }

        /// <summary>
        /// Map up: the room instance hides and the DIORAMA instance (under
        /// the map's scale root) walks Red's trail -- or, in a battle he's
        /// fighting, stands on the player-side spot at battle size, faces
        /// the foe and rides the anchor's lunges. All in root-local space,
        /// so it scales with the map. Returns true while the map is up.
        /// </summary>
        bool TryMapFollow()
        {
            bool onMap = _map != null && _map.IsActive && _map.DioramaRoot != null;
            if (!onMap)
            {
                if (_wasOnMap)
                {
                    _wasOnMap = false;
                    _vis.SetActive(true);
                    // Map closed: head back to her side.
                    AnchorBesideUser();
                    _hasWalkTarget = false;
                }
                return false;
            }
            if (!_wasOnMap)
            {
                _wasOnMap = true;
                _vis.SetActive(false); // the room instance never enters the map
                _dioLogged = false;
            }
            EnsureDioramaInstance();
            Transform t = _dioPika.transform;

            Vector3 spot, face;
            float battleH;
            bool battle = _map.GetCompanionBattleSpotLocal(out spot, out face, out battleH);
            float perPx = battle
                ? battleH / PikachuModel.SpriteHeightPx
                : MapMode.WorldPixelLocal * DioramaSpriteWorldPx / PikachuModel.SpriteHeightPx;
            t.localScale = Vector3.one * perPx;
            Vector3 target = battle ? spot : _map.TrailLocalPos();

            if (!_dioPlaced)
            {
                t.localPosition = target;
                _dioPlaced = true;
            }
            Vector3 to = target - t.localPosition;
            to.y = 0f;
            float bob = 0f;
            if (to.magnitude > 0.02f && !(battle && to.magnitude < 0.05f))
            {
                Vector3 p = Vector3.MoveTowards(t.localPosition, target,
                    DioramaRunSpeed * Time.unscaledDeltaTime);
                p.y = target.y;
                t.localPosition = p;
                t.localRotation = Quaternion.LookRotation(to.normalized, Vector3.up);
                bob = Mathf.Abs(Mathf.Sin(_animT * 10f)) * 0.06f; // in sprite heights
            }
            else
            {
                t.localPosition = target; // rides battle lunges exactly
                Vector3 look = battle ? face - target : Vector3.zero;
                look.y = 0f;
                // Three-quarter view in battle: facing the foe outright put
                // the flat voxel body edge-on to her (a thin sliver). Turn
                // mostly toward her, angled toward the foe.
                if (battle && look.sqrMagnitude > 1e-6f && Camera.main != null)
                {
                    Vector3 toHead = _map.DioramaRoot.InverseTransformPoint(
                        Camera.main.transform.position) - target;
                    toHead.y = 0f;
                    if (toHead.sqrMagnitude > 1e-6f)
                        look = toHead.normalized * (1f - BattleFoeTurn) +
                               look.normalized * BattleFoeTurn;
                }
                if (look.sqrMagnitude > 1e-6f)
                {
                    t.localRotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                }
                else if (Camera.main != null)
                {
                    Vector3 w = Camera.main.transform.position - t.position;
                    w.y = 0f;
                    if (w.sqrMagnitude > 1e-6f)
                        t.rotation = Quaternion.LookRotation(w.normalized, Vector3.up);
                }
                bob = Mathf.Sin(_animT * 2f) * 0.015f;
            }
            _dioBody.transform.localPosition =
                new Vector3(0f, bob * PikachuModel.SpriteHeightPx, 0f); // body is in pixel units
            if (!_dioLogged)
            {
                _dioLogged = true;
                LogScaleCheck(battle);
            }
            return true;
        }

        /// <summary>Diorama copy, parented to the map root with SetParent(root, false).</summary>
        void EnsureDioramaInstance()
        {
            if (_dioPika != null)
                return;
            _dioPika = new GameObject("PikachuDiorama");
            _dioPika.transform.SetParent(_map.DioramaRoot, false);
            _dioBody = PikachuModel.Build(1f); // pixel units; scale lives on _dioPika
            _dioBody.transform.SetParent(_dioPika.transform, false);
            foreach (var c in _dioBody.GetComponentsInChildren<Collider>())
                Destroy(c); // no grab on the diorama copy
            _dioPlaced = false;
        }

        /// <summary>
        /// P1 sanity log: on-screen height = mesh bounds.size.y (px) x
        /// lossyScale.y, for both instances, plus the map's own scale.
        /// </summary>
        void LogScaleCheck(bool battle)
        {
            float meshPx = PikachuModel.SharedMesh.bounds.size.y;
            Transform roomVox = _body.transform.Find("Voxels");
            Transform dioVox = _dioBody.transform.Find("Voxels");
            float roomLossy = roomVox != null ? roomVox.lossyScale.y : 0f;
            float dioLossy = dioVox != null ? dioVox.lossyScale.y : 0f;
            float rootS = _map.DioramaRoot.lossyScale.y;
            Debug.Log($"[PikachuCompanion] scale check{(battle ? " (battle)" : "")}: " +
                      $"room = {meshPx:F1}px x {roomLossy:F5} = {meshPx * roomLossy:F3} m; " +
                      $"diorama = {meshPx:F1}px x {dioLossy:F5} = {meshPx * dioLossy:F3} m; " +
                      $"map root s={rootS:F3}, block={MapMode.BaseBlock * rootS:F3} m, " +
                      $"Red={MapMode.BaseBlock / 2f * rootS:F3} m");
        }

        void Wander(float speed)
        {
            // No surface detection: he only wanders on the floor plane he
            // popped onto (or was thrown to). Placed up high (desk/palm),
            // he idles in place instead of walking off into air.
            bool onFloor = transform.position.y < 0.05f;
            if (!onFloor)
            {
                IdleBob();
                return;
            }
            if (!_hasWalkTarget)
            {
                if (_walkIdleT > 0f)
                {
                    _walkIdleT -= Time.unscaledDeltaTime;
                    IdleBob();
                    FaceHead();
                    return;
                }
                // (Was _anchor.y for z: always 0, so every wander drifted
                // him toward the room's z=0 line, away from home.)
                Vector2 r = Random.insideUnitCircle * (_placedByUser ? WanderRadius : BesideWander);
                _walkTarget = new Vector3(_anchor.x + r.x, 0f, _anchor.z + r.y);
                _hasWalkTarget = true;
            }
            Vector3 to = _walkTarget - transform.position;
            to.y = 0f;
            if (to.magnitude < 0.05f)
            {
                _hasWalkTarget = false;
                _walkIdleT = Random.Range(1f, 3f);
                return;
            }
            FaceDir(to.normalized);
            transform.position += to.normalized * speed * Time.unscaledDeltaTime;
            WalkBob();
        }

        void IdleBob()
        {
            ResetPose();
            _body.transform.localPosition = new Vector3(0f, Mathf.Sin(_animT * 2f) * 0.006f, 0f);
        }

        void WalkBob()
        {
            ResetPose();
            float w = _animT * 10f;
            _body.transform.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(w)) * 0.02f, 0f);
            _body.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(w) * 6f);
        }

        void Bounce(float height, float rate)
        {
            ResetPose();
            _body.transform.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(_animT * rate)) * height, 0f);
        }

        void Shake(float amp, float rate)
        {
            ResetPose();
            _body.transform.localPosition = new Vector3(Mathf.Sin(_animT * rate) * amp, 0f, 0f);
        }

        void Hunch(float rad)
        {
            _body.transform.localRotation = Quaternion.Euler(rad * Mathf.Rad2Deg, 0f, 0f);
        }

        void Droop()
        {
            ResetPose();
            _body.transform.localScale = new Vector3(1f, 0.9f, 1f);
        }

        void Sit()
        {
            ResetPose();
            // Sits: squash + sink. Pivot is at the feet, so sink the root.
            _body.transform.localScale = new Vector3(1.05f, 0.75f, 1.05f);
            _body.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            _body.transform.localRotation =
                Quaternion.Euler(Mathf.Sin(_animT * 1.5f) * 4f, 0f, 0f); // slow rock
        }

        void ResetPose()
        {
            _body.transform.localPosition = Vector3.zero;
            _body.transform.localRotation = Quaternion.identity;
            _body.transform.localScale = Vector3.one;
        }

        void FaceHead()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;
            FaceDir(cam.transform.position - transform.position);
        }

        void FaceAwayFromHead()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;
            FaceDir(transform.position - cam.transform.position);
        }

        void FaceDir(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f)
                return;
            Quaternion target = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, target,
                Mathf.Min(1f, Time.unscaledDeltaTime * 6f));
        }

        // ---------- grab / carry / throw ----------

        void HandleGrab(PinchInput.HandState hand)
        {
            if (_heldBy == null && hand.DownThisFrame && _mode == Mode.Out)
            {
                if (NearBody(hand.PinchPoint, GrabRadius) || RayHitsBody(hand))
                {
                    _heldBy = hand;
                    _mode = Mode.Held;
                    _holdOffset = transform.position - hand.PinchPoint;
                    _holdStillAt = hand.PinchPoint;
                    _holdStillT = 0f;
                    _throwVel = Vector3.zero;
                    _lastPinchPoint = hand.PinchPoint;
                    ResetPose();
                    Debug.Log("[PikachuCompanion] grabbed");
                }
            }
        }

        bool NearBody(Vector3 point, float r)
        {
            // activeInHierarchy: the room visuals hide while the map is up;
            // a hidden body must not be grabbable.
            if (_bodyCollider == null || !_bodyCollider.enabled ||
                !_bodyCollider.gameObject.activeInHierarchy)
                return false;
            return Vector3.Distance(_bodyCollider.bounds.center, point) <= r + 0.1f;
        }

        bool RayHitsBody(PinchInput.HandState hand)
        {
            Vector3 o, d;
            if (_bodyCollider == null || !hand.GetRay(out o, out d))
                return false;
            RaycastHit hit;
            int mask = 1 << 0; // default layer only: window (layer 8) never interferes
            if (!Physics.Raycast(o, d, out hit, FarRayM, mask))
                return false;
            return hit.collider == _bodyCollider;
        }

        void UpdateHeld()
        {
            if (_heldBy == null)
            {
                _mode = Mode.Out;
                return;
            }
            if (_heldBy.UpThisFrame)
            {
                Release();
                return;
            }
            Vector3 target = _heldBy.PinchPoint + _holdOffset;
            Vector3 delta = _heldBy.PinchPoint - _lastPinchPoint;
            _lastPinchPoint = _heldBy.PinchPoint;
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            _throwVel = Vector3.Lerp(_throwVel, delta / dt, 0.35f);
            transform.position = target;
            FaceHead();
            // Dangle: lean into motion.
            _body.transform.localRotation = Quaternion.Euler(
                Mathf.Clamp(-_throwVel.magnitude * 4f, -20f, 0f), 0f, 0f);

            // Pinch-and-hold still = put him back through the window.
            // (Carrying moves, so it never trips this.)
            if (Vector3.Distance(_heldBy.PinchPoint, _holdStillAt) > HoldStillRadius)
            {
                _holdStillAt = _heldBy.PinchPoint;
                _holdStillT = 0f;
            }
            else
            {
                _holdStillT += Time.unscaledDeltaTime;
                if (_holdStillT >= HoldToReturnTime)
                {
                    Debug.Log("[PikachuCompanion] pinch-held: putting back");
                    ReturnToWindow();
                }
            }
        }

        void Release()
        {
            PinchInput.HandState hand = _heldBy;
            _heldBy = null;
            float speed = _throwVel.magnitude;
            if (hand != null && speed >= ThrowMinSpeed)
            {
                _mode = Mode.Thrown;
                _fallVel = Vector3.ClampMagnitude(_throwVel, 4f);
                _bounced = false;
                Debug.Log($"[PikachuCompanion] thrown at {speed:F1} m/s");
            }
            else
            {
                // Gentle release: he stays where put (desk/palm/floor).
                _mode = Mode.Out;
                _anchor = new Vector3(transform.position.x, 0f, transform.position.z);
                _placedByUser = true;
                _hasWalkTarget = false;
                Debug.Log("[PikachuCompanion] placed at " + transform.position);
            }
        }

        void UpdateThrown()
        {
            _fallVel.y -= Gravity * Time.unscaledDeltaTime;
            Vector3 p = transform.position + _fallVel * Time.unscaledDeltaTime;
            // Floor plane y=0 (matches the FloorLevel grid). No room mesh in
            // this phase, so the floor is assumed, not sensed.
            if (p.y <= 0f)
            {
                p.y = 0f;
                if (!_bounced && _fallVel.magnitude > 1f)
                {
                    _bounced = true;
                    _fallVel.y = Mathf.Abs(_fallVel.y) * 0.35f;
                    _fallVel.x *= 0.6f;
                    _fallVel.z *= 0.6f;
                }
                else
                {
                    // Landed: runs back to his anchor by the window.
                    transform.position = p;
                    _mode = Mode.Out;
                    _hasWalkTarget = false;
                    AnchorBesideUser();
                    _walkTarget = _anchor;
                    _hasWalkTarget = true;
                    Debug.Log("[PikachuCompanion] landed, running back to her side");
                    return;
                }
            }
            transform.position = p;
            // Tumble while airborne, faster when thrown harder.
            _body.transform.Rotate(Vector3.right,
                _fallVel.magnitude * 120f * Time.unscaledDeltaTime, Space.Self);
        }

        // ---------- expressions ----------

        void UpdateIcons()
        {
            if (_mode == Mode.Hidden)
                return;
            // Blob shadow pinned to the floor while grounded.
            bool grounded = transform.position.y < 0.25f;
            _blob.SetActive(grounded);
            if (grounded)
                _blob.transform.position = new Vector3(transform.position.x, 0.006f, transform.position.z);
            Camera cam = Camera.main;
            Quaternion face = cam != null ? cam.transform.rotation : Quaternion.identity;
            Vector3 top = transform.position + new Vector3(0f, 0.42f, 0f);
            float bob = Mathf.Sin(_animT * 3f) * 0.015f;

            bool showA = false;
            bool showB = false;
            switch (_expression)
            {
                case PikachuBridge.Expression.Love:
                    SetIcon(_iconA, _heartMat, true);
                    SetIcon(_iconB, _heartMat, true);
                    showA = showB = true;
                    break;
                case PikachuBridge.Expression.Joy:
                    SetIcon(_iconA, _heartMat, true);
                    _iconB.SetActive(false);
                    showA = true;
                    break;
                case PikachuBridge.Expression.Angry:
                    SetIcon(_iconA, _boltMat, true);
                    _iconB.SetActive(false);
                    showA = true;
                    break;
                case PikachuBridge.Expression.Worried:
                    SetIcon(_iconA, _sweatMat, true);
                    _iconB.SetActive(false);
                    showA = true;
                    break;
                default:
                    _iconA.SetActive(false);
                    _iconB.SetActive(false);
                    break;
            }
            if (showA)
            {
                _iconA.transform.rotation = face;
                _iconA.transform.position = top + new Vector3(showB ? -0.05f : 0f, bob, 0f);
            }
            if (showB)
            {
                _iconB.transform.rotation = face;
                _iconB.transform.position = top + new Vector3(0.05f, -bob + 0.03f, 0f);
            }

            // Sparkles only during celebration.
            bool spark = _celebrateT > 0f;
            for (int i = 0; i < _sparkles.Length; i++)
            {
                _sparkles[i].SetActive(spark);
                if (spark)
                {
                    float a = _animT * 5f + i * 2.1f;
                    _sparkles[i].transform.rotation = face;
                    _sparkles[i].transform.position = transform.position +
                        new Vector3(Mathf.Cos(a) * 0.18f, 0.25f + Mathf.Sin(a * 1.3f) * 0.1f,
                            Mathf.Sin(a) * 0.18f);
                }
            }
        }

        void UpdateCelebrate()
        {
            _celebrateT -= Time.unscaledDeltaTime;
            // Three jumps over the celebration, then back to normal.
            float phase = 1.6f - _celebrateT;
            int jump = Mathf.FloorToInt(phase / 0.5f);
            float jt = (phase - jump * 0.5f) / 0.5f;
            if (jump < 3)
            {
                ResetPose();
                _body.transform.localPosition = new Vector3(0f, Mathf.Sin(jt * Mathf.PI) * 0.12f, 0f);
            }
            if (_celebrateT <= 0f)
            {
                _celebrateT = 0f;
                for (int i = 0; i < _sparkles.Length; i++)
                    _sparkles[i].SetActive(false);
            }
        }

        void HideIcons()
        {
            _iconA.SetActive(false);
            _iconB.SetActive(false);
            for (int i = 0; i < _sparkles.Length; i++)
                _sparkles[i].SetActive(false);
        }
    }
}
