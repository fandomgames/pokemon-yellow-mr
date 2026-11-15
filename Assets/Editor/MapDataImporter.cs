using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using PokemonYellowMR.Map;

namespace PokemonYellowMR.Editor
{
    /// <summary>
    /// Bakes real map data from the pokeyellow decomp clone into Resources.
    /// Runs on every build (BuildApk) and from PokemonYellowMR/Import Map Data.
    /// Throws on ANY inconsistency: a bad bake must fail the build, never
    /// ship a wrong map. Source: $POKEYELLOW_DIR or ~/Documents/pokeyellow.
    /// </summary>
    public static class MapDataImporter
    {
        const string OutDir = "Assets/Resources/MapData";
        const string RedSpritePath = "Assets/Scripts/Map/RedSprite.cs";

        class Decomp
        {
            public string Root;
            public readonly List<string> MapIds = new List<string>();
            public readonly Dictionary<string, int> MapW = new Dictionary<string, int>();
            public readonly Dictionary<string, int> MapH = new Dictionary<string, int>();
            public int NumCityMaps;
            public int FirstIndoorMap;
            public readonly List<string> PalIds = new List<string>();
            public readonly List<string> TilesetIds = new List<string>();
        }

        [MenuItem("PokemonYellowMR/Import Map Data")]
        public static void ImportMenu()
        {
            Import();
        }

