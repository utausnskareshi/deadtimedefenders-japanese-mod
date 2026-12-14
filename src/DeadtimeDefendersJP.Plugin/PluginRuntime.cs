using System;
using System.Collections.Generic;
using BepInEx.Logging;
using DeadtimeDefendersJP.Plugin.Fonts;
using DeadtimeDefendersJP.Plugin.Localization;

namespace DeadtimeDefendersJP.Plugin
{
    /// <summary>
    /// Harmony のパッチ（静的メソッド）から使う、プラグイン全体の共有状態。
    /// <para>
    /// Harmony のパッチはゲームのメソッドに差し込む静的メソッドなので、翻訳の窓口やフォントを引数で受け取れない。
    /// そのため、起動時に 1 回だけ <see cref="Initialize"/> で設定し、以後は読み取るだけにしている。
    /// </para>
    /// </summary>
    internal static class PluginRuntime
    {
        /// <summary>失敗したときの既定の結果の説明（多くの箇所は、訳せなかった文字を英語のまま表示する）。</summary>
        public const string DefaultConsequence = "この箇所は英語のまま表示します";

        /// <summary>同じ箇所・同じ種類の失敗を何度も記録しないための記録済み一覧（箇所と例外の型の組）。</summary>
        private static readonly HashSet<string> ReportedFailures = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>ReportedFailures を守るロック。</summary>
        private static readonly object FailureGate = new object();

        /// <summary>翻訳の窓口（初期化前は何も訳さない空の索引）。</summary>
        public static TextTranslator Translator { get; private set; } = new TextTranslator(TranslationCatalog.Empty);

        /// <summary>日本語フォントの管理（初期化前は null）。</summary>
        public static JapaneseFontService? Fonts { get; private set; }

        /// <summary>BepInEx のログ出力先（初期化前は null）。</summary>
        public static ManualLogSource? Log { get; private set; }

        /// <summary>
        /// 共有状態を設定する。プラグインの起動時に 1 回だけ呼ぶ。
        /// </summary>
        public static void Initialize(TextTranslator translator, JapaneseFontService fonts, ManualLogSource log)
        {
            Translator = translator ?? throw new ArgumentNullException(nameof(translator));
            Fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
            Log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// パッチの中で起きた例外を記録する。ゲームを止めないよう、呼び出し側は例外を握りつぶさずにここへ渡し、元の状態のまま処理を続ける。
        /// 同じ箇所で同じ種類（型）の例外が続いても、ログを増やさないため 2 回目以降は記録しない。
        /// 種類が違う例外は原因が違う可能性があるので、それぞれ 1 回ずつ記録する。
        /// </summary>
        /// <param name="where">失敗した処理の説明（例:「TextMeshPro の文字設定」）</param>
        /// <param name="exception">起きた例外</param>
        /// <param name="consequence">失敗した結果、画面がどうなるかの説明（既定は「この箇所は英語のまま表示します」）</param>
        public static void ReportFailure(string where, Exception exception, string consequence = DefaultConsequence)
        {
            string key = where + "\n" + (exception?.GetType().FullName ?? string.Empty);
            bool first;
            lock (FailureGate)
            {
                first = ReportedFailures.Add(key);
            }
            if (first)
            {
                Log?.LogError(where + " で日本語化の処理に失敗しました。" + consequence
                    + "（同じ箇所で同じ種類のエラーが続いても、2 回目以降は記録しません）。\n" + exception);
            }
        }
    }
}
