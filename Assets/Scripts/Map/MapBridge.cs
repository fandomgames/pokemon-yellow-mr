using UnityEngine;
using PokemonYellowMR.Emulator;

namespace PokemonYellowMR.Map
{
    /// <summary>
    /// Read-only memory bridge for map mode: polls the current map id and
    /// the player's position through IEmulatorCore.ReadMemory. NEVER writes.
    /// Every address cross-checked against pokeyellow.sym + ram/wram.asm.
    /// NOTE: wXCoord/wYCoord are HALF-block units (16px steps): warp coords
    /// run to 2x the block dims, and the engine keeps wXBlockCoord = x &amp; 1.
    /// </summary>
    public class MapBridge : MonoBehaviour
    {
        public const ushort AddrMap = 0xD35D;     // wCurMap
        public const ushort AddrY = 0xD360;       // wYCoord (half-block units)
        public const ushort AddrX = 0xD361;       // wXCoord (half-block units)
        public const ushort AddrLastMap = 0xD364; // wLastMap (indoor palettes)
        public const ushort AddrTileset = 0xD366; // wCurMapTileset (x-check)
        public const ushort AddrMapH = 0xD367;    // wCurMapHeight (x-check)
        public const ushort AddrMapW = 0xD368;    // wCurMapWidth (x-check)

        // NPC sprites (home/overworld.asm InitSprites; structs in
        // constants/map_object_constants.asm). Slot 0 = player, 1..N =
        // object_events in order, 15 = follower Pikachu. wNumSprites
        // excludes the player. MAPX/MAPY share wXCoord's half-block units
        // (compared directly in engine/overworld/movement.asm).
        public const ushort AddrNumSprites = 0xD4E0;
        public const ushort AddrSSD1 = 0xC100;
        public const ushort AddrSSD2 = 0xC200;
        public const int SSDLen = 16;
        public const int MaxNpc = 14;
        public const int OffPicture = 0;
        public const int OffImageIndex = 2;  // $FF = hidden (DisableRegularSprites)
        public const int OffFacing = 9;
        public const int OffMapY = 4;
        public const int OffMapX = 5;
        // Facings (constants/sprite_data_constants.asm).
        public const int FaceDown = 0x00;
        public const int FaceUp = 0x04;
        public const int FaceLeft = 0x08;
        public const int FaceRight = 0x0C;

        // Battle state (pokeyellow.sym; wIsInBattle values from
        // engine/battle/core.asm: dec a, nz = trainer → 1 wild, 2 trainer).
        public const ushort AddrInBattle = 0xD056;
        public const ushort AddrPlayerDir = 0xD529;
        public const ushort AddrEnemySpecies = 0xCFE4;
        public const ushort AddrEnemyHP = 0xCFE5;
        public const ushort AddrEnemyMaxHP = 0xCFF3;
        public const ushort AddrPlayerSpecies = 0xD013;
        public const ushort AddrPlayerHP = 0xD014;
        public const ushort AddrPlayerMaxHP = 0xD022;
        public const ushort AddrPlayerMove = 0xCFD1;
        public const ushort AddrEnemyMove = 0xCFCB;

        // Dialog text: composed into the WRAM tilemap mirror wTileMap
        // ($C3A0, 20x18, ram/wram.asm) as it prints. Standard message box
        // spans rows 12-17; text rows are 13-16, cols 1-18 (▼ prompt at
        // 18,16 per home/text.asm). Bit 5 of wStatusFlags5 is joypad-
        // disable (constants/ram_constants.asm), NOT a dialog bit: it gates
        // reads, and decoded content must look like text, so cutscene map
        // tiles never show as garbage words.
        public const ushort AddrTileMap = 0xC3A0;
        public const int TileMapW = 20;
        public const ushort AddrStatusFlags5 = 0xD72F;
        public const int BitDisableJoypad = 5;
        public const int TextTopRow = 13;
        public const int TextRows = 4;
        public const int TextLeftCol = 1;
        public const int TextCols = 18;
        public const byte TextTerminator = 0x50; // '@'

