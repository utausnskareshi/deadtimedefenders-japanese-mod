using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DeadtimeDefendersJP.Plugin.Patches
{
    /// <summary>
    /// 旧来の UI.Text の部品に文字列が設定されるとき（text プロパティへの代入）に訳す。
    /// ゲームの大部分は TextMeshPro だが、一部の画面（操作設定など）に UI.Text が残っている。
    /// </summary>
    [HarmonyPatch(typeof(Text), nameof(Text.text), MethodType.Setter)]
    internal static class LegacyTextSetterPatch
    {
        /// <summary>代入される値を、元の処理が動く前に日本語へ差し替える。</summary>
        private static void Prefix(Text __instance, ref string value)
        {
            value = TextHooks.ForLegacyText(__instance, value, "UI.Text の文字設定（text）");
        }
    }

    /// <summary>
    /// 旧来の UI.Text の部品が有効になるときに、最初から入っている文字列を訳す。
    /// </summary>
    [HarmonyPatch(typeof(Text), "OnEnable")]
    internal static class LegacyTextEnablePatch
    {
        /// <summary>有効になる直前に、入っている文字列を訳して設定し直す。</summary>
        private static void Prefix(Text __instance)
        {
            try
            {
                string current = __instance.text;
                string translated = TextHooks.ForLegacyText(__instance, current, "UI.Text の部品の表示開始（OnEnable）");
                if (!ReferenceEquals(translated, current))
                {
                    __instance.text = translated;
                }
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure("UI.Text の部品の表示開始（OnEnable）", ex);
            }
        }
    }

    /// <summary>
    /// 旧来の UI.Text の部品にフォントが代入されるとき（font プロパティへの代入）に、部品が日本語を表示していれば日本語のフォントを保つ。
    /// 操作設定の画面（Rewired の ControlMapper）は、部品を作って文字を設定した後で、テーマのフォント（日本語の字形が無い PassionOne）を代入するため。
    /// </summary>
    [HarmonyPatch(typeof(Text), nameof(Text.font), MethodType.Setter)]
    internal static class LegacyTextFontSetterPatch
    {
        /// <summary>代入されるフォントを、元の処理が動く前に必要なら日本語のフォントへ差し替える。</summary>
        private static void Prefix(Text __instance, ref Font? value)
        {
            value = TextHooks.KeepJapaneseLegacyFont(__instance, value, "UI.Text のフォント設定（font）");
        }
    }
}
