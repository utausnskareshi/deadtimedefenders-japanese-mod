using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeadtimeDefendersJP.Core.Patching;

namespace DeadtimeDefendersJP.Core.Presentation
{
    /// <summary>状態表示の色分けに使う区分。</summary>
    public enum StatusTone
    {
        /// <summary>未適用（中立）。</summary>
        Neutral,

        /// <summary>日本語化済み（良好）。</summary>
        Good,

        /// <summary>対処が必要（要修復・適用不可）。</summary>
        Warning,
    }

    /// <summary>ある版について、画面に出す状態と押せる操作。不変。</summary>
    public sealed class StatusView
    {
        /// <summary>表示内容と、押せる操作の組み合わせを作る。</summary>
        public StatusView(string label, string detail, StatusTone tone, bool canApply, bool canRestore, bool canRepair, bool canUpdate = false)
        {
            Label = label;
            Detail = detail;
            Tone = tone;
            CanApply = canApply;
            CanRestore = canRestore;
            CanRepair = canRepair;
            CanUpdate = canUpdate;
        }

        /// <summary>短い状態名（例: 日本語化済み）。</summary>
        public string Label { get; }

        /// <summary>補足説明（無ければ空文字）。</summary>
        public string Detail { get; }

        /// <summary>色分けの区分。</summary>
        public StatusTone Tone { get; }

        /// <summary>「日本語化する」を実行できるか。</summary>
        public bool CanApply { get; }

        /// <summary>「元に戻す」を実行できるか。</summary>
        public bool CanRestore { get; }

        /// <summary>「修復する」（適用記録に従って、欠けた・変わったファイルを書き直す）を実行できるか。</summary>
        public bool CanRepair { get; }

        /// <summary>「更新する」（古い版のツールで適用した内容を、このツールの内容に入れ替える）を実行できるか。</summary>
        public bool CanUpdate { get; }
    }

    /// <summary>
    /// 調べた状態や実行結果を、利用者向けの日本語の文にする（純粋関数）。
    /// 画面とコマンドラインの両方で同じ文言を使うため、ここにまとめる。
    /// 操作の名前は「日本語化する」「元に戻す」「修復する」「更新する」のように「」で囲んで書く
    /// （コマンドラインでは <see cref="CommandLineText"/> が対応するオプション名に置き換える）。
    /// </summary>
    public static class StatusText
    {
        /// <summary>列挙するパスの上限。多すぎると読めないため、超えた分は件数だけ伝える。</summary>
        private const int MaxListedPaths = 5;

        /// <summary>現在の状態を、表示用の内容にする。押せる操作は <see cref="PatchStatus"/> の判定に従う。</summary>
        public static StatusView Describe(PatchStatus status)
        {
            switch (status.State)
            {
                case PatchState.Patched:
                    if (status.CanUpdate)
                    {
                        // 古い版のツールで日本語化した場合。翻訳の修正などを反映するには、このツールの内容に入れ替える必要がある。
                        return new StatusView(
                            "日本語化済み（更新があります）",
                            DescribeInstall(status.Manifest) + "。「更新する」で、このツール（" + PatcherVersionOf(status) + "）の内容に入れ替えます。",
                            StatusTone.Good, false, true, false, true);
                    }

                    string installed = DescribeInstall(status.Manifest);
                    if (status.ManagedByNewerTool)
                    {
                        // 新しい版のツールで適用した内容は、このツールの同梱データと違っていても入れ替えない（古くなるため）。
                        installed += "。このツールより新しい版で日本語化されているため、更新や修復はその版以降のツールで行ってください。";
                    }

                    return new StatusView("日本語化済み", installed, StatusTone.Good, false, true, false);

                case PatchState.NeedsRepair:
                    return new StatusView("要修復", DescribeRepairNeeded(status), StatusTone.Warning, false, status.CanRestore, status.CanRepair);

                case PatchState.NewerFormat:
                    return new StatusView(
                        "このツールでは操作できません",
                        NewerToolName(status) + "で日本語化されています。このツールは適用記録を読み取れないため、その版以降のツールを使ってください。",
                        StatusTone.Warning, false, false, false);

                default:
                    return DescribeUnpatched(status);
            }
        }