        public struct NpcState
        {
            public bool active;
            public int x;
            public int y;
            public int facing;
            public int picture;
        }

        public struct BattleState
        {
            public bool active;
            public bool wild;
            public int playerSpecies;
            public int enemySpecies;
            public int playerHp;
            public int playerMax;
            public int enemyHp;
            public int enemyMax;
            public int playerMove;
            public int enemyMove;
        }

        public struct Snapshot
        {
            public bool readable;
            public int map;
            public int x;
            public int y;
            public int playerDir;
            public int lastMap;
            public int tileset;
            public int w;
            public int h;
            public int npcCount;
            public NpcState[] npcs;   // 14 slots; only npcCount matter
            public BattleState battle;
            public bool textActive;
            public string[] textLines; // up to 4, never stale
            public byte[] textBytes; // parallel raw tile ids
        }

        public Snapshot Current { get; private set; }

        /// <summary>Raised when a new valid map id appears.</summary>
        public event System.Action<int> OnMapChanged;

        /// <summary>Raised on battle start (wild=true for wild battles).</summary>
        public event System.Action<bool> OnBattleStart;

        /// <summary>Raised when a battle ends.</summary>
        public event System.Action OnBattleEnd;

        EmulatorRunner _runner;
        int _lastMap = -1;
        int _xcheckMap = -1;
        bool _wasReadable;
        bool _wasBattle;
        readonly NpcState[] _npcBuf = new NpcState[MaxNpc];
        // NPC seen drawn on the GB screen since entering this map: once
        // seen, an off-screen $FF means "not drawn", not "gone".
        readonly bool[] _npcSeen = new bool[MaxNpc];
        int _npcSeenMap = -1;
        readonly string[] _textBuf = new string[TextRows];
        byte[] _textRaw = new byte[TextRows * TextCols];
        int _textHash;

        public void Initialize(EmulatorRunner runner)
        {
            _runner = runner;
        }

        void Update()
        {
            Snapshot s = Read();
            Current = s;
            if (s.readable != _wasReadable)
            {
                Debug.Log($"[MapBridge] readable={s.readable}");
                _wasReadable = s.readable;
            }
            if (!s.readable)
            {
                if (_wasBattle)
                {
                    _wasBattle = false;
                    if (OnBattleEnd != null)
                        OnBattleEnd();
                }
                return;
            }
            if (s.map != _lastMap)
            {
                _lastMap = s.map;
                Debug.Log($"[MapBridge] map=${s.map:X2} x={s.x} y={s.y} last=${s.lastMap:X2}");
                if (OnMapChanged != null)
                    OnMapChanged(s.map);
            }
            if (s.map != _xcheckMap)
            {
                _xcheckMap = s.map;
                CrossCheck(s);
            }
            if (s.battle.active && !_wasBattle)
            {
                _wasBattle = true;
                Debug.Log($"[MapBridge] battle start wild={s.battle.wild} " +
                          $"vs ${s.battle.enemySpecies:X2}");
                if (OnBattleStart != null)
                    OnBattleStart(s.battle.wild);
            }
            else if (!s.battle.active && _wasBattle)
            {
                _wasBattle = false;
                Debug.Log("[MapBridge] battle end");
                if (OnBattleEnd != null)
                    OnBattleEnd();
            }
        }

        Snapshot Read()
        {
            var s = new Snapshot { npcs = _npcBuf, textLines = _textBuf, textBytes = _textRaw };
            try
            {
                if (_runner == null || _runner.Core == null || !_runner.Core.IsRunning)
                    return s;
                IEmulatorCore core = _runner.Core;
                s.map = core.ReadMemory(AddrMap);
                s.y = core.ReadMemory(AddrY);
                s.x = core.ReadMemory(AddrX);
                s.playerDir = core.ReadMemory(AddrPlayerDir);
                s.lastMap = core.ReadMemory(AddrLastMap);
                s.tileset = core.ReadMemory(AddrTileset);
                s.h = core.ReadMemory(AddrMapH);
                s.w = core.ReadMemory(AddrMapW);
                ReadNpcs(core, ref s);
                ReadBattle(core, ref s);
                ReadText(core, ref s);
                s.readable = true;
                return s;
            }
            catch (System.Exception)
            {
                return new Snapshot { npcs = _npcBuf, textLines = _textBuf, textBytes = _textRaw };
            }
        }

