using System.Collections.Generic;

// The only add-on file allowed to touch PokemonYellowMR.Map. It reads the
// baked data once and turns it into descriptor rows; the rest of the profile
// stays MapData-free.
//
// The seed supplies descriptors, not eligibility. Tree eligibility conditions
// beyond the block id -- the tileset has grass (ts.grass >= 0), and the
// OVERWORLD tileset excludes blocks 60 and 61 -- stay in MapMode, as does any
// context-dependent water/shore/grass decision. The seed only answers "what
// descriptor does this block or tile have if the game treats it that way".
namespace PokemonYellowMR.Map.Profile
{
    internal static class TileProfileSeed
    {
        static bool _built;
        static Dictionary<long, TileDescriptor> _blockRows;
        static Dictionary<long, TileDescriptor> _tileRows;

        /// <summary>
        /// Wildcard block rows (tilesetId -1) for every id in
        /// MapData.TreeBlocks, mapped to TileProfileDefaults.TreeDefault.
        /// Empty when MapData is not loaded.
        /// </summary>
        internal static Dictionary<long, TileDescriptor> BlockRows
        {
            get
            {
                EnsureBuilt();
                return _blockRows;
            }
        }

        /// <summary>
        /// Tile rows from the baked data: wildcard rows (tilesetId -1) for
        /// MapData.WaterTile and every id in MapData.ShoreTiles, plus an
        /// exact row (ts.id, ts.grass) for every tileset with ts.grass >= 0.
        /// Empty when MapData is not loaded.
        /// </summary>
        internal static Dictionary<long, TileDescriptor> TileRows
        {
            get
            {
                EnsureBuilt();
                return _tileRows;
            }
        }

        /// <summary>Drops the cached seed so the next access rebuilds it.</summary>
        internal static void Reset()
        {
            _built = false;
            _blockRows = null;
            _tileRows = null;
        }

        static void EnsureBuilt()
        {
            if (_built)
                return;
            _built = true;

            _blockRows = new Dictionary<long, TileDescriptor>();
            _tileRows = new Dictionary<long, TileDescriptor>();

            // Main thread only, like the rest of the profile; MapData reports
            // its own load errors, so a failed load silently means no seed.
            MapData.EnsureLoaded();
            if (!MapData.Loaded)
                return;

            foreach (int blockId in MapData.TreeBlocks)
            {
                _blockRows[TileProfile.Key(-1, blockId)] =
                    TileProfileDefaults.TreeDefault;
            }

            // MapMode tests these tile ids across tilesets, hence wildcard.
            _tileRows[TileProfile.Key(-1, MapData.WaterTile)] =
                TileProfileDefaults.WaterDefault;

            foreach (int tileId in MapData.ShoreTiles)
            {
                _tileRows[TileProfile.Key(-1, tileId)] =
                    TileProfileDefaults.ShoreDefault;
            }

            // ts.grass is a tile id, so these rows are exact (not wildcard):
            // grass is per tileset.
            for (int id = 0; ; id++)
            {
                TilesetEntry ts = MapData.GetTileset(id);
                if (ts == null)
                    break;
                if (ts.grass >= 0)
                {
                    _tileRows[TileProfile.Key(ts.id, ts.grass)] =
                        TileProfileDefaults.GrassDefault;
                }
            }
        }
    }
}
