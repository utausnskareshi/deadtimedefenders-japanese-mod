using System.Collections.Generic;
using System.Text;

namespace DeadtimeDefendersJP.Core.Presentation
{
    /// <summary>
    /// 画面向けに書いた文を、コマンドラインの出力向けに直す（純粋関数）。
    ///
    /// 状態や結果の文は画面とコマンドラインで共通にしてあり、操作の名前を画面のボタンと同じ「元に戻す」などで書いている。
    /// コマンドラインにはボタンが無いので、対応するオプション名（--restore など）に置き換える。
    /// </summary>
    public static class CommandLineText
    {
        /// <summary>操作の名前と、コマンドラインのオプション名の対応。</summary>
        private static readonly KeyValuePair<string, string>[] Operations =
        {
            new KeyValuePair<string, string>("「日本語化する」", "--apply"),
            new KeyValuePair<string, string>("「元に戻す」", "--restore"),
            new KeyValuePair<string, string>("「修復する」", "--repair"),
            new KeyValuePair<string, string>("「更新する」", "--repair"),
        };

        /// <summary>
        /// 文に含まれる操作の名前（「元に戻す」など）を、コマンドラインのオプション名に置き換える。
        /// 日本語の文の中で英字の語が読みやすいよう、前後が句読点や括弧・行の端でなければ半角の空白を挟む。
        /// </summary>
        public static string ForConsole(string message)
        {
            string result = message;
            foreach (KeyValuePair<string, string> operation in Operations)
            {
                result = ReplaceWithSpacing(result, operation.Key, operation.Value);
            }

            return result;
        }

        /// <summary><paramref name="text"/> の中の <paramref name="oldValue"/> をすべて <paramref name="newValue"/> にし、前後に必要なら空白を挟む。</summary>
        private static string ReplaceWithSpacing(string text, string oldValue, string newValue)
        {
            StringBuilder result = new StringBuilder();
            int start = 0;
            int index;
            while ((index = text.IndexOf(oldValue, start, System.StringComparison.Ordinal)) >= 0)
            {
                result.Append(text, start, index - start);
                int after = index + oldValue.Length;
                if (index > 0 && NeedsSpace(text[index - 1]))
                {
                    result.Append(' ');
                }

                result.Append(newValue);
                if (after < text.Length && NeedsSpace(text[after]))
                {
                    result.Append(' ');
                }

                start = after;
            }

            result.Append(text, start, text.Length - start);
            return result.ToString();
        }

        /// <summary>英字の語との間に空白を挟むべき文字か（空白・句読点・括弧・改行の隣には挟まない）。</summary>
        private static bool NeedsSpace(char neighbor)
        {
            return !char.IsWhiteSpace(neighbor) && "、。，．（）「」『』：:,.()".IndexOf(neighbor) < 0;
        }
    }
}