        public static void Import()
        {
            string root = ResolveRoot();
            var d = new Decomp { Root = root };
            ParseMapConstants(d);
            ParseConstList(d, "constants/palette_constants.asm", "PAL_", d.PalIds);
            ParseConstList(d, "constants/tileset_constants.asm", null, d.TilesetIds);
            var headers = ParseHeaders(d);
            var blkFiles = ParseMapsAsm(d);
            var gfxFiles = ParseTilesetsAsm(d, "_GFX");
            var bstFiles = ParseTilesetsAsm(d, "_Block");
            List<int> grassTiles = ParseTilesetExtras(d);
            var coll = ParseCollision(d);
            var water = ParseWater(d);
            var pals = ParsePalettes(d);

            var maps = new List<MapEntry>();
            var tilesets = new List<TilesetEntry>();
            var tsNameById = new Dictionary<int, string>();
            for (int i = 0; i < d.TilesetIds.Count; i++)
                tsNameById[i] = d.TilesetIds[i];

            // Tilesets first (maps validate against them).
            var gfxBytes = new Dictionary<string, byte[]>();
            var bstBytes = new Dictionary<string, byte[]>();
            foreach (var kv in gfxFiles)
                gfxBytes[kv.Key] = ReadBin(d, kv.Value, "tileset gfx");
            foreach (var kv in bstFiles)
                bstBytes[kv.Key] = ReadBin(d, kv.Value, "blockset");
            for (int id = 0; id < d.TilesetIds.Count; id++)
            {
                string upper = d.TilesetIds[id];
                string gfxKey = FindKey(gfxBytes, upper, "gfx for tileset");
                string bstKey = FindKey(bstBytes, upper, "blockset for tileset");
                byte[] raw = gfxBytes[gfxKey];
                if (raw.Length % 16 != 0)
                    throw new Exception($"tileset {upper}: {raw.Length} gfx bytes, not tiles");
                int tileCount = raw.Length / 16;
                byte[] bst = bstBytes[bstKey];
                if (bst.Length % 16 != 0)
                    throw new Exception($"tileset {upper}: {bst.Length} blockset bytes");
                // Tile refs are validated per used block after the map loop:
                // blocksets contain unused scratch blocks with junk refs.
                string collKey = upper.Replace("_", "");
                if (!coll.ContainsKey(collKey))
                    throw new Exception($"tileset {upper}: no _Coll entry in collision_tile_ids.asm");
                tilesets.Add(new TilesetEntry
                {
                    id = id,
                    name = upper,
                    tileCount = tileCount,
                    pixels = Convert.ToBase64String(Decode2bpp(raw)),
                    blocks = Convert.ToBase64String(bst),
                    coll = coll[collKey].ToArray(),
                    water = water.Tilesets.Contains(upper),
                    grass = grassTiles[id],
                });
            }

            // Maps. UNUSED_ const ids have no data; they bake as empty
            // placeholders so the array stays dense by map id.
            var usedBlocks = new Dictionary<int, HashSet<int>>();
            for (int id = 0; id < d.MapIds.Count; id++)
            {
                string mapId = d.MapIds[id];
                if (!headers.ContainsKey(mapId))
                {
                    maps.Add(new MapEntry { id = id, name = mapId });
                    continue;
                }
                var h = headers[mapId];
                int ts = d.TilesetIds.IndexOf(h.Tileset);
                if (ts < 0)
                    throw new Exception($"map {mapId}: unknown tileset {h.Tileset}");
                if (!blkFiles.ContainsKey(h.BlkName))
                    throw new Exception($"map {mapId}: no {h.BlkName}_Blocks INCBIN in maps.asm");
                byte[] blk = ReadBin(d, blkFiles[h.BlkName], "layout for " + mapId);
                int w = d.MapW[mapId];
                int hh = d.MapH[mapId];
                if (blk.Length > w * hh)
                    throw new Exception($"map {mapId}: {blk.Length} layout bytes, want {w}x{hh}");
                if (blk.Length < w * hh)
                {
                    // Known decomp quirk (UNDERGROUND_PATH_NORTH_SOUTH is
                    // 4x23 in a 4x24 map): the game over-reads into adjacent
                    // ROM bytes. Pad with the edge block instead.
                    Debug.LogWarning($"[MapDataImporter] {mapId}: padding " +
                                     $"{blk.Length} layout bytes to {w * hh}");
                    var padded = new byte[w * hh];
                    Array.Copy(blk, padded, blk.Length);
                    for (int i = blk.Length; i < padded.Length; i++)
                        padded[i] = blk[blk.Length - 1];
                    blk = padded;
                }
                int blockCount = bstBytes[FindKey(bstBytes, h.Tileset, "blockset")].Length / 16;
                if (!usedBlocks.ContainsKey(ts))
                    usedBlocks[ts] = new HashSet<int>();
                foreach (byte b in blk)
                {
                    if (b >= blockCount)
                        throw new Exception($"map {mapId}: block {b}, tileset has {blockCount}");
                    usedBlocks[ts].Add(b);
                }
                maps.Add(new MapEntry
                {
                    id = id,
                    name = mapId,
                    w = w,
                    h = hh,
                    tileset = ts,
                    blocks = Convert.ToBase64String(blk),
                });
            }

            // Every tile referenced by a used block must exist in the tileset.
            foreach (var kv in usedBlocks)
            {
                TilesetEntry ts = tilesets[kv.Key];
                byte[] bst = bstBytes[FindKey(bstBytes, ts.name, "blockset")];
                foreach (int b in kv.Value)
                {
                    for (int i = 0; i < 16; i++)
                    {
                        int t = bst[b * 16 + i];
                        if (t >= ts.tileCount)
                            throw new Exception($"tileset {ts.name}: used block {b} " +
                                                $"references tile {t}, have {ts.tileCount}");
                    }
                }
            }

            Directory.CreateDirectory(OutDir);
            WriteJson(Path.Combine(OutDir, "maps.json"), new BakedMaps
            {
                numCityMaps = d.NumCityMaps,
                firstIndoorMap = d.FirstIndoorMap,
                special = new SpecialMapIds
                {
                    ceruleanCave2F = MapIndex(d, "CERULEAN_CAVE_2F"),
                    ceruleanCave1F = MapIndex(d, "CERULEAN_CAVE_1F"),
                    lorelei = MapIndex(d, "LORELEIS_ROOM"),
                    bruno = MapIndex(d, "BRUNOS_ROOM"),
                    tradeCenter = MapIndex(d, "TRADE_CENTER"),
                    colosseum = MapIndex(d, "COLOSSEUM"),
                },
                maps = maps.ToArray(),
            });
            WriteJson(Path.Combine(OutDir, "tilesets.json"), new BakedTilesets
            {
                tilesets = tilesets.ToArray(),
                waterTile = water.WaterTile,
                shoreTiles = water.ShoreTiles.ToArray(),
                treeBlocks = ParseCutBlocks(d).ToArray(),
            });
            WriteJson(Path.Combine(OutDir, "palettes.json"), new BakedPalettes
            {
                colors = pals.ToArray(),
                cgb = ParseCgbPalettes(d).ToArray(),
                palRoute = d.PalIds.IndexOf("PAL_ROUTE"),
                palGraymon = d.PalIds.IndexOf("PAL_GRAYMON"),
                palCave = d.PalIds.IndexOf("PAL_CAVE"),
                palViridian = d.PalIds.IndexOf("PAL_VIRIDIAN"),
                palPewter = d.PalIds.IndexOf("PAL_PEWTER"),
                palCerulean = d.PalIds.IndexOf("PAL_CERULEAN"),
                cemeteryTs = d.TilesetIds.IndexOf("CEMETERY"),
                cavernTs = d.TilesetIds.IndexOf("CAVERN"),
            });
            WriteRedSprite(d);
            int objMaps = ImportObjects(d);
            int spriteCount = ImportSprites(d);
            int monCount = ImportMons(d);
            int charCount = ImportCharmap(d);
            int fontTiles = ImportFont(d);
            AssetDatabase.Refresh();
            Debug.Log($"[MapDataImporter] baked {maps.Count} maps, {tilesets.Count} tilesets, " +
                      $"{pals.Count / 4} palettes, {objMaps} object maps, {spriteCount} sprites, " +
                      $"{monCount} mons, {charCount} charmap entries, " +
                      $"{fontTiles} font tiles from {root}");
        }

        static int MapIndex(Decomp d, string name)
        {
            int i = d.MapIds.IndexOf(name);
            if (i < 0)
                throw new Exception($"map id {name} not in map_constants.asm");
            return i;
        }

        static void WriteJson(string path, object o)
        {
            File.WriteAllText(path, JsonUtility.ToJson(o));
        }