        /// <summary>適用が成功したときの文。</summary>
        public static string DescribeApply(GameInstallation game, ApplyResult result)
        {
            StringBuilder text = new StringBuilder();
            // メッセージボックスの自動の折り返しで「表示されま／す。」と語の途中で分かれないよう、文の区切りで改行する
            text.Append(game.DisplayName).Append("を日本語化しました。")
                .Append(Environment.NewLine).Append("次回の起動から日本語で表示されます。");
            if (result.PluginOnly)
            {
                text.Append(Environment.NewLine)
                    .Append("既に導入されていた ").Append(LoaderName(result.ForeignLoaderVersion))
                    .Append(" をそのまま使い、日本語化プラグインだけを追加しました。");
            }

            return text.ToString();
        }

        /// <summary>修復が成功したときの文。修復は設定ファイルに触れないので、残っている設定ファイルがあればその旨を伝える。</summary>
        public static string DescribeRepair(GameInstallation game, RepairResult result)
        {
            StringBuilder text = new StringBuilder();
            text.Append(game.DisplayName).Append("の日本語化を修復しました（書き直したファイル: ").Append(result.WrittenFileCount).Append(" 個）。")
                .Append(Environment.NewLine).Append("次回の起動から日本語で表示されます。");

            if (result.RemovedFileCount > 0)
            {
                text.Append(Environment.NewLine)
                    .Append("このツールの古いファイルのうち、今は使わないもの（").Append(result.RemovedFileCount).Append(" 個）を削除しました。");
            }

            if (result.KeptSettings.Count > 0)
            {
                text.Append(Environment.NewLine).Append("設定ファイルは修復前の内容のまま残しています: ").Append(ListPaths(result.KeptSettings));
            }

            return text.ToString();
        }

        /// <summary>更新が成功したときの文。</summary>
        public static string DescribeUpdate(GameInstallation game, RepairResult result, string patcherVersion)
        {
            StringBuilder text = new StringBuilder();
            text.Append(game.DisplayName).Append("の日本語化を、このツール（").Append(patcherVersion).Append("）の内容に更新しました。");

            if (result.PluginOnly)
            {
                text.Append(Environment.NewLine)
                    .Append("既に導入されていた BepInEx はそのまま使い、日本語化プラグインだけを入れ替えました。");
            }

            return text.ToString();
        }

        /// <summary>復元が成功したときの文。</summary>
        public static string DescribeRestore(GameInstallation game, RestoreResult result)
        {
            StringBuilder text = new StringBuilder();
            text.Append(game.DisplayName).Append("を元に戻しました（").Append(result.DeletedFileCount).Append(" 個のファイルを削除）。");

            if (result.BestEffort)
            {
                text.Append(Environment.NewLine)
                    .Append("適用記録が見つからないか読み取れなかったため、このツールが追加したと確認できたファイルだけを削除しました。");
            }

            switch (result.LoaderKeptReason)
            {
                case LoaderKeptReason.ForeignPlugins:
                    text.Append(Environment.NewLine)
                        .Append("他のプラグインのファイル（").Append(result.ForeignPlugins.Count).Append(" 個）が BepInEx を使っているため、BepInEx 本体は残しました: ")
                        .Append(ListPaths(result.ForeignPlugins));
                    break;

                case LoaderKeptReason.UserOwned:
                    text.Append(Environment.NewLine).Append("BepInEx は元から導入されていたため、そのまま残しています。");
                    break;

                case LoaderKeptReason.OwnershipUnknown:
                    // 記録が無いと、BepInEx がこのツールのものか利用者のものか区別できない。利用者のものを消さないよう残し、消し方を伝える。
                    text.Append(Environment.NewLine)
                        .Append("BepInEx は、このツールで導入したものか確認できないため、そのまま残しています。")
                        .Append(Environment.NewLine)
                        .Append("このツールで導入した BepInEx が不要な場合は、ゲームを終了してから、ゲームフォルダの BepInEx フォルダ・winhttp.dll・doorstop_config.ini・.doorstop_version を削除してください。");
                    break;
            }

            if (result.LeftoverDirectories.Count > 0)
            {
                text.Append(Environment.NewLine)
                    .Append("次の空のフォルダは削除できませんでした（そのままでも動作に影響はありません）: ")
                    .Append(ListPaths(result.LeftoverDirectories));
            }

            if (result.VerificationError.Length > 0)
            {
                text.Append(Environment.NewLine).Append("元に戻した後のゲームフォルダを確認できませんでした: ").Append(result.VerificationError);
            }

            // 他のプラグインのために BepInEx を残した場合は、「適用前と同じ」とは言えないので照合の結果は伝えない。
            if (result.Difference != null && result.LoaderKeptReason != LoaderKeptReason.ForeignPlugins)
            {
                text.Append(Environment.NewLine).Append(DescribeDifference(result.Difference, result.LoaderKept, result.LeftoverDirectories));
            }

            return text.ToString();
        }

