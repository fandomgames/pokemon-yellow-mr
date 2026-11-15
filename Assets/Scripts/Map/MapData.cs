using System;
using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.Map
{
    // Baked map data (JsonUtility DTOs). Written by MapDataImporter from the
    // pokeyellow decomp clone; read here at runtime. Nothing map-shaped is
    // hardcoded: every layout, block, tile and palette comes from the files.

    [Serializable]
    public class MapEntry
    {
        public int id;
        public string name;
        public int w;
        public int h;
        public int tileset;
        public string blocks; // base64, w*h bytes, row-major, row 0 = north
    }

    [Serializable]
    public class SpecialMapIds
    {
        public int ceruleanCave2F;
        public int ceruleanCave1F;
        public int lorelei;
        public int bruno;
        public int tradeCenter;
        public int colosseum;
    }

    [Serializable]
    public class BakedMaps
    {
        public int numCityMaps;
        public int firstIndoorMap;
        public SpecialMapIds special;
        public MapEntry[] maps;
    }

    [Serializable]
    public class TilesetEntry
    {
        public int id;
        public string name;
        public int tileCount;
        public string pixels; // base64 shade bytes, tileCount*64, 8x8 row-major per tile
        public string blocks; // base64, 16 tile ids per block, 4x4 row-major
        public int[] coll;    // passable tile ids (engine walk list; membership = walkable)
        public bool water;    // tileset has water (tint water/shore tiles)
        public int grass;     // grass tile id, or -1 (marks nature tilesets)
    }

    [Serializable]
    public class BakedTilesets
    {
        public TilesetEntry[] tilesets;
        public int waterTile;
        public int[] shoreTiles;
        public int[] treeBlocks; // cut-table tree block ids (stacked sprites)
    }

    [Serializable]
    public class BakedPalettes
    {
        public int[] cgb; // 0xRRGGBB, 4 per palette, CGBBasePalettes order (same PAL_* ids)
        public int[] colors; // 0xRRGGBB, 4 per palette, SuperPalettes order
        public int palRoute;
        public int palGraymon;
        public int palCave;
        public int palViridian;
        public int palPewter;
        public int palCerulean;
        public int cemeteryTs;
        public int cavernTs;
    }

    [Serializable]
    public class NpcEntry
    {
        public int sprite; // SPRITE_* id; slot = index+1
        public int x;
        public int y;
    }

    [Serializable]
    public class MapObjects
    {
        public int id;
        public NpcEntry[] npcs;
    }

    [Serializable]
    public class BakedObjects
    {
        public MapObjects[] maps;
    }

    [Serializable]
    public class SpriteEntry
    {
        public int id;
        public string name;
        public int w;
        public int h;
        public string px; // base64 shade bytes, first (down) frame
    }

    [Serializable]
    public class BakedSprites
    {
        public SpriteEntry[] sprites;
    }

    [Serializable]
    public class MonPic
    {
        public int w;
        public int h;
        public string px; // base64 shade bytes; w==0 when missing
    }

    [Serializable]
    public class MonEntry
    {
        public int index; // species byte (index number, 1-based)
        public string name;
        public int dex;
        public int pal; // SuperPalettes id
        public MonPic front;
        public MonPic back;
    }

    [Serializable]
    public class BakedMons
    {
        public MonEntry[] mons;
    }

    [Serializable]
    public class BakedCharmap
    {
        public int[] bytes;
        public string[] chars; // parallel; first-wins English mapping
    }

    [Serializable]
    public class BakedFonts
    {
        public string tiles; // base64 shade bytes, 128 tiles x 64, tile i = byte $80+i
    }

    /// <summary>
    /// Runtime access to the baked decomp data. Loads once from Resources.
    /// PaletteFor mirrors the game's SetPal_Overworld (engine/gfx/palettes.asm)
    /// exactly, including the indoor-map and cave/cemetery special cases.
    /// </summary>
    public static class MapData
    {
        public const int TilesPerBlockRow = 4;
        public const int TilePx = 8;
        public const int AtlasCols = 16;

        static BakedMaps _maps;
        static BakedTilesets _tilesets;
        static BakedPalettes _pals;
        static BakedObjects _objects;
        static BakedSprites _sprites;
        static BakedMons _mons;
        static BakedCharmap _charmap;
        static Dictionary<int, MapObjects> _objById;
        static Dictionary<int, SpriteEntry> _spriteById;
        static Dictionary<int, MonEntry> _monByIndex;
        static Dictionary<int, string> _charByByte;
        static BakedFonts _fonts;
        static Texture2D _fontAtlas;
        static byte[] _fontPx;

        public static byte[] FontPixels()
        {
            if (_fontPx != null)
                return _fontPx;
            if (_fonts == null || string.IsNullOrEmpty(_fonts.tiles))
                return null;
            try
            {
                _fontPx = System.Convert.FromBase64String(_fonts.tiles);
            }
            catch
            {
                return null;
            }
            if (_fontPx.Length < 128 * 64)
            {
                _fontPx = null;
                return null;
            }
            return _fontPx;
        }

        public static Texture2D FontAtlas()
        {
            if (_fontAtlas != null)
                return _fontAtlas;
            if (_fonts == null || string.IsNullOrEmpty(_fonts.tiles))
                return null;
            byte[] px;
            try
            {
                px = System.Convert.FromBase64String(_fonts.tiles);
            }
            catch
            {
                return null;
            }
            if (px.Length < 128 * 64)
                return null;
            var tex = new Texture2D(16 * 8, 8 * 8, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            var cols = new Color32[128 * 64];
            for (int t = 0; t < 128; t++)
            {
                int tc = t % 16;
                int tr = t / 16;
                for (int py = 0; py < 8; py++)
                {
                    for (int pxx = 0; pxx < 8; pxx++)
                    {
                        int x = tc * 8 + pxx;
                        int y = 63 - (tr * 8 + py);
                        cols[y * 128 + x] = px[t * 64 + py * 8 + pxx] != 0
                            ? new Color32(20, 20, 31, 255)
                            : new Color32(0, 0, 0, 0);
                    }
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false);
            _fontAtlas = tex;
            return tex;
        }
        static HashSet<int> _treeBlocks;
        static bool _tried;

        public static bool Loaded => _maps != null && _tilesets != null && _pals != null;
        public static string LoadError { get; private set; }
        public static int MapCount => _maps != null && _maps.maps != null ? _maps.maps.Length : 0;

        public static bool EnsureLoaded()
        {
            if (Loaded || _tried && LoadError != null)
                return Loaded;
            _tried = true;
            try
            {
                _maps = Load<BakedMaps>("MapData/maps");
                _tilesets = Load<BakedTilesets>("MapData/tilesets");
                _pals = Load<BakedPalettes>("MapData/palettes");
                if (_maps.maps == null || _tilesets.tilesets == null || _pals.colors == null)
                    throw new Exception("baked data missing arrays");
                _objects = LoadOpt<BakedObjects>("MapData/objects");
                _sprites = LoadOpt<BakedSprites>("MapData/sprites");
                _mons = LoadOpt<BakedMons>("MapData/mons");
                _charmap = LoadOpt<BakedCharmap>("MapData/charmap");
                _fonts = LoadOpt<BakedFonts>("MapData/fonts");
                _objById = new Dictionary<int, MapObjects>();
                if (_objects != null && _objects.maps != null)
                {
                    foreach (var m in _objects.maps)
                        _objById[m.id] = m;
                }
                _spriteById = new Dictionary<int, SpriteEntry>();
                if (_sprites != null && _sprites.sprites != null)
                {
                    foreach (var s in _sprites.sprites)
                        _spriteById[s.id] = s;
                }
                _monByIndex = new Dictionary<int, MonEntry>();
                if (_mons != null && _mons.mons != null)
                {
                    foreach (var m in _mons.mons)
                        _monByIndex[m.index] = m;
                }
                _charByByte = new Dictionary<int, string>();
                if (_charmap != null && _charmap.bytes != null)
                {
                    for (int i = 0; i < _charmap.bytes.Length; i++)
                        _charByByte[_charmap.bytes[i]] = _charmap.chars[i];
                }
                _treeBlocks = new HashSet<int>();
                if (_tilesets != null && _tilesets.treeBlocks != null)
                {
                    foreach (int b in _tilesets.treeBlocks)
                        _treeBlocks.Add(b);
                }
                Debug.Log($"[MapData] loaded {_maps.maps.Length} maps, " +
                          $"{_tilesets.tilesets.Length} tilesets, " +
                          $"{_pals.colors.Length / 4} palettes.");
                return true;
            }
            catch (Exception e)
            {
                LoadError = e.Message;
                Debug.LogError("[MapData] load failed: " + e.Message +
                               " (run PokemonYellowMR/Import Map Data and rebuild)");
                return false;
            }
        }

        static T Load<T>(string path)
        {
            var asset = Resources.Load<TextAsset>(path);
            if (asset == null)
                throw new Exception("missing Resources/" + path + ".json");
            return JsonUtility.FromJson<T>(asset.text);
        }

        static T LoadOpt<T>(string path) where T : class
        {
            var asset = Resources.Load<TextAsset>(path);
            if (asset == null)
            {
                Debug.LogWarning("[MapData] optional baked file missing: " + path);
                return null;
            }
            return JsonUtility.FromJson<T>(asset.text);
        }

        public static MapObjects GetObjects(int mapId)
        {
            MapObjects m;
            if (_objById != null && _objById.TryGetValue(mapId, out m))
                return m;
            return null;
        }

        public static SpriteEntry GetSprite(int spriteId)
        {
            SpriteEntry s;
            if (_spriteById != null && _spriteById.TryGetValue(spriteId, out s))
                return s;
            return null;
        }

        public static MonEntry GetMon(int speciesIndex)
        {
            MonEntry m;
            if (_monByIndex != null && _monByIndex.TryGetValue(speciesIndex, out m))
                return m;
            return null;
        }

        public static string CharFor(byte b)
        {
            string s;
            if (_charByByte != null && _charByByte.TryGetValue(b, out s))
                return s;
            return null;
        }

        public static HashSet<int> TreeBlocks => _treeBlocks ?? (_treeBlocks = new HashSet<int>());

        public static int WaterTile =>
            _tilesets != null ? _tilesets.waterTile : -1;

        public static int[] ShoreTiles =>
            _tilesets != null && _tilesets.shoreTiles != null
                ? _tilesets.shoreTiles : new int[0];

        public static MapEntry GetMap(int id)
        {
            if (_maps == null || _maps.maps == null || id < 0 || id >= _maps.maps.Length)
                return null;
            MapEntry m = _maps.maps[id];
            if (m == null || m.w <= 0 || m.h <= 0 || string.IsNullOrEmpty(m.blocks))
                return null; // UNUSED_ placeholder id
            return m;
        }

        public static TilesetEntry GetTileset(int id)
        {
            if (_tilesets == null || _tilesets.tilesets == null)
                return null;
            foreach (var t in _tilesets.tilesets)
            {
                if (t.id == id)
                    return t;
            }
            return null;
        }

        public static byte[] Decode(string base64)
        {
            return Convert.FromBase64String(base64);
        }

        /// <summary>
        /// SGB palette id for a map. Mirrors SetPal_Overworld: towns use
        /// mapID+1, routes use PAL_ROUTE, indoor maps use their wLastMap
        /// area, with cemetery/cavern/special-room overrides.
        /// </summary>
        public static int PaletteFor(int mapId, int tilesetId, int lastMapId)
        {
            int a;
            if (tilesetId == _pals.cemeteryTs)
                a = _pals.palGraymon - 1;
            else if (tilesetId == _pals.cavernTs)
                a = _pals.palCave - 1;
            else if (mapId < _maps.firstIndoorMap)
                a = TownOrRoute(mapId);
            else if (mapId < _maps.special.ceruleanCave2F)
                a = TownOrRoute(SaneLastMap(lastMapId));
            else if (mapId <= _maps.special.ceruleanCave1F)
                a = _pals.palCave - 1;
            else if (mapId == _maps.special.lorelei)
                a = 0;
            else if (mapId == _maps.special.bruno)
                a = _pals.palCave - 1;
            else if (mapId == _maps.special.tradeCenter || mapId == _maps.special.colosseum)
                a = _pals.palGraymon - 1;
            else
                a = TownOrRoute(SaneLastMap(lastMapId));
            return a + 1;
        }

        static int TownOrRoute(int m)
        {
            return m < _maps.numCityMaps ? m : _pals.palRoute - 1;
        }

        static int SaneLastMap(int lastMapId)
        {
            if (lastMapId >= 0 && lastMapId < _maps.firstIndoorMap)
                return lastMapId;
            return _maps.numCityMaps; // forces the route palette
        }

        public static Color32[] CgbColors(int palId)
        {
            if (_pals.cgb == null || _pals.cgb.Length < 4)
                return PaletteColors(palId);
            var c = new Color32[4];
            int palCount = _pals.cgb != null ? _pals.cgb.Length / 4 : 0;
            int p = palId < 0 || palId >= palCount ? 0 : palId;
            for (int i = 0; i < 4; i++)
            {
                int v = _pals.cgb[p * 4 + i];
                c[i] = new Color32((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255);
            }
            return c;
        }

        public static int ZonePalViridian()
        {
            return _pals.palViridian;
        }

        public static int ZonePalPewter()
        {
            return _pals.palPewter;
        }

        public static int ZonePalCerulean()
        {
            return _pals.palCerulean;
        }

        public static Color32[] PaletteColors(int palId)
        {
            var c = new Color32[4];
            int palCount = _pals.colors.Length / 4;
            int p = palId < 0 || palId >= palCount ? _pals.palRoute : palId;
            for (int i = 0; i < 4; i++)
            {
                int v = _pals.colors[p * 4 + i];
                c[i] = new Color32((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255);
            }
            return c;
        }

        /// <summary>
        /// Builds the tile atlas texture for one tileset under one palette.
        /// Layout: 16 tiles per row. Point-sampled like the Game Boy.
        /// </summary>
        /// <summary>
        /// Builds the block-major atlas: 32 blocks per row, each block a
        /// 4x4-tile cell whose palette comes from cellPal(block, tile), so
        /// a tile shared by trees and roofs colors correctly in each use.
        /// Point-sampled like the Game Boy.
        /// </summary>
        public static Texture2D BuildAtlas(TilesetEntry ts, byte[] bst, Func<int, int, Color32[]> cellPal)
        {
            byte[] px = Decode(ts.pixels);
            int nblocks = bst.Length / 16;
            int w = 32 * 4 * TilePx;
            int h = ((nblocks + 31) / 32) * 4 * TilePx;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            var cols = new Color32[w * h];
            for (int b = 0; b < nblocks; b++)
            {
                for (int i = 0; i < 16; i++)
                {
                    int tile = bst[b * 16 + i];
                    if (tile < 0 || tile >= ts.tileCount)
                        tile = 0;
                    Color32[] pal = cellPal(b, tile);
                    int bc = b % 32;
                    int br = b / 32;
                    for (int py = 0; py < TilePx; py++)
                    {
                        for (int pxx = 0; pxx < TilePx; pxx++)
                        {
                            int shade = px[tile * 64 + py * TilePx + pxx] & 3;
                            int x = (bc * 4 + i % 4) * TilePx + pxx;
                            int y = h - 1 - ((br * 4 + i / 4) * TilePx + py);
                            cols[y * w + x] = pal[shade];
                        }
                    }
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false);
            return tex;
        }
    }
}
