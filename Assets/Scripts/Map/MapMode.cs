using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using PokemonYellowMR.Emulator;
using PokemonYellowMR.Inputs;
using PokemonYellowMR.Map.Profile;

namespace PokemonYellowMR.Map
{
    /// <summary>
    /// Phase 4 room-scale map mode: the current map as a floor diorama built
    /// from the decomp's real layouts, Red walking it from live bridge
    /// coords, area swaps on wCurMap change. Toggle from the pause menu or
    /// the window frame; the window keeps running underneath. Read-only
    /// mirror: physical walking never moves the character.
    /// The mesh is built at canonical 0.30 m blocks; root scale handles
    /// guardian fit and pinch resize so nothing rebuilds while scaling.
    /// </summary>
    public class MapMode : MonoBehaviour
    {
        public const float BaseBlock = 0.30f;
        public const int InteractableLayer = 8;

        const float WallHeightPx = 16f;
        const float GroundSlabBlocks = 0.03f;
        const float WaterTopBlocks = 0.015f;
        const float TreeHeightBlocks = 0.55f;
        const float MonPixel = 0.011f;
        const int CacheMax = 16;
        const float NearGrabR = 0.15f;
        const float FarRayM = 10f;
        const float MinScale = 0.15f;
        const float MaxScale = 2.0f;

        public bool IsActive { get; private set; }

        MapBridge _bridge;
        EmulatorRunner _runner;

        GameObject _root;
        MeshFilter _floorFilter;
        MeshFilter _solidFilter;
        GameObject _frame;
        BoxCollider _grabCollider;
        TextMesh _nameLabel;
        TextMesh _scaleLabel;
        TextMesh _northLabel;
        GameObject _fadeQuad;
        Material _fadeMat;
        GameObject _red;
        Texture2D _atlas;
        MeshFilter _blobFilter;
        MeshFilter _grassFilter;
        MeshFilter _treeFilter;
        int _arenaX = -1;
        int _arenaY = -1;
        int _arenaW;
        int _arenaH;
        byte[] _arenaBlk;
        int _arenaGrass = -1;
        static readonly HashSet<int> MeadowBlocks =
            new HashSet<int> { 1, 8, 11, 56, 57, 100, 101 };
        byte[] _arenaBst;
        HashSet<int> _arenaWalk;
        int _quality;
        float _fpsEma;
        float _slowT;
        bool _suggestedDrop;
        Texture2D _redTex;

        class CachedMap
        {
            public Mesh floor;
            public Mesh solids;
            public Mesh blobs;
            public Texture2D atlas;
            public Mesh grass;
            public Texture2D tuftTex;
            public Mesh trees;
        }

        static readonly System.Collections.Generic.Dictionary<string, CachedMap> _cache =
            new System.Collections.Generic.Dictionary<string, CachedMap>();
        static readonly System.Collections.Generic.Queue<string> _cacheOrder =
            new System.Collections.Generic.Queue<string>();
        static readonly System.Collections.Generic.Dictionary<int, Texture2D> _npcTexCache =
            new System.Collections.Generic.Dictionary<int, Texture2D>();
        static readonly System.Collections.Generic.Dictionary<int, Texture2D> _monTexCache =
            new System.Collections.Generic.Dictionary<int, Texture2D>();
        static Texture2D _blobTex;

        MapEntry _map;
        int _mapId = -1;
        int _pendingMap = -1;
        int _redX = -1;
        int _redY = -1;
        int _trailX;
        int _trailY;
        bool _hasTrail;
        Vector3 _redTarget;

        bool _placed;
        bool _userScaled;
        float _fadePhase = -1f; // -1 idle, 0 out, 1 in
        float _fadeT;

        Hold _leftHold = new Hold();
        Hold _rightHold = new Hold();
        bool _resizing;
        float _heightY;
        bool _useTileProfile;
        bool _stickAdjusting;
        float _resizeStartDist;
        float _resizeStartScale;

        // Diorama layers.
        readonly GameObject[] _npcFigs = new GameObject[MapBridge.MaxNpc];
        readonly bool[] _npcSeen = new bool[MapBridge.MaxNpc];
        GameObject _playerFig;
        // Player-side stand-in: when her battling Pokemon is Pikachu and the
        // desk companion is out, the companion IS the fighter. _playerFig
        // is then an empty anchor (HP bar + lunges) and he stands on it.
        bool _playerIsStandIn;
        float _standInHeight;

        /// <summary>Set every frame by the desk Pikachu while he is out.</summary>
        public bool CompanionOut { get; set; }

        /// <summary>
        /// Where the diorama Pikachu should stand during a battle he's
        /// fighting, in DIORAMA-ROOT-LOCAL space: position (follows lunges),
        /// what to face, height. False when there's no battle or the fighter
        /// isn't him.
        /// </summary>
        public bool GetCompanionBattleSpotLocal(out Vector3 pos, out Vector3 face, out float height)
        {
            pos = face = Vector3.zero;
            height = 0f;
            // A winning Pikachu stays on the field for the 2s victory linger.
            bool lingering = _endT > 0f && _winnerSide == 0;
            if ((!_battleOn && !lingering) || !_playerIsStandIn || _playerFig == null ||
                !_playerFig.activeInHierarchy)
                return false;
            pos = _playerFig.transform.localPosition;
            face = _enemyFig != null ? _enemyFig.transform.localPosition
                                     : pos + Vector3.forward;
            height = _standInHeight;
            return true;
        }

        /// <summary>
        /// The diorama's scale root: everything stamped into the map lives
        /// under it (SetParent(root, false)) so it scales with the map.
        /// </summary>
        public Transform DioramaRoot => _root != null ? _root.transform : null;

        /// <summary>One Game Boy world pixel in diorama-root local units (a block = 32px).</summary>
        public const float WorldPixelLocal = BaseBlock / 32f;
        /// <summary>Battle mon voxel size (root-local m per sprite px).
        /// 0.006: a 56px front sprite is ~1.1 blocks, Pikachu's back ~0.2 m,
        /// over Red (0.15) but under the houses. Was 0.0125 (2+ blocks).</summary>
        public const float BattlePixelLocal = 0.006f;

        GameObject _enemyFig;
        int _playerBuiltSpecies = -1;
        int _enemyBuiltSpecies = -1;
        GameObject _playerBar;
        GameObject _enemyBar;
        MeshRenderer _playerBarFg;
        MeshRenderer _enemyBarFg;
        bool _battleOn;
        int _prevPlayerMove;
        int _prevEnemyMove;
        int _prevPlayerHp = -1;
        int _prevEnemyHp = -1;
        MapBridge.BattleState _lastBattle;
        readonly float[] _lungeT = new float[2];
        readonly float[] _flashT = new float[2];
        readonly Vector3[] _lungeBase = new Vector3[2];
        readonly Vector3[] _lungeDir = new Vector3[2];
        float _endT;
        int _lastBubbleSide;
        int _winnerSide = -1;

        int FindSpeaker(MapBridge.Snapshot s)
        {
            if (s.battle.active)
                return -1;
            int dir = s.playerDir;
            int dx = 0;
            int dy = 0;
            if ((dir & 1) != 0)
                dx = 1;
            else if ((dir & 2) != 0)
                dx = -1;
            else if ((dir & 4) != 0)
                dy = 1;
            else if ((dir & 8) != 0)
                dy = -1;
            else
                return -1;
            int best = -1;
            float bestD = float.MaxValue;
            if (s.npcs == null)
                return -1;
            for (int i = 0; i < s.npcCount && i < s.npcs.Length; i++)
            {
                if (!s.npcs[i].active)
                    continue;
                float nx = s.npcs[i].x - 4f - s.x;
                float ny = s.npcs[i].y - 4f - s.y;
                float dist = Mathf.Sqrt(nx * nx + ny * ny);
                if (nx * dx + ny * dy > 0f && dist < 3.5f && dist < bestD)
                {
                    bestD = dist;
                    best = i;
                }
            }
            return best;
        }

        Vector3 BattleBubbleAnchor(string text)
        {
            var b = _bridge != null ? _bridge.Current.battle : new MapBridge.BattleState();
            string upper = text.ToUpperInvariant();
            int ie = upper.IndexOf(SpeciesName(b.enemySpecies));
            int ip = upper.IndexOf(SpeciesName(b.playerSpecies));
            int side;
            if (ie >= 0 && (ip < 0 || ie < ip))
                side = 1;
            else if (ie < 0 && ip < 0)
                side = _lastBubbleSide;
            else
                side = 0;
            _lastBubbleSide = side;
            GameObject fig = side == 0 ? _playerFig : _enemyFig;
            if (fig == null)
                fig = side == 0 ? _enemyFig : _playerFig;
            if (fig == null)
                return _red.transform.localPosition;
            return fig.transform.localPosition;
        }

        string SpeciesName(int species)
        {
            var mon = MapData.GetMon(species);
            if (mon == null || string.IsNullOrEmpty(mon.name))
                return "\u0000";
            return mon.name.ToUpperInvariant();
        }
        GameObject _textPanel;
        MeshFilter _textFilter;
        string _textShown;
        GameObject _textBorder;
        GameObject _textBg;

        static readonly Color32[] NpcRamp = new Color32[]
        {
            new Color32(0, 0, 0, 0),
            new Color32(245, 238, 215, 255),
            new Color32(200, 150, 110, 255),
            new Color32(35, 35, 45, 255),
        };

        readonly List<XRInputSubsystem> _xrSubs = new List<XRInputSubsystem>();
        readonly List<Vector3> _bounds = new List<Vector3>();

        class Hold
        {
            public bool active;
            public bool far;
            public float dist;
            public Vector3 offset;
        }

        public void Initialize(MapBridge bridge, EmulatorRunner runner)
        {
            _bridge = bridge;
            _runner = runner;
            BuildShell();
            BuildTextPanel();
            if (_bridge != null)
            {
                _bridge.OnMapChanged += HandleMapChanged;
                _bridge.OnBattleStart += HandleBattleStart;
                _bridge.OnBattleEnd += HandleBattleEnd;
            }
            gameObject.SetActive(false);
        }

        void BuildShell()
        {
            _heightY = PokemonYellowMR.MR.AppSettings.MapHeight;
            _useTileProfile = PokemonYellowMR.MR.AppSettings.UseTileProfile;
            _root = new GameObject("MapRoot");
            _root.transform.SetParent(transform, false);

            _floorFilter = new GameObject("Floor").AddComponent<MeshFilter>();
            _floorFilter.transform.SetParent(_root.transform, false);
            var fr = _floorFilter.gameObject.AddComponent<MeshRenderer>();
            fr.material = new Material(Shader.Find("Unlit/Texture"));

            _solidFilter = new GameObject("Solids").AddComponent<MeshFilter>();
            _solidFilter.transform.SetParent(_root.transform, false);
            var sr = _solidFilter.gameObject.AddComponent<MeshRenderer>();
            sr.material = new Material(Shader.Find("Custom/AtlasVC"));

            _blobFilter = new GameObject("BoxBlobs").AddComponent<MeshFilter>();
            _blobFilter.transform.SetParent(_root.transform, false);
            var br = _blobFilter.gameObject.AddComponent<MeshRenderer>();
            var bmat = new Material(Shader.Find("Custom/TintTransparent"));
            bmat.mainTexture = BlobTexture();
            bmat.color = new Color(0f, 0f, 0f, 0.30f);
            br.material = bmat;
            _grassFilter = new GameObject("GrassTufts").AddComponent<MeshFilter>();
            _grassFilter.transform.SetParent(_root.transform, false);
            var gr = _grassFilter.gameObject.AddComponent<MeshRenderer>();
            var gmat = new Material(Shader.Find("Custom/AtlasVC"));
            gr.material = gmat;
            _treeFilter = new GameObject("TreeStacks").AddComponent<MeshFilter>();
            _treeFilter.transform.SetParent(_root.transform, false);
            var tr = _treeFilter.gameObject.AddComponent<MeshRenderer>();
            tr.material = new Material(Shader.Find("Custom/AtlasVC"));

            _frame = new GameObject("Frame");
            _frame.transform.SetParent(_root.transform, false);
            _grabCollider = _root.AddComponent<BoxCollider>();
            _grabCollider.center = new Vector3(0f, 0.1f, 0f);
            _root.layer = InteractableLayer;

            _nameLabel = MakeLabel("MapName", 0.024f, Color.white);
            _scaleLabel = MakeLabel("MapScale", 0.02f, new Color(1f, 0.9f, 0.5f));
            _northLabel = MakeLabel("MapNorth", 0.03f, new Color(1f, 0.45f, 0.45f));
            _northLabel.text = "N";

            _fadeQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _fadeQuad.name = "Fade";
            _fadeQuad.transform.SetParent(_root.transform, false);
            _fadeQuad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Destroy(_fadeQuad.GetComponent<Collider>());
            _fadeMat = new Material(Shader.Find("Custom/TintTransparent"));
            _fadeMat.color = new Color(0f, 0f, 0f, 0f);
            _fadeQuad.GetComponent<MeshRenderer>().material = _fadeMat;
            _fadeQuad.SetActive(false);

            _red = new GameObject("Red");
            _red.transform.SetParent(_root.transform, false);
            _quality = PokemonYellowMR.MR.AppSettings.Voxel;
        }

        /// <summary>Shared soft radial blob texture (white with alpha falloff).</summary>
        public static Texture2D BlobTexture()
        {
            if (_blobTex != null)
                return _blobTex;
            int s = 64;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float dx = (x + 0.5f) / s * 2f - 1f;
                    float dy = (y + 0.5f) / s * 2f - 1f;
                    float a = Mathf.Clamp01(1f - (dx * dx + dy * dy) * 1.4f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            }
            tex.Apply(false);
            _blobTex = tex;
            return tex;
        }

        /// <summary>
        /// Billboard figure: root at the base, art quad centered above it,
        /// soft blob flat at the base. Caller yaws the root at the head.
        /// </summary>
        static GameObject BuildBillboard(Texture2D tex, float wM, float hM, float blobSize, string name,
            bool depthTested = false)
        {
            var root = new GameObject(name);
            var art = GameObject.CreatePrimitive(PrimitiveType.Quad);
            art.name = "Art";
            art.transform.SetParent(root.transform, false);
            art.transform.localPosition = new Vector3(0f, hM / 2f, 0f);
            art.transform.localScale = new Vector3(wM, hM, 1f);
            Destroy(art.GetComponent<Collider>());
            var am = new Material(Shader.Find(depthTested ? "Unlit/Transparent" : "Custom/BillboardOnTop"));
            am.mainTexture = tex;
            art.GetComponent<MeshRenderer>().material = am;
            var blob = GameObject.CreatePrimitive(PrimitiveType.Quad);
            blob.name = "Blob";
            blob.transform.SetParent(root.transform, false);
            blob.transform.localPosition = new Vector3(0f, 0.004f, 0f);
            blob.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            blob.transform.localScale = new Vector3(blobSize, blobSize, 1f);
            Destroy(blob.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Custom/TintTransparent"));
            bm.mainTexture = BlobTexture();
            bm.color = new Color(0f, 0f, 0f, 0.38f);
            blob.GetComponent<MeshRenderer>().material = bm;
            return root;
        }

        /// <summary>
        /// 3D character on the map (graphics overhaul): the sprite as a rounded
        /// voxel figure (MonVoxel.BuildFromColors), feet at the root, front
        /// (-Z) toward her once FaceToward yaws it. Same footprint as the old
        /// billboard; depth-tested, so buildings and trees in front hide it.
        /// </summary>
        static GameObject BuildVoxelFigure(Texture2D tex, float wM, float blobSize, string name)
        {
            if (tex == null)
                return BuildBillboard(tex, wM, wM, blobSize, name);
            int w = tex.width, h = tex.height;
            Color32[] raw = tex.GetPixels32(); // row 0 = bottom
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = raw[(h - 1 - y) * w + x];
            Mesh mesh = MonVoxel.BuildFromColors(px, w, h, wM / w, new Color32(245, 240, 225, 255));
            if (mesh == null)
                return BuildBillboard(tex, wM, wM, blobSize, name);
            var root = new GameObject(name);
            var art = new GameObject("Art");
            art.transform.SetParent(root.transform, false);
            art.AddComponent<MeshFilter>().mesh = mesh;
            art.AddComponent<MeshRenderer>().material = new Material(Shader.Find("Custom/VoxelVC"));
            var blob = GameObject.CreatePrimitive(PrimitiveType.Quad);
            blob.name = "Blob";
            blob.transform.SetParent(root.transform, false);
            blob.transform.localPosition = new Vector3(0f, 0.004f, 0f);
            blob.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            blob.transform.localScale = new Vector3(blobSize, blobSize, 1f);
            Destroy(blob.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Custom/TintTransparent"));
            bm.mainTexture = BlobTexture();
            bm.color = new Color(0f, 0f, 0f, 0.38f);
            blob.GetComponent<MeshRenderer>().material = bm;
            return root;
        }

        static Texture2D SpriteTexture(byte[] shades, int w, int h, Color32[] pal4)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int sh = shades[y * w + x] & 3;
                    Color32 c = sh == 0 ? new Color32(0, 0, 0, 0) : pal4[sh];
                    tex.SetPixel(x, h - 1 - y, c);
                }
            }
            tex.Apply(false);
            return tex;
        }