        // ---------- source location ----------

        static string ResolveRoot()
        {
            string root = Environment.GetEnvironmentVariable("POKEYELLOW_DIR");
            if (string.IsNullOrEmpty(root))
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
                root = Path.Combine(home, "Documents/pokeyellow");
            }
            if (!Directory.Exists(root) || !File.Exists(Path.Combine(root, "pokeyellow.sym")))
                throw new Exception("pokeyellow decomp not found at " + root +
                                    " (set $POKEYELLOW_DIR)");
            return root;
        }

        static byte[] ReadBin(Decomp d, string rel, string what)
        {
            string p = Path.Combine(d.Root, rel);
            if (!File.Exists(p))
                throw new Exception($"missing {what}: {rel}");
            return File.ReadAllBytes(p);
        }

        static string[] Lines(Decomp d, string rel)
        {
            string p = Path.Combine(d.Root, rel);
            if (!File.Exists(p))
                throw new Exception("missing decomp file: " + rel);
            return File.ReadAllLines(p);
        }

        static string Strip(string line)
        {
            int i = line.IndexOf(';');
            return (i >= 0 ? line.Substring(0, i) : line).Trim();
        }

        static string FindKey(Dictionary<string, byte[]> dict, string upper, string what)
        {
            string want = upper.Replace("_", "");
            foreach (string k in dict.Keys)
            {
                if (k.ToUpperInvariant().Replace("_", "") == want)
                    return k;
            }
            throw new Exception($"no {what} {upper}");
        }

        // ---------- text tables ----------

        static void ParseMapConstants(Decomp d)
        {
            var re = new Regex(@"map_const\s+(\w+)\s*,\s*(\d+)\s*,\s*(\d+)");
            foreach (string raw in Lines(d, "constants/map_constants.asm"))
            {
                string line = Strip(raw);
                Match m = re.Match(line);
                if (m.Success)
                {
                    d.MapIds.Add(m.Groups[1].Value);
                    d.MapW[m.Groups[1].Value] = int.Parse(m.Groups[2].Value);
                    d.MapH[m.Groups[1].Value] = int.Parse(m.Groups[3].Value);
                }
                else if (line.StartsWith("DEF NUM_CITY_MAPS"))
                    d.NumCityMaps = d.MapIds.Count;
                else if (line.StartsWith("DEF FIRST_INDOOR_MAP"))
                    d.FirstIndoorMap = d.MapIds.Count;
            }
            if (d.MapIds.Count == 0 || d.NumCityMaps == 0 || d.FirstIndoorMap == 0)
                throw new Exception("map_constants.asm parse failed");
        }

        static void ParseConstList(Decomp d, string rel, string prefix, List<string> outIds)
        {
            bool inDef = false;
            foreach (string raw in Lines(d, rel))
            {
                string line = Strip(raw);
                if (line == "const_def")
                {
                    inDef = true;
                    continue;
                }
                if (!inDef)
                    continue;
                if (line.StartsWith("ENDM"))
                {
                    inDef = false;
                    continue;
                }
                // NOTE: mid-list DEF lines (FIRST_STILL_SPRITE etc.) must NOT
                // end the block; the prefix filter keeps lists clean.
                Match m = Regex.Match(line, @"const\s+(\w+)");
                if (m.Success && (prefix == null || m.Groups[1].Value.StartsWith(prefix)))
                    outIds.Add(m.Groups[1].Value);
            }
            if (outIds.Count == 0)
                throw new Exception(rel + " const list parse failed");
        }

        class Header
        {
            public string BlkName;
            public string MapId;
            public string Tileset;
        }

        static Dictionary<string, Header> ParseHeaders(Decomp d)
        {
            var out_ = new Dictionary<string, Header>();
            var re = new Regex(@"map_header\s+(\w+)\s*,\s*(\w+)\s*,\s*(\w+)");
            foreach (string f in Directory.GetFiles(Path.Combine(d.Root, "data/maps/headers"), "*.asm"))
            {
                foreach (string raw in File.ReadAllLines(f))
                {
                    Match m = re.Match(Strip(raw));
                    if (m.Success)
                    {
                        out_[m.Groups[2].Value] = new Header
                        {
                            BlkName = m.Groups[1].Value,
                            MapId = m.Groups[2].Value,
                            Tileset = m.Groups[3].Value,
                        };
                    }
                }
            }
            return out_;
        }

        static Dictionary<string, string> ParseMapsAsm(Decomp d)
        {
            var out_ = new Dictionary<string, string>();
            var pending = new List<string>();
            foreach (string raw in Lines(d, "maps.asm"))
            {
                string line = Strip(raw);
                foreach (Match lm in Regex.Matches(line, @"(\w+)_Blocks::?"))
                    pending.Add(lm.Groups[1].Value);
                Match m = Regex.Match(line, @"INCBIN\s+""([^""]+)""");
                if (m.Success)
                {
                    // Only .blk INCBINs are layouts; skip anything else.
                    if (m.Groups[1].Value.EndsWith(".blk"))
                    {
                        foreach (string label in pending)
                            out_[label] = m.Groups[1].Value;
                    }
                    pending.Clear();
                }
            }
            return out_;
        }

