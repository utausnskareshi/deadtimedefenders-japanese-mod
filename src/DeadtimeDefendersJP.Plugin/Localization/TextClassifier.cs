namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 文字列を翻訳の対象にするかどうかを、中身の文字の種類から判定する。
    /// 画面の文字は毎フレームのように設定し直されることがあるため、1 回の走査で済む軽い判定にしている。
    /// </summary>
    public static class TextClassifier
    {
        /// <summary>
        /// 日本語（ひらがな・カタカナ・漢字・全角記号）の文字かどうか。
        /// これを含む文字列は「翻訳済み」とみなし、二重に翻訳しない。
        /// </summary>
        public static bool IsJapanese(char c)
        {
            return (c >= '　' && c <= '〿')    // 和文の記号と句読点（、。「」など）
                || (c >= '぀' && c <= 'ヿ')    // ひらがな・カタカナ
                || (c >= 'ㇰ' && c <= 'ㇿ')    // カタカナ拡張（小書きのカタカナ）
                || (c >= '㐀' && c <= '䶿')    // CJK 統合漢字 拡張 A
                || (c >= '一' && c <= '鿿')    // CJK 統合漢字
                || (c >= '豈' && c <= '﫿')    // CJK 互換漢字
                || (c >= '＀' && c <= '￯');   // 半角・全角形（全角英数や半角カナ）
        }

        /// <summary>ASCII の英字（A〜Z, a〜z）かどうか。</summary>
        public static bool IsAsciiLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        /// <summary>日本語の文字を 1 文字でも含むかどうか。</summary>
        public static bool ContainsJapanese(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (IsJapanese(text[i]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 翻訳を試みる価値がある文字列かどうか。
        /// 英字を 1 文字以上含み、日本語を 1 文字も含まない場合だけ true を返す
        /// （数字や記号だけの文字列や、すでに日本語になった文字列は対象外）。
        /// リッチテキストのタグ（&lt;color=#fff&gt; や &lt;sprite=3&gt; など）の中の英字は数えない。
        /// 弾数の「33 &lt;size=20&gt;/ 45&lt;/size&gt;」のように、毎フレーム変わる数字とタグだけの表示を照合しないため。
        /// </summary>
        public static bool ShouldTranslate(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            bool hasLetter = false;
            bool inTag = false;
            for (int i = 0; i < text!.Length; i++)
            {
                char c = text[i];
                if (IsJapanese(c))
                {
                    return false;
                }
                if (inTag)
                {
                    inTag = c != '>';
                    continue;
                }
                if (c == '<' && i + 1 < text.Length && IsTagStart(text[i + 1]))
                {
                    inTag = true;
                    continue;
                }
                if (!hasLetter && IsAsciiLetter(c))
                {
                    hasLetter = true;
                }
            }
            return hasLetter;
        }

        /// <summary>
        /// 「&lt;」の次の文字が、タグの書き出し（英字・閉じタグの「/」・色の「#」）かどうか。
        /// 「5 &lt; 10」のような不等号はタグとみなさない。
        /// </summary>
        private static bool IsTagStart(char c)
        {
            return IsAsciiLetter(c) || c == '/' || c == '#';
        }
    }
}
