using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.Map
{
    /// <summary>
    /// Battle-Pokemon voxel builder: the in-game front/back sprite art
    /// extruded into a chunky voxel figure (greedy row runs of same
    /// shade+depth), with vertex colors from the mon's palette. Paper
    /// pixels (enclosed white) build solid so bellies read. Battle mons
    /// only — overworld characters stay flat billboards.
    /// </summary>
    public static class MonVoxel
    {
        // P2: depth capped (was 10/6) and only the face (-Z, toward her once
        // MapMode turns the fighter) carries sprite colours; every other face
        // is the mon's body colour, so pixels can't sweep into stripes.
        const int DepthFull = 3;
        const int DepthEdge = 2;

        public static Mesh BuildMesh(byte[] shades, bool[] paper, int w, int h,
            Color32[] pal4, float s)
        {
            if (shades == null || shades.Length < w * h || pal4 == null || pal4.Length < 4)
                return null;
            // Rounded voxel mons: inflate the silhouette (VoxelInflate).
            int[,] depth = VoxelInflate.Depths(
                (x, y) => SolidAt(shades, paper, w, h, x, y), w, h);
            int count = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (depth[x, y] > 0)
                        count++;
            if (count == 0)
                return null;
            var verts = new List<Vector3>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            float x0 = -w * s * 0.5f;
            // Body colour = the palette's light shade (Gen 1: 0 white,
            // 1 light, 2 dark, 3 black) -- the mon's main tone.
            Color32 body = new Color32(pal4[1].r, pal4[1].g, pal4[1].b, 255);
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    int sh = shades[y * w + x] & 3;
                    bool isPaper = sh == 0 && paper != null && paper[y * w + x];
                    if (sh == 0 && !isPaper)
                    {
                        x++;
                        continue;
                    }
                    int x1 = x + 1;
                    while (x1 < w)
                    {
                        int sh2 = shades[y * w + x1] & 3;
                        bool paper2 = sh2 == 0 && paper != null && paper[y * w + x1];
                        if (sh2 != sh || paper2 != isPaper || depth[x1, y] != depth[x, y])
                            break;
                        x1++;
                    }
                    Color32 c = isPaper
                        ? new Color32(pal4[0].r, pal4[0].g, pal4[0].b, 255)
                        : pal4[sh];
                    AddBox(verts, colors, tris, c, body,
                        x0 + x * s, (h - 1 - y) * s,
                        (x1 - x) * s, s, depth[x, y] * s);
                    x = x1;
                }
            }
            var mesh = new Mesh();
            mesh.name = "MonVoxel";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; // inflated: many boxes
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Voxel figure from straight colours (row 0 = top). Transparent
        /// pixels enclosed by the outline are filled with <paramref name="fill"/>
        /// (Game Boy white is transparent in sprites: faces/shirts would be
        /// holes). Inflated like the battle mons; colours on the -Z face only,
        /// every other face is the figure's body colour.
        /// </summary>
        public static Mesh BuildFromColors(Color32[] px, int w, int h, float s, Color32 fill)
        {
            if (px == null || px.Length < w * h)
                return null;
            var solid = new bool[w * h];
            for (int i = 0; i < w * h; i++)
                solid[i] = px[i].a > 0;
            // Enclosed transparent pixels -> filled.
            var outside = new bool[w * h];
            var q = new Queue<int>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if ((x == 0 || y == 0 || x == w - 1 || y == h - 1) && !solid[y * w + x])
                    {
                        outside[y * w + x] = true;
                        q.Enqueue(y * w + x);
                    }
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                int x = i % w, y = i / w;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
                    int ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;
                    int j = ny * w + nx;
                    if (outside[j] || solid[j])
                        continue;
                    outside[j] = true;
                    q.Enqueue(j);
                }
            }
            var col = new Color32[w * h];
            var counts = new Dictionary<int, int>();
            for (int i = 0; i < w * h; i++)
            {
                if (solid[i])
                    col[i] = new Color32(px[i].r, px[i].g, px[i].b, 255);
                else if (!outside[i])
                {
                    col[i] = fill;
                    solid[i] = true;
                }
                if (!solid[i])
                    continue;
                Color32 c = col[i];
                if (c.r + c.g + c.b < 120)
                    continue; // outline black isn't the body colour
                int key = (c.r << 16) | (c.g << 8) | c.b;
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            Color32 body = fill;
            int best = -1;
            foreach (var kv in counts)
            {
                if (kv.Value > best)
                {
                    best = kv.Value;
                    body = new Color32((byte)(kv.Key >> 16), (byte)(kv.Key >> 8), (byte)kv.Key, 255);
                }
            }
            int[,] depth = VoxelInflate.Depths((x, y) => solid[y * w + x], w, h);
            var verts = new List<Vector3>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            float x0 = -w * s * 0.5f;
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    if (!solid[y * w + x])
                    {
                        x++;
                        continue;
                    }
                    Color32 c = col[y * w + x];
                    int x1 = x + 1;
                    while (x1 < w && solid[y * w + x1] && col[y * w + x1].Equals(c) && depth[x1, y] == depth[x, y])
                        x1++;
                    AddBox(verts, colors, tris, c, body, x0 + x * s, (h - 1 - y) * s,
                        (x1 - x) * s, s, depth[x, y] * s);
                    x = x1;
                }
            }
            if (verts.Count == 0)
                return null;
            var mesh = new Mesh();
            mesh.name = "FigureVoxel";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static bool SolidAt(byte[] shades, bool[] paper, int w, int h, int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h)
                return false;
            return (shades[y * w + x] & 3) != 0 || (paper != null && paper[y * w + x]);
        }

        static bool IsInterior(byte[] shades, bool[] paper, int w, int h, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!SolidAt(shades, paper, w, h, x + dx, y + dy))
                        return false;
                }
            }
            return true;
        }

        static void AddBox(List<Vector3> verts, List<Color32> colors, List<int> tris,
            Color32 color, Color32 side, float x, float y, float w, float h, float d)
        {
            float z0 = -d * 0.5f;
            float z1 = d * 0.5f;
            Vector3 v000 = new Vector3(x, y, z0);
            Vector3 v100 = new Vector3(x + w, y, z0);
            Vector3 v110 = new Vector3(x + w, y + h, z0);
            Vector3 v010 = new Vector3(x, y + h, z0);
            Vector3 v001 = new Vector3(x, y, z1);
            Vector3 v101 = new Vector3(x + w, y, z1);
            Vector3 v111 = new Vector3(x + w, y + h, z1);
            Vector3 v011 = new Vector3(x, y + h, z1);
            // +Z (back), -Z (face, toward her), +X, -X, +Y, -Y.
            Quad(verts, colors, tris, side, v001, v101, v111, v011);
            Quad(verts, colors, tris, color, v100, v000, v010, v110);
            Quad(verts, colors, tris, side, v101, v100, v110, v111);
            Quad(verts, colors, tris, side, v000, v001, v011, v010);
            Quad(verts, colors, tris, side, v011, v111, v110, v010);
            Quad(verts, colors, tris, side, v000, v100, v101, v001);
        }

        static void Quad(List<Vector3> verts, List<Color32> colors, List<int> tris,
            Color32 color, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);
            colors.Add(color);
            colors.Add(color);
            colors.Add(color);
            colors.Add(color);
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }
    }
}