        void ReadNpcs(IEmulatorCore core, ref Snapshot s)
        {
            int count = core.ReadMemory(AddrNumSprites);
            if (count < 0 || count > MaxNpc)
                count = 0;
            s.npcCount = count;
            if (s.map != _npcSeenMap)
            {
                _npcSeenMap = s.map;
                System.Array.Clear(_npcSeen, 0, _npcSeen.Length);
            }
            for (int i = 0; i < MaxNpc; i++)
            {
                var n = new NpcState();
                if (i < count)
                {
                    int b1 = AddrSSD1 + (i + 1) * SSDLen;
                    int b2 = AddrSSD2 + (i + 1) * SSDLen;
                    n.picture = core.ReadMemory((ushort)(b1 + OffPicture));
                    int image = core.ReadMemory((ushort)(b1 + OffImageIndex));
                    n.facing = core.ReadMemory((ushort)(b1 + OffFacing));
                    n.y = core.ReadMemory((ushort)(b2 + OffMapY));
                    n.x = core.ReadMemory((ushort)(b2 + OffMapX));
                    // The game sets image $FF both for sprites outside the
                    // 10x9 GB screen (just not drawn) and for truly hidden
                    // objects. The diorama shows the whole map, so keep an
                    // NPC we've seen on screen at its last spot when it
                    // scrolls off; $FF while ON screen = really hidden.
                    // Screen window (pokered CheckSpriteAvailability; NPC
                    // coords carry +4): y..y+8 rows, x..x+9 columns.
                    bool onScreen = n.y >= s.y && n.y <= s.y + 8 &&
                                    n.x >= s.x && n.x <= s.x + 9;
                    if (n.picture == 0)
                        _npcSeen[i] = false;
                    else if (image != 0xFF)
                        _npcSeen[i] = true;
                    else if (onScreen)
                        _npcSeen[i] = false;
                    n.active = n.picture != 0 &&
                               (image != 0xFF || (!onScreen && _npcSeen[i]));
                }
                else
                {
                    _npcSeen[i] = false;
                }
                _npcBuf[i] = n;
            }
        }

        void ReadBattle(IEmulatorCore core, ref Snapshot s)
        {
            var b = new BattleState();
            int inBattle = core.ReadMemory(AddrInBattle);
            b.active = inBattle == 1 || inBattle == 2;
            b.wild = inBattle == 1;
            b.enemySpecies = core.ReadMemory(AddrEnemySpecies);
            b.enemyHp = ReadU16(core, AddrEnemyHP);
            b.enemyMax = ReadU16(core, AddrEnemyMaxHP);
            b.playerSpecies = core.ReadMemory(AddrPlayerSpecies);
            b.playerHp = ReadU16(core, AddrPlayerHP);
            b.playerMax = ReadU16(core, AddrPlayerMaxHP);
            b.playerMove = core.ReadMemory(AddrPlayerMove);
            b.enemyMove = core.ReadMemory(AddrEnemyMove);
            s.battle = b;
        }

