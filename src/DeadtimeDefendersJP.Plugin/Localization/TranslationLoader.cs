using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// フォルダ内の翻訳データ（*.tsv）をまとめて読み込み、翻訳の索引を作る。
    /// </summary>
    public static class TranslationLoader
    {
        /// <summary>不正なバイトを例外にする UTF-8（BOM は付けない）。</summary>
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        /// <summary>
        /// フォルダ内の *.tsv をファイル名の順（大文字・小文字を区別しない序数順）に読み込む。
        /// 同じ翻訳 ID は後に読んだファイルの訳が優先される。
        /// 読めないファイルや書式の誤りは <paramref name="issues"/> に記録し、読めた分だけで索引を作る。
        /// </summary>
        /// <param name="directory">翻訳データのフォルダ</param>
        /// <param name="issues">見つかった問題の説明を追加する先</param>
        /// <param name="fileCount">読み込めたファイルの数</param>
        public static TranslationCatalog LoadDirectory(string directory, ICollection<string> issues, out int fileCount)
        {
            if (directory == null)
            {
                throw new ArgumentNullException(nameof(directory));
            }
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            fileCount = 0;
            if (!Directory.Exists(directory))
            {
                issues.Add("翻訳データのフォルダが見つかりません: " + directory);
                return TranslationCatalog.Empty;
            }

            string[] files = SelectTranslationFiles(Directory.GetFiles(directory, "*.tsv", SearchOption.TopDirectoryOnly));

            var entries = new List<TranslationEntry>();
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                string content;
                try
                {
                    content = DecodeUtf8Strict(File.ReadAllBytes(file));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
                {
                    issues.Add(name + ": 読み込めませんでした（UTF-8 の TSV か確認してください）: " + ex.Message);
                    continue;
                }
                entries.AddRange(TranslationTsv.Parse(content, name, issues));
                fileCount++;
            }
            return TranslationCatalog.Build(entries, issues);
        }

        /// <summary>
        /// ファイルの一覧から、拡張子がちょうど「.tsv」のものだけを選び、ファイル名の順（大文字・小文字を区別しない序数順）に並べる（純粋関数）。
        /// .NET Framework の Directory.GetFiles の「*.tsv」は、拡張子が 3 文字のパターンを 8.3 形式の名前とも照合するため、
        /// 「10_data.tsv~」「10_data.tsvbak」のような控えのファイルにも一致し、本物より後に読まれて古い訳で上書きしてしまう。
        /// </summary>
        /// <param name="files">ファイルのパスの一覧</param>
        public static string[] SelectTranslationFiles(IEnumerable<string> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            var selected = new List<string>();
            foreach (string file in files)
            {
                if (string.Equals(Path.GetExtension(file), ".tsv", StringComparison.OrdinalIgnoreCase))
                {
                    selected.Add(file);
                }
            }
            string[] result = selected.ToArray();
            Array.Sort(result, StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>
        /// バイト列を UTF-8 として厳格に読む（不正なバイトは <see cref="DecoderFallbackException"/>）。先頭の BOM は取り除く。
        /// File.ReadAllText（StreamReader）は BOM を見つけると置換ありの UTF-8 に切り替えるため、
        /// BOM 付きのファイルでは不正なバイトが例外にならず「�」に化けて読み込まれてしまう。そのため自分で変換する。
        /// </summary>
        /// <param name="bytes">ファイルの内容</param>
        public static string DecodeUtf8Strict(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
        }
    }
}
