using System;
using UnityEngine;

namespace PokemonYellowMR.Map
{
    /// <summary>
    /// Rounded voxel mons: "inflates" a 2D sprite silhouette into a rounded
    /// body. Each solid pixel's thickness follows a circular profile of its
    /// distance to the outline: thin at the edge, full thickness once it is
    /// RoundRadius pixels inside. Boxes stay voxels (stepped terraces), and
    /// the VoxelVC key light shades the steps so the body reads as round.
    /// Only the front face carries sprite colours (P2), so depth cannot
    /// smear the sprite into stripes.
    /// </summary>
    public static class VoxelInflate
    {
        /// <summary>Rounding radius as a fraction of the sprite's shorter side.</summary>
        public const float RadiusFrac = 0.18f;
        public const int MinDepth = 2;

        /// <summary>Per-pixel depth (in pixels; 0 = empty).</summary>
        public static int[,] Depths(Func<int, int, bool> solid, int w, int h)
        {
            // Chamfer distance (1, sqrt2) from each solid pixel to the
            // nearest empty pixel or the frame edge.
            const float Big = 1e6f;
            const float D1 = 1f;
            const float D2 = 1.41421356f;
            var dist = new float[w, h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    dist[x, y] = solid(x, y) ? Big : 0f;
            Func<int, int, float> at = (x, y) =>
                (x < 0 || y < 0 || x >= w || y >= h) ? 0f : dist[x, y];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (dist[x, y] == 0f)
                        continue;
                    float d = dist[x, y];
                    d = Mathf.Min(d, at(x - 1, y) + D1);
                    d = Mathf.Min(d, at(x, y - 1) + D1);
                    d = Mathf.Min(d, at(x - 1, y - 1) + D2);
                    d = Mathf.Min(d, at(x + 1, y - 1) + D2);
                    dist[x, y] = d;
                }
            }
            for (int y = h - 1; y >= 0; y--)
            {
                for (int x = w - 1; x >= 0; x--)
                {
                    if (dist[x, y] == 0f)
                        continue;
                    float d = dist[x, y];
                    d = Mathf.Min(d, at(x + 1, y) + D1);
                    d = Mathf.Min(d, at(x, y + 1) + D1);
                    d = Mathf.Min(d, at(x + 1, y + 1) + D2);
                    d = Mathf.Min(d, at(x - 1, y + 1) + D2);
                    dist[x, y] = d;
                }
            }

            float r = Mathf.Max(2f, Mathf.Min(w, h) * RadiusFrac);
            var depth = new int[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (dist[x, y] <= 0f)
                        continue;
                    // Distance from the pixel centre to the outline.
                    float d = Mathf.Min(dist[x, y] - 0.5f, r);
                    float half = Mathf.Sqrt(Mathf.Max(0f, r * r - (r - d) * (r - d)));
                    depth[x, y] = Mathf.Max(MinDepth, Mathf.RoundToInt(2f * half));
                }
            }
            return depth;
        }
    }
}
