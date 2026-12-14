using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>ゲームフォルダに追加するファイルの種類。</summary>
    public enum PayloadKind
    {
        /// <summary>MOD ローダー（BepInEx）本体。公式リリースのファイルそのまま。</summary>
        Loader,

        /// <summary>このツールの日本語化プラグイン（本体・翻訳データ・フォント）。</summary>
        Plugin,
    }

    /// <summary>ゲームフォルダに追加する 1 ファイル。不変。</summary>
    public sealed class PayloadFile
    {
        /// <summary>相対パス・中身・種類から作る。パスは正規化し、中身の SHA-256 をここで計算しておく。</summary>
        public PayloadFile(string relativePath, byte[] content, PayloadKind kind)
        {
            RelativePath = PathRules.NormalizeRelative(relativePath);
            Content = content;
            Kind = kind;
            Sha256 = Hashing.Sha256Hex(content);
        }

        /// <summary>ゲームのルートからの相対パス。</summary>
        public string RelativePath { get; }

        /// <summary>ファイルの中身。</summary>
        public byte[] Content { get; }

        /// <summary>種類。</summary>
        public PayloadKind Kind { get; }

        /// <summary>中身の SHA-256（小文字 16 進）。</summary>
        public string Sha256 { get; }
    }

    /// <summary>ゲームフォルダに追加するファイル一式。不変。</summary>
    public sealed class Payload
    {
        /// <summary>ファイル一式と、同梱 BepInEx・このツールのバージョンから作る（一覧は複製して保持する）。</summary>
        public Payload(IEnumerable<PayloadFile> files, string loaderVersion, string patcherVersion)
        {
            Files = new List<PayloadFile>(files).AsReadOnly();
            LoaderVersion = loaderVersion;
            PatcherVersion = patcherVersion;
        }

        /// <summary>追加するファイル（ローダー → プラグインの順）。</summary>
        public IList<PayloadFile> Files { get; }

        /// <summary>同梱している BepInEx のバージョン。</summary>
        public string LoaderVersion { get; }

        /// <summary>このツールのバージョン。</summary>
        public string PatcherVersion { get; }

        /// <summary>指定した種類のファイルだけを返す。</summary>
        public IList<PayloadFile> OfKind(PayloadKind kind)
        {
            List<PayloadFile> result = new List<PayloadFile>();
            foreach (PayloadFile file in Files)
            {
                if (file.Kind == kind)
                {
                    result.Add(file);
                }
            }

            return result;
        }
    }

    /// <summary>
    /// BepInEx 公式リリースの zip と、ビルドしたプラグインの zip から <see cref="Payload"/> を組み立てる。
    /// プラグインの zip には、プラグイン本体・翻訳データ・フォントとそのライセンスが入っている
    /// （エントリのパスは <see cref="GameLayout.OwnPluginDir"/> からの相対）。
    /// </summary>
    public static class PayloadBuilder
    {
        /// <summary>zip 直下の更新履歴。動作に不要なのでゲームフォルダには置かない。</summary>
        private const string ChangelogEntry = "changelog.txt";

        /// <summary>
        /// 同梱データを組み立てる。zip が壊れている・必要なファイルが無い場合は <see cref="PatchException"/>。
        /// </summary>
        /// <param name="loaderZip">BepInEx 公式リリースの zip（無改変）。</param>
        /// <param name="pluginZip">ビルドしたプラグイン一式の zip。</param>
        /// <param name="loaderVersion">同梱している BepInEx のバージョン。</param>
        /// <param name="patcherVersion">このツールのバージョン。</param>
        public static Payload Build(byte[] loaderZip, byte[] pluginZip, string loaderVersion, string patcherVersion)
        {
            List<PayloadFile> files = new List<PayloadFile>();
            foreach (KeyValuePair<string, byte[]> entry in ReadEntries(loaderZip, "BepInEx"))
            {
                if (PathRules.Comparer.Equals(entry.Key, ChangelogEntry))
                {
                    continue;
                }

                EnsureNotManifestPath(entry.Key, "BepInEx");

                // 適用記録の検証と同じ規則で、置く場所を確かめる。ここで通したファイルを記録の検証で弾くと、
                // 自分で書いた記録を「壊れた記録」と誤認してしまうため、両者は必ず同じ規則にする。
                if (!ManifestRules.IsAllowedLoaderPath(entry.Key))
                {
                    throw new PatchException("同梱の BepInEx に、置く場所として想定していないファイルがあります: " + entry.Key);
                }

                files.Add(new PayloadFile(entry.Key, entry.Value, PayloadKind.Loader));
            }

            if (!Contains(files, GameLayout.LoaderProxyFile) || !Contains(files, GameLayout.LoaderCoreFile))
            {
                throw new PatchException("同梱の BepInEx に必要なファイルがありません。ツールのファイルが壊れている可能性があります。");
            }

            List<PayloadFile> pluginFiles = new List<PayloadFile>();
            foreach (KeyValuePair<string, byte[]> entry in ReadEntries(pluginZip, "日本語化プラグイン"))
            {
                // プラグインの zip のパスは、このツールのプラグインフォルダからの相対。
                string relative = PathRules.NormalizeRelative(Path.Combine(GameLayout.OwnPluginDir, entry.Key));
                EnsureNotManifestPath(relative, "日本語化プラグイン");
                if (!ManifestRules.IsAllowedPluginPath(relative))
                {
                    throw new PatchException("同梱の日本語化プラグインに、置く場所として想定していないファイルがあります: " + entry.Key);
                }

                pluginFiles.Add(new PayloadFile(relative, entry.Value, PayloadKind.Plugin));
            }

            if (!Contains(pluginFiles, GameLayout.OwnPluginFile))
            {
                throw new PatchException("同梱の日本語化プラグインに本体（DLL）がありません。ツールのファイルが壊れている可能性があります。");
            }

            foreach (PayloadFile file in pluginFiles)
            {
                if (Contains(files, file.RelativePath))
                {
                    throw new PatchException("同梱の日本語化プラグインと BepInEx に同じパスのファイルがあります: " + file.RelativePath);
                }
            }

            files.AddRange(pluginFiles);
            return new Payload(files, loaderVersion, patcherVersion);
        }

        /// <summary>
        /// zip の全ファイルを（正規化した相対パス, 中身）の組で返す。フォルダを表すエントリは飛ばす。
        /// zip が壊れている・安全でないパスや重複したパスがある場合は <see cref="PatchException"/>。
        /// </summary>
        /// <param name="zip">zip の中身。</param>
        /// <param name="label">エラーメッセージに出す、同梱データの名前。</param>
        private static IList<KeyValuePair<string, byte[]>> ReadEntries(byte[] zip, string label)
        {
            if (zip == null || zip.Length == 0)
            {
                throw new PatchException("同梱の" + label + "が空です。ツールのファイルが壊れている可能性があります。");
            }

            List<KeyValuePair<string, byte[]>> entries = new List<KeyValuePair<string, byte[]>>();
            HashSet<string> seen = new HashSet<string>(PathRules.Comparer);
            try
            {
                using (MemoryStream stream = new MemoryStream(zip))
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        // 名前が空のエントリはフォルダを表す。
                        if (entry.Name.Length == 0)
                        {
                            continue;
                        }

                        string relative = PathRules.NormalizeRelative(entry.FullName);
                        if (!PathRules.IsSafeRelative(relative))
                        {
                            throw new PatchException("同梱の" + label + "に安全でないパスが含まれています: " + entry.FullName);
                        }

                        if (!seen.Add(relative))
                        {
                            throw new PatchException("同梱の" + label + "に同じパスのファイルが複数あります: " + entry.FullName);
                        }

                        entries.Add(new KeyValuePair<string, byte[]>(relative, ReadAll(entry)));
                    }
                }
            }
            catch (InvalidDataException ex)
            {
                throw new PatchException("同梱の" + label + "（zip）を読めません。ツールのファイルが壊れている可能性があります。", ex);
            }

            return entries;
        }

        /// <summary>
        /// 同梱データのファイルが、適用記録（またはその一時ファイル）と同じ場所でないことを確かめる。
        /// 適用記録はパッチャーが書くファイルなので、同じ場所だと記録を同梱データで上書きしてしまう。
        /// </summary>
        /// <param name="relativePath">ゲームのルートからの相対パス。</param>
        /// <param name="label">エラーメッセージに出す、同梱データの名前。</param>
        private static void EnsureNotManifestPath(string relativePath, string label)
        {
            if (ManifestRules.IsManifestPath(relativePath))
            {
                throw new PatchException("同梱の" + label + "に、適用内容の記録と同じ名前のファイルがあります: " + relativePath);
            }
        }

        /// <summary>zip のエントリを展開し、中身をバイト列として返す。</summary>
        private static byte[] ReadAll(ZipArchiveEntry entry)
        {
            using (Stream source = entry.Open())
            using (MemoryStream buffer = new MemoryStream())
            {
                source.CopyTo(buffer);
                return buffer.ToArray();
            }
        }

        /// <summary>指定した相対パスのファイルが一覧にあるか（大文字小文字は区別しない）。</summary>
        private static bool Contains(List<PayloadFile> files, string relativePath)
        {
            foreach (PayloadFile file in files)
            {
                if (PathRules.Comparer.Equals(file.RelativePath, relativePath))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
