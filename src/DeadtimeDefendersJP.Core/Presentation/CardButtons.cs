namespace DeadtimeDefendersJP.Core.Presentation
{
    /// <summary>画面の各版の枠で、主ボタンが行う操作。</summary>
    public enum CardAction
    {
        /// <summary>日本語化する。</summary>
        Apply,

        /// <summary>元に戻す。</summary>
        Restore,

        /// <summary>修復する。</summary>
        Repair,

        /// <summary>更新する。</summary>
        Update,
    }

    /// <summary>画面の 1 つの版の枠に出すボタンの組み合わせ。不変。</summary>
    public sealed class CardButtons
    {
        /// <summary>主ボタンの操作・押せるか・小さい「元に戻す」ボタンを出すかから作る。</summary>
        public CardButtons(CardAction mainAction, bool mainEnabled, bool showSecondaryRestore)
        {
            MainAction = mainAction;
            MainEnabled = mainEnabled;
            ShowSecondaryRestore = showSecondaryRestore;
        }

        /// <summary>主ボタンが行う操作。</summary>
        public CardAction MainAction { get; }

        /// <summary>主ボタンを押せるか。</summary>
        public bool MainEnabled { get; }

        /// <summary>主ボタンの下に、小さい「元に戻す」ボタンを出すか（修復・更新をせずに取り除きたい場合のため）。</summary>
        public bool ShowSecondaryRestore { get; }

        /// <summary>主ボタンの文言。</summary>
        public string MainLabel
        {
            get { return LabelOf(MainAction); }
        }

        /// <summary>操作に対応するボタンの文言（状態や結果の文で「」に入れて使う操作の名前と同じ）。</summary>
        public static string LabelOf(CardAction action)
        {
            switch (action)
            {
                case CardAction.Restore: return "元に戻す";
                case CardAction.Repair: return "修復する";
                case CardAction.Update: return "更新する";
                default: return "日本語化する";
            }
        }
    }

    /// <summary>
    /// 状態の表示内容から、画面のボタンの割り当てを決める（純粋関数）。
    ///
    /// 主ボタンは状態に応じて働きが変わる。
    ///   修復できる → 「修復する」、更新できる → 「更新する」、元に戻せる（日本語化済み） → 「元に戻す」、
    ///   それ以外 → 「日本語化する」（日本語化できるときだけ押せる）。
    /// 修復・更新が主ボタンのときに元に戻すこともできるなら、主ボタンの下に小さい「元に戻す」ボタンも出す。
    /// </summary>
    public static class CardButtonRules
    {
        /// <summary>表示内容（押せる操作）に合ったボタンの組み合わせを返す。</summary>
        public static CardButtons For(StatusView view)
        {
            bool secondaryRestore = (view.CanRepair || view.CanUpdate) && view.CanRestore;
            if (view.CanRepair)
            {
                return new CardButtons(CardAction.Repair, true, secondaryRestore);
            }

            if (view.CanUpdate)
            {
                return new CardButtons(CardAction.Update, true, secondaryRestore);
            }

            if (view.CanRestore)
            {
                // 日本語化済みのときは、主ボタンが「元に戻す」として働く（小さいボタンは出さない）
                return new CardButtons(CardAction.Restore, true, false);
            }

            return new CardButtons(CardAction.Apply, view.CanApply, false);
        }
    }
}
