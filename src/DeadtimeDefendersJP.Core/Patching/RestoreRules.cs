using System;
using System.Collections.Generic;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>復元で BepInEx 本体を残した理由。</summary>
    public enum LoaderKeptReason
    {
        /// <summary>残していない（BepInEx も取り除いた、または BepInEx が無い）。</summary>
        None,

        /// <summary>BepInEx は元から利用者が導入していたもので、このツールはプラグインだけを追加した。</summary>
        UserOwned,

        /// <summary>このツールが追加した BepInEx だが、後から追加された他のプラグインが使っている。</summary>
        ForeignPlugins,

        /// <summary>適用記録が無く、BepInEx がこのツールのものか確認できない。</summary>
        OwnershipUnknown,
    }

    /// <summary>復元で行うことの計画。不変。</summary>
    public sealed class RestorePlan
    {
        /// <summary>計画を作る（一覧は複製して保持する。削除の順番は渡された順のまま使う）。</summary>
        public RestorePlan(
            IEnumerable<string> filesToDelete,
            IEnumerable<string> directoriesToPrune,
            LoaderKeptReason loaderKeptReason,
            IEnumerable<string> foreignPlugins,
            bool bestEffort)
        {
            FilesToDelete = new List<string>(filesToDelete).AsReadOnly();
            DirectoriesToPrune = new List<string>(directoriesToPrune).AsReadOnly();
            LoaderKeptReason = loaderKeptReason;
            ForeignPlugins = new List<string>(foreignPlugins).AsReadOnly();
            BestEffort = bestEffort;
        }

        /// <summary>削除するファイル（相対パス）。</summary>
        public IList<string> FilesToDelete { get; }

        /// <summary>空になっていたら削除するフォルダ（相対パス、深い順）。</summary>
        public IList<string> DirectoriesToPrune { get; }

        /// <summary>BepInEx 本体を残す理由（残さない場合は <see cref="Patching.LoaderKeptReason.None"/>）。</summary>
        public LoaderKeptReason LoaderKeptReason { get; }

        /// <summary>BepInEx 本体も取り除くか。</summary>
        public bool RemovesLoader
        {
            get { return LoaderKeptReason == LoaderKeptReason.None; }
        }

        /// <summary>
        /// BepInEx 本体を残す理由になった、このツール以外のプラグインのファイル。
        /// このツールが追加した BepInEx を、これらのために残す場合だけ入る（元から利用者の BepInEx だった場合などは空）。
        /// </summary>
        public IList<string> ForeignPlugins { get; }

        /// <summary>適用記録が無く、推定で片付ける計画か。</summary>
        public bool BestEffort { get; }
    }

    /// <summary>
    /// 復元で何を消すかを決める規則（純粋関数）。
    ///
    /// 基本方針: 「適用前には無かったもの」だけを消す。
    /// 利用者が後から追加した他のプラグインがある場合は、それが動かなくならないよう BepInEx 本体を残す。
    /// </summary>
    public static class RestoreRules
    {
        /// <summary>
        /// 適用記録に基づく計画。
        /// </summary>
        /// <param name="manifest">適用記録。</param>
        /// <param name="current">現在のフォルダの中身。</param>
        public static RestorePlan PlanFromManifest(InstallManifest manifest, FolderSnapshot current)
        {
            HashSet<string> filesBefore = ToPathSet(SnapshotPaths(manifest.SnapshotFiles));
            HashSet<string> directoriesBefore = ToPathSet(manifest.SnapshotDirectories);

            // 適用後に利用者が追加した、他のプラグインやパッチャー。
            List<string> foreignPlugins = new List<string>();
            foreach (SnapshotEntry entry in current.Files)
            {
                if (IsForeignPlugin(entry.Path) && !filesBefore.Contains(PathRules.NormalizeRelative(entry.Path)))
                {
                    foreignPlugins.Add(entry.Path);
                }
            }

            // 一覧はリンク（ジャンクションやシンボリックリンク）のフォルダの中に入らないため、リンクで置かれた他のプラグイン
            // （MOD の開発者が、ビルドの出力フォルダーを plugins につなぐ使い方など）は、ファイルとしては見えない。
            // 適用前に無かったリンクのフォルダが、プラグインかパッチャーの置き場にあれば、他のプラグインがあるものとして扱う。
            foreach (string directory in current.LinkedDirectories)
            {
                string path = PathRules.NormalizeRelative(directory);
                if (IsForeignPluginFolder(path) && !directoriesBefore.Contains(path))
                {
                    foreignPlugins.Add(path);
                }
            }

            // BepInEx を残す理由として伝えるのは、このツールが BepInEx も追加した（本来は取り除く）場合だけ。
            // プラグインだけを追加した場合、BepInEx は元から利用者のものなので、他のプラグインの有無とは関係なく残す。
            LoaderKeptReason keptReason = !manifest.IsFullInstall
                ? LoaderKeptReason.UserOwned
                : foreignPlugins.Count > 0 ? LoaderKeptReason.ForeignPlugins : LoaderKeptReason.None;
            bool removesLoader = keptReason == LoaderKeptReason.None;
            HashSet<string> toDelete = new HashSet<string>(PathRules.Comparer);
            HashSet<string> currentPaths = ToPathSet(SnapshotPaths(current.Files));

            // このツールが追加したファイル（ローダーを残す場合は、プラグイン分だけ）。
            // 適用前からあったファイルは、記録に含まれていても消さない（書き換えられた記録で利用者のファイルを消さないための守り）。
            foreach (ManifestFile file in manifest.Files)
            {
                if (IsRemovableRecordedFile(file, removesLoader, currentPaths.Contains, filesBefore))
                {
                    toDelete.Add(PathRules.NormalizeRelative(file.Path));
                }
            }

            // 適用前には無かった、実行時に生成されたファイル。
            foreach (SnapshotEntry entry in current.Files)
            {
                string path = PathRules.NormalizeRelative(entry.Path);
                if (filesBefore.Contains(path))
                {
                    continue;
                }

                bool underLoader = PathRules.IsUnder(path, GameLayout.LoaderDir);
                bool isOwnArtifact = PathRules.IsUnder(path, GameLayout.OwnPluginDir)
                    || PathRules.Comparer.Equals(path, GameLayout.OwnPluginConfigFile)
                    || ManifestRules.IsManifestPath(path);
                // BepInEx のプリローダーがゲームのルートに書いたログも、BepInEx ごと取り除くときは片付ける（BepInEx フォルダの外にあるため）。
                if ((removesLoader && (underLoader || GameLayout.IsPreloaderLog(path))) || isOwnArtifact)
                {
                    toDelete.Add(path);
                }
            }

            // 適用前には無かったフォルダのうち、片付けの対象範囲にあるもの（空になっていれば消す）。
            HashSet<string> directoriesToPrune = new HashSet<string>(PathRules.Comparer);
            foreach (string directory in current.Directories)
            {
                string path = PathRules.NormalizeRelative(directory);
                if (directoriesBefore.Contains(path))
                {
                    continue;
                }

                bool isLoaderRoot = PathRules.Comparer.Equals(path, GameLayout.LoaderDir);
                bool underLoader = PathRules.IsUnder(path, GameLayout.LoaderDir);
                bool isOwnDirectory = PathRules.Comparer.Equals(path, GameLayout.OwnPluginDir) || PathRules.IsUnder(path, GameLayout.OwnPluginDir);
                if ((removesLoader && (isLoaderRoot || underLoader)) || isOwnDirectory)
                {
                    directoriesToPrune.Add(path);
                }
            }

            // 削除するファイルの親フォルダのうち、適用前には無かったもの。
            // 既存の BepInEx を残す場合でも、適用時に作った BepInEx\plugins などが空のまま残らないようにする
            // （空でなければ消さないので、後から他のプラグインが置かれていても影響しない）。
            AddNewParents(toDelete, directoriesBefore, directoriesToPrune);

            IEnumerable<string> keptFor = keptReason == LoaderKeptReason.ForeignPlugins ? foreignPlugins : new List<string>();
            return new RestorePlan(DeletionOrder(toDelete), DeepestFirst(directoriesToPrune), keptReason, keptFor, false);
        }

        /// <summary>
        /// 適用記録が無い（または壊れている）ときの計画。名前から確実にこのツールのものと言えるファイルだけを対象にする:
        /// このツールのプラグインのフォルダの中身、プラグインの設定ファイル、適用記録とその一時ファイル。
        ///
        /// BepInEx 本体は消さない。同梱品と中身が同じでも、利用者が同じ版を自分で導入した可能性があり、
        /// 記録が無ければ区別できないため（利用者の BepInEx や設定を消すより、残して手で消してもらう方が安全）。
        /// </summary>
        /// <param name="current">現在のフォルダの中身。</param>
        public static RestorePlan PlanBestEffort(FolderSnapshot current)
        {
            HashSet<string> toDelete = new HashSet<string>(PathRules.Comparer);
            bool loaderPresent = false;
            foreach (SnapshotEntry entry in current.Files)
            {
                string path = PathRules.NormalizeRelative(entry.Path);
                bool isOwnArtifact = PathRules.IsUnder(path, GameLayout.OwnPluginDir)
                    || PathRules.Comparer.Equals(path, GameLayout.OwnPluginConfigFile)
                    || ManifestRules.IsManifestPath(path);
                if (isOwnArtifact)
                {
                    toDelete.Add(path);
                }

                loaderPresent = loaderPresent
                    || PathRules.Comparer.Equals(path, GameLayout.LoaderCoreFile)
                    || PathRules.Comparer.Equals(path, GameLayout.LoaderProxyFile);
            }

            List<string> directoriesToPrune = new List<string>();
            foreach (string directory in current.Directories)
            {
                string path = PathRules.NormalizeRelative(directory);
                if (PathRules.Comparer.Equals(path, GameLayout.OwnPluginDir) || PathRules.IsUnder(path, GameLayout.OwnPluginDir))
                {
                    directoriesToPrune.Add(path);
                }
            }

            LoaderKeptReason keptReason = loaderPresent ? LoaderKeptReason.OwnershipUnknown : LoaderKeptReason.None;
            return new RestorePlan(DeletionOrder(toDelete), DeepestFirst(directoriesToPrune), keptReason, new string[0], true);
        }

        /// <summary>
        /// 適用記録にあるファイルを、このツールが追加したものとして削除してよいか（元に戻す・修復・更新で共通の守り）。
        /// 次のすべてを満たすときだけ true になる。
        /// ・BepInEx 本体（Loader）のファイルなら、BepInEx 本体も取り除いてよい場合であること。
        /// ・適用前からあったファイルではないこと（記録に書き加えられていても、ゲームや利用者のファイルは消さない）。
        /// ・記録と同じ名前で、今あること（8.3 形式の短い名前など、別の名前で見えているものは消さない）。
        /// </summary>
        /// <param name="file">適用記録の項目。</param>
        /// <param name="loaderRemovable">BepInEx 本体のファイルも消してよいか。</param>
        /// <param name="existsWithSameName">正規化した相対パスのファイルが、その名前のまま今あるか。</param>
        /// <param name="filesBefore">適用前からあったファイル（正規化した相対パスの、大文字小文字を区別しない集合）。</param>
        public static bool IsRemovableRecordedFile(ManifestFile file, bool loaderRemovable, Predicate<string> existsWithSameName, ISet<string> filesBefore)
        {
            string path = PathRules.NormalizeRelative(file.Path);
            bool isLoaderFile = string.Equals(file.Kind, PayloadKind.Loader.ToString(), StringComparison.Ordinal);
            return (loaderRemovable || !isLoaderFile) && !filesBefore.Contains(path) && existsWithSameName(path);
        }

        /// <summary>適用前からあったファイル（記録の適用前の一覧）を、正規化した相対パスの集合にする。</summary>
        public static ISet<string> FilesBefore(InstallManifest manifest)
        {
            return ToPathSet(SnapshotPaths(manifest.SnapshotFiles));
        }

        /// <summary>このツール以外のプラグイン・パッチャーのファイルか。</summary>
        private static bool IsForeignPlugin(string relativePath)
        {
            bool underPlugins = PathRules.IsUnder(relativePath, GameLayout.PluginsDir) && !PathRules.IsUnder(relativePath, GameLayout.OwnPluginDir);
            return underPlugins || PathRules.IsUnder(relativePath, GameLayout.PatchersDir);
        }

        /// <summary>
        /// このツール以外のプラグイン・パッチャーの置き場（またはその下）のフォルダか。
        /// プラグインの置き場そのものや、パッチャーの置き場そのものも含む（中身がすべて他のプラグインのものになるため）。
        /// このツールのプラグインのフォルダとその下は含まない。
        /// </summary>
        private static bool IsForeignPluginFolder(string relativeDirectory)
        {
            bool isOwn = PathRules.Comparer.Equals(relativeDirectory, GameLayout.OwnPluginDir) || PathRules.IsUnder(relativeDirectory, GameLayout.OwnPluginDir);
            bool inPlugins = PathRules.Comparer.Equals(relativeDirectory, GameLayout.PluginsDir) || PathRules.IsUnder(relativeDirectory, GameLayout.PluginsDir);
            bool inPatchers = PathRules.Comparer.Equals(relativeDirectory, GameLayout.PatchersDir) || PathRules.IsUnder(relativeDirectory, GameLayout.PatchersDir);
            return (inPlugins && !isOwn) || inPatchers;
        }

        /// <summary>削除するファイルの親フォルダのうち、適用前には無かったものを、片付けの候補に加える。</summary>
        private static void AddNewParents(IEnumerable<string> files, HashSet<string> directoriesBefore, HashSet<string> directoriesToPrune)
        {
            foreach (string file in files)
            {
                for (string parent = PathRules.ParentOf(file); parent.Length > 0; parent = PathRules.ParentOf(parent))
                {
                    if (!directoriesBefore.Contains(parent))
                    {
                        directoriesToPrune.Add(parent);
                    }
                }
            }
        }

        /// <summary>スナップショットの各項目から相対パスだけを取り出す。</summary>
        private static IEnumerable<string> SnapshotPaths(IEnumerable<SnapshotEntry> entries)
        {
            foreach (SnapshotEntry entry in entries)
            {
                yield return entry.Path;
            }
        }

        /// <summary>相対パスを正規化し、大文字小文字を区別しない集合にする（存在確認を速く・確実にするため）。</summary>
        private static HashSet<string> ToPathSet(IEnumerable<string> paths)
        {
            HashSet<string> set = new HashSet<string>(PathRules.Comparer);
            foreach (string path in paths)
            {
                set.Add(PathRules.NormalizeRelative(path));
            }

            return set;
        }

        /// <summary>
        /// 削除する順番を決める。基本はパス順（結果を安定させるため）だが、
        /// プラグイン本体・記録の一時ファイル・適用記録の 3 つだけは、この順で最後にする。
        /// 反対に、ゲームが BepInEx を読み込む入口（winhttp.dll）と UnityDoorstop の設定は、この順で最初にする。
        ///
        /// 途中で削除に失敗した場合（ウイルス対策ソフトがファイルを使用中など）でも、記録かプラグイン本体が残っていれば、
        /// 状態は「要修復」と判定され、もう一度「元に戻す」で残りを片付けられる。
        /// 先に消してしまうと、残ったファイルが「見覚えのないファイル」扱いになり、復元も適用もできなくなる。
        /// 入口を最初に外しておけば、途中で止まっても、ゲームは欠けた BepInEx を読み込もうとせず、日本語化の無い状態で動く
        /// （<see cref="GameLayout.LoaderEntryRank"/>）。
        /// </summary>
        private static List<string> DeletionOrder(IEnumerable<string> paths)
        {
            List<string> list = new List<string>(paths);
            list.Sort((left, right) =>
            {
                int leftRank = DeletionRank(left);
                int rightRank = DeletionRank(right);
                return leftRank != rightRank ? leftRank.CompareTo(rightRank) : StringComparer.OrdinalIgnoreCase.Compare(left, right);
            });
            return list;
        }

        /// <summary>削除の順番の区分（小さいほど先に消す）。</summary>
        private static int DeletionRank(string path)
        {
            if (PathRules.Comparer.Equals(path, GameLayout.ManifestFile))
            {
                return 3;
            }

            if (PathRules.Comparer.Equals(path, GameLayout.ManifestTempFile))
            {
                return 2;
            }

            if (PathRules.Comparer.Equals(path, GameLayout.OwnPluginFile))
            {
                return 1;
            }

            // 入口の順位（winhttp.dll は 2、UnityDoorstop の設定は 1）が高いものほど先に消す。
            return -GameLayout.LoaderEntryRank(path);
        }

        /// <summary>子フォルダが親より先に来るよう、階層の深い順に並べる。</summary>
        private static List<string> DeepestFirst(IEnumerable<string> directories)
        {
            List<string> list = new List<string>(directories);
            list.Sort((left, right) =>
            {
                int depth = right.Split('\\').Length.CompareTo(left.Split('\\').Length);
                return depth != 0 ? depth : StringComparer.OrdinalIgnoreCase.Compare(left, right);
            });
            return list;
        }
    }
}