        static Dictionary<string, string> ParseTilesetsAsm(Decomp d, string suffix)
        {
            var out_ = new Dictionary<string, string>();
            var pending = new List<string>();
            foreach (string raw in Lines(d, "gfx/tilesets.asm"))
            {
                string line = Strip(raw);
                foreach (Match lm in Regex.Matches(line, @"(\w+)::"))
                    pending.Add(lm.Groups[1].Value);
                Match m = Regex.Match(line, @"INCBIN\s+""([^""]+)""");
                if (m.Success)
                {
                    foreach (string label in pending)
                    {
                        if (label.EndsWith(suffix))
                            out_[label.Substring(0, label.Length - suffix.Length)] = m.Groups[1].Value;
                    }
                    pending.Clear();
                }
            }
            return out_;
        }

        static List<int> ParseTilesetExtras(Decomp d)
        {
            var names = new List<string>();
            var grass = new List<int>();
            foreach (string raw in Lines(d, "data/tilesets/tileset_headers.asm"))
            {
                Match m = Regex.Match(Strip(raw),
                    @"tileset\s+(\w+)\s*,\s*([^,]+),([^,]+),([^,]+),([^,]+),\s*(\w+)");
                if (!m.Success)
                    continue;
                names.Add(m.Groups[1].Value.ToUpperInvariant());
                string g = m.Groups[5].Value.Trim();
                grass.Add(g == "-1" ? -1 : ParseNum(g));
            }
            if (names.Count != d.TilesetIds.Count)
                throw new Exception($"tileset_headers has {names.Count}, consts have {d.TilesetIds.Count}");
            for (int i = 0; i < names.Count; i++)
            {
                string a = names[i].Replace("_", "");
                string b = d.TilesetIds[i].Replace("_", "");
                if (a != b)
                    throw new Exception($"tileset order mismatch at {i}: {names[i]} vs {d.TilesetIds[i]}");
            }
            return grass;
        }

        static List<int> ParseCutBlocks(Decomp d)
        {
            var out_ = new List<int>();
            foreach (string raw in Lines(d, "data/tilesets/cut_tree_blocks.asm"))
            {
                Match m = Regex.Match(Strip(raw), @"db\s+(\$[0-9a-fA-F]+|\-1)");
                if (!m.Success)
                    continue;
                string t = m.Groups[1].Value.Trim();
                if (t == "-1")
                    break;
                out_.Add(ParseNum(t));
            }
            if (out_.Count == 0)
                throw new Exception("cut_tree_blocks.asm parse failed");
            return out_;
        }

        static Dictionary<string, List<int>> ParseCollision(Decomp d)
        {
            var out_ = new Dictionary<string, List<int>>();
            var pending = new List<string>();
            foreach (string raw in Lines(d, "data/tilesets/collision_tile_ids.asm"))
            {
                string line = Strip(raw);
                if (string.IsNullOrEmpty(line))
                    continue;
                Match lm = Regex.Match(line, @"^(\w+)::$");
                if (lm.Success)
                {
                    pending.Add(lm.Groups[1].Value);
                    continue;
                }
                Match m = Regex.Match(line, @"coll_tiles\s+(.*)");
                if (m.Success)
                {
                    var ids = new List<int>();
                    foreach (string tok in m.Groups[1].Value.Split(','))
                    {
                        string t = tok.Trim();
                        if (t == "-1" || t == "")
                            break;
                        ids.Add(t.StartsWith("$")
                            ? Convert.ToInt32(t.Substring(1), 16)
                            : int.Parse(t));
                    }
                    foreach (string label in pending)
                    {
                        string key = label.EndsWith("_Coll")
                            ? label.Substring(0, label.Length - 5).ToUpperInvariant()
                            : label.ToUpperInvariant();
                        out_[key.Replace("_", "")] = ids;
                    }
                    pending.Clear();
                }
            }
            return out_;
        }

        class Water
        {
            public readonly List<string> Tilesets = new List<string>();
            public int WaterTile = -1;
            public readonly List<int> ShoreTiles = new List<int>();
        }

        static Water ParseWater(Decomp d)
        {
            var w = new Water();
            string section = "";
            foreach (string raw in Lines(d, "data/tilesets/water_tilesets.asm"))
            {
                string line = Strip(raw);
                if (line.EndsWith(":"))
                {
                    section = line.TrimEnd(':');
                    continue;
                }
                Match m = Regex.Match(line, @"db\s+(.*)");
                if (!m.Success)
                    continue;
                if (section == "WaterTilesets")
                {
                    string t = m.Groups[1].Value.Trim();
                    if (t != "-1")
                        w.Tilesets.Add(t);
                }
                else if (section == "WaterTile")
                {
                    string t = m.Groups[1].Value.Trim();
                    if (t != "-1") // list terminator, not a tile
                        w.WaterTile = ParseNum(t);
                }
                else if (section == "ShoreTiles")
                {
                    foreach (string tok in m.Groups[1].Value.Split(','))
                    {
                        string t = tok.Trim();
                        if (t == "-1" || t == "")
                            break;
                        w.ShoreTiles.Add(ParseNum(t));
                    }
                }
            }
            if (w.WaterTile < 0)
                throw new Exception("WaterTile not parsed");
            return w;
        }

