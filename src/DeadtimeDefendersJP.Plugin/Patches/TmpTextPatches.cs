using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;

namespace DeadtimeDefendersJP.Plugin.Patches
{
    /// <summary>
    /// TextMeshPro の部品に文字列が設定されるとき（text プロパティへの代入）に訳す。
    /// ゲームの文字表示のほとんどはこの経路を通る。
    /// </summary>
    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.text), MethodType.Setter)]
    internal static class TmpTextSetterPatch
    {
        /// <summary>代入される値を、元の処理が動く前に日本語へ差し替える。</summary>
        private static void Prefix(TMP_Text __instance, ref string value)
        {
            value = TextHooks.ForTmp(__instance, value, "TextMeshPro の文字設定（text）");
        }
    }

    /// <summary>
    /// TextMeshPro の SetText(string) で文字列が設定されるときに訳す。
    /// （書式付きの SetText(string, float…) や StringBuilder 版は、ゲーム本体では使われていないため対象にしていない。）
    /// </summary>
    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.SetText), new[] { typeof(string) })]
    internal static class TmpSetTextPatch
    {
        /// <summary>設定される値を、元の処理が動く前に日本語へ差し替える。</summary>
        private static void Prefix(TMP_Text __instance, ref string sourceText)
        {
            sourceText = TextHooks.ForTmp(__instance, sourceText, "TextMeshPro の文字設定（SetText）");
        }
    }

    /// <summary>
    /// 画面の部品が有効になるときに、部品に最初から入っている文字列（ゲームの画面データに保存された文字）を訳す。
    /// この文字はプログラムから代入されないため、text プロパティのパッチだけでは訳せない。
    /// </summary>
    [HarmonyPatch]
    internal static class TmpEnablePatch
    {
        /// <summary>対象にする部品の型（UI 用の TextMeshProUGUI と、3D 空間用の TextMeshPro）。</summary>
        private static readonly Type[] ComponentTypes = { typeof(TextMeshProUGUI), typeof(TextMeshPro) };

        /// <summary>
        /// 対象のメソッドが 1 つでも見つかるか（1 つも無ければ、このパッチだけを適用しない）。
        /// Harmony は適用の途中で何度か呼ぶことがあるため、ここではログを出さない。
        /// </summary>
        private static bool Prepare()
        {
            foreach (Type type in ComponentTypes)
            {
                if (FindOnEnable(type) != null)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 見つかった OnEnable だけを対象にする。見つからない型は警告に残す
        /// （ゲームの更新で片方が無くなっても、もう片方の部品は今までどおり訳せるように）。
        /// </summary>
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var found = new List<MethodBase>();
            foreach (Type type in ComponentTypes)
            {
                MethodBase? method = FindOnEnable(type);
                if (method == null)
                {
                    PluginRuntime.Log?.LogWarning(nameof(TmpEnablePatch) + ": " + type.FullName
                        + ".OnEnable が見つからないため、この種類の部品に最初から入っている文字は英語のまま表示されます。");
                    continue;
                }
                found.Add(method);
            }
            return found;
        }

        /// <summary>有効になる直前に、入っている文字列を訳して設定し直す。</summary>
        private static void Prefix(TMP_Text __instance)
        {
            try
            {
                string current = __instance.text;
                string translated = TextHooks.ForTmp(__instance, current, "TextMeshPro の部品の表示開始（OnEnable）");
                if (!ReferenceEquals(translated, current))
                {
                    __instance.text = translated;
                }
            }
            catch (Exception ex)
            {
                PluginRuntime.ReportFailure("TextMeshPro の部品の表示開始（OnEnable）", ex);
            }
        }

        /// <summary>
        /// 型そのものが宣言している引数なしの OnEnable を探す（見つからなければ null）。
        /// 親の型のメソッドまで探すと、ゲームの更新で上書きが無くなったときに UI 全体の OnEnable に当たってしまうため、宣言されたものに限る。
        /// </summary>
        private static MethodBase? FindOnEnable(Type type)
        {
            return AccessTools.DeclaredMethod(type, "OnEnable", Type.EmptyTypes);
        }
    }
}