        void BuildTextPanel()
        {
            _textPanel = new GameObject("TextPanel");
            _textPanel.transform.SetParent(_root.transform, false);
            // Billboarded in UpdateTextPanel via FaceToward (the label path).
            _textBorder = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _textBorder.name = "TextBorder";
            _textBorder.transform.SetParent(_textPanel.transform, false);
            _textBorder.transform.localPosition = new Vector3(0f, 0f, 0.002f);
            Destroy(_textBorder.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Unlit/Color"));
            bm.color = new Color(0.09f, 0.09f, 0.14f);
            _textBorder.GetComponent<MeshRenderer>().material = bm;
            _textBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _textBg.name = "TextBg";
            _textBg.transform.SetParent(_textPanel.transform, false);
            Destroy(_textBg.GetComponent<Collider>());
            var gm = new Material(Shader.Find("Unlit/Color"));
            gm.color = new Color(0.96f, 0.94f, 0.86f);
            _textBg.GetComponent<MeshRenderer>().material = gm;
            _textFilter = new GameObject("TextLines").AddComponent<MeshFilter>();
            _textFilter.transform.SetParent(_textPanel.transform, false);
            _textFilter.transform.localPosition = new Vector3(0f, 0f, 0.004f);
            var tr = _textFilter.gameObject.AddComponent<MeshRenderer>();
            tr.material = new Material(Shader.Find("Custom/BubbleInk"));
            _textPanel.SetActive(false);
        }

        TextMesh MakeLabel(string name, float charSize, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var tm = go.AddComponent<TextMesh>();
            tm.fontSize = 64;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            return tm;
        }

        // ---------- toggle ----------

        public void Toggle()
        {
            SetActive(!IsActive);
        }

        public void SetActive(bool on)
        {
            if (on == IsActive)
                return;
            if (on && !MapData.EnsureLoaded())
            {
                Debug.LogError("[MapMode] no map data; toggle refused.");
                return;
            }
            IsActive = on;
            gameObject.SetActive(on);
            if (!on)
                return;
            if (!_placed)
            {
                // The map's OWN saved spot -- never the window's. Without a
                // save it was placed in front of her head, i.e. wherever the
                // window was when she pressed the window's MAP button.
                if (!RestorePlacement())
                    PlaceInFront();
                _placed = true;
            }
            if (_bridge != null && _bridge.Current.readable)
            {
                int m = _bridge.Current.map;
                if (m != _mapId)
                    Build(m);
            }
            else if (_mapId < 0)
            {
                Debug.Log("[MapMode] on, waiting for readable bridge.");
            }
            // Opened mid-battle: the battle-start event came (and the build
            // cleared any battle state) before the map was up -- put the
            // stadium up now.
            if (_bridge != null && _bridge.Current.readable && _bridge.Current.battle.active &&
                _map != null && (!_battleOn || _stadium == null))
                HandleBattleStart(false);
            Debug.Log("[MapMode] map mode " + (on ? "ON" : "OFF"));
        }

        public bool RaycastMap(Vector3 o, Vector3 d, out Vector3 hit)
        {
            hit = Vector3.zero;
            if (!IsActive)
                return false;
            float planeY = transform.position.y + 0.02f;
            if (Mathf.Abs(d.y) < 1e-4f)
                return false;
            float t = (planeY - o.y) / d.y;
            if (t < 0f || t > 50f)
                return false;
            Vector3 p = o + d * t;
            Vector3 local = _root.transform.InverseTransformPoint(p);
            float hw = _map != null ? _map.w * BaseBlock / 2f + 0.3f : 1f;
            float hh = _map != null ? _map.h * BaseBlock / 2f + 0.3f : 1f;
            if (Mathf.Abs(local.x) > hw || Mathf.Abs(local.z) > hh)
                return false;
            hit = p;
            return true;
        }

        /// <summary>
        /// Hand presence over the diorama: true when world point p is above
        /// the map's footprint (and no more than maxAbove meters over its
        /// floor). surface = the floor point straight below p.
        /// </summary>
        public bool PointOverMap(Vector3 p, float maxAbove, out Vector3 surface)
        {
            surface = p;
            if (!IsActive || _map == null || _root == null)
                return false;
            Vector3 local = _root.transform.InverseTransformPoint(p);
            float hw = _map.w * BaseBlock / 2f;
            float hh = _map.h * BaseBlock / 2f;
            if (Mathf.Abs(local.x) > hw || Mathf.Abs(local.z) > hh)
                return false;
            surface = _root.transform.TransformPoint(new Vector3(local.x, GroundTopY(), local.z));
            float above = p.y - surface.y;
            return above > -0.05f && above < maxAbove;
        }

        // Aura: its floor estimate reads high (head ~2.1m seated), so allow
        // more than the Quest's 1.2m to reach a table.
        const float MaxMapHeight = 2.5f;

        public void SetHeight(float y)
        {
            _heightY = Mathf.Clamp(y, 0f, MaxMapHeight);
            transform.position = new Vector3(transform.position.x, _heightY, transform.position.z);
        }

        public void PlaceInFront()
        {
            Camera head = Camera.main;
            if (head == null)
                return;
            Vector3 fwd = head.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                fwd = Vector3.forward;
            fwd.Normalize();
            float depth = _map != null ? _map.h * BaseBlock * _root.transform.localScale.x : 1f;
            transform.position = head.transform.position + fwd * (0.5f + depth / 2f);
            transform.position = new Vector3(transform.position.x, _heightY, transform.position.z);
            transform.rotation = Quaternion.LookRotation(-fwd, Vector3.up);
            SavePlacement();
        }

        const float RestoreMaxDist = 3f; // same reach limit as dragging

        bool RestorePlacement()
        {
            float x, z, yaw;
            if (!PokemonYellowMR.MR.AppSettings.LoadMapPlacement(out x, out z, out yaw))
                return false;
            Camera head = Camera.main;
            if (head != null)
            {
                Vector3 hp = head.transform.position;
                if (new Vector2(x - hp.x, z - hp.z).magnitude > RestoreMaxDist)
                    return false; // out of reach (moved rooms / recentered): place fresh
            }
            transform.position = new Vector3(x, _heightY, z);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            return true;
        }

        void SavePlacement()
        {
            PokemonYellowMR.MR.AppSettings.SaveMapPlacement(transform.position, transform.eulerAngles.y);
        }

        void HandleMapChanged(int mapId)
        {
            if (!IsActive)
            {
                _pendingMap = mapId;
                return;
            }
            if (mapId == _mapId)
                return;
            var entry = MapData.GetMap(mapId);
            if (entry == null)
            {
                Debug.LogWarning($"[MapMode] map ${mapId:X2} has no baked data; keeping current.");
                return;
            }
            _pendingMap = mapId;
            _fadePhase = 0f;
            _fadeT = 0f;
            _fadeQuad.SetActive(true);
            Debug.Log($"[MapMode] swap to {entry.name} (${mapId:X2})");
        }

        // ---------- build ----------

        void Build(int mapId)
        {
            MapEntry map = MapData.GetMap(mapId);
            TilesetEntry ts = map != null ? MapData.GetTileset(map.tileset) : null;
            if (map == null || ts == null)
            {
                Debug.LogWarning($"[MapMode] cannot build map ${mapId:X2}");
                return;
            }
            // The game retunes some maps to a different tileset at runtime
            // (Red's house loads REDS_HOUSE_2 over a REDS_HOUSE_1 header).
            // The live set is ground truth: render with it, or block/tile
            // ids can index past the baked set and break the build.
            if (_bridge != null && _bridge.Current.readable)
            {
                int liveTs = _bridge.Current.tileset;
                TilesetEntry live = MapData.GetTileset(liveTs);
                if (live != null && live.id != ts.id)
                {
                    // Only trust the live set when it is the same KIND as the
                    // header's (indoor<->indoor, e.g. REDS_HOUSE_1/2). Walking
                    // through a door, the map id changes a moment before the
                    // tileset does: Red's house was built with the OVERWORLD
                    // tiles (a raised blue tree/wall slab over the whole room).
                    bool sameKind = live.water == ts.water && (live.grass >= 0) == (ts.grass >= 0);
                    if (!sameKind)
                    {
                        Debug.LogWarning($"[MapMode] map ${mapId:X2} live tileset {live.name} is not a {ts.name}-kind set (stale during a door transition?); keeping {ts.name}");
                    }
                    else if (TilesetFitsMap(map, live))
                    {
                        Debug.Log($"[MapMode] map ${mapId:X2} live tileset {live.name}, baked {ts.name}");
                        ts = live;
                    }
                    else
                    {
                        Debug.LogWarning($"[MapMode] map ${mapId:X2} live tileset {live.name} does not fit; keeping {ts.name}");
                    }
                }
            }
            int lastMap = _bridge != null && _bridge.Current.readable ? _bridge.Current.lastMap : 0;
            int mapPalId = MapData.PaletteFor(mapId, map.tileset, lastMap);
            CachedMap cached = GetOrBuild(mapId, map, ts, mapPalId);
            _arenaBlk = MapData.Decode(map.blocks);
            _arenaBst = MapData.Decode(ts.blocks);
            _arenaWalk = new HashSet<int>(ts.coll);
            _arenaGrass = ts.grass;
            _atlas = cached.atlas;
            _floorFilter.mesh = cached.floor;
            _floorFilter.GetComponent<MeshRenderer>().material.mainTexture = cached.atlas;
            _solidFilter.mesh = cached.solids;
            _solidFilter.GetComponent<MeshRenderer>().material.mainTexture = cached.atlas;
            _blobFilter.mesh = cached.blobs;
            _grassFilter.mesh = cached.grass;
            _grassFilter.GetComponent<MeshRenderer>().material.mainTexture = cached.tuftTex;
            _treeFilter.mesh = cached.trees;
            _treeFilter.GetComponent<MeshRenderer>().material.mainTexture = cached.atlas;
            _map = map;
            _mapId = mapId;
            _pendingMap = -1;
            BuildFrame(map);
            _nameLabel.text = map.name.Replace('_', ' ');
            if (!_userScaled)
                AutoFit();
            UpdateScaleLabel();
            _redX = -1; // force Red + trail refresh on the new map
            _hasTrail = false;
            BuildNpcs(mapId);
            TeardownBattle();
            Debug.Log($"[MapMode] built {map.name} {map.w}x{map.h} ts={ts.name}");
        }

        bool TilesetFitsMap(MapEntry map, TilesetEntry live)
        {
            try
            {
                byte[] blk = MapData.Decode(map.blocks);
                byte[] bst = MapData.Decode(live.blocks);
                int nblocks = bst.Length / 16;
                foreach (byte b in blk)
                {
                    if (b >= nblocks)
                        return false;
                    for (int i = 0; i < 16; i++)
                    {
                        if (bst[b * 16 + i] >= live.tileCount)
                            return false;
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        void BuildNpcs(int mapId)
        {
            for (int i = 0; i < _npcFigs.Length; i++)
            {
                if (_npcFigs[i] != null)
                    Destroy(_npcFigs[i]);
                _npcFigs[i] = null;
                _npcSeen[i] = false;
            }
            MapObjects objs = MapData.GetObjects(mapId);
            if (objs == null || objs.npcs == null)
                return;
            for (int i = 0; i < objs.npcs.Length && i < _npcFigs.Length; i++)
            {
                SpriteEntry se = MapData.GetSprite(objs.npcs[i].sprite);
                if (se == null || se.w <= 0)
                    continue;
                var fig = BuildVoxelFigure(NpcTexture(objs.npcs[i].sprite),
                    BaseBlock / 2f, 0.13f, "Npc" + i);
                fig.transform.SetParent(_root.transform, false);
                fig.SetActive(false);
                _npcFigs[i] = fig;
            }
        }

        /// Floor palette: the baked SGB palette for the map, mirroring
        /// the game's own SetPal_Overworld. (Window sampling was retired:
        /// dominant-color buckets flattened pale SGB pictures into
        /// near-monochrome floors.)
        /// </summary>
        Color32[] ResolvePalette(int mapId, int tilesetId, int lastMapId)
        {
            return GradeForDiorama(MapData.PaletteColors(MapData.PaletteFor(mapId, tilesetId, lastMapId)));
        }

        static Color32[] GrassPalette()
        {
            return new Color32[]
            {
                new Color32(130, 200, 100, 255),
                new Color32(110, 180, 85, 255),
                new Color32(70, 140, 60, 255),
                new Color32(25, 35, 25, 255),
            };
        }

        static Color32[] FlowerPalette()
        {
            return new Color32[]
            {
                new Color32(130, 200, 100, 255),
                new Color32(110, 180, 85, 255),
                new Color32(250, 80, 80, 255),
                new Color32(60, 30, 30, 255),
            };
        }

        const float BlankGroundLum = 0.85f;  // shade 0 brighter than this = blank white
        const float BlankGroundTint = 0.35f; // blend toward the palette's own shade 1

        /// <summary>
        /// P3: Game Boy ground is mostly shade 0 (pure white). On a floor-sized
        /// diorama that reads as a blank white slab, so a near-white shade 0
        /// is tinted toward the map's own shade 1. OVERWORLD's tan is already
        /// dark enough and is left alone.
        /// </summary>
        static Color32[] TintBlankGround(Color32[] pal)
        {
            if (pal == null || pal.Length < 2 || GradeLum(pal[0]) <= BlankGroundLum)
                return pal;
            var t = (Color32[])pal.Clone();
            t[0] = Color32.Lerp(pal[0], pal[1], BlankGroundTint);
            t[0].a = 255;
            return t;
        }

        static Color32[] TanGroundPalette()
        {
            return new Color32[]
            {
                new Color32(218, 196, 148, 255),
                new Color32(178, 148, 98, 255),
                new Color32(128, 100, 58, 255),
                new Color32(40, 35, 30, 255),
            };
        }

        /// <summary>
        /// Diorama grade: interior floors are ~83% shade 0 and pale
        /// shade-1 pattern lines vanish at room scale. Enforce minimum
        /// luminance steps between adjacent shades by darkening each
        /// shade toward its target with a per-channel scale, which keeps
        /// hues while guaranteeing the pattern reads. Returns a copy:
        /// the cached sample must never be graded twice.
        /// </summary>
        static Color32[] GradeForDiorama(Color32[] pal, bool strong = true)
        {
            if (!strong)
            {
                var m = new Color32[4];
                for (int i = 0; i < 4; i++)
                    m[i] = new Color32((byte)(pal[i].r * 0.95f), (byte)(pal[i].g * 0.95f),
                        (byte)(pal[i].b * 0.95f), 255);
                return m;
            }
            var g = new Color32[4];
            for (int i = 0; i < 4; i++)
                g[i] = pal[i];
            float[] gaps = { 0f, 0.25f, 0.15f, 0.12f };
            float prev = GradeLum(g[0]) * 0.88f - 0.04f;
            g[0] = GradeScale(g[0], prev / Mathf.Max(1e-3f, GradeLum(g[0])));
            for (int i = 1; i < 4; i++)
            {
                float lum = GradeLum(g[i]);
                float target = Mathf.Min(lum, prev - gaps[i]);
                if (target < 0f)
                    target = 0f;
                if (lum > 1e-3f && target < lum)
                    g[i] = GradeScale(g[i], target / lum);
                prev = GradeLum(g[i]);
            }
            return g;
        }

        static float GradeLum(Color32 c)
        {
            return (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) / 255f;
        }

        static Color32 GradeScale(Color32 c, float k)
        {
            if (k < 0f)
                k = 0f;
            if (k > 1f)
                k = 1f;
            return new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);
        }


        void TintWater(Texture2D atlas, TilesetEntry ts)
        {
            if (!ts.water)
                return;
            var tint = new HashSet<int> { MapData.WaterTile };
            foreach (int s in MapData.ShoreTiles)
                tint.Add(s);
            int w = atlas.width;
            int h = atlas.height;
            Color32[] cols = atlas.GetPixels32();
            for (int t = 0; t < ts.tileCount; t++)
            {
                if (!tint.Contains(t))
                    continue;
                int tc = t % MapData.AtlasCols;
                int tr = t / MapData.AtlasCols;
                for (int py = 0; py < MapData.TilePx; py++)
                {
                    for (int pxx = 0; pxx < MapData.TilePx; pxx++)
                    {
                        int x = tc * MapData.TilePx + pxx;
                        int y = h - 1 - (tr * MapData.TilePx + py);
                        Color32 c = cols[y * w + x];
                        bool deep = t == MapData.WaterTile;
                        float mix = deep ? 0.62f : 0.35f;
                        Color32 blue = deep
                            ? new Color32(20, 60, 180, 255)
                            : new Color32(90, 140, 200, 255);
                        cols[y * w + x] = Color32.Lerp(c, blue, mix);
                    }
                }
            }
            atlas.SetPixels32(cols);
            atlas.Apply(false);
        }

        // ---------- mesh builders (canonical 0.30 m blocks) ----------

        float TileSize => BaseBlock / 4f;

        Vector2 MapOrigin(MapEntry map)
        {
            return new Vector2(-map.w * BaseBlock / 2f, -map.h * BaseBlock / 2f);
        }

        Mesh BuildFloorMesh(MapEntry map, TilesetEntry ts, byte[] blk, byte[] bst, Texture2D atlas)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float t = TileSize;
            Vector2 o = MapOrigin(map);
            float aw = atlas.width;
            float ah = atlas.height;
            var shore = new HashSet<int>(MapData.ShoreTiles);
            for (int by = 0; by < map.h; by++)
            {
                for (int bx = 0; bx < map.w; bx++)
                {
                    int b = blk[by * map.w + bx];
                    for (int ty = 0; ty < 4; ty++)
                    {
                        for (int tx = 0; tx < 4; tx++)
                        {
                            int tile = bst[b * 16 + ty * 4 + tx];
                            float u0, v0, u1, v1;
                            BlockTileUv(b, ty * 4 + tx, aw, ah, out u0, out v0, out u1, out v1);
                            float x0 = o.x + (bx * 4 + tx) * t;
                            float z0 = o.y + (by * 4 + ty) * t;
                            x0 = -x0 - t; // mirror X: (east,up,south) is left-handed; no rotation fits it
                            bool isWater;
                            if (_useTileProfile)
                            {
                                TintKind tint = TileProfile.ForTile(ts.id, tile).Tint;
                                isWater = ts.water && (tint == TintKind.Water || tint == TintKind.Shore);
                            }
                            else
                            {
                                isWater = ts.water && (tile == MapData.WaterTile || shore.Contains(tile));
                            }
                            float yTop = (isWater ? WaterTopBlocks : GroundSlabBlocks) * BaseBlock;
                            FloorQuad(verts, uvs, tris, x0, z0, t, t, yTop, u0, v0, u1, v1);
                        }
                    }
                }
            }
            var mesh = new Mesh();
            mesh.name = "MapFloor";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        Mesh BuildGrassMesh(MapEntry map, TilesetEntry ts, byte[] blk, byte[] bst,
            HashSet<int> walk, byte[] px, Color32[] tuftPal, out Texture2D tuftTex)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            tuftTex = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            tuftTex.filterMode = FilterMode.Point;
            var tc = new Color32[64];
            if (ts.grass >= 0 && ts.grass < ts.tileCount)
            {
                for (int ty = 0; ty < 8; ty++)
                {
                    for (int tx = 0; tx < 8; tx++)
                    {
                        int shade = px[ts.grass * 64 + ty * 8 + tx] & 3;
                        Color32 c = tuftPal[shade];
                        tc[(7 - ty) * 8 + tx] = shade == 0
                            ? new Color32(c.r, c.g, c.b, 0)
                            : new Color32(c.r, c.g, c.b, 255);
                    }
                }
            }
            tuftTex.SetPixels32(tc);
            tuftTex.Apply(false);
            if (ts.grass >= 0)
            {
                Vector2 o = MapOrigin(map);
                float yBase = GroundTopY();
                float w = TileSize;
                float hgt = TileSize * 0.9f;
                for (int by = 0; by < map.h; by++)
                {
                    for (int bx = 0; bx < map.w; bx++)
                    {
                        int b = blk[by * map.w + bx];
                        for (int ty = 0; ty < 4; ty++)
                        {
                            for (int tx = 0; tx < 4; tx++)
                            {
                                if (_useTileProfile)
                                {
                                    if (TileProfile.ForTile(ts.id, bst[b * 16 + ty * 4 + tx]).Geo
                                        != GeoKind.Tuft)
                                        continue;
                                }
                                else
                                {
                                    if (bst[b * 16 + ty * 4 + tx] != ts.grass)
                                        continue;
                                }
                                int bl = bst[b * 16 + ((ty / 2) * 2 + 1) * 4 + (tx / 2) * 2];
                                if (!walk.Contains(bl))
                                    continue;
                                float x0 = o.x + (bx * 4 + tx) * TileSize;
                                float z0 = o.y + (by * 4 + ty) * TileSize;
                                x0 = -x0 - TileSize;
                                float xc = x0 + w / 2f;
                                float zc = z0 + w / 2f;
                                GrassQuad(verts, uvs, colors, tris,
                                    new Vector3(x0, yBase, zc), new Vector3(x0 + w, yBase, zc),
                                    new Vector3(x0 + w, yBase + hgt, zc), new Vector3(x0, yBase + hgt, zc));
                                GrassQuad(verts, uvs, colors, tris,
                                    new Vector3(x0 + w, yBase, zc), new Vector3(x0, yBase, zc),
                                    new Vector3(x0, yBase + hgt, zc), new Vector3(x0 + w, yBase + hgt, zc));
                                GrassQuad(verts, uvs, colors, tris,
                                    new Vector3(xc, yBase, z0), new Vector3(xc, yBase, z0 + w),
                                    new Vector3(xc, yBase + hgt, z0 + w), new Vector3(xc, yBase + hgt, z0));
                                GrassQuad(verts, uvs, colors, tris,
                                    new Vector3(xc, yBase, z0 + w), new Vector3(xc, yBase, z0),
                                    new Vector3(xc, yBase + hgt, z0), new Vector3(xc, yBase + hgt, z0 + w));
                            }
                        }
                    }
                }
            }
            var mesh = new Mesh();
            mesh.name = "MapGrass";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static readonly Color32 TuftTop = new Color32(255, 255, 255, 255);
        static readonly Color32 TuftBottom = new Color32(204, 204, 204, 255);

        static void GrassQuad(List<Vector3> verts, List<Vector2> uvs, List<Color32> colors,
            List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(1f, 1f));
            uvs.Add(new Vector2(0f, 1f));
            colors.Add(TuftBottom);
            colors.Add(TuftBottom);
            colors.Add(TuftTop);
            colors.Add(TuftTop);
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }

        const float ArenaNearCells = 8f;

        bool FindArena(out Vector3 enemySpot, out Vector3 playerSpot)
        {
            enemySpot = Vector3.zero;
            playerSpot = Vector3.zero;
            if (_map == null || _arenaBlk == null || _arenaBst == null || _arenaWalk == null)
                return false;
            int W = _map.w * 2;
            int H = _map.h * 2;
            int fx = Mathf.Clamp(_redX, 0, W - 1);
            int fy = Mathf.Clamp(_redY, 0, H - 1);
            // {w, h, enemyX, enemyY, playerX, playerY}. Cell x grows to her
            // right, cell y toward her (the diorama faces her). Side-on first,
            // Game Boy layout: her mon near-left, the foe far-right, so neither
            // hides behind the other. Old along-the-view shapes are a last resort.
            int[][] shapes = {
                new int[] { 6, 3, 4, 0, 1, 2 },
                new int[] { 4, 2, 3, 0, 0, 1 },
                new int[] { 4, 1, 3, 0, 0, 0 },
                new int[] { 3, 6, 1, 1, 1, 4 },
                new int[] { 1, 4, 0, 0, 0, 3 } };
            foreach (bool needClear in new bool[] { true, false })
            foreach (int[] s in shapes)
            {
                int sw = s[0];
                int sh = s[1];
                int bestX = -1;
                int bestY = -1;
                float bestD = float.MaxValue;
                for (int y = 0; y + sh <= H; y++)
                {
                    for (int x = 0; x + sw <= W; x++)
                    {
                        bool ok = true;
                        for (int cy = y; cy < y + sh && ok; cy++)
                        {
                            for (int cx = x; cx < x + sw && ok; cx++)
                            {
                                if (!ArenaOpen(cx, cy))
                                    ok = false;
                            }
                        }
                        if (!ok)
                            continue;
                        float dx = x + sw / 2f - (fx + 0.5f);
                        float dy = y + sh / 2f - (fy + 0.5f);
                        float d = dx * dx + dy * dy;
                        // Grass-free only counts near Red: a wild battle is in
                        // grass, and a clear patch at the far map edge is worse.
                        if (needClear && (d > ArenaNearCells * ArenaNearCells ||
                                          !ArenaGrassFree(x, y, sw, sh)))
                            continue;
                        if (d < bestD)
                        {
                            bestD = d;
                            bestX = x;
                            bestY = y;
                        }
                    }
                }
                if (bestX >= 0)
                {
                    _arenaX = bestX;
                    _arenaY = bestY;
                    _arenaW = sw;
                    _arenaH = sh;
                    enemySpot = CellLocal(bestX + s[2], bestY + s[3]);
                    playerSpot = CellLocal(bestX + s[4], bestY + s[5]);
                    return true;
                }
            }
            return false;
        }

        bool ArenaGrassFree(int x, int y, int sw, int sh)
        {
            if (_map == null || _arenaBlk == null || _arenaBst == null || _arenaGrass < 0)
                return true;
            for (int cy = y; cy < y + sh; cy++)
            {
                for (int cx = x; cx < x + sw; cx++)
                {
                    int b = _arenaBlk[(cy / 2) * _map.w + cx / 2];
                    for (int ty = 0; ty < 2; ty++)
                    {
                        for (int tx = 0; tx < 2; tx++)
                        {
                            if (_arenaBst[b * 16 + ((cy % 2) * 2 + ty) * 4 + (cx % 2) * 2 + tx] == _arenaGrass)
                                return false;
                        }
                    }
                }
            }
            return true;
        }

        bool ArenaOpen(int cx, int cy)
        {
            if (_map == null || _arenaBlk == null || _arenaBst == null || _arenaWalk == null)
                return false;
            if (cx < 0 || cy < 0 || cx >= _map.w * 2 || cy >= _map.h * 2)
                return false;
            int b = _arenaBlk[(cy / 2) * _map.w + cx / 2];
            int bl = _arenaBst[b * 16 + ((cy % 2) * 2 + 1) * 4 + (cx % 2) * 2];
            return _arenaWalk.Contains(bl);
        }

        Mesh BuildSolidsMesh(MapEntry map, TilesetEntry ts, byte[] blk, byte[] bst,
            HashSet<int> walk, Texture2D atlas)
        {
            var shore = new HashSet<int>(MapData.ShoreTiles);
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            Vector2 o = MapOrigin(map);
            float aw = atlas.width;
            float ah = atlas.height;
            bool[,] solidCell = new bool[map.w * 2, map.h * 2];
            for (int gy = 0; gy < map.h; gy++)
            {
                for (int gx = 0; gx < map.w; gx++)
                {
                    int gb = blk[gy * map.w + gx];
                    for (int gcy = 0; gcy < 2; gcy++)
                    {
                        for (int gcx = 0; gcx < 2; gcx++)
                        {
                            int gbl = bst[gb * 16 + (gcy * 2 + 1) * 4 + gcx * 2];
                            bool gw = ts.water && (gbl == MapData.WaterTile || shore.Contains(gbl));
                            solidCell[gx * 2 + gcx, gy * 2 + gcy] = !gw && !walk.Contains(gbl);
                        }
                    }
                }
            }
            float lipH = 0.05f * BaseBlock;
            // Outdoor towns: houses become real buildings (upright front
            // wall + sloped roof); everything else solid is a low obstacle.
            bool[,] tileSolid = null;
            bool[,] inBuilding = null;
            if (ts.name == "OVERWORLD")
            {
                tileSolid = SolidTiles(map, ts, blk, bst, walk, shore);
                inBuilding = BuildBuildings(map, blk, bst, tileSolid, o, aw, ah, verts, uvs, colors, tris);
            }
            for (int by = 0; by < map.h; by++)
            {
                for (int bx = 0; bx < map.w; bx++)
                {
                    int b = blk[by * map.w + bx];
                    if (IsTreeBlock(ts, b) && _quality != 2)
                        continue; // stacked sprites in the trees mesh
                    for (int ccy = 0; ccy < 2; ccy++)
                    {
                        for (int ccx = 0; ccx < 2; ccx++)
                        {
                            int bl = bst[b * 16 + (ccy * 2 + 1) * 4 + ccx * 2];
                            bool waterCell = ts.water &&
                                (bl == MapData.WaterTile || shore.Contains(bl));
                            if (waterCell || walk.Contains(bl))
                                continue;
                            for (int ty = 0; ty < 2; ty++)
                            {
                                for (int tx = 0; tx < 2; tx++)
                                {
                                    int tile = bst[b * 16 + (ccy * 2 + ty) * 4 + ccx * 2 + tx];
                                    if (walk.Contains(tile))
                                        continue;
                                    int gtx = bx * 4 + ccx * 2 + tx;
                                    int gty = by * 4 + ccy * 2 + ty;
                                    if (inBuilding != null && inBuilding[gtx, gty])
                                        continue; // part of a building mesh
                                    int sh = SolidHeightPx(solidCell, map.w * 2, map.h * 2,
                                        bx * 2 + ccx, by * 2 + ccy);
                                    float inset = 0f;
                                    if (tileSolid != null)
                                    {
                                        // Outdoor non-building solids (fences, posts,
                                        // signs, rocks): low, and lone posts thin --
                                        // they were 10-20px towers.
                                        sh = LowObstaclePx;
                                        if (LoneTile(tileSolid, gtx, gty))
                                            inset = TileSize * 0.25f;
                                    }
                                    float cheh = sh * BaseBlock / 32f;
                                    // 3A/3B: one per-tile descriptor consult for
                                    // this box; the design keys walls per tile
                                    // through ForTile. A Fixed descriptor's
                                    // HeightBlocks replaces BOTH height sources
                                    // above: the low-obstacle override (3A's
                                    // wire) and the SolidHeightPx cell height --
                                    // the cell's four boxes are emitted per tile
                                    // in this loop, so each box takes its own
                                    // tile's height (review decision, Dec 5;
                                    // CHANGELOG-3A 3.3 left the choice open).
                                    // Contextual (the default) and switch-off
                                    // leave cheh bit-for-bit the original value.
                                    TileDescriptor prof = null;
                                    if (_useTileProfile)
                                    {
                                        prof = TileProfile.ForTile(ts.id, tile);
                                        if (prof != null && prof.HeightMode == HeightMode.Fixed)
                                        {
                                            // Blocks -> px via the file's own
                                            // WorldPixelLocal, then the same px ->
                                            // world conversion as the line above.
                                            float fixedPx = prof.HeightBlocks * BaseBlock / WorldPixelLocal;
                                            cheh = fixedPx * BaseBlock / 32f;
                                        }
                                    }
                                    float u0, v0, u1, v1;
                                    BlockTileUv(b, (ccy * 2 + ty) * 4 + ccx * 2 + tx, aw, ah,
                                        out u0, out v0, out u1, out v1);
                                    float x0 = o.x + gtx * TileSize;
                                    float z0 = o.y + gty * TileSize;
                                    x0 = -x0 - TileSize;
                                    float bx0 = x0 + inset, bz0 = z0 + inset;
                                    float bw = TileSize - 2f * inset, bd = TileSize - 2f * inset;
                                    float by0 = 0f, by1 = cheh;
                                    bool cylinder = false;
                                    if (prof != null)
                                    {
                                        // 3B geometry; every field is neutral
                                        // by default, so an unauthored tile
                                        // reaches SolidBox with the original
                                        // arguments unchanged. ScaleXZ scales
                                        // the footprint about the tile centre,
                                        // OffsetY raises/lowers in blocks,
                                        // LayerShift offsets depth in blocks,
                                        // RotY turns the tile texture by
                                        // quarter turns.
                                        if (prof.ScaleXZ != 1f)
                                        {
                                            float cx = bx0 + bw / 2f, cz = bz0 + bd / 2f;
                                            bw *= prof.ScaleXZ;
                                            bd *= prof.ScaleXZ;
                                            bx0 = cx - bw / 2f;
                                            bz0 = cz - bd / 2f;
                                        }
                                        float oy = prof.OffsetY * BaseBlock;
                                        by0 += oy;
                                        by1 += oy;
                                        bz0 += prof.LayerShift * BaseBlock;
                                        if (prof.RotY != 0)
                                            RotateTileUv(prof.RotY, ref u0, ref v0, ref u1, ref v1);
                                        cylinder = prof.Geo == GeoKind.Cylinder;
                                    }
                                    if (cylinder)
                                        SolidCylinder(verts, uvs, colors, tris, bx0, bz0, bw, bd,
                                            by0, by1, u0, v0, u1, v1);
                                    else
                                        SolidBox(verts, uvs, colors, tris, bx0, bz0, bw, bd,
                                            by0, by1, u0, v0, u1, v1);
                                }
                            }
                        }
                    }
                    if (ts.water)
                    {
                        for (int ty = 0; ty < 4; ty++)
                        {
                            for (int tx = 0; tx < 4; tx++)
                            {
                                int tile = bst[b * 16 + ty * 4 + tx];
                                if (!shore.Contains(tile))
                                    continue;
                                float x0 = o.x + (bx * 4 + tx) * TileSize;
                                float z0 = o.y + (by * 4 + ty) * TileSize;
                                x0 = -x0 - TileSize;
                                float lu0, lv0, lu1, lv1;
                                BlockTileUv(b, ty * 4 + tx, aw, ah, out lu0, out lv0, out lu1, out lv1);
                                SolidBox(verts, uvs, colors, tris, x0, z0, TileSize, TileSize,
                                    0f, lipH, lu0, lv0, lu1, lv1);
                            }
                        }
                    }
                }
            }
            var mesh = new Mesh();
            mesh.name = "MapSolids";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static readonly Color32 ShadeTop = new Color32(255, 255, 255, 255);
        static readonly Color32 ShadeSouth = new Color32(191, 191, 191, 255);
        static readonly Color32 ShadeSide = new Color32(179, 179, 179, 255);
        static readonly Color32 ShadeNorth = new Color32(153, 153, 153, 255);

        void SolidBox(List<Vector3> verts, List<Vector2> uvs, List<Color32> colors, List<int> tris,
            float x0, float z0, float w, float d, float y0, float y1,
            float u0, float v0, float u1, float v1)
        {
            float x1 = x0 + w;
            float z1 = z0 + d;
            float ym = (y0 + y1) / 2f;
            // Top, then four sides (bottom never seen). Each side wears
            // the tile twice, stacked, so pixels stay square at any height.
            SolidQuad(verts, uvs, colors, tris, ShadeTop, u0, v0, u1, v1,
                new Vector3(x0, y1, z1), new Vector3(x1, y1, z1),
                new Vector3(x1, y1, z0), new Vector3(x0, y1, z0));
            Color32 sideEW = ShadeSide;
            Color32 sideS = ShadeSouth;
            Color32 sideN = ShadeNorth;
            SolidQuad(verts, uvs, colors, tris, sideEW, u0, v0, u1, v1,
                new Vector3(x1, y0, z1), new Vector3(x1, y0, z0),
                new Vector3(x1, ym, z0), new Vector3(x1, ym, z1));
            SolidQuad(verts, uvs, colors, tris, sideEW, u0, v0, u1, v1,
                new Vector3(x1, ym, z1), new Vector3(x1, ym, z0),
                new Vector3(x1, y1, z0), new Vector3(x1, y1, z1));
            SolidQuad(verts, uvs, colors, tris, sideEW, u0, v0, u1, v1,
                new Vector3(x0, y0, z0), new Vector3(x0, y0, z1),
                new Vector3(x0, ym, z1), new Vector3(x0, ym, z0));
            SolidQuad(verts, uvs, colors, tris, sideEW, u0, v0, u1, v1,
                new Vector3(x0, ym, z0), new Vector3(x0, ym, z1),
                new Vector3(x0, y1, z1), new Vector3(x0, y1, z0));
            SolidQuad(verts, uvs, colors, tris, sideS, u0, v0, u1, v1,
                new Vector3(x0, y0, z1), new Vector3(x1, y0, z1),
                new Vector3(x1, ym, z1), new Vector3(x0, ym, z1));
            SolidQuad(verts, uvs, colors, tris, sideS, u0, v0, u1, v1,
                new Vector3(x0, ym, z1), new Vector3(x1, ym, z1),
                new Vector3(x1, y1, z1), new Vector3(x0, y1, z1));
            SolidQuad(verts, uvs, colors, tris, sideN, u0, v0, u1, v1,
                new Vector3(x1, y0, z0), new Vector3(x0, y0, z0),
                new Vector3(x0, ym, z0), new Vector3(x1, ym, z0));
            SolidQuad(verts, uvs, colors, tris, sideN, u0, v0, u1, v1,
                new Vector3(x1, ym, z0), new Vector3(x0, ym, z0),
                new Vector3(x0, y1, z0), new Vector3(x1, y1, z0));
        }

        // 3B: rotate a tile's uv rect by quarter turns (descriptor RotY).
        // One turn transposes the rect (the u and v ranges swap) with one
        // axis flipped, so the texture turns instead of mirroring; two
        // turns swap both ranges.
        static void RotateTileUv(int rotY, ref float u0, ref float v0, ref float u1, ref float v1)
        {
            int r = ((rotY % 4) + 4) % 4;
            for (int i = 0; i < r; i++)
            {
                float nu0 = v0, nv0 = u1, nu1 = v1, nv1 = u0;
                u0 = nu0; v0 = nv0; u1 = nu1; v1 = nv1;
            }
        }

        // 3B: vertical prism for GeoKind.Cylinder descriptors (boulders,
        // wells, posts). 12 sides; the top wears the tile's uv rect mapped
        // across the disc, the sides wear it sliced around the
        // circumference in the same two stacked bands SolidBox uses, with
        // the box builder's per-direction shades picked by each segment's
        // dominant axis.
        void SolidCylinder(List<Vector3> verts, List<Vector2> uvs, List<Color32> colors, List<int> tris,
            float x0, float z0, float w, float d, float y0, float y1,
            float u0, float v0, float u1, float v1)
        {
            const int Sides = 12;
            float cx = x0 + w / 2f, cz = z0 + d / 2f;
            float rx = w / 2f, rz = d / 2f;
            float ym = (y0 + y1) / 2f;
            // Top disc: centre + ring, uv mapped from position across the
            // rect. The fan winds (centre, next, current) so the cross
            // product of its edges points +Y like the floor quads.
            int ci = verts.Count;
            verts.Add(new Vector3(cx, y1, cz));
            uvs.Add(new Vector2((u0 + u1) / 2f, (v0 + v1) / 2f));
            colors.Add(ShadeTop);
            for (int i = 0; i <= Sides; i++)
            {
                float a = i * Mathf.PI * 2f / Sides;
                float px = cx + Mathf.Cos(a) * rx;
                float pz = cz + Mathf.Sin(a) * rz;
                verts.Add(new Vector3(px, y1, pz));
                uvs.Add(new Vector2(
                    u0 + (px - (cx - rx)) / (2f * rx) * (u1 - u0),
                    v0 + (pz - (cz - rz)) / (2f * rz) * (v1 - v0)));
                colors.Add(ShadeTop);
            }
            for (int i = 0; i < Sides; i++)
            {
                tris.Add(ci);
                tris.Add(ci + 2 + i);
                tris.Add(ci + 1 + i);
            }
            // Sides: two stacked bands per segment, like SolidBox. The uv
            // pair is passed (su1, su0) because SolidQuad assigns its u0
            // to the first corner, which is the segment's a1 end here;
            // this keeps angle a0 mapped to su0 on every face.
            for (int i = 0; i < Sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / Sides;
                float a1 = (i + 1) * Mathf.PI * 2f / Sides;
                Vector3 b0 = new Vector3(cx + Mathf.Cos(a0) * rx, y0, cz + Mathf.Sin(a0) * rz);
                Vector3 b1 = new Vector3(cx + Mathf.Cos(a1) * rx, y0, cz + Mathf.Sin(a1) * rz);
                Vector3 m0 = new Vector3(b0.x, ym, b0.z);
                Vector3 m1 = new Vector3(b1.x, ym, b1.z);
                Vector3 t0 = new Vector3(b0.x, y1, b0.z);
                Vector3 t1 = new Vector3(b1.x, y1, b1.z);
                float su0 = u0 + (u1 - u0) * i / Sides;
                float su1 = u0 + (u1 - u0) * (i + 1) / Sides;
                float am = (a0 + a1) / 2f;
                Color32 shade = Mathf.Abs(Mathf.Cos(am)) >= Mathf.Abs(Mathf.Sin(am))
                    ? ShadeSide
                    : (Mathf.Sin(am) > 0f ? ShadeSouth : ShadeNorth);
                SolidQuad(verts, uvs, colors, tris, shade, su1, v0, su0, v1, b1, b0, m0, m1);
                SolidQuad(verts, uvs, colors, tris, shade, su1, v0, su0, v1, m1, m0, t0, t1);
            }
        }

        void SolidQuad(List<Vector3> verts, List<Vector2> uvs, List<Color32> colors, List<int> tris, Color32 shade,
            float u0, float v0, float u1, float v1,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);
            uvs.Add(new Vector2(u0, v0));
            uvs.Add(new Vector2(u1, v0));
            uvs.Add(new Vector2(u1, v1));
            uvs.Add(new Vector2(u0, v1));
            colors.Add(shade);
            colors.Add(shade);
            colors.Add(shade);
            colors.Add(shade);
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }

        // ---------- outdoor buildings ----------

        const int LowObstaclePx = 7;          // fences, posts, signs (px of 32/block)
        const int BuildingMinW = 4;           // tiles
        const int BuildingMinH = 4;
        const float BuildingMinFill = 0.7f;
        const int BuildingMaxW = 32;
        const int BuildingMaxH = 24;
        const int WallRows = 2;               // bottom tile rows = the front wall
        const float RoofRiseFrac = 0.35f;     // roof rise / building depth

        /// <summary>Per 8px tile: solid (rendered as a box) by the same rules as the solids loop.</summary>
        bool[,] SolidTiles(MapEntry map, TilesetEntry ts, byte[] blk, byte[] bst,
            HashSet<int> walk, HashSet<int> shore)
        {
            int W = map.w * 4, H = map.h * 4;
            var t = new bool[W, H];
            for (int ty = 0; ty < H; ty++)
            {
                for (int tx = 0; tx < W; tx++)
                {
                    int b = blk[(ty / 4) * map.w + tx / 4];
                    if (IsTreeBlock(ts, b) && _quality != 2)
                        continue;
                    int ccx = (tx % 4) / 2, ccy = (ty % 4) / 2;
                    int bl = bst[b * 16 + (ccy * 2 + 1) * 4 + ccx * 2];
                    bool waterCell = ts.water && (bl == MapData.WaterTile || shore.Contains(bl));
                    if (waterCell || walk.Contains(bl))
                        continue;
                    int tile = bst[b * 16 + (ty % 4) * 4 + (tx % 4)];
                    if (walk.Contains(tile))
                        continue;
                    t[tx, ty] = true;
                }
            }
            return t;
        }

        static bool LoneTile(bool[,] t, int x, int y)
        {
            int W = t.GetLength(0), H = t.GetLength(1);
            bool n = y > 0 && t[x, y - 1], s = y < H - 1 && t[x, y + 1];
            bool w = x > 0 && t[x - 1, y], e = x < W - 1 && t[x + 1, y];
            return !n && !s && !w && !e;
        }

        /// <summary>
        /// Houses: a large, filled clump of solid tiles. Each column's bottom
        /// WallRows tiles stand up as the front wall (door/windows, facing
        /// her), the rows above become a roof sloping up toward the back,
        /// with side and back walls closing the shape. Returns the tiles it
        /// took over so the box loop skips them.
        /// </summary>
        bool[,] BuildBuildings(MapEntry map, byte[] blk, byte[] bst, bool[,] solid, Vector2 o,
            float aw, float ah, List<Vector3> verts, List<Vector2> uvs, List<Color32> colors, List<int> tris)
        {
            int W = solid.GetLength(0), H = solid.GetLength(1);
            var taken = new bool[W, H];
            var seen = new bool[W, H];
            var stack = new Stack<Vector2Int>();
            var cells = new List<Vector2Int>();
            int count = 0;
            for (int sy = 0; sy < H; sy++)
            {
                for (int sx = 0; sx < W; sx++)
                {
                    if (!solid[sx, sy] || seen[sx, sy])
                        continue;
                    cells.Clear();
                    seen[sx, sy] = true;
                    stack.Push(new Vector2Int(sx, sy));
                    int minX = sx, maxX = sx, minY = sy, maxY = sy;
                    while (stack.Count > 0)
                    {
                        Vector2Int p = stack.Pop();
                        cells.Add(p);
                        minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                        minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = p.x + (k == 0 ? 1 : k == 1 ? -1 : 0);
                            int ny = p.y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                            if (nx < 0 || ny < 0 || nx >= W || ny >= H || seen[nx, ny] || !solid[nx, ny])
                                continue;
                            seen[nx, ny] = true;
                            stack.Push(new Vector2Int(nx, ny));
                        }
                    }
                    int bw = maxX - minX + 1, bh = maxY - minY + 1;
                    if (bw < BuildingMinW || bh < BuildingMinH || bw > BuildingMaxW || bh > BuildingMaxH ||
                        cells.Count < BuildingMinFill * bw * bh)
                        continue;
                    var inComp = new bool[bw, bh];
                    foreach (Vector2Int c in cells)
                        inComp[c.x - minX, c.y - minY] = true;
                    for (int cx = 0; cx < bw; cx++)
                    {
                        int top = -1, bottom = -1;
                        for (int cy = 0; cy < bh; cy++)
                        {
                            if (!inComp[cx, cy])
                                continue;
                            if (top < 0)
                                top = cy;
                            bottom = cy;
                        }
                        if (top < 0)
                            continue;
                        int tx = minX + cx;
                        bool westOpen = cx == 0 || !ColumnMatches(inComp, cx - 1, top, bottom);
                        bool eastOpen = cx == bw - 1 || !ColumnMatches(inComp, cx + 1, top, bottom);
                        BuildingColumn(map, blk, bst, o, aw, ah, tx, minY + top, minY + bottom,
                            westOpen, eastOpen, verts, uvs, colors, tris);
                        for (int cy = top; cy <= bottom; cy++)
                            taken[tx, minY + cy] = true;
                    }
                    count++;
                }
            }
            if (count > 0)
                Debug.Log($"[MapMode] {count} building(s) on {map.name}");
            return taken;
        }

        static bool ColumnMatches(bool[,] inComp, int cx, int top, int bottom)
        {
            int bh = inComp.GetLength(1);
            int t = -1, b = -1;
            for (int cy = 0; cy < bh; cy++)
            {
                if (!inComp[cx, cy])
                    continue;
                if (t < 0)
                    t = cy;
                b = cy;
            }
            return t == top && b == bottom;
        }

        void TileUvAt(MapEntry map, byte[] blk, int tx, int ty, float aw, float ah,
            out float u0, out float v0, out float u1, out float v1)
        {
            int b = blk[(ty / 4) * map.w + tx / 4];
            BlockTileUv(b, (ty % 4) * 4 + (tx % 4), aw, ah, out u0, out v0, out u1, out v1);
        }

        void BuildingColumn(MapEntry map, byte[] blk, byte[] bst, Vector2 o, float aw, float ah,
            int tx, int top, int bottom, bool westOpen, bool eastOpen,
            List<Vector3> verts, List<Vector2> uvs, List<Color32> colors, List<int> tris)
        {
            float T = TileSize;
            int rows = bottom - top + 1;
            int k = rows >= 4 ? WallRows : 1;
            int wallTop = bottom - k + 1;
            float wallH = k * T;
            float zF = o.y + (bottom + 1) * T; // front edge (toward her)
            float zB = o.y + top * T;          // back edge
            float rise = (zF - zB) * RoofRiseFrac;
            float x0 = -(o.x + tx * T) - T;    // mirrored like the floor
            float x1 = x0 + T;
            float u0, v0, u1, v1;

            // Front wall: the bottom rows standing upright, top row on top.
            for (int i = 0; i < k; i++)
            {
                int r = wallTop + i;
                float yt = wallH - i * T, yb = yt - T;
                TileUvAt(map, blk, tx, r, aw, ah, out u0, out v0, out u1, out v1);
                BQuad(verts, uvs, colors, tris, ShadeTop,
                    new Vector3(x0, yb, zF), new Vector3(x1, yb, zF), new Vector3(x1, yt, zF), new Vector3(x0, yt, zF),
                    new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
            }

            // Roof: the remaining rows, sloping up from the wall top to the back.
            int L = wallTop - top;
            if (L > 0)
            {
                for (int j = 0; j < L; j++)
                {
                    int r = top + j;
                    float fa = (float)j / L, fb = (float)(j + 1) / L; // 0 = back
                    float za = zB + fa * (zF - zB), zb = zB + fb * (zF - zB);
                    float ya = wallH + rise * (1f - fa), yb = wallH + rise * (1f - fb);
                    TileUvAt(map, blk, tx, r, aw, ah, out u0, out v0, out u1, out v1);
                    BQuad(verts, uvs, colors, tris, ShadeTop,
                        new Vector3(x0, ya, za), new Vector3(x1, ya, za), new Vector3(x1, yb, zb), new Vector3(x0, yb, zb),
                        new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), new Vector2(u0, v0));
                }
            }
            else
            {
                rise = 0f;
                TileUvAt(map, blk, tx, wallTop, aw, ah, out u0, out v0, out u1, out v1);
                BQuad(verts, uvs, colors, tris, ShadeTop,
                    new Vector3(x0, wallH, zB), new Vector3(x1, wallH, zB), new Vector3(x1, wallH, zF), new Vector3(x0, wallH, zF),
                    new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), new Vector2(u0, v0));
            }

            // Side and back walls: flat wall colour (one texel of the upper wall tile).
            TileUvAt(map, blk, tx, wallTop, aw, ah, out u0, out v0, out u1, out v1);
            float uc = (u0 + u1) * 0.5f, vc = v0 + (v1 - v0) * 0.3f;
            Vector2 flat = new Vector2(uc, vc);
            float yBack = wallH + rise;
            if (westOpen)
                BQuad(verts, uvs, colors, tris, ShadeSide,
                    new Vector3(x1, 0f, zF), new Vector3(x1, 0f, zB), new Vector3(x1, yBack, zB), new Vector3(x1, wallH, zF),
                    flat, flat, flat, flat);
            if (eastOpen)
                BQuad(verts, uvs, colors, tris, ShadeSide,
                    new Vector3(x0, 0f, zF), new Vector3(x0, 0f, zB), new Vector3(x0, yBack, zB), new Vector3(x0, wallH, zF),
                    flat, flat, flat, flat);
            BQuad(verts, uvs, colors, tris, ShadeNorth,
                new Vector3(x0, 0f, zB), new Vector3(x1, 0f, zB), new Vector3(x1, yBack, zB), new Vector3(x0, yBack, zB),
                flat, flat, flat, flat);
        }

        /// <summary>Double-sided quad (the map shader culls back faces).</summary>
        static void BQuad(List<Vector3> verts, List<Vector2> uvs, List<Color32> colors, List<int> tris,
            Color32 shade, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            int i = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            uvs.Add(ua); uvs.Add(ub); uvs.Add(uc); uvs.Add(ud);
            colors.Add(shade); colors.Add(shade); colors.Add(shade); colors.Add(shade);
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
            tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
        }

        static int SolidHeightPx(bool[,] solidCell, int w, int h, int cx, int cy)
        {
            bool n = cy > 0 && solidCell[cx, cy - 1];
            bool s = cy < h - 1 && solidCell[cx, cy + 1];
            bool wSide = cx > 0 && solidCell[cx - 1, cy];
            bool e = cx < w - 1 && solidCell[cx + 1, cy];
            if (!n && !s && !wSide && !e)
                return 10;
            if (!n)
                return 20;
            return 16;
        }

        static void BlockTileUv(int b, int i, float aw, float ah,
            out float u0, out float v0, out float u1, out float v1)
        {
            float x = ((b % 32) * 4 + i % 4) * 8f;
            float y = ((b / 32) * 4 + i / 4) * 8f;
            u0 = x / aw;
            u1 = (x + 8f) / aw;
            v1 = 1f - y / ah;
            v0 = 1f - (y + 8f) / ah;
        }

        void BuildFrame(MapEntry map)
        {
            foreach (Transform child in _frame.transform)
                Object.Destroy(child.transform.gameObject);
            float w = map.w * BaseBlock;
            float h = map.h * BaseBlock;
            float ft = 0.02f;
            float fh = 0.02f;
            var mat = new Material(Shader.Find("Standard"));
            mat.color = new Color(0.10f, 0.12f, 0.35f);
            mat.SetFloat("_Glossiness", 0.3f);
            FrameBar(new Vector3(0f, fh / 2f, -h / 2f - ft / 2f),
                new Vector3(w + ft * 2f, fh, ft), mat);
            FrameBar(new Vector3(0f, fh / 2f, h / 2f + ft / 2f),
                new Vector3(w + ft * 2f, fh, ft), mat);
            FrameBar(new Vector3(-w / 2f - ft / 2f, fh / 2f, 0f),
                new Vector3(ft, fh, h), mat);
            FrameBar(new Vector3(w / 2f + ft / 2f, fh / 2f, 0f),
                new Vector3(ft, fh, h), mat);
            _grabCollider.size = new Vector3(w + 0.3f, 0.4f, h + 0.3f);
            _grabCollider.center = new Vector3(0f, 0.15f, 0f);
            _fadeQuad.transform.localPosition = new Vector3(0f, 0.30f, 0f);
            _fadeQuad.transform.localScale = new Vector3(w, h, 1f);
            _nameLabel.transform.localPosition = new Vector3(0f, 0.22f, h / 2f + 0.18f);
            _scaleLabel.transform.localPosition = new Vector3(0f, 0.12f, h / 2f + 0.18f);
            _northLabel.transform.localPosition = new Vector3(0f, 0.15f, -h / 2f - 0.15f);
        }

        void FrameBar(Vector3 pos, Vector3 size, Material mat)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = "MapFrame";
            bar.transform.SetParent(_frame.transform, false);
            bar.transform.localPosition = pos;
            bar.transform.localScale = size;
            bar.layer = InteractableLayer;
            Destroy(bar.GetComponent<Collider>());
            bar.GetComponent<MeshRenderer>().material = mat;
        }