        static int ParseNum(string t)
        {
            t = t.Trim();
            return t.StartsWith("$") ? Convert.ToInt32(t.Substring(1), 16) : int.Parse(t);
        }

        static List<int> ParsePalettes(Decomp d)
        {
            return ParsePaletteTable(d, "SuperPalettes:", "CGBBasePalettes:");
        }

        static List<int> ParseCgbPalettes(Decomp d)
        {
            return ParsePaletteTable(d, "CGBBasePalettes:", "assert_table_length");
        }

        static List<int> ParsePaletteTable(Decomp d, string start, string stop)
        {
            var out_ = new List<int>();
            bool inTable = false;
            foreach (string raw in Lines(d, "data/sgb/sgb_palettes.asm"))
            {
                string line = Strip(raw);
                if (line == start)
                {
                    inTable = true;
                    continue;
                }
                if (inTable && (line == stop || line.StartsWith("assert_")))
                    break;
                if (!inTable)
                    continue;
                Match m = Regex.Match(line, @"RGB\s+([\d,\s]+)");
                if (!m.Success)
                    continue;
                var nums = new List<int>();
                foreach (string tok in m.Groups[1].Value.Split(','))
                {
                    if (tok.Trim() != "")
                        nums.Add(int.Parse(tok.Trim()));
                }
                if (nums.Count != 12)
                    throw new Exception("palette row is not 4 RGB triplets: " + line);
                for (int i = 0; i < 12; i += 3)
                {
                    int r = nums[i] * 255 / 31;
                    int g = nums[i + 1] * 255 / 31;
                    int b = nums[i + 2] * 255 / 31;
                    out_.Add((r << 16) | (g << 8) | b);
                }
            }
            if (out_.Count == 0 || out_.Count % 4 != 0)
                throw new Exception("SuperPalettes parse failed");
            return out_;
        }

        // ---------- diorama data ----------

        static List<string> SpriteConstIds(Decomp d)
        {
            var ids = new List<string>();
            ParseConstList(d, "constants/sprite_constants.asm", "SPRITE_", ids);
            return ids;
        }

        static int ImportObjects(Decomp d)
        {
            var spriteIds = SpriteConstIds(d);
            // Associate objects files via maps.asm INCLUDE order: each
            // headers/<H>.asm is followed by its objects/<O>.asm. Handles
            // maps that share one objects file.
            var objFileByHeader = new Dictionary<string, string>();
            string curHeader = null;
            foreach (string raw in Lines(d, "maps.asm"))
            {
                string line = Strip(raw);
                Match mh = Regex.Match(line, @"INCLUDE\s+""data/maps/headers/(\w+)\.asm""");
                if (mh.Success)
                    curHeader = mh.Groups[1].Value;
                Match mo = Regex.Match(line, @"INCLUDE\s+""data/maps/objects/(\w+)\.asm""");
                if (mo.Success && curHeader != null)
                    objFileByHeader[curHeader] = mo.Groups[1].Value;
            }
            var headers = ParseHeaders(d);
            var blkToId = new Dictionary<string, int>();
            foreach (var kv in headers)
                blkToId[kv.Value.BlkName] = d.MapIds.IndexOf(kv.Key);
            var out_ = new List<MapObjects>();
            var re = new Regex(@"object_event\s+(\d+)\s*,\s*(\d+)\s*,\s*(\w+)");
            foreach (var kv in headers)
            {
                string blk = kv.Value.BlkName;
                if (!objFileByHeader.ContainsKey(blk))
                    throw new Exception($"map {kv.Key}: no objects INCLUDE for header {blk}");
                string rel = "data/maps/objects/" + objFileByHeader[blk] + ".asm";
                var npcs = new List<NpcEntry>();
                foreach (string raw in Lines(d, rel))
                {
                    Match m = re.Match(Strip(raw));
                    if (!m.Success)
                        continue;
                    int sid = spriteIds.IndexOf(m.Groups[3].Value);
                    if (sid < 0)
                        throw new Exception($"map {kv.Key}: unknown sprite {m.Groups[3].Value}");
                    npcs.Add(new NpcEntry
                    {
                        sprite = sid,
                        x = int.Parse(m.Groups[1].Value),
                        y = int.Parse(m.Groups[2].Value),
                    });
                }
                if (npcs.Count > 14)
                    Debug.LogWarning($"[MapDataImporter] {kv.Key}: {npcs.Count} NPCs, runtime shows 14");
                out_.Add(new MapObjects { id = blkToId[blk], npcs = npcs.ToArray() });
            }
            WriteJson(Path.Combine(OutDir, "objects.json"),
                new BakedObjects { maps = out_.ToArray() });
            return out_.Count;
        }

