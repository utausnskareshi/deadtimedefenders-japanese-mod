# -*- coding: utf-8 -*-
"""
翻訳データ（translations/ja/*.tsv）を原文の一覧と突き合わせて、表示が崩れる誤りや訳し漏れを調べる。

    python tools/translation_qa.py [--work work] [--terms work/ja/terms.tsv]

調べること:
    エラー（ゲームの表示が崩れる・訳が使われない）
      - 原文の一覧に無い翻訳 ID（ゲームの更新で文が変わった・ID の書き間違い）
      - 目印 {…} の過不足（完全一致の訳）／ひな形に無い差し込み枠の参照（ひな形の訳。{SPRITE} のような大文字・小文字の違いも含む）
      - タグ <…> の過不足
      - 訳にタブ文字や実際の改行文字が入っている（列が多すぎる行も含む。訳の中のタブ文字で訳が切れるため）
      - 空白だけの訳（ゲームでは文字が見えなくなる）
      - 訳が 1 つも無い分類（翻訳データの取り違えや消失）
    警告（見直したほうがよいもの）
      - 改行（\\n）の数が原文と大きく違う
      - 訳の前後に空白や改行がある（表示では除かれ、原文の前後の空白が付け直される）
      - 日本語を含まない訳（英語のまま写した可能性）
      - 日本語の直後の半角の ! ? : など（全角にそろえる）
      - 短い表示（ボタンなど）で訳が原文より長い
      - 用語表（--terms）と違う訳語
結果は標準出力と work/qa/report.txt に書く（原文を含むため work/ の外に置かないこと）。
--work にリポジトリの中を指定するときは、git の管理外にしてある work/ の中だけにできる（tools/extract_en.py の --out と同じ決まり）。
"""

from __future__ import annotations

import argparse
import collections
import glob
import os
import re
import sys
import unicodedata

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_translations import read_source, read_tsv, read_tsv_numbered, unescape, TRANSLATIONS_DIR, TRANSLATION_MAX_COLUMNS, REPO_ROOT  # noqa: E402
from extract_en import is_within  # noqa: E402
from textkeys import trim_ascii  # noqa: E402

# 目印 {…}。{THE VOID} や {RE-ROLLING} のように空白やハイフンを含む目印もある（tools/extract_en.py の add_keywords と同じ扱い）
PLACEHOLDER_RE = re.compile(r"\{[^{}\r\n]+\}")
TAG_RE = re.compile(r"<[^<>]+>")
PERCENT_SIZE_RE = re.compile(r"<size=\d+%>")
JAPANESE_RE = re.compile(r"[　-〿぀-ヿㇰ-ㇿ㐀-䶿一-鿿豈-﫿＀-￯]")
HALF_WIDTH_AFTER_JA_RE = re.compile(r"[぀-ヿ一-鿿][!?:;,]")


def display_width(text: str) -> int:
    """表示幅（全角 2・半角 1）。タグは数えない。"""
    plain = TAG_RE.sub("", text)
    return sum(2 if unicodedata.east_asian_width(c) in "WF" else 1 for c in plain)


def count_percent_sizes(tags: collections.Counter) -> int:
    """割合で文字の大きさを指定するタグ（<size=70%>）の数。"""
    return sum(count for tag, count in tags.items() if PERCENT_SIZE_RE.fullmatch(tag))


def without_percent_sizes(tags: collections.Counter, closing_to_remove: int) -> collections.Counter:
    """割合で大きさを指定するタグを除き、閉じタグ </size> を指定の数だけ減らした一覧を返す（元の一覧は変えない）。"""
    result = collections.Counter({tag: count for tag, count in tags.items() if not PERCENT_SIZE_RE.fullmatch(tag)})
    result["</size>"] -= closing_to_remove
    return +result  # 0 件以下になった項目を取り除く


def slot_names(text: str) -> list[str]:
    """{名前} または {名前:書式} の名前の一覧。"""
    return [m.group(0)[1:-1].split(":")[0] for m in PLACEHOLDER_RE.finditer(text)]


