using System;
using System.Text;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// リッチテキストの色指定タグ（&lt;color=…&gt;語&lt;/color&gt;）の中の英語だけを訳す。
    /// <para>
    /// 会話文では、ゲームが {THE_DEADTIME} や {EPIC} のような目印を、色付きの英単語
    /// （例: &lt;color=#CEF352&gt;DEADTIME&lt;/color&gt;）に置き換えてから表示する。
    /// 訳文の目印はそのまま残しておき、置き換え後に色タグの中の英単語だけを日本語にすることで、
    /// ゲームの色指定の処理を書き写さずに済ませている。
    /// </para>
    /// </summary>
    public static class ColorSpanTranslator
    {
        private const string OpenTag = "<color=";
        private const string CloseTag = "</color>";

        /// <summary>
        /// 色タグの中身を訳す。中身が英字を含み、日本語を含まず、入れ子のタグも無い場合だけ <paramref name="translate"/> に渡す。
        /// </summary>
        /// <param name="text">対象の文字列</param>
        /// <param name="translate">英語の語を受け取り、訳せたら訳文を、訳せなければ null を返す関数</param>
        /// <returns>訳した文字列（何も訳さなかった場合は元のインスタンス）</returns>
        public static string Translate(string text, Func<string, string?> translate)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }
            if (translate == null)
            {
                throw new ArgumentNullException(nameof(translate));
            }

            StringBuilder? builder = null;
            int copied = 0;
            int search = 0;
            while (search < text.Length)
            {
                int open = text.IndexOf(OpenTag, search, StringComparison.OrdinalIgnoreCase);
                if (open < 0)
                {
                    break;
                }
                int innerStart = text.IndexOf('>', open + OpenTag.Length);
                if (innerStart < 0)
                {
                    break;
                }
                innerStart++;
                int close = text.IndexOf(CloseTag, innerStart, StringComparison.OrdinalIgnoreCase);
                if (close < 0)
                {
                    break;
                }

                string inner = text.Substring(innerStart, close - innerStart);
                if (inner.IndexOf('<') < 0 && TextClassifier.ShouldTranslate(inner))
                {
                    string? translated = translate(inner);
                    if (translated != null && !string.Equals(translated, inner, StringComparison.Ordinal))
                    {
                        builder ??= new StringBuilder(text.Length + 16);
                        builder.Append(text, copied, innerStart - copied);
                        builder.Append(translated);
                        copied = close;
                    }
                }
                search = close + CloseTag.Length;
            }

            if (builder == null)
            {
                return text;
            }
            builder.Append(text, copied, text.Length - copied);
            return builder.ToString();
        }
    }
}
