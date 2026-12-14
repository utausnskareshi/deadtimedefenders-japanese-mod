# -*- coding: utf-8 -*-
"""
翻訳データの照合キー（翻訳 ID）を作る規則の Python 版。

プラグイン側の C# 実装（src/DeadtimeDefendersJP.Plugin/Localization/TextKey.cs・TemplateKey.cs）と
完全に同じ結果になるようにしている。規則を変えるときは必ず両方を同時に変え、
同じ文字列から同じ翻訳 ID ができることを確かめること。

規則:
  1. 改行コードの CR（\\r）を取り除く。
  2. ASCII の英小文字 a〜z だけを大文字にする（大文字・小文字を区別しない）。
  3. UTF-16 のコード単位ごとに FNV-1a 64bit でハッシュ値を計算する。
  完全一致の ID は、さらに前後の ASCII 空白を除いてから計算し、"x" + 16 桁の 16 進数で表す。
  ひな形の ID は "t:" の後に、固定部分「文字数.ハッシュ値」と差し込み枠「{名前}」を ":" 区切りで並べる。
"""

from __future__ import annotations

FNV_OFFSET_BASIS = 14695981039346656037
FNV_PRIME = 1099511628211
_MASK64 = (1 << 64) - 1

# C# の TextKey.IsAsciiWhitespace と同じ文字（スペース・タブ・LF・CR・改ページ・垂直タブ）
ASCII_WHITESPACE = " \t\n\r\f\v"


def utf16_units(text: str) -> list[int]:
    """文字列を UTF-16 のコード単位（16bit 整数）の並びにする（C# の string の 1 文字に相当）。"""
    data = text.encode("utf-16-le", "surrogatepass")
    return [data[i] | (data[i + 1] << 8) for i in range(0, len(data), 2)]


def fold_case(unit: int) -> int:
    """ASCII の英小文字だけを大文字にする（C# の TextKey.FoldCase と同じ）。"""
    return unit - 32 if 0x61 <= unit <= 0x7A else unit


def fnv1a64(text: str) -> int:
    """大文字・小文字を区別しない FNV-1a 64bit のハッシュ値（C# の TextKey.Hash と同じ）。"""
    value = FNV_OFFSET_BASIS
    for unit in utf16_units(text):
        value ^= fold_case(unit)
        value = (value * FNV_PRIME) & _MASK64
    return value


def remove_carriage_returns(text: str) -> str:
    """CR を取り除く。"""
    return text.replace("\r", "")


def trim_ascii(text: str) -> str:
    """前後の ASCII 空白だけを取り除く（全角スペースなどは残す）。"""
    return text.strip(ASCII_WHITESPACE)


def exact_hash(english: str) -> int:
    """完全一致の照合に使うハッシュ値。"""
    return fnv1a64(trim_ascii(remove_carriage_returns(english)))


def exact_id(english: str) -> str:
    """完全一致の翻訳 ID（"x" + 16 桁の 16 進数）。"""
    return "x%016x" % exact_hash(english)


def is_valid_slot_name(name: str) -> bool:
    """差し込み枠の名前に使える文字（英数字と _）だけでできているか。"""
    if not name:
        return False
    return all(("A" <= c <= "Z") or ("a" <= c <= "z") or ("0" <= c <= "9") or c == "_" for c in name)


def _literal_token(segment: str) -> str:
    return "%d.%016x" % (len(utf16_units(segment)), fnv1a64(segment))


def template_id(english: str) -> str:
    """
    英語の書式（例: "BUY {0} MORE VAULT SLOTS"）から、ひな形の翻訳 ID を作る。
    「{名前}」または「{名前:書式}」を差し込み枠とみなす。作れない書式では ValueError を投げる。
    C# の TemplateKey.TryCreate と同じ手順で読み取る。
    """
    text = trim_ascii(remove_carriage_returns(english))
    tokens: list[str] = []
    literal_start = 0
    previous_was_slot = False
    position = 0
    end = len(text)
    while position < end:
        if text[position] == "{":
            close = text.find("}", position + 1)
            if close >= 0:
                inner = text[position + 1:close]
                candidate = inner.split(":", 1)[0]
                if is_valid_slot_name(candidate):
                    if position > literal_start:
                        tokens.append(_literal_token(text[literal_start:position]))
                        previous_was_slot = False
                    if previous_was_slot:
                        raise ValueError("差し込み枠が連続しています: " + english)
                    tokens.append("{" + candidate + "}")
                    previous_was_slot = True
                    position = close + 1
                    literal_start = position
                    continue
        position += 1
    if end > literal_start:
        tokens.append(_literal_token(text[literal_start:end]))

    slots = sum(1 for token in tokens if token.startswith("{"))
    if slots == 0:
        raise ValueError("差し込み枠がありません: " + english)
    if slots == len(tokens):
        raise ValueError("固定部分がありません: " + english)
    return "t:" + ":".join(tokens)


def escape_tsv(value: str) -> str:
    """TSV の 1 セルに書ける形にする（C# の TranslationTsv.Escape と同じ）。"""
    return value.replace("\\", "\\\\").replace("\r", "").replace("\n", "\\n").replace("\t", "\\t")


if __name__ == "__main__":
    # 動作確認用: 引数の文字列の ID を表示する
    import sys

    for argument in sys.argv[1:]:
        print(exact_id(argument), argument)
