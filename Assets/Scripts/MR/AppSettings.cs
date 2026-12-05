using UnityEngine;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Persisted settings (PlayerPrefs: survives restarts, not uninstalls).
    /// Window placement, volume, companion on/off, core selection.
    /// Map-mode state is intentionally absent — Phase 4 was never built;
    /// its toggle arrives with map mode itself. Every setter writes
    /// through immediately so a crash/quit loses nothing.
    /// </summary>
    public static class AppSettings
    {
        // v2 keys: window size is now stored in METERS wide (0.4-2.5),
        // not the old 1-8 stretch factor. Old saves are intentionally
        // ignored so nothing restores a stale giant window.
        const string KWinHas = "pxy_win_has2";
        const string KWinPos = "pxy_win_pos2";
        const string KWinRot = "pxy_win_rot2";
        const string KWinScale = "pxy_win_scale2";
        const string KWinMode = "pxy_win_mode2"; // 1 = window, 0 = cartridge
        const string KVolume = "pxy_volume";
        const string KSpeed = "pxy_speed";
        const string KVoxel = "pxy_voxel";
        const string KPika = "pxy_pika"; // 1 = on (default), 0 = off
        const string KCore = "pxy_core"; // 1 = gambatte (default), 0 = UnityGB
        const string KDebug = "pxy_debug"; // 1 = on, 0 = off (default)
        const string KMapHeight = "pxy_map_height"; // meters, 0-1.2
        const string KTileProfile = "pxy_tile_profile"; // 1 = on, 0 = off (default)
        // Diorama placement: its own keys, independent of the window's.
        const string KMapHas = "pxy_map_has";
        const string KMapPos = "pxy_map_pos"; // x,z (height comes from MapHeight)
        const string KMapYaw = "pxy_map_yaw"; // degrees

        public static bool HasWindowPlacement => PlayerPrefs.GetInt(KWinHas, 0) == 1;

        public static void SaveMapPlacement(Vector3 pos, float yawDeg)
        {
            PlayerPrefs.SetInt(KMapHas, 1);
            PlayerPrefs.SetString(KMapPos, $"{pos.x},{pos.z}");
            PlayerPrefs.SetFloat(KMapYaw, yawDeg);
            PlayerPrefs.Save();
        }

        public static bool LoadMapPlacement(out float x, out float z, out float yawDeg)
        {
            x = z = yawDeg = 0f;
            if (PlayerPrefs.GetInt(KMapHas, 0) != 1)
                return false;
            string[] p = PlayerPrefs.GetString(KMapPos, "").Split(',');
            if (p.Length != 2 ||
                !float.TryParse(p[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out x) ||
                !float.TryParse(p[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out z))
                return false;
            yawDeg = PlayerPrefs.GetFloat(KMapYaw, 0f);
            return true;
        }

        public static void SaveWindowPlacement(Vector3 pos, Quaternion rot, float scaleF, bool isWindow)
        {
            PlayerPrefs.SetInt(KWinHas, 1);
            PlayerPrefs.SetString(KWinPos, $"{pos.x},{pos.y},{pos.z}");
            PlayerPrefs.SetString(KWinRot, $"{rot.x},{rot.y},{rot.z},{rot.w}");
            PlayerPrefs.SetFloat(KWinScale, scaleF);
            PlayerPrefs.SetInt(KWinMode, isWindow ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static bool LoadWindowPlacement(out Vector3 pos, out Quaternion rot,
            out float scaleF, out bool isWindow)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            scaleF = 1f;
            isWindow = false;
            if (!HasWindowPlacement)
                return false;
            try
            {
                pos = ParseV3(PlayerPrefs.GetString(KWinPos, ""));
                rot = ParseQ(PlayerPrefs.GetString(KWinRot, ""));
                scaleF = Mathf.Clamp(PlayerPrefs.GetFloat(KWinScale, 1f), 0.1f, 8f);
                isWindow = PlayerPrefs.GetInt(KWinMode, 0) == 1;
                return true;
            }
            catch
            {
                return false;
            }
        }

        static Vector3 ParseV3(string s)
        {
            string[] p = s.Split(',');
            return new Vector3(float.Parse(p[0]), float.Parse(p[1]), float.Parse(p[2]));
        }

        static Quaternion ParseQ(string s)
        {
            string[] p = s.Split(',');
            return new Quaternion(float.Parse(p[0]), float.Parse(p[1]),
                float.Parse(p[2]), float.Parse(p[3]));
        }

        const string KVolumeReset = "pxy_volume_reset_p5";

        /// <summary>
        /// P5 one-time reset: the old VOLUME control could save 0% (or a
        /// level it couldn't climb back from). The first launch of this build
        /// sets 100%, once; after that her own setting is never overridden.
        /// </summary>
        public static void ResetVolumeOnce()
        {
            if (PlayerPrefs.GetInt(KVolumeReset, 0) == 1)
                return;
            PlayerPrefs.SetFloat(KVolume, 1f);
            PlayerPrefs.SetInt(KVolumeReset, 1);
            PlayerPrefs.Save();
            UnityEngine.Debug.Log("[AppSettings] P5: volume reset to 100% (one time).");
        }

        public static float Volume
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(KVolume, 1f));
            set
            {
                PlayerPrefs.SetFloat(KVolume, Mathf.Clamp01(value));
                PlayerPrefs.Save();
            }
        }

        /// <summary>Fast-forward: 1, 2, or 4 emulated frames per Unity frame.</summary>
        public static int Speed
        {
            get
            {
                int v = PlayerPrefs.GetInt(KSpeed, 1);
                return v == 2 || v == 4 ? v : 1;
            }
            set
            {
                PlayerPrefs.SetInt(KSpeed, value == 2 || value == 4 ? value : 1);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Voxel detail: 0 HIGH, 1 MEDIUM, 2 LOW.</summary>
        public static int Voxel
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(KVoxel, 0), 0, 2);
            set
            {
                PlayerPrefs.SetInt(KVoxel, Mathf.Clamp(value, 0, 2));
                PlayerPrefs.Save();
            }
        }

        public static bool CompanionEnabled
        {
            get => PlayerPrefs.GetInt(KPika, 1) == 1;
            set
            {
                PlayerPrefs.SetInt(KPika, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Debug overlays (fps, hints, compass, handle dot). Off by default.</summary>
        public static bool Debug
        {
            get => PlayerPrefs.GetInt(KDebug, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(KDebug, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Phase 2b: build map categories from the tile profile. Off by
        /// default, so a switch-off map is the original code path.
        /// </summary>
        public static bool UseTileProfile
        {
            get => PlayerPrefs.GetInt(KTileProfile, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(KTileProfile, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Floor-map height in meters (0 = guardian floor).</summary>
        public static float MapHeight
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(KMapHeight, 0f), 0f, 2.5f);
            set
            {
                PlayerPrefs.SetFloat(KMapHeight, Mathf.Clamp(value, 0f, 2.5f));
                PlayerPrefs.Save();
            }
        }

        /// <summary>Phase 6: play the custom (mod) ROM slot. Default = verified ROM.</summary>
        public static bool UseCustomRom
        {
            get => PlayerPrefs.GetInt("pxy_rom_custom", 0) == 1;
            set
            {
                PlayerPrefs.SetInt("pxy_rom_custom", value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        public const int CoreSameBoy = 0;
        public const int CoreGambatte = 1;
        public const int CoreUnityGB = 2;

        /// <summary>
        /// Phase 7: 0 = SameBoy (default), 1 = gambatte, 2 = UnityGB.
        /// Read at boot; restart to apply. Migrates the Phase 5 bool once
        /// (true -&gt; gambatte, false -&gt; UnityGB); fresh installs get SameBoy.
        /// </summary>
        public static int CoreChoice
        {
            get
            {
                if (PlayerPrefs.HasKey("pxy_core_choice"))
                    return Mathf.Clamp(PlayerPrefs.GetInt("pxy_core_choice", 0), 0, 2);
                if (PlayerPrefs.HasKey(KCore))
                    return PlayerPrefs.GetInt(KCore, 1) == 1 ? CoreGambatte : CoreUnityGB;
                return CoreSameBoy;
            }
            set
            {
                PlayerPrefs.SetInt("pxy_core_choice", Mathf.Clamp(value, 0, 2));
                PlayerPrefs.Save();
            }
        }

        public static string CoreName(int choice)
        {
            switch (choice)
            {
                case CoreGambatte: return "GBT";
                case CoreUnityGB: return "UGB";
                default: return "SB";
            }
        }
    }
}
