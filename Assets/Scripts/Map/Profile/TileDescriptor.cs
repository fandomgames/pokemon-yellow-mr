using System;

namespace PokemonYellowMR.Map.Profile
{
    /// <summary>How a tile is turned into geometry.</summary>
    public enum GeoKind
    {
        Flat = 0,
        Box = 1,
        StackedSprite = 2, // trees: horizontal sprite slices stacked vertically
        Tuft = 3,          // grass: crossed alpha-cut quads
        Liquid = 4,        // water: flat surface at its own top height
        Cylinder = 5,      // vertical prism: boulders, wells, posts
    }

    /// <summary>
    /// How HeightBlocks is interpreted. Contextual keeps MapMode's existing
    /// per-cell computed height (the wall default, preserving current
    /// behaviour exactly); Fixed makes HeightBlocks the height.
    /// </summary>
    public enum HeightMode
    {
        Contextual = 0,
        Fixed = 1,
    }

    /// <summary>
    /// The five mesh layers MapMode already builds, in the same order.
    /// One layer per existing MeshFilter: Floor, Solids, BoxBlobs,
    /// GrassTufts, TreeStacks.
    /// </summary>
    public enum LayerKind
    {
        Floor = 0,
        Solid = 1,
        Blob = 2,
        Grass = 3,
        Tree = 4,
    }

    /// <summary>Palette treatment applied to the tile's atlas cells.</summary>
    public enum TintKind
    {
        None = 0,
        Water = 1,
        Shore = 2,
    }

    /// <summary>
    /// One map-tile recipe. Plain public fields only: this type is a
    /// JsonUtility DTO, so no properties, dictionaries or constructors with
    /// arguments. Enum fields serialize as integers.
    /// HeightBlocks is measured in 0.30 m map blocks (the same unit as
    /// MapMode.TreeHeightBlocks), not in metres or pixels. It is a height
    /// above MapMode's own per-category base: it does not carry the ground
    /// slab (GroundSlabBlocks) or water-top (WaterTopBlocks) offsets, which
    /// stay in MapMode (review finding #8).
    /// </summary>
    [Serializable]
    public class TileDescriptor
    {
        public GeoKind Geo;
        public float HeightBlocks;
        public LayerKind Layer;

        /// <summary>
        /// True when the tile blocks movement: the walkability meaning that
        /// TilesetEntry.coll drives today (a tile is walkable when its id is
        /// in coll). Rendering category is carried by Geo and Layer alone;
        /// Solid does not select a mesh layer.
        /// </summary>
        public bool Solid;

        public TintKind Tint;

        /// <summary>
        /// Contextual (0) uses MapMode's existing computed height; Fixed (1)
        /// makes HeightBlocks the height. Defaults to Contextual (0).
        /// </summary>
        public HeightMode HeightMode;

        /// <summary>Footprint scale for Box/Cylinder; neutral = 1.</summary>
        public float ScaleXZ;

        /// <summary>Raise/lower, in blocks; neutral = 0.</summary>
        public float OffsetY;

        /// <summary>Quarter turns 0-3, Box only; neutral = 0.</summary>
        public int RotY;

        /// <summary>Depth offset within the diorama; neutral = 0.</summary>
        public float LayerShift;

        /// <summary>
        /// Neutral = 1. Schema only in this phase: the builder ignores
        /// Alpha.
        /// </summary>
        public float Alpha;

        /// <summary>Schema only for now: the builder ignores Flip.</summary>
        public bool Flip;

        /// <summary>Schema only for now: the builder ignores CastShadow.</summary>
        public bool CastShadow;
    }
}
