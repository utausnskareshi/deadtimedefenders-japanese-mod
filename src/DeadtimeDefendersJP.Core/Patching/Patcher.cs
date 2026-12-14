using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>適用の結果。不変。</summary>
    public sealed class ApplyResult
    {
        /// <summary>適用の結果を作る。</summary>
        public ApplyResult(bool pluginOnly, int fileCount, string foreignLoaderVersion)
        {
            PluginOnly = pluginOnly;
            FileCount = fileCount;
            ForeignLoaderVersion = foreignLoaderVersion;
        }

        /// <summary>既存の BepInEx を使い、プラグインだけを追加したか。</summary>
        public bool PluginOnly { get; }

        /// <summary>追加したファイル数（適用記録を除く）。</summary>
        public int FileCount { get; }

        /// <summary>既存の BepInEx のバージョン（<see cref="PluginOnly"/> のとき）。</summary>
        public string ForeignLoaderVersion { get; }
    }

    /// <summary>復元の結果。不変。</summary>
    public sealed class RestoreResult
    {
        /// <summary>実行した計画と削除件数、照合結果などから復元の結果を作る（一覧は複製して保持する）。</summary>
        /// <param name="plan">実行した計画。</param>
        /// <param name="deletedFileCount">削除したファイル数。</param>
        /// <param name="difference">適用前のフォルダとの差（照合しなかった・できなかった場合は null）。</param>
        /// <param name="leftoverDirectories">空なのに削除できなかったフォルダ。</param>
        /// <param name="verificationError">照合できなかった理由（照合できた・しなかった場合は空文字）。</param>
        public RestoreResult(
            RestorePlan plan,
            int deletedFileCount,
            SnapshotDiff? difference,
            IEnumerable<string> leftoverDirectories,
            string verificationError)
        {
            LoaderKeptReason = plan.LoaderKeptReason;
            ForeignPlugins = plan.ForeignPlugins;
            BestEffort = plan.BestEffort;
            DeletedFileCount = deletedFileCount;
            Difference = difference;
            LeftoverDirectories = new List<string>(leftoverDirectories).AsReadOnly();
            VerificationError = verificationError;
        }

        /// <summary>BepInEx 本体を残した理由（残していなければ <see cref="Patching.LoaderKeptReason.None"/>）。</summary>
        public LoaderKeptReason LoaderKeptReason { get; }

        /// <summary>BepInEx 本体を残したか（元から入っていた、他のプラグインが使っている、所有が分からない）。</summary>
        public bool LoaderKept
        {
            get { return LoaderKeptReason != LoaderKeptReason.None; }
        }

        /// <summary>BepInEx を残す理由になった、このツール以外のプラグインのファイル。</summary>
        public IList<string> ForeignPlugins { get; }

        /// <summary>適用記録が無く、推定で片付けたか。</summary>
        public bool BestEffort { get; }

        /// <summary>削除したファイル数。</summary>
        public int DeletedFileCount { get; }

        /// <summary>適用前のフォルダとの差。適用記録が無い場合や、照合できなかった場合は null。</summary>
        public SnapshotDiff? Difference { get; }

        /// <summary>
        /// 空になったのに削除できなかったフォルダ（相対パス、パス順）。中身がそうしたフォルダだけの親フォルダも含む。通常は空。
        /// </summary>
        public IList<string> LeftoverDirectories { get; }

        /// <summary>片付けの後に照合できなかった理由（照合できた場合は空文字）。</summary>
        public string VerificationError { get; }
    }

    /// <summary>修復・更新の結果。不変。</summary>
    public sealed class RepairResult
    {
        /// <summary>修復・更新の結果を作る（一覧は複製して保持する）。</summary>
        /// <param name="pluginOnly">既存の BepInEx を使い、プラグインだけを扱ったか。</param>
        /// <param name="writtenFileCount">書き直した（欠けていた・内容が違っていた）ファイルの数。</param>
        /// <param name="removedFileCount">新しい同梱データに無いため削除した、このツールの古いファイルの数。</param>
        /// <param name="keptSettings">修復前の内容のまま残っている設定ファイル（相対パス）。</param>
        public RepairResult(bool pluginOnly, int writtenFileCount, int removedFileCount, IEnumerable<string> keptSettings)
        {
            PluginOnly = pluginOnly;
            WrittenFileCount = writtenFileCount;
            RemovedFileCount = removedFileCount;
            KeptSettings = new List<string>(keptSettings).AsReadOnly();
        }

        /// <summary>既存の BepInEx を使い、プラグインだけを扱ったか。</summary>
        public bool PluginOnly { get; }

        /// <summary>書き直したファイルの数。</summary>
        public int WrittenFileCount { get; }

        /// <summary>削除した、このツールの古いファイルの数。</summary>
        public int RemovedFileCount { get; }

        /// <summary>修復前の内容のまま残っている設定ファイル（相対パス、パス順）。修復・更新は設定ファイルに触れない。</summary>
        public IList<string> KeptSettings { get; }
    }

    /// <summary>
    /// 日本語化の適用・復元・修復を実行する。
    ///
    /// 適用は「ファイルの追加だけ」で、既存のファイルは一切上書きしない。ファイルを書く前に適用記録を書き、
    /// 途中で失敗した場合は、そこまでに追加したものを取り除いて元の状態に戻す。
    /// 修復・更新は、適用記録にある自分のファイルだけを書き直し、それ以外のファイル（設定ファイルを含む）には触れない。
    /// どの操作も、同じゲームフォルダに対しては同時に 1 つしか実行しない（<see cref="OperationLock"/>）。
    /// </summary>
    public static class Patcher
    {
        /// <summary>Windows のエラーコード: 別のプロセスがファイルを使用中（共有違反）。</summary>
        private const int ErrorSharingViolation = 32;

        /// <summary>Windows のエラーコード: 別のプロセスがファイルの一部をロック中。</summary>
        private const int ErrorLockViolation = 33;

        /// <summary>Windows のエラーコード: ディスクの空き容量が足りない（ハンドル経由の書き込み）。</summary>
        private const int ErrorHandleDiskFull = 39;

        /// <summary>Windows のエラーコード: ディスクの空き容量が足りない。</summary>
        private const int ErrorDiskFull = 112;

        /// <summary>
        /// 日本語化を適用する。適用できない場合や失敗した場合は <see cref="PatchException"/>。
        /// </summary>
        /// <param name="game">対象のインストール。</param>
        /// <param name="payload">追加するファイル一式。</param>
        /// <param name="utcNow">適用日時として記録する時刻（UTC）。</param>
        public static ApplyResult Apply(GameInstallation game, Payload payload, DateTime utcNow)
        {
            string root = game.RootPath;
            using (OperationLock.Acquire(root))
            {
                EnsureGameRoot(game);
                PatchStatus status = Guard("ゲームフォルダの状態を確認できません", () => PatchInspector.Inspect(root, payload));
                EnsureApplicable(status);

                bool pluginOnly = status.ForeignLoader == ForeignLoader.Compatible;
                IList<PayloadFile> files = pluginOnly ? payload.OfKind(PayloadKind.Plugin) : payload.Files;

                // 追加先のフォルダがリンク（ジャンクションなど）になっていないことを確かめる。
                // リンクの先はゲームフォルダの外にある可能性があり、書き込むとゲームフォルダの外を変更してしまう。
                // さらに復元時の一覧はリンクの中に入らないため、追加したファイルを片付けられず「要修復」から抜け出せなくなる。
                List<string> targets = PathsOf(files);
                targets.Add(GameLayout.ManifestFile);
                EnsureNoLinkedFolders(root, targets, "適用を中止しました");
                EnsureNoFolderAtFilePaths(root, targets, "適用を中止しました");

                // 追加を始める前の状態を控える（復元時の片付けと照合に使う）。
                FolderSnapshot before = Guard("ゲームフォルダの一覧を取得できません", () => FolderSnapshot.Scan(root));
                InstallManifest manifest = CreateManifest(
                    game,
                    payload,
                    pluginOnly ? InstallManifest.ModePluginOnly : InstallManifest.ModeFull,
                    ToManifestFiles(files),
                    before.Files,
                    before.Directories,
                    utcNow);

                // ファイルを書く前に記録を書く。途中で中断（停電・強制終了など）しても記録が残り、
                // 「要修復」として「修復する」で書き終えるか、「元に戻す」で片付けられる。
                string manifestPath = PathRules.Combine(root, GameLayout.ManifestFile);
                try
                {
                    ManifestStore.Save(manifestPath, manifest);
                }
                catch (Exception ex) when (IsFileSystemFailure(ex))
                {
                    bool tempLeft = File.Exists(PathRules.Combine(root, GameLayout.ManifestTempFile));
                    throw Translate(
                        ex,
                        "日本語化を適用できませんでした（適用記録を書き込めませんでした）。"
                        + (tempLeft ? "書きかけの記録が残っているため、「元に戻す」で片付けてください。" : "ゲームフォルダは変更していません。"));
                }

                List<string> writtenFiles = new List<string>();
                List<string> createdDirectories = new List<string>();
                try
                {
                    foreach (PayloadFile file in WriteOrder(files))
                    {
                        WriteNewFile(root, file.RelativePath, file.Content, writtenFiles, createdDirectories);
                        VerifyWritten(root, file);
                    }
                }
                catch (Exception ex)
                {
                    // 失敗の種類を問わず、追加途中のファイルは必ず取り除く。
                    IList<string> leftovers = RollBack(root, writtenFiles, createdDirectories);

                    // 何も残らなければ記録も消して、適用前の状態に戻す。取り除けなかったものがあれば記録は残し、
                    // 「要修復」として「元に戻す」で片付けられるようにする（記録には、残ったファイルも含まれている）。
                    bool restored = leftovers.Count == 0 && TryDeleteFile(manifestPath);
                    if (IsFileSystemFailure(ex) || ex is PatchException)
                    {
                        string summary = restored
                            ? "日本語化を適用できませんでした。追加途中だったファイルは取り除き、ゲームフォルダは適用前の状態に戻しました。"
                            : "日本語化を適用できませんでした。追加途中だったファイルをすべては取り除けなかったため、状態は「要修復」になっています。"
                                + "原因を取り除いてから「元に戻す」を実行してください。"
                                + (leftovers.Count > 0 ? Environment.NewLine + "取り除けなかったもの: " + JoinPaths(leftovers) : string.Empty);
                        throw Translate(ex, summary);
                    }

                    // 想定していない例外はプログラムの不具合なので、後始末だけしてそのまま呼び出し元へ伝える。
                    throw;
                }

                return new ApplyResult(pluginOnly, files.Count, status.ForeignLoaderVersion);
            }
        }

        /// <summary>
        /// 日本語化を取り除き、適用前の状態に戻す。未適用の場合や失敗した場合は <see cref="PatchException"/>。
        /// </summary>
        public static RestoreResult Restore(GameInstallation game, Payload payload)
        {
            string root = game.RootPath;
            using (OperationLock.Acquire(root))
            {
                EnsureGameRoot(game);
                PatchStatus status = Guard("ゲームフォルダの状態を確認できません", () => PatchInspector.Inspect(root, payload));
                if (status.State == PatchState.NotPatched)
                {
                    throw new PatchException("日本語化されていないため、元に戻すものがありません。");
                }

                if (status.State == PatchState.NewerFormat)
                {
                    throw NewerFormat(status);
                }

                FolderSnapshot current = Guard("ゲームフォルダの一覧を取得できません", () => FolderSnapshot.Scan(root));
                InstallManifest? manifest = status.Manifest;

                // このツールのファイルが、一覧に現れない場所（リンクの先）に無いことを確かめる。
                // 一覧はリンクの中に入らないので、そうしたファイルは計画から漏れ、片付けたつもりで残ってしまう
                // （「元に戻しました」と伝えたのに「要修復」のまま、という食い違いになる）。何も消す前に中止する。
                IList<string> unlisted = Guard("ゲームフォルダの状態を確認できません", () => FindUnlistedOwnFiles(root, manifest, current));
                if (unlisted.Count > 0)
                {
                    IList<string> linked = Guard("ゲームフォルダの状態を確認できません", () => FindLinkedFolders(root, unlisted));
                    throw new PatchException(
                        "日本語化のファイルがあるフォルダが、リンク（ジャンクションやシンボリックリンク）になっています。"
                        + "リンクの先はゲームフォルダの外にある可能性があるため、自動では元に戻せません。"
                        + "リンクを外して中身を元の場所に戻してから、もう一度「元に戻す」を実行してください: "
                        + JoinPaths(linked.Count > 0 ? linked : unlisted));
                }

                RestorePlan plan = manifest != null ? RestoreRules.PlanFromManifest(manifest, current) : RestoreRules.PlanBestEffort(current);

                int deleted = 0;
                try
                {
                    foreach (string relative in plan.FilesToDelete)
                    {
                        string fullPath = PathRules.Combine(root, relative);
                        if (File.Exists(fullPath))
                        {
                            DeleteOwnFile(fullPath);
                            deleted++;
                        }
                    }
                }
                catch (Exception ex) when (IsFileSystemFailure(ex))
                {
                    // 適用記録とプラグイン本体は最後に消すので、ここで失敗したときは必ず残っており、状態は「要修復」になる。
                    throw Translate(
                        ex,
                        "元に戻す途中で失敗しました（" + deleted + " 個のファイルは削除済みです）。状態は「要修復」になっています。"
                        + "原因を取り除いてから、もう一度「元に戻す」を実行してください。");
                }

                // 空のフォルダの削除に失敗しても、失敗にはしない。適用記録は既に消えているので、失敗にすると
                // 「もう一度元に戻す」ことができず、残ったのも動作に影響しない空のフォルダだけだから。残ったことは結果として伝える。
                // 削除できなかったフォルダの親は、その子が残るせいで空にならず削除されない。中身が「削除できなかった空のフォルダ」だけの親も
                // 残った空のフォルダとして伝える（子だけを伝えると、利用者がそれを消しても親の空のフォルダが残ってしまうため）。
                // 片付けの候補は深い順に並んでいるので、親を調べる時点で子の結果は出ている。
                List<string> leftoverDirectories = new List<string>();
                foreach (string relative in plan.DirectoriesToPrune)
                {
                    string fullPath = PathRules.Combine(root, relative);
                    try
                    {
                        DeleteDirectoryIfEmpty(fullPath);
                        if (leftoverDirectories.Count > 0 && Directory.Exists(fullPath) && ContainsOnly(fullPath, relative, leftoverDirectories))
                        {
                            leftoverDirectories.Add(relative);
                        }
                    }
                    catch (Exception ex) when (IsFileSystemFailure(ex))
                    {
                        leftoverDirectories.Add(relative);
                    }
                }

                // 利用者に伝えるときに上の階層から読めるよう、パス順にする。
                leftoverDirectories.Sort(StringComparer.OrdinalIgnoreCase);

                SnapshotDiff? difference = null;
                string verificationError = string.Empty;
                if (manifest != null)
                {
                    try
                    {
                        FolderSnapshot after = FolderSnapshot.Scan(root);
                        difference = SnapshotComparer.Compare(manifest.SnapshotFiles, manifest.SnapshotDirectories, after.Files, after.Directories);
                    }
                    catch (Exception ex) when (IsFileSystemFailure(ex) || ex is PatchException)
                    {
                        // 片付けは終わっているので、照合できなかったことは失敗ではなく注意として伝える。
                        verificationError = ex.Message;
                    }
                }

                return new RestoreResult(plan, deleted, difference, leftoverDirectories, verificationError);
            }
        }

        /// <summary>
        /// 修復・更新する。失敗した場合や、修復・更新できない状態の場合は <see cref="PatchException"/>。
        ///
        /// 適用記録に従い、このツールのファイルのうち欠けている・内容が違うものだけを同梱データで書き直し、
        /// 同梱データに無くなった古いファイル（更新の場合）を消す。適用方法（BepInEx ごとか、プラグインだけか）と
        /// 適用前の一覧は元の記録を引き継ぐので、後で「元に戻す」を実行すれば、最初に日本語化する前の状態に戻る。
        /// 設定ファイルや、利用者が追加したファイルには触れない。
        /// 途中で中断しても片付けられるよう、先に「古い記録と新しい一覧の和」の記録を書き、最後に新しい記録に置き換える。
        /// </summary>
        public static RepairResult Repair(GameInstallation game, Payload payload, DateTime utcNow)
        {
            string root = game.RootPath;
            using (OperationLock.Acquire(root))
            {
                EnsureGameRoot(game);
                PatchStatus status = Guard("ゲームフォルダの状態を確認できません", () => PatchInspector.Inspect(root, payload));
                EnsureRepairable(status);

                // EnsureRepairable を通ったので、記録は必ず読めている（修復も更新も記録がある状態でしか行わない）。
                InstallManifest current = status.Manifest!;
                bool updating = status.CanUpdate;
                bool pluginOnly = !current.IsFullInstall;
                IList<PayloadFile> targets = pluginOnly ? payload.OfKind(PayloadKind.Plugin) : payload.Files;

                HashSet<string> targetPaths = new HashSet<string>(PathsOf(targets), PathRules.Comparer);
                List<ManifestFile> obsolete = current.Files.FindAll(file => !targetPaths.Contains(PathRules.NormalizeRelative(file.Path)));
                ISet<string> filesBefore = RestoreRules.FilesBefore(current);

                // 新しい同梱データで増えるファイルの場所に、記録に無いファイルが既にあれば上書きしない（利用者や他の MOD のものかもしれない）。
                IList<string> conflicts = Guard("ゲームフォルダの状態を確認できません", () => FindUnrecordedExisting(root, targets, current));
                if (conflicts.Count > 0)
                {
                    throw new PatchException(
                        "書き込む場所に、見覚えのないファイルが既にあります。上書きを避けるため中止しました（ゲームフォルダは変更していません）: "
                        + JoinPaths(conflicts) + Environment.NewLine
                        + "これらのファイルを別の場所へ移すか削除してから、もう一度実行してください。");
                }

                List<string> touched = PathsOf(targets);
                obsolete.ForEach(file => touched.Add(file.Path));
                touched.Add(GameLayout.ManifestFile);
                string aborted = updating ? "更新を中止しました" : "修復を中止しました";
                EnsureNoLinkedFolders(root, touched, aborted);
                EnsureNoFolderAtFilePaths(root, PathsOf(targets), aborted);

                List<ManifestFile> unionFiles = ToManifestFiles(targets);
                unionFiles.AddRange(obsolete);
                InstallManifest union = CreateManifest(game, payload, current.Mode, unionFiles, current.SnapshotFiles, current.SnapshotDirectories, utcNow);
                InstallManifest final = CreateManifest(game, payload, current.Mode, ToManifestFiles(targets), current.SnapshotFiles, current.SnapshotDirectories, utcNow);
                string manifestPath = PathRules.Combine(root, GameLayout.ManifestFile);

                int written = 0;
                List<ManifestFile> removedFiles = new List<ManifestFile>();
                bool started = false;
                try
                {
                    ManifestStore.Save(manifestPath, union);
                    started = true;

                    foreach (PayloadFile file in WriteOrder(targets))
                    {
                        if (RewriteIfDifferent(root, file))
                        {
                            written++;
                        }
                    }

                    // 古いファイルも、元に戻すと同じ守りを通ったものだけを消す（RestoreRules.IsRemovableRecordedFile）。
                    // 書き換えられた記録に、適用前からあったファイルや、別の名前（8.3 形式の短い名前など）が書き加えられていても、
                    // ゲームや利用者のファイルは消さない。消さなかった項目は、新しい記録には残らない（このツールのものではないため）。
                    bool loaderRemovable = current.IsFullInstall;
                    foreach (ManifestFile file in obsolete)
                    {
                        if (RestoreRules.IsRemovableRecordedFile(file, loaderRemovable, path => ExistsWithSameName(root, path), filesBefore))
                        {
                            DeleteOwnFile(PathRules.Combine(root, file.Path));
                            removedFiles.Add(file);
                        }
                    }

                    PruneEmptyParents(root, removedFiles, current.SnapshotDirectories);
                    ManifestStore.Save(manifestPath, final);
                }
                catch (Exception ex) when (IsFileSystemFailure(ex) || ex is PatchException)
                {
                    string operation = updating ? "更新" : "修復";
                    string summary = started
                        ? operation + "を完了できませんでした。" + NextStepAfterFailure(root, payload)
                        : operation + "を完了できませんでした（ゲームフォルダは変更していません）。";
                    throw Translate(ex, summary);
                }

                int removed = removedFiles.Count;

                List<string> keptSettings = new List<string>();
                foreach (string setting in pluginOnly ? new[] { GameLayout.OwnPluginConfigFile } : new[] { GameLayout.LoaderConfigFile, GameLayout.OwnPluginConfigFile })
                {
                    if (File.Exists(PathRules.Combine(root, setting)))
                    {
                        keptSettings.Add(setting);
                    }
                }

                return new RepairResult(pluginOnly, written, removed, keptSettings);
            }
        }

        /// <summary>対象のフォルダがゲームのルートとして妥当か（移動・アンインストール・更新の途中でないか）を、操作の直前に確かめる。</summary>
        private static void EnsureGameRoot(GameInstallation game)
        {
            if (!GameLayout.IsGameRoot(game.RootPath))
            {
                throw new PatchException(
                    "ゲームのフォルダが見つからないか、ゲームのファイルが欠けています: " + game.RootPath + Environment.NewLine
                    + "ゲームの移動・アンインストール・更新の途中の可能性があります。状態を確認し直してから、もう一度実行してください。");
            }
        }

        /// <summary>適用できる状態かを確かめ、できなければ理由と対処を示す <see cref="PatchException"/> を投げる。</summary>
        private static void EnsureApplicable(PatchStatus status)
        {
            switch (status.State)
            {
                case PatchState.Patched:
                    throw new PatchException("既に日本語化されています。やり直す場合は、先に「元に戻す」を実行してください。");

                case PatchState.NeedsRepair:
                    // 「既に日本語化されています」と伝えると、日本語にならない原因が分からなくなるため区別する。
                    throw new PatchException(
                        "日本語化のファイルの一部が欠けているか、変更されています（要修復）。"
                        + (status.CanRepair
                            ? "「修復する」を実行するか、「元に戻す」を実行してから日本語化し直してください。"
                            : "「元に戻す」を実行してから日本語化し直してください。"));

                case PatchState.NewerFormat:
                    throw NewerFormat(status);
            }

            if (status.ForeignLoader == ForeignLoader.Incompatible)
            {
                throw new PatchException(
                    "このゲームには " + LoaderName(status.ForeignLoaderVersion)
                    + " が導入されています。このツールは BepInEx 5.x にのみ対応しているため、適用を中止しました。");
            }

            if (status.Conflicts.Count > 0)
            {
                throw new PatchException(
                    "追加しようとした場所に、見覚えのないファイルが既にあります。上書きを避けるため適用を中止しました: "
                    + JoinPaths(status.Conflicts) + Environment.NewLine
                    + "これらのファイルを別の場所へ移すか削除してから、もう一度実行してください。");
            }
        }

        /// <summary>修復・更新できる状態かを確かめ、できなければ理由と対処を示す <see cref="PatchException"/> を投げる。</summary>
        private static void EnsureRepairable(PatchStatus status)
        {
            if (status.CanRepair || status.CanUpdate)
            {
                return;
            }

            switch (status.State)
            {
                case PatchState.NewerFormat:
                    throw NewerFormat(status);

                case PatchState.NotPatched:
                    throw new PatchException("日本語化されていないため、修復するものがありません。");

                case PatchState.Patched:
                    throw status.ManagedByNewerTool
                        ? ManagedByNewerTool(status)
                        : new PatchException("日本語化済みで、修復や更新の必要はありません。");
            }

            // 要修復だが、修復の条件を満たさない。
            if (status.Manifest == null)
            {
                throw new PatchException("適用記録が無いか壊れているため、修復できません。「元に戻す」を実行してから、日本語化し直してください。");
            }

            if (status.ManagedByNewerTool)
            {
                throw ManagedByNewerTool(status);
            }

            throw new PatchException(
                "元から導入されていた BepInEx のファイルが見つからないため、修復できません。"
                + "BepInEx を導入し直すと、再び日本語で表示されます。BepInEx を使わない場合は、「元に戻す」を実行してください。");
        }

        /// <summary>新しい形式の記録のため操作できないことを伝える例外を作る。</summary>
        private static PatchException NewerFormat(PatchStatus status)
        {
            return new PatchException(
                "このゲームは、" + NewerToolName(status) + "で日本語化されています。"
                + "このツールでは適用記録を読み取れないため、操作できません。その版以降のツールを使ってください。");
        }

        /// <summary>新しい版のツールで適用されているため修復・更新しないことを伝える例外を作る。</summary>
        private static PatchException ManagedByNewerTool(PatchStatus status)
        {
            return new PatchException(
                "このゲームは、" + NewerToolName(status) + "で日本語化されています。"
                + "修復や更新をすると古い内容に戻ってしまうため、その版以降のツールで行ってください。");
        }

        /// <summary>新しい版のツールの呼び名（バージョンが分かれば添える）。</summary>
        private static string NewerToolName(PatchStatus status)
        {
            return status.NewerToolVersion.Length > 0
                ? "新しい版のツール（" + status.NewerToolVersion + "）"
                : "新しい版のツール";
        }

        /// <summary>BepInEx の呼び名（バージョンが分かれば添える）。</summary>
        private static string LoaderName(string version)
        {
            return version.Length > 0 ? "BepInEx " + version : "BepInEx";
        }

        /// <summary>
        /// 修復・更新が途中で失敗した後の状態を調べ直し、次に何をすればよいかの文を返す。
        /// どこまで進んだかによって、要修復になる場合も、日本語化が使える状態のまま残る場合もあるため。
        /// </summary>
        private static string NextStepAfterFailure(string root, Payload payload)
        {
            try
            {
                PatchStatus after = PatchInspector.Inspect(root, payload);
                if (after.CanRepair)
                {
                    return "状態は「要修復」です。原因を取り除いてから、もう一度「修復する」を実行するか、「元に戻す」を実行してください。";
                }

                if (after.CanUpdate)
                {
                    return "日本語化はそのまま使えます。原因を取り除いてから、もう一度「更新する」を実行してください。";
                }

                return after.State == PatchState.Patched
                    ? "日本語化はそのまま使えます。"
                    : "原因を取り除いてから「元に戻す」を実行してください。";
            }
            catch (Exception ex) when (IsFileSystemFailure(ex) || ex is PatchException)
            {
                return "失敗した後の状態を確認できませんでした（" + ex.Message + "）。状態を確認し直してから、もう一度実行してください。";
            }
        }

        /// <summary>適用記録を組み立てる（純粋関数）。</summary>
        private static InstallManifest CreateManifest(
            GameInstallation game,
            Payload payload,
            string mode,
            IEnumerable<ManifestFile> files,
            IEnumerable<SnapshotEntry> snapshotFiles,
            IEnumerable<string> snapshotDirectories,
            DateTime utcNow)
        {
            bool full = string.Equals(mode, InstallManifest.ModeFull, StringComparison.Ordinal);
            InstallManifest manifest = new InstallManifest
            {
                SchemaVersion = InstallManifest.CurrentSchemaVersion,
                PatcherVersion = payload.PatcherVersion,
                LoaderVersion = full ? payload.LoaderVersion : string.Empty,
                // カルチャを固定しないと、和暦設定の PC では年が「令和8年 → 08」のように記録されてしまう。
                InstalledAtUtc = utcNow.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Edition = game.Edition.ToString(),
                Mode = mode,
            };

            manifest.Files.AddRange(files);
            manifest.SnapshotFiles.AddRange(snapshotFiles);
            manifest.SnapshotDirectories.AddRange(snapshotDirectories);
            return manifest;
        }

        /// <summary>同梱データのファイルを、適用記録の項目にする（純粋関数）。</summary>
        private static List<ManifestFile> ToManifestFiles(IEnumerable<PayloadFile> files)
        {
            List<ManifestFile> result = new List<ManifestFile>();
            foreach (PayloadFile file in files)
            {
                result.Add(new ManifestFile { Path = file.RelativePath, Sha256 = file.Sha256, Kind = file.Kind.ToString() });
            }

            return result;
        }

        /// <summary>同梱データのファイルの相対パスの一覧（純粋関数）。</summary>
        private static List<string> PathsOf(IEnumerable<PayloadFile> files)
        {
            List<string> paths = new List<string>();
            foreach (PayloadFile file in files)
            {
                paths.Add(file.RelativePath);
            }

            return paths;
        }

        /// <summary>
        /// 修復・更新で書き込むファイルのうち、既にあるのにこのツールのものとは言えないもの
        /// （記録に無い、または適用前からあった）を、パス順に返す。
        /// </summary>
        private static IList<string> FindUnrecordedExisting(string root, IEnumerable<PayloadFile> targets, InstallManifest manifest)
        {
            HashSet<string> recorded = new HashSet<string>(PathRules.Comparer);
            manifest.Files.ForEach(file => recorded.Add(PathRules.NormalizeRelative(file.Path)));
            HashSet<string> filesBefore = new HashSet<string>(PathRules.Comparer);
            manifest.SnapshotFiles.ForEach(entry => filesBefore.Add(PathRules.NormalizeRelative(entry.Path)));

            List<string> conflicts = new List<string>();
            foreach (PayloadFile file in targets)
            {
                bool owned = recorded.Contains(file.RelativePath) && !filesBefore.Contains(file.RelativePath);
                if (!owned && File.Exists(PathRules.Combine(root, file.RelativePath)))
                {
                    conflicts.Add(file.RelativePath);
                }
            }

            conflicts.Sort(StringComparer.OrdinalIgnoreCase);
            return conflicts;
        }

        /// <summary>
        /// このツールのファイルが無いか中身が違えば、同梱データの内容で書き直す。書き直したら true。
        /// 呼び出し側で、上書きしてよい（記録にある自分のファイルである）ことを確かめておくこと。
        ///
        /// 中身が違うファイルは、その場で書き換えずに、名前ごと消してから新しく作る。
        /// ハードリンクやシンボリックリンクになっている場合（翻訳の協力者が、作業中のファイルをつないで試しているなど）に、
        /// その場で書き換えるとリンクの先にあるゲームフォルダの外のファイルまで書き換えてしまうため。
        /// 消せばリンクの名前だけが無くなり、リンクの先はそのまま残る。
        /// </summary>
        private static bool RewriteIfDifferent(string root, PayloadFile file)
        {
            string fullPath = PathRules.Combine(root, file.RelativePath);
            if (File.Exists(fullPath))
            {
                if (string.Equals(Hashing.Sha256HexOfFile(fullPath), file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                DeleteOwnFile(fullPath);
            }
            else
            {
                // 作ったフォルダは記録しない。適用前に無かったフォルダは、「元に戻す」で空になれば片付けられる。
                CreateParentDirectories(root, file.RelativePath, new List<string>());
            }

            // CreateNew は「既にあれば失敗」なので、消してから作るまでの間に別のものが置かれても上書きしない。
            using (FileStream stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(file.Content, 0, file.Content.Length);
            }

            VerifyWritten(root, file);
            return true;
        }

        /// <summary>
        /// このツールのファイルを名前ごと削除する。読み取り専用でも消す。
        /// ハードリンクやシンボリックリンクの場合は、ゲームフォルダの中の名前だけを消し、リンクの先の中身と属性は変えない
        /// （<see cref="NativeFiles.TryDeleteIgnoringReadOnly"/>。ハードリンクでは属性がリンクの間で共有されるため、
        /// 属性を外して消すと、外にある同じファイルの読み取り専用まで外れてしまう）。
        /// その方法が使えない環境では、読み取り専用の属性だけを外して通常の方法で消す（ほかの属性は変えない）。
        /// 消せない場合は、理由とパスの付いた例外がそのまま呼び出し側へ伝わる。
        /// </summary>
        private static void DeleteOwnFile(string fullPath)
        {
            if (NativeFiles.TryDeleteIgnoringReadOnly(fullPath))
            {
                return;
            }

            FileAttributes attributes = File.GetAttributes(fullPath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(fullPath, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(fullPath);
        }

        /// <summary>
        /// 相対パスのファイルが、その名前のまま今あるか。
        /// File.Exists は 8.3 形式の短い名前（DEADTI~1.EXE など）でも長い名前のファイルを見つけてしまうため、
        /// 見つかったファイルの実際の名前と比べて、別の名前で見えているだけのものを区別する。
        /// </summary>
        private static bool ExistsWithSameName(string root, string relativePath)
        {
            string fullPath = PathRules.Combine(root, relativePath);
            string? directory = Path.GetDirectoryName(fullPath);
            string name = Path.GetFileName(fullPath);
            if (directory == null || !File.Exists(fullPath))
            {
                return false;
            }

            foreach (string found in Directory.EnumerateFiles(directory, name))
            {
                if (string.Equals(Path.GetFileName(found), name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 書き込む順番に並べ替える（同じ順位の中では元の順番のまま）。
        /// ゲームが BepInEx を読み込む入口（winhttp.dll）を最後にし、その直前に UnityDoorstop の設定を書く
        /// （<see cref="GameLayout.LoaderEntryRank"/>）。途中で中断（停電・強制終了など）しても、入口が無ければゲームは
        /// 日本語化の無い状態で動き、書きかけの BepInEx やプラグインを読み込もうとしない。
        /// </summary>
        private static List<PayloadFile> WriteOrder(IEnumerable<PayloadFile> files)
        {
            List<PayloadFile> all = new List<PayloadFile>(files);
            List<PayloadFile> ordered = new List<PayloadFile>(all.Count);
            for (int rank = 0; rank <= 2; rank++)
            {
                int current = rank;
                ordered.AddRange(all.FindAll(file => GameLayout.LoaderEntryRank(file.RelativePath) == current));
            }

            return ordered;
        }

        /// <summary>
        /// ファイルを書く場所に、同じ名前のフォルダがあれば、理由を示して中止する（ゲームフォルダはまだ変えていない）。
        /// そのまま書こうとすると「アクセスが拒否されました」になり、権限不足と区別できず、管理者として実行し直しても直らないため。
        /// </summary>
        /// <param name="root">ゲームのルートフォルダ。</param>
        /// <param name="relativeFiles">書き込むファイル（ルートからの相対パス）。</param>
        /// <param name="abortedWhat">中止した操作を表す文（例: 適用を中止しました）。</param>
        private static void EnsureNoFolderAtFilePaths(string root, IEnumerable<string> relativeFiles, string abortedWhat)
        {
            List<string> folders = new List<string>();
            foreach (string relative in relativeFiles)
            {
                if (Directory.Exists(PathRules.Combine(root, relative)))
                {
                    folders.Add(relative);
                }
            }

            if (folders.Count > 0)
            {
                folders.Sort(StringComparer.OrdinalIgnoreCase);
                throw new PatchException(
                    "ファイルを置く場所に、同じ名前のフォルダがあるため、" + abortedWhat + "（ゲームフォルダは変更していません）: "
                    + JoinPaths(folders) + Environment.NewLine
                    + "これらのフォルダを別の場所へ移すか削除してから、もう一度実行してください。");
            }
        }

        /// <summary>書き込んだファイルを読み直し、同梱データと同じ内容になったことを確かめる。</summary>
        private static void VerifyWritten(string root, PayloadFile file)
        {
            string actual = Hashing.Sha256HexOfFile(PathRules.Combine(root, file.RelativePath));
            if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new PatchException("書き込んだファイルの内容を確認できませんでした（ディスクの異常や、ウイルス対策ソフトによる変更の可能性があります）: " + file.RelativePath);
            }
        }

        /// <summary>
        /// 修復・更新で消した古いファイルの親フォルダのうち、適用前には無く、空になったものを深い順に消す。
        /// 消せなくても失敗にはしない（空のフォルダは動作に影響せず、「元に戻す」のときにも片付けの対象になるため）。
        /// </summary>
        private static void PruneEmptyParents(string root, IEnumerable<ManifestFile> removedFiles, IEnumerable<string> directoriesBefore)
        {
            HashSet<string> before = new HashSet<string>(PathRules.Comparer);
            foreach (string directory in directoriesBefore)
            {
                before.Add(PathRules.NormalizeRelative(directory));
            }

            HashSet<string> candidates = new HashSet<string>(PathRules.Comparer);
            foreach (ManifestFile file in removedFiles)
            {
                for (string parent = PathRules.ParentOf(file.Path); parent.Length > 0 && !before.Contains(parent); parent = PathRules.ParentOf(parent))
                {
                    candidates.Add(parent);
                }
            }

            List<string> ordered = new List<string>(candidates);
            ordered.Sort((left, right) => right.Split('\\').Length.CompareTo(left.Split('\\').Length));
            foreach (string directory in ordered)
            {
                try
                {
                    DeleteDirectoryIfEmpty(PathRules.Combine(root, directory));
                }
                catch (Exception ex) when (IsFileSystemFailure(ex))
                {
                    // 上の説明のとおり、空のフォルダが残るだけなので続ける。
                }
            }
        }

        /// <summary>
        /// 新しいファイルを書き込む。既に同じ場所にファイルがある場合は上書きせず例外にする。
        /// 作ったフォルダと書いたファイルは、失敗時に取り除けるよう記録する。
        /// </summary>
        private static void WriteNewFile(string root, string relativePath, byte[] content, List<string> writtenFiles, List<string> createdDirectories)
        {
            string fullPath = PathRules.Combine(root, relativePath);
            CreateParentDirectories(root, relativePath, createdDirectories);

            // CreateNew は「既にあれば失敗」なので、確認と作成の間に別のものが置かれても上書きしない。
            try
            {
                using (FileStream stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    writtenFiles.Add(relativePath);
                    stream.Write(content, 0, content.Length);
                }
            }
            catch (IOException ex) when (File.Exists(fullPath) && !writtenFiles.Contains(relativePath))
            {
                throw new PatchException("既にあるファイルは上書きしません: " + relativePath, ex);
            }
        }

        /// <summary>親フォルダを上から順に作り、新しく作ったものを記録する。</summary>
        private static void CreateParentDirectories(string root, string relativePath, List<string> createdDirectories)
        {
            string parent = PathRules.ParentOf(relativePath);
            if (parent.Length == 0)
            {
                return;
            }

            string current = string.Empty;
            foreach (string segment in parent.Split('\\'))
            {
                current = current.Length == 0 ? segment : current + "\\" + segment;
                string fullPath = PathRules.Combine(root, current);
                if (!Directory.Exists(fullPath))
                {
                    Directory.CreateDirectory(fullPath);
                    createdDirectories.Add(current);
                }
            }
        }

        /// <summary>
        /// 適用の途中で失敗したときの後始末。追加したファイルと、作ったフォルダを取り除く。
        /// </summary>
        /// <returns>取り除けずに残ったもの（通常は空）。</returns>
        private static IList<string> RollBack(string root, List<string> writtenFiles, List<string> createdDirectories)
        {
            List<string> leftovers = new List<string>();
            for (int i = writtenFiles.Count - 1; i >= 0; i--)
            {
                try
                {
                    File.Delete(PathRules.Combine(root, writtenFiles[i]));
                }
                catch (Exception ex) when (IsFileSystemFailure(ex))
                {
                    leftovers.Add(writtenFiles[i]);
                }
            }

            // 子フォルダが後に記録されているので、逆順にたどれば深い方から消せる。
            for (int i = createdDirectories.Count - 1; i >= 0; i--)
            {
                try
                {
                    DeleteDirectoryIfEmpty(PathRules.Combine(root, createdDirectories[i]));
                }
                catch (Exception ex) when (IsFileSystemFailure(ex))
                {
                    leftovers.Add(createdDirectories[i]);
                }
            }

            return leftovers;
        }

        /// <summary>
        /// ファイルを消す（失敗した適用の後始末で、適用記録を消すのに使う）。
        /// 消せた（または元から無い）なら true。消せなければ false を返し、呼び出し側が「要修復のまま」と伝える。
        /// </summary>
        private static bool TryDeleteFile(string fullPath)
        {
            try
            {
                if (File.Exists(fullPath))
                {
                    DeleteOwnFile(fullPath);
                }

                return true;
            }
            catch (Exception ex) when (IsFileSystemFailure(ex))
            {
                return false;
            }
        }

        /// <summary>
        /// 対象のファイルの親フォルダにリンク（ジャンクションなど）があれば、理由を示して中止する。
        /// </summary>
        /// <param name="root">ゲームのルートフォルダ。</param>
        /// <param name="relativeFiles">書き込み・削除の対象のファイル（相対パス）。</param>
        /// <param name="abortedWhat">中止した操作を表す文（例: 適用を中止しました）。</param>
        private static void EnsureNoLinkedFolders(string root, IEnumerable<string> relativeFiles, string abortedWhat)
        {
            IList<string> linkedFolders = Guard("ゲームフォルダの状態を確認できません", () => FindLinkedFolders(root, relativeFiles));
            if (linkedFolders.Count > 0)
            {
                throw new PatchException(
                    "追加先のフォルダが、リンク（ジャンクションやシンボリックリンク）になっています。"
                    + "リンクの先はゲームフォルダの外にある可能性があり、書き込むとゲームフォルダの外を変更してしまううえ、"
                    + "「元に戻す」で正しく片付けられないため、" + abortedWhat + ": "
                    + JoinPaths(linkedFolders));
            }
        }

        /// <summary>
        /// 書き込み・削除の対象になるファイルの親フォルダ（ゲームフォルダより下で、既にあるもの）のうち、
        /// ジャンクションやシンボリックリンク（再解析ポイント）になっているものを、パス順に返す。
        /// </summary>
        /// <param name="root">ゲームのルートフォルダ。</param>
        /// <param name="relativeFiles">対象のファイル（ルートからの相対パス）。</param>
        private static IList<string> FindLinkedFolders(string root, IEnumerable<string> relativeFiles)
        {
            HashSet<string> visited = new HashSet<string>(PathRules.Comparer);
            List<string> linked = new List<string>();
            foreach (string relative in relativeFiles)
            {
                // 調べ済みのフォルダに当たったら、その上もすべて調べ済みなので打ち切る。
                for (string parent = PathRules.ParentOf(relative); parent.Length > 0 && visited.Add(parent); parent = PathRules.ParentOf(parent))
                {
                    string fullPath = PathRules.Combine(root, parent);
                    if (Directory.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                    {
                        linked.Add(parent);
                    }
                }
            }

            linked.Sort(StringComparer.OrdinalIgnoreCase);
            return linked;
        }

        /// <summary>
        /// このツールのファイル（適用記録とその一時ファイル・プラグイン本体・記録された追加ファイル）のうち、
        /// 実際には存在するのにフォルダの一覧に現れないもの（リンクの先にあるもの）を返す。
        /// </summary>
        private static IList<string> FindUnlistedOwnFiles(string root, InstallManifest? manifest, FolderSnapshot current)
        {
            HashSet<string> listed = new HashSet<string>(PathRules.Comparer);
            foreach (SnapshotEntry entry in current.Files)
            {
                listed.Add(PathRules.NormalizeRelative(entry.Path));
            }

            List<string> candidates = new List<string> { GameLayout.ManifestFile, GameLayout.ManifestTempFile, GameLayout.OwnPluginFile };
            if (manifest != null)
            {
                foreach (ManifestFile file in manifest.Files)
                {
                    candidates.Add(file.Path);
                }
            }

            HashSet<string> seen = new HashSet<string>(PathRules.Comparer);
            List<string> unlisted = new List<string>();
            foreach (string candidate in candidates)
            {
                string relative = PathRules.NormalizeRelative(candidate);
                if (seen.Add(relative) && !listed.Contains(relative) && File.Exists(PathRules.Combine(root, relative)))
                {
                    unlisted.Add(relative);
                }
            }

            return unlisted;
        }

        /// <summary>
        /// フォルダが空なら削除する。中身が残っていれば何もしない（利用者や他のツールのファイルを巻き込まないため）。
        /// ジャンクションの場合は、リンク先が空のときにリンク自体だけが削除される。
        /// </summary>
        private static void DeleteDirectoryIfEmpty(string fullPath)
        {
            if (Directory.Exists(fullPath) && Directory.GetFileSystemEntries(fullPath).Length == 0)
            {
                // 読み取り専用の属性が付いたフォルダは削除できないため、外してから消す
                // （エクスプローラーでフォルダのアイコンなどを変更すると付くことがある）。
                // リンクの場合は、リンク先の属性を変えてしまわないよう触らない。
                FileAttributes attributes = File.GetAttributes(fullPath);
                if ((attributes & FileAttributes.ReadOnly) != 0 && (attributes & FileAttributes.ReparsePoint) == 0)
                {
                    File.SetAttributes(fullPath, attributes & ~FileAttributes.ReadOnly);
                }

                Directory.Delete(fullPath, false);
            }
        }

        /// <summary>
        /// フォルダの中身が、指定した一覧にあるフォルダ（相対パス）だけか。
        /// 削除できなかった空のフォルダの親が、それ以外に何も含まない（実質的に空の）フォルダかを調べるのに使う。
        /// </summary>
        /// <param name="fullPath">調べるフォルダのフルパス。</param>
        /// <param name="relative">調べるフォルダの、ゲームのルートからの相対パス。</param>
        /// <param name="allowedChildren">中にあってもよいフォルダ（相対パス）。</param>
        private static bool ContainsOnly(string fullPath, string relative, IEnumerable<string> allowedChildren)
        {
            HashSet<string> allowed = new HashSet<string>(allowedChildren, PathRules.Comparer);
            foreach (string entry in Directory.GetFileSystemEntries(fullPath))
            {
                if (!allowed.Contains(relative + "\\" + Path.GetFileName(entry)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>パスの一覧を、利用者向けの文に入れるためカンマ区切りにする。</summary>
        private static string JoinPaths(IEnumerable<string> paths)
        {
            return string.Join(", ", new List<string>(paths).ToArray());
        }

        /// <summary>ファイル操作でよく起きる失敗（権限、使用中、ディスク）かどうか。</summary>
        private static bool IsFileSystemFailure(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException;
        }

        /// <summary>読み取り系の処理を実行し、ファイル操作の失敗を利用者向けのメッセージに変える。</summary>
        private static T Guard<T>(string failureMessage, Func<T> action)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (IsFileSystemFailure(ex))
            {
                throw Translate(ex, failureMessage + "。");
            }
        }

        /// <summary>
        /// 例外を、原因と対処が分かる <see cref="PatchException"/> に変換する。
        /// 対処の案内は原因の種類に合わせる（権限不足・使用中・空き容量不足）。それ以外の失敗には推測の案内を付けない。
        /// </summary>
        private static PatchException Translate(Exception ex, string summary)
        {
            StringBuilder message = new StringBuilder(summary);
            message.Append(Environment.NewLine).Append("原因: ").Append(ex.Message);

            if (ex is UnauthorizedAccessException)
            {
                message.Append(Environment.NewLine).Append("ゲームフォルダへの書き込み権限がありません。管理者として実行すると成功する場合があります。");
                return PatchException.AccessDenied(message.ToString(), ex);
            }

            int win32Error = Win32ErrorOf(ex);
            if (win32Error == ErrorSharingViolation || win32Error == ErrorLockViolation)
            {
                message.Append(Environment.NewLine).Append("ゲームが起動中か、ウイルス対策ソフトなどがファイルを使用している可能性があります。");
            }
            else if (win32Error == ErrorDiskFull || win32Error == ErrorHandleDiskFull)
            {
                message.Append(Environment.NewLine).Append("ディスクの空き容量が足りません。空き容量を増やしてから、もう一度実行してください。");
            }

            return new PatchException(message.ToString(), ex);
        }

        /// <summary>
        /// ほかのプログラムがファイルを使用中のため失敗したか（共有違反・ロック違反）。
        /// 包まれた例外（状態の確認の失敗を伝える例外など）も、内側までたどって調べる。
        /// 状態の確認の失敗に、使用中の可能性と対処を添えるかどうかの判断に使う。
        /// </summary>
        public static bool IsInUse(Exception ex)
        {
            for (Exception? current = ex; current != null; current = current.InnerException)
            {
                int win32Error = Win32ErrorOf(current);
                if (win32Error == ErrorSharingViolation || win32Error == ErrorLockViolation)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 例外の HRESULT が Windows のエラーコードから作られたもの（0x8007xxxx）なら、そのエラーコードを返す。違えば 0。
        /// .NET Framework のファイル操作の IOException は、原因の Windows のエラーコードをこの形で持っている。
        /// </summary>
        private static int Win32ErrorOf(Exception ex)
        {
            const int FacilityMask = unchecked((int)0xFFFF0000);
            const int FacilityWin32 = unchecked((int)0x80070000);
            return (ex.HResult & FacilityMask) == FacilityWin32 ? ex.HResult & 0xFFFF : 0;
        }
    }
}