        static int ImportSprites(Decomp d)
        {
            var spriteIds = SpriteConstIds(d);
            // Table skips SPRITE_NONE ($00): entry i ↔ const id i+1.
            // Graphics are reused across ids (UNUSED_RED_1 → RedSprite),
            // so validate against the trailing ; SPRITE_X comments.
            var table = new List<string>();
            var tilesByName = new Dictionary<string, int>();
            var tableIds = new List<int>();
            foreach (string raw in Lines(d, "data/sprites/sprites.asm"))
            {
                Match m = Regex.Match(Strip(raw), @"overworld_sprite\s+(\w+)\s*,\s*(\d+)");
                if (!m.Success)
                    continue;
                table.Add(m.Groups[1].Value);
                tilesByName[m.Groups[1].Value] = int.Parse(m.Groups[2].Value);
                Match c = Regex.Match(raw, @";\s*(SPRITE_\w+)");
                if (!c.Success)
                    throw new Exception($"sprite table entry {table.Count - 1} lacks ; SPRITE_X comment");
                int id = spriteIds.IndexOf(c.Groups[1].Value);
                if (id != table.Count)
                    throw new Exception($"sprite table order mismatch: {c.Groups[1].Value} at {table.Count - 1}, want id {table.Count}");
                tableIds.Add(id);
            }
            // Label → file via gfx/sprites.asm (pending-label sharing).
            var fileByLabel = new Dictionary<string, string>();
            var pending = new List<string>();
            foreach (string raw in Lines(d, "gfx/sprites.asm"))
            {
                string line = Strip(raw);
                foreach (Match lm in Regex.Matches(line, @"(\w+)::"))
                    pending.Add(lm.Groups[1].Value);
                Match m = Regex.Match(line, @"INCBIN\s+""([^""]+)""");
                if (m.Success)
                {
                    foreach (string label in pending)
                        fileByLabel[label] = m.Groups[1].Value;
                    pending.Clear();
                }
            }
            var out_ = new List<SpriteEntry>();
            for (int i = 0; i < table.Count; i++)
            {
                string label = table[i];
                if (!fileByLabel.ContainsKey(label))
                    throw new Exception($"sprite {label}: no INCBIN in gfx/sprites.asm");
                byte[] raw = ReadBin(d, fileByLabel[label], "sprite " + label);
                if (raw.Length < tilesByName[label] * 16)
                    throw new Exception($"sprite {label}: {raw.Length} bytes, table needs {tilesByName[label]} tiles");
                if (raw.Length < 64)
                    throw new Exception($"sprite {label}: too short for one frame");
                byte[] px = Decode2bpp(raw);
                // First frame = first 4 tiles (2x2) interleaved into 16x16 rows.
                var frame = new byte[256];
                for (int py = 0; py < 16; py++)
                {
                    for (int pxx = 0; pxx < 16; pxx++)
                    {
                        int tile = (py / 8) * 2 + (pxx / 8);
                        frame[py * 16 + pxx] = px[tile * 64 + (py % 8) * 8 + (pxx % 8)];
                    }
                }
                out_.Add(new SpriteEntry
                {
                    id = i + 1,
                    name = spriteIds[i + 1],
                    w = 16,
                    h = 16,
                    px = Convert.ToBase64String(frame),
                });
            }
            WriteJson(Path.Combine(OutDir, "sprites.json"),
                new BakedSprites { sprites = out_.ToArray() });
            return out_.Count;
        }

        static string MonFileBase(string dname)
        {
            return dname.ToLowerInvariant().Replace("'", "").Replace("♂", "m").Replace("♀", "f");
        }

        static void PngDims(byte[] png, out int w, out int h)
        {
            if (png.Length < 26 || png[0] != 137 || png[1] != 80)
                throw new Exception("not a PNG");
            w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        }

