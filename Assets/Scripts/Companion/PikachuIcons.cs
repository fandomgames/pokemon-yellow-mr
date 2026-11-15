using UnityEngine;

namespace PokemonYellowMR.Companion
{
    /// <summary>
    /// Code-drawn pixel icons for expressions (hearts, angry bolt, sparkle,
    /// sweat drop). Original 8x8-ish pixel art in the voxel aesthetic,
    /// using the decomp's gfx/pikachu/*.png as reference — not its pixels.
    /// Shown on billboards above Pikachu by PikachuCompanion.
    /// </summary>
    public static class PikachuIcons
    {
        public static Texture2D Heart()
        {
            string[] rows = {
                ".RR..RR.",
                "RRRRRRR.",
                "RRRRRRR",
                ".RRRRR.",
                "..RRR..",
                "...R...",
            };
            return Paint(rows, new Color32(255, 60, 90, 255));
        }

        public static Texture2D AngryBolt()
        {
            string[] rows = {
                "..YY...",
                "...YY..",
                "RRRRRR",
                ".RRRR.",
                "..YY...",
                ".YY....",
                ".Y.....",
            };
            // Two-tone: R = red bolt core, Y = yellow crackle.
            var tex = Blank(6, 7);
            for (int y = 0; y < rows.Length; y++)
            {
                for (int x = 0; x < rows[y].Length; x++)
                {
                    char c = rows[y][x];
                    if (c == 'R')
                        tex.SetPixel(x, rows.Length - 1 - y, new Color32(255, 40, 30, 255));
                    else if (c == 'Y')
                        tex.SetPixel(x, rows.Length - 1 - y, new Color32(255, 220, 40, 255));
                }
            }
            tex.Apply(false);
            return tex;
        }

        public static Texture2D Sparkle()
        {
            string[] rows = {
                "...W...",
                "...W...",
                ".WWWWW.",
                "WWWWWWW",
                ".WWWWW.",
                "...W...",
                "...W...",
            };
            return Paint(rows, new Color32(255, 255, 220, 255));
        }

        public static Texture2D Sweat()
        {
            string[] rows = {
                "..B...",
                ".BBB..",
                ".BBB..",
                "BBBBB.",
                "BBBBB.",
                ".BBB..",
            };
            return Paint(rows, new Color32(120, 200, 255, 255));
        }

        static Texture2D Paint(string[] rows, Color32 ink)
        {
            int w = 0;
            foreach (string r in rows)
                w = Mathf.Max(w, r.Length);
            var tex = Blank(w, rows.Length);
            for (int y = 0; y < rows.Length; y++)
            {
                for (int x = 0; x < rows[y].Length; x++)
                {
                    char c = rows[y][x];
                    if (c != '.')
                        tex.SetPixel(x, rows.Length - 1 - y, ink);
                }
            }
            tex.Apply(false);
            return tex;
        }

        static Texture2D Blank(int w, int h)
        {
            var tex = new Texture2D(w, Mathf.Max(1, h), TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            var clear = new Color32[w * tex.height];
            for (int i = 0; i < clear.Length; i++)
                clear[i] = new Color32(0, 0, 0, 0);
            tex.SetPixels32(clear);
            return tex;
        }
    }
}