def check_row(row: dict, ja: str, terms: list[tuple[str, str]]) -> tuple[list[str], list[str]]:
    """1 行を調べ、(エラー, 警告) を返す。"""
    errors: list[str] = []
    warnings: list[str] = []
    en = row["en"]
    if not ja.strip():
        # プラグインは空白だけの訳をそのまま使うため、ゲームでは文字が見えなくなる（訳を空欄にすれば英語のまま表示する）。
        # ほかの検査の文言（「表示では除かれ…」など）は当てはまらないので、ここで終える
        errors.append("訳が空白だけです（ゲームでは文字が見えなくなります。英語のまま表示するには、訳を空欄にしてください）")
        return errors, warnings
    if "\t" in ja:
        errors.append("訳にタブ文字が入っています")
    if row["kind"] == "template":
        allowed = set(slot_names(en))
        used = set(slot_names(ja))
        # 原文に無い名前の枠は、プラグインが文字のまま表示してしまう（{sprite} を {SPRITE} と書くと、ボタンの絵の代わりに「{SPRITE}」と出る）。
        # 大文字・小文字の違いも含め、原文に無い名前はすべて誤りとする
        unknown = sorted(name for name in used if name not in allowed)
        missing = sorted(allowed - used)
        if unknown:
            errors.append("ひな形に無い差し込み枠を参照しています: " + ", ".join(unknown))
        if missing:
            warnings.append("差し込み枠を使っていません: " + ", ".join(missing))
    else:
        en_marks = collections.Counter(PLACEHOLDER_RE.findall(en))
        ja_marks = collections.Counter(PLACEHOLDER_RE.findall(ja))
        if en_marks != ja_marks:
            errors.append(f"目印が原文と違います: 原文 {dict(en_marks)} / 訳 {dict(ja_marks)}")
    en_tags = collections.Counter(t.lower() for t in TAG_RE.findall(en))
    ja_tags = collections.Counter(t.lower() for t in TAG_RE.findall(ja))
    # 枠に収まらない短い表示のために、訳で文字を小さくするタグ（<size=70%>…</size>）を足すことは認める（警告にとどめる）
    added_sizes = count_percent_sizes(ja_tags) - count_percent_sizes(en_tags)
    if added_sizes > 0 and ja_tags["</size>"] - en_tags["</size>"] == added_sizes:
        en_tags = without_percent_sizes(en_tags, 0)
        ja_tags = without_percent_sizes(ja_tags, added_sizes)
        warnings.append("文字を小さくするタグ（<size=…%>）を追加しています")
    if en_tags != ja_tags:
        errors.append(f"タグが原文と違います: 原文 {dict(en_tags)} / 訳 {dict(ja_tags)}")

    # 前後の改行は表示のときに原文の側から付け直されるので、数えるのは文の中の改行だけにする
    en_breaks = trim_ascii(en).count("\n")
    ja_breaks = trim_ascii(ja).count("\n")
    if abs(en_breaks - ja_breaks) >= 2 or (en_breaks == 0) != (ja_breaks == 0):
        warnings.append(f"改行の数が違います（原文 {en_breaks}・訳 {ja_breaks}）")
    # プラグインは訳の前後の空白（ASCII の空白・改行）を除き、原文の前後の空白を付け直して表示する。
    # 訳の側に残っていても表示は変わらないが、データを読む人が改行の数を誤解しやすいので直すよう促す
    if trim_ascii(ja) != ja:
        warnings.append("訳の前後に空白や改行があります（表示では除かれ、原文の前後の空白が付け直されます）")
    if not JAPANESE_RE.search(ja) and re.search(r"[A-Za-z]{2,}", ja) and ja.upper() != en.upper():
        warnings.append("日本語を含まない訳です")
    if HALF_WIDTH_AFTER_JA_RE.search(ja):
        warnings.append("日本語の直後に半角の記号があります")
    if len(en) <= 24 and display_width(ja) > max(display_width(en) * 1.6, display_width(en) + 8):
        warnings.append(f"短い表示にしては長い訳です（表示幅 原文 {display_width(en)}・訳 {display_width(ja)}）")
    # 用語の照合では、目印 {…} とタグ <…> の中の英単語は数えない（{GRIZZ} などはゲームが置き換えるため、訳に用語が無くて正しい）
    en_words = TAG_RE.sub(" ", PLACEHOLDER_RE.sub(" ", en))
    for term_en, term_ja in terms:
        if re.search(r"\b" + re.escape(term_en) + r"\b", en_words, re.IGNORECASE) and term_ja not in ja:
            warnings.append(f"用語「{term_en}」の訳「{term_ja}」が使われていません")
    return errors, warnings


