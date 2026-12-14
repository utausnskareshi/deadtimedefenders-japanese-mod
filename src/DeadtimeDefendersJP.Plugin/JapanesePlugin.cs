using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using DeadtimeDefendersJP.Plugin.Fonts;
using DeadtimeDefendersJP.Plugin.Localization;
using DeadtimeDefendersJP.Plugin.Patches;
using HarmonyLib;

namespace DeadtimeDefendersJP.Plugin
{
    /// <summary>
    /// 日本語化プラグインの入口。BepInEx がゲームの起動時に読み込む。
    /// <para>
    /// 1. 同梱の翻訳データ（translations\*.tsv）を読み込む。
    /// 2. 日本語フォントを準備する（実際の作成は、最初に日本語を表示するときに行う）。
    /// 3. ゲームの文字表示の処理に Harmony のパッチを当て、表示の直前に英語を日本語へ差し替える。
    /// 4. 日本語の文が枠に収まらず「…」で省略された表示だけ、文字を縮めて全文を表示する（設定で無効にできる）。
    /// </para>
    /// ゲームのファイルやセーブデータは一切変更しない。通信も行わない。
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, BuildInfo.Version)]
    public sealed class JapanesePlugin : BaseUnityPlugin
    {
        /// <summary>プラグインの識別子。設定ファイル名（BepInEx\config\ddjp.japanese.cfg）にも使われる。</summary>
        public const string PluginGuid = "ddjp.japanese";

        /// <summary>プラグインの表示名。</summary>
        public const string PluginName = "Deadtime Defenders 日本語化";

        /// <summary>翻訳データのフォルダ名（プラグインの DLL と同じ場所）。</summary>
        private const string TranslationsFolder = "translations";

        /// <summary>同梱フォントのフォルダ名（プラグインの DLL と同じ場所）。</summary>
        private const string FontsFolder = "fonts";

        /// <summary>翻訳データの問題をログに出す件数の上限（多すぎるとログが読めなくなるため）。</summary>
        private const int MaxIssuesToLog = 30;

        /// <summary>設定: 訳せなかった文字列をログに記録するかどうか。</summary>
        private ConfigEntry<bool>? _logUntranslated;

        /// <summary>設定: 枠に収まらない日本語の文を、文字を縮めて全文表示するかどうか。</summary>
        private ConfigEntry<bool>? _shrinkToFit;

        /// <summary>BepInEx が最初に呼ぶ初期化処理。</summary>
        private void Awake()
        {
            _logUntranslated = Config.Bind(
                "Debug",
                "LogUntranslated",
                false,
                "true にすると、訳せなかった文字列を BepInEx のログ（BepInEx\\LogOutput.log）に記録します。翻訳の抜けを調べるときに使います。"
                + "変更は、ゲームを起動し直すと反映されます。");
            _shrinkToFit = Config.Bind(
                "Display",
                "ShrinkToFit",
                true,
                "true にすると、日本語の文が枠に収まらず「…」で省略されるとき、その表示だけ文字を縮めて全文を表示します"
                + "（元の大きさの半分まで。半分にしても収まらない文は、その大きさで「…」で省略されます）。false にすると省略されたまま表示します。"
                + "変更は、ゲームを起動し直すと反映されます。");

            string pluginDirectory = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            TextTranslator translator = new TextTranslator(LoadCatalog(Path.Combine(pluginDirectory, TranslationsFolder)), CreateUntranslatedSink());
            var fonts = new JapaneseFontService(Path.Combine(pluginDirectory, FontsFolder), Logger);
            PluginRuntime.Initialize(translator, fonts, Logger);

            int applied = PatchInstaller.ApplyAll(new Harmony(PluginGuid), PatchInstaller.AllPatches, Logger);
            InstallShrinkToFit();
            Logger.LogInfo(PluginName + " " + BuildInfo.Version + " を読み込みました（パッチ " + applied + "/" + PatchInstaller.AllPatches.Count + " 件を適用）。");
        }

        /// <summary>
        /// 枠に収まらない日本語の文を縮めて表示する機能を、設定で有効なときだけ登録する。
        /// ゲームの更新で TextMeshPro の通知が無くなっていた場合などは、理由をログに残してこの機能だけ使わずに続ける（翻訳はそのまま動く）。
        /// </summary>
        private void InstallShrinkToFit()
        {
            if (_shrinkToFit == null || !_shrinkToFit.Value)
            {
                Logger.LogInfo("文字の自動縮小は無効です（設定 Display.ShrinkToFit = false）。長い文は「…」で省略されたまま表示します。");
                return;
            }
            try
            {
                TextAutoFit.Install();
            }
            catch (Exception ex)
            {
                Logger.LogError("文字の自動縮小を有効にできませんでした。長い文は「…」で省略されたまま表示します（翻訳はそのまま使えます）。\n" + ex);
            }
        }

        /// <summary>
        /// 翻訳データを読み込み、件数と問題点をログに出す。読めなかった場合も空の索引で起動を続ける（英語のまま表示される）。
        /// 読み込みや索引の作成で想定していない例外（データの解析の不具合など）が起きた場合も、ここで記録して起動を続ける
        /// （例外が Awake の外へ出ると、パッチも自動縮小も入らないまま、読み込みの完了のログも出ずに止まってしまうため）。
        /// </summary>
        private TranslationCatalog LoadCatalog(string directory)
        {
            var issues = new List<string>();
            TranslationCatalog catalog;
            int files;
            try
            {
                catalog = TranslationLoader.LoadDirectory(directory, issues, out files);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.LogError("翻訳データを読み込めませんでした（英語のまま表示します）: " + directory + "\n" + ex);
                return TranslationCatalog.Empty;
            }
            catch (Exception ex)
            {
                Logger.LogError("翻訳データの読み込み中に予期しないエラーが発生しました（英語のまま起動を続けます）: " + directory + "\n" + ex);
                return TranslationCatalog.Empty;
            }

            Logger.LogInfo("翻訳データを読み込みました: " + files + " ファイル、完全一致 " + catalog.ExactCount + " 件、ひな形 " + catalog.TemplateCount + " 件。");
            for (int i = 0; i < issues.Count && i < MaxIssuesToLog; i++)
            {
                Logger.LogWarning("翻訳データの問題: " + issues[i]);
            }
            if (issues.Count > MaxIssuesToLog)
            {
                Logger.LogWarning("翻訳データの問題はほかに " + (issues.Count - MaxIssuesToLog) + " 件あります。");
            }
            return catalog;
        }

        /// <summary>
        /// 訳せなかった文字列の記録先を作る（設定で有効なときだけ）。
        /// 改行などは 1 行に収まるよう TSV と同じ書き方に直して記録する。
        /// </summary>
        private Action<string>? CreateUntranslatedSink()
        {
            if (_logUntranslated == null || !_logUntranslated.Value)
            {
                return null;
            }
            Logger.LogInfo("訳せなかった文字列をログに記録します（設定 Debug.LogUntranslated = true）。");
            return text => Logger.LogInfo("[未翻訳] " + TextKey.ExactId(text) + "\t" + TranslationTsv.Escape(text));
        }
    }
}
