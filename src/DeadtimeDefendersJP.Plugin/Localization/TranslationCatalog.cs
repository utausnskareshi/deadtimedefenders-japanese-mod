using System;
using System.Collections.Generic;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 翻訳データの索引。英語の文字列から日本語訳を引く。
    /// <para>
    /// 1. 完全一致: 文全体のハッシュ値で引く（大文字・小文字と前後の空白の違いは無視し、前後の空白は訳文にも残す）。
    /// 2. ひな形: 差し込み枠を含む書式に当てはめ、枠の中身を（訳せればさらに訳して）訳文に埋め込む。
    /// 3. どちらでも訳せず、前後にボタンのアイコン（&lt;sprite=…&gt;）が付いていれば、アイコンを除いた文言で 1. と 2. を試す。
    /// </para>
    /// 作成後は内容を変えない（読み取り専用）ので、複数の箇所から同時に使っても安全。
    /// </summary>
    public sealed class TranslationCatalog
    {
        /// <summary>画面の文字に対して試す深さ（ひな形の差し込み枠の中身を、さらに何段まで訳すか）。</summary>
        public const int DefaultDepth = 2;

        /// <summary>空の索引（翻訳データが読めなかったときに使う）。</summary>
        public static readonly TranslationCatalog Empty = new TranslationCatalog(
            new Dictionary<ulong, string>(),
            new Dictionary<(int, ulong), TemplatePattern[]>(),
            new int[0],
            new Dictionary<(int, ulong), TemplatePattern[]>(),
            new int[0],
            new TemplatePattern[0]);

        /// <summary>完全一致の訳（ハッシュ値 → 日本語訳）。</summary>
        private readonly Dictionary<ulong, string> _exact;

        /// <summary>先頭が固定部分のひな形（先頭の固定部分の (文字数, ハッシュ値) → 候補。具体的な順に並べ済み）。</summary>
        private readonly Dictionary<(int, ulong), TemplatePattern[]> _byFirstLiteral;

        /// <summary>_byFirstLiteral に登録した固定部分の文字数（重複なし・昇順）。</summary>
        private readonly int[] _firstLiteralLengths;

        /// <summary>先頭が差し込み枠で末尾が固定部分のひな形（末尾の固定部分で引く）。</summary>
        private readonly Dictionary<(int, ulong), TemplatePattern[]> _byLastLiteral;

        /// <summary>_byLastLiteral に登録した固定部分の文字数（重複なし・昇順）。</summary>
        private readonly int[] _lastLiteralLengths;

        /// <summary>先頭も末尾も差し込み枠のひな形（絞り込めないので全部試す。具体的な順に並べ済み）。</summary>
        private readonly TemplatePattern[] _floating;

        /// <summary>組み立て済みの索引から作る。外からは <see cref="Build"/> を使う。</summary>
        private TranslationCatalog(
            Dictionary<ulong, string> exact,
            Dictionary<(int, ulong), TemplatePattern[]> byFirstLiteral,
            int[] firstLiteralLengths,
            Dictionary<(int, ulong), TemplatePattern[]> byLastLiteral,
            int[] lastLiteralLengths,
            TemplatePattern[] floating)
        {
            _exact = exact;
            _byFirstLiteral = byFirstLiteral;
            _firstLiteralLengths = firstLiteralLengths;
            _byLastLiteral = byLastLiteral;
            _lastLiteralLengths = lastLiteralLengths;
            _floating = floating;
            int templates = floating.Length;
            foreach (TemplatePattern[] list in byFirstLiteral.Values)
            {
                templates += list.Length;
            }
            foreach (TemplatePattern[] list in byLastLiteral.Values)
            {
                templates += list.Length;
            }
            TemplateCount = templates;
        }

        /// <summary>完全一致の訳の数。</summary>
        public int ExactCount => _exact.Count;

        /// <summary>ひな形の訳の数。</summary>
        public int TemplateCount { get; }

        /// <summary>
        /// 翻訳データの行の一覧から索引を作る。
        /// 形式の誤りがある行は飛ばして <paramref name="issues"/> に理由を追加する。
        /// 同じ翻訳 ID が複数ある場合は後の行を使う（利用者が追加の TSV で上書きできるようにするため）。
        /// 訳文の前後の空白は取り除く（<see cref="TrimTranslation"/>）。
        /// </summary>
        public static TranslationCatalog Build(IEnumerable<TranslationEntry> entries, ICollection<string> issues)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }
            if (issues == null)
            {
                throw new ArgumentNullException(nameof(issues));
            }

            var exact = new Dictionary<ulong, string>();
            var exactLocations = new Dictionary<ulong, string>();
            var templates = new Dictionary<string, TemplatePattern>(StringComparer.Ordinal);
            var templateLocations = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (TranslationEntry entry in entries)
            {
                string id = entry.Id;
                if (id.Length == 17 && id[0] == TextKey.ExactIdPrefix)
                {
                    if (!TextKey.TryParseHash(id, 1, 16, out ulong hash))
                    {
                        issues.Add(entry.Location + ": 翻訳 ID「" + id + "」の 16 進数が正しくありません。");
                        continue;
                    }
                    if (exactLocations.TryGetValue(hash, out string? previous))
                    {
                        issues.Add(entry.Location + ": 翻訳 ID「" + id + "」が " + previous + " と重複しています（後の行を使います）。");
                    }
                    exact[hash] = TrimTranslation(entry.Text);
                    exactLocations[hash] = entry.Location;
                    continue;
                }

                if (id.StartsWith(TemplatePattern.IdPrefix, StringComparison.Ordinal))
                {
                    if (!TemplatePattern.TryCreate(id, TrimTranslation(entry.Text), out TemplatePattern? pattern, out string error))
                    {
                        issues.Add(entry.Location + ": " + error);
                        continue;
                    }
                    if (templateLocations.TryGetValue(id, out string? previous))
                    {
                        issues.Add(entry.Location + ": 翻訳 ID が " + previous + " と重複しています（後の行を使います）。");
                    }
                    templates[id] = pattern!;
                    templateLocations[id] = entry.Location;
                    continue;
                }

                issues.Add(entry.Location + ": 翻訳 ID「" + id + "」の形式が分かりません（\"x\" + 16 桁の 16 進数、または \"t:\" で始まるひな形）。");
            }

            // ひな形を、照合の手がかり（先頭・末尾の固定部分）ごとに分ける
            var byFirst = new Dictionary<(int, ulong), List<TemplatePattern>>();
            var byLast = new Dictionary<(int, ulong), List<TemplatePattern>>();
            var floating = new List<TemplatePattern>();
            foreach (TemplatePattern pattern in templates.Values)
            {
                if (pattern.StartsWithLiteral)
                {
                    AddTo(byFirst, pattern.FirstLiteral, pattern);
                }
                else if (pattern.EndsWithLiteral)
                {
                    AddTo(byLast, pattern.LastLiteral, pattern);
                }
                else
                {
                    floating.Add(pattern);
                }
            }

            return new TranslationCatalog(
                exact,
                Freeze(byFirst),
                LengthsOf(byFirst),
                Freeze(byLast),
                LengthsOf(byLast),
                SortBySpecificity(floating));
        }

        /// <summary>
        /// 英語の文字列を訳す。完全一致を先に試し、無ければひな形を試す。
        /// </summary>
        /// <param name="text">英語の文字列</param>
        /// <param name="translated">訳文（訳せなかった場合は元の文字列）</param>
        /// <returns>訳せたら true</returns>
        public bool TryTranslate(string text, out string translated)
        {
            return TryTranslate(text, DefaultDepth, out translated);
        }

        /// <summary>
        /// 完全一致だけで訳す（ひな形は使わない）。キーワードや固有名詞のような短い語に使う。
        /// </summary>
        public bool TryTranslateExact(string text, out string translated)
        {
            return TryTranslate(text, 0, out translated);
        }

        /// <summary>
        /// 英語の文字列を訳す。depth が 1 以上ならひな形も試し、差し込み枠の中身は depth - 1 で訳す。
        /// </summary>
        public bool TryTranslate(string text, int depth, out string translated)
        {
            return TryTranslate(text, depth, out translated, out _);
        }

        /// <summary>
        /// 英語の文字列を訳し、完全に訳せたかも返す。
        /// </summary>
        /// <param name="complete">
        /// 完全に訳せたら true（完全一致、または英字を含む差し込み枠の中身がすべて完全に訳せたひな形）。
        /// 訳せない英語が残る当てはめ（部分一致）や、訳せなかった場合は false。
        /// 外側のひな形は、枠の中身が部分一致なら自分も部分一致として扱う（内側の崩れた訳を、完全な当てはめとして採らないため）。
        /// </param>
        private bool TryTranslate(string text, int depth, out string translated, out bool complete)
        {
            translated = text;
            complete = false;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            string source = TextKey.RemoveCarriageReturns(text);
            TextKey.TrimRange(source, out int start, out int end);
            if (start == end)
            {
                return false;
            }

            if (_exact.TryGetValue(TextKey.Hash(source, start, end - start), out string? exact))
            {
                translated = Surround(source, start, end, exact);
                complete = true;
                return true;
            }

            if (depth > 0 && TemplateCount > 0)
            {
                // 具体的な（固定部分が長い）順に試し、英字を含む差し込み枠の中身がすべて訳せた当てはめを優先する。
                // 訳せない英語が枠に残る当てはめは、ほかに無いときだけ使う（そのうち最も具体的なもの）。
                // 例: 「Collect Top Hat」に「Collect {0} {1}」を当てると「Top」と「Hat」に分かれて訳せないが、
                // 「Collect {0}」なら「Top Hat」を訳せるので、こちらを使う。
                string? partial = null;
                foreach (TemplatePattern pattern in Candidates(source, start, end))
                {
                    if (TryApply(pattern, source, start, end, depth, out string body, out bool applied))
                    {
                        if (applied)
                        {
                            translated = Surround(source, start, end, body);
                            complete = true;
                            return true;
                        }
                        partial ??= body;
                    }
                }
                if (partial != null)
                {
                    translated = Surround(source, start, end, partial);
                    return true;
                }
            }

            // 前後にボタンのアイコンを付けて組み立てた文（「<sprite=24> RESET DEFAULTS」など）は、
            // アイコンを除いた文言を訳し、アイコンと間の空白は元のまま残す。
            // 除いた文言は前後にアイコンを持たないので、ここから先の呼び出しが繰り返されることはない。
            if (ButtonIconAffix.TryFindCore(source, start, end, out int coreStart, out int coreEnd)
                && TryTranslate(source.Substring(coreStart, coreEnd - coreStart), depth, out string core, out bool coreComplete))
            {
                translated = source.Substring(0, coreStart) + core + source.Substring(coreEnd);
                complete = coreComplete;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 1 つのひな形を当てはめて訳文を作る。
        /// 固定部分に英字が無いひな形は、差し込み枠の翻訳が 1 つも成功しなければ使わない。
        /// ボタンの絵の枠（{sprite}）は、中身がボタンの絵のタグだけのときに限って当てはまる（<see cref="ButtonIconAffix.IsSpriteTagsOnly"/>）。
        /// </summary>
        /// <param name="complete">英字を含む差し込み枠の中身が、すべて訳せたかどうか（訳せない英語が残る当てはめは弱い候補として扱う）</param>
        private bool TryApply(TemplatePattern pattern, string source, int start, int end, int depth, out string body, out bool complete)
        {
            body = string.Empty;
            complete = true;
            int[] slotStarts = new int[pattern.SlotCount];
            int[] slotEnds = new int[pattern.SlotCount];
            if (!pattern.TryMatch(source, start, end, slotStarts, slotEnds))
            {
                return false;
            }

            var values = new string[pattern.SlotCount];
            bool anySlotTranslated = false;
            for (int i = 0; i < values.Length; i++)
            {
                string value = source.Substring(slotStarts[i], slotEnds[i] - slotStarts[i]);
                if (string.Equals(pattern.SlotNameAt(i), TemplatePattern.SpriteSlotName, StringComparison.Ordinal)
                    && !ButtonIconAffix.IsSpriteTagsOnly(value))
                {
                    return false;
                }

                if (!TextClassifier.ShouldTranslate(value))
                {
                    values[i] = value;
                }
                else if (TryTranslate(value, depth - 1, out string slotTranslated, out bool slotComplete))
                {
                    values[i] = slotTranslated;
                    anySlotTranslated = true;
                    if (!slotComplete)
                    {
                        // 枠の中身が部分一致（訳せない英語が残る）なら、この当てはめも部分一致として扱う
                        complete = false;
                    }
                }
                else
                {
                    values[i] = value;
                    complete = false;
                }
            }

            if (!anySlotTranslated && !pattern.LiteralsContainLetters(source, start, end, slotStarts, slotEnds))
            {
                return false;
            }
            body = pattern.Render(values);
            return true;
        }

        /// <summary>
        /// 当てはまる可能性のあるひな形を、具体的な（固定部分が長い）順に返す。
        /// </summary>
        private IEnumerable<TemplatePattern> Candidates(string source, int start, int end)
        {
            int length = end - start;
            var found = new List<TemplatePattern>();
            foreach (int literalLength in _firstLiteralLengths)
            {
                if (literalLength >= length)
                {
                    break;
                }
                if (_byFirstLiteral.TryGetValue((literalLength, TextKey.Hash(source, start, literalLength)), out TemplatePattern[]? list))
                {
                    found.AddRange(list);
                }
            }
            foreach (int literalLength in _lastLiteralLengths)
            {
                if (literalLength >= length)
                {
                    break;
                }
                if (_byLastLiteral.TryGetValue((literalLength, TextKey.Hash(source, end - literalLength, literalLength)), out TemplatePattern[]? list))
                {
                    found.AddRange(list);
                }
            }
            found.AddRange(_floating);
            return found.Count > 1 ? SortBySpecificity(found) : (IEnumerable<TemplatePattern>)found;
        }

        /// <summary>元の文字列の前後の空白を、訳文の前後に付け直す。</summary>
        private static string Surround(string source, int start, int end, string body)
        {
            if (start == 0 && end == source.Length)
            {
                return body;
            }
            return source.Substring(0, start) + body + source.Substring(end);
        }

        /// <summary>
        /// 訳文の前後の ASCII の空白（改行を含む）を取り除く。
        /// 照合では原文の前後の空白を除いて比べ、訳文の前後に付け直す（<see cref="Surround"/>）ため、訳文自体が前後に空白を持つと二重になる
        /// （原文が改行で終わり、訳も「\n」で終わっていると、空行が 1 つ増える）。
        /// 空白だけの訳は、取り除くと何も表示されなくなるので、そのまま使う。
        /// </summary>
        private static string TrimTranslation(string text)
        {
            TextKey.TrimRange(text, out int start, out int end);
            if (start == end || (start == 0 && end == text.Length))
            {
                return text;
            }
            return text.Substring(start, end - start);
        }

        /// <summary>手がかり（固定部分の文字数とハッシュ値）ごとの一覧に、ひな形を追加する。</summary>
        private static void AddTo(Dictionary<(int, ulong), List<TemplatePattern>> map, (int Length, ulong Hash) key, TemplatePattern pattern)
        {
            if (!map.TryGetValue(key, out List<TemplatePattern>? list))
            {
                list = new List<TemplatePattern>();
                map.Add(key, list);
            }
            list.Add(pattern);
        }

        /// <summary>手がかりごとの一覧を、具体的な順に並べた配列にして固定する（作成後は変更しないため）。</summary>
        private static Dictionary<(int, ulong), TemplatePattern[]> Freeze(Dictionary<(int, ulong), List<TemplatePattern>> map)
        {
            var frozen = new Dictionary<(int, ulong), TemplatePattern[]>(map.Count);
            foreach (KeyValuePair<(int, ulong), List<TemplatePattern>> pair in map)
            {
                frozen.Add(pair.Key, SortBySpecificity(pair.Value));
            }
            return frozen;
        }

        /// <summary>手がかりに使われている固定部分の文字数を、重複なしの昇順で返す（照合のときに短い順に試すため）。</summary>
        private static int[] LengthsOf(Dictionary<(int, ulong), List<TemplatePattern>> map)
        {
            var lengths = new SortedSet<int>();
            foreach ((int, ulong) key in map.Keys)
            {
                lengths.Add(key.Item1);
            }
            var result = new int[lengths.Count];
            lengths.CopyTo(result);
            return result;
        }

        /// <summary>固定部分が長い順（同じなら元の順）に並べた配列を返す。</summary>
        private static TemplatePattern[] SortBySpecificity(List<TemplatePattern> patterns)
        {
            var indexed = new List<KeyValuePair<int, TemplatePattern>>(patterns.Count);
            for (int i = 0; i < patterns.Count; i++)
            {
                indexed.Add(new KeyValuePair<int, TemplatePattern>(i, patterns[i]));
            }
            indexed.Sort((a, b) =>
            {
                int bySpecificity = b.Value.LiteralLength.CompareTo(a.Value.LiteralLength);
                return bySpecificity != 0 ? bySpecificity : a.Key.CompareTo(b.Key);
            });
            var result = new TemplatePattern[indexed.Count];
            for (int i = 0; i < indexed.Count; i++)
            {
                result[i] = indexed[i].Value;
            }
            return result;
        }
    }
}