def read_terms(path: str | None) -> list[tuple[str, str]]:
    """用語表（英語<TAB>日本語）を読む。無ければ空。"""
    if not path or not os.path.isfile(path):
        return []
    return [(cells[0], cells[1]) for cells in read_tsv(path) if len(cells) >= 2]


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="翻訳データを原文と突き合わせて調べます。")
    parser.add_argument("--work", default=os.path.join(REPO_ROOT, "work"), help="作業フォルダ（既定: リポジトリの work/）")
    parser.add_argument("--terms", default=None, help="用語表（英語<TAB>日本語）。既定は work/ja/terms.tsv（あれば）")
    args = parser.parse_args(argv)

    # 報告には英語の原文が入る。リポジトリの中では、git の管理外にしてある work/ の中にだけ書く
    work_dir = os.path.abspath(args.work)
    if is_within(work_dir, REPO_ROOT) and not is_within(work_dir, os.path.join(REPO_ROOT, "work")):
        print(
            "作業フォルダがリポジトリの中の work フォルダの外です。原文を含む報告が git の管理対象に入るおそれがあるため中止します"
            "（work の中か、リポジトリの外を指定してください）: " + work_dir,
            file=sys.stderr,
        )
        return 1

    source = {row["id"]: row for row in read_source(os.path.join(args.work, "en", "source.tsv"))}
    terms = read_terms(args.terms or os.path.join(args.work, "ja", "terms.tsv"))

    report: list[str] = []
    error_count = 0
    warning_count = 0
    translated: set[str] = set()
    seen: dict[str, str] = {}
    # フォルダの名前の [ ] などが glob のパターンとして解釈されないよう、フォルダの部分はエスケープする
    paths = sorted(glob.glob(os.path.join(glob.escape(TRANSLATIONS_DIR), "*.tsv")))
    if not paths:
        # 1 つも読めないまま「エラー 0 件」で合格にしないため
        print("[エラー] 翻訳データ（*.tsv）が見つかりません: " + TRANSLATIONS_DIR)
        return 1
    for path in paths:
        name = os.path.basename(path)
        for number, cells in read_tsv_numbered(path):
            rid = cells[0]
            ja = unescape(cells[1]) if len(cells) > 1 else ""
            if len(cells) > TRANSLATION_MAX_COLUMNS:
                # 訳の中のタブ文字で訳が切れている（残りはメモの列として扱われ、黙って捨てられる）
                report.append(
                    f"[エラー] {name}:{number} {rid}: 列が {len(cells)} 個あります（{TRANSLATION_MAX_COLUMNS} 個まで）。"
                    "訳の中にタブ文字があると、訳がそこで切れます（訳の中のタブは \\t と書いてください）"
                )
                error_count += 1
                continue
            if not ja:
                continue
            if rid in seen:
                report.append(f"[エラー] {name} {rid}: {seen[rid]} と翻訳 ID が重複しています")
                error_count += 1
            seen[rid] = name
            row = source.get(rid)
            if row is None:
                # プラグインはこの訳を使えない（どの原文にも当てはまらない）。ファイルの説明（docstring）どおりエラーにする
                report.append(
                    f"[エラー] {name} {rid}: 原文の一覧に無い翻訳 ID です"
                    "（ゲームの更新で無くなった文なら行を消し、ID の書き間違いなら直してください）"
                )
                error_count += 1
                continue
            translated.add(rid)
            errors, warnings = check_row(row, ja, terms)
            for message in errors:
                report.append(f"[エラー] {name} {rid}: {message}\n    原文: {row['en']!r}\n    訳　: {ja!r}")
            for message in warnings:
                report.append(f"[警告] {name} {rid}: {message}\n    原文: {row['en']!r}\n    訳　: {ja!r}")
            error_count += len(errors)
            warning_count += len(warnings)

    by_category = collections.Counter(row["category"] for rid, row in source.items() if rid not in translated)
    total_by_category = collections.Counter(row["category"] for row in source.values())
    for category, total in total_by_category.items():
        if total - by_category[category] == 0:
            # 訳が 1 つも無い分類は、翻訳データの取り違えや消失の可能性が高い（そのまま配布すると、その分類はすべて英語になる）
            report.append(f"[エラー] 分類「{category}」の訳が 1 つもありません（原文 {total} 行）。翻訳データのファイルを確かめてください")
            error_count += 1
    summary = [f"エラー {error_count} 件・警告 {warning_count} 件"]
    for category, total in total_by_category.items():
        summary.append(f"  {category}: 訳あり {total - by_category[category]} / {total}")

    os.makedirs(os.path.join(args.work, "qa"), exist_ok=True)
    with open(os.path.join(args.work, "qa", "report.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(summary + [""] + report) + "\n")
        f.write("\n== 未翻訳の行 ==\n")
        for rid, row in source.items():
            if rid not in translated:
                f.write(f"{row['category']}\t{rid}\t{row['context']}\t{row['en']!r}\n")
    print("\n".join(summary))
    print("詳細: " + os.path.join(args.work, "qa", "report.txt"))
    return 1 if error_count else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