        void AutoFit()
        {
            float roomW = 3f;
            float roomD = 3f;
            TryRoomRect(out roomW, out roomD);
            float mapW = _map.w * BaseBlock;
            float mapH = _map.h * BaseBlock;
            float s = Mathf.Min(1f, (roomW - 0.4f) / mapW, (roomD - 0.4f) / mapH);
            s = Mathf.Clamp(s, MinScale, MaxScale);
            _root.transform.localScale = Vector3.one * s;
            transform.position = new Vector3(transform.position.x,
                _heightY - GroundSlabBlocks * BaseBlock * s, transform.position.z);
        }

        void TryRoomRect(out float w, out float d)
        {
            w = 3f;
            d = 3f;
            _xrSubs.Clear();
            SubsystemManager.GetSubsystems(_xrSubs);
            foreach (var s in _xrSubs)
            {
                if (s == null || !s.running)
                    continue;
                _bounds.Clear();
                try
                {
                    if (!s.TryGetBoundaryPoints(_bounds) || _bounds.Count < 3)
                        continue;
                }
                catch
                {
                    continue;
                }
                float minX = float.MaxValue;
                float maxX = float.MinValue;
                float minZ = float.MaxValue;
                float maxZ = float.MinValue;
                foreach (Vector3 p in _bounds)
                {
                    if (p.x < minX)
                        minX = p.x;
                    if (p.x > maxX)
                        maxX = p.x;
                    if (p.z < minZ)
                        minZ = p.z;
                    if (p.z > maxZ)
                        maxZ = p.z;
                }
                if (maxX > minX && maxZ > minZ)
                {
                    w = maxX - minX;
                    d = maxZ - minZ;
                    return;
                }
            }
        }

