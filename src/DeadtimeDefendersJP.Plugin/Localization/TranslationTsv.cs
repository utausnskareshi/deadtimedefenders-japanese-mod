using System;
using System.Collections.Generic;
using System.Text;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 翻訳データの 1 行（翻訳 ID と日本語訳）。
    /// </summary>
    public sealed class TranslationEntry
    {
        /// <summary>翻訳データの 1 行を作る。</summary>
        /// <param name="id">翻訳 ID（"x…" は完全一致、"t:…" はひな形）</param>
        /// <param name="text">日本語訳（エスケープは解除済み）</param>
        /// <param name="source">読み込み元のファイル名（エラー表示用）</param>
        /// <param name="line">読み込み元の行番号（1 始まり、エラー表示用）</param>
        public TranslationEntry(string id, string text, string source, int line)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Text = text ?? throw new ArgumentNullException(nameof(text));
            Source = source ?? string.Empty;
            Line = line;
        }

        /// <summary>翻訳 ID。</summary>
        public string Id { get; }

        /// <summary>日本語訳。</summary>
        public string Text { get; }

        /// <summary>読み込み元のファイル名。</summary>
        public string Source { get; }

        /// <summary>読み込み元の行番号（1 始まり）。</summary>
        public int Line { get; }

        /// <summary>エラー表示用の「ファイル名:行番号」。</summary>
        public string Location => Source + ":" + Line;
    }

    /// <summary>
    /// 翻訳データ（TSV 形式）の読み取り。
    /// <para>
    /// 形式: 1 行に「翻訳 ID ⇥ 日本語訳 ⇥ メモ」をタブ区切りで書く（メモは省略可）。
    /// 改行は LF・CRLF・CR のどれでもよい（翻訳データを作る Python の道具と同じ読み方）。
    /// 4 列以上ある行（訳の中に生のタブがある場合など）は、訳が途中で切れているおそれがあるので、報告して読み飛ばす。
    /// 先頭が # の行はコメント、空行は無視する。先頭の列が "id" の行は見出しとして読み飛ばす。
    /// 日本語訳の中の \n は改行、\t はタブ、\\ は \ そのものを表す。
    /// 日本語訳が空の行は「未翻訳」として読み飛ばす。
    /// </para>
    /// </summary>
    public static class TranslationTsv
    {
        /// <summary>
        /// TSV の内容を読み取り、翻訳データの行の一覧を返す。
        /// 書式の誤りがあっても例外にはせず、その行を飛ばして <paramref name="issues"/> に理由を追加する
        /// （1 行の誤りで翻訳全体が使えなくなるのを避けるため）。
        /// </summary>
        /// <param name="content">TSV ファイルの内容</param>
        /// <param name="source">ファイル名（エラー表示用）</param>
        /// <param name="issues">見つかった問題の説明を追加する先</param>
        public static IReadOnlyList<TranslationEntry> Parse(string content, string source, ICollection<string> issues)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            var entries = new List<TranslationEntry>();
            // LF・CRLF・CR のどれも 1 つの改行として分ける（CRLF を先に試すので、CRLF が 2 つの改行にはならない）。
            // CR だけの改行のファイルを LF だけで分けると、ファイル全体が 1 行になり、先頭がコメントなら黙って全部読み飛ばされるため。
            string[] lines = content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            for (int index = 0; index < lines.Length; index++)
            {
                int lineNumber = index + 1;
                string line = lines[index];

                // 先頭行の BOM（UTF-8 の目印）を取り除く
                if (index == 0 && line.Length > 0 && line[0] == '﻿')
                {
                    line = line.Substring(1);
                }

                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                // 「ID ⇥ 訳 ⇥ メモ」に分ける
                string[] fields = line.Split('\t');
                string id = fields[0].Trim();
                if (id.Length == 0)
                {
                    issues.Add(source + ":" + lineNumber + ": 翻訳 ID が空です。");
                    continue;
                }
                if (string.Equals(id, "id", StringComparison.OrdinalIgnoreCase))
                {
                    // 見出し行
                    continue;
                }
                if (fields.Length < 2)
                {
                    issues.Add(source + ":" + lineNumber + ": 日本語訳の列がありません（ID と訳はタブで区切ってください）。");
                    continue;
                }
                if (fields.Length > 3)
                {
                    // 訳の中に生のタブがあると、訳がそこで切れ、残りがメモの列に入ってしまう。切れた訳を表示しないよう読み飛ばす
                    issues.Add(source + ":" + lineNumber + ": 列が多すぎます（訳かメモの中にタブがあります。訳の中のタブは \\t と書いてください）。この行は使いません。");
                    continue;
                }

                string text = Unescape(fields[1]);
                if (text.Length == 0)
                {
                    // 未翻訳の行（訳を空欄にしておくと英語のまま表示される）
                    continue;
                }
                entries.Add(new TranslationEntry(id, text, source, lineNumber));
            }
            return entries;
        }

        /// <summary>
        /// 日本語訳の中のエスケープ（\n・\t・\\）を元の文字に戻す。
        /// それ以外の \ はそのまま残す（リッチテキストなどの文字を壊さないため）。
        /// </summary>
        public static string Unescape(string value)
        {
            if (value.IndexOf('\\') < 0)
            {
                return value;
            }
            var builder = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
                    char next = value[i + 1];
                    switch (next)
                    {
                        case 'n':
                            builder.Append('\n');
                            i++;
                            continue;
                        case 't':
                            builder.Append('\t');
                            i++;
                            continue;
                        case '\\':
                            builder.Append('\\');
                            i++;
                            continue;
                    }
                }
                builder.Append(c);
            }
            return builder.ToString();
        }

        /// <summary>
        /// 文字列を TSV の 1 セルに書ける形にする（<see cref="Unescape"/> の逆変換）。
        /// 翻訳データを書き出すツールやテストで使う。
        /// </summary>
        public static string Escape(string value)
        {
            return value
                .Replace("\\", "\\\\")
                .Replace("\r", string.Empty)
                .Replace("\n", "\\n")
                .Replace("\t", "\\t");
        }
    }
}
