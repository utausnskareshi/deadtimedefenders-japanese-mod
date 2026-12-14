using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>日本語化の適用状態。</summary>
    public enum PatchState
    {
        /// <summary>未適用。</summary>
        NotPatched,

        /// <summary>適用済みで、追加したファイルがすべてそろっている。</summary>
        Patched,

        /// <summary>適用の形跡はあるが、ファイルの不足・変更・記録の欠落がある。</summary>
        NeedsRepair,

        /// <summary>
        /// このツールが対応していない新しい形式の適用記録がある（新しい版のツールで日本語化された）。
        /// 記録を正しく解釈できないため、このツールでは何も変更しない。
        /// </summary>
        NewerFormat,
    }

    /// <summary>このツール以外が導入した BepInEx の有無（未適用のときに意味を持つ）。</summary>
    public enum ForeignLoader
    {
        /// <summary>BepInEx は入っていない。</summary>
        None,

        /// <summary>BepInEx 5.x が入っている。プラグインだけ追加すれば動く。</summary>
        Compatible,

        /// <summary>対応していない版の BepInEx が入っている。</summary>
        Incompatible,
    }

    /// <summary>ゲームフォルダを調べた結果。不変。</summary>
    public sealed class PatchStatus
    {
        /// <summary>調べた結果を作る（一覧は複製して保持する）。</summary>
        public PatchStatus(
            PatchState state,
            InstallManifest? manifest,
            IEnumerable<string> problems,
            ForeignLoader foreignLoader,
            string foreignLoaderVersion,
            IEnumerable<string> conflicts,
            bool outdated = false,
            string currentPatcherVersion = "",
            bool managedByNewerTool = false,
            bool userLoaderMissing = false,
            string newerToolVersion = "")
        {
            State = state;
            Manifest = manifest;
            Problems = new List<string>(problems).AsReadOnly();
            ForeignLoader = foreignLoader;
            ForeignLoaderVersion = foreignLoaderVersion;
            Conflicts = new List<string>(conflicts).AsReadOnly();
            Outdated = outdated;
            CurrentPatcherVersion = currentPatcherVersion;
            ManagedByNewerTool = managedByNewerTool;
            UserLoaderMissing = userLoaderMissing;
            NewerToolVersion = newerToolVersion;
        }

        /// <summary>適用状態。</summary>
        public PatchState State { get; }

        /// <summary>適用記録。未適用、または記録が無い・読めない・壊れている場合は null。</summary>
        public InstallManifest? Manifest { get; }

        /// <summary>要修復と判断した理由（利用者向けの文）。</summary>
        public IList<string> Problems { get; }

        /// <summary>このツール以外が導入した BepInEx の有無。</summary>
        public ForeignLoader ForeignLoader { get; }

        /// <summary>このツール以外が導入した BepInEx のバージョン（無ければ空文字）。</summary>
        public string ForeignLoaderVersion { get; }

        /// <summary>未適用だが、追加予定の場所に既に別のファイルがあるもの（適用の妨げになる）。</summary>
        public IList<string> Conflicts { get; }

        /// <summary>
        /// 適用済み（<see cref="PatchState.Patched"/>）だが、追加したファイルがこのツールの同梱データと違うか
        /// （古い版のツールで日本語化した場合など）。このときは「更新する」で新しい内容に入れ替えられる。
        /// 新しい版のツールで適用されている場合（<see cref="ManagedByNewerTool"/>）は、入れ替えると古くなるので false。
        /// </summary>
        public bool Outdated { get; }

        /// <summary>状態を調べたときの同梱データの、ツールのバージョン（表示に使う。不明なら空文字）。</summary>
        public string CurrentPatcherVersion { get; }

        /// <summary>
        /// 適用記録の形式は読めるが、記録に残ったツールのバージョンがこのツールより新しいか。
        /// このときは修復・更新をしない（新しい版の内容を古い内容に戻してしまうため）。元に戻すことはできる。
        /// </summary>
        public bool ManagedByNewerTool { get; }

        /// <summary>
        /// プラグインだけを追加した適用で、元から導入されていた BepInEx のファイル（本体か起動用プロキシ）が無くなっているか。
        /// BepInEx は利用者のもので、このツールは同梱の BepInEx で置き換えないため、修復はできない。
        /// </summary>
        public bool UserLoaderMissing { get; }

        /// <summary>
        /// 新しい版のツールで適用されている場合の、そのツールのバージョン
        /// （<see cref="PatchState.NewerFormat"/> または <see cref="ManagedByNewerTool"/> のとき。分からなければ空文字）。
        /// </summary>
        public string NewerToolVersion { get; }

        /// <summary>「日本語化する」を実行できるか（未適用で、適用の妨げが無い）。</summary>
        public bool CanApply
        {
            get { return State == PatchState.NotPatched && ForeignLoader != ForeignLoader.Incompatible && Conflicts.Count == 0; }
        }

        /// <summary>「元に戻す」を実行できるか（適用済みか要修復）。</summary>
        public bool CanRestore
        {
            get { return State == PatchState.Patched || State == PatchState.NeedsRepair; }
        }

        /// <summary>
        /// 「修復する」を実行できるか。修復は適用記録に従って欠けた・変わったファイルだけを書き直すので、
        /// 記録が読めること、新しい版のツールの記録ではないこと、利用者の BepInEx がそろっていることが条件。
        /// </summary>
        public bool CanRepair
        {
            get { return State == PatchState.NeedsRepair && Manifest != null && !ManagedByNewerTool && !UserLoaderMissing; }
        }

        /// <summary>「更新する」（古い版のツールで適用した内容を、このツールの内容に入れ替える）を実行できるか。</summary>
        public bool CanUpdate
        {
            get { return State == PatchState.Patched && Outdated; }
        }
    }

    /// <summary>ゲームフォルダの現在の状態を調べる（ファイルを読むだけで、変更はしない）。</summary>
    public static class PatchInspector
    {
        /// <summary>このツールが対応する BepInEx のメジャーバージョン。</summary>
        private const int SupportedLoaderMajor = 5;

        /// <summary>
        /// ゲームフォルダの状態を調べる。
        /// 適用記録があれば記録どおりにそろっているかを、無ければこのツールのファイルの残りと、
        /// 他者の BepInEx や追加先の既存ファイルの有無を調べる。
        /// ファイルを読めない場合（適用記録を含む）は <see cref="IOException"/> などがそのまま伝わる。
        /// </summary>
        /// <param name="gameRoot">ゲームのルートフォルダ。</param>
        /// <param name="payload">追加するファイル一式（追加先の確認と、更新の要否の判定に使う）。</param>
        public static PatchStatus Inspect(string gameRoot, Payload payload)
        {
            string manifestPath = PathRules.Combine(gameRoot, GameLayout.ManifestFile);
            if (File.Exists(manifestPath))
            {
                return InspectWithManifest(gameRoot, manifestPath, payload);
            }

            // 記録が無いのに、このツールのファイルが残っている（記録を手で消した、記録の保存中に中断した、など）。
            // 「未適用」と判定すると、残ったファイルが「見覚えのないファイル」扱いになって適用も復元もできなくなるため、
            // 要修復として「元に戻す」で片付けられるようにする。
            IList<string> remnants = FindOwnRemnants(gameRoot);
            if (remnants.Count > 0)
            {
                string example = remnants[0] + (remnants.Count > 1 ? " など" : string.Empty);
                return new PatchStatus(
                    PatchState.NeedsRepair,
                    null,
                    new[] { "適用記録が見つかりません（日本語化のファイルだけが残っています: " + example + "）。" },
                    ForeignLoader.None,
                    string.Empty,
                    new string[0],
                    currentPatcherVersion: payload.PatcherVersion);
            }

            return InspectUnpatched(gameRoot, payload);
        }

        /// <summary>
        /// 適用記録がある場合: 記録されたファイルがそろっているかを確かめる。
        /// そろっていれば、記録された内容がこのツールの同梱データと同じか（更新が必要か）も調べる。
        /// </summary>
        private static PatchStatus InspectWithManifest(string gameRoot, string manifestPath, Payload payload)
        {
            // 記録を読めない（ロック中・権限不足）場合は例外がそのまま伝わる。壊れた記録とは区別して
            // 「状態を確認できません」と伝え、推定での片付けに進まないようにする。
            string json = File.ReadAllText(manifestPath);

            // 新しい版のツールが書いた新しい形式の記録は、壊れた記録とは区別する。
            // 壊れた記録として推定で片付けると、新しい版の記録ごと消してしまうため、何も変更しない状態にする。
            ManifestHeader? header = ManifestStore.ParseHeader(json);
            if (header != null && header.SchemaVersion > InstallManifest.CurrentSchemaVersion)
            {
                return new PatchStatus(
                    PatchState.NewerFormat,
                    null,
                    new[] { "このツールより新しい形式の適用記録があります（形式 " + header.SchemaVersion + "）。" },
                    ForeignLoader.None,
                    string.Empty,
                    new string[0],
                    currentPatcherVersion: payload.PatcherVersion,
                    newerToolVersion: header.PatcherVersion ?? string.Empty);
            }

            InstallManifest manifest;
            try
            {
                manifest = ManifestStore.Parse(json);
            }
            catch (PatchException ex)
            {
                return new PatchStatus(
                    PatchState.NeedsRepair,
                    null,
                    new[] { ex.Message },
                    ForeignLoader.None,
                    string.Empty,
                    new string[0],
                    currentPatcherVersion: payload.PatcherVersion);
            }

            bool newerTool = ToolVersion.IsNewer(manifest.PatcherVersion, payload.PatcherVersion);
            string newerToolVersion = newerTool ? manifest.PatcherVersion : string.Empty;

            List<string> problems = new List<string>();
            foreach (ManifestFile file in manifest.Files)
            {
                string fullPath = PathRules.Combine(gameRoot, file.Path);
                if (!File.Exists(fullPath))
                {
                    problems.Add("ファイルがありません: " + file.Path);
                }
                else if (!string.Equals(Hashing.Sha256HexOfFile(fullPath), file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add("ファイルの内容が変わっています: " + file.Path);
                }
            }

            // プラグインだけを追加した場合、BepInEx 本体は利用者が導入したもので、記録には含まれていない。
            // 後から BepInEx が削除されるとプラグインは読み込まれないため、本体と起動用プロキシの存在も確かめる。
            bool userLoaderMissing = false;
            if (!manifest.IsFullInstall)
            {
                foreach (string loaderFile in new[] { GameLayout.LoaderCoreFile, GameLayout.LoaderProxyFile })
                {
                    if (!File.Exists(PathRules.Combine(gameRoot, loaderFile)))
                    {
                        problems.Add("BepInEx のファイルがありません（元から導入されていた BepInEx が削除された可能性があります）: " + loaderFile);
                        userLoaderMissing = true;
                    }
                }
            }

            if (problems.Count > 0)
            {
                return new PatchStatus(
                    PatchState.NeedsRepair,
                    manifest,
                    problems,
                    ForeignLoader.None,
                    string.Empty,
                    new string[0],
                    false,
                    payload.PatcherVersion,
                    newerTool,
                    userLoaderMissing,
                    newerToolVersion);
            }

            // 新しい版のツールで適用した内容は、同梱データと違っていても「更新があります」とは言わない（入れ替えると古くなる）。
            bool outdated = !newerTool && !HasSameFiles(manifest, payload);
            return new PatchStatus(
                PatchState.Patched,
                manifest,
                problems,
                ForeignLoader.None,
                string.Empty,
                new string[0],
                outdated,
                payload.PatcherVersion,
                newerTool,
                false,
                newerToolVersion);
        }

        /// <summary>
        /// 適用記録が無いときに、このツールのものと名前で分かるファイルが残っていないかを調べる（パス順）。
        /// 対象は、記録の書き換え用の一時ファイルと、このツールのプラグインのフォルダの中のファイル。
        /// </summary>
        private static IList<string> FindOwnRemnants(string gameRoot)
        {
            List<string> remnants = new List<string>();
            if (File.Exists(PathRules.Combine(gameRoot, GameLayout.ManifestTempFile)))
            {
                remnants.Add(GameLayout.ManifestTempFile);
            }

            if (File.Exists(PathRules.Combine(gameRoot, GameLayout.OwnPluginFile)))
            {
                remnants.Add(GameLayout.OwnPluginFile);
            }
            else if (ContainsFiles(PathRules.Combine(gameRoot, GameLayout.OwnPluginDir)))
            {
                // プラグイン本体は無いが、翻訳データやフォントなどが残っている。空のフォルダだけなら残りとはみなさない
                // （適用前からあった空のフォルダは、復元しても残すのが正しく、消せなかった空のフォルダは動作に影響しないため）。
                remnants.Add(GameLayout.OwnPluginDir);
            }

            remnants.Sort(StringComparer.OrdinalIgnoreCase);
            return remnants;
        }

        /// <summary>
        /// フォルダの下に（深さを問わず）ファイルが 1 つでもあるか。フォルダが無ければ false。
        /// ジャンクションなどのリンクのフォルダの中には入らない（ゲームフォルダの外を数えないため。<see cref="FolderSnapshot.Scan"/> と同じ扱い）。
        /// </summary>
        private static bool ContainsFiles(string directory)
        {
            if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            Stack<string> pending = new Stack<string>();
            pending.Push(directory);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                if (Directory.GetFiles(current).Length > 0)
                {
                    return true;
                }

                foreach (string child in Directory.GetDirectories(current))
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                    {
                        pending.Push(child);
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 適用記録にあるファイル（パスと SHA-256）が、いまの同梱データで適用した場合と同じになるか。
        /// プラグインだけを追加した適用では、BepInEx 本体は比べない（利用者が導入したものを使っているため）。
        /// </summary>
        private static bool HasSameFiles(InstallManifest manifest, Payload payload)
        {
            IList<PayloadFile> expected = manifest.IsFullInstall ? payload.Files : payload.OfKind(PayloadKind.Plugin);
            if (expected.Count != manifest.Files.Count)
            {
                return false;
            }

            Dictionary<string, string> recorded = new Dictionary<string, string>(PathRules.Comparer);
            foreach (ManifestFile file in manifest.Files)
            {
                recorded[PathRules.NormalizeRelative(file.Path)] = file.Sha256;
            }

            foreach (PayloadFile file in expected)
            {
                string? sha256;
                if (!recorded.TryGetValue(file.RelativePath, out sha256)
                    || !string.Equals(sha256, file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>未適用の場合: 他者が導入した BepInEx や、追加予定の場所にある既存ファイルを調べる。</summary>
        private static PatchStatus InspectUnpatched(string gameRoot, Payload payload)
        {
            string corePath = PathRules.Combine(gameRoot, GameLayout.LoaderCoreFile);
            string proxyPath = PathRules.Combine(gameRoot, GameLayout.LoaderProxyFile);

            // BepInEx 本体と起動用プロキシの両方があれば、BepInEx が導入済みとみなす。
            if (File.Exists(corePath) && File.Exists(proxyPath))
            {
                FileVersionInfo version = FileVersionInfo.GetVersionInfo(corePath);
                ForeignLoader kind = version.FileMajorPart == SupportedLoaderMajor ? ForeignLoader.Compatible : ForeignLoader.Incompatible;
                return new PatchStatus(
                    PatchState.NotPatched,
                    null,
                    new string[0],
                    kind,
                    version.FileVersion ?? string.Empty,
                    new string[0],
                    currentPatcherVersion: payload.PatcherVersion);
            }

            // それ以外で追加予定の場所にファイルがある場合は、正体が分からないので上書きしない。
            List<string> conflicts = new List<string>();
            foreach (PayloadFile file in payload.Files)
            {
                if (File.Exists(PathRules.Combine(gameRoot, file.RelativePath)))
                {
                    conflicts.Add(file.RelativePath);
                }
            }

            return new PatchStatus(
                PatchState.NotPatched,
                null,
                new string[0],
                ForeignLoader.None,
                string.Empty,
                conflicts,
                currentPatcherVersion: payload.PatcherVersion);
        }
    }
}
