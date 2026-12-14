using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DeadtimeDefendersJP.Plugin.Localization;
using TMPro;
using UnityEngine;

namespace DeadtimeDefendersJP.Plugin.Patches
{
    /// <summary>
    /// 日本語の文が枠に収まらず「…」で省略された TextMeshPro の部品だけ、自動縮小（Auto Size）を有効にして全文を表示する。
    /// <para>
    /// 1. TextMeshPro が文字の生成を終えるたびに届く通知（TMPro_EventManager.TEXT_CHANGED_EVENT）で、
    ///    文が省略されたか（isTextTruncated）を調べ、日本語の文が省略された部品を控えておく。判断は <see cref="AutoFitRule"/> が行う。
    /// 2. 次の画面描画の直前（Canvas.willRenderCanvases）に、控えた部品の自動縮小を有効にする。
    ///    通知は文字の生成（画面の再構築）の最中に届き、その間に設定を変えても TextMeshPro が再生成の予約を受け付けないため、ここまで遅らせる。
    /// 3. 自動縮小を有効にした部品は元の設定を控えておき、日本語を含まない文に変わったときや、ゲームが省略しない設定に切り替えたときに、
    ///    同じく画面描画の直前に元の設定へ戻す（自動縮小は、省略しない設定の文や英語のままの文も縮めてしまうため）。
    /// </para>
    /// 自動縮小の上限は元の文字の大きさなので、枠に収まる文の見た目は変わらない。
    /// 変えるのはゲームの起動中の画面部品の表示設定だけで、ゲームのファイルやセーブデータは変更しない。
    /// </summary>
    internal static class TextAutoFit
    {
        /// <summary>省略を調べる処理の名前（失敗時のログ用）。</summary>
        private const string WhereDetect = "文字の自動縮小（TextMeshPro の文字生成後の確認）";

        /// <summary>自動縮小を有効にする処理の名前（失敗時のログ用）。</summary>
        private const string WhereApply = "文字の自動縮小（自動縮小の設定）";

        /// <summary>元の設定に戻す処理の名前（失敗時のログ用）。</summary>
        private const string WhereRestore = "文字の自動縮小（元の設定に戻す処理）";

        /// <summary>自動縮小を有効にする予定の部品（同じ部品を二重に控えないよう集合にする）。</summary>
        private static readonly HashSet<TMP_Text> Pending = new HashSet<TMP_Text>();

        /// <summary>元の設定に戻す予定の部品（同じ部品を二重に控えないよう集合にする）。</summary>
        private static readonly HashSet<TMP_Text> PendingRestore = new HashSet<TMP_Text>();

        /// <summary>適用中に控えが変わっても困らないよう、控えを写して処理するための作業用の一覧。</summary>
        private static readonly List<TMP_Text> Applying = new List<TMP_Text>();

        /// <summary>
        /// 自動縮小を有効にした部品と、有効にする前の文字の大きさの設定。
        /// 部品は弱い参照で持つので、破棄されて使われなくなった部品の記録は自動的に消える。
        /// </summary>
        private static readonly ConditionalWeakTable<TMP_Text, OriginalSizing> Adjusted = new ConditionalWeakTable<TMP_Text, OriginalSizing>();

        /// <summary>通知の登録が済んでいるかどうか（二重登録の防止）。</summary>
        private static bool _installed;

        /// <summary>
        /// TextMeshPro と画面描画の通知に登録する。プラグインの起動時に 1 回だけ呼ぶ。
        /// ゲームの TextMeshPro が更新されて通知が無くなった場合は例外になるので、呼び出し側で記録する（この機能だけ使えなくなる）。
        /// </summary>
        public static void Install()
        {
            if (_installed)
            {
                return;
            }
            TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
            Canvas.willRenderCanvases += ApplyPending;
            _installed = true;
        }

        /// <summary>
        /// TextMeshPro が文字を生成し終えたときの処理。すべての文字表示で頻繁に呼ばれるため、軽い判定から順に行う。
        /// </summary>
        /// <param name="changed">文字を生成し終えた部品</param>
        private static void OnTextChanged(UnityEngine.Object changed)
        {
            try
            {
                if (!(changed is TMP_Text text))
                {
                    return;
                }
                if (text.enableAutoSizing)
                {
                    // 自動縮小が有効な部品のうち、自分で有効にしたものだけ元に戻すかを調べる（ゲームが自分で有効にした部品には触れない）
                    if (Adjusted.TryGetValue(text, out _) && AutoFitRule.ShouldRestore(IsEllipsisOrTruncate(text.overflowMode), text.text))
                    {
                        PendingRestore.Add(text);
                    }
                    return;
                }
                if (text.isTextTruncated && AutoFitRule.ShouldShrink(true, IsEllipsisOrTruncate(text.overflowMode), false, text.text))
                {
                    Pending.Add(text);
                }
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(WhereDetect, ex, "この部品の文字の大きさは変えません");
            }
        }

