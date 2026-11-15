using UnityEngine;
using PokemonYellowMR.Emulator;

namespace PokemonYellowMR.Companion
{
    /// <summary>
    /// Read-only memory bridge: polls a handful of WRAM bytes through
    /// IEmulatorCore.ReadMemory and publishes Pikachu's live game state.
    /// NEVER writes to game memory. Every address below was cross-checked
    /// against the local pokeyellow clone (file + line noted per const).
    /// Unreadable values -> neutral fallback, never a wrong number as fact.
    /// </summary>
    public class PikachuBridge : MonoBehaviour
    {
        // ram/wram.asm (SECTION "Party Data", WRAM0): wPartyCount db @D162.
        public const ushort AddrPartyCount = 0xD162;
        // ram/wram.asm: wPartyMons starts D162+1+7 (count + species list).
        public const ushort AddrPartyMon1 = 0xD16A;
        // macros/ram.asm party_struct: Species +0, HP +1 (dw, LE), Level +33,
        // MaxHP +34 (dw, LE). Total 44 bytes.
        public const int OffSpecies = 0;
        public const int OffHp = 1;
        public const int OffLevel = 33;
        public const int OffMaxHp = 34;
        // constants/pokemon_constants.asm: const PIKACHU ; $54 (Yellow
        // reordered the index table vs Red/Blue, where it was $19).
        public const int SpeciesPikachu = 0x54; // = 84
        // pokeyellow.sym: wPikachuHappiness D46F, wPikachuMood D470,
        // wPikachuSpawnStateFlags D471.
        public const ushort AddrHappiness = 0xD46F;
        public const ushort AddrMood = 0xD470;
        public const ushort AddrSpawnFlags = 0xD471;
        // constants/pikachu_emotion_constants.asm: BIT_PIKACHU_SPAWN_FOLLOWING
        // is the 6th const_def entry = bit 5.
        public const int BitFollowing = 5;
        // pokeyellow.sym: wIsInBattle D056 (nonzero = in battle).
        public const ushort AddrInBattle = 0xD056;

        // Expression bands derived from engine/pikachu/pikachu_pic_animation.asm:
        // mood thresholds (40/127/128/210/255) x happiness rows
        // (50/100/130/160/200/250/255). Low mood col + low rows = angry
        // scripts; top rows = Heart/Joy/Love/2Hearts scripts.
        const int HappyBand = 160;  // >= this: bouncing happy
        const int JoyBand = 200;    // >= this: hearts
        const int LoveBand = 250;   // >= this: double hearts
        const int SadBand = 100;    // < this: sad/back-turn
        const int AngryBand = 50;   // < this (or mood <= 40): angry bolt

        public enum Expression { Neutral, Happy, Joy, Love, Sad, Angry, Worried }

        public struct Snapshot
        {
            public bool readable;     // all bytes read OK
            public bool slot1IsPikachu;
            public bool following;
            public int happiness;
            public int mood;
            public int level;
            public int hp;
            public int maxHp;
            public bool inBattle;
            public Expression expression;
        }

        public Snapshot Current { get; private set; }

        /// <summary>Raised on level-up (rising edge of slot-1 level).</summary>
        public event System.Action<int> OnLevelUp;

        EmulatorRunner _runner;
        int _lastLevel = -1;
        bool _wasReadable;
        bool _wasFollowing;
        Expression _lastExpression;

        public void Initialize(EmulatorRunner runner)
        {
            _runner = runner;
        }

        void Update()
        {
            Snapshot s = Read();
            Current = s;

            if (s.readable && s.slot1IsPikachu && _lastLevel > 0 && s.level > _lastLevel)
            {
                Debug.Log($"[PikachuBridge] LEVEL UP -> {s.level}");
                if (OnLevelUp != null)
                    OnLevelUp(s.level);
            }
            if (s.readable && s.slot1IsPikachu)
                _lastLevel = s.level;
            else if (!s.readable)
                _lastLevel = -1; // re-arm after unreadable stretches

            if (s.readable != _wasReadable)
            {
                Debug.Log($"[PikachuBridge] readable={s.readable}");
                _wasReadable = s.readable;
            }
            if (s.following != _wasFollowing)
            {
                Debug.Log($"[PikachuBridge] following={s.following}");
                _wasFollowing = s.following;
            }
            if (s.expression != _lastExpression)
            {
                Debug.Log($"[PikachuBridge] expression={s.expression} " +
                          $"(happy={s.happiness} mood={s.mood} hp={s.hp}/{s.maxHp} " +
                          $"battle={s.inBattle} lvl={s.level})");
                _lastExpression = s.expression;
            }
        }

        Snapshot Read()
        {
            var s = new Snapshot { expression = Expression.Neutral };
            try
            {
                if (_runner == null || _runner.Core == null || !_runner.Core.IsRunning)
                    return s;
                IEmulatorCore core = _runner.Core;

                int partyCount = core.ReadMemory(AddrPartyCount);
                if (partyCount < 1 || partyCount > 6)
                    return s; // no sane party (title screen, etc.)
                int species = core.ReadMemory((ushort)(AddrPartyMon1 + OffSpecies));
                if (species != SpeciesPikachu)
                {
                    s.readable = true;
                    s.slot1IsPikachu = false;
                    return s;
                }
                s.slot1IsPikachu = true;
                s.hp = ReadU16(core, (ushort)(AddrPartyMon1 + OffHp));
                s.level = core.ReadMemory((ushort)(AddrPartyMon1 + OffLevel));
                s.maxHp = ReadU16(core, (ushort)(AddrPartyMon1 + OffMaxHp));
                s.happiness = core.ReadMemory(AddrHappiness);
                s.mood = core.ReadMemory(AddrMood);
                int flags = core.ReadMemory(AddrSpawnFlags);
                s.following = (flags & (1 << BitFollowing)) != 0;
                s.inBattle = core.ReadMemory(AddrInBattle) != 0;
                s.readable = true;
                s.expression = Classify(s);
                return s;
            }
            catch (System.Exception)
            {
                // Unreadable (core busy, fallback core without memory API):
                // neutral snapshot, never a wrong number as fact.
                return new Snapshot { expression = Expression.Neutral };
            }
        }

        static int ReadU16(IEmulatorCore core, ushort addr)
        {
            int lo = core.ReadMemory(addr);
            int hi = core.ReadMemory((ushort)(addr + 1));
            return lo | (hi << 8);
        }

        static Expression Classify(Snapshot s)
        {
            // Worried is a companion-side call (the game defines no low-HP
            // face): battle + HP at/below 25%.
            if (s.inBattle && s.maxHp > 0 && s.hp <= s.maxHp / 4)
                return Expression.Worried;
            if (s.happiness >= LoveBand)
                return Expression.Love;
            if (s.happiness >= JoyBand)
                return Expression.Joy;
            if (s.happiness >= HappyBand)
                return Expression.Happy;
            if (s.happiness < AngryBand || s.mood <= 40)
                return Expression.Angry;
            if (s.happiness < SadBand)
                return Expression.Sad;
            return Expression.Neutral;
        }
    }
}
