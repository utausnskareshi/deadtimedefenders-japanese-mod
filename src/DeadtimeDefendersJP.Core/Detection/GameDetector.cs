using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace DeadtimeDefendersJP.Core.Detection
{
    /// <summary>
    /// 検出の手がかりになる場所の一覧。不変。
    /// レジストリなど PC の状態から作るが、テストでは任意のフォルダを渡せる。
    /// </summary>
    public sealed class DetectionSources
    {
        /// <summary>手がかりの一覧から作る（一覧は複製して保持する）。</summary>
        /// <param name="epicLauncherDataDirectories">新しい Epic Games Launcher のデータフォルダ（installations.jsonl がある場所）の候補。</param>
        /// <param name="epicManifestDirectories">旧 Epic Games Launcher のマニフェストフォルダの候補。</param>
        /// <param name="epicInstalledListFiles">旧 Epic Games Launcher のインストール済み一覧ファイルの候補。</param>
        /// <param name="epicRegisteredLocations">Windows の「インストールされているアプリ」の登録にあるインストール先の候補。</param>
        /// <param name="notes">手がかりを集める途中で分かった補足（読めなかったレジストリなど）。</param>
        public DetectionSources(
            IEnumerable<string> epicLauncherDataDirectories,
            IEnumerable<string> epicManifestDirectories,
            IEnumerable<string> epicInstalledListFiles,
            IEnumerable<string>? epicRegisteredLocations = null,
            IEnumerable<string>? notes = null)
        {
            EpicLauncherDataDirectories = new List<string>(epicLauncherDataDirectories).AsReadOnly();
            EpicManifestDirectories = new List<string>(epicManifestDirectories).AsReadOnly();
            EpicInstalledListFiles = new List<string>(epicInstalledListFiles).AsReadOnly();
            EpicRegisteredLocations = new List<string>(epicRegisteredLocations ?? new string[0]).AsReadOnly();
            Notes = new List<string>(notes ?? new string[0]).AsReadOnly();
        }

        /// <summary>
        /// 新しい Epic Games Launcher（2026 年に公開された版）のデータフォルダの候補。
        /// インストール情報（installations.jsonl）はこの直下にある。
        /// </summary>
        public IList<string> EpicLauncherDataDirectories { get; }

        /// <summary>旧 Epic Games Launcher のマニフェストフォルダの候補。</summary>
        public IList<string> EpicManifestDirectories { get; }

        /// <summary>旧 Epic Games Launcher のインストール済み一覧ファイルの候補。</summary>
        public IList<string> EpicInstalledListFiles { get; }

        /// <summary>
        /// Epic Games Launcher が Windows の「インストールされているアプリ」に登録したインストール先の候補。
        /// ランチャーの記録が読めない場合の最後の手がかりとして使う。
        /// </summary>
        public IList<string> EpicRegisteredLocations { get; }

        /// <summary>手がかりを集める途中で分かった補足（読めなかったレジストリなど）。検出時にログへ出す。</summary>
        public IList<string> Notes { get; }

        /// <summary>
        /// この PC のレジストリと既定のフォルダから手がかりを集める。
        /// 見つからない項目は単に候補から外れるだけで、例外にはしない（読めなかったものは <see cref="Notes"/> に残す）。
        /// </summary>
        public static DetectionSources FromSystem()
        {
            List<string> notes = new List<string>();

            // 新しい Epic Games Launcher（2026 年に公開された版）はユーザーごとにインストールされ、
            // インストール情報をユーザーごとのデータフォルダ（既定は %LOCALAPPDATA%\com.epicgames.eglv2）の installations.jsonl に書く。
            // データフォルダの場所は、新しいランチャーが HKCU 側の AppDataPath に書く（旧ランチャーの AppDataPath は HKLM 側にある）。
            List<string> epicLauncherDataDirectories = new List<string>();
            AddIfPresent(epicLauncherDataDirectories, ReadRegistry(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Epic Games\EpicGamesLauncher", "AppDataPath", notes));
            AddIfPresent(epicLauncherDataDirectories, CombineIfPresent(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2", notes));

            // 旧 Epic Games Launcher は、インストール情報を PC 共通の場所（既定は %ProgramData%\Epic）に書く。
            List<string> epicManifestDirectories = new List<string>();
            AddIfPresent(epicManifestDirectories, CombineIfPresent(
                ReadRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Epic Games\EpicGamesLauncher", "AppDataPath", notes), "Manifests", notes));
            AddIfPresent(epicManifestDirectories, CombineIfPresent(
                ReadRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Epic Games\EpicGamesLauncher", "AppDataPath", notes), "Manifests", notes));
            AddIfPresent(epicManifestDirectories, ReadRegistry(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Epic Games\EOS", "ModSdkMetadataDir", notes));

            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            AddIfPresent(epicManifestDirectories, CombineIfPresent(programData, @"Epic\EpicGamesLauncher\Data\Manifests", notes));

            List<string> epicInstalledListFiles = new List<string>();
            AddIfPresent(epicInstalledListFiles, CombineIfPresent(programData, @"Epic\UnrealEngineLauncher\LauncherInstalled.dat", notes));

            // Windows の「インストールされているアプリ」の登録（ランチャーがゲームごとに作る）。
            // 新しいランチャーはユーザーごと（HKCU）に、旧ランチャーは PC 共通（HKLM）に作ることがあるため両方を見る。
            const string uninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
            List<string> epicRegisteredLocations = new List<string>();
            AddIfPresent(epicRegisteredLocations, ReadRegistry(RegistryHive.CurrentUser, RegistryView.Default, uninstallRoot + GameLayout.EpicUninstallKeyName, "InstallLocation", notes));
            AddIfPresent(epicRegisteredLocations, ReadRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, uninstallRoot + GameLayout.EpicUninstallKeyName, "InstallLocation", notes));
            AddIfPresent(epicRegisteredLocations, ReadRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, uninstallRoot + GameLayout.EpicUninstallKeyName, "InstallLocation", notes));

            return new DetectionSources(epicLauncherDataDirectories, epicManifestDirectories, epicInstalledListFiles, epicRegisteredLocations, notes);
        }

        /// <summary>
        /// レジストリの文字列値を読む。キーや値が無い・読めない場合は null。
        /// 読めなかった場合は理由を <paramref name="notes"/> に残す（他の候補で検出を続けられるので、例外にはしない）。
        /// </summary>
        private static string? ReadRegistry(RegistryHive hive, RegistryView view, string subKey, string valueName, List<string> notes)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey? key = baseKey.OpenSubKey(subKey))
                {
                    return key == null ? null : key.GetValue(valueName) as string;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                notes.Add("レジストリ（" + hive + @"\" + subKey + " の " + valueName + "）を読めなかったため、この手がかりは使いません: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// フォルダが分かっていれば相対パスを結合して返す。フォルダが無い場合や、パスとして扱えない値の場合は null
        /// （扱えなかった値は <paramref name="notes"/> に残す）。
        /// </summary>
        private static string? CombineIfPresent(string? directory, string relative, List<string> notes)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }

            try
            {
                return Path.Combine(directory!, relative);
            }
            catch (Exception ex) when (PathRules.IsInvalidPathError(ex))
            {
                notes.Add("設定値をパスとして扱えないため、この手がかりは使いません（" + directory + "）: " + ex.Message);
                return null;
            }
        }

        /// <summary>値が空でなければ一覧に追加する。</summary>
        private static void AddIfPresent(List<string> list, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                list.Add(value!);
            }
        }
    }

    /// <summary>ゲームを探した結果。不変。</summary>
    public sealed class DetectionResult
    {
        /// <summary>結果から作る（一覧は複製して保持する）。</summary>
        /// <param name="games">見つかったインストール。</param>
        /// <param name="inProgressDirectories">ランチャーがインストール・更新・削除の途中としているため、対象外にしたフォルダ。</param>
        public DetectionResult(IEnumerable<GameInstallation> games, IEnumerable<string> inProgressDirectories)
        {
            Games = new List<GameInstallation>(games).AsReadOnly();
            InProgressDirectories = new List<string>(inProgressDirectories).AsReadOnly();
        }

        /// <summary>見つかったインストール（見つからなければ空の一覧）。</summary>
        public IList<GameInstallation> Games { get; }

        /// <summary>
        /// ランチャーがインストール・更新・削除の途中としているため、対象外にしたフォルダ。
        /// 見つからなかったときに「インストールされていない」と言い切らず、「終わってから実行してください」と伝えるために使う。
        /// </summary>
        public IList<string> InProgressDirectories { get; }
    }

    /// <summary>インストール済みの Deadtime Defenders を探す入口。</summary>
    public static class GameDetector
    {
        /// <summary>
        /// Epic Games版を探し、見つかったものを返す（見つからなければ空の一覧）。
        /// 一覧で返すのは、将来ほかのストアの版に対応したときに呼び出し側を変えずに済むようにするため。
        /// 見つからなかった理由も知りたい場合は <see cref="Search"/> を使う。
        /// </summary>
        /// <param name="sources">検出の手がかり。</param>
        /// <param name="log">検出中の補足情報（読めなかったファイルなど）の通知先。</param>
        public static IList<GameInstallation> Detect(DetectionSources sources, Action<string> log)
        {
            return Search(sources, log).Games;
        }

        /// <summary>
        /// Epic Games版を探し、見つかったものと、ランチャーの処理の途中のため対象外にしたフォルダを返す。
        /// </summary>
        /// <param name="sources">検出の手がかり。</param>
        /// <param name="log">検出中の補足情報（読めなかったファイルなど）の通知先。</param>
        public static DetectionResult Search(DetectionSources sources, Action<string> log)
        {
            // 手がかりを集める段階で読めなかったものも、検出の補足として伝える。
            foreach (string note in sources.Notes)
            {
                log(note);
            }

            EpicSearchResult epic = EpicLocator.Search(
                sources.EpicLauncherDataDirectories,
                sources.EpicManifestDirectories,
                sources.EpicInstalledListFiles,
                sources.EpicRegisteredLocations,
                log);

            List<GameInstallation> found = new List<GameInstallation>();
            if (epic.Installation != null)
            {
                found.Add(epic.Installation);
            }

            return new DetectionResult(found, epic.InProgressDirectories);
        }

        /// <summary>
        /// 管理者として起動し直す前に検出したゲームフォルダ（<paramref name="knownRoot"/>）があれば、それを使う。
        /// 無い場合や、ゲームのフォルダとして使えない場合は（その旨をログに残して）通常どおり探した結果を使う。
        ///
        /// 起動し直すときに UAC で別のアカウントの資格情報を入力すると、そのアカウントの場所（HKCU や %LOCALAPPDATA%）を
        /// 読むことになり、探し直すと見つからないか、別のインストールを見つけてしまう。そのため検出済みのフォルダを引き継ぐ。
        ///
        /// ただし引き継いだフォルダでも、今のアカウントで読めるランチャーの記録は読み、ランチャーがそのフォルダを
        /// インストール・更新・削除の途中としていれば使わない（起動し直すまでの間に更新が始まった場合や、
        /// 「再検出」のときにも、途中のフォルダを変更しないため）。記録が読めなければ（別のアカウントの場合など）、今までどおり使う。
        /// 完全なパスでない値（相対パス）は、起動したフォルダによって指す場所が変わるので使わない。
        /// </summary>
        /// <param name="knownRoot">起動し直す前に検出したゲームのフォルダ（無ければ null）。</param>
        /// <param name="sources">通常どおり探すときの手がかりを作る関数。</param>
        /// <param name="log">検出中の補足情報の通知先。</param>
        public static DetectionResult SearchWithKnownRoot(string? knownRoot, Func<DetectionSources> sources, Action<string> log)
        {
            DetectionResult searched = Search(sources(), log);
            if (string.IsNullOrEmpty(knownRoot))
            {
                return searched;
            }

            string root = knownRoot!;
            try
            {
                if (!PathRules.IsFullyQualified(root))
                {
                    log("管理者として起動し直す前に検出したフォルダが完全なパスではないため、探し直します: " + root);
                    return searched;
                }

                if (IsInProgress(root, searched.InProgressDirectories))
                {
                    log("管理者として起動し直す前に検出したフォルダは、Epic Games Launcher がインストール・更新・削除の途中のため使いません: " + root);
                    return searched;
                }

                if (GameLayout.IsGameRoot(root))
                {
                    log("管理者として起動し直す前に検出したゲームのフォルダを使います: " + root);
                    return new DetectionResult(new[] { new GameInstallation(StoreEdition.Epic, root) }, searched.InProgressDirectories);
                }

                log("管理者として起動し直す前に検出したフォルダにゲームのファイルが見つからないため、探し直します: " + root);
            }
            catch (Exception ex) when (PathRules.IsInvalidPathError(ex))
            {
                log("管理者として起動し直す前に検出したフォルダをパスとして扱えないため、探し直します（" + root + "）: " + ex.Message);
            }

            return searched;
        }

        /// <summary>
        /// フォルダが、ランチャーの処理の途中として対象外にしたフォルダのどれかと同じか（表記の違いはそろえて比べる）。
        /// パスとして扱えない場合は例外（呼び出し側で、使えないフォルダとして扱う）。
        /// </summary>
        private static bool IsInProgress(string root, IEnumerable<string> inProgressDirectories)
        {
            string normalized = PathRules.NormalizeDirectory(root);
            return inProgressDirectories.Any(directory => PathRules.Comparer.Equals(directory, normalized));
        }
    }
}
