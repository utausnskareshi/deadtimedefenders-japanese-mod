using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using DeadtimeDefendersJP.Plugin.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace DeadtimeDefendersJP.Plugin.Fonts
{
    /// <summary>
    /// 日本語フォントの準備と、ゲームのフォントへの「フォールバック（代わりのフォント）」の登録を受け持つ。
    /// <para>
    /// ゲームのフォント（TextMeshPro のフォントアセット）には日本語の字形が無いため、
    /// 同梱の日本語フォントからフォントアセットを実行時に作り、ゲームのフォントのフォールバックに追加する。
    /// ゲームのフォント自体は書き換えないので、英字の見た目は変わらない。
    /// </para>
    /// <para>
    /// ゲームのフォントと日本語フォントの対応（見出し用の太いフォントには太い日本語フォントを当てる）:
    /// <list type="bullet">
    /// <item>LiberationSans（本文）→ Noto Sans JP Medium</item>
    /// <item>Lexend-Black（見出し）→ Noto Sans JP Black</item>
    /// <item>PassionOne（装飾的な見出し）→ M PLUS Rounded 1c ExtraBold</item>
    /// </list>
    /// </para>
    /// </summary>
    internal sealed class JapaneseFontService
    {
        /// <summary>字形を描くときの基準サイズ（ポイント）。大きいほど大きな文字がきれいになるが、1 枚の画像に入る字数が減る。</summary>
        private const int SamplingPointSize = 64;

        /// <summary>字形の周りの余白（SDF の距離情報の幅）。基準サイズの 1 割程度が目安。</summary>
        private const int AtlasPadding = 6;

        /// <summary>字形を並べる画像の一辺の大きさ。足りなくなったら同じ大きさの画像を追加する。</summary>
        private const int AtlasSize = 2048;

        /// <summary>同梱フォントのフォルダ。</summary>
        private readonly string _fontDirectory;

        /// <summary>ログの出力先。</summary>
        private readonly ManualLogSource _log;

        /// <summary>
        /// 日本語フォントを登録したゲームのフォント（インスタンス ID → 登録した日本語フォント）。
        /// 登録済みでも、フォールバックの表にまだ入っているかを毎回確かめる
        /// （シーンの切り替えで解放されたフォントが読み直されると、同じインスタンス ID のまま表が元に戻っているため）。
        /// </summary>
        private readonly Dictionary<int, TMP_FontAsset> _registeredFallbacks = new Dictionary<int, TMP_FontAsset>();

        /// <summary>
        /// スタイルごとの作成済みの日本語フォントと、作れなかったスタイルの記録。どのファイルから作り、何で代用するかの判断も受け持つ
        /// （Unity に依存しない部分を切り出してテストしている。<see cref="JapaneseFontCatalog{TFont}"/>）。
        /// </summary>
        private readonly JapaneseFontCatalog<TMP_FontAsset> _catalog = new JapaneseFontCatalog<TMP_FontAsset>();

        /// <summary>作成済みの日本語フォントのインスタンス ID（自分自身にフォールバックを足さないため）。</summary>
        private readonly HashSet<int> _ownFontIds = new HashSet<int>();

        /// <summary>改行規則（禁則処理）を追加済みかどうか。</summary>
        private bool _lineBreakingApplied;

        /// <summary>旧来の UI.Text 用の日本語フォント（未作成なら null）。</summary>
        private Font? _legacyFont;

        /// <summary>旧来の UI.Text 用のフォントの作成を試したかどうか。</summary>
        private bool _legacyFontTried;

        /// <summary>
        /// 日本語フォントの管理を作る（この時点ではフォントを読み込まず、最初に必要になったときに作る）。
        /// ただし本文用のファイルがあるかだけは、ここで確かめる。無ければ最初から「本文用は使えない」と記録する
        /// （確かめずにいると、本文用を作ろうとして失敗するまでの間に訳した会話文などが、日本語の字形の無いフォントで □ になるため）。
        /// </summary>
        /// <param name="fontDirectory">同梱フォントのフォルダ</param>
        /// <param name="log">ログの出力先</param>
        public JapaneseFontService(string fontDirectory, ManualLogSource log)
        {
            _fontDirectory = fontDirectory ?? throw new ArgumentNullException(nameof(fontDirectory));
            _log = log ?? throw new ArgumentNullException(nameof(log));

            string bodyPath = Path.Combine(_fontDirectory, JapaneseFontRules.FileOf(JapaneseFontStyle.Body));
            if (!File.Exists(bodyPath))
            {
                _catalog.MarkUnavailable(JapaneseFontStyle.Body);
                _log.LogError("日本語フォントのファイルが見つかりません: " + bodyPath + "（"
                    + JapaneseFontRules.ConsequenceOf(JapaneseFontStyle.Body, false, false) + "。パッチャーで「修復する」を実行してください）");
            }
        }

        /// <summary>
        /// 本文用の日本語フォントを使える見込みがあるか（作成に失敗していなければ true。まだ作っていない場合も true）。
        /// 表示する部品の分からない文字列（会話文の原文など）を訳すかどうかの判断に使う。
        /// 本文用を作れないと分かった後（ファイルが無い場合は最初から）は訳さず、日本語の字形が無いフォントで □ が並ぶのを避ける。
        /// </summary>
        public bool IsTmpJapaneseAvailable => _catalog.IsBodyAvailable;

        /// <summary>
        /// ゲームのフォントに日本語フォントのフォールバックを登録する（登録済みなら何もしない）。
        /// 日本語を表示する直前に呼ぶ。
        /// <para>
        /// 本文用の日本語フォントは、本文のスタイルのゲームのフォントを処理するときにだけ作り、行の高さをそのフォントに合わせる。
        /// 見出し用のフォントを処理するときに作ると、本文の日本語の行の高さが見出しのフォントの値で決まってしまうため。
        /// どのフォントにも無い文字のための全体のフォールバックにも、本文用はそのときにだけ追加する。
        /// </para>
        /// </summary>
        /// <param name="gameFont">日本語を表示する部品のフォント</param>
        /// <returns>
        /// 日本語の字形を表示できる見込みがあれば true（登録できた・登録済み・日本語フォント自身・フォントの指定が無い）。
        /// 日本語フォントを用意できなかった場合は false（呼び出し側は英語のまま表示して、□ が並ぶのを避ける）。
        /// </returns>
        public bool EnsureFallback(TMP_FontAsset? gameFont)
        {
            if (gameFont == null)
            {
                // フォントの指定が無い部品は、全体のフォールバックに任せる（従来どおり）
                return true;
            }
            int id = gameFont.GetInstanceID();
            if (_ownFontIds.Contains(id))
            {
                return true;
            }
            if (_registeredFallbacks.TryGetValue(id, out TMP_FontAsset? registered) && ContainsFont(gameFont.fallbackFontAssetTable, registered))
            {
                return true;
            }

            ApplyLineBreakingRulesOnce();

            // スタイルの日本語フォントを作る（作成済みなら、それを使う）。見出し用・装飾用のファイルを使えなければ、
            // 本文用のファイルから、このフォントの行の高さに合わせた代わりを作る。それも作れなければ作成済みの本文用で代用する
            // （本文用そのものは、本文のフォントを処理するときにだけ作る。ここで作ると行の高さが見出しのフォントで決まるため）。
            JapaneseFontStyle style = JapaneseFontRules.StyleOf(gameFont.name);
            TMP_FontAsset? japanese = _catalog.Resolve(style, request => Create(request, gameFont));
            if (japanese == null)
            {
                return false;
            }

            // フォールバックの末尾に追加する（ゲームのフォントやその既存のフォールバックにある字は、今まで通りそちらが使われる）
            List<TMP_FontAsset> table = gameFont.fallbackFontAssetTable ?? new List<TMP_FontAsset>();
            if (!ContainsFont(table, japanese))
            {
                table.Add(japanese);
            }
            gameFont.fallbackFontAssetTable = table;

            if (JapaneseFontRules.AddsToGlobalFallback(style))
            {
                // どのフォントにも登録されていない文字のための全体のフォールバックにも、本文用を追加しておく
                List<TMP_FontAsset> global = TMP_Settings.fallbackFontAssets ?? new List<TMP_FontAsset>();
                if (!ContainsFont(global, japanese))
                {
                    global.Add(japanese);
                }
                TMP_Settings.fallbackFontAssets = global;
            }
            _registeredFallbacks[id] = japanese;
            _log.LogInfo("フォント「" + gameFont.name + "」に日本語フォント「" + japanese.name + "」を追加しました。");
            return true;
        }

        /// <summary>
        /// 旧来の UI.Text 用の日本語フォントを返す（作れなければ null）。
        /// </summary>
        public Font? GetLegacyFont()
        {
            if (_legacyFontTried)
            {
                return _legacyFont;
            }
            _legacyFontTried = true;

            string path = Path.Combine(_fontDirectory, JapaneseFontRules.FileOf(JapaneseFontStyle.Body));
            try
            {
                // Unity はパス付きの名前を渡すと、そのフォントファイルを読み込む
                var font = new Font(path);
                if (font.HasCharacter('あ'))
                {
                    font.name = "DDJP Legacy Body";
                    font.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    _legacyFont = font;
                    return _legacyFont;
                }
                _log.LogWarning("UI.Text 用に同梱フォントを読み込めなかったため、Windows の日本語フォントを使います: " + path);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnityException)
            {
                _log.LogWarning("UI.Text 用に同梱フォントを読み込めなかったため、Windows の日本語フォントを使います: " + ex.Message);
            }

            // 予備: Windows に入っている日本語フォント
            _legacyFont = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS UI Gothic" }, 32);
            if (_legacyFont != null)
            {
                _legacyFont.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            return _legacyFont;
        }

        /// <summary>
        /// TextMeshPro の改行規則に日本語の禁則文字を追加する（1 回だけ）。
        /// 既存の規則は消さずに追加だけ行う。
        /// </summary>
        private void ApplyLineBreakingRulesOnce()
        {
            if (_lineBreakingApplied)
            {
                return;
            }
            _lineBreakingApplied = true;

            TMP_Settings.LineBreakingTable rules = TMP_Settings.linebreakingRules;
            if (rules == null)
            {
                _log.LogWarning("TextMeshPro の改行規則を取得できなかったため、禁則処理を追加しませんでした。");
                return;
            }
            // TextMeshPro の名前の付け方に注意:
            //   followingCharacters … 「前の文字に続く文字」＝行頭に置かない文字（この文字の直前では改行しない）
            //   leadingCharacters   … 「後の文字を導く文字」＝行末に置かない文字（この文字の直後では改行しない）
            // TextMeshPro 既定の表（ゲームに同梱）にも同じ考え方で日本語の禁則文字が入っており、ここでは足りない文字を補うだけになる。
            // 表を取り違えて登録すると、句読点の直後で改行できず直前で改行するなど、禁則処理が逆向きに働く。
            // 「—」「…」「‥」は既定の表で行末に置かない文字に入っているため、ここで行頭に置かない文字にも足すと両方の表に入り、
            // 前後どちらでも改行しなくなる（「……」「——」が行をまたいで分かれない。日本語の組版の分離禁止にあたるので、このままにしている）。
            // 既定の表でも「々」と「"」は元から両方の表に入っている。両方の表に入ること自体で折り返しの処理が止まる経路は、
            // TextMeshPro の処理を追った範囲では見つかっていない。
            rules.leadingCharacters ??= new HashSet<uint>();
            rules.followingCharacters ??= new HashSet<uint>();
            foreach (char c in LineBreakRules.NoBreakBefore)
            {
                rules.followingCharacters.Add(c);
            }
            foreach (char c in LineBreakRules.NoBreakAfter)
            {
                rules.leadingCharacters.Add(c);
            }
        }

        /// <summary>
        /// 依頼（スタイルと同梱のファイル）どおりに日本語フォントを作る（作れなければ、理由と画面がどうなるかをログに出して null）。
        /// 作れなかったことの記録と、次に何を試すかは <see cref="JapaneseFontCatalog{TFont}"/> が決める。
        /// </summary>
        /// <param name="request">作る日本語フォントの依頼</param>
        /// <param name="lineMetricsSource">行の高さを合わせる相手（日本語を表示する部品のゲームのフォント）</param>
        private TMP_FontAsset? Create(JapaneseFontRequest request, TMP_FontAsset lineMetricsSource)
        {
            string path = Path.Combine(_fontDirectory, request.FileName);
            if (!File.Exists(path))
            {
                _log.LogError("日本語フォントのファイルが見つかりません: " + path + "（" + request.Consequence + "。パッチャーで「修復する」を実行してください）");
                return null;
            }

            TMP_FontAsset? created;
            try
            {
                created = TMP_FontAsset.CreateFontAsset(path, 0, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA, AtlasSize, AtlasSize);
                if (created != null)
                {
                    // 本文用のファイルから作った代わりは、名前で見分けられるようにする（ログで原因を追えるように）
                    created.name = "DDJP " + request.Style + (request.IsSubstitute ? " (Body file)" : string.Empty);
                    created.isMultiAtlasTexturesEnabled = true;
                    AlignLineMetrics(created, lineMetricsSource);
                    KeepLoaded(created);
                }
            }
            catch (Exception ex)
            {
                // フォントファイルの破損や、フォントの描画に使うシェーダーが見つからない場合など
                _log.LogError("日本語フォントの作成中にエラーが発生しました: " + path + "（" + request.Consequence + "）\n" + ex);
                return null;
            }
            if (created == null)
            {
                _log.LogError("日本語フォントを読み込めませんでした: " + path + "（" + request.Consequence + "）");
                return null;
            }

            _ownFontIds.Add(created.GetInstanceID());
            _log.LogInfo("日本語フォント「" + created.name + "」を作成しました（"
                + (request.IsSubstitute ? "見出し用・装飾用のファイルを使えないため、本文用のファイルから作りました。" : string.Empty)
                + "行の高さはフォント「" + lineMetricsSource.name + "」に合わせました）。");
            return created;
        }

        /// <summary>
        /// フォントの一覧に、指定のフォントそのもの（同じインスタンス）が入っているか。
        /// Unity の == は破棄されたフォントを null と同じに扱うため、参照どうしで比べる。
        /// </summary>
        /// <param name="fonts">フォールバックの表など（null は空として扱う）</param>
        /// <param name="font">探すフォント</param>
        private static bool ContainsFont(List<TMP_FontAsset>? fonts, TMP_FontAsset font)
        {
            if (fonts == null)
            {
                return false;
            }
            foreach (TMP_FontAsset candidate in fonts)
            {
                if (ReferenceEquals(candidate, font))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 日本語フォントの行の高さ（上端・下端・行送り）を、ゲームのフォントに合わせる。
        /// 日本語フォントは英字フォントより上下に広いため、そのままだと日本語を含む行だけ行間が広がり、枠からはみ出すことがある。
        /// </summary>
        private static void AlignLineMetrics(TMP_FontAsset japanese, TMP_FontAsset gameFont)
        {
            FaceInfo source = gameFont.faceInfo;
            FaceInfo target = japanese.faceInfo;
            if (source.pointSize <= 0 || target.pointSize <= 0 || source.scale <= 0f || target.scale <= 0f)
            {
                return;
            }

            // TextMeshPro は「文字サイズ ÷ 基準サイズ × scale」で各フォントの値を拡大する。
            // ゲームのフォントの値を、日本語フォントの基準サイズでの値に換算する。
            float ratio = (float)target.pointSize / source.pointSize * (source.scale / target.scale);
            target.ascentLine = source.ascentLine * ratio;
            target.descentLine = source.descentLine * ratio;
            target.lineHeight = source.lineHeight * ratio;
            japanese.faceInfo = target;
        }

        /// <summary>
        /// シーンの切り替え時の「使われていない素材の解放」で、実行時に作ったフォントが消されないようにする。
        /// </summary>
        private static void KeepLoaded(TMP_FontAsset font)
        {
            font.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (font.material != null)
            {
                font.material.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            if (font.atlasTextures != null)
            {
                foreach (Texture2D texture in font.atlasTextures)
                {
                    if (texture != null)
                    {
                        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    }
                }
            }
        }
    }
}
