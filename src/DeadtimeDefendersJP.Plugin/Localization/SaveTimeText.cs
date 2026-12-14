using System;
using System.Globalization;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 「ゲームをロード」のセーブの一覧に出す最終セーブの日時を、日本語の画面に合う書式（例: 2026/12/13 21:07）の文字列にする。
    /// <para>
    /// ゲームは日時を「MMM dd, yyyy - h:mm tt」という英語の書式で、OS の言語設定（現在のカルチャ）に従って文字列にする。
    /// 日本語の Windows では月名（MMM）が「12」のような数字に、午前・午後（tt）が「午前」「午後」になるため、
    /// 「12 13, 2026 - 9:07 午後」という英語の語順のままの読みにくい表示になる（2026-12-13 の実機テストの G-8）。
    /// </para>
    /// <para>
    /// 書式化には常に InvariantCulture を使う。現在のカルチャで書式化すると、
    /// 和暦を既定にした設定では年が「8」（令和 8 年）に、タイなどの暦では年が別の数に、
    /// 区切り文字を変えた設定では「/」「:」がほかの文字に置き換わってしまうため。
    /// </para>
    /// </summary>
    public static class SaveTimeText
    {
        /// <summary>表示の書式（年/月/日 時:分。月・日・時・分は 2 桁、時は 24 時間制）。</summary>
        public const string DisplayFormat = "yyyy/MM/dd HH:mm";

        /// <summary>
        /// セーブの日時を表示用の文字列にする。
        /// ゲームと同じく、まず地方時に直す（DateTime.ToLocalTime。種類が Local の日時はそのまま、Utc と Unspecified は UTC とみなして変換する）。
        /// </summary>
        /// <param name="saved">ゲームが SaveSlotElement.SetLastSaved に渡した日時</param>
        /// <returns>表示用の文字列（例: 2026/12/13 21:07）</returns>
        public static string Format(DateTime saved)
        {
            return saved.ToLocalTime().ToString(DisplayFormat, CultureInfo.InvariantCulture);
        }
    }
}
