using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 英語の書式（例:「BUY {0} MORE VAULT SLOTS」）から、ひな形の翻訳 ID を作る。
    /// <para>
    /// 翻訳データを作るツール（tools/ の Python スクリプト）と同じ規則で ID を作る。
    /// プラグイン本体では使わないが、テストで規則を確かめるため、ここに置いている。
    /// </para>
    /// <para>
    /// 「{名前}」または「{名前:書式}」（例: {0}, {1:N0}, {HERO}）を差し込み枠とみなし、それ以外を固定部分とする。
    /// 全体の前後の空白は取り除き、固定部分は CR を除いて大文字・小文字を区別しないハッシュ値にする。
    /// </para>
    /// </summary>
    public static class TemplateKey
    {
        /// <summary>
        /// 英語の書式からひな形の翻訳 ID を作る。
        /// </summary>
        /// <param name="english">英語の書式</param>
        /// <param name="id">作った翻訳 ID</param>
        /// <param name="error">作れなかった理由（成功時は空文字）</param>
        /// <returns>作れたら true</returns>
        public static bool TryCreate(string english, out string id, out string error)
        {
            id = string.Empty;
            if (english == null)
            {
                error = "書式がありません。";
                return false;
            }

            string text = TextKey.RemoveCarriageReturns(english);
            TextKey.TrimRange(text, out int start, out int end);

            var tokens = new List<string>();
            int literalStart = start;
            bool previousWasSlot = false;
            int position = start;
            while (position < end)
            {
                if (text[position] == '{' && TryReadSlot(text, position, end, out string name, out int next))
                {
                    if (position > literalStart)
                    {
                        tokens.Add(LiteralToken(text, literalStart, position - literalStart));
                        previousWasSlot = false;
                    }
                    if (previousWasSlot)
                    {
                        error = "差し込み枠が連続しています: " + english;
                        return false;
                    }
                    tokens.Add("{" + name + "}");
                    previousWasSlot = true;
                    position = next;
                    literalStart = next;
                    continue;
                }
                position++;
            }
            if (end > literalStart)
            {
                tokens.Add(LiteralToken(text, literalStart, end - literalStart));
            }

            int slots = 0;
            foreach (string token in tokens)
            {
                slots += token[0] == '{' ? 1 : 0;
            }
            if (slots == 0)
            {
                error = "差し込み枠がありません: " + english;
                return false;
            }
            if (slots == tokens.Count)
            {
                error = "固定部分がありません: " + english;
                return false;
            }

            var builder = new StringBuilder(TemplatePattern.IdPrefix);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(':');
                }
                builder.Append(tokens[i]);
            }
            id = builder.ToString();
            error = string.Empty;
            return true;
        }

        /// <summary>英語の書式からひな形の翻訳 ID を作る。作れなければ例外を投げる（テスト用）。</summary>
        public static string Create(string english)
        {
            if (!TryCreate(english, out string id, out string error))
            {
                throw new ArgumentException(error, nameof(english));
            }
            return id;
        }

        /// <summary>
        /// position の「{」から差し込み枠「{名前}」または「{名前:書式}」を読み取る。
        /// </summary>
        private static bool TryReadSlot(string text, int position, int end, out string name, out int next)
        {
            name = string.Empty;
            next = position;
            int close = text.IndexOf('}', position + 1);
            if (close < 0 || close >= end)
            {
                return false;
            }
            string inner = text.Substring(position + 1, close - position - 1);
            int colon = inner.IndexOf(':');
            string candidate = colon >= 0 ? inner.Substring(0, colon) : inner;
            if (!TemplatePattern.IsValidSlotName(candidate))
            {
                return false;
            }
            name = candidate;
            next = close + 1;
            return true;
        }

        /// <summary>固定部分を「文字数.ハッシュ値」の形にする。</summary>
        private static string LiteralToken(string text, int start, int length)
        {
            return length.ToString(CultureInfo.InvariantCulture) + "." + TextKey.FormatHash(TextKey.Hash(text, start, length));
        }
    }
}
