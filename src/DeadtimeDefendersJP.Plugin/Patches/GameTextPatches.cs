using System;
using System.Reflection;
using DeadtimeDefendersJP.Plugin.Localization;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace DeadtimeDefendersJP.Plugin.Patches
{
    /// <summary>
    /// 文字アニメーション（Febucci Text Animator）に文字列が渡されるときに訳す。
    /// <para>
    /// Text Animator は渡された文字列から独自のタグを取り除いて TextMeshPro に設定し、
    /// 以後は TextMeshPro の文字と自分の控えを毎フレーム比べて「文字が変わったか」を判断する。
    /// TextMeshPro の側だけで訳すと、控え（英語）と表示（日本語）が食い違い続けて文字送りがやり直しになるため、
    /// 控えを作る前（ConvertText の入口）で訳しておく。
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class TextAnimatorConvertTextPatch
    {
        /// <summary>対象のメソッドを探す（見つからなければ、このパッチだけを適用しない）。</summary>
        private static bool Prepare()
        {
            return Target() != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target() ?? throw new MissingMethodException("Febucci.UI.Core.TAnimCore", "ConvertText");
        }

        /// <summary>解析前の文字列を訳す。</summary>
        private static void Prefix(ref string textToParse)
        {
            textToParse = TextHooks.ForRawText(textToParse, "文字アニメーションの文字設定（Text Animator）");
        }

        private static MethodBase? Target()
        {
            Type? type = AccessTools.TypeByName("Febucci.UI.Core.TAnimCore");
            return type == null ? null : AccessTools.Method(type, "ConvertText");
        }
    }

    /// <summary>
    /// 会話文を表示する前の加工（DialogManagerConversa.TextReplace）の入口で、会話文の原文を訳す。
    /// <para>
    /// ゲームはこの加工で、{MoveAnalog} のような操作ボタンの目印を絵文字タグに、{THE_DEADTIME} のようなキーワードの目印を色付きの語に置き換える。
    /// 置き換えた後の文は操作機器や色によって変わるため、置き換える前の原文（目印を含む文）で訳す。訳文にも同じ目印を残しておく。
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class DialogueTextReplacePatch
    {
        /// <summary>対象のメソッドを探す（見つからなければ、このパッチだけを適用しない）。</summary>
        private static bool Prepare()
        {
            return Target() != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target() ?? throw new MissingMethodException("DialogManagerConversa", "TextReplace");
        }

        /// <summary>加工前の会話文を訳す。</summary>
        private static void Prefix(ref string text)
        {
            text = TextHooks.ForRawText(text, "会話文の表示（DialogManagerConversa.TextReplace）");
        }

        private static MethodBase? Target()
        {
            Type? type = AccessTools.TypeByName("DialogManagerConversa");
            return type == null ? null : AccessTools.Method(type, "TextReplace", new[] { typeof(string) });
        }
    }

    /// <summary>
    /// 会話文の操作ボタンの目印の置き換え（DialogManagerConversa.TextReplaceControls）の後で、
    /// ゲームが 2 つのボタンの絵の間に入れる英語の「 or 」を、訳文のときだけ「／」にする。
    /// （例: 「{Attack}で武器を撃て」→「[マウスの絵] or [キーの絵]で武器を撃て」→「[マウスの絵]／[キーの絵]で武器を撃て」）
    /// </summary>
    [HarmonyPatch]
    internal static class DialogueControlsReplacePatch
    {
        /// <summary>対象のメソッドを探す（見つからなければ、このパッチだけを適用しない）。</summary>
        private static bool Prepare()
        {
            return Target() != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target() ?? throw new MissingMethodException("DialogManagerConversa", "TextReplaceControls");
        }

        /// <summary>置き換え後の文の、ボタンの絵の間の「 or 」を直す。</summary>
        private static void Postfix(ref string __result)
        {
            try
            {
                __result = Localization.IconSeparator.Translate(__result);
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(
                    "会話文の操作ボタン（DialogManagerConversa.TextReplaceControls）", ex, "ボタンの絵の間の「 or 」はそのまま表示します");
            }
        }

        private static MethodBase? Target()
        {
            Type? type = AccessTools.TypeByName("DialogManagerConversa");
            return type == null ? null : AccessTools.Method(type, "TextReplaceControls", new[] { typeof(string) });
        }
    }

    /// <summary>
    /// 会話文のキーワードの置き換え（KeywordManager.TextReplaceKeywords）の後で、色付きになった英語の語を日本語にする。
    /// （例: &lt;color=#CEF352&gt;DEADTIME&lt;/color&gt; → &lt;color=#CEF352&gt;デッドタイム&lt;/color&gt;）
    /// 文が訳文になっている場合だけ行う。英語のままの文に日本語の語が混ざるのを避けるため。
    /// </summary>
    [HarmonyPatch]
    internal static class KeywordReplacePatch
    {
        /// <summary>対象のメソッドを探す（見つからなければ、このパッチだけを適用しない）。</summary>
        private static bool Prepare()
        {
            return Target() != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target() ?? throw new MissingMethodException("KeywordManager", "TextReplaceKeywords");
        }

        /// <summary>置き換え後の文の、色タグの中の英語を訳す。</summary>
        private static void Postfix(ref string __result)
        {
            try
            {
                __result = PluginRuntime.Translator.TranslateColorSpans(__result);
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure("会話文のキーワード（KeywordManager.TextReplaceKeywords）", ex, "色付きの語は英語のまま表示します");
            }
        }

        private static MethodBase? Target()
        {
            Type? type = AccessTools.TypeByName("KeywordManager");
            return type == null ? null : AccessTools.Method(type, "TextReplaceKeywords", new[] { typeof(string), typeof(string) });
        }
    }

    /// <summary>
    /// カットシーン（紙芝居の場面）の文を、表示を始める前（CutsceneFrame.Animate）に訳す。
    /// <para>
    /// カットシーンは文全体を設定してから 1 文字ずつ見せていくが、見せ終わる時期を「渡された文の文字数」で決めている。
    /// 英語のまま渡すと、短い日本語を出し終えた後も英語の文字数ぶん待たされるため、渡される前に訳しておく。
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class CutsceneTextPatch
    {
        /// <summary>対象のメソッドを探す（見つからなければ、このパッチだけを適用しない）。</summary>
        private static bool Prepare()
        {
            return Target() != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target() ?? throw new MissingMethodException("CutsceneFrame", "Animate");
        }

        /// <summary>場面の文を訳す。</summary>
        private static void Prefix(ref string text)
        {
            text = TextHooks.ForRawText(text, "カットシーンの文（CutsceneFrame.Animate）");
        }

        private static MethodBase? Target()
        {
            // 引数の型まで指定する（ゲームの更新で同じ名前のメソッドが増えても、曖昧さの例外にせず目的のものを選ぶため）
            Type? type = AccessTools.TypeByName("CutsceneFrame");
            return type == null ? null : AccessTools.Method(type, "Animate", new[] { typeof(Sprite), typeof(string) });
        }
    }

    /// <summary>
    /// ゲームがプレイヤーの名前（Epic のアカウントの表示名）を取得したとき（Utils.GetHeroName）に、その名前を翻訳の窓口に記録する。
    /// 会話文の {HERO} と話者名に入る表示名が翻訳データの語と同じでも、別の日本語の語に置き換えないようにするため
    /// （<see cref="Localization.TextTranslator.SetPlayerName"/>）。名前は記録するだけで、ログやファイルには書かない。
    /// </summary>
    [HarmonyPatch]
    internal static class HeroNamePatch
    {
        /// <summary>対象のメソッドを探す（見つからなければ、このパッチだけを適用しない）。</summary>
        private static bool Prepare()
        {
            return Target() != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target() ?? throw new MissingMethodException("Utils", "GetHeroName");
        }

        /// <summary>取得した名前を記録する。</summary>
        private static void Postfix(string __result)
        {
            try
            {
                PluginRuntime.Translator.SetPlayerName(__result);
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure(
                    "プレイヤーの名前の記録（Utils.GetHeroName）", ex, "プレイヤーの名前が翻訳データの語と同じ場合、別の語に置き換わることがあります");
            }
        }

        private static MethodBase? Target()
        {
            // 「Utils」はありふれた名前なので、ゲーム本体（会話のキーワードを処理するクラスと同じアセンブリ）の型に限って探す
            Type? type = AccessTools.TypeByName("KeywordManager")?.Assembly.GetType("Utils");
            return type == null ? null : AccessTools.Method(type, "GetHeroName", Type.EmptyTypes);
        }
    }

    /// <summary>
    /// 「ゲームをロード」のセーブの一覧の最終セーブの日時（SaveSlotElement.SetLastSaved）を、日本語の画面に合う書式（例: 2026/12/13 21:07）にする。
    /// <para>
    /// ゲームは日時を英語の書式（MMM dd, yyyy - h:mm tt）のまま OS の言語設定で文字列にするため、
    /// 日本語の Windows では「12 13, 2026 - 9:07 午後」という表示になる（<see cref="SaveTimeText"/>）。
    /// この文字列は数字と「午後」だけで訳の対象にならないので、ゲームが文字を設定した直後に、
    /// 渡された日時から作り直した文字列で置き換える。表示だけを変え、セーブデータには触れない。
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class SaveSlotLastSavedPatch
    {
        /// <summary>日時を表示する部品を持つフィールドの名前（ゲームの SaveSlotElement._lastSave）。</summary>
        private const string LastSaveFieldName = "_lastSave";

        /// <summary>
        /// 対象のメソッドと、日時を表示する部品のフィールドを探す（どちらかが見つからなければ、このパッチだけを適用しない）。
        /// フィールドが無いのに適用すると、セーブの一覧を開くたびに失敗のログが出るため、適用の前に確かめる。
        /// </summary>
        private static bool Prepare()
        {
            Type? type = SaveSlotType();
            return Target(type) != null && LastSaveField(type) != null;
        }

        private static MethodBase TargetMethod()
        {
            return Target(SaveSlotType()) ?? throw new MissingMethodException("SaveSlotElement", "SetLastSaved");
        }

        /// <summary>ゲームが設定した日時の文字列を、日本語の画面に合う書式の文字列で置き換える。</summary>
        /// <param name="__instance">セーブの一覧の 1 行（SaveSlotElement）</param>
        /// <param name="date">ゲームに渡された最終セーブの日時（ゲームのメソッドの引数名と同じ名前にする）</param>
        private static void Postfix(object __instance, DateTime date)
        {
            try
            {
                // 部品が未設定（null）の場合は、ゲーム自身が先に例外を出してここまで来ないが、念のため何もしない
                if (LastSaveField(__instance.GetType())?.GetValue(__instance) is TMP_Text label)
                {
                    label.text = SaveTimeText.Format(date);
                }
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure("セーブの一覧の日時（SaveSlotElement.SetLastSaved）", ex, "日時はゲームの書式のまま表示します");
            }
        }

        private static Type? SaveSlotType()
        {
            return AccessTools.TypeByName("SaveSlotElement");
        }

        private static MethodBase? Target(Type? type)
        {
            // 引数の型まで指定する（ゲームの更新で同じ名前のメソッドが増えても、曖昧さの例外にせず目的のものを選ぶため）
            return type == null ? null : AccessTools.Method(type, "SetLastSaved", new[] { typeof(DateTime) });
        }

        /// <summary>
        /// 日時を表示する部品のフィールドを探す（基底クラスで宣言されたものも含む）。
        /// 型が TextMeshPro の部品でなければ見つからなかったものとして扱う（ゲームの更新で別の部品に変わった場合に、誤った部品へ書き込まないため）。
        /// </summary>
        private static FieldInfo? LastSaveField(Type? type)
        {
            FieldInfo? field = type == null ? null : AccessTools.Field(type, LastSaveFieldName);
            return field != null && typeof(TMP_Text).IsAssignableFrom(field.FieldType) ? field : null;
        }
    }
}