        void UpdateScaleLabel()
        {
            float s = _root.transform.localScale.x;
            bool off = Mathf.Abs(s - 1f) > 0.02f;
            _scaleLabel.gameObject.SetActive(off && PokemonYellowMR.MR.AppSettings.Debug);
            if (off)
                _scaleLabel.text = $"{s:0.00}\u00d7";
        }


        CachedMap GetOrBuild(int mapId, MapEntry map, TilesetEntry ts, int mapPalId)
        {
            string key = mapId + "_" + _quality + "_" + mapPalId;
            CachedMap hit;
            if (_cache.TryGetValue(key, out hit))
                return hit;
            byte[] blk = MapData.Decode(map.blocks);
            byte[] bst = MapData.Decode(ts.blocks);
            byte[] px = MapData.Decode(ts.pixels);
            var walk = new HashSet<int>(ts.coll);
            Color32[] palWater = GradeForDiorama(MapData.CgbColors(MapData.ZonePalCerulean()), false);
            Color32[] palGrass = GradeForDiorama(GrassPalette(), false);
            Color32[] palFlower = GradeForDiorama(FlowerPalette(), false);
            Color32[] palColl = GradeForDiorama(!ts.water ? MapData.PaletteColors(mapPalId)
                : ts.name == "OVERWORLD" ? MapData.CgbColors(MapData.ZonePalPewter())
                : MapData.CgbColors(mapPalId), !ts.water);
            Color32[] palGround = GradeForDiorama(!ts.water ? MapData.PaletteColors(mapPalId)
                : ts.name == "OVERWORLD" ? TanGroundPalette()
                : MapData.CgbColors(mapPalId), !ts.water);
            palGround = TintBlankGround(palGround);
            var flowerBlocks = new HashSet<int>();
            if (ts.water && ts.name == "OVERWORLD")
            {
                int nblocksF = bst.Length / 16;
                for (int fb = 0; fb < nblocksF; fb++)
                {
                    int c44 = 0;
                    for (int i = 0; i < 16; i++)
                    {
                        if (bst[fb * 16 + i] == 44)
                            c44++;
                    }
                    if (c44 >= 10)
                        flowerBlocks.Add(fb);
                }
            }
            var shoreCells = new HashSet<int>(MapData.ShoreTiles);
            var waterBlocks = new HashSet<int>();
            if (ts.water)
            {
                int nblocksW = bst.Length / 16;
                for (int wb = 0; wb < nblocksW; wb++)
                {
                    for (int i = 0; i < 16; i++)
                    {
                        if (bst[wb * 16 + i] == MapData.WaterTile)
                        {
                            waterBlocks.Add(wb);
                            break;
                        }
                    }
                }
            }
            Texture2D atlas = MapData.BuildAtlas(ts, bst, (b, t) =>
            {
                if (ts.water && waterBlocks.Contains(b) &&
                    (t == MapData.WaterTile || shoreCells.Contains(t)))
                    return palWater;
                if (ts.water && t == ts.grass)
                    return palGrass;
                if (flowerBlocks.Contains(b))
                    return palFlower;
                if (ts.name == "OVERWORLD" && MeadowBlocks.Contains(b))
                    return palGrass;
                if (ts.water && ts.name == "OVERWORLD" && ts.grass >= 0 &&
                    MapData.TreeBlocks.Contains(b) && b != 60 && b != 61)
                    return palGrass;
                if (!ts.water)
                    return palGround;
                if (!walk.Contains(t))
                    return palColl;
                return palGround;
            });
            var entry = new CachedMap
            {
                floor = BuildFloorMesh(map, ts, blk, bst, atlas),
                atlas = atlas,
            };
            entry.solids = BuildSolidsMesh(map, ts, blk, bst, walk, atlas);
            entry.blobs = BuildBlobsMesh(map, blk, bst, walk);
            Texture2D tuftTex;
            entry.grass = BuildGrassMesh(map, ts, blk, bst, walk, px, palGrass, out tuftTex);
            entry.tuftTex = tuftTex;
            entry.trees = BuildTreesMesh(map, ts, blk, bst, atlas);
            _cache[key] = entry;
            _cacheOrder.Enqueue(key);
            while (_cacheOrder.Count > CacheMax)
            {
                string old = _cacheOrder.Dequeue();
                CachedMap e;
                if (_cache.TryGetValue(old, out e))
                {
                    _cache.Remove(old);
                    Destroy(e.floor);
                    Destroy(e.solids);
                    Destroy(e.blobs);
                    Destroy(e.atlas);
                    Destroy(e.grass);
                    Destroy(e.tuftTex);
                    Destroy(e.trees);
                }
            }
            return entry;
        }

