# -*- coding: utf-8 -*-
"""
翻訳作業の結果から、配布する翻訳データ（translations/ja/*.tsv）を作る。

    python tools/build_translations.py [--work work] [--overwrite]

入力:
    work/en/source.tsv      tools/extract_en.py が作った原文の一覧（翻訳 ID・分類・出どころ）
    work/ja/out/*.tsv       翻訳作業の結果（1 行目は見出し「id<TAB>ja」、以降「翻訳 ID<TAB>日本語訳」）
    translations/ja/*.tsv   既存の翻訳データ（あれば）

出力:
    translations/ja/10_data.tsv など（分類ごと）。列は「翻訳 ID<TAB>日本語訳<TAB>メモ（出どころ）」。
    英語の原文は書き出さない（リポジトリと配布物にゲームの文章を含めないため）。

同じ翻訳 ID の訳が既存の翻訳データと作業結果の両方にある場合、既定では既存の翻訳データを優先する
（翻訳データを直接直した内容を消さないため）。--overwrite を付けると作業結果で上書きする。
原文の一覧に無くなった翻訳 ID（ゲームの更新で文が変わったものなど）は、各ファイルの末尾に残す。
読み飛ばした行・取り込まなかった作業結果・どちらかの訳を優先した行は、件数と例を表示する。
書く行が 1 つも無い分類のファイルは、消さずにそのまま残す。

次の誤りが 1 つでもあれば、訳を黙って失わないよう、何も書き出さずに止める（終了コード 1）:
    - 翻訳データのファイルが決まっていない分類の原文（その訳はどのファイルにも書かれず消えてしまう）
    - 列が多すぎる行（作業結果は 2 列、既存の翻訳データは 3 列まで。訳の中にタブ文字がそのまま入ると、訳がそこで切れる）
    - 既存の翻訳データの中で、訳のある同じ翻訳 ID が 2 回以上ある（どちらかの訳が黙って消えてしまう）
"""

from __future__ import annotations

import argparse
import collections
import glob
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import textkeys  # noqa: E402
# 分類と翻訳データのファイル名の対応は、原文を抽出する側と同じ定義を使う（二重に定義すると、片方だけ直したときに訳が消えるため）
from extract_en import CATEGORY_FILES  # noqa: E402

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRANSLATIONS_DIR = os.path.join(REPO_ROOT, "translations", "ja")

# 1 行の列の数の上限。作業結果は「翻訳 ID・訳」、翻訳データは「翻訳 ID・訳・メモ」
WORK_MAX_COLUMNS = 2
TRANSLATION_MAX_COLUMNS = 3

FILE_HEADER = (
    "# Deadtime Defenders 日本語化 翻訳データ（UTF-8・タブ区切り）\n"
    "# 列: 翻訳 ID（英語の原文から計算したハッシュ値）<TAB>日本語訳<TAB>メモ（ゲーム内の出どころ）\n"
    "# 英語の原文は含めていません。原文との対応は tools/extract_en.py で手元のゲームから作れます。\n"
    "# 訳の中の \\n は改行、{…} と <…> はゲームが使う目印・書式なので変えないでください。\n"
    "# この翻訳データは MIT ライセンスの対象外です（ゲームの文章をもとにした二次的著作物のため。README の「ライセンス」を参照）。\n"
    "id\tja\tnote\n"
)


def unescape(value: str) -> str:
    """TSV のセルの \\n・\\t・\\\\ を元に戻す（C# の TranslationTsv.Unescape と同じ）。"""
    out = []
    i = 0
    while i < len(value):
        c = value[i]
        if c == "\\" and i + 1 < len(value) and value[i + 1] in "nt\\":
            out.append({"n": "\n", "t": "\t", "\\": "\\"}[value[i + 1]])
            i += 2
            continue
        out.append(c)
        i += 1
    return "".join(out)


def read_tsv_numbered(path: str) -> list[tuple[int, list[str]]]:
    """
    見出し行・コメント行・空行を除いた TSV の行を、(行番号, セルの一覧) で返す（行番号は 1 始まり）。
    改行は LF・CRLF・CR のどれでもよい（Python の文字列としての読み込みがそろえる。プラグインの読み方と同じ）。
    """
    rows = []
    with open(path, encoding="utf-8-sig") as f:
        for number, line in enumerate(f, start=1):
            line = line.rstrip("\n").rstrip("\r")
            if not line or line.startswith("#"):
                continue
            cells = line.split("\t")
            if cells[0] == "id":
                continue
            rows.append((number, cells))
    return rows


