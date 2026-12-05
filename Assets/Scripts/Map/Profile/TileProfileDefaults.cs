namespace PokemonYellowMR.Map.Profile
{
    /// <summary>
    /// Built-in descriptor presets for the diorama categories MapMode
    /// hardcodes today. These are used when Resources/MapData/tile_profile is
    /// missing or unparsable, and they are the starting values to copy into
    /// JSON once real tileset/block ids are wired up in phase 2.
    /// They are approximations, not exact reproductions: MapMode decides
    /// walls, shore and grass per tile / per collision cell with heights a
    /// single per-category value cannot match (see NOTES.md, review
    /// findings #1, #3-#6). Only the tree height is exact.
    /// </summary>
    public static class TileProfileDefaults
    {
        /// <summary>
        /// MapMode's declared WallHeightPx (MapMode.cs:23), in Game Boy world
        /// pixels. NOTE: that constant is dead code — nothing references it.
        /// Live wall heights come from SolidHeightPx, LowObstaclePx and the
        /// building-column code (review finding #3).
        /// </summary>
        public const float WallHeightPx = 16f;

        /// <summary>World pixels per block (MapMode.WorldPixelLocal = BaseBlock / 32f).</summary>
        public const float PixelsPerBlock = 32f;

        /// <summary>
        /// Pixels to blocks, matching MapMode's solid-height conversion:
        /// SolidHeightPx returns a pixel count and MapMode uses
        /// "sh * BaseBlock / 32f" (MapMode.cs:1274), i.e. px / 32 blocks.
        /// WallHeightPx (16 px) therefore becomes 16 / 32 = 0.5 blocks
        /// (0.15 m at BaseBlock = 0.30 m).
        /// </summary>
        public const float WallHeightBlocks = WallHeightPx / PixelsPerBlock;

        /// <summary>MapMode.TreeHeightBlocks; already expressed in blocks.</summary>
        public const float TreeHeightBlocks = 0.55f;

        /// <summary>Ordinary passable floor: flat, flush with the ground.</summary>
        public static readonly TileDescriptor GlobalDefault =
            new TileDescriptor
            {
                Geo = GeoKind.Flat,
                HeightBlocks = 0f,
                Layer = LayerKind.Floor,
                Solid = false,
                ScaleXZ = 1f,
                Alpha = 1f,
                Tint = TintKind.None,
            };

        /// <summary>
        /// Wall/solid obstacle: a box on the Solid layer at the wall height.
        /// Solid is true because MapMode renders these as blocking volumes;
        /// wall tiles are likewise absent from TilesetEntry.coll (passable).
        /// </summary>
        public static readonly TileDescriptor WallDefault =
            new TileDescriptor
            {
                Geo = GeoKind.Box,
                HeightBlocks = WallHeightBlocks,
                Layer = LayerKind.Solid,
                Solid = true,
                ScaleXZ = 1f,
                Alpha = 1f,
                Tint = TintKind.None,
            };

        /// <summary>
        /// Tree block: stacked sprite slices on the Tree layer, rising
        /// TreeHeightBlocks above the ground (quality 0/1 only; at quality 2
        /// tree blocks fall through to the solids path — finding #7).
        /// Solid is a walkability judgement call, not a lookup: coll holds
        /// TILE ids, so block ids cannot be checked against it (finding #6).
        /// </summary>
        public static readonly TileDescriptor TreeDefault =
            new TileDescriptor
            {
                Geo = GeoKind.StackedSprite,
                HeightBlocks = TreeHeightBlocks,
                Layer = LayerKind.Tree,
                Solid = true,
                ScaleXZ = 1f,
                Alpha = 1f,
                Tint = TintKind.None,
            };

        /// <summary>
        /// Water: the deep-water tile id (BakedTilesets.waterTile) sits on the
        /// Floor layer as a liquid, tinted with the water palette. It stays
        /// out of the Solids mesh today, so Solid is false.
        /// </summary>
        public static readonly TileDescriptor WaterDefault =
            new TileDescriptor
            {
                Geo = GeoKind.Liquid,
                HeightBlocks = 0f,
                Layer = LayerKind.Floor,
                Solid = false,
                ScaleXZ = 1f,
                Alpha = 1f,
                Tint = TintKind.Water,
            };

        /// <summary>
        /// Shore: the shore tile ids (BakedTilesets.shoreTiles[]) are flat
        /// floor. MapMode ALSO draws a 0.05-block lip for each shore tile in
        /// the Solids mesh, which this single descriptor cannot express
        /// (phase 2 needs a second descriptor or a lip field), and the
        /// "lighter shore tint" helper (TintWater) is dead code — live shore
        /// and water share one palette inside water blocks (finding #4).
        /// </summary>
        public static readonly TileDescriptor ShoreDefault =
            new TileDescriptor
            {
                Geo = GeoKind.Flat,
                HeightBlocks = 0f,
                Layer = LayerKind.Floor,
                Solid = false,
                ScaleXZ = 1f,
                Alpha = 1f,
                Tint = TintKind.Shore,
            };

        /// <summary>
        /// Grass: the tileset's grass TILE id (TilesetEntry.grass — a tile
        /// id, not a block id) becomes a crossed-quad tuft on the Grass layer
        /// where its collision cell is walkable. The same tile is also drawn
        /// in the Floor mesh, so grass occupies two layers today; this preset
        /// names only the tuft layer (finding #5). Grass is walkable, so
        /// Solid is false.
        /// </summary>
        public static readonly TileDescriptor GrassDefault =
            new TileDescriptor
            {
                Geo = GeoKind.Tuft,
                HeightBlocks = 0f,
                Layer = LayerKind.Grass,
                Solid = false,
                ScaleXZ = 1f,
                Alpha = 1f,
                Tint = TintKind.None,
            };
    }
}
