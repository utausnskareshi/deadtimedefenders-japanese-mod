using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace DeadtimeDefendersJP.Core.Detection
{
    /// <summary>Epic Games版を探した結果。不変。</summary>
    public sealed class EpicSearchResult
    {
        /// <summary>結果から作る（一覧は複製して保持する）。</summary>
        /// <param name="installation">見つかったインストール（見つからなければ null）。</param>
        /// <param name="inProgressDirectories">ランチャーがインストール・更新・削除の途中としているため、対象外にしたフォルダ。</param>
        public EpicSearchResult(GameInstallation? installation, IEnumerable<string> inProgressDirectories)
        {
            Installation = installation;
            InProgressDirectories = new List<string>(inProgressDirectories).AsReadOnly();
        }

        /// <summary>見つかったインストール（見つからなければ null）。</summary>
        public GameInstallation? Installation { get; }

        /// <summary>
        /// Epic Games Launcher がインストール・更新・削除の途中としているため、対象外にしたフォルダ（表記をそろえたもの。見つけた順）。
        /// 見つからなかったときに「インストールされていない」と言い切らず、理由を伝えるために使う。
        /// </summary>
        public IList<string> InProgressDirectories { get; }
    }

    /// <summary>旧 Epic Games Launcher の「*.item」から読んだ、Deadtime Defenders 本体の記録。不変。</summary>
    public sealed class EpicItemRecord
    {
        /// <summary>記録の値から作る。</summary>
        /// <param name="installLocation">インストール先（書かれていなければ null）。</param>
        /// <param name="isIncomplete">インストールや更新の途中か（"bIsIncompleteInstall": true）。</param>
        public EpicItemRecord(string? installLocation, bool isIncomplete)
        {
            InstallLocation = installLocation;
            IsIncomplete = isIncomplete;
        }

        /// <summary>インストール先（書かれていなければ null）。</summary>
        public string? InstallLocation { get; }

        /// <summary>インストールや更新の途中か（"bIsIncompleteInstall": true の記録）。</summary>
        public bool IsIncomplete { get; }
    }

    /// <summary>
    /// Epic Games版のインストール先を探す。
    ///
    /// 新しい Epic Games Launcher（2026 年に公開された版）は、ユーザーごとのデータフォルダにある
    /// installations.jsonl にインストールを記録する（<see cref="EpicInstallationLog"/>）。その artifactId と dir を読む。
    /// 新しいランチャーは初回の起動時に旧ランチャーを削除し、旧ランチャーの記録も残さない。
    ///
    /// 旧ランチャーは、インストール済みアプリごとに「*.item」という JSON をマニフェストフォルダに置く。
    /// その中の AppName と InstallLocation を読む。補助として LauncherInstalled.dat（インストール済み一覧）も見る。
    /// 旧ランチャーを使い続けている PC のために、こちらも引き続き調べる。
    ///
    /// どちらのランチャーの記録も読めない場合に備えて、ランチャーが Windows の「インストールされているアプリ」に
    /// 登録したインストール先（レジストリの Uninstall キーの InstallLocation）も、最後の候補として調べる。
    /// </summary>
    public static class EpicLocator
    {
        /// <summary>
        /// 登録ファイル（installations.jsonl・*.item・LauncherInstalled.dat）として読む大きさの上限（32 MiB）。
        /// どれも通常は数 KB で、これを超えるものは壊れているとみなして読まない
        /// （全体を読み込んでメモリが足りなくなり、起動時の検出ごと止まるのを防ぐため）。
        /// </summary>
        private const long MaxRecordFileBytes = 32L * 1024 * 1024;

        /// <summary>
        /// 新しいランチャーのデータフォルダ、旧ランチャーのマニフェストフォルダと一覧ファイル、
        /// Windows のアプリ登録にあるインストール先の候補から、Deadtime Defenders のインストールを探す。見つからなければ null。
        /// 読めないファイルは飛ばして続行し、その旨を <paramref name="log"/> に伝える。
        /// 見つからなかった理由（ランチャーの処理の途中かどうか）も知りたい場合は <see cref="Search"/> を使う。
        /// </summary>
        /// <param name="launcherDataDirectories">新しいランチャーのデータフォルダ（installations.jsonl がある場所）の候補。</param>
        /// <param name="manifestDirectories">旧ランチャーのマニフェストフォルダ（*.item がある場所）の候補。</param>
        /// <param name="installedListFiles">旧ランチャーのインストール済み一覧ファイル（LauncherInstalled.dat）の候補。</param>
        /// <param name="registeredLocations">Windows のアプリ登録にあるインストール先の候補。</param>
        /// <param name="log">検出中の補足情報（読めなかったファイルなど）の通知先。</param>
        public static GameInstallation? Find(
            IEnumerable<string> launcherDataDirectories,
            IEnumerable<string> manifestDirectories,
            IEnumerable<string> installedListFiles,
            IEnumerable<string> registeredLocations,
            Action<string> log)
        {
            return Search(launcherDataDirectories, manifestDirectories, installedListFiles, registeredLocations, log).Installation;
        }

        /// <summary>
        /// <see cref="Find"/> と同じ手順で探し、見つかったインストールと、ランチャーの処理の途中のため対象外にしたフォルダを返す。
        /// </summary>
        public static EpicSearchResult Search(
            IEnumerable<string> launcherDataDirectories,
            IEnumerable<string> manifestDirectories,
            IEnumerable<string> installedListFiles,
            IEnumerable<string> registeredLocations,
            Action<string> log)
        {
            CandidateList candidates = CollectCandidates(launcherDataDirectories, manifestDirectories, installedListFiles, registeredLocations, log);

            // 同じフォルダが複数の記録にある場合は 1 回だけ調べる（「ゲームのファイルが見つかりません」を繰り返さないため）
            HashSet<string> tried = new HashSet<string>(PathRules.Comparer);
            foreach (string candidate in candidates.Locations)
            {
                string? key = TryNormalizeDirectory(candidate);
                if (key != null && !tried.Add(key))
                {
                    continue;
                }

                if (!PathRules.IsFullyQualified(candidate))
                {
                    // 相対パスは、このツールを起動したフォルダを基準に解決されてしまい、ゲームとは関係のない場所を指す
                    // （壊れた記録や作られた記録で、起動したフォルダの下の別のフォルダをゲームとみなさないため）。
                    log("Epic Games Launcher の登録にあるインストール先が完全なパスではないため飛ばします（" + candidate + "）。");
                    continue;
                }

                try
                {
                    if (GameLayout.IsGameRoot(candidate))
                    {
                        return new EpicSearchResult(new GameInstallation(StoreEdition.Epic, candidate), candidates.InProgressDirectories);
                    }
                }
                catch (Exception ex) when (PathRules.IsInvalidPathError(ex))
                {
                    // 登録情報が壊れていて、インストール先がパスとして扱えない（不正な文字を含むなど）。起動を止めずに次の候補へ進む。
                    log("Epic Games Launcher の登録にあるインストール先をパスとして扱えないため飛ばします（" + candidate + "）: " + ex.Message);
                    continue;
                }

                log("Epic Games Launcher の登録はありますが、ゲームのファイルが見つかりません: " + candidate);
            }

            return new EpicSearchResult(null, candidates.InProgressDirectories);
        }

        /// <summary>
        /// 「*.item」の内容が Deadtime Defenders 本体のものなら、その記録（インストール先と、途中かどうか）を返す（純粋関数）。
        /// 別のアプリや DLC の場合は null。JSON として読めない場合は例外。
        /// </summary>
        public static EpicItemRecord? ParseItem(string json)
        {
            EpicItem? item = JsonFiles.Deserialize<EpicItem>(json);
            if (item == null || !IsTargetApp(item.AppName))
            {
                return null;
            }

            return new EpicItemRecord(
                string.IsNullOrEmpty(item.InstallLocation) ? null : item.InstallLocation,
                item.IsIncompleteInstall == true);
        }

        /// <summary>
        /// 「*.item」の内容が Deadtime Defenders 本体のものなら、インストール先を返す（純粋関数）。
        /// 別のアプリや DLC の場合と、インストール先が書かれていない場合は null。JSON として読めない場合は例外。
        /// </summary>
        public static string? ParseItemInstallLocation(string json)
        {
            EpicItemRecord? record = ParseItem(json);
            return record == null ? null : record.InstallLocation;
        }

        /// <summary>
        /// LauncherInstalled.dat の内容から、Deadtime Defenders のインストール先を返す（純粋関数）。無ければ null。
        /// </summary>
        public static string? ParseInstalledListLocation(string json)
        {
            EpicInstalledList? list = JsonFiles.Deserialize<EpicInstalledList>(json);
            if (list == null || list.InstallationList == null)
            {
                return null;
            }

            foreach (EpicItem item in list.InstallationList)
            {
                if (item != null && IsTargetApp(item.AppName) && !string.IsNullOrEmpty(item.InstallLocation))
                {
                    return item.InstallLocation;
                }
            }

            return null;
        }

        /// <summary>
        /// Epic Games Launcher 内部のアプリ名（旧ランチャーの AppName、新しいランチャーの artifactId）が
        /// Deadtime Defenders 本体のものか（大文字小文字は区別しない）。
        /// </summary>
        private static bool IsTargetApp(string? appName)
        {
            return string.Equals(appName, GameLayout.EpicAppName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>ランチャーの処理の途中のため、フォルダを対象外にしたことを伝える文。</summary>
        private static string InProgressMessage(string directory)
        {
            return "Epic Games Launcher でのインストール・更新・削除のいずれかが終わっていないため、このフォルダは対象外にしました。"
                + "終わってから、もう一度お試しください: " + directory;
        }

        /// <summary>
        /// 登録情報からインストール先の候補を集める（存在確認は呼び出し側で行う）。
        /// 新しいランチャーの記録を先に並べる（新しいランチャーは旧ランチャーを削除して置き換わるため、
        /// 両方の記録が残っていれば、新しいランチャーの記録がいまの状態を表す）。
        /// Windows のアプリ登録はランチャーの記録より大まかな手がかりなので、最後に並べる。
        ///
        /// ランチャーがインストール・更新・削除の途中とするフォルダは候補にしない（ランチャーがゲームのファイルを
        /// 書き換えている間に、日本語化や元に戻す操作をしないため）。
        /// ・新しいランチャーが途中とするフォルダは、同じフォルダの完了の記録・旧ランチャーの記録・アプリ登録があっても除く。
        ///   さらにその間は、旧ランチャーの記録やアプリ登録が指す別の場所も使わない（古いコピーが残っているだけの場所を、
        ///   更新中の本来のフォルダの代わりに日本語化してしまわないため）。
        /// ・旧ランチャーが途中とするフォルダ（"bIsIncompleteInstall": true）は、旧ランチャーの記録とアプリ登録から除く。
        ///   ただし新しいランチャーが完了とするフォルダは、新しいランチャーの記録の方が新しい情報なので、除かず途中ともみなさない
        ///   （<see cref="LegacyInProgress"/>）。
        /// パスとして扱えない値の途中の記録は、実在のフォルダを指さないので、ほかの記録を除く理由にはしない。
        /// </summary>
        private static CandidateList CollectCandidates(
            IEnumerable<string> launcherDataDirectories,
            IEnumerable<string> manifestDirectories,
            IEnumerable<string> installedListFiles,
            IEnumerable<string> registeredLocations,
            Action<string> log)
        {
            LauncherScan launcher = ScanLauncherData(launcherDataDirectories, log);
            LegacyScan legacy = ScanLegacyRecords(manifestDirectories, installedListFiles, log);

            List<string> launcherInProgressList = NormalizeAll(launcher.IncompleteDirectories);
            HashSet<string> launcherInProgress = new HashSet<string>(launcherInProgressList, PathRules.Comparer);
            HashSet<string> launcherCompleted = new HashSet<string>(NormalizeAll(launcher.CompletedDirectories), PathRules.Comparer);
            List<string> legacyInProgressList = LegacyInProgress(legacy.IncompleteLocations, launcherInProgress, launcherCompleted, log);
            HashSet<string> legacyInProgress = new HashSet<string>(legacyInProgressList, PathRules.Comparer);

            List<string> locations = new List<string>();
            foreach (string directory in launcher.CompletedDirectories)
            {
                // 同じフォルダに途中の記録もあれば、途中の方を信じて除く（途中である旨は記録を読んだときにログへ出している）
                string? normalized = TryNormalizeDirectory(directory);
                if (normalized != null && launcherInProgress.Contains(normalized))
                {
                    continue;
                }

                locations.Add(directory);
            }

            HashSet<string> reportedElsewhere = new HashSet<string>(PathRules.Comparer);
            IEnumerable<string> fallbacks = legacy.Locations
                .Concat(registeredLocations.Where(location => !string.IsNullOrWhiteSpace(location)));
            foreach (string fallback in fallbacks)
            {
                string? normalized = TryNormalizeDirectory(fallback);
                if (normalized != null && (launcherInProgress.Contains(normalized) || legacyInProgress.Contains(normalized)))
                {
                    // 途中である旨は、すでにログへ出している
                    continue;
                }

                if (normalized != null && launcherInProgress.Count > 0 && !launcherCompleted.Contains(normalized))
                {
                    if (reportedElsewhere.Add(normalized))
                    {
                        log("新しい Epic Games Launcher がこのゲームのインストール・更新・削除の途中のため、"
                            + "ほかの記録が指す場所は古い記録とみなして使いません: " + fallback);
                    }

                    continue;
                }

                locations.Add(fallback);
            }

            List<string> inProgress = new List<string>();
            HashSet<string> seen = new HashSet<string>(PathRules.Comparer);
            foreach (string directory in launcherInProgressList.Concat(legacyInProgressList))
            {
                if (seen.Add(directory))
                {
                    inProgress.Add(directory);
                }
            }

            return new CandidateList(locations, inProgress);
        }

        /// <summary>
        /// 旧ランチャーが途中とするフォルダ（表記をそろえ、重複を除いたもの）を、新しいランチャーの記録と突き合わせて決める。
        /// 対象外にするフォルダは、その旨をログに残す。
        /// ・新しいランチャーが完了とするフォルダは含めない。新しいランチャーに置き換わる前の古い記録が残っているだけなので、
        ///   対象外にした旨も出さない（実際には新しいランチャーの記録から使うため）。
        /// ・新しいランチャーも途中とするフォルダは含めるが、その旨は新しいランチャーの記録を読んだときにログへ出しているので繰り返さない。
        /// ・パスとして扱えない値は、実在のフォルダを指さないので含めない（ほかの記録を除く理由にしない）。途中である旨だけ伝える。
        /// </summary>
        private static List<string> LegacyInProgress(
            IEnumerable<string> incompleteLocations,
            HashSet<string> launcherInProgress,
            HashSet<string> launcherCompleted,
            Action<string> log)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(PathRules.Comparer);
            foreach (string location in incompleteLocations)
            {
                string? normalized = TryNormalizeDirectory(location);
                if (normalized == null)
                {
                    log(InProgressMessage(location));
                    continue;
                }

                if ((launcherCompleted.Contains(normalized) && !launcherInProgress.Contains(normalized)) || !seen.Add(normalized))
                {
                    continue;
                }

                if (!launcherInProgress.Contains(normalized))
                {
                    log(InProgressMessage(location));
                }

                result.Add(normalized);
            }

            return result;
        }

        /// <summary>パスの一覧の表記をそろえる。パスとして扱えない値は除く（元の一覧は変更しない）。</summary>
        private static List<string> NormalizeAll(IEnumerable<string> directories)
        {
            List<string> result = new List<string>();
            foreach (string directory in directories)
            {
                string? normalized = TryNormalizeDirectory(directory);
                if (normalized != null)
                {
                    result.Add(normalized);
                }
            }

            return result;
        }

        /// <summary>
        /// 新しいランチャーのデータフォルダにあるインストール情報（installations.jsonl）から、Deadtime Defenders の記録を集める。
        /// 同じデータフォルダは 1 回だけ読む（レジストリの値と既定の場所が同じ場合など）。
        /// インストールや更新の途中の記録は、その旨をログに残して <see cref="LauncherScan.IncompleteDirectories"/> に入れる。
        /// </summary>
        private static LauncherScan ScanLauncherData(IEnumerable<string> dataDirectories, Action<string> log)
        {
            List<string> completed = new List<string>();
            List<string> incomplete = new List<string>();
            HashSet<string> visited = new HashSet<string>(PathRules.Comparer);

            foreach (string dataDirectory in dataDirectories)
            {
                // Directory.Exists は、パスとして扱えない値でも例外にせず false を返す
                if (string.IsNullOrEmpty(dataDirectory) || !Directory.Exists(dataDirectory))
                {
                    continue;
                }

                if (!visited.Add(TryNormalizeDirectory(dataDirectory) ?? dataDirectory))
                {
                    continue;
                }

                string logFile = Path.Combine(dataDirectory, EpicInstallationLog.FileName);
                if (!File.Exists(logFile))
                {
                    continue;
                }

                string? text = ReadSharedText(logFile, "インストール情報", log);
                if (text == null)
                {
                    continue;
                }

                EpicInstallationLogContent content = EpicInstallationLog.Parse(text);
                if (content.HeaderVersion.HasValue && content.HeaderVersion.Value != EpicInstallationLog.KnownVersion)
                {
                    // 形式が変わっていても読める項目は使う。正しく読めていない可能性を、原因を追えるよう伝える
                    log("Epic Games Launcher のインストール情報の形式（version "
                        + content.HeaderVersion.Value.ToString(CultureInfo.InvariantCulture)
                        + "）が、このツールが確かめた形式（version "
                        + EpicInstallationLog.KnownVersion.ToString(CultureInfo.InvariantCulture)
                        + "）と違うため、正しく検出できない可能性があります（" + logFile + "）。");
                }

                if (content.UnreadableLineCount > 0)
                {
                    log("Epic Games Launcher のインストール情報に読めない行が "
                        + content.UnreadableLineCount.ToString(CultureInfo.InvariantCulture)
                        + " 行あったため、その行は飛ばしました（" + logFile + "）。");
                }

                foreach (EpicInstallationRecord record in content.Records)
                {
                    if (!IsTargetApp(record.ArtifactId))
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(record.InstallDirectory))
                    {
                        log("Epic Games Launcher のインストール情報に Deadtime Defenders の記録がありますが、"
                            + "インストール先が書かれていないため飛ばします（" + logFile + "）。");
                        continue;
                    }

                    if (record.IsIncomplete)
                    {
                        log(InProgressMessage(record.InstallDirectory!));
                        incomplete.Add(record.InstallDirectory!);
                        continue;
                    }

                    completed.Add(record.InstallDirectory!);
                }
            }

            return new LauncherScan(completed, incomplete);
        }

        /// <summary>
        /// ランチャーが書き込み中でも読めるよう、書き込み・削除を妨げない共有モードでファイルを読む
        /// （File.ReadAllText は書き込みの共有を許さないため、ランチャーが追記のために開いていると読めない）。
        /// 読めない場合と、大きすぎて壊れているとみなした場合は null（その旨はログに残す）。
        /// </summary>
        /// <param name="what">ログに出すファイルの呼び名（「インストール情報」「登録情報」）。</param>
        private static string? ReadSharedText(string file, string what, Action<string> log)
        {
            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length > MaxRecordFileBytes)
                    {
                        log("Epic Games Launcher の" + what + "が大きすぎる（"
                            + stream.Length.ToString(CultureInfo.InvariantCulture)
                            + " バイト）ため、壊れているとみなして飛ばします（" + file + "）。");
                        return null;
                    }

                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || PathRules.IsInvalidPathError(ex))
            {
                // パスとして扱えない場所（登録フォルダが「\\.\pipe\」で、ファイルではなくパイプを開こうとした場合など）も、
                // 読めなかったファイルとして飛ばし、ほかの記録で検出を続ける。
                log("Epic Games Launcher の" + what + "を読めなかったため飛ばします（" + file + "）: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// フォルダのパスの表記をそろえる（同じフォルダかどうかの比較に使う）。
        /// パスとして扱えない値と、完全なパスでない値（相対パス。起動したフォルダによって指す場所が変わる）なら null。
        /// そうした値が候補に残った場合は、<see cref="Search"/> がその旨をログに残して飛ばす。
        /// 途中の記録にそうした値があっても、実在のフォルダを指すとは限らないので、ほかの記録を除く理由にはしない。
        /// </summary>
        private static string? TryNormalizeDirectory(string directory)
        {
            if (!PathRules.IsFullyQualified(directory))
            {
                return null;
            }

            try
            {
                return PathRules.NormalizeDirectory(directory);
            }
            catch (Exception ex) when (PathRules.IsInvalidPathError(ex))
            {
                return null;
            }
        }

        /// <summary>
        /// 旧ランチャーの登録情報から、インストール先の候補と、インストールや更新の途中のフォルダを集める（存在確認は呼び出し側で行う）。
        /// </summary>
        private static LegacyScan ScanLegacyRecords(
            IEnumerable<string> manifestDirectories,
            IEnumerable<string> installedListFiles,
            Action<string> log)
        {
            List<string> locations = new List<string>();
            List<string> incomplete = new List<string>();

            foreach (string directory in manifestDirectories)
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    continue;
                }

                foreach (string itemFile in ListItemFiles(directory, log))
                {
                    EpicItemRecord? item = ReadRecord(itemFile, ParseItem, log);
                    if (item == null)
                    {
                        // 別のアプリの記録、または読めない記録（読めなかった旨はログに残している）
                        continue;
                    }

                    if (item.InstallLocation == null)
                    {
                        log("Epic Games Launcher の登録に Deadtime Defenders の記録がありますが、"
                            + "インストール先が書かれていないため飛ばします（" + itemFile + "）。");
                        continue;
                    }

                    if (item.IsIncomplete)
                    {
                        // 途中である旨のログは、新しいランチャーの記録と突き合わせてから出す（LegacyInProgress）
                        incomplete.Add(item.InstallLocation);
                        continue;
                    }

                    locations.Add(item.InstallLocation);
                }
            }

            foreach (string listFile in installedListFiles)
            {
                if (string.IsNullOrEmpty(listFile) || !File.Exists(listFile))
                {
                    continue;
                }

                string? location = ReadRecord(listFile, ParseInstalledListLocation, log);
                if (location != null)
                {
                    locations.Add(location);
                }
            }

            return new LegacyScan(locations, incomplete);
        }

        /// <summary>マニフェストフォルダ内の「*.item」を列挙する。読めない場合は空（読めなかった旨はログに残す）。</summary>
        private static string[] ListItemFiles(string directory, Action<string> log)
        {
            try
            {
                return Directory.GetFiles(directory, "*.item");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                log("Epic Games Launcher の登録フォルダを読めなかったため飛ばします（" + directory + "）: " + ex.Message);
                return new string[0];
            }
        }

        /// <summary>
        /// 登録ファイルを読み、<paramref name="parse"/> で必要な値を取り出す。
        /// 読めない・大きすぎる・JSON として壊れている場合は null（その旨はログに残す）。
        /// </summary>
        private static T? ReadRecord<T>(string file, Func<string, T?> parse, Action<string> log)
            where T : class
        {
            string? text = ReadSharedText(file, "登録情報", log);
            if (text == null)
            {
                return null;
            }

            try
            {
                return parse(text);
            }
            catch (SerializationException ex)
            {
                log("Epic Games Launcher の登録情報を読めなかったため飛ばします（" + file + "）: " + ex.Message);
                return null;
            }
        }

        /// <summary>「*.item」および LauncherInstalled.dat の 1 件分。必要な項目だけを読む。</summary>
        [DataContract]
        private sealed class EpicItem
        {
            [DataMember(Name = "AppName")]
            public string? AppName { get; set; }

            [DataMember(Name = "InstallLocation")]
            public string? InstallLocation { get; set; }

            /// <summary>インストールや更新の途中か（「*.item」だけにある項目。LauncherInstalled.dat では null）。</summary>
            [DataMember(Name = "bIsIncompleteInstall")]
            public bool? IsIncompleteInstall { get; set; }
        }

        /// <summary>LauncherInstalled.dat 全体。</summary>
        [DataContract]
        private sealed class EpicInstalledList
        {
            [DataMember(Name = "InstallationList")]
            public List<EpicItem>? InstallationList { get; set; }
        }

        /// <summary>新しいランチャーのインストール情報を調べた結果（Deadtime Defenders の記録だけ）。不変。</summary>
        private sealed class LauncherScan
        {
            /// <summary>調べた結果から作る（一覧は複製して保持する）。</summary>
            public LauncherScan(IEnumerable<string> completedDirectories, IEnumerable<string> incompleteDirectories)
            {
                CompletedDirectories = new List<string>(completedDirectories).AsReadOnly();
                IncompleteDirectories = new List<string>(incompleteDirectories).AsReadOnly();
            }

            /// <summary>インストールが終わっている記録のインストール先（記録の順）。</summary>
            public IList<string> CompletedDirectories { get; }

            /// <summary>インストールや更新などの途中の記録のインストール先。</summary>
            public IList<string> IncompleteDirectories { get; }
        }

        /// <summary>旧ランチャーの登録情報を調べた結果（Deadtime Defenders の記録だけ）。不変。</summary>
        private sealed class LegacyScan
        {
            /// <summary>調べた結果から作る（一覧は複製して保持する）。</summary>
            public LegacyScan(IEnumerable<string> locations, IEnumerable<string> incompleteLocations)
            {
                Locations = new List<string>(locations).AsReadOnly();
                IncompleteLocations = new List<string>(incompleteLocations).AsReadOnly();
            }

            /// <summary>インストール先の候補（*.item、LauncherInstalled.dat の順）。</summary>
            public IList<string> Locations { get; }

            /// <summary>インストールや更新の途中の「*.item」のインストール先。</summary>
            public IList<string> IncompleteLocations { get; }
        }

        /// <summary>存在を確かめる前のインストール先の候補と、途中のため除いたフォルダ。不変。</summary>
        private sealed class CandidateList
        {
            /// <summary>集めた結果から作る（一覧は複製して保持する）。</summary>
            public CandidateList(IEnumerable<string> locations, IEnumerable<string> inProgressDirectories)
            {
                Locations = new List<string>(locations).AsReadOnly();
                InProgressDirectories = new List<string>(inProgressDirectories).AsReadOnly();
            }

            /// <summary>調べる順に並べたインストール先の候補（同じフォルダが重なることがある）。</summary>
            public IList<string> Locations { get; }

            /// <summary>ランチャーの処理の途中のため除いたフォルダ（表記をそろえたもの。重複なし）。</summary>
            public IList<string> InProgressDirectories { get; }
        }
    }
}
