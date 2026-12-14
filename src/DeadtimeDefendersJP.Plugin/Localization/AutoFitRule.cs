namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 日本語の文が枠に収まらず省略（「…」や切り捨て）されたときに、文字を縮めて全文を表示するかどうかと、縮める範囲を決める。
    /// <para>
    /// ゲームの英語フォントは横幅の狭い字形なのに対し、日本語は 1 文字の幅が広い。
    /// そのため、図鑑の名前や項目名のように枠の幅が決まった表示では、訳文が枠からはみ出して「シェルショック…」のように省略されることがある。
    /// 名前は多くの画面で共通に使われるため訳文だけでは短くしきれない。そこで、実際に省略が起きた部品だけ、
    /// TextMeshPro の自動縮小（Auto Size）を有効にして文字を縮める。ここではその判断だけを行う（Unity に依存しないので単体テストできる）。
    /// </para>
    /// </summary>
    public static class AutoFitRule
    {
        /// <summary>
        /// 縮める下限（元の文字の大きさに対する割合）。
        /// 図鑑の詳細画面の名前欄（全角 7 文字ほど）に「ペイントボールヘルメット」（12 文字）を収めるには 6 割弱まで縮める必要があるため、5 割とする。
        /// この大きさまで縮めても収まらない文は、縮めた大きさのまま「…」で省略される（元の大きさには戻らない）。
        /// </summary>
        public const float MinimumScale = 0.5f;

        /// <summary>
        /// 部品の文字の自動縮小を有効にすべきかどうか。
        /// </summary>
        /// <param name="truncated">TextMeshPro が文を省略したかどうか（isTextTruncated）</param>
        /// <param name="ellipsisOrTruncate">
        /// はみ出した文を「…」で省略するか切り捨てる設定（Ellipsis / Truncate）かどうか。
        /// 続きを別の部品へ流す設定（Linked）などは、ゲームの設計どおりの動きなので対象にしない。
        /// </param>
        /// <param name="autoSizing">すでに自動縮小が有効かどうか（ゲームの設定、または調整済み）。有効なら何もしない。</param>
        /// <param name="text">部品が表示している文字列</param>
        /// <returns>
        /// 省略された文に日本語が含まれていれば true。
        /// 英語のままの文は元の設計どおりの表示（省略を含む）なので、手を加えない。
        /// </returns>
        public static bool ShouldShrink(bool truncated, bool ellipsisOrTruncate, bool autoSizing, string? text)
        {
            return truncated
                && ellipsisOrTruncate
                && !autoSizing
                && !string.IsNullOrEmpty(text)
                && TextClassifier.ContainsJapanese(text!);
        }

        /// <summary>
        /// 自動縮小を有効にした部品を、元の設定に戻すべきかどうか。
        /// 自動縮小は省略しない設定の文や英語のままの文も縮めてしまうため、部品に別の文が入ったとき（行の使い回し・表示の切り替え）や、
        /// ゲームが省略しない設定に切り替えたときに、自動縮小が残ったままにならないようにする。
        /// </summary>
        /// <param name="ellipsisOrTruncate">今の設定が、はみ出した文を「…」で省略するか切り捨てる設定（Ellipsis / Truncate）かどうか</param>
        /// <param name="text">部品が今表示している文字列</param>
        /// <returns>
        /// 省略しない設定に変わった、または日本語を含まない文になったら true。
        /// 文字列が空（null を含む）のときは、次の文が入る前の一時的な状態のことが多いので false（今の設定のまま次の文を待つ）。
        /// </returns>
        public static bool ShouldRestore(bool ellipsisOrTruncate, string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            return !ellipsisOrTruncate || !TextClassifier.ContainsJapanese(text!);
        }

        /// <summary>
        /// 自動縮小で使う文字の大きさの範囲を求める。
        /// 最大は今の大きさなので、枠に収まる文は今までどおりの大きさで表示される（収まらないときだけ縮む）。
        /// </summary>
        /// <param name="fontSize">部品の今の文字の大きさ</param>
        /// <param name="minimum">縮める下限（今の大きさの <see cref="MinimumScale"/> 倍）</param>
        /// <param name="maximum">上限（今の大きさ）</param>
        /// <returns>今の大きさが正の有限の値なら true。0 以下・無限大・非数（NaN）なら false（調整しない）。</returns>
        public static bool TryGetSizeRange(float fontSize, out float minimum, out float maximum)
        {
            // NaN は比較が常に false になるため「> 0」の否定で弾く
            if (!(fontSize > 0f) || float.IsInfinity(fontSize))
            {
                minimum = 0f;
                maximum = 0f;
                return false;
            }
            maximum = fontSize;
            minimum = fontSize * MinimumScale;
            return true;
        }
    }
}
