using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.Companion
{
    /// <summary>
    /// Option 1 model: the in-game front sprite (PikachuSprite, baked from
    /// the decomp PNG) extruded into a low-poly voxel figure. One merged
    /// mesh with vertex colors, single material, pivot at the feet.
    /// Palette = PAL_YELLOWMON vivid battle set (5-bit SGB -> 8-bit).
    /// </summary>
    public static class PikachuModel
    {
        public const float PixelSize = 0.008f; // 40px -> 0.32m tall
        const int DepthFull = 10;
        const int DepthEdge = 6;

        static readonly Color32 BodyYellow = new Color32(255, 255, 0, 255);
        static readonly Color32 ShadeOrange = new Color32(230, 115, 0, 255);
        static readonly Color32 OutlineBlack = new Color32(25, 25, 25, 255);
        static readonly Color32 CheekRed = new Color32(232, 50, 50, 255);
        static readonly Color32 EyeWhite = new Color32(245, 245, 245, 255);

        public static GameObject Build()
        {
            var go = new GameObject("PikachuBody");
            var mesh = BuildMesh();
            var filter = go.AddComponent<MeshFilter>();
            filter.mesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            // Custom/VoxelVC: Standard ignores vertex colors (rendered him
            // white and blown out).
            var mat = new Material(Shader.Find("Custom/VoxelVC"));
            renderer.material = mat;
            var collider = go.AddComponent<BoxCollider>();
            collider.center = mesh.bounds.center;
            collider.size = mesh.bounds.size;
            return go;
        }

        static Mesh BuildMesh()
        {
            string[] rows = PikachuSprite.Rows;
            int w = PikachuSprite.Width;
            int h = PikachuSprite.Height;

            // Depth per pixel: interior pixels full depth, silhouette edge
            // pixels shallower, so the figure reads puffy instead of slab.
            int[,] depth = new int[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (rows[y][x] == '.')
                        continue;
                    depth[x, y] = IsInterior(rows, w, h, x, y) ? DepthFull : DepthEdge;
                }
            }

            var verts = new List<Vector3>();
            var colors = new List<Color32>();
            var tris = new List<int>();
            float s = PixelSize;
            float x0 = -w * s * 0.5f;

            // Greedy row runs of same (color, depth) -> one box each.
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    char c = rows[y][x];
                    if (c == '.')
                    {
                        x++;
                        continue;
                    }
                    int x1 = x + 1;
                    while (x1 < w && rows[y][x1] == c && depth[x1, y] == depth[x, y])
                        x1++;
                    AddBox(verts, colors, tris, ColorOf(c),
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

        static bool IsInterior(string[] rows, int w, int h, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        return false;
                    if (rows[ny][nx] == '.')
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
                default: return BodyYellow;
            }
        }

        static void AddBox(List<Vector3> verts, List<Color32> colors, List<int> tris,
            Color32 color, float x, float y, float w, float h, float d)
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
            // +Z (face), -Z (back), +X, -X, +Y, -Y.
            Quad(verts, colors, tris, color, v001, v101, v111, v011);
            Quad(verts, colors, tris, color, v100, v000, v010, v110);
            Quad(verts, colors, tris, color, v101, v100, v110, v111);
            Quad(verts, colors, tris, color, v000, v001, v011, v010);
            Quad(verts, colors, tris, color, v011, v111, v110, v010);
            Quad(verts, colors, tris, color, v000, v100, v101, v001);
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
