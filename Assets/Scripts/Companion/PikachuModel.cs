using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.Companion
{
    /// <summary>
    /// Option 1 model: the in-game front sprite (PikachuSprite, baked from
    /// the decomp PNG) extruded into a low-poly voxel figure. One merged
    /// mesh with vertex colors, single material, pivot at the feet.
    /// Palette = PAL_YELLOWMON vivid battle set (5-bit SGB -> 8-bit).
    ///
    /// Scale convention (P1): the mesh is built ONCE in pixel units
    /// (1 unit = 1 sprite px, feet-centre pivot) and shared. Each instance
    /// gets its scale from the world it lives in: Build(metersPerPixel)
    /// puts that factor on the "Voxels" child, so the returned root keeps
    /// scale 1 for pose animation (offsets in meters, squash/stretch).
    /// </summary>
    public static class PikachuModel
    {
        /// <summary>Room companion: 40px -> 0.32m tall (unchanged since Phase 3).</summary>
        public const float PixelSize = 0.008f;
        /// <summary>Sprite frame height in px (the scale reference).</summary>
        public const int SpriteHeightPx = PikachuSprite.Height;
        static Mesh _sharedMesh;
        // P2: depth capped (was 10/6). Mostly seen head-on; sides are now
        // one body colour, so depth can no longer smear the face into stripes.
        const int DepthFull = 3;
        const int DepthEdge = 2;
        // Enclosed white pockets this small are eye highlights (stay white);
        // larger enclosed regions are body (authored yellow).
        const int HighlightMaxPx = 6;
        // Ear tips: the only places the side/back colour is black.
        const int EarTipMaxRow = 5;

        static readonly Color32 BodyYellow = new Color32(255, 255, 0, 255);
        static readonly Color32 ShadeYellow = new Color32(235, 200, 0, 255); // 'Y' strokes on the yellow body
        static readonly Color32 ShadeOrange = new Color32(230, 115, 0, 255);
        static readonly Color32 OutlineBlack = new Color32(25, 25, 25, 255);
        static readonly Color32 CheekRed = new Color32(232, 50, 50, 255);
        static readonly Color32 EyeWhite = new Color32(245, 245, 245, 255);

        /// <summary>The shared pixel-unit mesh (built on first use).</summary>
        public static Mesh SharedMesh
        {
            get
            {
                if (_sharedMesh == null)
                    _sharedMesh = BuildMesh();
                return _sharedMesh;
            }
        }

        /// <summary>
        /// One instance: root "PikachuBody" (scale 1, for poses) with a
        /// "Voxels" child carrying the shared mesh at metersPerPixel.
        /// </summary>
        public static GameObject Build(float metersPerPixel)
        {
            var go = new GameObject("PikachuBody");
            var vox = new GameObject("Voxels");
            vox.transform.SetParent(go.transform, false);
            vox.transform.localScale = Vector3.one * metersPerPixel;
            var mesh = SharedMesh;
            var filter = vox.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = vox.AddComponent<MeshRenderer>();
            // Custom/VoxelVC: Standard ignores vertex colors (rendered him
            // white and blown out).
            renderer.material = new Material(Shader.Find("Custom/VoxelVC"));
            var collider = vox.AddComponent<BoxCollider>();
            collider.center = mesh.bounds.center;
            collider.size = mesh.bounds.size;
            return go;
        }

        static Mesh BuildMesh()
        {
            string[] rows = PikachuSprite.Rows;
            int w = PikachuSprite.Width;
            int h = PikachuSprite.Height;

            // P2: the baked sprite is outline art -- the Game Boy body is
            // white ('.'), so skipping '.' built a hollow wireframe whose
            // strokes smeared into stripes through the depth. Classify every
            // '.': outside (4-connected to the border) stays empty; enclosed
            // body is filled with authored yellow; tiny pockets = eye white.
            char[,] px = Classify(rows, w, h);

            int[,] depth = new int[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (px[x, y] == '.')
                        continue;
                    depth[x, y] = IsInterior(px, w, h, x, y) ? DepthFull : DepthEdge;
                }
            }

            var verts = new List<Vector3>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            float s = 1f; // pixel units: 1 unit = 1 sprite px
            float x0 = -w * s * 0.5f;

            // Greedy row runs of same (front colour, side colour, depth).
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    char c = px[x, y];
                    if (c == '.')
                    {
                        x++;
                        continue;
                    }
                    Color32 side = SideColor(c, y);
                    int x1 = x + 1;
                    while (x1 < w && px[x1, y] == c && depth[x1, y] == depth[x, y] &&
                           SideColor(px[x1, y], y).Equals(side))
                        x1++;
                    AddBox(verts, colors, tris, ColorOf(c), side,
                        x0 + x * s, (h - 1 - y) * s, // top row = head
                        (x1 - x) * s, s, depth[x, y] * s);
                    x = x1;
                }
            }

            var mesh = new Mesh();
            mesh.name = "PikachuVoxel";
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); // flat faces: verts are per-face
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Sprite chars plus fills: 'B' = enclosed body (yellow), 'W' for
        /// enclosed pockets of at most HighlightMaxPx (eye highlights), '.'
        /// only for background reachable from the frame edge.
        /// </summary>
        static char[,] Classify(string[] rows, int w, int h)
        {
            var px = new char[w, h];
            var outside = new bool[w, h];
            var stack = new Stack<Vector2Int>();
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    px[x, y] = rows[y][x];
                    bool border = x == 0 || y == 0 || x == w - 1 || y == h - 1;
                    if (border && rows[y][x] == '.')
                    {
                        outside[x, y] = true;
                        stack.Push(new Vector2Int(x, y));
                    }
                }
            }
            Flood(rows, w, h, outside, stack);
            var seen = new bool[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (rows[y][x] != '.' || outside[x, y] || seen[x, y])
                        continue;
                    // One enclosed pocket: collect it, then pick its fill.
                    var cells = new List<Vector2Int>();
                    seen[x, y] = true;
                    stack.Push(new Vector2Int(x, y));
                    while (stack.Count > 0)
                    {
                        Vector2Int p = stack.Pop();
                        cells.Add(p);
                        foreach (Vector2Int d in Dirs)
                        {
                            int nx = p.x + d.x, ny = p.y + d.y;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                                continue;
                            if (seen[nx, ny] || rows[ny][nx] != '.')
                                continue;
                            seen[nx, ny] = true;
                            stack.Push(new Vector2Int(nx, ny));
                        }
                    }
                    char fill = cells.Count <= HighlightMaxPx ? 'W' : 'B';
                    foreach (Vector2Int p in cells)
                        px[p.x, p.y] = fill;
                }
            }
            return px;
        }

        static readonly Vector2Int[] Dirs =
            { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

        static void Flood(string[] rows, int w, int h, bool[,] mark, Stack<Vector2Int> stack)
        {
            while (stack.Count > 0)
            {
                Vector2Int p = stack.Pop();
                foreach (Vector2Int d in Dirs)
                {
                    int nx = p.x + d.x, ny = p.y + d.y;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;
                    if (mark[nx, ny] || rows[ny][nx] != '.')
                        continue;
                    mark[nx, ny] = true;
                    stack.Push(new Vector2Int(nx, ny));
                }
            }
        }

        /// <summary>Side/top/back colour: body yellow, black only at the ear tips.</summary>
        static Color32 SideColor(char c, int y)
        {
            if (y <= EarTipMaxRow && (c == 'K' || c == 'O'))
                return OutlineBlack;
            return BodyYellow;
        }

        static bool IsInterior(char[,] px, int w, int h, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        return false;
                    if (px[nx, ny] == '.')
                        return false;
                }
            }
            return true;
        }

        static Color32 ColorOf(char c)
        {
            switch (c)
            {
                case 'O': return ShadeOrange;
                case 'K': return OutlineBlack;
                case 'R': return CheekRed;
                case 'W': return EyeWhite;
                case 'Y': return ShadeYellow;
                default: return BodyYellow; // 'B' enclosed body
            }
        }

        static void AddBox(List<Vector3> verts, List<Color32> colors, List<int> tris,
            Color32 color, Color32 side, float x, float y, float w, float h, float d)
        {
            // Centered in Z so the sprite plane runs through the middle.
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
            // Sprite colour on the face only; every other face is the body
            // colour, so no pixel is swept through the depth (P2 stripes).
            // +Z (face, toward her), -Z (back), +X, -X, +Y, -Y.
            Quad(verts, colors, tris, color, v001, v101, v111, v011);
            Quad(verts, colors, tris, side, v100, v000, v010, v110);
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
