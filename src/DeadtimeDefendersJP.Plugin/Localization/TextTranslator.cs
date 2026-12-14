using System;
using System.Collections.Generic;

namespace DeadtimeDefendersJP.Plugin.Localization
{
    /// <summary>
    /// 画面に表示する文字列を訳す窓口。
    /// <para>
    /// 翻訳の索引（<see cref="TranslationCatalog"/>）の前に、次の処理を受け持つ。
    /// <list type="bullet">
    /// <item>訳す価値のない文字列（数字だけ・すでに日本語）をすぐに返す。</item>
    /// <item>同じ文字列の結果を覚えておき、毎フレーム設定される文字でも負荷を抑える（上限を超えたら忘れる）。</item>
    /// <item>訳せなかった文字列を 1 回だけ通知する（翻訳の抜けを調べるためのログ。既定では無効）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class TextTranslator
    {
        /// <summary>結果を覚えておく件数の既定値。</summary>
        public const int DefaultCacheCapacity = 8192;

        /// <summary>訳せなかった文字列を通知する件数の上限（ログが膨らみ続けるのを防ぐ）。</summary>
        public const int MaxReportedUntranslated = 20000;

        /// <summary>
        /// プレイヤーの表示名を取得できなかったときにゲームが使う名前（Utils.GetHeroName の既定値）。
        /// これは名前ではなくゲームの語なので、従来どおり訳す（「ヒーロー」）。
        /// </summary>
        public const string DefaultHeroName = "HERO";

        /// <summary>翻訳の索引。</summary>
        private readonly TranslationCatalog _catalog;

        /// <summary>訳せなかった文字列の通知先（不要なら null）。</summary>
        private readonly Action<string>? _onUntranslated;

        /// <summary>結果を覚えておく件数の上限。</summary>
        private readonly int _cacheCapacity;

        /// <summary>覚えておいた結果（元の文字列 → 表示する文字列）。_gate で守る。</summary>
        private readonly Dictionary<string, string> _cache = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>通知済みの訳せなかった文字列。_gate で守る。</summary>
        private readonly HashSet<string> _reported = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>_cache と _reported を守るロック。</summary>
        private readonly object _gate = new object();

        /// <summary>
        /// 訳さない名前（プレイヤーの表示名。前後の空白は除いたもの）。無ければ null。
        /// ゲームの処理のスレッドから記録され、文字表示のパッチから読まれるため volatile にする。
        /// </summary>
        private volatile string? _playerName;

        /// <summary>
        /// 窓口を作る。
        /// </summary>
        /// <param name="catalog">翻訳の索引</param>
        /// <param name="onUntranslated">訳せなかった文字列を受け取る関数（不要なら null）</param>
        /// <param name="cacheCapacity">結果を覚えておく件数の上限</param>
        public TextTranslator(TranslationCatalog catalog, Action<string>? onUntranslated = null, int cacheCapacity = DefaultCacheCapacity)
        {
            if (cacheCapacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cacheCapacity), "結果を覚えておく件数は 1 以上にしてください。");
            }
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _onUntranslated = onUntranslated;
            _cacheCapacity = cacheCapacity;
        }

        /// <summary>翻訳の索引。</summary>
        public TranslationCatalog Catalog => _catalog;

        /// <summary>
        /// プレイヤーの表示名（Epic のアカウントの表示名）を記録する。以後、これと同じ文字列は訳さない。
        /// <para>
        /// ゲームは会話文の {HERO} と話者名に表示名を入れる。表示名が翻訳データの語と同じだと（例: Lucky → 幸運、Witch → 魔女）、
        /// 名前が別の日本語の語に置き換わってしまうため。比べるときは前後の空白を除き、大文字・小文字も区別する
        /// （画面の見出しなどの英語が、たまたま大文字・小文字の違いだけで表示名と同じになっても、見出しは今までどおり訳す）。
        /// </para>
        /// 表示名を取得できなかったときの既定の名前（<see cref="DefaultHeroName"/>）と空の名前は記録しない（訳す対象のまま）。
        /// </summary>
        /// <param name="name">ゲームが取得したプレイヤーの名前</param>
        public void SetPlayerName(string? name)
        {
            string? trimmed = null;
            if (name != null)
            {
                TextKey.TrimRange(name, out int start, out int end);
                trimmed = name.Substring(start, end - start);
            }
            _playerName = string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, DefaultHeroName, StringComparison.Ordinal) ? null : trimmed;
        }

        /// <summary>
        /// 文字列を訳す。訳せなければ元のインスタンスをそのまま返す。
        /// </summary>
        public string Translate(string? text)
        {
            TryTranslate(text, out string translated);
            return translated;
        }

        /// <summary>
        /// 文字列を訳す。
        /// </summary>
        /// <param name="text">画面に表示しようとしている文字列</param>
        /// <param name="translated">訳文（訳せなかった場合は元の文字列。null は空文字として返す）</param>
        /// <returns>訳せて、元と違う文字列になったら true</returns>
        public bool TryTranslate(string? text, out string translated)
        {
            // プレイヤーの表示名は、覚えておいた結果より先に調べる（名前を記録する前に、同じ語を画面の語として訳していることがあるため）。
            // 訳せなかった文字列としても通知しない（表示名をログに書かないため）。
            if (text == null || !TextClassifier.ShouldTranslate(text) || IsPlayerName(text))
            {
                translated = text ?? string.Empty;
                return false;
            }

            string? report = null;
            lock (_gate)
            {
                if (!_cache.TryGetValue(text, out string? cached))
                {
                    if (!_catalog.TryTranslate(text, out cached))
                    {
                        cached = text;
                        // プレイヤーの表示名を含む文（会話文の {HERO} が名前に置き換わった後の文など）は通知しない（表示名をログに書かないため）。
                        // 訳の無い会話文は、置き換え前の {HERO} の形でも通知されるので、翻訳の作業に要る情報は減らない。
                        if (_onUntranslated != null && _reported.Count < MaxReportedUntranslated && !ContainsPlayerName(text) && _reported.Add(text))
                        {
                            report = text;
                        }
                    }
                    if (_cache.Count >= _cacheCapacity)
                    {
                        // 古いものから消す仕組みは持たず、上限に達したらまとめて忘れる（単純さを優先）
                        _cache.Clear();
                    }
                    _cache[text] = cached;
                }
                translated = cached;
            }

            if (report != null)
            {
                // ロックの外で通知する（通知先でログを書く間、ほかの翻訳を止めないため）
                _onUntranslated!(report);
            }
            return !ReferenceEquals(translated, text) && !string.Equals(translated, text, StringComparison.Ordinal);
        }

        /// <summary>
        /// 色タグの中の英語を、完全一致の訳で日本語にする。
        /// 文全体に日本語が含まれる（＝訳文になっている）場合だけ行う。英語のままの文に日本語の語が混ざるのを避けるため。
        /// 色タグの中がプレイヤーの表示名（会話文の {HERO} を置き換えたもの）なら訳さない。
        /// </summary>
        public string TranslateColorSpans(string? text)
        {
            if (string.IsNullOrEmpty(text) || !IsTranslatedSentence(text!))
            {
                return text ?? string.Empty;
            }
            return ColorSpanTranslator.Translate(
                text!,
                word => !IsPlayerName(word) && _catalog.TryTranslateExact(word, out string translated) ? translated : null);
        }

        /// <summary>文字列の中に、記録したプレイヤーの表示名が含まれるか（大文字・小文字は区別して比べる）。</summary>
        private bool ContainsPlayerName(string text)
        {
            // 名前が短い（1 文字など）と、同じ文字の並びを偶然含むだけの文も通知しなくなるが、表示名をログに書かないことを優先する
            // （通知は既定では無効の、翻訳の作業のための機能）。
            string? name = _playerName;
            return name != null && text.IndexOf(name, StringComparison.Ordinal) >= 0;
        }

        /// <summary>文字列が、記録したプレイヤーの表示名と同じか（前後の空白は除き、大文字・小文字は区別して比べる）。</summary>
        private bool IsPlayerName(string text)
        {
            string? name = _playerName;
            if (name == null)
            {
                return false;
            }
            TextKey.TrimRange(text, out int start, out int end);
            return end - start == name.Length && string.CompareOrdinal(text, start, name, 0, name.Length) == 0;
        }

        /// <summary>
        /// 文が訳文になっているか（日本語を含むか）。
        /// 表示名が日本語のプレイヤーでは、英語のままの文でも {HERO} を置き換えた名前の部分に日本語が含まれるため、名前の部分は除いて調べる。
        /// </summary>
        private bool IsTranslatedSentence(string text)
        {
            string? name = _playerName;
            if (name == null || text.IndexOf(name, StringComparison.Ordinal) < 0)
            {
                return TextClassifier.ContainsJapanese(text);
            }
            return TextClassifier.ContainsJapanese(text.Replace(name, string.Empty));
        }
    }
}