        void ReadText(IEmulatorCore core, ref Snapshot s)
        {
            bool gated = false;
            try
            {
                gated = core.ReadMemory((ushort)(AddrTileMap + 12 * TileMapW + 0)) == 0x79 &&
                        core.ReadMemory((ushort)(AddrTileMap + 12 * TileMapW + 19)) == 0x7B &&
                        core.ReadMemory((ushort)(AddrTileMap + 17 * TileMapW + 0)) == 0x7D &&
                        core.ReadMemory((ushort)(AddrTileMap + 17 * TileMapW + 19)) == 0x7E;
            }
            catch
            {
                gated = false;
            }
            if (!gated)
            {
                ClearText();
                s.textActive = false;
                LogTextChange(false);
                return;
            }
            int hash = 17;
            var rows = new byte[TextRows * TextCols];
            for (int r = 0; r < TextRows; r++)
            {
                for (int c = 0; c < TextCols; c++)
                {
                    int addr = AddrTileMap + (TextTopRow + r) * TileMapW + TextLeftCol + c;
                    byte b = core.ReadMemory((ushort)addr);
                    rows[r * TextCols + c] = b;
                    hash = hash * 31 + b;
                }
            }
            if (hash == _textHash)
            {
                s.textActive = _textActive;
                return;
            }
            _textHash = hash;
            _textRaw = rows;
            DecodeText(rows);
            s.textActive = _textActive;
            LogTextChange(_textActive);
        }

        void LogTextChange(bool active)
        {
            if (active == _wasTextActive)
                return;
            _wasTextActive = active;
            if (active)
                Debug.Log("[MapBridge] text on: " + string.Join(" / ", _textBuf));
            else
                Debug.Log("[MapBridge] text off");
        }

        bool _textActive;
        bool _wasTextActive;

        void ClearText()
        {
            _textHash = 0;
            _textActive = false;
            for (int i = 0; i < _textBuf.Length; i++)
                _textBuf[i] = "";
        }

        void DecodeText(byte[] rows)
        {
            _textActive = false;
            for (int i = 0; i < _textBuf.Length; i++)
                _textBuf[i] = "";
            if (!MapData.EnsureLoaded())
                return;
            bool stopped = false;
            for (int r = 0; r < TextRows && !stopped; r++)
            {
                var line = new System.Text.StringBuilder();
                int printable = 0;
                int junk = 0;
                for (int c = 0; c < TextCols; c++)
                {
                    byte b = rows[r * TextCols + c];
                    if (b == TextTerminator)
                    {
                        stopped = true;
                        break;
                    }
                    if (b == 0x00)
                    {
                        line.Append(' ');
                        continue;
                    }
                    string ch = MapData.CharFor(b);
                    if (ch == null)
                    {
                        junk++;
                        continue;
                    }
                    if (ch.Length > 1 && ch[0] == '<' && ch[ch.Length - 1] == '>')
                        continue;
                    if (ch == " " || ch == "\u3000")
                    {
                        line.Append(' ');
                        continue;
                    }
                    if (IsPrintable(ch))
                    {
                        printable++;
                        line.Append(ch);
                    }
                    else
                    {
                        junk++;
                    }
                }
                string text = line.ToString().TrimEnd();
                if (printable >= 4 && junk == 0 && text.Length > 0)
                {
                    _textBuf[r] = text;
                    _textActive = true;
                }
            }
        }

        static bool IsPrintable(string ch)
        {
            if (ch.Length != 1)
                return true; // multi-char tokens (PK, MN) are real text
            char c = ch[0];
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                   (c >= '0' && c <= '9') || " .,!?;:'-()/é%v\"".IndexOf(c) >= 0;
        }

        static int ReadU16(IEmulatorCore core, ushort addr)
        {
            int lo = core.ReadMemory(addr);
            int hi = core.ReadMemory((ushort)(addr + 1));
            return lo | (hi << 8);
        }

        void CrossCheck(Snapshot s)
        {
            if (!MapData.EnsureLoaded())
                return;
            MapEntry baked = MapData.GetMap(s.map);
            if (baked == null)
            {
                Debug.LogWarning($"[MapBridge] live map ${s.map:X2} has no baked data");
                return;
            }
            if (baked.tileset != s.tileset || baked.w != s.w || baked.h != s.h)
            {
                Debug.LogWarning($"[MapBridge] map ${s.map:X2}: baked ts={baked.tileset} " +
                                 $"{baked.w}x{baked.h} vs live ts={s.tileset} {s.w}x{s.h}");
            }
        }
    }
}