def read_tsv(path: str) -> list[list[str]]:
    """見出し行・コメント行・空行を除いた TSV の行（セルの一覧）を返す。"""
    return [cells for _, cells in read_tsv_numbered(path)]


def read_source(path: str) -> list[dict]:
    """原文の一覧を読む。"""
    if not os.path.isfile(path):
        raise SystemExit("原文の一覧がありません。先に tools/extract_en.py を実行してください: " + path)
    rows = []
    for cells in read_tsv(path):
        if len(cells) < 5:
            raise SystemExit("原文の一覧の形式が正しくありません: " + "\t".join(cells))
        rows.append({"id": cells[0], "kind": cells[1], "category": cells[2], "context": unescape(cells[3]), "en": unescape(cells[4])})
    return rows


def read_translations(paths: list[str]) -> dict[str, str]:
    """翻訳（翻訳 ID → 日本語訳。TSV のエスケープのまま）を読む。空の訳は含めない。後のファイルが優先。"""
    result: dict[str, str] = {}
    for path in paths:
        for cells in read_tsv(path):
            if len(cells) >= 2 and cells[1] != "":
                result[cells[0]] = cells[1]
    return result


def tsv_files(directory: str) -> list[str]:
    """フォルダの中の *.tsv を名前の順に返す。フォルダの名前の [ ] などが glob のパターンとして解釈されないよう、フォルダの部分はエスケープする。"""
    return sorted(glob.glob(os.path.join(glob.escape(directory), "*.tsv")))


def column_problems(paths: list[str], max_columns: int) -> list[str]:
    """
    列が多すぎる行の場所と説明の一覧。
    訳の中にタブ文字がそのまま入ると、訳がそこで切れて残りが次の列になり、切れた訳が黙って使われてしまうため。
    """
    return [
        f"{os.path.basename(path)}:{number}: 列が {len(cells)} 個あります（{max_columns} 個まで）。"
        "訳の中にタブ文字があると、訳がそこで切れます（訳の中のタブは \\t と書いてください）"
        for path in paths
        for number, cells in read_tsv_numbered(path)
        if len(cells) > max_columns
    ]


def duplicate_problems(paths: list[str]) -> list[str]:
    """
    訳のある同じ翻訳 ID が 2 回以上ある行の場所と説明の一覧（同じファイルの中も、ファイルをまたぐものも）。
    そのまま書き出すと、どちらかの訳が黙って消え、後から QA で調べても見つからなくなるため。訳が空欄の行は数えない。
    """
    first: dict[str, str] = {}
    problems = []
    for path in paths:
        for number, cells in read_tsv_numbered(path):
            if len(cells) < 2 or cells[0] == "" or cells[1] == "":
                continue
            location = f"{os.path.basename(path)}:{number}"
            if cells[0] in first:
                problems.append(f"{location}: 翻訳 ID {cells[0]} が {first[cells[0]]} にもあります（どちらの訳を残すか決めて、片方の行を消してください）")
            else:
                first[cells[0]] = location
    return problems


def category_problems(source: list[dict]) -> list[str]:
    """翻訳データのファイルが決まっていない分類の説明の一覧（その分類の訳は、どのファイルにも書かれずに消えてしまうため）。"""
    counts = collections.Counter(row["category"] for row in source if row["category"] not in CATEGORY_FILES)
    return [
        f"原文の一覧の分類「{category}」（{count} 行）は、翻訳データのファイルが決まっていません（tools/extract_en.py の CATEGORY_FILES を確かめてください）"
        for category, count in sorted(counts.items())
    ]


def sample(ids: list[str]) -> str:
    """件数の表示に添える例（先頭の 5 件まで）。"""
    return "（例: " + ", ".join(ids[:5]) + (" ほか）" if len(ids) > 5 else "）")


