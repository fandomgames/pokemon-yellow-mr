namespace PokemonYellowMR.Map
{
    /// <summary>
    /// Red's facing-down overworld frame (16x16, gfx/sprites/red.2bpp). Pixels live in Resources/MapData/red_sprite.txt (one row per line,
    /// row 0 = TOP; W light, R red, K outline, . transparent), baked locally from the pret pokeyellow decomp
    /// and kept OUT of git (Nintendo art is not redistributed). Missing file
    /// = blank sprite plus one warning, so a fresh clone still compiles and
    /// runs; bake the data from your own pokeyellow checkout to see it.
    /// </summary>
    internal static class RedSprite
    {
        public const int Width = 16;
        public const int Height = 16;
        static string[] _rows;

        public static string[] Rows => _rows ?? (_rows = Load());

        static string[] Load()
        {
            var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>("MapData/red_sprite");
            var rows = new string[Height];
            string[] lines = asset != null ? asset.text.Replace("\r", "").Split('\n') : new string[0];
            for (int y = 0; y < Height; y++)
            {
                string l = y < lines.Length ? lines[y] : "";
                rows[y] = l.Length >= Width ? l.Substring(0, Width) : l.PadRight(Width, '.');
            }
            if (asset == null)
                UnityEngine.Debug.LogWarning("[RedSprite] Resources/MapData/red_sprite.txt missing: sprite is blank (bake it from pokeyellow).");
            return rows;
        }
    }
}
