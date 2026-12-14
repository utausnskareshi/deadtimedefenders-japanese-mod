using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace DeadtimeDefendersJP.Plugin.Patches
{
    /// <summary>
    /// Harmony のパッチを 1 つずつ適用する。
    /// 1 つのパッチが（ゲームの更新などで）適用できなくても、ほかのパッチとゲームの起動は続ける。
    /// 適用できなかった箇所は英語のまま表示される。
    /// </summary>
    internal static class PatchInstaller
    {
        /// <summary>このプラグインのパッチの一覧（適用する順）。</summary>
        public static readonly IReadOnlyList<Type> AllPatches = new[]
        {
            typeof(TmpTextSetterPatch),
            typeof(TmpSetTextPatch),
            typeof(TmpEnablePatch),
            typeof(LegacyTextSetterPatch),
            typeof(LegacyTextEnablePatch),
            typeof(LegacyTextFontSetterPatch),
            typeof(TextAnimatorConvertTextPatch),
            typeof(DialogueTextReplacePatch),
            typeof(DialogueControlsReplacePatch),
            typeof(KeywordReplacePatch),
            typeof(CutsceneTextPatch),
            typeof(HeroNamePatch),
            typeof(SaveSlotLastSavedPatch),
        };

        /// <summary>
        /// パッチを適用し、適用できた数を返す。
        /// </summary>
        /// <param name="harmony">パッチを当てる Harmony のインスタンス</param>
        /// <param name="patches">パッチのクラスの一覧</param>
        /// <param name="log">ログの出力先</param>
        public static int ApplyAll(Harmony harmony, IEnumerable<Type> patches, ManualLogSource log)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }
            if (patches == null)
            {
                throw new ArgumentNullException(nameof(patches));
            }
            if (log == null)
            {
                throw new ArgumentNullException(nameof(log));
            }

            int applied = 0;
            foreach (Type patch in patches)
            {
                try
                {
                    List<MethodInfo>? replaced = harmony.CreateClassProcessor(patch).Patch();
                    if (replaced == null || replaced.Count == 0)
                    {
                        log.LogWarning(patch.Name + ": 対象のメソッドが見つからないため適用しませんでした（この箇所は英語のまま表示されます）。");
                        continue;
                    }
                    applied++;
                }
                catch (Exception ex)
                {
                    log.LogError(patch.Name + ": 適用に失敗しました（この箇所は英語のまま表示されます）。\n" + ex);
                }
            }
            return applied;
        }
    }
}
