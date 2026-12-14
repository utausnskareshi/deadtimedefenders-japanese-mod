using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>SHA-256 の計算。結果は小文字の 16 進文字列で統一する。</summary>
    public static class Hashing
    {
        /// <summary>バイト列の SHA-256。</summary>
        public static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        /// <summary>ファイルの SHA-256。</summary>
        public static string Sha256HexOfFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        /// <summary>バイト列を小文字の 16 進文字列にする（カルチャに左右されないよう書式を固定する）。</summary>
        private static string ToHex(byte[] hash)
        {
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            foreach (byte value in hash)
            {
                builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }
    }
}
