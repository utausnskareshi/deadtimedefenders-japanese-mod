using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// このツールのバージョン表記（例: 1.0.0、1.1.0-beta）の比較（純粋関数）。
    /// 適用記録に残った版と、いま動いているツールの版を比べ、新しい版で適用された状態を古い版で「更新」しないために使う。
    /// </summary>
    public static class ToolVersion
    {
        /// <summary>
        /// <paramref name="recorded"/> が <paramref name="current"/> より新しい版か。
        /// 比べるのは「-」「+」や空白より前の数字の部分だけで（1.1.0-beta と 1.1.0 は同じ版とみなす）、
        /// 桁の少ない方は 0 で補う（1.1 と 1.1.0 は同じ）。
        /// どちらかが解釈できない場合は false（新しいとは判断せず、従来どおりの扱いにする）。
        /// </summary>
        public static bool IsNewer(string? recorded, string? current)
        {
            IList<int>? left = ParseNumbers(recorded);
            IList<int>? right = ParseNumbers(current);
            if (left == null || right == null)
            {
                return false;
            }

            int length = Math.Max(left.Count, right.Count);
            for (int i = 0; i < length; i++)
            {
                int a = i < left.Count ? left[i] : 0;
                int b = i < right.Count ? right[i] : 0;
                if (a != b)
                {
                    return a > b;
                }
            }

            return false;
        }

        /// <summary>
        /// バージョン表記の数字の部分を、区切りごとの数の並びにする。解釈できなければ null。
        /// </summary>
        private static IList<int>? ParseNumbers(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            string trimmed = text!.Trim();
            int end = trimmed.IndexOfAny(new[] { '-', '+', ' ' });
            string numeric = end < 0 ? trimmed : trimmed.Substring(0, end);
            if (numeric.Length == 0)
            {
                return null;
            }

            List<int> numbers = new List<int>();
            foreach (string part in numeric.Split('.'))
            {
                int value;
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value))
                {
                    return null;
                }

                numbers.Add(value);
            }

            return numbers;
        }
    }
}
