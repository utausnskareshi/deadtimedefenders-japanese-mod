using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// ひな形（差し込み枠を含む文）の翻訳 1 件。
    /// <para>
    /// ゲームは「BUY {0} MORE VAULT SLOTS」のような書式に数値や名前を差し込んでから画面に表示する。
    /// 差し込み後の文は無数にあるため、書式の「固定部分」だけを照合し、「差し込み枠」の中身はそのまま（または別途翻訳して）訳文に埋め込む。
    /// </para>
    /// <para>
    /// 翻訳 ID の形式: "t:" の後に部品を ":" 区切りで並べる。
    /// 固定部分は「文字数.ハッシュ値（16 桁の 16 進数）」、差し込み枠は「{名前}」で表す。
    /// 例: 英語の書式「BUY {0} MORE VAULT SLOTS」→ "t:4.xxxxxxxxxxxxxxxx:{0}:17.xxxxxxxxxxxxxxxx"
    /// 日本語訳では差し込み枠を「{0}」のように名前で参照する（例:「保管庫の枠をあと{0}個購入」）。
    /// </para>
    /// </summary>
    public sealed class TemplatePattern
    {
        /// <summary>ひな形の翻訳 ID の接頭辞。</summary>
        public const string IdPrefix = "t:";

        /// <summary>
        /// 固定部分の文字数（1 つの部品と、ひな形全体の合計）の上限。画面に表示する文はこれよりずっと短い。
        /// 上限が無いと、手で書いた ID の大きな数で照合の計算が桁あふれし、表示のたびに例外になったり空回りしたりする。
        /// </summary>
        public const int MaxLiteralLength = 65535;

        /// <summary>部品（固定部分または差し込み枠）。</summary>
        private readonly Part[] _parts;

        /// <summary>差し込み枠の名前（出てくる順）。</summary>
        private readonly string[] _slotNames;

        /// <summary>日本語訳を「固定の文字列」と「差し込み枠の番号」の並びに分解したもの。</summary>
        private readonly OutputPiece[] _output;

        /// <summary>検証済みの部品から作る。外からは <see cref="TryCreate"/> を使う。</summary>
        /// <param name="id">翻訳 ID</param>
        /// <param name="parts">部品（固定部分と差し込み枠が交互に並んだもの）</param>
        /// <param name="slotNames">差し込み枠の名前（出てくる順）</param>
        /// <param name="output">分解済みの日本語訳</param>
        private TemplatePattern(string id, Part[] parts, string[] slotNames, OutputPiece[] output)
        {
            Id = id;
            _parts = parts;
            _slotNames = slotNames;
            _output = output;
            int literalLength = 0;
            foreach (Part part in parts)
            {
                literalLength += part.IsSlot ? 0 : part.Length;
            }
            LiteralLength = literalLength;
        }

        /// <summary>翻訳 ID。</summary>
        public string Id { get; }

        /// <summary>固定部分の文字数の合計。複数のひな形が当てはまるときは、これが長い（＝より具体的な）ものを優先する。</summary>
        public int LiteralLength { get; }

        /// <summary>差し込み枠の数。</summary>
        public int SlotCount => _slotNames.Length;

        /// <summary>
        /// ボタンの絵を差し込む枠の名前。ゲームは書式の「{sprite}」を、操作機器に合わせたボタンの絵のタグ
        /// （「&lt;sprite=12&gt;」「&lt;sprite=3&gt;+&lt;sprite=4&gt;」など）に置き換えてから表示する（ControlImageReplace.GetSpriteMapping）。
        /// </summary>
        public const string SpriteSlotName = "sprite";

        /// <summary>差し込み枠の名前（0 から数えて <paramref name="index"/> 番目）。</summary>
        public string SlotNameAt(int index)
        {
            return _slotNames[index];
        }

        /// <summary>先頭が固定部分かどうか（先頭の固定部分で候補を絞り込むのに使う）。</summary>
        public bool StartsWithLiteral => !_parts[0].IsSlot;

        /// <summary>末尾が固定部分かどうか（末尾の固定部分で候補を絞り込むのに使う）。</summary>
        public bool EndsWithLiteral => !_parts[_parts.Length - 1].IsSlot;

        /// <summary>先頭の固定部分の（文字数, ハッシュ値）。<see cref="StartsWithLiteral"/> のときだけ意味を持つ。</summary>
        public (int Length, ulong Hash) FirstLiteral => (_parts[0].Length, _parts[0].Hash);

        /// <summary>末尾の固定部分の（文字数, ハッシュ値）。<see cref="EndsWithLiteral"/> のときだけ意味を持つ。</summary>
        public (int Length, ulong Hash) LastLiteral => (_parts[_parts.Length - 1].Length, _parts[_parts.Length - 1].Hash);

        /// <summary>
        /// 翻訳 ID と日本語訳から、ひな形の翻訳を作る。
        /// </summary>
        /// <param name="id">"t:" で始まる翻訳 ID</param>
        /// <param name="text">日本語訳（差し込み枠を {名前} で参照する）</param>
        /// <param name="pattern">作ったひな形</param>
        /// <param name="error">失敗した理由（成功時は空文字）</param>
        /// <returns>作れたら true</returns>
        public static bool TryCreate(string id, string text, out TemplatePattern? pattern, out string error)
        {
            pattern = null;
            if (id == null || !id.StartsWith(IdPrefix, StringComparison.Ordinal))
            {
                error = "ひな形の翻訳 ID は \"" + IdPrefix + "\" で始まる必要があります。";
                return false;
            }
            if (text == null)
            {
                error = "日本語訳がありません。";
                return false;
            }

            string[] tokens = id.Substring(IdPrefix.Length).Split(':');
            var parts = new List<Part>(tokens.Length);
            var slotNames = new List<string>();
            foreach (string token in tokens)
            {
                if (token.Length >= 3 && token[0] == '{' && token[token.Length - 1] == '}')
                {
                    string name = token.Substring(1, token.Length - 2);
                    if (!IsValidSlotName(name))
                    {
                        error = "差し込み枠の名前「" + name + "」に使えない文字があります（英数字と _ のみ）。";
                        return false;
                    }
                    if (parts.Count > 0 && parts[parts.Count - 1].IsSlot)
                    {
                        error = "差し込み枠が連続しています（区切りの固定部分がないと、どこで分けるか決められません）。";
                        return false;
                    }
                    parts.Add(Part.Slot());
                    slotNames.Add(name);
                    continue;
                }

                if (!TryParseLiteral(token, out Part literal))
                {
                    error = "部品「" + token + "」の形式が正しくありません（「文字数.16桁の16進数」（文字数は 1〜"
                        + MaxLiteralLength.ToString(CultureInfo.InvariantCulture) + "）または「{名前}」）。";
                    return false;
                }
                if (parts.Count > 0 && !parts[parts.Count - 1].IsSlot)
                {
                    error = "固定部分が連続しています（1 つにまとめてください）。";
                    return false;
                }
                parts.Add(literal);
            }

            if (slotNames.Count == 0)
            {
                error = "差し込み枠がありません（枠のない文は完全一致の翻訳 ID \"x…\" を使ってください）。";
                return false;
            }
            if (slotNames.Count == parts.Count)
            {
                error = "固定部分がありません。";
                return false;
            }

            long totalLiteralLength = 0;
            foreach (Part part in parts)
            {
                totalLiteralLength += part.Length;
            }
            if (totalLiteralLength > MaxLiteralLength)
            {
                error = "固定部分の文字数の合計が多すぎます（" + MaxLiteralLength.ToString(CultureInfo.InvariantCulture) + " 以下）。";
                return false;
            }

            // 道具が出す正規の形（文字数は 0 で始めない 10 進数、ハッシュ値は小文字の 16 進数）と違う ID は使わない。
            // 重複は ID の文字列で調べるため、同じひな形を別の書き方（大文字の 16 進数など）で書くと重複と分からず、
            // 「後の行が勝つ」の決まりどおりにならないため。
            string canonical = CanonicalId(parts, slotNames);
            if (!string.Equals(canonical, id, StringComparison.Ordinal))
            {
                error = "ひな形の翻訳 ID「" + id + "」が正規の形ではありません（正しくは「" + canonical + "」）。";
                return false;
            }

            OutputPiece[] output = CompileOutput(text, slotNames);
            pattern = new TemplatePattern(id, parts.ToArray(), slotNames.ToArray(), output);
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 文字列の [start, end) の範囲がこのひな形に当てはまるか調べ、当てはまれば差し込み枠の範囲を返す。
        /// 呼び出し側で CR を取り除き、前後の空白を除いた範囲を渡すこと。
        /// </summary>
        /// <param name="text">照合する文字列</param>
        /// <param name="start">照合範囲の先頭</param>
        /// <param name="end">照合範囲の末尾の次</param>
        /// <param name="slotStarts">差し込み枠の先頭位置（<see cref="SlotCount"/> 個以上の配列）</param>
        /// <param name="slotEnds">差し込み枠の末尾の次の位置（<see cref="SlotCount"/> 個以上の配列）</param>
        public bool TryMatch(string text, int start, int end, int[] slotStarts, int[] slotEnds)
        {
            if (slotStarts.Length < SlotCount || slotEnds.Length < SlotCount)
            {
                throw new ArgumentException("差し込み枠の位置を受け取る配列が短すぎます。");
            }
            if (end - start < LiteralLength + SlotCount)
            {
                // 差し込み枠は 1 文字以上なので、「固定部分の合計 + 枠の数」より短い文字列は当てはまらない
                return false;
            }
            return MatchFrom(text, 0, start, end, 0, slotStarts, slotEnds);
        }

        /// <summary>
        /// 照合済みの範囲のうち、固定部分（差し込み枠以外）に英字が含まれるかどうか。
        /// 「{0} ({1})」のような英字を含まないひな形は、差し込み枠の翻訳が 1 つも成功しなければ使わない（誤訳の防止）。
        /// </summary>
        public bool LiteralsContainLetters(string text, int start, int end, int[] slotStarts, int[] slotEnds)
        {
            int position = start;
            for (int slot = 0; slot <= SlotCount; slot++)
            {
                int literalEnd = slot < SlotCount ? slotStarts[slot] : end;
                for (int i = position; i < literalEnd; i++)
                {
                    if (TextClassifier.IsAsciiLetter(text[i]))
                    {
                        return true;
                    }
                }
                if (slot < SlotCount)
                {
                    position = slotEnds[slot];
                }
            }
            return false;
        }

        /// <summary>
        /// 日本語訳に差し込み枠の中身を埋め込んだ文字列を作る。
        /// </summary>
        /// <param name="slotValues">差し込み枠の中身（<see cref="SlotCount"/> 個、出てくる順）</param>
        public string Render(IReadOnlyList<string> slotValues)
        {
            if (slotValues.Count < SlotCount)
            {
                throw new ArgumentException("差し込み枠の中身が足りません。");
            }
            var builder = new StringBuilder();
            foreach (OutputPiece piece in _output)
            {
                if (piece.SlotIndex >= 0)
                {
                    builder.Append(slotValues[piece.SlotIndex]);
                }
                else
                {
                    builder.Append(piece.Text);
                }
            }
            return builder.ToString();
        }

        /// <summary>
        /// 部品を順に照合する。途中の固定部分は、差し込み枠の後ろで最も左に出てくる位置で区切る。
        /// <para>
        /// 差し込み枠は 1 文字以上の任意の文字列なので、後ろの部品は始まる位置が左ほど当てはまりやすい
        /// （ある位置から当てはまるなら、それより左から始めても枠を伸ばせば当てはまる）。
        /// そのため最も左の出現で当てはまらなければ、それより右の出現でも当てはまらず、試し直す必要は無い。
        /// </para>
        /// </summary>
        private bool MatchFrom(string text, int partIndex, int position, int end, int slotIndex, int[] slotStarts, int[] slotEnds)
        {
            if (partIndex == _parts.Length)
            {
                return position == end;
            }

            Part part = _parts[partIndex];
            if (!part.IsSlot)
            {
                // 固定部分がここに来るのは先頭の部品だけ（差し込み枠の後ろの固定部分は下の分岐でまとめて照合する）
                if (position + part.Length > end || !LiteralAt(text, position, part))
                {
                    return false;
                }
                return MatchFrom(text, partIndex + 1, position + part.Length, end, slotIndex, slotStarts, slotEnds);
            }

            slotStarts[slotIndex] = position;
            if (partIndex == _parts.Length - 1)
            {
                // 末尾の差し込み枠: 残り全部（1 文字以上）
                if (position >= end)
                {
                    return false;
                }
                slotEnds[slotIndex] = end;
                return true;
            }

            // 差し込み枠の後ろには必ず固定部分がある（連続した枠は作成時に拒否している）
            Part next = _parts[partIndex + 1];
            if (partIndex + 1 == _parts.Length - 1)
            {
                // 末尾の固定部分: 文字列の末尾に一致する必要がある
                int literalStart = end - next.Length;
                if (literalStart <= position || !LiteralAt(text, literalStart, next))
                {
                    return false;
                }
                slotEnds[slotIndex] = literalStart;
                return true;
            }

            // 途中の固定部分: 最も左の出現位置で区切る（差し込み枠は 1 文字以上。右の出現を試し直さない理由は上の説明を参照）
            for (int candidate = position + 1; candidate + next.Length <= end; candidate++)
            {
                if (LiteralAt(text, candidate, next))
                {
                    slotEnds[slotIndex] = candidate;
                    return MatchFrom(text, partIndex + 2, candidate + next.Length, end, slotIndex + 1, slotStarts, slotEnds);
                }
            }
            return false;
        }

        /// <summary>文字列の position から固定部分が一致するかどうか（ハッシュ値で比べる）。</summary>
        private static bool LiteralAt(string text, int position, Part literal)
        {
            return TextKey.Hash(text, position, literal.Length) == literal.Hash;
        }

        /// <summary>部品から、正規の形のひな形の翻訳 ID を組み立てる（<see cref="TemplateKey"/> が作る形と同じ）。</summary>
        private static string CanonicalId(List<Part> parts, List<string> slotNames)
        {
            var tokens = new List<string>(parts.Count);
            int slotIndex = 0;
            foreach (Part part in parts)
            {
                tokens.Add(part.IsSlot
                    ? "{" + slotNames[slotIndex++] + "}"
                    : part.Length.ToString(CultureInfo.InvariantCulture) + "." + TextKey.FormatHash(part.Hash));
            }
            return IdPrefix + string.Join(":", tokens.ToArray());
        }

        /// <summary>「文字数.ハッシュ値」の形式の固定部分を読み取る（文字数は 1〜<see cref="MaxLiteralLength"/>）。</summary>
        private static bool TryParseLiteral(string token, out Part literal)
        {
            literal = default;
            int dot = token.IndexOf('.');
            if (dot <= 0)
            {
                return false;
            }
            if (!int.TryParse(token.Substring(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out int length)
                || length <= 0
                || length > MaxLiteralLength)
            {
                return false;
            }
            if (!TextKey.TryParseHash(token, dot + 1, token.Length - dot - 1, out ulong hash))
            {
                return false;
            }
            literal = Part.Literal(length, hash);
            return true;
        }

        /// <summary>差し込み枠の名前に使える文字（英数字と _）だけでできているか。</summary>
        public static bool IsValidSlotName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            foreach (char c in name)
            {
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 日本語訳を「固定の文字列」と「差し込み枠の番号」の並びに分解する。
        /// 「{0:N0}」のような書式付きの参照も、名前（「:」より前）が差し込み枠の名前なら、その枠の参照として扱う
        /// （差し込む中身はゲームが書式を当てた後の文字列なので、書式はそのまま捨ててよい。翻訳の QA も同じ解釈で確かめている）。
        /// ひな形にない名前の {…} は、ゲーム側が後で置き換える目印かもしれないので、そのまま文字として残す。
        /// </summary>
        private static OutputPiece[] CompileOutput(string text, IList<string> slotNames)
        {
            var pieces = new List<OutputPiece>();
            var literal = new StringBuilder();
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '{')
                {
                    int close = text.IndexOf('}', i + 1);
                    if (close > i + 1)
                    {
                        string name = text.Substring(i + 1, close - i - 1);
                        int colon = name.IndexOf(':');
                        int slot = slotNames.IndexOf(colon > 0 ? name.Substring(0, colon) : name);
                        if (slot >= 0)
                        {
                            if (literal.Length > 0)
                            {
                                pieces.Add(OutputPiece.Literal(literal.ToString()));
                                literal.Clear();
                            }
                            pieces.Add(OutputPiece.Slot(slot));
                            i = close + 1;
                            continue;
                        }
                    }
                }
                literal.Append(text[i]);
                i++;
            }
            if (literal.Length > 0)
            {
                pieces.Add(OutputPiece.Literal(literal.ToString()));
            }
            return pieces.ToArray();
        }

        /// <summary>ひな形の部品。差し込み枠なら IsSlot、固定部分なら文字数とハッシュ値を持つ。</summary>
        private readonly struct Part
        {
            /// <summary>値から作る。外からは <see cref="Slot"/> と <see cref="Literal"/> を使う。</summary>
            private Part(bool isSlot, int length, ulong hash)
            {
                IsSlot = isSlot;
                Length = length;
                Hash = hash;
            }

            /// <summary>差し込み枠かどうか（false なら固定部分）。</summary>
            public bool IsSlot { get; }

            /// <summary>固定部分の文字数（差し込み枠は 0）。</summary>
            public int Length { get; }

            /// <summary>固定部分のハッシュ値（<see cref="TextKey.Hash(string, int, int)"/> の値。差し込み枠は 0）。</summary>
            public ulong Hash { get; }

            /// <summary>差し込み枠の部品を作る。</summary>
            public static Part Slot() => new Part(true, 0, 0);

            /// <summary>固定部分の部品を作る。</summary>
            public static Part Literal(int length, ulong hash) => new Part(false, length, hash);
        }

        /// <summary>訳文の部品。SlotIndex が 0 以上なら差し込み枠、-1 なら固定の文字列。</summary>
        private readonly struct OutputPiece
        {
            /// <summary>値から作る。外からは <see cref="Literal"/> と <see cref="Slot"/> を使う。</summary>
            private OutputPiece(string text, int slotIndex)
            {
                Text = text;
                SlotIndex = slotIndex;
            }

            /// <summary>固定の文字列（差し込み枠なら空文字）。</summary>
            public string Text { get; }

            /// <summary>差し込み枠の番号（出てくる順に 0 から）。固定の文字列なら -1。</summary>
            public int SlotIndex { get; }

            /// <summary>固定の文字列の部品を作る。</summary>
            public static OutputPiece Literal(string text) => new OutputPiece(text, -1);

            /// <summary>差し込み枠の部品を作る。</summary>
            public static OutputPiece Slot(int index) => new OutputPiece(string.Empty, index);
        }
    }
}
