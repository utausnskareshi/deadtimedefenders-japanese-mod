namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 日本語の禁則処理（行頭・行末に置かない文字）の一覧。
    /// TextMeshPro の改行規則（TMP_Settings.linebreakingRules）に追加して使う。
    /// 既存の規則から文字を取り除くことはしない（英語の表示を変えないため）。
    /// </summary>
    public static class LineBreakRules
    {
        /// <summary>
        /// 行頭に置かない文字（この文字の直前では改行しない）。
        /// 閉じ括弧・句読点・長音記号・小書きの仮名・感嘆符など。
        /// 「—」「…」「‥」は TextMeshPro 既定の表で行末に置かない文字にも入っているため、追加すると前後どちらでも改行しなくなる
        /// （「……」「——」が行をまたいで分かれない。日本語の組版の分離禁止にあたる）。
        /// 波ダッシュは、「〜」(U+301C) と、見た目が同じで翻訳データでも使う全角のチルダ「～」(U+FF5E) の両方を入れる。
        /// </summary>
        public const string NoBreakBefore =
            "!%),.:;?]}¢°’”‰′″℃"
            + "、。〃々〆〉》」』】〕〗〙〟〻ゝゞ゠・ー‐–—…‥〜"
            + "ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶㇰㇱㇲㇳㇴㇵㇶㇷㇸㇹㇺㇻㇼㇽㇾㇿヽヾ"
            + "！％），．：；？］｝～｡｣､･ｧｨｩｪｫｬｭｮｯｰ";

        /// <summary>
        /// 行末に置かない文字（この文字の直後では改行しない）。
        /// 開き括弧・通貨記号など。
        /// </summary>
        public const string NoBreakAfter =
            "$([{£¥‘“"
            + "〈《「『【〔〖〘〝"
            + "＄（［｛｢￡￥";
    }
}
