using System.IO;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// ゲームと、このツールが置くファイルの配置に関する定数。
    /// 相対パスはすべてゲームのルートフォルダからの相対で、区切りは「\」に統一する。
    /// </summary>
    public static class GameLayout
    {
        /// <summary>ゲーム本体の exe 名。</summary>
        public const string ExeName = "DeadtimeDefenders.exe";

        /// <summary>ゲームのデータフォルダ名。</summary>
        public const string DataDirName = "DeadtimeDefenders_Data";

        /// <summary>ゲームのスクリプト本体（ゲームのルートとして妥当かの判定に使う）。</summary>
        public const string GameAssemblyFile = @"DeadtimeDefenders_Data\Managed\Assembly-CSharp.dll";

        /// <summary>実行中かどうかの判定に使うプロセス名（拡張子なし）。</summary>
        public const string ProcessName = "DeadtimeDefenders";

        /// <summary>
        /// Epic Games Launcher 内部でのアプリ名。旧ランチャーのマニフェスト（*.item）の AppName、
        /// 新しいランチャーのインストール情報（installations.jsonl）の artifactId に当たり、ストアの商品ごとに固定。
        /// </summary>
        public const string EpicAppName = "23cbdd44de914e9caec216acefc51f9b";

        /// <summary>
        /// Epic Games Launcher が Windows の「インストールされているアプリ」に登録するキーの名前
        /// （HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall の下。値 InstallLocation にインストール先が入る）。
        /// </summary>
        public const string EpicUninstallKeyName = "EpicGames-" + EpicAppName;

        /// <summary>MOD ローダー（BepInEx）のフォルダ。</summary>
        public const string LoaderDir = "BepInEx";

        /// <summary>BepInEx 本体の DLL。これがあれば BepInEx が導入されているとみなす。</summary>
        public const string LoaderCoreFile = @"BepInEx\core\BepInEx.dll";

        /// <summary>ゲーム起動時に BepInEx を読み込ませるためのプロキシ DLL（UnityDoorstop）。</summary>
        public const string LoaderProxyFile = "winhttp.dll";

        /// <summary>UnityDoorstop の設定（どの DLL を読み込むか）。ゲームのルートに置く。</summary>
        public const string DoorstopConfigFile = "doorstop_config.ini";

        /// <summary>UnityDoorstop の版を記したファイル。ゲームのルートに置く。</summary>
        public const string DoorstopVersionFile = ".doorstop_version";

        /// <summary>BepInEx 本体（プリローダーとその依存 DLL）のフォルダ。</summary>
        public const string LoaderCoreDir = @"BepInEx\core";

        /// <summary>BepInEx のプラグイン置き場。</summary>
        public const string PluginsDir = @"BepInEx\plugins";

        /// <summary>BepInEx のパッチャー置き場（他の MOD が使うことがある）。</summary>
        public const string PatchersDir = @"BepInEx\patchers";

        /// <summary>このツールのプラグインを置くフォルダ。プラグイン本体・翻訳データ・フォントはすべてこの下に置く。</summary>
        public const string OwnPluginDir = @"BepInEx\plugins\DeadtimeDefendersJP";

        /// <summary>このツールのプラグイン本体。</summary>
        public const string OwnPluginFile = @"BepInEx\plugins\DeadtimeDefendersJP\DeadtimeDefendersJP.Plugin.dll";

        /// <summary>
        /// 適用内容の記録（何を追加したか、適用前のフォルダがどうなっていたか）。復元・修復はこの記録に従って行う。
        /// ゲームのルートに置く。プラグインのフォルダや BepInEx のフォルダの中に置くと、そのフォルダだけを手で消されたときに
        /// 記録も一緒に失われ、残った BepInEx がこのツールのものか分からなくなるため。
        /// </summary>
        public const string ManifestFile = "DeadtimeDefendersJP-install.json";

        /// <summary>
        /// 適用内容の記録を書き換えるときの一時ファイル。ここに書き終えてから記録と入れ替えるので、
        /// 書き換えの途中で中断しても、古い記録か新しい記録のどちらかが必ず残る。
        /// </summary>
        public const string ManifestTempFile = ManifestFile + ".tmp";

        /// <summary>プラグインの設定ファイル（初回起動時に BepInEx が自動生成する）。</summary>
        public const string OwnPluginConfigFile = @"BepInEx\config\ddjp.japanese.cfg";

        /// <summary>BepInEx がゲームの起動のたびに書き直すログ。</summary>
        public const string LoaderLogFile = @"BepInEx\LogOutput.log";

        /// <summary>BepInEx 本体の設定ファイル（初回起動時に BepInEx が自動生成する）。</summary>
        public const string LoaderConfigFile = @"BepInEx\config\BepInEx.cfg";

        /// <summary>BepInEx がプラグインの読み込み結果などを保存するキャッシュのフォルダ（起動のたびに更新される）。</summary>
        public const string LoaderCacheDir = @"BepInEx\cache";

        /// <summary>
        /// BepInEx のプリローダーが致命的なエラーのときにゲームのルートへ書くログ（preloader_日時.log）か。
        /// BepInEx フォルダの外に書かれるので、BepInEx のファイルとして扱うにはこの判定が要る。
        /// </summary>
        /// <param name="relativePath">ゲームのルートからの相対パス。</param>
        public static bool IsPreloaderLog(string relativePath)
        {
            string path = relativePath.Replace('/', '\\').Trim('\\');
            return path.IndexOf('\\') < 0
                && path.StartsWith("preloader_", System.StringComparison.OrdinalIgnoreCase)
                && path.EndsWith(".log", System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// ゲームの起動時に BepInEx を読み込む入口としての順位を返す（純粋関数）。
        /// winhttp.dll（入口そのもの）は 2、UnityDoorstop の設定（doorstop_config.ini・.doorstop_version）は 1、それ以外は 0。
        ///
        /// 適用・修復では順位の低いものから書き（入口を最後に置く）、元に戻すでは順位の高いものから消す（入口を最初に外す）。
        /// こうすると、途中で中断・失敗しても入口が無いか、入口の先がすべてそろっているかのどちらかになり、
        /// ゲームが書きかけの BepInEx を読み込もうとすること（BepInEx が起動に失敗して記録を残すこと）が無くなる。
        /// </summary>
        /// <param name="relativePath">ゲームのルートからの相対パス。</param>
        public static int LoaderEntryRank(string relativePath)
        {
            string path = relativePath.Replace('/', '\\').Trim('\\');
            if (string.Equals(path, LoaderProxyFile, System.StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }

            return string.Equals(path, DoorstopConfigFile, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, DoorstopVersionFile, System.StringComparison.OrdinalIgnoreCase)
                ? 1
                : 0;
        }

        /// <summary>
        /// 指定フォルダがゲームのルートとして妥当か（exe とゲームのスクリプト本体があるか）を調べる。
        /// </summary>
        public static bool IsGameRoot(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }

            return File.Exists(Path.Combine(directory, ExeName))
                && File.Exists(Path.Combine(directory, GameAssemblyFile));
        }
    }
}
