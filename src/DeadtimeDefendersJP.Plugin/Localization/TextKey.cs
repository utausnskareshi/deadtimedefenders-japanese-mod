using System.Globalization;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 翻訳データの照合キー（ハッシュ値）を作る規則。
    /// <para>
    /// 翻訳データには英語の原文そのものを持たせず、原文から計算したハッシュ値だけを持たせる。
    /// こうすることで、リポジトリや配布 zip にゲームの文章（著作物）を含めずに済む。
    /// </para>
    /// <para>
    /// 規則（tools/ 側の Python スクリプトと完全に一致させること）:
    /// <list type="number">
    /// <item>改行コードの CR（\r）を取り除く。</item>
    /// <item>ASCII の英小文字 a〜z だけを大文字にする（ゲームは表示時に ToUpper することが多いため、大文字・小文字を区別しない）。</item>
    /// <item>UTF-16 のコード単位ごとに FNV-1a 64bit でハッシュ値を計算する。</item>
    /// </list>
    /// 文全体の照合（完全一致）では、さらに前後の ASCII 空白を取り除いてから計算する。
    /// </para>
    /// </summary>
    public static class TextKey
    {
        /// <summary>FNV-1a 64bit の初期値（オフセット基底）。</summary>
        public const ulong FnvOffsetBasis = 14695981039346656037UL;

        /// <summary>FNV-1a 64bit の乗数（FNV 素数）。</summary>
        public const ulong FnvPrime = 1099511628211UL;

        /// <summary>完全一致の翻訳 ID の接頭辞。</summary>
        public const char ExactIdPrefix = 'x';

        /// <summary>
        /// 大文字・小文字の違いを吸収するため、ASCII の英小文字だけを大文字にする。
        /// （ASCII 以外の文字は変えない。文化圏による大文字化の違いを持ち込まないため。）
        /// </summary>
        public static char FoldCase(char c)
        {
            return c >= 'a' && c <= 'z' ? (char)(c - ('a' - 'A')) : c;
        }

        /// <summary>ASCII の空白文字（スペース・タブ・改行・CR・改ページ・垂直タブ）かどうか。</summary>
        public static bool IsAsciiWhitespace(char c)
        {
            return c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\f' || c == '\v';
        }

        /// <summary>
        /// 文字列の一部（start から length 文字）のハッシュ値を計算する。
        /// 呼び出し側で CR を取り除いておくこと（ここでは大文字化だけを行う）。
        /// </summary>
        public static ulong Hash(string text, int start, int length)
        {
            ulong hash = FnvOffsetBasis;
            int end = start + length;
            for (int i = start; i < end; i++)
            {
                // UTF-16 のコード単位（16bit）をそのまま混ぜ込む
                hash ^= FoldCase(text[i]);
                hash *= FnvPrime;
            }
            return hash;
        }

        /// <summary>文字列全体のハッシュ値を計算する（CR の除去は呼び出し側で行う）。</summary>
        public static ulong Hash(string text)
        {
            return Hash(text, 0, text.Length);
        }

        /// <summary>CR（\r）を取り除く。含まれていなければ同じインスタンスを返す（無駄な文字列の生成を避ける）。</summary>
        public static string RemoveCarriageReturns(string text)
        {
            return text.IndexOf('\r') < 0 ? text : text.Replace("\r", string.Empty);
        }

        /// <summary>
        /// 前後の ASCII 空白を除いた範囲を求める。
        /// 空白だけの文字列なら start == end になる。
        /// </summary>
        /// <param name="text">対象の文字列</param>
        /// <param name="start">空白を除いた先頭の位置</param>
        /// <param name="end">空白を除いた末尾の次の位置</param>
        public static void TrimRange(string text, out int start, out int end)
        {
            start = 0;
            end = text.Length;
            while (start < end && IsAsciiWhitespace(text[start]))
            {
                start++;
            }
            while (end > start && IsAsciiWhitespace(text[end - 1]))
            {
                end--;
            }
        }

        /// <summary>
        /// 英語の原文から、完全一致の照合に使うハッシュ値を計算する
        /// （CR を除去し、前後の空白を除いてから計算する）。
        /// </summary>
        public static ulong ExactHash(string english)
        {
            string text = RemoveCarriageReturns(english);
            TrimRange(text, out int start, out int end);
            return Hash(text, start, end - start);
        }

        /// <summary>英語の原文から、完全一致の翻訳 ID（"x" + 16 桁の 16 進数）を作る。</summary>
        public static string ExactId(string english)
        {
            return ExactIdPrefix + FormatHash(ExactHash(english));
        }

        /// <summary>ハッシュ値を 16 桁の 16 進数（小文字・ゼロ埋め）で表す。</summary>
        public static string FormatHash(ulong hash)
        {
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 16 進数の文字列をハッシュ値として読み取る。
        /// 大文字・小文字のどちらも受け付けるが、桁数はちょうど 16 桁に限る（書き間違いを見逃さないため）。
        /// </summary>
        public static bool TryParseHash(string text, int start, int length, out ulong hash)
        {
            hash = 0;
            if (length != 16 || start < 0 || start + length > text.Length)
            {
                return false;
            }
            // 途中で失敗したときに読みかけの値を返さないよう、手元の変数で組み立ててから渡す
            ulong value = 0;
            for (int i = start; i < start + length; i++)
            {
                int digit = HexDigitValue(text[i]);
                if (digit < 0)
                {
                    return false;
                }
                value = (value << 4) | (uint)digit;
            }
            hash = value;
            return true;
        }

        /// <summary>16 進数の 1 桁の値。16 進数の文字でなければ -1。</summary>
        private static int HexDigitValue(char c)
        {
            if (c >= '0' && c <= '9')
            {
                return c - '0';
            }
            if (c >= 'a' && c <= 'f')
            {
                return c - 'a' + 10;
            }
            if (c >= 'A' && c <= 'F')
            {
                return c - 'A' + 10;
            }
            return -1;
        }
    }
}
