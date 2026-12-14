using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>
    /// 適用内容の記録。ゲームのルート（<see cref="GameLayout.ManifestFile"/>）に保存する。
    ///
    /// 「何を追加したか」と「適用前にフォルダがどうなっていたか」を残しておき、
    /// 復元時はこの記録だけを根拠に片付ける。こうすることで、追加した覚えのないファイルを消さずに済む。
    /// 適用ではファイルを書く前にこの記録を書くので、途中で中断しても「何を書こうとしていたか」が必ず残る。
    /// </summary>
    [DataContract]
    public sealed class InstallManifest
    {
        /// <summary>記録形式のバージョン。形式を変えたら上げる。</summary>
        public const int CurrentSchemaVersion = 1;

        /// <summary>BepInEx 本体とプラグインの両方を追加した。</summary>
        public const string ModeFull = "Full";

        /// <summary>BepInEx は元から入っていたので、プラグインだけを追加した。</summary>
        public const string ModePluginOnly = "PluginOnly";

        [DataMember(Name = "schemaVersion", Order = 1)]
        public int SchemaVersion { get; set; }

        /// <summary>適用に使ったこのツールのバージョン。</summary>
        [DataMember(Name = "patcherVersion", Order = 2)]
        public string PatcherVersion { get; set; } = string.Empty;

        /// <summary>追加した BepInEx のバージョン。</summary>
        [DataMember(Name = "loaderVersion", Order = 3)]
        public string LoaderVersion { get; set; } = string.Empty;

        /// <summary>適用日時（UTC、ISO 8601）。修復・更新をした場合は、その日時に置き換わる。</summary>
        [DataMember(Name = "installedAtUtc", Order = 4)]
        public string InstalledAtUtc { get; set; } = string.Empty;

        /// <summary>対象の版（現在は Epic のみ）。</summary>
        [DataMember(Name = "edition", Order = 5)]
        public string Edition { get; set; } = string.Empty;

        /// <summary><see cref="ModeFull"/> または <see cref="ModePluginOnly"/>。</summary>
        [DataMember(Name = "mode", Order = 6)]
        public string Mode { get; set; } = string.Empty;

        /// <summary>このツールが追加したファイル。</summary>
        [DataMember(Name = "files", Order = 7)]
        public List<ManifestFile> Files { get; set; } = new List<ManifestFile>();

        /// <summary>適用前にゲームフォルダにあった全ファイル。</summary>
        [DataMember(Name = "snapshotFiles", Order = 8)]
        public List<SnapshotEntry> SnapshotFiles { get; set; } = new List<SnapshotEntry>();

        /// <summary>適用前にゲームフォルダにあった全フォルダ（相対パス）。</summary>
        [DataMember(Name = "snapshotDirectories", Order = 9)]
        public List<string> SnapshotDirectories { get; set; } = new List<string>();

        /// <summary>BepInEx 本体もこのツールが追加したか。</summary>
        public bool IsFullInstall
        {
            get { return string.Equals(Mode, ModeFull, StringComparison.Ordinal); }
        }
    }

    /// <summary>このツールが追加した 1 ファイルの記録。</summary>
    [DataContract]
    public sealed class ManifestFile
    {
        [DataMember(Name = "path", Order = 1)]
        public string Path { get; set; } = string.Empty;

        /// <summary>中身の SHA-256（16 進 64 文字）。</summary>
        [DataMember(Name = "sha256", Order = 2)]
        public string Sha256 { get; set; } = string.Empty;

        /// <summary>"Loader" または "Plugin"（<see cref="PayloadKind"/> の名前）。</summary>
        [DataMember(Name = "kind", Order = 3)]
        public string Kind { get; set; } = string.Empty;
    }

    /// <summary>ある時点でフォルダにあった 1 ファイルの情報（中身は読まず、サイズと更新日時で同一性を見る）。</summary>
    [DataContract]
    public sealed class SnapshotEntry
    {
        [DataMember(Name = "path", Order = 1)]
        public string Path { get; set; } = string.Empty;

        [DataMember(Name = "length", Order = 2)]
        public long Length { get; set; }

        [DataMember(Name = "lastWriteUtcTicks", Order = 3)]
        public long LastWriteUtcTicks { get; set; }
    }

    /// <summary>
    /// 記録の先頭部分（形式とツールのバージョン）だけを読むための型。
    /// 新しい版のツールが書いた記録は、形式が違っても、この 2 つの項目だけは読めるようにしておく
    /// （「新しい版のツールで日本語化されている」と伝えるため）。
    /// </summary>
    [DataContract]
    public sealed class ManifestHeader
    {
        [DataMember(Name = "schemaVersion", Order = 1)]
        public int SchemaVersion { get; set; }

        [DataMember(Name = "patcherVersion", Order = 2)]
        public string? PatcherVersion { get; set; }
    }

    /// <summary>
    /// このツールが置いてよいファイルの場所の規則（純粋関数）。
    /// 同梱データの組み立てと、適用記録の検証の両方で同じ規則を使い、両者が食い違わないようにする
    /// （同梱データが通るのに記録の検証で弾かれると、自分で書いた記録を「壊れた記録」と誤認してしまうため）。
    /// </summary>
    public static class ManifestRules
    {
        /// <summary>
        /// Windows で予約されているデバイス名（拡張子が付いていても、ファイルではなく装置を指すことがある名前）。
        /// 「¹²³」付きの COM・LPT も予約されている。
        /// </summary>
        private static readonly string[] ReservedDeviceNames =
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00B9", "COM\u00B2", "COM\u00B3",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
        };

        /// <summary>
        /// BepInEx 本体のファイルとして置いてよい場所か。
        /// ゲームのルート直下の UnityDoorstop の 3 つのファイル（winhttp.dll・doorstop_config.ini・.doorstop_version）と、
        /// BepInEx\core の下だけ（同梱の BepInEx の公式 zip の中身から、更新履歴を除いたものと同じ範囲）。
        /// 書き換えられた記録で、ゲームのデータ・他の MOD・利用者の設定など、関係の無いファイルを消さないための守り。
        /// ルートのほかのファイルや、BepInEx\plugins・patchers・config の下は、このツールの BepInEx が置かないので許さない。
        /// </summary>
        public static bool IsAllowedLoaderPath(string relativePath)
        {
            if (!IsPlainPath(relativePath))
            {
                return false;
            }

            string path = PathRules.NormalizeRelative(relativePath);
            return PathRules.IsUnder(path, GameLayout.LoaderCoreDir) || GameLayout.LoaderEntryRank(path) > 0;
        }

        /// <summary>日本語化プラグインのファイルとして置いてよい場所か（このツールのプラグインのフォルダの下だけ）。</summary>
        public static bool IsAllowedPluginPath(string relativePath)
        {
            return IsPlainPath(relativePath) && PathRules.IsUnder(relativePath, GameLayout.OwnPluginDir);
        }

        /// <summary>
        /// 記録・同梱データのパスとして使える、普通の名前だけからなるパスか。
        /// <see cref="PathRules.IsSafeRelative"/> に加えて、次の名前を含むものを拒否する。
        /// ・予約されたデバイス名（CON・NUL・COM1 など。拡張子付きも）: ファイルではなく装置を指すことがある。
        /// ・8.3 形式の短い名前（DEADTI~1.EXE など）: 長い名前の別のファイル（ゲームの exe など）を指してしまい、
        ///   名前で決めている場所の規則をすり抜ける。
        /// このツールの同梱データには、どちらの名前も無い。
        /// </summary>
        private static bool IsPlainPath(string relativePath)
        {
            if (!PathRules.IsSafeRelative(relativePath))
            {
                return false;
            }

            foreach (string segment in PathRules.NormalizeRelative(relativePath).Split('\\'))
            {
                if (IsReservedDeviceName(segment) || LooksLikeShortName(segment))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>名前の最初のピリオドより前が、予約されたデバイス名か（大文字小文字は問わない）。</summary>
        private static bool IsReservedDeviceName(string segment)
        {
            int dot = segment.IndexOf('.');
            string stem = (dot < 0 ? segment : segment.Substring(0, dot)).TrimEnd(' ');
            return Array.Exists(ReservedDeviceNames, name => string.Equals(name, stem, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 8.3 形式の短い名前の形か: 基本名（最後のピリオドより前）が 8 文字以内で「~」と数字を含み、拡張子が 3 文字以内。
        /// </summary>
        private static bool LooksLikeShortName(string segment)
        {
            int dot = segment.LastIndexOf('.');
            string stem = dot < 0 ? segment : segment.Substring(0, dot);
            string extension = dot < 0 ? string.Empty : segment.Substring(dot + 1);
            int tilde = stem.IndexOf('~');
            bool digitAfterTilde = tilde >= 0 && tilde + 1 < stem.Length && stem[tilde + 1] >= '0' && stem[tilde + 1] <= '9';
            return digitAfterTilde && stem.Length <= 8 && extension.Length <= 3;
        }

        /// <summary>適用記録か、その書き換え用の一時ファイルのパスか。</summary>
        public static bool IsManifestPath(string relativePath)
        {
            string path = PathRules.NormalizeRelative(relativePath);
            return PathRules.Comparer.Equals(path, GameLayout.ManifestFile)
                || PathRules.Comparer.Equals(path, GameLayout.ManifestTempFile);
        }

        /// <summary>SHA-256 の 16 進表記（64 文字。大文字小文字は問わない）か。</summary>
        public static bool IsSha256Hex(string? value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }

            foreach (char c in value)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>適用記録の保存と読み込み。</summary>
    public static class ManifestStore
    {
        /// <summary>書き換えの途中で使う一時ファイルの、記録のパスに付ける接尾辞。</summary>
        private const string TempSuffix = ".tmp";

        /// <summary>
        /// 記録を保存する。親フォルダは呼び出し側で用意しておく。
        ///
        /// 一時ファイルに書き終えてから記録と入れ替えるので、途中で中断や失敗があっても、
        /// 古い記録か新しい記録のどちらかが必ず完全な形で残る（書きかけの壊れた記録にはならない）。
        /// ファイル操作の失敗は <see cref="IOException"/> などがそのまま伝わる。
        /// </summary>
        public static void Save(string path, InstallManifest manifest)
        {
            byte[] content = new UTF8Encoding(false).GetBytes(JsonFiles.Serialize(manifest));
            string tempPath = path + TempSuffix;
            try
            {
                // 前回の中断で残った一時ファイルが読み取り専用になっていても書けるよう、属性を外しておく。
                ClearReadOnly(tempPath);
                using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(content, 0, content.Length);

                    // 入れ替えた後に停電などがあっても中身が失われないよう、ディスクへの書き込みを待つ。
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    // 読み取り専用の記録は入れ替えられないため、属性を外す。
                    ClearReadOnly(path);
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            finally
            {
                DeleteTempQuietly(tempPath);
            }
        }

        /// <summary>
        /// 記録を読み込む。
        /// JSON として壊れている・未対応の形式・中身が規則に合わない場合は <see cref="PatchException"/>。
        /// ファイルを読めない場合（ロック中・権限不足など）は <see cref="IOException"/> などがそのまま伝わる
        /// （一時的に読めないだけの記録を、壊れた記録と取り違えないため）。
        /// </summary>
        public static InstallManifest Load(string path)
        {
            return Parse(File.ReadAllText(path));
        }

        /// <summary>
        /// 記録の文字列から、形式とツールのバージョンだけを読む。JSON として読めない場合は null。
        /// </summary>
        public static ManifestHeader? ParseHeader(string json)
        {
            try
            {
                return JsonFiles.Deserialize<ManifestHeader>(json);
            }
            catch (SerializationException)
            {
                // 壊れた記録は、続く Parse で理由付きの PatchException になる。ここでは「読めない」とだけ返す。
                return null;
            }
        }

        /// <summary>
        /// 記録の文字列を解釈し、中身を検証する（純粋関数）。
        /// 壊れている・未対応の形式・中身が規則に合わない場合は <see cref="PatchException"/>。
        /// </summary>
        public static InstallManifest Parse(string json)
        {
            InstallManifest? manifest;
            try
            {
                manifest = JsonFiles.Deserialize<InstallManifest>(json);
            }
            catch (SerializationException ex)
            {
                throw new PatchException("適用記録が壊れています（JSON として読み取れません）: " + ex.Message, ex);
            }

            if (manifest == null)
            {
                throw new PatchException("適用記録が空です。");
            }

            if (manifest.SchemaVersion != InstallManifest.CurrentSchemaVersion)
            {
                throw new PatchException(
                    "適用記録の形式（バージョン " + manifest.SchemaVersion + "）に、このツールは対応していません。");
            }

            Normalize(manifest);
            Validate(manifest);
            return manifest;
        }

        /// <summary>
        /// JSON に項目が無かった場合に備えて、null を空にそろえる。
        /// DataContractJsonSerializer は初期化子を実行しないため、項目が無いと既定値ではなく null になる。
        /// </summary>
        private static void Normalize(InstallManifest manifest)
        {
            manifest.PatcherVersion = manifest.PatcherVersion ?? string.Empty;
            manifest.LoaderVersion = manifest.LoaderVersion ?? string.Empty;
            manifest.InstalledAtUtc = manifest.InstalledAtUtc ?? string.Empty;
            manifest.Edition = manifest.Edition ?? string.Empty;
            manifest.Mode = manifest.Mode ?? string.Empty;
            manifest.Files = manifest.Files ?? new List<ManifestFile>();
            manifest.SnapshotFiles = manifest.SnapshotFiles ?? new List<SnapshotEntry>();
            manifest.SnapshotDirectories = manifest.SnapshotDirectories ?? new List<string>();
        }

        /// <summary>
        /// 記録の中身が規則に合っているかを確かめる。記録は外から書き換えられる可能性があり、
        /// 復元では記録にあるファイルを削除するので、ゲームフォルダの外や関係の無いファイルを指していないことを確かめる。
        /// 合わない場合は <see cref="PatchException"/>（壊れた記録として扱われ、確実にこのツールのものと分かる範囲だけを片付ける）。
        /// </summary>
        private static void Validate(InstallManifest manifest)
        {
            if (!string.Equals(manifest.Mode, InstallManifest.ModeFull, StringComparison.Ordinal)
                && !string.Equals(manifest.Mode, InstallManifest.ModePluginOnly, StringComparison.Ordinal))
            {
                throw new PatchException("適用記録の適用方法（mode）が不正です: " + manifest.Mode);
            }

            HashSet<string> seen = new HashSet<string>(PathRules.Comparer);
            foreach (ManifestFile? file in manifest.Files)
            {
                if (file == null)
                {
                    throw new PatchException("適用記録のファイルの一覧に、空の項目があります。");
                }

                // パスに使えない文字などを含む場合は、場所の判定より先に弾く（判定の途中で例外にしないため）。
                if (!PathRules.IsSafeRelative(file.Path))
                {
                    throw new PatchException("適用記録に不正なパスが含まれているため、安全のため記録を使いません: " + file.Path);
                }

                bool isLoader = string.Equals(file.Kind, PayloadKind.Loader.ToString(), StringComparison.Ordinal);
                bool isPlugin = string.Equals(file.Kind, PayloadKind.Plugin.ToString(), StringComparison.Ordinal);
                if (!isLoader && !isPlugin)
                {
                    throw new PatchException("適用記録のファイルの種類（kind）が不正です: " + file.Path + " → " + file.Kind);
                }

                bool allowed = isLoader ? ManifestRules.IsAllowedLoaderPath(file.Path) : ManifestRules.IsAllowedPluginPath(file.Path);
                if (!allowed)
                {
                    throw new PatchException("適用記録に、このツールが置くはずのない場所のファイルが含まれているため、安全のため記録を使いません: " + file.Path);
                }

                // プラグインだけを追加した記録には、BepInEx 本体のファイルは無いはず（BepInEx は元から利用者のもの）。
                // あれば、利用者の BepInEx を自分のものとして扱わないよう、記録を使わない。
                if (isLoader && string.Equals(manifest.Mode, InstallManifest.ModePluginOnly, StringComparison.Ordinal))
                {
                    throw new PatchException("プラグインだけを追加した適用記録に、BepInEx 本体のファイルが含まれているため、安全のため記録を使いません: " + file.Path);
                }

                if (!ManifestRules.IsSha256Hex(file.Sha256))
                {
                    throw new PatchException("適用記録のファイルの SHA-256 が不正です: " + file.Path);
                }

                if (!seen.Add(PathRules.NormalizeRelative(file.Path)))
                {
                    throw new PatchException("適用記録に同じファイルが重複しています: " + file.Path);
                }
            }

            // 適用前の一覧は削除の対象にはしないが、欠けた項目があると照合の途中で処理が止まるため、壊れた記録として扱う。
            bool snapshotBroken = manifest.SnapshotFiles.Exists(entry => entry == null || string.IsNullOrEmpty(entry.Path))
                || manifest.SnapshotDirectories.Exists(string.IsNullOrEmpty);
            if (snapshotBroken)
            {
                throw new PatchException("適用記録の「適用前の状態」の一覧が壊れています。");
            }
        }

        /// <summary>ファイルがあれば、読み取り専用の属性を外す。</summary>
        private static void ClearReadOnly(string path)
        {
            if (File.Exists(path))
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }
            }
        }

        /// <summary>
        /// 保存の後始末として一時ファイルを消す（入れ替えに成功していれば、一時ファイルは既に無い）。
        /// ここでの失敗は伝えない。保存そのものの成否（または元の失敗の例外）を隠さないためで、
        /// 残った一時ファイルは次の保存で上書きされるか、「元に戻す」で片付けられる
        /// （記録が無く一時ファイルだけが残った場合も、状態の確認で「このツールのファイルが残っている」と判定される）。
        /// </summary>
        private static void DeleteTempQuietly(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.SetAttributes(tempPath, FileAttributes.Normal);
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
                // 上のコメントのとおり、意図して無視する。
            }
            catch (UnauthorizedAccessException)
            {
                // 同上。
            }
        }
    }
}
