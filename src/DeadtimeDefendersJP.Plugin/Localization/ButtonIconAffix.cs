namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 文の前後に付いたボタンのアイコン（TextMeshPro の &lt;sprite=…&gt; タグ）を見分ける。
    /// <para>
    /// ゲームは操作説明の表示を「"{sprite} " + 文言」のように組み立て、{sprite} を押すボタンのアイコン
    /// （&lt;sprite=24&gt; や、2 つのボタンを並べた &lt;sprite=1&gt;+&lt;sprite=2&gt; など）に置き換えてから表示する。
    /// アイコンの番号は操作の割り当てや機器（キーボード・コントローラー）で変わるため、
    /// 前後のアイコンを除いた文言だけを訳し、アイコンは元の位置に戻せるよう、文言の範囲を求める。
    /// </para>
    /// </summary>
    public static class ButtonIconAffix
    {
        /// <summary>アイコンのタグの書き出し（大文字・小文字は区別しない）。</summary>
        private const string SpriteTagStart = "<sprite";

        /// <summary>
        /// text の [start, end) の範囲から、先頭と末尾に続くアイコン（と、その間の空白・「+」）を除いた文言の範囲を求める。
        /// </summary>
        /// <param name="text">対象の文字列</param>
        /// <param name="start">調べる範囲の先頭</param>
        /// <param name="end">調べる範囲の末尾の次の位置</param>
        /// <param name="coreStart">アイコンを除いた文言の先頭</param>
        /// <param name="coreEnd">アイコンを除いた文言の末尾の次の位置</param>
        /// <returns>前後どちらかにアイコンがあり、除いた後に文言が残る場合は true</returns>
        public static bool TryFindCore(string text, int start, int end, out int coreStart, out int coreEnd)
        {
            coreStart = start;
            coreEnd = end;
            if (text == null || start < 0 || end > text.Length || start >= end)
            {
                return false;
            }

            // 先頭側: 「<sprite…>」の後に、「+」でつないだ次のアイコンや空白が続く限り読み進める
            int head = start;
            while (StartsWithSpriteTag(text, head, end))
            {
                int close = text.IndexOf('>', head, end - head);
                if (close < 0)
                {
                    break; // 閉じていないタグは文字として表示されるので、アイコンとはみなさない
                }
                head = close + 1;
                if (head < end && text[head] == '+' && StartsWithSpriteTag(text, head + 1, end))
                {
                    head++;
                }
                head = SkipWhitespaceForward(text, head, end);
            }

            // 末尾側: 「…>」で終わり、そのタグが「<sprite」で始まる限り読み戻す
            int tail = end;
            while (tail > head && text[tail - 1] == '>')
            {
                int open = text.LastIndexOf('<', tail - 1, tail - head);
                if (open < 0 || !StartsWithSpriteTag(text, open, tail))
                {
                    break;
                }
                tail = open;
                if (tail - 1 > head && text[tail - 1] == '+' && text[tail - 2] == '>')
                {
                    tail--; // 「<sprite=1>+<sprite=2>」の「+」（前のタグは次の周回で除く）
                }
                tail = SkipWhitespaceBackward(text, head, tail);
            }

            if ((head == start && tail == end) || head >= tail)
            {
                return false; // アイコンが無い、またはアイコンだけの文字列
            }
            coreStart = head;
            coreEnd = tail;
            return true;
        }

        /// <summary>
        /// 文字列がボタンの絵のタグ（&lt;sprite…&gt;）だけでできているか（タグの間の「+」と空白は認める。タグは 1 つ以上必要）。
        /// ひな形の「{sprite}」の枠に当てはめてよいかの判断に使う（ゲームはこの枠を必ずボタンの絵のタグに置き換えるため、
        /// 「GO BACK」の「GO」のような英語の語を「{sprite} BACK」の枠に当てはめて「GO 戻る」としないようにする）。
        /// </summary>
        /// <param name="text">差し込み枠の中身</param>
        public static bool IsSpriteTagsOnly(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            int index = 0;
            int tags = 0;
            while (index < text.Length)
            {
                char c = text[index];
                if (c == '+' || TextKey.IsAsciiWhitespace(c))
                {
                    index++;
                    continue;
                }
                if (!StartsWithSpriteTag(text, index, text.Length))
                {
                    return false;
                }
                int close = text.IndexOf('>', index);
                if (close < 0)
                {
                    return false; // 閉じていないタグは文字として表示されるので、ボタンの絵とはみなさない
                }
                tags++;
                index = close + 1;
            }
            return tags > 0;
        }

        /// <summary>text の index の位置から「&lt;sprite」が始まるか（end を越えて読まない）。</summary>
        private static bool StartsWithSpriteTag(string text, int index, int end)
        {
            if (index < 0 || index + SpriteTagStart.Length > end)
            {
                return false;
            }
            for (int i = 0; i < SpriteTagStart.Length; i++)
            {
                if (TextKey.FoldCase(text[index + i]) != TextKey.FoldCase(SpriteTagStart[i]))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>index から end の手前まで、ASCII の空白を前向きに読み飛ばした位置を返す。</summary>
        private static int SkipWhitespaceForward(string text, int index, int end)
        {
            while (index < end && TextKey.IsAsciiWhitespace(text[index]))
            {
                index++;
            }
            return index;
        }

        /// <summary>index の直前から start まで、ASCII の空白を後ろ向きに読み飛ばした位置（空白の先頭）を返す。</summary>
        private static int SkipWhitespaceBackward(string text, int start, int index)
        {
            while (index > start && TextKey.IsAsciiWhitespace(text[index - 1]))
            {
                index--;
            }
            return index;
        }
    }
}