        public void SetQuality(int q)
        {
            q = Mathf.Clamp(q, 0, 2);
            PokemonYellowMR.MR.AppSettings.Voxel = q;
            _quality = q;
            ClearCache();
            _suggestedDrop = false;
            _slowT = 0f;
            if (_map != null)
                Build(_mapId);
            Debug.Log($"[MapMode] voxel quality={q}");
        }

        void ClearCache()
        {
            foreach (var kv in _cache)
            {
                Destroy(kv.Value.floor);
                Destroy(kv.Value.solids);
                Destroy(kv.Value.blobs);
                Destroy(kv.Value.atlas);
                Destroy(kv.Value.grass);
                Destroy(kv.Value.tuftTex);
                Destroy(kv.Value.trees);
            }
            _cache.Clear();
            _cacheOrder.Clear();
        }

        void Watchdog()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f)
                return;
            float fps = 1f / dt;
            _fpsEma = _fpsEma <= 0f ? fps : Mathf.Lerp(_fpsEma, fps, 0.05f);
            if (_fpsEma < 55f)
                _slowT += dt;
            else
                _slowT = 0f;
            if (_slowT < 5f || _suggestedDrop)
                return;
            _suggestedDrop = true;
            var messages = Object.FindObjectOfType<PokemonYellowMR.UI.MessagePanel>();
            if (messages != null)
                messages.Show("Map is heavy — try VOXEL MEDIUM in the pause menu.", false, false);
            Debug.LogWarning($"[MapMode] slow frames ({_fpsEma:0}fps), suggested lower voxel detail");
        }

        float GroundTopY()
        {
            return (_quality == 0 ? GroundSlabBlocks * BaseBlock : 0f) + 0.002f;
        }

        static bool IsTreeBlock(TilesetEntry ts, int b)
        {
            return ts != null && ts.grass >= 0 && MapData.TreeBlocks.Contains(b) &&
                !(ts.name == "OVERWORLD" && (b == 60 || b == 61));
        }

        static void FloorQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            float x0, float z0, float w, float d, float y,
            float u0, float v0, float u1, float v1)
        {
            int i = verts.Count;
            verts.Add(new Vector3(x0, y, z0));
            verts.Add(new Vector3(x0 + w, y, z0));
            verts.Add(new Vector3(x0 + w, y, z0 + d));
            verts.Add(new Vector3(x0, y, z0 + d));
            uvs.Add(new Vector2(u0, v1));
            uvs.Add(new Vector2(u1, v1));
            uvs.Add(new Vector2(u1, v0));
            uvs.Add(new Vector2(u0, v0));
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 1);
            tris.Add(i);
            tris.Add(i + 3);
            tris.Add(i + 2);
        }

        static void FloorBox(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            float x0, float z0, float w, float d, float yTop,
            float u0, float v0, float u1, float v1)
        {
            float x1 = x0 + w;
            float z1 = z0 + d;
            FloorQuad(verts, uvs, tris, x0, z0, w, d, yTop, u0, v0, u1, v1);
            SideQuad(verts, uvs, tris,
                new Vector3(x1, 0f, z1), new Vector3(x1, 0f, z0),
                new Vector3(x1, yTop, z0), new Vector3(x1, yTop, z1),
                u0, v0, u1, v1);
            SideQuad(verts, uvs, tris,
                new Vector3(x0, 0f, z0), new Vector3(x0, 0f, z1),
                new Vector3(x0, yTop, z1), new Vector3(x0, yTop, z0),
                u0, v0, u1, v1);
            SideQuad(verts, uvs, tris,
                new Vector3(x0, 0f, z1), new Vector3(x1, 0f, z1),
                new Vector3(x1, yTop, z1), new Vector3(x0, yTop, z1),
                u0, v0, u1, v1);
            SideQuad(verts, uvs, tris,
                new Vector3(x1, 0f, z0), new Vector3(x0, 0f, z0),
                new Vector3(x0, yTop, z0), new Vector3(x1, yTop, z0),
                u0, v0, u1, v1);
        }

        static void SideQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            float u0, float v0, float u1, float v1)
        {
            int i = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);
            uvs.Add(new Vector2(u0, v0));
            uvs.Add(new Vector2(u1, v0));
            uvs.Add(new Vector2(u1, v1));
            uvs.Add(new Vector2(u0, v1));
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }

        void TreeStack(List<Vector3> verts, List<Vector2> uvs, List<Color32> colors,
            List<int> tris, float x0, float z0, float t,
            float u0, float v0, float u1, float v1, int layers,
            int tilesetId, int blockId)
        {
            float baseY = GroundTopY();
            float h = TreeHeightBlocks * BaseBlock;
            if (_useTileProfile)
            {
                TileDescriptor d = TileProfile.For(tilesetId, blockId);
                if (d != null && d.Geo == GeoKind.StackedSprite)
                    h = d.HeightBlocks * BaseBlock;
            }
            for (int l = 0; l < layers; l++)
            {
                float y = baseY + (l + 0.5f) / layers * h;
                float vt = v1 - (v1 - v0) * l / layers;
                float vb = v1 - (v1 - v0) * (l + 1) / layers;
                int vi = verts.Count;
                verts.Add(new Vector3(x0, y, z0));
                verts.Add(new Vector3(x0 + t, y, z0));
                verts.Add(new Vector3(x0 + t, y, z0 + t));
                verts.Add(new Vector3(x0, y, z0 + t));
                uvs.Add(new Vector2(u0, vt));
                uvs.Add(new Vector2(u1, vt));
                uvs.Add(new Vector2(u1, vb));
                uvs.Add(new Vector2(u0, vb));
                colors.Add(new Color32(255, 255, 255, 255));
                colors.Add(new Color32(255, 255, 255, 255));
                colors.Add(new Color32(255, 255, 255, 255));
                colors.Add(new Color32(255, 255, 255, 255));
                tris.Add(vi);
                tris.Add(vi + 2);
                tris.Add(vi + 1);
                tris.Add(vi);
                tris.Add(vi + 3);
                tris.Add(vi + 2);
            }
        }

        Mesh BuildTreesMesh(MapEntry map, TilesetEntry ts, byte[] blk, byte[] bst, Texture2D atlas)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            float t = TileSize;
            Vector2 o = MapOrigin(map);
            float aw = atlas.width;
            float ah = atlas.height;
            for (int by = 0; by < map.h; by++)
            {
                for (int bx = 0; bx < map.w; bx++)
                {
                    int b = blk[by * map.w + bx];
                    if (!IsTreeBlock(ts, b))
                        continue;
                    int layers = _quality == 0 ? 8 : _quality == 1 ? 4 : 0;
                    if (layers <= 0)
                        continue;
                    for (int ty = 0; ty < 4; ty++)
                    {
                        for (int tx = 0; tx < 4; tx++)
                        {
                            float u0, v0, u1, v1;
                            BlockTileUv(b, ty * 4 + tx, aw, ah, out u0, out v0, out u1, out v1);
                            float x0 = o.x + (bx * 4 + tx) * t;
                            float z0 = o.y + (by * 4 + ty) * t;
                            x0 = -x0 - t;
                            TreeStack(verts, uvs, colors, tris, x0, z0, t, u0, v0, u1, v1, layers,
                                ts.id, b);
                        }
                    }
                }
            }
            var mesh = new Mesh();
            mesh.name = "MapTrees";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        Mesh BuildBlobsMesh(MapEntry map, byte[] blk, byte[] bst, HashSet<int> walk)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            if (_quality == 0)
            {
                Vector2 o = MapOrigin(map);
                float y = GroundSlabBlocks * BaseBlock + 0.002f;
                for (int by = 0; by < map.h; by++)
                {
                    for (int bx = 0; bx < map.w; bx++)
                    {
                        int b = blk[by * map.w + bx];
                        bool solid = false;
                        for (int i = 0; i < 16; i++)
                        {
                            if (!walk.Contains(bst[b * 16 + i]))
                            {
                                solid = true;
                                break;
                            }
                        }
                        if (!solid)
                            continue;
                        // Mirror X like BuildFloorMesh (-x - width): unmirrored,
                        // each shadow landed on the opposite side of the map,
                        // over open paths instead of under its block.
                        float x0 = -(o.x + (bx + 1) * BaseBlock) - 0.03f;
                        float z0 = o.y + by * BaseBlock - 0.03f;
                        float s = BaseBlock + 0.06f;
                        int vi = verts.Count;
                        verts.Add(new Vector3(x0, y, z0));
                        verts.Add(new Vector3(x0 + s, y, z0));
                        verts.Add(new Vector3(x0 + s, y, z0 + s));
                        verts.Add(new Vector3(x0, y, z0 + s));
                        uvs.Add(new Vector2(0f, 1f));
                        uvs.Add(new Vector2(1f, 1f));
                        uvs.Add(new Vector2(1f, 0f));
                        uvs.Add(new Vector2(0f, 0f));
                        tris.Add(vi);
                        tris.Add(vi + 2);
                        tris.Add(vi + 1);
                        tris.Add(vi);
                        tris.Add(vi + 3);
                        tris.Add(vi + 2);
                    }
                }
            }
            var mesh = new Mesh();
            mesh.name = "MapBlobs";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        Texture2D NpcTexture(int spriteId)
        {
            Texture2D tex;
            if (_npcTexCache.TryGetValue(spriteId, out tex))
                return tex;
            SpriteEntry se = MapData.GetSprite(spriteId);
            if (se == null || se.w <= 0)
                return null;
            tex = SpriteTexture(MapData.Decode(se.px), se.w, se.h, NpcRamp);
            _npcTexCache[spriteId] = tex;
            return tex;
        }

        Texture2D MonTexture(int species, bool back)
        {
            int key = species * 2 + (back ? 1 : 0);
            Texture2D tex;
            if (_monTexCache.TryGetValue(key, out tex))
                return tex;
            MonEntry mon = MapData.GetMon(species);
            if (mon == null)
                return null;
            MonPic pic = back ? mon.back : mon.front;
            if (pic == null || pic.w <= 0)
                return null;
            byte[] shades = MapData.Decode(pic.px);
            Color32[] pal4 = MapData.CgbColors(mon.pal);
            bool[] paper = PaperMask(shades, pic.w, pic.h, back);
            tex = new Texture2D(pic.w, pic.h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            for (int y = 0; y < pic.h; y++)
            {
                for (int x = 0; x < pic.w; x++)
                {
                    int sh = shades[y * pic.w + x] & 3;
                    Color32 c;
                    if (sh != 0)
                        c = pal4[sh];
                    else if (paper[y * pic.w + x])
                        c = new Color32(pal4[0].r, pal4[0].g, pal4[0].b, 255);
                    else
                        c = new Color32(0, 0, 0, 0);
                    tex.SetPixel(x, pic.h - 1 - y, c);
                }
            }
            tex.Apply(false);
            _monTexCache[key] = tex;
            return tex;
        }

        static bool[] PaperMask(byte[] shades, int w, int h, bool sealBottom)
        {
            var paper = new bool[w * h];
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if ((shades[y * w + x] & 3) == 0)
                        continue;
                    if (x < minX)
                        minX = x;
                    if (x > maxX)
                        maxX = x;
                    if (y < minY)
                        minY = y;
                    if (y > maxY)
                        maxY = y;
                }
            }
            if (maxX < minX)
                return paper;
            var reached = new bool[w * h];
            var queue = new Queue<int>();
            System.Action<int, int> seed = (x, y) =>
            {
                if (x < minX || x > maxX || y < minY || y > maxY)
                    return;
                if ((shades[y * w + x] & 3) != 0 || reached[y * w + x])
                    return;
                reached[y * w + x] = true;
                queue.Enqueue(y * w + x);
            };
            for (int x = minX; x <= maxX; x++)
                seed(x, minY);
            for (int y = minY; y <= maxY; y++)
            {
                seed(minX, y);
                seed(maxX, y);
            }
            if (!sealBottom)
            {
                int rx = minX;
                while (rx <= maxX)
                {
                    if ((shades[maxY * w + rx] & 3) != 0)
                    {
                        rx++;
                        continue;
                    }
                    int run = rx;
                    while (run <= maxX && (shades[maxY * w + run] & 3) == 0)
                        run++;
                    if (run - rx > 6)
                    {
                        for (int x = rx; x < run; x++)
                            seed(x, maxY);
                    }
                    rx = run;
                }
            }
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % w;
                int y = i / w;
                seed(x + 1, y);
                seed(x - 1, y);
                seed(x, y + 1);
                seed(x, y - 1);
            }
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if ((shades[y * w + x] & 3) == 0 && !reached[y * w + x])
                        paper[y * w + x] = true;
                }
            }
            return paper;
        }

        Texture2D RedTexture()
        {
            if (_redTex != null)
                return _redTex;
            string[] rows = RedSprite.Rows;
            int w = RedSprite.Width;
            int h = RedSprite.Height;
            var shades = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    char c = rows[y][x];
                    shades[y * w + x] = c == '.' ? (byte)0 : c == 'W' ? (byte)1 : c == 'R' ? (byte)2 : (byte)3;
                }
            }
            _redTex = SpriteTexture(shades, w, h, new Color32[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(245, 240, 225, 255),
                new Color32(215, 40, 45, 255),
                new Color32(20, 20, 25, 255),
            });
            return _redTex;
        }

        // ---------- per-frame ----------

        void Update()
        {
            if (!IsActive || _bridge == null || PinchInput.I == null)
                return;
            if (_map == null && _bridge.Current.readable)
            {
                int m = _bridge.Current.map;
                if (MapData.GetMap(m) != null)
                    Build(m);
            }
            UpdateRed();
            UpdateNpcs();
            UpdateBattle();
            UpdateTextPanel();
            HandleHand(PinchInput.I.Left, _leftHold);
            HandleHand(PinchInput.I.Right, _rightHold);
            UpdateResize();
            UpdateFade();
            FaceLabels();
            Watchdog();
        }

        // ---------- diorama layers ----------

        static float FacingYaw(int facing)
        {
            int dx = 0;
            int dz = 1;
            if (facing == MapBridge.FaceUp)
            {
                dz = -1;
            }
            else if (facing == MapBridge.FaceLeft)
            {
                dx = -1;
                dz = 0;
            }
            else if (facing == MapBridge.FaceRight)
            {
                dx = 1;
                dz = 0;
            }
            return Mathf.Atan2(-dx, dz) * Mathf.Rad2Deg;
        }

        void UpdateNpcs()
        {
            var s = _bridge.Current;
            bool show = s.readable && _map != null && s.map == _mapId &&
                        !_battleOn && _fadePhase != 0f;
            for (int i = 0; i < _npcFigs.Length; i++)
            {
                GameObject fig = _npcFigs[i];
                if (fig == null)
                    continue;
                bool on = show && i < s.npcCount && s.npcs != null && s.npcs[i].active;
                fig.SetActive(on);
                if (!on)
                {
                    _npcSeen[i] = false;
                    continue;
                }
                Vector3 target = CellLocalNpc(s.npcs[i].x, s.npcs[i].y);
                if (!_npcSeen[i])
                {
                    fig.transform.localPosition = target;
                    _npcSeen[i] = true;
                }
                else
                {
                    float k = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);
                    fig.transform.localPosition =
                        Vector3.Lerp(fig.transform.localPosition, target, k);
                }
                if (Camera.main != null)
                    FaceToward(fig.transform, Camera.main.transform.position);
            }
        }

        void HandleBattleStart(bool wild)
        {
            _battleOn = true;
            // Arena: the map gives way to a stadium (terrain hides, stadium
            // grows in its place). Fighters stand on the stadium.
            BuildStadium();
            SetMapTerrainVisible(false);
            _winnerSide = -1;
            _endT = 0f;
            var b = _bridge != null ? _bridge.Current.battle : new MapBridge.BattleState();
            _prevPlayerMove = b.playerMove;
            _prevEnemyMove = b.enemyMove;
            _prevPlayerHp = b.playerHp;
            _prevEnemyHp = b.enemyHp;
            _lastBattle = b;
            _playerBuiltSpecies = -1;
            _enemyBuiltSpecies = -1;
            _lungeT[0] = 0f;
            _lungeT[1] = 0f;
            if (_red != null)
                _red.SetActive(false);
            Debug.Log("[MapMode] battle stage up");
        }

        void HandleBattleEnd()
        {
            _battleOn = false;
            // Winner stays briefly; loser leaves at once.
            if (_lastBattle.enemyMax > 0 && _lastBattle.enemyHp == 0)
                _winnerSide = 0;
            else if (_lastBattle.playerMax > 0 && _lastBattle.playerHp == 0)
                _winnerSide = 1;
            else
                _winnerSide = -1;
            if (_winnerSide == 0)
                SetFighterVisible(1, false);
            else if (_winnerSide == 1)
                SetFighterVisible(0, false);
            else
                TeardownBattle();
            if (_winnerSide >= 0)
                _endT = 2.0f;
            // Red returns with the map, in TeardownBattle (after the winner's
            // linger), not over the stadium.
            Debug.Log("[MapMode] battle stage down");
        }

        void SetArenaClip(bool on)
        {
            if (on && _arenaX < 0)
                return;
            Vector3 a = CellLocal(_arenaX - 2, _arenaY - 2);
            Vector3 b = CellLocal(_arenaX + _arenaW + 2, _arenaY + _arenaH + 2);
            var rect = new Vector4(Mathf.Min(a.x, b.x), Mathf.Min(a.z, b.z),
                Mathf.Max(a.x, b.x), Mathf.Max(a.z, b.z));
            foreach (MeshFilter f in new MeshFilter[] { _solidFilter, _grassFilter, _treeFilter })
            {
                if (f == null)
                    continue;
                var mr = f.GetComponent<MeshRenderer>();
                if (mr == null || mr.material == null)
                    continue;
                mr.material.SetFloat("_ArenaOn", on ? 1f : 0f);
                if (on)
                    mr.material.SetVector("_ArenaRect", rect);
            }
        }

        // ---------- arena (stadium) ----------

        GameObject _stadium;
        float _stadiumR;          // field radius, root-local
        float _stadiumTop;        // field surface Y, root-local
        float _stadiumGrowT = 1f; // 0..1 grow-in progress
        float _battlePx = BattlePixelLocal; // fighter m/px, root-local

        // The stadium belongs to the floor map: sized from the map's own
        // footprint and parented under its scale root, so it grows and
        // shrinks with the map (two-hand resize included).
        const float StadiumFill = 0.9f;        // field diameter / map's shorter side
        const float StadiumHeightFrac = 0.06f; // raised base / field diameter
        const float MonHeightFrac = 0.375f;    // 56px front sprite / field diameter
        const float StadiumGrowSeconds = 0.35f;

        /// <summary>HP bar / lunge scale relative to the old map-battle size.</summary>
        float BattleUiScale => _battlePx / BattlePixelLocal;

        float RootScale => _root != null ? Mathf.Max(1e-3f, _root.transform.localScale.x) : 1f;

        void BuildStadium()
        {
            if (_stadium != null)
                Destroy(_stadium);
            float s = RootScale;
            float shortSide = _map != null ? Mathf.Min(_map.w, _map.h) * BaseBlock : 1f;
            float dia = shortSide * StadiumFill; // root-local
            _stadiumR = dia * 0.5f;
            float h = dia * StadiumHeightFrac;
            float g = GroundTopY();
            _stadiumTop = g + h;
            _battlePx = dia * MonHeightFrac / 56f;

            _stadium = new GameObject("Stadium");
            _stadium.transform.SetParent(_root.transform, false);
            float R = _stadiumR;
            // Tiered stands: hollow rings rising outward around the field.
            // (Solid cylinders here capped the whole stadium: the tallest,
            // outermost one hid the field like a lid.)
            Ring("StandsInner", R * 1.00f, R * 1.10f, g, g + h * 1.35f, new Color(0.88f, 0.86f, 0.78f));
            Ring("StandsSeats", R * 1.10f, R * 1.22f, g, g + h * 1.8f, new Color(0.70f, 0.18f, 0.20f));
            Ring("StandsOuter", R * 1.22f, R * 1.32f, g, g + h * 2.3f, new Color(0.20f, 0.22f, 0.30f));
            // Field.
            Disc("Field", R, g, _stadiumTop, new Color(0.42f, 0.72f, 0.34f));
            // Centre line (left-right, between the two sides) and circle.
            float lineY = _stadiumTop + dia * 0.002f;
            var line = GameObject.CreatePrimitive(PrimitiveType.Cube);
            line.name = "CentreLine";
            Destroy(line.GetComponent<Collider>());
            line.transform.SetParent(_stadium.transform, false);
            line.transform.localPosition = new Vector3(0f, lineY, 0f);
            line.transform.localScale = new Vector3(R * 1.9f, dia * 0.002f, R * 0.03f);
            line.GetComponent<MeshRenderer>().material = Flat(new Color(0.96f, 0.96f, 0.92f));
            Disc("CircleRing", R * 0.20f, _stadiumTop, lineY + dia * 0.001f, new Color(0.96f, 0.96f, 0.92f));
            Disc("CircleIn", R * 0.17f, _stadiumTop, lineY + dia * 0.002f, new Color(0.42f, 0.72f, 0.34f));

            _stadiumGrowT = 0f;
            _stadium.transform.localScale = new Vector3(0.01f, 1f, 0.01f);
            Debug.Log($"[MapMode] stadium up: field {dia * s:0.00}m now (map-relative), mon 56px = {_battlePx * 56f * s:0.00}m");
        }

        GameObject Disc(string name, float radius, float y0, float y1, Color c)
        {
            var d = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            d.name = name;
            Destroy(d.GetComponent<Collider>());
            d.transform.SetParent(_stadium.transform, false);
            float hh = Mathf.Max(1e-4f, (y1 - y0) * 0.5f);
            d.transform.localPosition = new Vector3(0f, y0 + hh, 0f);
            d.transform.localScale = new Vector3(radius * 2f, hh, radius * 2f); // cylinder is 2 tall
            d.GetComponent<MeshRenderer>().material = Flat(c);
            return d;
        }

        /// <summary>Hollow ring (annulus) from y0 to y1: top, outer and inner walls.</summary>
        GameObject Ring(string name, float rIn, float rOut, float y0, float y1, Color c)
        {
            const int N = 64;
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < N; i++)
            {
                float a0 = i * Mathf.PI * 2f / N;
                float a1 = (i + 1) * Mathf.PI * 2f / N;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                // top
                RingQuad(v, t, d0 * rIn + Vector3.up * y1, d1 * rIn + Vector3.up * y1,
                    d1 * rOut + Vector3.up * y1, d0 * rOut + Vector3.up * y1);
                // outer wall (faces out)
                RingQuad(v, t, d0 * rOut + Vector3.up * y1, d1 * rOut + Vector3.up * y1,
                    d1 * rOut + Vector3.up * y0, d0 * rOut + Vector3.up * y0);
                // inner wall (faces the field)
                RingQuad(v, t, d1 * rIn + Vector3.up * y1, d0 * rIn + Vector3.up * y1,
                    d0 * rIn + Vector3.up * y0, d1 * rIn + Vector3.up * y0);
            }
            var mesh = new Mesh();
            mesh.name = name;
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(_stadium.transform, false);
            go.AddComponent<MeshFilter>().mesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var m = Flat(c);
            mr.material = m;
            return go;
        }

        static void RingQuad(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            // double-sided: winding order doesn't matter from any angle
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2);
        }

        static Material Flat(Color c)
        {
            var m = new Material(Shader.Find("Unlit/Color"));
            m.color = c;
            return m;
        }

        /// <summary>Hers near-left, the foe far-right (local -x = her right, +z = toward her).</summary>
        void StadiumSpots(out Vector3 player, out Vector3 enemy)
        {
            float R = _stadiumR;
            player = new Vector3(R * 0.42f, _stadiumTop, R * 0.30f);
            enemy = new Vector3(-R * 0.42f, _stadiumTop, -R * 0.30f);
        }

        void UpdateStadiumGrow()
        {
            if (_stadium == null || _stadiumGrowT >= 1f)
                return;
            _stadiumGrowT = Mathf.Min(1f, _stadiumGrowT + Time.unscaledDeltaTime / StadiumGrowSeconds);
            float e = 1f - (1f - _stadiumGrowT) * (1f - _stadiumGrowT); // ease out
            float k = Mathf.Max(0.01f, e);
            _stadium.transform.localScale = new Vector3(k, 1f, k);
        }

        /// <summary>Map terrain (ground, walls, trees, grass, shadows, border) off during a battle.</summary>
        void SetMapTerrainVisible(bool on)
        {
            foreach (MeshFilter f in new MeshFilter[] { _floorFilter, _solidFilter, _blobFilter, _grassFilter, _treeFilter })
            {
                if (f == null)
                    continue;
                var r = f.GetComponent<MeshRenderer>();
                if (r != null)
                    r.enabled = on;
            }
            if (_frame != null)
                _frame.SetActive(on);
        }

        void TeardownBattle()
        {
            SetArenaClip(false);
            if (_stadium != null)
                Destroy(_stadium);
            _stadium = null;
            SetMapTerrainVisible(true);
            _arenaX = -1;
            _battleOn = false;
            _endT = 0f;
            _winnerSide = -1;
            if (_playerFig != null)
                Destroy(_playerFig);
            if (_enemyFig != null)
                Destroy(_enemyFig);
            _playerFig = null;
            _enemyFig = null;
            _playerIsStandIn = false;
            _playerBuiltSpecies = -1;
            _enemyBuiltSpecies = -1;
            if (_playerBar != null)
                Destroy(_playerBar);
            if (_enemyBar != null)
                Destroy(_enemyBar);
            _playerBar = null;
            _enemyBar = null;
            _playerBarFg = null;
            _enemyBarFg = null;
            if (_red != null && IsActive)
                _red.SetActive(true);
        }

        void SetFighterVisible(int side, bool visible)
        {
            GameObject fig = side == 0 ? _playerFig : _enemyFig;
            GameObject bar = side == 0 ? _playerBar : _enemyBar;
            if (fig != null)
                fig.SetActive(visible);
            if (bar != null)
                bar.SetActive(visible);
        }

        void UpdateBattle()
        {
            UpdateStadiumGrow();
            if (!_battleOn)
            {
                if (_endT > 0f)
                {
                    _endT -= Time.unscaledDeltaTime;
                    if (_endT <= 0f)
                        TeardownBattle();
                }
                return;
            }
            var s = _bridge.Current;
            if (!s.readable || _map == null)
                return;
            var b = s.battle;
            _lastBattle = b;
            EnsureFighter(0, b.playerSpecies, true);
            EnsureFighter(1, b.enemySpecies, false);
            if (b.playerMove != _prevPlayerMove && b.playerMove != 0)
            {
                StartLunge(0);
                StartFlash(0);
            }
            if (b.enemyMove != _prevEnemyMove && b.enemyMove != 0)
            {
                StartLunge(1);
                StartFlash(1);
            }
            if (_prevEnemyHp >= 0 && b.enemyHp < _prevEnemyHp)
            {
                StartLunge(0);
                StartFlash(1);
            }
            if (_prevPlayerHp >= 0 && b.playerHp < _prevPlayerHp)
            {
                StartLunge(1);
                StartFlash(0);
            }
            _prevPlayerMove = b.playerMove;
            _prevEnemyMove = b.enemyMove;
            _prevPlayerHp = b.playerHp;
            _prevEnemyHp = b.enemyHp;
            UpdateHpBar(0, b.playerHp, b.playerMax);
            UpdateHpBar(1, b.enemyHp, b.enemyMax);
            UpdateLunges();
            // Voxel fighters turn (yaw only) to face her, like NPCs, so the
            // foe is never seen edge-on. The companion stand-in is an empty
            // anchor; PikachuCompanion turns the real Pikachu to the foe.
            Camera head = Camera.main;
            if (head != null)
            {
                if (_enemyFig != null)
                    FaceToward(_enemyFig.transform, head.transform.position);
                if (_playerFig != null && !_playerIsStandIn)
                    FaceToward(_playerFig.transform, head.transform.position);
            }
        }

        void EnsureFighter(int side, int species, bool back)
        {
            int built = side == 0 ? _playerBuiltSpecies : _enemyBuiltSpecies;
            if (species == built)
                return;
            if (species <= 0 || MapData.GetMon(species) == null)
                return;
            GameObject old = side == 0 ? _playerFig : _enemyFig;
            if (old != null)
                Destroy(old);
            // Her Pikachu with the companion out: no second Pikachu, the
            // companion stands in (one Pikachu, the one that follows her).
            bool standIn = side == 0 && CompanionOut && SpeciesName(species) == "PIKACHU";
            GameObject fig = standIn ? BuildStandIn(species) : BuildMonFigure(species, back);
            if (side == 0)
                _playerIsStandIn = standIn && fig != null;
            if (side == 0)
            {
                _playerFig = fig;
                _playerBuiltSpecies = species;
            }
            else
            {
                _enemyFig = fig;
                _enemyBuiltSpecies = species;
            }
            if (fig == null)
                return;
            fig.transform.SetParent(_root.transform, false);
            Vector3 enemySpot;
            Vector3 playerSpot;
            if (_stadium != null)
            {
                StadiumSpots(out playerSpot, out enemySpot);
            }
            else if (!FindArena(out enemySpot, out playerSpot))
            {
                // Side-on around Red: local -x is her right, +z toward her.
                Vector3 anchor = _redTarget;
                playerSpot = anchor + new Vector3(BaseBlock * 0.5f, 0f, BaseBlock * 0.4f);
                enemySpot = anchor + new Vector3(-BaseBlock * 0.5f, 0f, -BaseBlock * 0.4f);
            }
            fig.transform.localPosition = side == 0 ? playerSpot : enemySpot;
            BuildHpBar(side, fig);
        }

        /// <summary>Empty player-side anchor sized like the back sprite.</summary>
        GameObject BuildStandIn(int species)
        {
            MonEntry mon = MapData.GetMon(species);
            MonPic pic = mon != null ? mon.back : null;
            _standInHeight = pic != null && pic.h > 0 ? pic.h * _battlePx : 0.2f;
            return new GameObject("PlayerMon(Companion)");
        }

        GameObject BuildMonFigure(int species, bool back)
        {
            MonEntry mon = MapData.GetMon(species);
            if (mon == null)
                return null;
            MonPic pic = back ? mon.back : mon.front;
            if (pic == null || pic.w <= 0)
                return null;
            byte[] shades = MapData.Decode(pic.px);
            float voxM = _battlePx;
            Mesh mesh = MonVoxel.BuildMesh(shades,
                PaperMask(shades, pic.w, pic.h, back), pic.w, pic.h,
                MapData.CgbColors(mon.pal), voxM);
            if (mesh == null)
                return null;
            var root = new GameObject(back ? "PlayerMon" : "EnemyMon");
            var art = new GameObject("Art");
            art.transform.SetParent(root.transform, false);
            var filter = art.AddComponent<MeshFilter>();
            filter.mesh = mesh;
            var renderer = art.AddComponent<MeshRenderer>();
            // Custom/VoxelVC: the mesh carries the mon's palette as vertex
            // colors, which Standard ignores (white voxel blobs).
            renderer.material = new Material(Shader.Find("Custom/VoxelVC"));
            float wM = pic.w * voxM;
            var blob = GameObject.CreatePrimitive(PrimitiveType.Quad);
            blob.name = "Blob";
            blob.transform.SetParent(root.transform, false);
            blob.transform.localPosition = new Vector3(0f, 0.004f, 0f);
            blob.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            blob.transform.localScale = new Vector3(wM * 0.9f, wM * 0.9f, 1f);
            Destroy(blob.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Custom/TintTransparent"));
            bm.mainTexture = BlobTexture();
            bm.color = new Color(0f, 0f, 0f, 0.38f);
            blob.GetComponent<MeshRenderer>().material = bm;
            return root;
        }

        void BuildHpBar(int side, GameObject fig)
        {
            GameObject bar = new GameObject(side == 0 ? "PlayerHp" : "EnemyHp");
            bar.transform.SetParent(_root.transform, false);
            bar.transform.localScale = Vector3.one * BattleUiScale;
            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "HpBg";
            bg.transform.SetParent(bar.transform, false);
            bg.transform.localScale = new Vector3(0.18f, 0.026f, 1f);
            Destroy(bg.GetComponent<Collider>());
            var bm = new Material(Shader.Find("Unlit/Color"));
            bm.color = new Color(0.05f, 0.05f, 0.08f);
            bg.GetComponent<MeshRenderer>().material = bm;
            var fg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fg.name = "HpFg";
            fg.transform.SetParent(bar.transform, false);
            fg.transform.localPosition = new Vector3(0f, 0f, -0.001f);
            Destroy(fg.GetComponent<Collider>());
            var fm = new Material(Shader.Find("Unlit/Color"));
            fm.color = new Color(0.2f, 0.8f, 0.2f);
            fg.GetComponent<MeshRenderer>().material = fm;
            if (side == 0)
            {
                if (_playerBar != null)
                    Destroy(_playerBar);
                _playerBar = bar;
                _playerBarFg = fg.GetComponent<MeshRenderer>();
            }
            else
            {
                if (_enemyBar != null)
                    Destroy(_enemyBar);
                _enemyBar = bar;
                _enemyBarFg = fg.GetComponent<MeshRenderer>();
            }
        }

        void UpdateHpBar(int side, int hp, int max)
        {
            GameObject bar = side == 0 ? _playerBar : _enemyBar;
            GameObject fig = side == 0 ? _playerFig : _enemyFig;
            MeshRenderer fg = side == 0 ? _playerBarFg : _enemyBarFg;
            if (bar == null || fig == null || fg == null)
                return;
            float pct = max > 0 ? Mathf.Clamp01((float)hp / max) : 0f;
            float figH = side == 0 && _playerIsStandIn ? _standInHeight : FigureBounds(fig).size.y;
            bar.transform.localPosition = fig.transform.localPosition +
                                          new Vector3(0f, figH + 0.05f * BattleUiScale, 0f);
            Camera head = Camera.main;
            if (head != null)
                FaceToward(bar.transform, head.transform.position);
            fg.transform.localScale = new Vector3(Mathf.Max(0.001f, 0.165f * pct), 0.016f, 1f);
            fg.transform.localPosition = new Vector3(-0.0825f * (1f - pct), 0f, -0.001f);
            fg.material.color = pct > 0.5f ? new Color(0.2f, 0.8f, 0.2f)
                : pct > 0.2f ? new Color(0.95f, 0.85f, 0.2f) : new Color(0.9f, 0.2f, 0.2f);
        }

        static Bounds FigureBounds(GameObject fig)
        {
            var filter = fig.GetComponentInChildren<MeshFilter>();
            if (filter != null && filter.mesh != null)
                return filter.mesh.bounds;
            return new Bounds(Vector3.zero, new Vector3(0.3f, 0.4f, 0.1f));
        }

        void StartFlash(int side)
        {
            _flashT[side] = 0.3f;
        }

        void StartLunge(int side)
        {
            GameObject me = side == 0 ? _playerFig : _enemyFig;
            GameObject foe = side == 0 ? _enemyFig : _playerFig;
            if (me == null || foe == null)
                return;
            _lungeBase[side] = me.transform.localPosition;
            Vector3 d = foe.transform.localPosition - me.transform.localPosition;
            d.y = 0f;
            _lungeDir[side] = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            _lungeT[side] = 0.3f;
        }

        void UpdateLunges()
        {
            for (int side = 0; side < 2; side++)
            {
                if (_lungeT[side] <= 0f)
                    continue;
                _lungeT[side] -= Time.unscaledDeltaTime;
                GameObject me = side == 0 ? _playerFig : _enemyFig;
                if (me == null)
                {
                    _lungeT[side] = 0f;
                    continue;
                }
                if (_lungeT[side] <= 0f)
                {
                    me.transform.localPosition = _lungeBase[side];
                    continue;
                }
                float phase = 1f - _lungeT[side] / 0.3f;
                me.transform.localPosition = _lungeBase[side] +
                    _lungeDir[side] * (0.12f * BattleUiScale * Mathf.Sin(phase * Mathf.PI));
            }
            for (int side = 0; side < 2; side++)
            {
                if (_flashT[side] <= 0f)
                    continue;
                _flashT[side] -= Time.unscaledDeltaTime;
                GameObject me = side == 0 ? _playerFig : _enemyFig;
                if (me == null)
                {
                    _flashT[side] = 0f;
                    continue;
                }
                var art = me.transform.Find("Art");
                if (art == null)
                    continue;
                var mr = art.GetComponent<MeshRenderer>();
                if (mr == null || mr.material == null)
                    continue;
                float k = _flashT[side] > 0f
                    ? Mathf.Sin((1f - _flashT[side] / 0.3f) * Mathf.PI) : 0f;
                mr.material.color = new Color(1f + k, 1f + k, 1f + k, 1f);
            }
        }

        void UpdateTextPanel()
        {
            var s = _bridge.Current;
            bool show = s.readable && s.textActive && s.textLines != null;
            string text = "";
            if (show)
            {
                var sb = new System.Text.StringBuilder();
                foreach (string line in s.textLines)
                {
                    if (string.IsNullOrEmpty(line))
                        continue;
                    if (sb.Length > 0)
                        sb.Append('\n');
                    sb.Append(line);
                }
                text = sb.ToString();
                show = text.Length > 0;
            }
            if (!show || _map == null)
            {
                _textPanel.SetActive(false);
                return;
            }
            if (_textShown != text)
            {
                _textShown = text;
                RebuildBubbleText(s, text);
            }
            Vector3 anchor = _red.transform.localPosition;
            int speaker = FindSpeaker(s);
            if (speaker >= 0 && speaker < _npcFigs.Length && _npcFigs[speaker] != null)
                anchor = _npcFigs[speaker].transform.localPosition;
            else if (s.battle.active)
                anchor = BattleBubbleAnchor(text);
            Vector3 off = anchor - _red.transform.localPosition;
            off.y = 0f;
            if (s.battle.active && off.sqrMagnitude < 1e-4f)
                off = new Vector3(0.3f, 0f, -0.3f);
            else if (off.sqrMagnitude < 1e-4f)
                off = new Vector3(0.3f, 0f, 0.3f);
            else
                off = off.normalized * 0.30f;
            // In a stadium battle the fighters are bigger: lift and scale the
            // bubble with them (BattleUiScale is 1 for the old map battle).
            bool stadium = s.battle.active && _stadium != null;
            float ui = stadium ? BattleUiScale : 1f;
            _textPanel.transform.localScale = Vector3.one * ui;
            if (stadium)
            {
                // Straight above the Pokemon that is acting, clear of its HP
                // bar. (Offsetting away from Red's hidden map spot pushed the
                // bubble off the stadium's edge.)
                float monH = _battlePx * 56f;
                _textPanel.transform.localPosition = anchor + new Vector3(0f, monH + 0.30f * ui, 0f);
            }
            else
            {
                _textPanel.transform.localPosition = anchor + off * ui + new Vector3(0f, 0.38f * ui, 0f);
            }
            _textPanel.SetActive(true);
            Camera head = Camera.main;
            if (head != null)
                FaceToward(_textPanel.transform, head.transform.position);
        }

        void RebuildBubbleText(MapBridge.Snapshot s, string text)
        {
            if (_textFilter == null)
                return;
            byte[] glyphs = MapData.FontPixels();
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float cellW = 0.021f;
            float glyph = 0.019f;
            float lineH = 0.030f;
            float padX = 0.05f;
            float padY = 0.045f;
            int cols = 0;
            int rows = 0;
            bool stopped = false;
            var lines = new List<byte[]>();
            if (s.textBytes != null && s.textLines != null && glyphs != null)
            {
                for (int r = 0; r < 4 && !stopped; r++)
                {
                    if (r >= s.textLines.Length || string.IsNullOrEmpty(s.textLines[r]))
                        continue;
                    var row = new List<byte>();
                    for (int c = 0; c < 18; c++)
                    {
                        byte b = s.textBytes[r * 18 + c];
                        if (b == 0x50)
                        {
                            stopped = true;
                            break;
                        }
                        if (b == 0x4C)
                            continue;
                        row.Add(b);
                    }
                    while (row.Count > 0 && (row[row.Count - 1] == 0x00 || row[row.Count - 1] == 0x7F))
                        row.RemoveAt(row.Count - 1);
                    if (row.Count > 0)
                    {
                        lines.Add(row.ToArray());
                        if (row.Count > cols)
                            cols = row.Count;
                    }
                }
                rows = lines.Count;
            }
            if (cols < 1)
                cols = 1;
            if (rows < 1)
                rows = 1;
            float w = cols * cellW + padX * 2f;
            float h = rows * lineH + padY * 2f;
            _textBorder.transform.localScale = new Vector3(w + 0.03f, h + 0.03f, 1f);
            _textBg.transform.localScale = new Vector3(w, h, 1f);
            float x0 = -w / 2f + padX;
            float yTop = h / 2f - padY;
            float pxm = glyph / 8f;
            for (int r = 0; r < lines.Count; r++)
            {
                byte[] row = lines[r];
                for (int c = 0; c < row.Length; c++)
                {
                    byte b = row[c];
                    if (b < 0x80)
                        continue;
                    int gi = (b - 0x80) * 64;
                    for (int py = 0; py < 8; py++)
                    {
                        for (int pxx = 0; pxx < 8; pxx++)
                        {
                            if (glyphs[gi + py * 8 + pxx] == 0)
                                continue;
                            float qx0 = x0 + c * cellW + pxx * pxm;
                            float qy1 = yTop - r * lineH - py * pxm;
                            float qx1 = qx0 + pxm;
                            float qy0 = qy1 - pxm;
                            int vi = verts.Count;
                            verts.Add(new Vector3(qx0, qy0, 0f));
                            verts.Add(new Vector3(qx1, qy0, 0f));
                            verts.Add(new Vector3(qx1, qy1, 0f));
                            verts.Add(new Vector3(qx0, qy1, 0f));
                            tris.Add(vi);
                            tris.Add(vi + 1);
                            tris.Add(vi + 2);
                            tris.Add(vi);
                            tris.Add(vi + 2);
                            tris.Add(vi + 3);
                        }
                    }
                }
            }
            var mesh = new Mesh();
            mesh.name = "BubbleText";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            if (_textFilter.mesh != null)
                Destroy(_textFilter.mesh);
            _textFilter.mesh = mesh;
            Debug.Log($"[MapMode] bubble text='{text}' lines={lines.Count} quads={tris.Count / 6}");
        }

        Vector3 CellLocal(int xHalf, int yHalf)
        {
            Vector2 o = MapOrigin(_map);
            float bx = Mathf.Clamp(xHalf / 2f + 0.25f, -0.5f, _map.w + 0.5f);
            float by = Mathf.Clamp(yHalf / 2f + 0.25f, -0.5f, _map.h + 0.5f);
            return new Vector3(-(o.x + bx * BaseBlock), GroundTopY() + 0.002f, o.y + by * BaseBlock);
        }

        Vector3 CellLocalNpc(int xHalf, int yHalf)
        {
            Vector2 o = MapOrigin(_map);
            float bx = Mathf.Clamp((xHalf - 4f) / 2f + 0.25f, -0.5f, _map.w + 0.5f);
            float by = Mathf.Clamp((yHalf - 4f) / 2f + 0.25f, -0.5f, _map.h + 0.5f);
            return new Vector3(-(o.x + bx * BaseBlock), GroundTopY() + 0.002f, o.y + by * BaseBlock);
        }

        void UpdateRed()
        {
            var s = _bridge.Current;
            if (!s.readable || _map == null || s.map != _mapId)
                return;
            if (s.x != _redX || s.y != _redY)
            {
                if (_redX >= 0)
                {
                    _trailX = _redX;
                    _trailY = _redY;
                    _hasTrail = true;
                }
                _redX = s.x;
                _redY = s.y;
                _redTarget = CellLocal(s.x, s.y);
                if (!_hasTrail)
                    _red.transform.localPosition = _redTarget;
            }
            if (_red.transform.childCount == 0 && MapData.EnsureLoaded())
            {
                var art = BuildVoxelFigure(RedTexture(), BaseBlock / 2f, 0.13f, "RedArt");
                art.transform.SetParent(_red.transform, false);
                art.transform.localPosition = Vector3.zero;
            }
            float k = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
            _red.transform.localPosition = Vector3.Lerp(_red.transform.localPosition, _redTarget, k);
            if (Camera.main != null)
                FaceToward(_red.transform, Camera.main.transform.position);
        }

        /// <summary>Where Pikachu walks: Red's previous cell on the map.</summary>
        public Vector3 TrailWorldPos()
        {
            if (_map == null)
                return transform.position;
            return _root.transform.TransformPoint(TrailLocalPos());
        }

        /// <summary>Red's previous cell, diorama-root local.</summary>
        public Vector3 TrailLocalPos()
        {
            return _hasTrail ? CellLocal(_trailX, _trailY) : _redTarget;
        }

        void HandleHand(PinchInput.HandState hand, Hold hold)
        {
            if (hand.DownThisFrame)
                OnDown(hand, hold);
            else if (hand.UpThisFrame)
            {
                if (hold.active)
                {
                    SavePlacement(); // let go of the map: remember its spot
                    PokemonYellowMR.MR.AppSettings.MapHeight = _heightY;
                }
                hold.active = false;
            }
            if (hold.active && !_resizing)
                Follow(hand, hold);
            if (!_leftHold.active && !_rightHold.active)
                _resizing = false;
        }

        void OnDown(PinchInput.HandState hand, Hold hold)
        {
            // The window decides first; a pinch it took is not the map's.
            if (hand.OwnedByOther(this))
                return;
            if (NearHit(_grabCollider, hand.PinchPoint, NearGrabR))
            {
                hand.Claim(this);
                hold.active = true;
                hold.far = false;
                hold.dist = 0f;
                hold.offset = transform.position - hand.PinchPoint;
                return;
            }
            Vector3 o, d;
            if (!hand.GetRay(out o, out d))
                return;
            RaycastHit hit;
            if (!Physics.Raycast(o, d, out hit, FarRayM, 1 << InteractableLayer))
                return;
            if (hit.collider != _grabCollider)
                return;
            hand.Claim(this);
            hold.active = true;
            hold.far = true;
            hold.dist = hit.distance;
            hold.offset = transform.position - hit.point;
        }

        void Follow(PinchInput.HandState hand, Hold hold)
        {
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
            float k = 1f - Mathf.Exp(-15f * Time.unscaledDeltaTime);
            Vector3 p = Vector3.Lerp(transform.position, target, k);
            // Aura: no thumbstick for HEIGHT -- grabbing moves the map up and
            // down too (saved on release).
            p.y = Mathf.Clamp(p.y, 0f, MaxMapHeight);
            _heightY = p.y;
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

        const float PuckScrollDegPerUnit = 1.5f; // calibrate from "[PinchInput] puck scroll" logs
        float _twistStartYaw;
        Quaternion _twistStartRot;

        static float FlatYaw(Vector3 v)
        {
            return Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
        }

        void UpdateResize()
        {
            UpdateStickHeight();
            // Aura: no thumbstick -- a puck trackpad swipe turns the held map.
            if (_leftHold.active || _rightHold.active)
            {
                Vector2 sc = PinchInput.PuckScroll();
                if (Mathf.Abs(sc.x) > 0f)
                    transform.Rotate(0f, Mathf.Clamp(-sc.x * PuckScrollDegPerUnit, -10f, 10f), 0f, Space.World);
            }
            bool both = _leftHold.active && _rightHold.active;
            if (both && !_resizing)
            {
                float d = Vector3.Distance(PinchInput.I.Left.PinchPoint,
                    PinchInput.I.Right.PinchPoint);
                if (d > 0.05f)
                {
                    _resizing = true;
                    _resizeStartDist = d;
                    _resizeStartScale = _root.transform.localScale.x;
                    _twistStartYaw = FlatYaw(PinchInput.I.Right.PinchPoint - PinchInput.I.Left.PinchPoint);
                    _twistStartRot = transform.rotation;
                }
            }
            if (!_resizing)
                return;
            float dist = Vector3.Distance(PinchInput.I.Left.PinchPoint,
                PinchInput.I.Right.PinchPoint);
            if (dist <= 0.05f || _resizeStartDist <= 0.05f)
                return;
            float s = Mathf.Clamp(
                _resizeStartScale * dist / _resizeStartDist, MinScale, MaxScale);
            _root.transform.localScale = Vector3.one * s;
            transform.position = new Vector3(transform.position.x,
                _heightY - GroundSlabBlocks * BaseBlock * s, transform.position.z);
            // Two-handed twist turns the map with the hands (Aura: no stick).
            float yaw = FlatYaw(PinchInput.I.Right.PinchPoint - PinchInput.I.Left.PinchPoint);
            transform.rotation = Quaternion.Euler(0f, Mathf.DeltaAngle(_twistStartYaw, yaw), 0f) * _twistStartRot;
            _userScaled = true;
            UpdateScaleLabel();
        }

        void UpdateStickHeight()
        {
            bool holding = _leftHold.active || _rightHold.active;
            Vector2 stick = Vector2.zero;
            if (holding)
            {
                var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(
                    UnityEngine.XR.XRNode.RightHand);
                Vector2 ax;
                if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis, out ax))
                    stick = ax;
            }
            if (holding && Mathf.Abs(stick.y) > 0.5f)
            {
                _stickAdjusting = true;
                SetHeight(_heightY + stick.y * 0.6f * Time.unscaledDeltaTime);
            }
            if (holding && Mathf.Abs(stick.x) > 0.5f)
                transform.Rotate(0f, -stick.x * PokemonYellowMR.MR.CartridgeWindow.StickTurnRate *
                    Time.unscaledDeltaTime * Mathf.Rad2Deg, 0f);
            if (_stickAdjusting && (!holding || Mathf.Abs(stick.y) <= 0.5f))
            {
                _stickAdjusting = false;
                PokemonYellowMR.MR.AppSettings.MapHeight = _heightY;
            }
        }

        void UpdateFade()
        {
            if (_fadePhase < 0)
                return;
            _fadeT += Time.unscaledDeltaTime;
            if (_fadePhase == 0f)
            {
                float t = Mathf.Clamp01(_fadeT / 0.18f);
                SetFade(0.85f * t);
                if (t >= 1f)
                {
                    Build(_pendingMap);
                    _fadePhase = 1f;
                    _fadeT = 0f;
                }
            }
            else
            {
                float t = Mathf.Clamp01(_fadeT / 0.35f);
                SetFade(0.85f * (1f - t));
                if (t >= 1f)
                {
                    SetFade(0f);
                    _fadeQuad.SetActive(false);
                    _fadePhase = -1f;
                }
            }
        }

        void SetFade(float a)
        {
            _fadeMat.color = new Color(0f, 0f, 0f, a);
        }

        void FaceLabels()
        {
            Camera head = Camera.main;
            if (head == null)
                return;
            FaceLabel(_nameLabel, head.transform.position);
            FaceLabel(_scaleLabel, head.transform.position);
            if (_northLabel != null)
                _northLabel.gameObject.SetActive(PokemonYellowMR.MR.AppSettings.Debug);
            FaceLabel(_northLabel, head.transform.position);
        }

        void FaceLabel(TextMesh label, Vector3 headPos)
        {
            if (label == null || !label.gameObject.activeInHierarchy)
                return;
            FaceToward(label.transform, headPos);
        }

        /// <summary>
        /// Billboard a quad/text toward the head. Factory quads and text
        /// read from their -Z side (probed), so +Z points AWAY from the
        /// viewer — same convention as the pause menu and game screen.
        /// </summary>
        static void FaceToward(Transform t, Vector3 headPos)
        {
            Vector3 d = headPos - t.position;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-4f)
                return;
            t.rotation = Quaternion.LookRotation(new Vector3(-d.x, 0f, -d.z).normalized, Vector3.up);
        }

        static bool NearHit(Collider c, Vector3 point, float r)
        {
            if (c == null || !c.enabled || !c.gameObject.activeInHierarchy)
                return false;
            return Vector3.Distance(c.ClosestPoint(point), point) <= r;
        }
    }
}
