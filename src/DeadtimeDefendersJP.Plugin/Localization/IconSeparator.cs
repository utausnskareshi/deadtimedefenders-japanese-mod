namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// ゲームが 2 つのボタンの絵（&lt;sprite=…&gt;）の間に入れる英語の「 or 」を、日本語の文の中だけ「／」にする。
    /// <para>
    /// 会話文の {Attack} は、キーボードとマウスの両方に割り当てがあると「[マウスの絵] or [キーの絵]」に置き換えられる。
    /// この「 or 」は訳文に目印を残して訳した後でゲームが付け足すため、翻訳データでは訳せない。
    /// 英語のままの文（訳せなかった文）には手を加えない。
    /// </para>
    /// </summary>
    public static class IconSeparator
    {
        /// <summary>ゲームが付け足す区切り（前のタグの「&gt;」と次のタグの「&lt;」の間）。</summary>
        private const string EnglishSeparator = "> or <";

        /// <summary>日本語の文で使う区切り。</summary>
        private const string JapaneseSeparator = ">／<";

        /// <summary>
        /// 文が日本語を含む場合だけ、タグの間の「 or 」を「／」に置き換える。
        /// 置き換えるものが無ければ、同じインスタンスを返す。
        /// </summary>
        public static string Translate(string? text)
        {
            if (string.IsNullOrEmpty(text) || text!.IndexOf(EnglishSeparator, System.StringComparison.Ordinal) < 0 || !TextClassifier.ContainsJapanese(text))
            {
                return text ?? string.Empty;
            }
            return text.Replace(EnglishSeparator, JapaneseSeparator);
        }
    }
}
