using System;
using System.Security.Cryptography;

namespace PokemonYellowMR.Emulator
{
    /// <summary>
    /// ROM identity gate. The app boots ONLY the owner's own
    /// Pokemon Yellow (USA/Europe) ROM, verified by SHA-1.
    /// </summary>
    public static class RomLoader
    {
        public const string ExpectedFileName = "pokemon_yellow.gb";
        public const string ExpectedSha1 = "cc7d03262ebfaf2f06772c1a480c7d9d5f4a38e1";

        // Phase 6: custom ROM slot (Pallet Studio rebuilds). The verified
        // path above stays the default and stays strict.
        public const string CustomFileName = "pokemon_yellow_custom.gb";
        public const int CustomSize = 1048576;
        public const string CustomModLabel = "Custom ROM \u2014 your Pallet Studio build";

        /// <summary>
        /// Validates a rebuilt Yellow ROM WITHOUT the hash gate: title,
        /// size, and both header checksums. Returns false + reason on failure.
        /// </summary>
        public static bool ValidateCustomRom(byte[] rom, out string err)
        {
            err = "";
            if (rom == null || rom.Length == 0)
            {
                err = "file is empty.";
                return false;
            }
            if (rom.Length != CustomSize)
            {
                err = $"wrong size ({rom.Length} bytes, expected {CustomSize}).";
                return false;
            }
            const string wantTitle = "POKEMON YELLOW";
            for (int i = 0; i < wantTitle.Length; i++)
            {
                if (rom[0x134 + i] != wantTitle[i])
                {
                    err = "not a Pok\u00e9mon Yellow header (title mismatch).";
                    return false;
                }
            }
            int x = 0;
            for (int i = 0x134; i <= 0x14C; i++)
                x = (x - rom[i] - 1) & 0xFF;
            if (x != rom[0x14D])
            {
                err = "bad header checksum (corrupt build?).";
                return false;
            }
            long sum = 0;
            for (int i = 0; i < rom.Length; i++)
            {
                if (i == 0x14E || i == 0x14F)
                    continue;
                sum += rom[i];
            }
            int global = (int)(sum & 0xFFFF);
            int filed = (rom[0x14E] << 8) | rom[0x14F];
            if (global != filed)
            {
                err = "bad global checksum (corrupt build?).";
                return false;
            }
            return true;
        }

        public static string ComputeSha1(byte[] data)
        {
            using (var sha1 = new SHA1Managed())
            {
                byte[] hash = sha1.ComputeHash(data);
                var sb = new System.Text.StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                    sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool VerifyHash(byte[] data, out string actual)
        {
            actual = ComputeSha1(data);
            return string.Equals(actual, ExpectedSha1, StringComparison.OrdinalIgnoreCase);
        }
    }
}
