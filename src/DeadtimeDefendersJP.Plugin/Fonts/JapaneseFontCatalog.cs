using System;
using System.Collections.Generic;

namespace DeadtimeDefendersJP.Plugin.Fonts
{
    /// <summary>日本語フォントのスタイル（当てる相手のゲームのフォントの役割）。</summary>
    internal enum JapaneseFontStyle
    {
        /// <summary>本文。</summary>
        Body,

        /// <summary>見出し（太字）。</summary>
        Heading,

        /// <summary>装飾的な見出し（丸みのある太字）。</summary>
        Display,
    }

    /// <summary>
    /// 日本語フォントを 1 つ作るときの依頼の内容（どのスタイルを、どのファイルから作るか）。不変。
    /// </summary>
    internal readonly struct JapaneseFontRequest
    {
        /// <summary>依頼を作る。</summary>
        public JapaneseFontRequest(JapaneseFontStyle style, string fileName, bool isSubstitute, string consequence)
        {
            Style = style;
            FileName = fileName;
            IsSubstitute = isSubstitute;
            Consequence = consequence;
        }

        /// <summary>作る日本語フォントのスタイル。</summary>
        public JapaneseFontStyle Style { get; }

        /// <summary>同梱のフォントのファイル名。</summary>
        public string FileName { get; }

        /// <summary>見出し用・装飾用のファイルを使えず、本文用のファイルから代わりを作る依頼か。</summary>
        public bool IsSubstitute { get; }

        /// <summary>作れなかったときに画面がどうなるかの説明（ログ用）。</summary>
        public string Consequence { get; }
    }