        /// <summary>適用前のフォルダとの照合結果を文にする。</summary>
        /// <param name="difference">適用前と復元後の差。</param>
        /// <param name="loaderKept">BepInEx 本体を残したか（残した場合、BepInEx 自身のログ等の更新は差に数えない）。</param>
        /// <param name="leftoverDirectories">削除できなかった空のフォルダ（別に伝えるので、差には数えない）。</param>
        private static string DescribeDifference(SnapshotDiff difference, bool loaderKept, IList<string> leftoverDirectories)
        {
            // 起動のたびに作成・更新されるファイルは、このツールとは無関係なので差から除く。
            // （適用前から存在していれば「変わった」、無ければ「増えた」として現れる。）
            // Deadtime Defenders 自身はログ（Player.log）をユーザーのフォルダ（AppData\LocalLow）に書き、
            // ゲームフォルダには何も作らないため、除く対象は BepInEx のものだけ。
            //   - BepInEx 本体を残した場合の、BepInEx 自身のログとキャッシュ（元から導入されていた BepInEx がゲームの起動で書き直す）
            //   - 同じく BepInEx 自身の設定ファイル。BepInEx は初回の起動で作成し、以後も起動のたびに同じ内容で保存し直す
            //     （大きさは同じまま更新日時だけが変わる）。利用者が内容を書き換えた場合（大きさが変わる）や、
            //     無くなった場合は、このツールとは無関係な変化として差に含めて伝える。
            //   - BepInEx 本体を残した場合に、BepInEx が起動時に作る BepInEx フォルダの中のフォルダ（cache・config・plugins など）
            HashSet<string> sameSize = new HashSet<string>(difference.SameSize, PathRules.Comparer);
            Predicate<string> isIgnoredLoaderAdded = path => loaderKept && (IsLoaderRuntimeFile(path) || IsLoaderConfig(path));
            Predicate<string> isIgnoredLoaderChanged = path => loaderKept && (IsLoaderRuntimeFile(path) || (IsLoaderConfig(path) && sameSize.Contains(path)));
            Predicate<string> isIgnoredLoaderMissing = path => loaderKept && IsLoaderRuntimeFile(path);
            Predicate<string> isIgnoredLoaderDirectory = path => loaderKept && PathRules.IsUnder(path, GameLayout.LoaderDir);
            IList<string> added = Without(difference.Added, isIgnoredLoaderAdded);
            IList<string> changed = Without(difference.Changed, isIgnoredLoaderChanged);
            IList<string> missing = Without(difference.Missing, isIgnoredLoaderMissing);
            IList<string> addedDirectoriesShown = Without(difference.AddedDirectories, isIgnoredLoaderDirectory);
            bool loaderFilesIgnored = added.Count != difference.Added.Count
                || changed.Count != difference.Changed.Count
                || missing.Count != difference.Missing.Count
                || addedDirectoriesShown.Count != difference.AddedDirectories.Count;

            // フォルダの差は、ファイルの差からは分からないものだけを伝える
            // （中のファイルが増えた・無くなったと伝えれば足りるフォルダや、削除できなかったと別に伝えたフォルダとその親は除く）。
            HashSet<string> leftovers = new HashSet<string>(leftoverDirectories, PathRules.Comparer);
            IList<string> addedDirectories = Without(
                addedDirectoriesShown,
                path => leftovers.Contains(path) || ContainsPathUnder(leftoverDirectories, path) || ContainsPathUnder(difference.Added, path));
            IList<string> missingDirectories = Without(
                difference.MissingDirectories, path => ContainsPathUnder(difference.Missing, path));

            if (added.Count == 0 && changed.Count == 0 && missing.Count == 0 && addedDirectories.Count == 0 && missingDirectories.Count == 0)
            {
                string note = loaderFilesIgnored ? "（BepInEx が起動時に作成・更新するログなどを除く）" : string.Empty;
                return leftovers.Count > 0
                    ? "削除できなかった空のフォルダを除き、ゲームフォルダは日本語化する前と同じ状態です" + note + "。"
                    : "ゲームフォルダは日本語化する前と同じ状態です" + note + "。";
            }

            StringBuilder text = new StringBuilder(
                "日本語化のファイルはすべて取り除きましたが、日本語化する前と比べて次の違いがあります（ゲームの更新や、ゲーム・他のツールによる変更と思われます）。");
            AppendGroup(text, "増えたファイル", added);
            AppendGroup(text, "変わったファイル", changed);
            AppendGroup(text, "無くなったファイル", missing);
            AppendGroup(text, "増えたフォルダ", addedDirectories);
            AppendGroup(text, "無くなったフォルダ", missingDirectories);
            return text.ToString();
        }

