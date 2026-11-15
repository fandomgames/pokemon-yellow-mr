using System.Collections.Generic;
using UnityEngine;

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Pixel-art hand cursor in Game Boy 4-shade style: a chunky voxel
    /// mitten that marks the tracked pinch point while grabbing. Same
    /// palette-texture technique as RedModel; every face double-wound.
    /// </summary>
    public static class PixelHand
    {
        static readonly Color32 C0 = new Color32(224, 248, 208, 255);
        static readonly Color32 C1 = new Color32(136, 192, 112, 255);
        static readonly Color32 C2 = new Color32(52, 104, 86, 255);
        static readonly Color32 C3 = new Color32(8, 24, 32, 255);

        static readonly string[] Rows = new string[]
        {
            "..KKK..",
            ".KWWWK.",
            "KWWWWWK",
            "KWLLWWK",
            "KWLLWWK",
            ".KWLWK.",
            ".KWLWK.",
            "..KKK..",
        };

        public static GameObject Build(float pixelSize = 0.01f)
        {
            var go = new GameObject("PixelHand");
            var mesh = BuildMesh(pixelSize);
            var filter = go.AddComponent<MeshFilter>();
            filter.mesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Unlit/Texture"));
            mat.mainTexture = PaletteTexture();
            renderer.material = mat;
            return go;
        }

        static Texture2D PaletteTexture()
        {
            var cols = new Color32[] { C0, Shade(C0), C1, Shade(C1), C2, Shade(C2), C3, Shade(C3) };
            var tex = new Texture2D(8, 1, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            tex.SetPixels32(cols);
            tex.Apply(false);
            return tex;
        }

        static Color32 Shade(Color32 c)
        {
            return new Color32((byte)(c.r * 0.7f), (byte)(c.g * 0.7f), (byte)(c.b * 0.7f), 255);
        }

        static float UvOf(char c, bool top)
        {
            int i = c == 'W' ? 0 : c == 'L' ? 1 : c == 'D' ? 2 : 3;
            return (i * 2f + (top ? 0.5f : 1.5f)) / 8f;
        }

        static Mesh BuildMesh(float s)
        {
            int w = 7;
            int h = Rows.Length;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float x0 = -w * s * 0.5f;
            float depth = 2f * s;
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    char c = Rows[y][x];
                    if (c == '.')
                    {
                        x++;
                        continue;
                    }
                    int x1 = x + 1;
                    while (x1 < w && Rows[y][x1] == c)
                        x1++;
                    AddBox(verts, uvs, tris, c,
                        x0 + x * s, (h - 1 - y) * s, (x1 - x) * s, s, depth);
                    x = x1;
                }
            }
            var mesh = new Mesh();
            mesh.name = "PixelHandVoxel";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void AddBox(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            char c, float x, float y, float w, float h, float d)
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
            Quad(verts, uvs, tris, UvOf(c, true), v011, v111, v110, v010);
            Quad(verts, uvs, tris, UvOf(c, false), v001, v101, v111, v011);
            Quad(verts, uvs, tris, UvOf(c, false), v100, v000, v010, v110);
            Quad(verts, uvs, tris, UvOf(c, false), v101, v100, v110, v111);
            Quad(verts, uvs, tris, UvOf(c, false), v000, v001, v011, v010);
            Quad(verts, uvs, tris, UvOf(c, false), v000, v100, v101, v001);
        }

        static void Quad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
            float u, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);
            var uv = new Vector2(u, 0.5f);
            uvs.Add(uv);
            uvs.Add(uv);
            uvs.Add(uv);
            uvs.Add(uv);
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }
    }
}