        /// <summary>
        /// 画面描画の直前に、控えた部品の設定を変える（元に戻す部品を先に処理し、そのあと自動縮小を有効にする）。
        /// 設定を変えると TextMeshPro が再生成を予約し、新しい大きさで表示し直す（省略記号が見えるのは長くても 1 フレーム）。
        /// </summary>
        private static void ApplyPending()
        {
            if (PendingRestore.Count > 0)
            {
                ForEachPending(PendingRestore, Restore, WhereRestore, "この部品は自動縮小が有効のまま残ります");
            }
            if (Pending.Count > 0)
            {
                ForEachPending(Pending, Shrink, WhereApply, "この部品の文字は縮小せず、「…」で省略されたまま表示します");
            }
        }

        /// <summary>
        /// 控えを写してから空にし、部品を 1 つずつ処理する。控えてから今までに破棄された部品は飛ばす。
        /// 1 つの部品で失敗しても、ほかの部品の処理は続ける。
        /// </summary>
        /// <param name="pending">控えた部品</param>
        /// <param name="action">部品ごとの処理</param>
        /// <param name="where">失敗時のログに出す処理名</param>
        /// <param name="consequence">失敗した結果、画面がどうなるかの説明</param>
        private static void ForEachPending(HashSet<TMP_Text> pending, Action<TMP_Text> action, string where, string consequence)
        {
            Applying.Clear();
            Applying.AddRange(pending);
            pending.Clear();
            foreach (TMP_Text text in Applying)
            {
                try
                {
                    if (text != null)
                    {
                        action(text);
                    }
                }
                catch (Exception ex)
                {
                    PluginRuntime.ReportFailure(where, ex, consequence);
                }
            }
            Applying.Clear();
        }

        /// <summary>
        /// 自動縮小を有効にする（上限は今の大きさ、下限はその <see cref="AutoFitRule.MinimumScale"/> 倍）。有効にする前の設定は控えておく。
        /// 控えてから今までに、ゲームが自分で自動縮小を有効にした部品は飛ばす。
        /// </summary>
        /// <param name="text">日本語の文が省略された部品</param>
        private static void Shrink(TMP_Text text)
        {
            if (text.enableAutoSizing)
            {
                return;
            }
            if (!AutoFitRule.TryGetSizeRange(text.fontSize, out float minimum, out float maximum))
            {
                return;
            }
            // 前の記録が残っていれば（ゲームが自動縮小を止めた後など）、今の設定で記録し直す。
            // 設定を変える前に記録しておく（途中で失敗しても、元に戻す手がかりが残るように）
            Adjusted.Remove(text);
            Adjusted.Add(text, new OriginalSizing(text.fontSize, text.fontSizeMin, text.fontSizeMax));
            text.fontSizeMin = minimum;
            text.fontSizeMax = maximum;
            text.enableAutoSizing = true;
        }

        /// <summary>
        /// 自分で有効にした自動縮小を止め、文字の大きさの設定を元に戻す。
        /// 控えてから今までに状況が変わっていれば（ゲームが自動縮小を止めた・再び日本語の省略する文になった）、記録の扱いだけを決める。
        /// </summary>
        /// <param name="text">元に戻す部品</param>
        private static void Restore(TMP_Text text)
        {
            if (!Adjusted.TryGetValue(text, out OriginalSizing original))
            {
                return;
            }
            if (!text.enableAutoSizing)
            {
                // ゲームが自分で自動縮小を止めた: ゲームの設定を尊重し、記録だけ消す
                Adjusted.Remove(text);
                return;
            }
            if (!AutoFitRule.ShouldRestore(IsEllipsisOrTruncate(text.overflowMode), text.text))
            {
                // 控えた後で、再び縮める必要のある文になった: 自動縮小を続ける
                return;
            }
            Adjusted.Remove(text);
            // 先に自動縮小を止める（有効なままでは、文字の大きさを設定しても TextMeshPro の基準の大きさが更新されないため）
            text.enableAutoSizing = false;
            text.fontSizeMin = original.FontSizeMin;
            text.fontSizeMax = original.FontSizeMax;
            text.fontSize = original.FontSize;
        }

        /// <summary>はみ出した文を「…」で省略するか切り捨てる設定（Ellipsis / Truncate）かどうか。</summary>
        private static bool IsEllipsisOrTruncate(TextOverflowModes mode)
        {
            return mode == TextOverflowModes.Ellipsis || mode == TextOverflowModes.Truncate;
        }

        /// <summary>自動縮小を有効にする前の、部品の文字の大きさの設定。</summary>
        private sealed class OriginalSizing
        {
            /// <summary>設定を控える。</summary>
            /// <param name="fontSize">文字の大きさ</param>
            /// <param name="fontSizeMin">自動縮小の下限</param>
            /// <param name="fontSizeMax">自動縮小の上限</param>
            public OriginalSizing(float fontSize, float fontSizeMin, float fontSizeMax)
            {
                FontSize = fontSize;
                FontSizeMin = fontSizeMin;
                FontSizeMax = fontSizeMax;
            }

            /// <summary>文字の大きさ。</summary>
            public float FontSize { get; }

            /// <summary>自動縮小の下限。</summary>
            public float FontSizeMin { get; }

            /// <summary>自動縮小の上限。</summary>
            public float FontSizeMax { get; }
        }
    }
}
