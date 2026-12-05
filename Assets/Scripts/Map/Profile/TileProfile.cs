using System;
using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.Map.Profile
{
    /// <summary>Per-tileset default descriptor row (tilesetId + descriptor).</summary>
    [Serializable]
    public class TilesetDefaultEntry
    {
        public int tilesetId;
        public TileDescriptor descriptor;
    }

    /// <summary>Per-block descriptor row (tilesetId + blockId + descriptor).</summary>
    [Serializable]
    public class BlockEntry
    {
        public int tilesetId;
        public int blockId;
        public TileDescriptor descriptor;
    }

    /// <summary>Per-tile descriptor row (tilesetId + tileId + descriptor).</summary>
    [Serializable]
    public class TileEntry
    {
        public int tilesetId;
        public int tileId;
        public TileDescriptor descriptor;
    }

    /// <summary>
    /// JsonUtility root for tile_profile.json. Enum values are integers in
    /// the JSON; every field is a plain public field.
    /// </summary>
    [Serializable]
    public class TileProfileData
    {
        public TileDescriptor globalDefault;
        public TilesetDefaultEntry[] tilesetDefaults;
        public BlockEntry[] blocks;
        public TileEntry[] tiles;
    }

    /// <summary>
    /// Descriptor table keyed by (tilesetId, blockId) and (tilesetId, tileId).
    /// Loads once from Resources/MapData/tile_profile (a TextAsset) with
    /// JsonUtility, the same lazy-loader pattern as PikachuSprite: a missing
    /// or unparsable file falls back to TileProfileDefaults and logs exactly
    /// one warning, never throws.
    /// Lookup order for both lookups: exact row -> wildcard row (tilesetId -1,
    /// any tileset) -> tileset default -> global default. Rows come from the
    /// explicit JSON first and the baked-data seed second: an explicit row
    /// wins at the same key, while the specificity order still applies across
    /// keys (an exact seeded row beats a wildcard JSON row). Later duplicate
    /// JSON rows win, matching the last-wins assignment style in
    /// MapData.EnsureLoaded.
    /// </summary>
    public static class TileProfile
    {
        const string ResourcePath = "MapData/tile_profile";

        static bool _loaded;
        static TileDescriptor _globalDefault;
        static Dictionary<int, TileDescriptor> _tilesetDefaults;
        static Dictionary<long, TileDescriptor> _blocks;
        static Dictionary<long, TileDescriptor> _tiles;

        /// <summary>
        /// The descriptor for one block of one tileset. Never returns null:
        /// falls through an exact block row, a wildcard block row (tilesetId
        /// -1), the tileset default, then the global default. Missing ids
        /// simply take the fallback.
        /// </summary>
        public static TileDescriptor For(int tilesetId, int blockId)
        {
            EnsureLoaded();

            TileDescriptor d;
            if (_blocks != null &&
                _blocks.TryGetValue(Key(tilesetId, blockId), out d) && d != null)
                return d;
            if (_blocks != null &&
                _blocks.TryGetValue(Key(-1, blockId), out d) && d != null)
                return d;
            if (_tilesetDefaults != null &&
                _tilesetDefaults.TryGetValue(tilesetId, out d) && d != null)
                return d;
            return _globalDefault ?? TileProfileDefaults.GlobalDefault;
        }

        /// <summary>
        /// The descriptor for one tile of one tileset. Never returns null:
        /// falls through an exact tile row, a wildcard tile row (tilesetId
        /// -1), the tileset default, then the global default. Missing ids
        /// simply take the fallback.
        /// </summary>
        public static TileDescriptor ForTile(int tilesetId, int tileId)
        {
            EnsureLoaded();

            TileDescriptor d;
            if (_tiles != null &&
                _tiles.TryGetValue(Key(tilesetId, tileId), out d) && d != null)
                return d;
            if (_tiles != null &&
                _tiles.TryGetValue(Key(-1, tileId), out d) && d != null)
                return d;
            if (_tilesetDefaults != null &&
                _tilesetDefaults.TryGetValue(tilesetId, out d) && d != null)
                return d;
            return _globalDefault ?? TileProfileDefaults.GlobalDefault;
        }

        /// <summary>
        /// Drops the loaded table and the baked-data seed so the next lookup
        /// re-parses tile_profile.json and rebuilds the seed. Phase-2 testing
        /// only.
        /// </summary>
        internal static void Reload()
        {
            _loaded = false;
            _globalDefault = null;
            _tilesetDefaults = null;
            _blocks = null;
            _tiles = null;
            TileProfileSeed.Reset();
        }

        static void EnsureLoaded()
        {
            if (_loaded)
                return;

            TileProfileData parsed = null;
            string failure = null;

            try
            {
                var asset = Resources.Load<TextAsset>(ResourcePath);
                if (asset == null)
                {
                    failure = "missing";
                }
                else
                {
                    parsed = JsonUtility.FromJson<TileProfileData>(asset.text);
                    if (parsed == null)
                        failure = "unparsable";
                }
            }
            catch (Exception e)
            {
                // Resources.Load stays inside the try (review finding #2):
                // a throw here must still fall back to defaults, never leave
                // the table unloaded-but-marked-loaded. The exception text is
                // kept (finding #12), matching MapData.EnsureLoaded.
                parsed = null;
                failure = "unparsable (" + e.Message + ")";
            }

            if (failure != null)
            {
                Debug.LogWarning("[TileProfile] Resources/" + ResourcePath +
                                 ".json " + failure + ": using built-in defaults.");
                UseBuiltInDefaults();
            }
            else
            {
                UseParsed(parsed);
            }

            // The seed sits under the JSON rows: AddSeedRows only fills keys
            // the table does not already define, so explicit rows win at the
            // same key. It applies on both load paths (design: the built-in
            // fallbacks are seeded from the baked data too).
            AddSeedRows();

            // JsonUtility leaves omitted floats at 0; 0 is never a sane
            // ScaleXZ or Alpha. Runs after the seed so every descriptor the
            // table holds is normalised on both load paths (3A).
            NormalizeDescriptors();

            // Marked loaded only after a load path has fully run, so a throw
            // above can never leave the table permanently null (finding #2).
            _loaded = true;
        }

        /// <summary>
        /// Replaces the two neutral-by-1 floats when JsonUtility left them at
        /// 0 (an omitted JSON field). Covers the global default, tileset
        /// defaults, block rows and tile rows, seed rows included.
        /// </summary>
        static void NormalizeDescriptors()
        {
            Normalize(_globalDefault);
            if (_tilesetDefaults != null)
            {
                foreach (TileDescriptor d in _tilesetDefaults.Values)
                    Normalize(d);
            }
            if (_blocks != null)
            {
                foreach (TileDescriptor d in _blocks.Values)
                    Normalize(d);
            }
            if (_tiles != null)
            {
                foreach (TileDescriptor d in _tiles.Values)
                    Normalize(d);
            }
        }

        static void Normalize(TileDescriptor d)
        {
            if (d == null)
                return;
            if (d.ScaleXZ == 0f)
                d.ScaleXZ = 1f;
            if (d.Alpha == 0f)
                d.Alpha = 1f;
        }

        static void UseBuiltInDefaults()
        {
            _globalDefault = TileProfileDefaults.GlobalDefault;
            _tilesetDefaults = new Dictionary<int, TileDescriptor>();
            _blocks = new Dictionary<long, TileDescriptor>();
            _tiles = new Dictionary<long, TileDescriptor>();
        }

        static void UseParsed(TileProfileData data)
        {
            // Out-of-range enum values are kept (they are still usable as
            // data) but reported once, per the phase-2a brief.
            ValidateEnumRanges(data);

            // A profile without a global default still gets a safe fallback;
            // only a missing file or a null/throwing parse is a warning.
            _globalDefault = data.globalDefault ?? TileProfileDefaults.GlobalDefault;

            _tilesetDefaults = new Dictionary<int, TileDescriptor>();
            if (data.tilesetDefaults != null)
            {
                foreach (TilesetDefaultEntry e in data.tilesetDefaults)
                {
                    if (e == null || IsMissing(e.descriptor))
                        continue;
                    _tilesetDefaults[e.tilesetId] = e.descriptor;
                }
            }

            _blocks = new Dictionary<long, TileDescriptor>();
            if (data.blocks != null)
            {
                foreach (BlockEntry e in data.blocks)
                {
                    if (e == null || IsMissing(e.descriptor))
                        continue;
                    _blocks[Key(e.tilesetId, e.blockId)] = e.descriptor;
                }
            }

            _tiles = new Dictionary<long, TileDescriptor>();
            if (data.tiles != null)
            {
                foreach (TileEntry e in data.tiles)
                {
                    if (e == null || IsMissing(e.descriptor))
                        continue;
                    _tiles[Key(e.tilesetId, e.tileId)] = e.descriptor;
                }
            }
        }

        /// <summary>
        /// Copies the baked-data seed into the table, never overwriting an
        /// explicit JSON row. Seeded descriptors are always non-zero presets,
        /// so IsMissing does not apply to them.
        /// </summary>
        static void AddSeedRows()
        {
            foreach (KeyValuePair<long, TileDescriptor> kv in TileProfileSeed.BlockRows)
            {
                if (!_blocks.ContainsKey(kv.Key))
                    _blocks[kv.Key] = kv.Value;
            }
            foreach (KeyValuePair<long, TileDescriptor> kv in TileProfileSeed.TileRows)
            {
                if (!_tiles.ContainsKey(kv.Key))
                    _tiles[kv.Key] = kv.Value;
            }
        }

        /// <summary>
        /// Warns once if any parsed descriptor (global, tileset, block or
        /// tile) carries a Geo/Layer/Tint/HeightMode value outside its enum
        /// range. The values and rows are kept as written.
        /// </summary>
        static void ValidateEnumRanges(TileProfileData data)
        {
            bool invalid = OutOfRange(data.globalDefault);

            if (data.tilesetDefaults != null)
            {
                foreach (TilesetDefaultEntry e in data.tilesetDefaults)
                {
                    if (e != null && OutOfRange(e.descriptor))
                        invalid = true;
                }
            }
            if (data.blocks != null)
            {
                foreach (BlockEntry e in data.blocks)
                {
                    if (e != null && OutOfRange(e.descriptor))
                        invalid = true;
                }
            }
            if (data.tiles != null)
            {
                foreach (TileEntry e in data.tiles)
                {
                    if (e != null && OutOfRange(e.descriptor))
                        invalid = true;
                }
            }

            if (invalid)
            {
                Debug.LogWarning("[TileProfile] tile_profile.json contains a " +
                                 "descriptor with a Geo, Layer, Tint or " +
                                 "HeightMode value outside its enum range; " +
                                 "keeping the values as written.");
            }
        }

        static bool OutOfRange(TileDescriptor d)
        {
            return d != null &&
                   (!Enum.IsDefined(typeof(GeoKind), d.Geo) ||
                    !Enum.IsDefined(typeof(LayerKind), d.Layer) ||
                    !Enum.IsDefined(typeof(TintKind), d.Tint) ||
                    !Enum.IsDefined(typeof(HeightMode), d.HeightMode));
        }

        /// <summary>
        /// A descriptor counts as missing when it is null OR carries the
        /// neutral value in every field that affects geometry/walkability:
        /// Flat, 0 height, Floor, not solid, no tint, Contextual height,
        /// no offset/rotation/layer shift, no flip. ScaleXZ and Alpha are
        /// excluded: 1 is their neutral and 0 is normalised to 1 before
        /// this test can matter.
        /// The Dec 4 2026 editor test (REVIEW.md #9) proved JsonUtility
        /// fills a descriptor omitted from the JSON with an all-zero
        /// instance instead of null, so the null check alone never fired
        /// and an omitted descriptor silently became plain floor,
        /// overriding the tileset default. All-neutral is exactly
        /// TileProfileDefaults.GlobalDefault, so treating it as absent
        /// loses nothing: a row that wants plain floor can omit the row.
        /// Tile rows use the same skip as block rows.
        /// </summary>
        static bool IsMissing(TileDescriptor d)
        {
            return d == null ||
                   (d.Geo == GeoKind.Flat && d.HeightBlocks == 0f &&
                    d.Layer == LayerKind.Floor && !d.Solid &&
                    d.Tint == TintKind.None &&
                    d.HeightMode == HeightMode.Contextual &&
                    d.OffsetY == 0f && d.RotY == 0 &&
                    d.LayerShift == 0f && !d.Flip && !d.CastShadow);
        }

        /// <summary>
        /// Packs a (tileset, block-or-tile) pair into a dictionary key: the
        /// tileset id in the high 32 bits, the row id in the low 32. A
        /// wildcard tileset is represented as -1.
        /// </summary>
        internal static long Key(int tilesetId, int rowId)
        {
            return ((long)tilesetId << 32) | (uint)rowId;
        }
    }
}
