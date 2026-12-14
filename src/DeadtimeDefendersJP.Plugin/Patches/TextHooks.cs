using System;
using System.Runtime.CompilerServices;
using DeadtimeDefendersJP.Plugin.Fonts;
using DeadtimeDefendersJP.Plugin.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeadtimeDefendersJP.Plugin.Patches
{
    /// <summary>
    /// 文字を表示する部品（TextMeshPro・旧来の UI.Text）に設定される文字列を訳す、パッチ共通の処理。
    /// <para>
    /// ゲームが部品に英語を設定する瞬間に日本語へ差し替える（表示の段階だけで訳す）。
    /// ゲームのデータやセーブには英語のまま残るので、ゲームの動作やセーブデータには影響しない。
    /// </para>
    /// </summary>
    internal static class TextHooks
    {
        /// <summary>
        /// 部品が「プレイヤーが文字を入力する欄」の本文かどうかの記録（部品ごとに 1 回だけ調べる）。
        /// 入力中の文字を訳してしまうと、プレイヤーが打った文字が書き換わってしまうため、対象外にする。
        /// </summary>
        private static readonly ConditionalWeakTable<Component, StrongBox<bool>> EditableTextCache = new ConditionalWeakTable<Component, StrongBox<bool>>();

        /// <summary>
        /// TextMeshPro の部品に設定される文字列を訳す。日本語を表示する場合は、部品のフォントに日本語フォントを登録する。
        /// 日本語フォントを用意できなかった場合は、訳文を使わずに英語のまま表示する（日本語の字形が無いフォントで □ が並ぶのを避ける）。
        /// </summary>
        /// <param name="component">文字を表示する部品</param>
        /// <param name="value">ゲームが設定しようとしている文字列</param>
        /// <param name="where">失敗時のログに出す処理名</param>
        /// <returns>表示する文字列（訳せなければ元の文字列）</returns>
        public static string ForTmp(TMP_Text component, string value, string where)
        {
            try
            {
                if (string.IsNullOrEmpty(value))
                {
                    return value;
                }
                if (TextClassifier.ContainsJapanese(value))
                {
                    // すでに日本語（会話文など別の箇所で訳したもの）: 字形を表示できるようにだけしておく。
                    // 日本語フォントを用意できなくても、元の英語が分からないのでそのまま返す
                    PrepareTmpJapanese(component);
                    return value;
                }
                if (!TextClassifier.ShouldTranslate(value) || IsEditableText(component))
                {
                    return value;
                }
                if (!PluginRuntime.Translator.TryTranslate(value, out string translated))
                {
                    return value;
                }
                if (TextClassifier.ContainsJapanese(translated) && !PrepareTmpJapanese(component))
                {
                    return value;
                }
                return translated;
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(where, ex);
                return value;
            }
        }

        /// <summary>
        /// 旧来の UI.Text の部品に設定される文字列を訳す。日本語を表示する場合は、部品のフォントを日本語フォントに替える。
        /// 日本語のフォントを用意できなかった場合は、訳文を使わずに英語のまま表示する。
        /// </summary>
        /// <param name="component">文字を表示する部品</param>
        /// <param name="value">ゲームが設定しようとしている文字列</param>
        /// <param name="where">失敗時のログに出す処理名</param>
        /// <returns>表示する文字列（訳せなければ元の文字列）</returns>
        public static string ForLegacyText(Text component, string value, string where)
        {
            try
            {
                if (string.IsNullOrEmpty(value))
                {
                    return value;
                }
                string result = value;
                if (!TextClassifier.ContainsJapanese(value))
                {
                    if (!TextClassifier.ShouldTranslate(value) || IsEditableText(component))
                    {
                        return value;
                    }
                    if (!PluginRuntime.Translator.TryTranslate(value, out result))
                    {
                        return value;
                    }
                }
                if (TextClassifier.ContainsJapanese(result))
                {
                    Font? japanese = PluginRuntime.Fonts?.GetLegacyFont();
                    if (japanese == null)
                    {
                        // 訳した文は英語に戻す（もともと日本語の文は、元の英語が分からないのでそのまま返る）
                        return value;
                    }
                    if (component.font != japanese)
                    {
                        component.font = japanese;
                    }
                }
                return result;
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(where, ex);
                return value;
            }
        }

        /// <summary>
        /// 旧来の UI.Text の部品にフォントが代入されるとき、部品が日本語を表示していれば日本語のフォントを保つ。
        /// 操作設定の画面（Rewired の ControlMapper）は、部品に文字を設定した後でテーマのフォント（日本語の字形が無い PassionOne）を代入するため、
        /// そのままでは日本語の書体が混ざったり、字形の無い文字が表示されなかったりする。
        /// </summary>
        /// <param name="component">フォントを代入される部品</param>
        /// <param name="value">ゲームが代入しようとしているフォント（null はフォントを外す代入）</param>
        /// <param name="where">失敗時のログに出す処理名</param>
        /// <returns>代入するフォント（差し替えない場合はゲームが指定したフォント）</returns>
        public static Font? KeepJapaneseLegacyFont(Text component, Font? value, string where)
        {
            try
            {
                // フォントを外す代入（null）や、部品の文字が日本語でない場合は、ゲームの指定どおりにする
                if (value == null)
                {
                    return value;
                }
                string current = component.text;
                if (string.IsNullOrEmpty(current) || !TextClassifier.ContainsJapanese(current))
                {
                    return value;
                }
                Font? japanese = PluginRuntime.Fonts?.GetLegacyFont();
                return japanese != null && value != japanese ? japanese : value;
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(where, ex, "この部品のフォントはゲームの指定のままにします");
                return value;
            }
        }

        /// <summary>
        /// 部品の場所や種類が分からない文字列（会話文の原文など）を訳す。
        /// 訳文は TextMeshPro の部品に表示されるため、本文用の日本語フォントを使えないと分かっているときは訳さない（□ が並ぶのを避ける）。
        /// </summary>
        /// <param name="value">ゲームが表示の準備に使う文字列</param>
        /// <param name="where">失敗時のログに出す処理名</param>
        /// <returns>表示に使う文字列（訳せなければ元の文字列）</returns>
        public static string ForRawText(string value, string where)
        {
            try
            {
                JapaneseFontService? fonts = PluginRuntime.Fonts;
                if (fonts == null || !fonts.IsTmpJapaneseAvailable)
                {
                    return value;
                }
                return PluginRuntime.Translator.Translate(value);
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(where, ex);
                return value;
            }
        }

        /// <summary>
        /// TextMeshPro の部品のフォントで日本語の字形を表示できるようにする（部品のフォントに日本語フォントを登録する）。
        /// </summary>
        /// <param name="component">日本語を表示する部品</param>
        /// <returns>表示できる見込みがあれば true。日本語フォントを用意できなかった場合（フォントの管理の初期化前を含む）は false。</returns>
        private static bool PrepareTmpJapanese(TMP_Text component)
        {
            JapaneseFontService? fonts = PluginRuntime.Fonts;
            return fonts != null && fonts.EnsureFallback(component.font);
        }

        /// <summary>
        /// 部品が文字入力欄（TMP_InputField・InputField）の本文かどうか。
        /// 入力欄の「入力してください」のような案内文（placeholder）は本文ではないので訳す。
        /// </summary>
        private static bool IsEditableText(Component component)
        {
            return EditableTextCache.GetValue(component, key => new StrongBox<bool>(FindIsEditableText(key))).Value;
        }

        /// <summary>
        /// 部品の親をたどって文字入力欄を探し、その入力欄の本文が部品自身かどうかを調べる（部品ごとに 1 回だけ呼ばれる）。
        /// </summary>
        private static bool FindIsEditableText(Component component)
        {
            if (component is TMP_Text tmp)
            {
                TMP_InputField? field = tmp.GetComponentInParent<TMP_InputField>(true);
                return field != null && field.textComponent == tmp;
            }
            if (component is Text legacy)
            {
                InputField? field = legacy.GetComponentInParent<InputField>(true);
                return field != null && field.textComponent == legacy;
            }
            return false;
        }
    }
}
