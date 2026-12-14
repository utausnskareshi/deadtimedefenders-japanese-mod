using System;
using System.IO;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// パスの正規化と安全性確認。副作用のない関数だけを置く。
    /// </summary>
    public static class PathRules
    {
        /// <summary>相対パスの比較に使う比較子（Windows のファイル名は大文字小文字を区別しない）。</summary>
        public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

        /// <summary>
        /// フォルダのパスを絶対パスにし、末尾の区切り文字を取り除く。
        /// Steam のレジストリ値のように「/」区切りで入っているものも「\」にそろう。
        /// 「\\?\C:\…」のような書き方も、通常の書き方にそろえる（<see cref="StripDevicePrefix"/>）。
        /// </summary>
        public static string NormalizeDirectory(string path)
        {
            string full = Path.GetFullPath(StripDevicePrefix(path));
            string root = Path.GetPathRoot(full) ?? string.Empty;

            // 「C:\」のようなドライブ直下は末尾の区切りを残す（取ると別の意味になるため）。
            return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
        }

        /// <summary>
        /// 「\\?\」「\\.\」で始まる書き方（Windows API が返したり、ランチャーの記録に書かれたりすることがある、
        /// 同じ場所の別の書き方）を、通常の書き方に直す（純粋関数）。
        /// 「\\?\C:\x」「\\.\C:\x」は「C:\x」に、「\\?\UNC\server\share」は「\\server\share」にする。
        /// そのままだと、同じフォルダでも別の文字列になり、途中のインストールの除外・起動中の判定・排他の名前の比較で
        /// 別のフォルダとみなされてしまう。ボリューム GUID の形など、通常の書き方に直せないものはそのまま返す。
        /// </summary>
        public static string StripDevicePrefix(string path)
        {
            bool devicePath = path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal);
            if (!devicePath)
            {
                return path;
            }

            if (path.Length >= 8 && string.Compare(path, 4, @"UNC\", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
            {
                return @"\\" + path.Substring(8);
            }

            bool driveLetter = path.Length >= 6 && IsAsciiLetter(path[4]) && path[5] == ':';
            if (!driveLetter || (path.Length > 6 && path[6] != '\\' && path[6] != '/'))
            {
                return path;
            }

            // 「\\?\C:」だけの場合は、ドライブの直下を表す「C:\」にする（「C:」だけだと、そのドライブの現在のフォルダになるため）。
            return path.Length == 6 ? path.Substring(4) + "\\" : path.Substring(4);
        }

        /// <summary>
        /// 完全なパス（「X:\」で始まるか、「\\」で始まる UNC・機器の名前空間の書き方）か（純粋関数）。
        /// 「C:x」（そのドライブの現在のフォルダから）・「\x」（今のドライブの直下から）・「x」（今のフォルダから）は、
        /// このツールを起動した場所によって指すフォルダが変わるので、完全なパスとはみなさない。
        /// 先頭の空白は、Path.GetFullPath と同じく、続きがドライブか「\\」なら無視する（同じ場所を指すため）。
        /// </summary>
        public static bool IsFullyQualified(string path)
        {
            string trimmed = path.TrimStart(' ');
            if (trimmed.Length >= 2 && IsSeparator(trimmed[0]) && IsSeparator(trimmed[1]))
            {
                return true;
            }

            return trimmed.Length >= 3 && IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && IsSeparator(trimmed[2]);
        }

        /// <summary>ASCII の英字か（ドライブ文字の判定に使う）。</summary>
        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        /// <summary>パスの区切り文字（「\」か「/」）か。</summary>
        private static bool IsSeparator(char c)
        {
            return c == '\\' || c == '/';
        }

        /// <summary>相対パスの区切りを「\」にそろえ、先頭・末尾の区切りを取り除く。</summary>
        public static string NormalizeRelative(string relativePath)
        {
            return relativePath.Replace('/', '\\').Trim('\\');
        }

        /// <summary>
        /// 相対パスが「ルートの外に出ない、普通の相対パス」であることを確認する。
        /// zip の中身をそのまま書き出すと、細工されたパスでフォルダの外へ書き込まれる危険があるため、
        /// 書き込み・削除の対象にする前に必ず通す。
        ///
        /// パスに使えない文字（「|」「"」や制御文字など）を含む場合も、例外にせず false を返す
        /// （.NET Framework の Path.IsPathRooted はこうした文字で ArgumentException を投げるため、先に調べる。
        /// 壊れた適用記録を読んだときに、状態の確認ごと例外で止まらないようにするため）。
        /// 末尾が空白やピリオドの区間も拒否する。Windows は通常のパスからこれらを黙って取り除くため、
        /// 記録された名前と実際に操作されるファイルが食い違うおそれがある。
        /// </summary>
        public static bool IsSafeRelative(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)
                || relativePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                || Path.IsPathRooted(relativePath)
                || relativePath.IndexOf(':') >= 0)
            {
                return false;
            }

            foreach (string segment in NormalizeRelative(relativePath).Split('\\'))
            {
                if (segment.Length == 0
                    || segment == "."
                    || segment == ".."
                    || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || segment.EndsWith(".", StringComparison.Ordinal)
                    || segment.EndsWith(" ", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// ルートと相対パスを結合する。相対パスが安全でない場合は例外にする。
        /// </summary>
        public static string Combine(string root, string relativePath)
        {
            if (!IsSafeRelative(relativePath))
            {
                throw new PatchException("安全でないパスのため処理を中止しました: " + relativePath);
            }

            return Path.Combine(root, NormalizeRelative(relativePath));
        }

        /// <summary>相対パスが、指定フォルダ（相対）の配下にあるか（フォルダ自身は含まない）。</summary>
        public static bool IsUnder(string relativePath, string relativeDirectory)
        {
            string prefix = NormalizeRelative(relativeDirectory) + "\\";
            return NormalizeRelative(relativePath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 「文字列をパスとして扱えなかった」ことを表す例外か（不正な文字、未対応の形式、長すぎる、アクセスが許可されない形式）。
        /// ランチャーの設定ファイルなど、外部から来た文字列をパスにするときの失敗を見分けるために使う。
        /// </summary>
        public static bool IsInvalidPathError(Exception ex)
        {
            return ex is ArgumentException
                || ex is NotSupportedException
                || ex is PathTooLongException
                || ex is System.Security.SecurityException;
        }

        /// <summary>相対パスの親フォルダ（相対）を返す。ルート直下なら空文字。</summary>
        public static string ParentOf(string relativePath)
        {
            string normalized = NormalizeRelative(relativePath);
            int index = normalized.LastIndexOf('\\');
            return index < 0 ? string.Empty : normalized.Substring(0, index);
        }
    }
}