        /// <summary>BepInEx 自身が起動時に作成・更新するファイル（ログ・プリローダーのエラーログ・キャッシュ）か。</summary>
        private static bool IsLoaderRuntimeFile(string path)
        {
            return PathRules.Comparer.Equals(PathRules.NormalizeRelative(path), GameLayout.LoaderLogFile)
                || GameLayout.IsPreloaderLog(path)
                || PathRules.IsUnder(path, GameLayout.LoaderCacheDir);
        }

        /// <summary>BepInEx 本体の設定ファイル（BepInEx\config\BepInEx.cfg）か。</summary>
        private static bool IsLoaderConfig(string path)
        {
            return PathRules.Comparer.Equals(PathRules.NormalizeRelative(path), GameLayout.LoaderConfigFile);
        }

        /// <summary>パスの一覧に、指定したフォルダの下にあるものが含まれるか。</summary>
        private static bool ContainsPathUnder(IList<string> paths, string directory)
        {
            foreach (string path in paths)
            {
                if (PathRules.IsUnder(path, directory))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>条件に合うものを除いたパスの一覧を返す（元の一覧は変更しない）。</summary>
        private static IList<string> Without(IList<string> paths, Predicate<string> excluded)
        {
            List<string> result = new List<string>();
            foreach (string path in paths)
            {
                if (!excluded(path))
                {
                    result.Add(path);
                }
            }

            return result;
        }

        /// <summary>
        /// 状態を確認できなかった理由の文（画面の枠・実行記録と、CLI の出力に使う）。
        /// ファイルが使用中で読めなかった場合は、その可能性と、終わってから確かめ直すことを添える
        /// （.NET の例外の文だけでは、何をすればよいか分からないため）。それ以外は例外の文のまま。
        /// </summary>
        public static string DescribeInspectionFailure(Exception ex)
        {
            string reason = ex.Message.TrimEnd();
            if (!Patcher.IsInUse(ex))
            {
                return reason;
            }

            // 例外の文は日本語（「。」）でも英語（「.」）でも終わりうるので、文がつながるように区切る。
            string separator = reason.EndsWith("。", StringComparison.Ordinal) ? string.Empty
                : reason.EndsWith(".", StringComparison.Ordinal) ? " "
                : "。";
            return reason + separator + "ゲームが起動中か、ウイルス対策ソフトなどがファイルを使用している可能性があります。"
                + "それらを終了してから、もう一度確かめてください。";
        }

        /// <summary>
        /// 要修復のときの補足。修復できる場合は、その操作の名前を添える（CLI の「--status」でも、次に何を実行すればよいか分かるように。
        /// 操作の名前は CLI では「--repair」に置き換わる）。修復できない場合は、理由と、代わりに何をすればよいかを添える。
        /// </summary>
        private static string DescribeRepairNeeded(PatchStatus status)
        {
            string summary = Summarize(status.Problems);
            if (status.CanRepair)
            {
                return EndSentence(summary) + "「修復する」で直せます。";
            }

            if (status.Manifest == null)
            {
                return EndSentence(summary) + "記録が無いため修復はできません。「元に戻す」で日本語化のファイルを取り除いてから、日本語化し直してください。";
            }

            if (status.ManagedByNewerTool)
            {
                return EndSentence(summary) + NewerToolName(status) + "で日本語化されているため、修復はその版以降のツールで行ってください。";
            }

            // 利用者の BepInEx が欠けている（このツールは利用者の BepInEx を同梱品で置き換えない）。
            return EndSentence(summary) + "BepInEx を導入し直すと、再び日本語で表示されます。BepInEx を使わない場合は「元に戻す」を実行してください。";
        }

        /// <summary>未適用のときの表示を作る（適用できない理由があれば、それを示して操作できなくする）。</summary>
        private static StatusView DescribeUnpatched(PatchStatus status)
        {
            if (status.ForeignLoader == ForeignLoader.Incompatible)
            {
                return new StatusView(
                    "適用できません",
                    LoaderName(status.ForeignLoaderVersion) + " が導入されています。このツールは BepInEx 5.x にのみ対応しています。",
                    StatusTone.Warning, false, false, false);
            }

            if (status.Conflicts.Count > 0)
            {
                return new StatusView(
                    "適用できません",
                    "追加先に見覚えのないファイルがあります（上書きはしません）: " + ListPaths(status.Conflicts)
                        + "。別の場所へ移すか削除すると、日本語化できるようになります。",
                    StatusTone.Warning, false, false, false);
            }

            string detail = status.ForeignLoader == ForeignLoader.Compatible
                ? LoaderName(status.ForeignLoaderVersion) + " が導入済みのため、日本語化プラグインだけを追加します。"
                : string.Empty;
            return new StatusView("未適用", detail, StatusTone.Neutral, status.CanApply, false, false);
        }

        /// <summary>適用記録から「いつ・どのバージョンで適用したか」の文を作る。</summary>
        private static string DescribeInstall(InstallManifest? manifest)
        {
            if (manifest == null)
            {
                return string.Empty;
            }

            DateTime installedAt;
            bool parsed = DateTime.TryParseExact(
                manifest.InstalledAtUtc,
                "yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out installedAt);

            // 表示は利用者の PC の時刻に合わせる。書式は和暦設定などに左右されないよう固定する。
            string when = parsed
                ? installedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture) + " に適用"
                : "適用日時不明";
            string mode = manifest.IsFullInstall ? string.Empty : "、プラグインのみ";
            return when + "（ツール " + manifest.PatcherVersion + mode + "）";
        }

        /// <summary>
        /// 更新先として表示する、このツールのバージョン。状態に同梱データの版が含まれない場合
        /// （呼び出し側が渡さなかった場合）に備えて「新しい版」と表示する。
        /// </summary>
        private static string PatcherVersionOf(PatchStatus status)
        {
            return string.IsNullOrEmpty(status.CurrentPatcherVersion) ? "新しい版" : status.CurrentPatcherVersion;
        }

        /// <summary>新しい版のツールの呼び名（バージョンが分かれば添える）。</summary>
        private static string NewerToolName(PatchStatus status)
        {
            return status.NewerToolVersion.Length > 0 ? "新しい版のツール（" + status.NewerToolVersion + "）" : "新しい版のツール";
        }

        /// <summary>BepInEx の呼び名（バージョンが分かれば添える。分からないときに「BepInEx  が」と空白が重ならないようにする）。</summary>
        private static string LoaderName(string version)
        {
            return string.IsNullOrEmpty(version) ? "BepInEx" : "BepInEx " + version;
        }

        /// <summary>文の終わりに句点が無ければ付ける（続けて別の文を書くため）。</summary>
        private static string EndSentence(string text)
        {
            return text.Length == 0 || text.EndsWith("。", StringComparison.Ordinal) ? text : text + "。";
        }

        /// <summary>問題の一覧を 1 行にまとめる（先頭 1 件と残りの件数）。</summary>
        private static string Summarize(IList<string> problems)
        {
            if (problems.Count == 0)
            {
                return string.Empty;
            }

            return problems.Count == 1 ? problems[0] : problems[0] + "（ほか " + (problems.Count - 1) + " 件）";
        }

        /// <summary>差の 1 種類（増えた・変わった・無くなった）を、件数とパスの一覧として 1 行追加する。空なら何もしない。</summary>
        private static void AppendGroup(StringBuilder text, string title, IList<string> paths)
        {
            if (paths.Count > 0)
            {
                text.Append(Environment.NewLine).Append("・").Append(title).Append("（").Append(paths.Count).Append(" 個）: ").Append(ListPaths(paths));
            }
        }

        /// <summary>パスをカンマ区切りで並べる。多い場合は先頭だけ並べて残りは件数で示す。</summary>
        private static string ListPaths(IList<string> paths)
        {
            List<string> shown = new List<string>();
            for (int i = 0; i < paths.Count && i < MaxListedPaths; i++)
            {
                shown.Add(paths[i]);
            }

            string joined = string.Join(", ", shown.ToArray());
            return paths.Count > MaxListedPaths ? joined + " ほか " + (paths.Count - MaxListedPaths) + " 個" : joined;
        }
    }
}