def report_inputs(paths: list[str], work: dict[str, str], existing: dict[str, str], known_ids: set[str], overwrite: bool) -> None:
    """
    取り込まなかった行と、既存の訳と作業結果のどちらを使ったかの件数を表示する（入力を黙って捨てたり上書きしたりしないため）。
    訳が空欄の行は「未翻訳」として扱う決まりなので数えない。
    """
    malformed = [f"{os.path.basename(path)}:{cells[0] or '（翻訳 ID が空）'}" for path in paths for cells in read_tsv(path) if len(cells) < 2 or cells[0] == ""]
    if malformed:
        print(f"翻訳 ID と訳の 2 列がそろっていない行 {len(malformed)} 行は読み飛ばしました（行の途中の改行などを確かめてください）{sample(malformed)}")
    unknown = sorted(rid for rid in work if rid and rid not in known_ids and rid not in existing)
    if unknown:
        print(f"原文の一覧に無い翻訳 ID の作業結果 {len(unknown)} 行は取り込みませんでした{sample(unknown)}")
    differing = sorted(rid for rid in work if rid in existing and existing[rid] != work[rid])
    if differing and overwrite:
        print(f"既存の翻訳データと違う作業結果 {len(differing)} 行で上書きしました{sample(differing)}")
    elif differing:
        print(f"既存の翻訳データと違う作業結果 {len(differing)} 行は、既存の訳を優先しました（作業結果で上書きするには --overwrite）{sample(differing)}")


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="翻訳作業の結果から translations/ja/*.tsv を作ります。")
    parser.add_argument("--work", default=os.path.join(REPO_ROOT, "work"), help="作業フォルダ（既定: リポジトリの work/）")
    parser.add_argument("--overwrite", action="store_true", help="既存の翻訳データより作業結果を優先する")
    args = parser.parse_args(argv)

    source = read_source(os.path.join(args.work, "en", "source.tsv"))
    work_paths = tsv_files(os.path.join(args.work, "ja", "out"))
    existing_paths = tsv_files(TRANSLATIONS_DIR)
    # 書き出す前に、訳を黙って失う入力の誤りを調べる。1 つでもあれば、翻訳データを書き換えずに止める
    problems = (
        category_problems(source)
        + column_problems(work_paths, WORK_MAX_COLUMNS)
        + column_problems(existing_paths, TRANSLATION_MAX_COLUMNS)
        + duplicate_problems(existing_paths)
    )
    if problems:
        for problem in problems:
            print("[エラー] " + problem, file=sys.stderr)
        print(f"翻訳データを書き出さずに中止しました（問題 {len(problems)} 件）。上の行を直してから、もう一度実行してください。", file=sys.stderr)
        return 1
    work_translations = read_translations(work_paths)
    existing = read_translations(existing_paths)
    existing_notes: dict[str, tuple[str, str]] = {}
    for path in existing_paths:
        for cells in read_tsv(path):
            if len(cells) >= 2 and cells[1] != "":
                existing_notes[cells[0]] = (os.path.basename(path), cells[2] if len(cells) > 2 else "")

    merged = dict(work_translations)
    if args.overwrite:
        merged = {**existing, **work_translations}
    else:
        merged.update(existing)

    os.makedirs(TRANSLATIONS_DIR, exist_ok=True)
    known_ids = {row["id"] for row in source}
    report_inputs(work_paths + existing_paths, work_translations, existing, known_ids, args.overwrite)
    totals = {}
    for category, file_name in CATEGORY_FILES.items():
        lines = []
        for row in source:
            if row["category"] != category or row["id"] not in merged:
                continue
            lines.append("\t".join([row["id"], merged[row["id"]], textkeys.escape_tsv(row["context"])]))
        # 原文の一覧に無い（ゲームの更新で無くなった可能性がある）既存の訳は、元のファイルの末尾に残す
        stale = [rid for rid, (name, _) in existing_notes.items() if name == file_name and rid not in known_ids]
        for rid in sorted(stale):
            lines.append("\t".join([rid, merged[rid], existing_notes[rid][1]]))
        path = os.path.join(TRANSLATIONS_DIR, file_name)
        if not lines:
            if os.path.exists(path):
                # 書く行が無いときに消すと、入力を読めなかった場合などに翻訳データを失いかねないので、残しておく
                print(f"{file_name}: 書く行が無いため、既存のファイルをそのまま残しました")
            continue
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(FILE_HEADER)
            f.write("\n".join(lines) + "\n")
        totals[file_name] = (len(lines), len(stale))

    for file_name, (count, stale) in totals.items():
        extra = f"（原文の一覧に無いもの {stale} 行を含む）" if stale else ""
        print(f"{file_name}: {count} 行{extra}")
    untranslated = sum(1 for row in source if row["id"] not in merged)
    print(f"未翻訳: {untranslated} / {len(source)} 行（訳が空欄のものを含む）")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
