using System;
using System.Collections.Generic;
using System.IO;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>ある時点のフォルダの中身（全ファイルと全フォルダ）。不変。</summary>
    public sealed class FolderSnapshot
    {
        /// <summary>ファイルとフォルダの一覧から作る（一覧は複製して保持する。リンクのフォルダは無しとする）。</summary>
        public FolderSnapshot(IEnumerable<SnapshotEntry> files, IEnumerable<string> directories)
            : this(files, directories, new string[0])
        {
        }

        /// <summary>ファイルとフォルダの一覧と、そのうちリンクのフォルダの一覧から作る（一覧は複製して保持する）。</summary>
        public FolderSnapshot(IEnumerable<SnapshotEntry> files, IEnumerable<string> directories, IEnumerable<string> linkedDirectories)
        {
            Files = new List<SnapshotEntry>(files).AsReadOnly();
            Directories = new List<string>(directories).AsReadOnly();
            LinkedDirectories = new List<string>(linkedDirectories).AsReadOnly();
        }

        /// <summary>全ファイル（相対パス、サイズ、更新日時）。</summary>
        public IList<SnapshotEntry> Files { get; }

        /// <summary>全フォルダ（相対パス）。</summary>
        public IList<string> Directories { get; }

        /// <summary>
        /// 全フォルダのうち、ジャンクションやシンボリックリンク（再解析ポイント）のもの（相対パス）。
        /// 一覧はこれらの中に入らないので、中のファイルは <see cref="Files"/> に現れない。
        /// </summary>
        public IList<string> LinkedDirectories { get; }

        /// <summary>
        /// フォルダを再帰的に調べてスナップショットを作る。中身は読まないので大きなゲームでも速い。
        ///
        /// ジャンクションやシンボリックリンクのフォルダ（再解析ポイント）は、フォルダとしては記録するが中には入らない。
        /// .NET Framework の再帰列挙はリンクの先までたどるため、そのままだとゲームフォルダの外にあるファイルが
        /// 「ゲームフォルダ内のファイル」として一覧に混ざり、復元時に削除対象になってしまう。
        /// リンクが循環している場合に列挙が終わらなくなることも、これで防げる。
        ///
        /// 通常のパスの規則では正しく扱えない名前（末尾が空白やピリオド、予約されたデバイス名）を見つけた場合は
        /// <see cref="PatchException"/> で中止する（理由は <see cref="EnsureVerbatimName"/> を参照）。
        /// </summary>
        public static FolderSnapshot Scan(string root)
        {
            string normalizedRoot = PathRules.NormalizeDirectory(root);
            List<SnapshotEntry> files = new List<SnapshotEntry>();
            List<string> directories = new List<string>();
            List<string> linkedDirectories = new List<string>();

            Stack<string> pending = new Stack<string>();
            pending.Push(normalizedRoot);
            while (pending.Count > 0)
            {
                string current = pending.Pop();

                foreach (string file in Directory.GetFiles(current))
                {
                    EnsureVerbatimName(normalizedRoot, file);
                    FileInfo info = new FileInfo(file);
                    files.Add(new SnapshotEntry
                    {
                        Path = ToRelative(normalizedRoot, file),
                        Length = info.Length,
                        LastWriteUtcTicks = info.LastWriteTimeUtc.Ticks,
                    });
                }

                foreach (string directory in Directory.GetDirectories(current))
                {
                    EnsureVerbatimName(normalizedRoot, directory);
                    string relative = ToRelative(normalizedRoot, directory);
                    directories.Add(relative);
                    if (IsReparsePoint(directory))
                    {
                        linkedDirectories.Add(relative);
                    }
                    else
                    {
                        pending.Push(directory);
                    }
                }
            }

            // 列挙の順番に左右されないよう、パス順にそろえる。
            files.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path));
            directories.Sort(StringComparer.OrdinalIgnoreCase);
            linkedDirectories.Sort(StringComparer.OrdinalIgnoreCase);
            return new FolderSnapshot(files, directories, linkedDirectories);
        }

        /// <summary>
        /// 列挙で見つかった名前が、Windows の通常のパスの規則で別の名前に読み替えられないことを確かめる。
        ///
        /// 末尾が空白やピリオドの名前（エクスプローラーでは作れないが、7-Zip などでの展開では作れてしまう）や、
        /// 予約されたデバイス名（nul など）は、通常のパスで扱うと名前が直されて別のものを指してしまう。
        /// その結果、存在しないものとして列挙が失敗したり、別のフォルダの中身を数えたり、復元で別のファイルを消したりする。
        /// 安全のため、見つけた時点で理由と場所を示して中止する。
        /// </summary>
        private static void EnsureVerbatimName(string root, string fullPath)
        {
            if (!string.Equals(Path.GetFullPath(fullPath), fullPath, StringComparison.Ordinal))
            {
                throw new PatchException(
                    "ゲームフォルダに、Windows の通常の規則では正しく扱えない名前（末尾が空白やピリオド、または nul などの予約された名前）の"
                    + "ファイルかフォルダがあるため、安全のため処理を中止しました。この名前を変更するか削除してから、もう一度実行してください:「"
                    + ToRelative(root, fullPath) + "」");
            }
        }

        /// <summary>フォルダがジャンクションやシンボリックリンクなどの再解析ポイントか。</summary>
        private static bool IsReparsePoint(string directory)
        {
            return (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0;
        }

        /// <summary>ルートの下にあるフルパスを、ルートからの相対パスにする。</summary>
        private static string ToRelative(string root, string fullPath)
        {
            return fullPath.Substring(root.Length).TrimStart('\\');
        }
    }

    /// <summary>2 つの時点のファイル一覧（とフォルダ一覧）の差。不変。</summary>
    public sealed class SnapshotDiff
    {
        /// <summary>3 種類の差の一覧と、変わったファイルのうち大きさが同じものの一覧から作る（フォルダの差は無しとする）。</summary>
        public SnapshotDiff(IEnumerable<string> missing, IEnumerable<string> changed, IEnumerable<string> added, IEnumerable<string> sameSize)
            : this(missing, changed, added, sameSize, new string[0], new string[0])
        {
        }

        /// <summary>ファイルの差の一覧に、フォルダの差（増えた・無くなった）を加えて作る（一覧は複製して保持する）。</summary>
        public SnapshotDiff(
            IEnumerable<string> missing,
            IEnumerable<string> changed,
            IEnumerable<string> added,
            IEnumerable<string> sameSize,
            IEnumerable<string> addedDirectories,
            IEnumerable<string> missingDirectories)
        {
            Missing = new List<string>(missing).AsReadOnly();
            Changed = new List<string>(changed).AsReadOnly();
            Added = new List<string>(added).AsReadOnly();
            SameSize = new List<string>(sameSize).AsReadOnly();
            AddedDirectories = new List<string>(addedDirectories).AsReadOnly();
            MissingDirectories = new List<string>(missingDirectories).AsReadOnly();
        }

        /// <summary>前にはあったが今は無いファイル。</summary>
        public IList<string> Missing { get; }

        /// <summary>サイズまたは更新日時が変わったファイル。</summary>
        public IList<string> Changed { get; }

        /// <summary>前には無かったが今はあるファイル。</summary>
        public IList<string> Added { get; }

        /// <summary>
        /// <see cref="Changed"/> のうち、大きさは同じで更新日時だけが変わったファイル。
        /// 同じ内容のまま保存し直された可能性が高い（BepInEx が起動のたびに設定ファイルを保存し直す場合など）。
        /// 一覧には中身のハッシュを記録していないため、内容が同じことまでは保証しない。
        /// </summary>
        public IList<string> SameSize { get; }

        /// <summary>前には無かったが今はあるフォルダ（フォルダを比べた場合だけ入る）。</summary>
        public IList<string> AddedDirectories { get; }

        /// <summary>前にはあったが今は無いフォルダ（フォルダを比べた場合だけ入る）。</summary>
        public IList<string> MissingDirectories { get; }

        /// <summary>差がまったく無いか（フォルダを比べた場合は、フォルダの差も含めて）。</summary>
        public bool IsIdentical
        {
            get
            {
                return Missing.Count == 0 && Changed.Count == 0 && Added.Count == 0
                    && AddedDirectories.Count == 0 && MissingDirectories.Count == 0;
            }
        }
    }

    /// <summary>ファイル一覧の比較（純粋関数）。</summary>
    public static class SnapshotComparer
    {
        /// <summary>
        /// <paramref name="before"/> から見た <paramref name="after"/> の差を求める。結果はパス順に並べる。
        /// </summary>
        public static SnapshotDiff Compare(IEnumerable<SnapshotEntry> before, IEnumerable<SnapshotEntry> after)
        {
            Dictionary<string, SnapshotEntry> beforeByPath = ToDictionary(before);
            Dictionary<string, SnapshotEntry> afterByPath = ToDictionary(after);

            List<string> missing = new List<string>();
            List<string> changed = new List<string>();
            List<string> added = new List<string>();
            List<string> sameSize = new List<string>();

            foreach (KeyValuePair<string, SnapshotEntry> pair in beforeByPath)
            {
                SnapshotEntry? current;
                if (!afterByPath.TryGetValue(pair.Key, out current))
                {
                    missing.Add(pair.Value.Path);
                }
                else if (current.Length != pair.Value.Length || current.LastWriteUtcTicks != pair.Value.LastWriteUtcTicks)
                {
                    changed.Add(pair.Value.Path);

                    // 大きさが同じで日時だけが違うものは、同じ内容で保存し直されただけの可能性が高いので別にも記録する。
                    if (current.Length == pair.Value.Length)
                    {
                        sameSize.Add(pair.Value.Path);
                    }
                }
            }

            foreach (KeyValuePair<string, SnapshotEntry> pair in afterByPath)
            {
                if (!beforeByPath.ContainsKey(pair.Key))
                {
                    added.Add(pair.Value.Path);
                }
            }

            missing.Sort(StringComparer.OrdinalIgnoreCase);
            changed.Sort(StringComparer.OrdinalIgnoreCase);
            added.Sort(StringComparer.OrdinalIgnoreCase);
            sameSize.Sort(StringComparer.OrdinalIgnoreCase);
            return new SnapshotDiff(missing, changed, added, sameSize);
        }

        /// <summary>
        /// ファイルに加えてフォルダも比べ、<paramref name="beforeFiles"/>・<paramref name="beforeDirectories"/> から見た差を求める。
        /// 空のフォルダの残りや消失は、ファイルの一覧だけでは分からないため。結果はパス順に並べる。
        /// </summary>
        public static SnapshotDiff Compare(
            IEnumerable<SnapshotEntry> beforeFiles,
            IEnumerable<string> beforeDirectories,
            IEnumerable<SnapshotEntry> afterFiles,
            IEnumerable<string> afterDirectories)
        {
            SnapshotDiff files = Compare(beforeFiles, afterFiles);
            List<string> addedDirectories = Difference(afterDirectories, beforeDirectories);
            List<string> missingDirectories = Difference(beforeDirectories, afterDirectories);
            return new SnapshotDiff(files.Missing, files.Changed, files.Added, files.SameSize, addedDirectories, missingDirectories);
        }

        /// <summary><paramref name="source"/> にあって <paramref name="other"/> に無いパスを、重複を除いてパス順に返す。</summary>
        private static List<string> Difference(IEnumerable<string> source, IEnumerable<string> other)
        {
            HashSet<string> excluded = new HashSet<string>(PathRules.Comparer);
            foreach (string path in other)
            {
                excluded.Add(PathRules.NormalizeRelative(path));
            }

            HashSet<string> seen = new HashSet<string>(PathRules.Comparer);
            List<string> result = new List<string>();
            foreach (string path in source)
            {
                string normalized = PathRules.NormalizeRelative(path);
                if (!excluded.Contains(normalized) && seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>正規化した相対パスをキーにした辞書にする（大文字小文字は区別しない）。</summary>
        private static Dictionary<string, SnapshotEntry> ToDictionary(IEnumerable<SnapshotEntry> entries)
        {
            Dictionary<string, SnapshotEntry> result = new Dictionary<string, SnapshotEntry>(PathRules.Comparer);
            foreach (SnapshotEntry entry in entries)
            {
                result[PathRules.NormalizeRelative(entry.Path)] = entry;
            }

            return result;
        }
    }
}