        static int ImportMons(Decomp d)
        {
            // Index numbers: names.asm dname order is 1-based index order.
            var names = new List<string>();
            foreach (string raw in Lines(d, "data/pokemon/names.asm"))
            {
                Match m = Regex.Match(Strip(raw), "dname \"([^\"]+)\"");
                if (m.Success)
                    names.Add(m.Groups[1].Value);
            }
            // dexByIndex via PokedexOrder (index order) + pokedex const numbers.
            var dexOrder = new List<string>();
            foreach (string raw in Lines(d, "data/pokemon/dex_order.asm"))
            {
                Match m = Regex.Match(Strip(raw), @"db\s+(DEX_\w+)");
                if (m.Success)
                    dexOrder.Add(m.Groups[1].Value);
            }
            var dexNum = new Dictionary<string, int>();
            int dexRun = 0;
            bool dexDef = false;
            foreach (string raw in Lines(d, "constants/pokedex_constants.asm"))
            {
                string line = Strip(raw);
                Match dd = Regex.Match(line, @"^const_def(?:\s+(\d+))?$");
                if (dd.Success)
                {
                    dexDef = true;
                    if (dd.Groups[1].Success)
                        dexRun = int.Parse(dd.Groups[1].Value);
                    continue;
                }
                if (!dexDef)
                    continue;
                Match m = Regex.Match(line, @"const\s+(DEX_\w+)");
                if (m.Success)
                {
                    // Verify against the ; N comment when present.
                    Match c = Regex.Match(raw, @";\s*(\d+)");
                    if (c.Success && int.Parse(c.Groups[1].Value) != dexRun)
                        throw new Exception($"dex const numbering drift at {m.Groups[1].Value}");
                    dexNum[m.Groups[1].Value] = dexRun;
                    dexRun++;
                }
            }
            // MonsterPalettes: dex order (entry 0 = dex 0 thereafter).
            var monPals = new List<string>();
            foreach (string raw in Lines(d, "data/pokemon/palettes.asm"))
            {
                Match m = Regex.Match(Strip(raw), @"db\s+(PAL_\w+)");
                if (m.Success)
                    monPals.Add(m.Groups[1].Value);
            }
            if (monPals.Count < 2 || !monPals[1].Contains("GREENMON") || monPals.Count <= 25 ||
                !monPals[25].Contains("YELLOWMON"))
                throw new Exception("MonsterPalettes anchor check failed (dex1 green, dex25 yellow)");
            var palIds = new List<string>();
            ParseConstList(d, "constants/palette_constants.asm", "PAL_", palIds);
            int graymon = palIds.IndexOf("PAL_GRAYMON");

            var out_ = new List<MonEntry>();
            int gaps = 0;
            for (int i = 0; i < names.Count; i++)
            {
                int index = i + 1;
                string fileBase = MonFileBase(names[i]);
                MonPic front = BakeMonPic(d, "gfx/pokemon/front/" + fileBase);
                MonPic back = BakeMonPic(d, "gfx/pokemon/back/" + fileBase + "b");
                if (front.w == 0 || back.w == 0)
                    gaps++;
                int dex = -1;
                int pal = graymon;
                if (index <= dexOrder.Count && dexNum.ContainsKey(dexOrder[index - 1]))
                {
                    dex = dexNum[dexOrder[index - 1]];
                    if (dex >= 0 && dex < monPals.Count && palIds.Contains(monPals[dex]))
                        pal = palIds.IndexOf(monPals[dex]);
                }
                out_.Add(new MonEntry
                {
                    index = index,
                    name = names[i],
                    dex = dex,
                    pal = pal,
                    front = front,
                    back = back,
                });
            }
            WriteJson(Path.Combine(OutDir, "mons.json"),
                new BakedMons { mons = out_.ToArray() });
            if (gaps > 0)
                Debug.LogWarning($"[MapDataImporter] {gaps} species without sprite files (hidden at runtime)");
            return out_.Count;
        }

        static MonPic BakeMonPic(Decomp d, string relBase)
        {
            string pngPath = Path.Combine(d.Root, relBase + ".png");
            if (!File.Exists(pngPath))
                return new MonPic { w = 0, h = 0, px = "" };
            byte[] png = File.ReadAllBytes(pngPath);
            int w, h;
            byte[] shades = PngShades(png, out w, out h);
            return new MonPic { w = w, h = h, px = Convert.ToBase64String(shades) };
        }

        static byte[] PngShades(byte[] png, out int w, out int h)
        {
            w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
            if (png[24] != 2 || png[25] != 0)
                throw new Exception("mon PNG: want 2-bit gray");
            var idat = new List<byte>();
            int pos = 8;
            while (pos + 8 <= png.Length)
            {
                int len = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
                string typ = "" + (char)png[pos + 4] + (char)png[pos + 5] + (char)png[pos + 6] + (char)png[pos + 7];
                if (typ == "IDAT")
                {
                    for (int i = 0; i < len; i++)
                        idat.Add(png[pos + 8 + i]);
                }
                pos += 12 + len;
            }
            byte[] raw;
            using (var ms = new System.IO.MemoryStream(idat.ToArray(), 2, idat.Count - 6))
            using (var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var outMs = new System.IO.MemoryStream())
            {
                ds.CopyTo(outMs);
                raw = outMs.ToArray();
            }
            int rb = w / 4;
            var shades = new byte[w * h];
            var prev = new byte[rb];
            int p = 0;
            for (int y = 0; y < h; y++)
            {
                int f = raw[p++];
                var cur = new byte[rb];
                Array.Copy(raw, p, cur, 0, rb);
                p += rb;
                for (int i = 0; i < rb; i++)
                {
                    int a = i > 0 ? cur[i - 1] : 0;
                    int b = prev[i];
                    int c = i > 0 ? prev[i - 1] : 0;
                    int v = cur[i];
                    if (f == 1)
                        v += a;
                    else if (f == 2)
                        v += b;
                    else if (f == 3)
                        v += (a + b) >> 1;
                    else if (f == 4)
                    {
                        int pa = Math.Abs(b - c);
                        int pb = Math.Abs(a - c);
                        int pc = Math.Abs(a + b - 2 * c);
                        v += pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
                    }
                    cur[i] = (byte)(v & 255);
                }
                for (int x = 0; x < w; x++)
                    shades[y * w + x] = (byte)(3 - ((cur[x / 4] >> (6 - 2 * (x % 4))) & 3));
                prev = cur;
            }
            return shades;
        }