    /// <summary>
    /// 日本語フォントのスタイルとファイルの対応と、ログに出す説明を決める（純粋関数。Unity に依存しない）。
    /// </summary>
    internal static class JapaneseFontRules
    {
        /// <summary>ゲームのフォント名から、当てる日本語フォントのスタイルを決める。</summary>
        public static JapaneseFontStyle StyleOf(string? fontName)
        {
            string name = fontName ?? string.Empty;
            if (name.IndexOf("Passion", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return JapaneseFontStyle.Display;
            }
            if (name.IndexOf("Lexend", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return JapaneseFontStyle.Heading;
            }
            return JapaneseFontStyle.Body;
        }

        /// <summary>スタイルごとの同梱フォントのファイル名。</summary>
        public static string FileOf(JapaneseFontStyle style)
        {
            switch (style)
            {
                case JapaneseFontStyle.Body:
                    return "NotoSansJP-Medium.otf";
                case JapaneseFontStyle.Heading:
                    return "NotoSansJP-Black.otf";
                case JapaneseFontStyle.Display:
                    return "MPLUSRounded1c-ExtraBold.ttf";
                default:
                    throw new ArgumentOutOfRangeException(nameof(style), style, "未対応のフォントのスタイルです。");
            }
        }

        /// <summary>
        /// どのフォントにも無い文字のための全体のフォールバックに足すか。本文用だけを足す
        /// （見出し用などを足すと、どのフォントにも無い文字が見出しの書体で出るため）。
        /// </summary>
        public static bool AddsToGlobalFallback(JapaneseFontStyle style)
        {
            return style == JapaneseFontStyle.Body;
        }

        /// <summary>
        /// 日本語フォントを作れなかったときに、画面がどうなるかの説明（ログ用）。実際の動き（<see cref="JapaneseFontCatalog{TFont}"/>）と合わせる。
        /// </summary>
        /// <param name="style">作ろうとしたスタイル。</param>
        /// <param name="isSubstitute">本文用のファイルから代わりを作ろうとしたか。</param>
        /// <param name="substituteNext">失敗したら、次に本文用のファイルから代わりを作るか。</param>
        public static string ConsequenceOf(JapaneseFontStyle style, bool isSubstitute, bool substituteNext)
        {
            if (style == JapaneseFontStyle.Body)
            {
                return "本文用の日本語フォントを使えないため、本文の書体の文と会話文などは英語のまま表示します";
            }
            if (isSubstitute)
            {
                return "この書体の日本語は、作成済みの本文用の日本語フォントがあればそれで代用し、無ければ英語のまま表示します";
            }
            return substituteNext
                ? "この書体の日本語は、本文用のフォントのファイルから作る日本語フォントで代用します"
                : "本文用の日本語フォントも使えないため、この書体の文は英語のまま表示します";
        }
    }

    /// <summary>
    /// スタイルごとの日本語フォントの作成と失敗の記録、代用の判断を受け持つ（Unity に依存しない部分。テストで確かめる）。
    /// フォントそのものの作成は、呼び出し側が渡す関数に任せる。
    /// <para>判断の決まり:</para>
    /// <list type="bullet">
    /// <item>本文用は、本文のスタイルのゲームのフォントを処理するときにだけ作る（行の高さを本文のフォントに合わせるため）。</item>
    /// <item>見出し用・装飾用のファイルを使えない場合は、本文用のファイルから、そのスタイル用の日本語フォントを作って代用する。
    ///   行の高さはそのスタイルのゲームのフォントに合わせ、本文用としては登録しない
    ///   （以前は作成済みの本文用だけで代用していたため、本文の文がまだ出ていない画面は英語のままだった）。</item>
    /// <item>それも作れなければ、作成済みの本文用で代用する。作成済みの本文用も無ければ、日本語を表示できない（呼び出し側は英語のまま表示する）。</item>
    /// <item>作れなかったスタイルは記録し、作り直さない（ログを増やさないため）。</item>
    /// <item>本文用が使えないと分かっていれば（ファイルが無いなど）、本文用のファイルからの代用も試さない。</item>
    /// </list>
    /// </summary>
    /// <typeparam name="TFont">フォントの型（ゲームでは TextMeshPro のフォントアセット、テストでは模型）。</typeparam>
    internal sealed class JapaneseFontCatalog<TFont>
        where TFont : class
    {
        /// <summary>作成済みの日本語フォント（スタイル → フォント。本文用のファイルからの代わりも、そのスタイルとして入る）。</summary>
        private readonly Dictionary<JapaneseFontStyle, TFont> _fonts = new Dictionary<JapaneseFontStyle, TFont>();

        /// <summary>作れなかったスタイル。</summary>
        private readonly HashSet<JapaneseFontStyle> _failed = new HashSet<JapaneseFontStyle>();

        /// <summary>
        /// 本文用の日本語フォントを使える見込みがあるか（作成に失敗していなければ true。まだ作っていない場合も true）。
        /// </summary>
        public bool IsBodyAvailable => !_failed.Contains(JapaneseFontStyle.Body);

        /// <summary>
        /// スタイルを、作れないものとして記録する（同梱のファイルが無いと最初から分かっている場合など）。
        /// 以後、そのスタイルは作ろうとしない。
        /// </summary>
        public void MarkUnavailable(JapaneseFontStyle style)
        {
            _failed.Add(style);
        }

        /// <summary>
        /// スタイルの日本語フォントを返す。まだ作っていなければ作る。作れなければ、作成済みの本文用で代用するか、null。
        /// </summary>
        /// <param name="style">日本語を表示する部品のフォントのスタイル。</param>
        /// <param name="create">依頼からフォントを作る関数（作れなければ null。理由のログは関数の中で出す）。</param>
        public TFont? Resolve(JapaneseFontStyle style, Func<JapaneseFontRequest, TFont?> create)
        {
            if (create == null)
            {
                throw new ArgumentNullException(nameof(create));
            }

            TFont? font = GetOrCreate(style, create);
            if (font == null && style != JapaneseFontStyle.Body)
            {
                _fonts.TryGetValue(JapaneseFontStyle.Body, out font);
            }
            return font;
        }

        /// <summary>
        /// スタイルの日本語フォントを返す。未作成なら、そのスタイルのファイル、だめなら本文用のファイル（見出し用・装飾用のとき）の順に作る。
        /// どれでも作れなければ、作れなかったスタイルとして記録して null を返す。
        /// </summary>
        private TFont? GetOrCreate(JapaneseFontStyle style, Func<JapaneseFontRequest, TFont?> create)
        {
            if (_fonts.TryGetValue(style, out TFont? existing))
            {
                return existing;
            }
            if (_failed.Contains(style))
            {
                return null;
            }

            bool substituteNext = style != JapaneseFontStyle.Body && IsBodyAvailable;
            TFont? created = create(new JapaneseFontRequest(
                style,
                JapaneseFontRules.FileOf(style),
                false,
                JapaneseFontRules.ConsequenceOf(style, false, substituteNext)));
            if (created == null && substituteNext)
            {
                created = create(new JapaneseFontRequest(
                    style,
                    JapaneseFontRules.FileOf(JapaneseFontStyle.Body),
                    true,
                    JapaneseFontRules.ConsequenceOf(style, true, false)));
            }
            if (created == null)
            {
                _failed.Add(style);
                return null;
            }

            _fonts.Add(style, created);
            return created;
        }
    }
}