        static int ImportCharmap(Decomp d)
        {
            // First-wins: the English table precedes the untranslated-kana
            // redefinitions for the same bytes.
            var map = new Dictionary<int, string>();
            foreach (string raw in Lines(d, "constants/charmap.asm"))
            {
                Match m = Regex.Match(Strip(raw), "charmap\\s+(.*?)\\s*,\\s*\\$([0-9a-fA-F]+)");
                if (!m.Success)
                    continue;
                int b = Convert.ToInt32(m.Groups[2].Value, 16);
                if (map.ContainsKey(b))
                    continue;
                string s = m.Groups[1].Value.Trim();
                if (s.StartsWith("\"") && s.EndsWith("\"") && s.Length >= 2)
                    s = s.Substring(1, s.Length - 2);
                s = s.Replace("<PK>", "PK").Replace("<MN>", "MN")
                     .Replace("<CONT>", "v").Replace("▼", "v");
                map[b] = s;
            }
            if (!map.ContainsKey(0x80) || map[0x80] != "A")
                throw new Exception("charmap anchor check failed ($80 should be A)");
            var bytes = new List<int>(map.Keys);
            bytes.Sort();
            var chars = new List<string>();
            foreach (int b in bytes)
                chars.Add(map[b]);
            WriteJson(Path.Combine(OutDir, "charmap.json"),
                new BakedCharmap { bytes = bytes.ToArray(), chars = chars.ToArray() });
            return bytes.Count;
        }

        static int ImportFont(Decomp d)
        {
            byte[] raw = ReadBin(d, "gfx/font/font.1bpp", "dialog font");
            if (raw.Length != 1024)
                throw new Exception($"font.1bpp: {raw.Length} bytes, want 1024");
            WriteJson(Path.Combine(OutDir, "fonts.json"),
                new BakedFonts { tiles = Convert.ToBase64String(Decode1bpp(raw)) });
            return 128;
        }

        static byte[] Decode1bpp(byte[] raw)
        {
            int tiles = raw.Length / 8;
            var px = new byte[tiles * 64];
            for (int t = 0; t < tiles; t++)
            {
                for (int y = 0; y < 8; y++)
                {
                    int row = raw[t * 8 + y];
                    for (int x = 0; x < 8; x++)
                        px[t * 64 + y * 8 + x] = (byte)((row >> (7 - x)) & 1);
                }
            }
            return px;
        }

        // ---------- binary ----------

        static byte[] Decode2bpp(byte[] raw)
        {
            int tiles = raw.Length / 16;
            var px = new byte[tiles * 64];
            for (int t = 0; t < tiles; t++)
            {
                for (int y = 0; y < 8; y++)
                {
                    int lo = raw[t * 16 + y * 2];
                    int hi = raw[t * 16 + y * 2 + 1];
                    for (int x = 0; x < 8; x++)
                    {
                        int bit = 7 - x;
                        int shade = (((hi >> bit) & 1) << 1) | ((lo >> bit) & 1);
                        px[t * 64 + y * 8 + x] = (byte)shade;
                    }
                }
            }
            return px;
        }

        static void WriteRedSprite(Decomp d)
        {
            // First 4 tiles of red.2bpp = the 16x16 facing-down frame
            // (red.png is 16px wide: tiles 0,1 then 2,3).
            byte[] raw = ReadBin(d, "gfx/sprites/red.2bpp", "Red sprite");
            if (raw.Length < 64)
                throw new Exception("red.2bpp too short for one frame");
            byte[] px = Decode2bpp(raw);
            var sb = new StringBuilder();
            sb.AppendLine("// GENERATED by MapDataImporter — do not hand-edit.");
            sb.AppendLine("// Red's facing-down overworld frame, first 4 tiles of");
            sb.AppendLine("// gfx/sprites/red.2bpp. Row 0 = TOP. Legend: W = light,");
            sb.AppendLine("// R = mid (red), K = dark (outline), . = transparent.");
            sb.AppendLine("namespace PokemonYellowMR.Map");
            sb.AppendLine("{");
            sb.AppendLine("    internal static class RedSprite");
            sb.AppendLine("    {");
            sb.AppendLine("        public const int Width = 16;");
            sb.AppendLine("        public const int Height = 16;");
            sb.AppendLine("        public static readonly string[] Rows = new string[]");
            sb.AppendLine("        {");
            for (int y = 0; y < 16; y++)
            {
                var row = new StringBuilder();
                for (int x = 0; x < 16; x++)
                {
                    int t = (y / 8) * 2 + (x / 8);
                    int shade = px[t * 64 + (y % 8) * 8 + (x % 8)];
                    row.Append(shade == 0 ? '.' : shade == 1 ? 'W' : shade == 2 ? 'R' : 'K');
                }
                sb.AppendLine("            \"" + row + "\",");
            }
            sb.AppendLine("        };");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            Directory.CreateDirectory(Path.GetDirectoryName(RedSpritePath));
            File.WriteAllText(RedSpritePath, sb.ToString());
        }
    }
}
