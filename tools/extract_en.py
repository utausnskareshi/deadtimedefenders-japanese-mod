# -*- coding: utf-8 -*-
"""
手元にインストールされているゲームから英語の原文を抽出し、翻訳作業用の一覧を作る。

    python tools/extract_en.py --game-dir "<ゲームのフォルダ>"

出力（すべて git の管理外の work/ フォルダに作る。ゲームの文章を含むため、絶対にコミット・配布しないこと）:
    work/en/source.tsv   翻訳 ID・種類・分類・出どころ・英語の原文の一覧
    work/en/stats.txt    分類ごとの件数
    work/decomp/         ゲームのプログラムを逆コンパイルした C#（コード中の文字列を探すためだけに使う）

抽出元:
    1. ゲームのデータ（ScriptableObject・画面の部品）の文字列フィールドのうち、画面に表示されるもの
    2. 会話データ（Conversa の Conversation）の台詞
    3. ゲームのプログラム中の文字列リテラル（$"…" の補間文字列は差し込み枠付きのひな形にする）

必要なもの（開発時だけ。配布物には含めない）:
    - Python 3.12 以降（動作を確かめた版。README と同じ）と tools/requirements.txt のパッケージ（UnityPy など）
    - ilspycmd（.NET の逆コンパイラ。dotnet tool install -g ilspycmd）。--skip-code で省略できる

翻訳 ID の規則は tools/textkeys.py（プラグインの C# 実装と同じ規則）を参照。
"""

from __future__ import annotations

import argparse
import collections
import itertools
import os
import re
import shutil
import struct
import subprocess
import sys
from dataclasses import dataclass, field

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import textkeys  # noqa: E402  （同じフォルダのモジュール）

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA_DIR_NAME = "DeadtimeDefenders_Data"

# ---------------------------------------------------------------------------
# 抽出の設定
# ---------------------------------------------------------------------------

# 画面に表示される文字列を持つフィールド（クラス名 → 配列の添字を [] にしたフィールドのパス。None は全フィールド）
DATA_FIELDS: dict[str, list[str] | None] = {
    "AchievementDefinition": ["_lockedTitle", "_lockedDescription", "_unlockedTitle", "_unlockedDescription"],
    "BountyDefinition": ["_title", "_description", "_bountyTasks[]._description"],
    "CharacterRevealData": ["_title", "_subtitle"],
    "CostumeItemDefinition": ["_title", "_codexDescription"],
    "CostumeTalentItemDefinition": ["_title", "_codexDescription"],
    "CraftingBlueprintItemDefinition": ["_title", "_codexDescription"],
    "CraftingBlueprintItemNanoshotDefinition": ["_title", "_codexDescription"],
    "CraftingMaterialItemDefinition": ["_title", "_codexDescription"],
    "CutsceneMenu": ["_introFrames[].text", "_outroFrames[].text"],
    "DeadtimeDefenders.CodexEntryTable": ["_entries[].Title", "_entries[].Description", "_entries[].FindLocation"],
    "DialogActor": ["displayName"],
    "NPCData": ["displayName"],
    "GameDifficultyData": ["_displayTitle", "_description"],
    "LevelData": ["title", "titleWithThe", "description"],
    "PerkDefinition": ["_title", "_description"],
    "WeaponItemDefinition": ["_title", "_codexDescription"],
    "WeaponModItemDefinition": ["_title", "_codexDescription"],
    "WeaponSkinItemDefinition": ["_title"],
    "WeaponTalentItemDefinition": ["_title", "_codexDescription"],
    "WeaponSkinPaletteData": ["_name"],
    "WeaponManager": ["_weaponRarity[].text"],
    "ControlImageReplace": ["_text"],
    "XpManager": ["_xpGroups[]._graphName"],
    "Rewired.UI.ControlMapper.LanguageData": None,
}

# 敵キャラクターのクラス（クラス名がまちまちなので、名前で列挙せず「_title と _description を持つ Definition 以外のクラス」とする）
ENEMY_FIELDS = {"_title", "_description"}

# 画面の部品に最初から入っている文字（クラス名 → フィールド名）
UI_FIELDS = {
    "TMPro.TextMeshProUGUI": "m_text",
    "TMPro.TextMeshPro": "m_text",
    "UnityEngine.UI.Text": "m_Text",
}

# 文字列を含まないことが分かっていて数が多い部品（読み飛ばして高速化する）
SKIP_CLASSES = {
    "UnityEngine.UI.Image", "Spine.Unity.SkeletonGraphic", "UnityEngine.UI.HorizontalLayoutGroup",
    "UnityEngine.UI.Shadow", "UnityEngine.UI.ContentSizeFitter", "UnityEngine.UI.AspectRatioFitter",
    "UnityEngine.UI.Mask", "Rewired.Data.Mapping.HardwareJoystickMap", "UnityEngine.UI.LayoutElement",
    "UnityEngine.UI.VerticalLayoutGroup", "UnityEngine.UI.CanvasScaler", "Spine.Unity.SkeletonDataAsset",
    "Spine.Unity.SkeletonAnimation", "TMPro.TMP_SubMeshUI", "UnityEngine.UI.Button", "UnityEngine.UI.Scrollbar",
    "Rewired.Data.Mapping.HardwareJoystickTemplateMap", "TMPro.TMP_SpriteAsset", "TMPro.TMP_FontAsset",
    "InputIconMapDefinition", "AudioManager",
}

# 分類（翻訳データのファイル名にも使う）
CATEGORY_FILES = {
    "data": "10_data.tsv",
    "ui": "20_ui.tsv",
    "dialogue": "30_dialogue.tsv",
    "code": "40_code.tsv",
    "controls": "50_controls.tsv",
}

# 逆コンパイルした C# のうち、ゲーム本体ではない（ライブラリ・開発用）ため読まないフォルダとファイル
CODE_SKIP_DIRS = re.compile(r"^(Epic\.|Rewired|Tayx|SimpleJSON|CUDLR|Conversa\.Demo|SciFiArsenal|ArchanorAssets|UnityEngine\.UI|Properties)")
CODE_SKIP_FILES = {
    "Cheats.cs", "CUDLRCommands.cs", "GlyphTests.cs", "QuestTrackingDebug.cs", "StoryModeDebug.cs",
    "SettingsMenuDeveloper.cs", "RandomWeaponGeneratorTests.cs",
    "SciFiBeamStatic.cs",  # 素材集のスクリプト（開発者向けのメッセージだけ）
}

# 画面に表示されない用途（ログ・設定キー・アニメーション名など）の文字列が書かれた行
CODE_SKIP_LINE = re.compile(
    r"Debug\.|Log(Format|Warning|Error)?\(|Exception\(|PlayerPrefs|Animator|SubscribeToEvent|DefinedEvent\(|TriggerEvent"
    r"|GetButton|ActivateControllerMap|Resources\.Load|Shader\.|\[SerializeField|nameof|StringToHash|FindSpriteGlyph"
    r"|GetCustomParameter|Set\w+Parameter|\.Find\(|CompareTag|LayerMask|SceneManager|HasKey|\[\"|CreateAssetMenu"
    # Header( は Unity の [Header("…")] 属性だけを除く（画面の見出しを作る AddHeader("…") は表示文なので除かない）。
    # 一方、response.AddHeader(…) のように部品を通して呼ぶものは、開発用コンソールの HTTP の応答ヘッダーなので除く
    r"|AddComponentMenu|(?<!\w)Header\(|\.AddHeader\(|Tooltip\(|MenuItem\(|PlaySfx|PlaySound|PlayMusic|SetTrigger|SetBool|SetFloat|SetInteger"
    r"|AnimationState|\.SetAnimation\(|AddAnimation\(|GetString\(|SetString\(|ContextMenu\(")

GUID_RE = re.compile(r"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")
LETTERS_RE = re.compile(r"[A-Za-z]{2,}")
IDENTIFIER_RE = re.compile(r"^[A-Za-z0-9_./:#\-]+$")
CAMEL_OR_SNAKE_RE = re.compile(r"[a-z][A-Z]|_")


# ---------------------------------------------------------------------------
# 抽出結果の集約
# ---------------------------------------------------------------------------

@dataclass
class Row:
    """翻訳作業用の一覧の 1 行。"""

    id: str
    kind: str          # exact（完全一致）または template（ひな形）
    category: str      # CATEGORY_FILES のキー
    english: str
    contexts: list[str] = field(default_factory=list)


class Collector:
    """抽出した原文を翻訳 ID ごとにまとめる（同じ原文は 1 行にし、出どころを並べる）。"""

    MAX_CONTEXTS = 4

    def __init__(self) -> None:
        self.rows: dict[str, Row] = {}
        self.rejected: collections.Counter[str] = collections.Counter()

    def add_exact(self, category: str, context: str, english: str) -> None:
        """完全一致の行を追加する。"""
        if not is_text(english):
            return
        self._add(textkeys.exact_id(english), "exact", category, context, english)

    def add_template(self, category: str, context: str, english: str) -> bool:
        """ひな形の行を追加する。ひな形にできない書式なら False。"""
        if not is_text(english) and "{" not in english:
            return False
        try:
            template_id = textkeys.template_id(english)
        except ValueError as error:
            self.rejected[str(error).split(":")[0]] += 1
            return False
        if not is_safe_template(english):
            self.rejected["固定部分が短すぎるひな形"] += 1
            return False
        self._add(template_id, "template", category, context, english)
        return True

    def _add(self, row_id: str, kind: str, category: str, context: str, english: str) -> None:
        row = self.rows.get(row_id)
        if row is None:
            self.rows[row_id] = Row(row_id, kind, category, english, [context])
            return
        if context not in row.contexts and len(row.contexts) < self.MAX_CONTEXTS:
            row.contexts.append(context)

    def write(self, path: str) -> None:
        """一覧を TSV で書き出す（分類・出どころ・ID の順に並べ、差分を見やすくする）。"""
        os.makedirs(os.path.dirname(path), exist_ok=True)
        order = list(CATEGORY_FILES)
        rows = sorted(self.rows.values(), key=lambda r: (order.index(r.category), r.contexts[0], r.id))
        with open(path, "w", encoding="utf-8", newline="\n") as out:
            out.write("id\tkind\tcategory\tcontext\ten\n")
            for row in rows:
                out.write("\t".join([
                    row.id, row.kind, row.category,
                    textkeys.escape_tsv(" / ".join(row.contexts)),
                    textkeys.escape_tsv(row.english),
                ]) + "\n")


def is_text(value: str) -> bool:
    """翻訳の対象になりうる文字列か（英字が 2 文字以上続く部分を含む）。"""
    return bool(value) and bool(LETTERS_RE.search(value))


def is_safe_template(english: str) -> bool:
    """
    ひな形の固定部分が誤って別の文に当てはまらないか。
    固定部分に英字が無い（「{0} ({1})」のような）ひな形は、プラグイン側で「差し込み枠が訳せたときだけ使う」ので安全。
    英字がある場合は、2 文字以上続く英字を含むこと（「x{0}」のような 1 文字の固定部分は、無関係の文にも当てはまってしまう）。
    """
    literal = re.sub(r"\{[A-Za-z0-9_]+(:[^}]*)?\}", "", english)
    visible = re.sub(r"<[^>]*>", "", literal)  # リッチテキストのタグは文字として表示されない
    if re.fullmatch(r"[A-Za-z0-9_]*[./_][A-Za-z0-9_./\-]*", visible.strip()):
        return False  # 「hair/{0}」「Perks.{0}」のような、ファイル名やキーを組み立てる書式
    if not re.search(r"[A-Za-z]", visible):
        return len(visible.strip()) >= 1
    return bool(LETTERS_RE.search(visible))


# ---------------------------------------------------------------------------
# 1. ゲームのデータ（UnityPy）
# ---------------------------------------------------------------------------

def load_environment(game_dir: str, unity_version: str | None):
    """UnityPy でゲームのデータを開き、プログラム（Managed DLL）から型情報を作る準備をする。"""
    try:
        import UnityPy
        from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
        from UnityPy.helpers import TypeTreeHelper
        from UnityPy.helpers.TypeTreeNode import TypeTreeNode
    except ImportError as error:
        raise SystemExit("UnityPy が見つかりません。pip install -r tools/requirements.txt を実行してください: " + str(error))

    data_dir = os.path.join(game_dir, DATA_DIR_NAME)
    env = UnityPy.load(data_dir)
    version = unity_version or detect_unity_version(env)
    generator = TypeTreeGenerator(version)
    generator.load_local_game(game_dir)

    # [SerializeReference] の参照先の型も、生成した型情報で読めるようにする
    # （参照先は MonoBehaviour ではないので、生成器が付ける m_GameObject などの見出しの項目を取り除く）
    header_fields = {"m_GameObject", "m_Enabled", "m_Script", "m_Name"}
    cache: dict = {}

    def reference_node(ref_object, assetfile):
        typ = ref_object["type"]
        cls, ns, asm = (typ["class"], typ["ns"], typ["asm"]) if isinstance(typ, dict) else (getattr(typ, "class"), typ.ns, typ.asm)
        if cls == "":
            return None
        full = f"{ns}.{cls}" if ns else cls
        key = (asm, full)
        if key not in cache:
            nodes = generator.get_nodes(asm if asm.endswith(".dll") else asm + ".dll", full)
            kept = []
            skipping = False
            for node in nodes:
                if node.m_Level == 1:
                    skipping = node.m_Name in header_fields
                if skipping and node.m_Level >= 1:
                    continue
                kept.append(TypeTreeNode(node.m_Level, node.m_Type, node.m_Name, 0, 0, m_MetaFlag=node.m_MetaFlag))
            cache[key] = TypeTreeNode.from_list(kept)
        return cache[key]

    TypeTreeHelper.read_typetree_boost = None  # 高速版は参照先の型の差し替えに対応しないため使わない
    TypeTreeHelper.get_ref_type_node = reference_node
    env.typetree_generator = generator
    return env, generator, version


def detect_unity_version(env) -> str:
    """ゲームのデータファイルに記録された Unity のバージョンを読む。"""
    for obj in env.objects:
        version = getattr(obj.assets_file, "unity_version", None)
        if version:
            return version
    raise SystemExit("Unity のバージョンを判別できませんでした。--unity-version で指定してください。")


def walk_strings(value, path: str, sink: list) -> None:
    """読み取ったデータ（辞書・リスト）をたどり、(パス, 文字列) を集める。配列の添字は [] にまとめる。"""
    if isinstance(value, str):
        sink.append((path, value))
    elif isinstance(value, dict):
        for key, child in value.items():
            walk_strings(child, f"{path}.{key}" if path else key, sink)
    elif isinstance(value, list):
        for child in value:
            walk_strings(child, f"{path}[]", sink)


def extract_assets(env, generator, collector: Collector, log) -> None:
    """ゲームのデータから、表示用の文字列と会話の台詞を集める。"""
    script_cache: dict = {}
    counts: collections.Counter[str] = collections.Counter()
    errors: collections.Counter[str] = collections.Counter()
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        try:
            env.typetree_generator = None  # スクリプトの参照だけを読む（型情報の生成を避けて高速化）
            try:
                base = obj.read(check_read=False)
            finally:
                env.typetree_generator = generator
            script_pointer = base.m_Script
            if not script_pointer:
                continue
            key = (script_pointer.file_id, script_pointer.path_id, obj.assets_file.name)
            if key not in script_cache:
                script = script_pointer.read()
                script_cache[key] = f"{script.m_Namespace}.{script.m_ClassName}".lstrip(".")
            class_name = script_cache[key]
        except Exception as error:  # 壊れた参照などは数えて飛ばす（最後に件数を表示する）
            errors[f"script:{type(error).__name__}"] += 1
            continue

        if class_name.endswith("Conversation") and class_name.startswith("Conversa"):
            extract_conversation(obj, base.m_Name, collector)
            counts["Conversation"] += 1
            continue
        if class_name in SKIP_CLASSES:
            continue
        try:
            tree = obj.read_typetree()
        except Exception as error:
            errors[f"{class_name}:{type(error).__name__}"] += 1
            continue

        strings: list = []
        walk_strings(tree, "", strings)
        if class_name in UI_FIELDS:
            wanted_field = UI_FIELDS[class_name]
            for path, value in strings:
                if path == wanted_field:
                    add_with_template(collector, "ui", "ui:" + class_name.split(".")[-1], value)
            counts[class_name] += 1
            continue

        if class_name == "Rewired.InputManager":
            extract_rewired_actions(tree, collector)
            counts[class_name] += 1
            continue

        fields = DATA_FIELDS.get(class_name, ())
        is_enemy = class_name not in DATA_FIELDS and not class_name.endswith("Definition")
        for path, value in strings:
            if path == "m_Name":
                continue  # 部品やデータの名前（開発用の名前で、画面には表示されない）
            if fields is None or path in (fields or ()) or (is_enemy and path in ENEMY_FIELDS):
                category = "controls" if class_name.startswith("Rewired") else "data"
                add_with_template(collector, category, f"data:{class_name.split('.')[-1]}.{path}", value)
        counts[class_name] += 1

    log(f"  データ: {sum(counts.values())} 個の部品を読みました（読めなかったもの {sum(errors.values())} 個）")
    for name, count in errors.most_common(10):
        log(f"    読めなかった部品: {name} ×{count}")


# 設定の「操作設定」に並ぶ操作の分類（SettingsMenuControls が表示する Rewired の操作の分類 ID: ゲームプレイ・その他・UI）
REWIRED_LISTED_CATEGORIES = {1, 2, 4}


def extract_rewired_actions(tree: dict, collector: Collector) -> None:
    """
    入力管理（Rewired.InputManager）の操作の一覧から、設定の「操作設定」に表示される操作の名前を集める。
    ゲームは、利用者が割り当てを変えられる操作（_userAssignable）のうち決まった分類のものだけを、
    表示名（_descriptiveName）を大文字にして並べる。ほかの操作の名前は画面に出ないので集めない。
    """
    user_data = tree.get("_userData")
    actions = user_data.get("actions", []) if isinstance(user_data, dict) else []
    for action in actions:
        if not isinstance(action, dict):
            continue
        if action.get("_userAssignable") and action.get("_categoryId") in REWIRED_LISTED_CATEGORIES:
            name = action.get("_descriptiveName")
            if isinstance(name, str):
                collector.add_exact("controls", "data:InputManager._userData.actions[]._descriptiveName", name)


def add_with_template(collector: Collector, category: str, context: str, value: str) -> None:
    """完全一致の行を追加し、差し込み枠（{…}）を含む文ならひな形の行も追加する（ゲームが枠を埋めてから表示する場合に備える）。"""
    collector.add_exact(category, context, value)
    if re.search(r"\{[A-Za-z0-9_]+(:[^}]*)?\}", value):
        collector.add_template(category, context, value)
    add_without_edge_sprite(collector, category, context, value)


def add_without_edge_sprite(collector: Collector, category: str, context: str, value: str) -> None:
    """
    文の先頭か末尾にあるボタンのアイコンの枠（{sprite}）を取り除いた文も、完全一致の行として追加する。
    操作にキーやボタンの絵が割り当てられていないと、ゲームは {sprite} を空の文字列に置き換えるため
    （例: キャラクター作成の「CONTINUE {sprite}」は「CONTINUE」だけが表示される）。
    文の途中の {sprite} は、取り除くと不自然な文になるうえ実際には表示されないので扱わない。
    """
    stripped = value.strip()
    if stripped.startswith("{sprite}") or stripped.endswith("{sprite}"):
        collector.add_exact(category, context, value.replace("{sprite}", ""))


# ---------------------------------------------------------------------------
# 2. 会話データ（Conversa）
# ---------------------------------------------------------------------------

CONVERSATION_SKIP = {"next", "previous", "Start", "Conversa.Runtime", "Conversa.Runtime.Nodes", "Assembly-CSharp",
                     "Conversa.Runtime.StackBlocks", "Conversa.Runtime.Properties", "1.0"}


def scan_length_prefixed_strings(raw: bytes) -> list[tuple[int, str]]:
    """
    Unity の直列化データから「4 バイトの長さ + UTF-8 の文字列」を探す。
    会話データは [SerializeReference] を多用していて型情報での厳密な読み取りが難しいため、長さ付き文字列を走査する。
    重なる候補は長いものを優先する。
    """
    candidates = []
    size = len(raw)
    for offset in range(0, size - 3, 4):
        (length,) = struct.unpack_from("<i", raw, offset)
        if 1 <= length <= 20000 and offset + 4 + length <= size:
            chunk = raw[offset + 4:offset + 4 + length]
            try:
                text = chunk.decode("utf-8")
            except UnicodeDecodeError:
                continue
            if all(c.isprintable() or c in "\n\r\t" for c in text):
                candidates.append((offset, offset + 4 + length, text))
    used: list[tuple[int, int]] = []
    chosen = []
    for start, end, text in sorted(candidates, key=lambda c: -(c[1] - c[0])):
        if any(not (end <= u0 or start >= u1) for u0, u1 in used):
            continue
        used.append((start, end))
        chosen.append((start, text))
    chosen.sort()
    return chosen


def is_conversation_text(text: str, conversation_name: str) -> bool:
    """会話データの文字列のうち、台詞などの表示用の文字列らしいものか。"""
    if text in CONVERSATION_SKIP or text == conversation_name or GUID_RE.match(text):
        return False
    if not is_text(text):
        return False
    if re.match(r"^[A-Za-z]+(Step|Node|Event|Data|Property|Action|Task)$", text):
        return False
    if IDENTIFIER_RE.match(text) and CAMEL_OR_SNAKE_RE.search(text):
        return False  # MovementTutorialStep や some_id のような識別子
    return True


def extract_conversation(obj, conversation_name: str, collector: Collector) -> None:
    """1 つの会話データから台詞を集める。台詞は加工前の原文（{HERO} などの目印を含む）のまま完全一致で登録する。"""
    raw = obj.get_raw_data()
    for _, text in scan_length_prefixed_strings(raw):
        if is_conversation_text(text, conversation_name):
            collector.add_exact("dialogue", "dialogue:" + conversation_name, text)


# 会話文の目印のうち、ゲームが色付きの語に置き換えるもの（KeywordManager.TextReplaceKeywords の処理と同じ）
KEYWORD_VARIABLES = {"HERO", "MAX_LEVEL", "MAX_GRIT_LEVEL"}  # 名前や数値に置き換わる（語としては訳さない）
KEYWORD_HARDCODED = {"THE_DEADTIME": "DEADTIME", "XP": "XP"}  # 目印と表示される語が違うもの
KEYWORD_RARITIES = ["COMMON", "RARE", "EPIC", "LEGENDARY", "APEX"]  # レア度（会話文に出てこなくても登録する）


def add_keywords(collector: Collector) -> None:
    """
    会話文の {THE_DEADTIME} や {DEADTIME_DEFENDERS} のような目印から、置き換え後に表示される語を登録する。
    プラグインは、訳文の中で色付きになった英語の語を完全一致で訳す（ColorSpanTranslator）。
    目印の一覧は KeywordManager のデータにあるが型情報で読めないため、会話文に実際に出てくる目印から作る。
    """
    tokens: set[str] = set()
    for row in list(collector.rows.values()):
        if row.category == "dialogue":
            # 目印には {RE-ROLLING} や {THE VOID} のようにハイフンや空白を含むものもある。
            # 大文字小文字が混ざった目印（{MoveAnalog} など）は操作ボタンのアイコンなので対象外。
            tokens.update(re.findall(r"\{([A-Z](?:[A-Z0-9_ \-]*[A-Z0-9])?)\}", row.english))
    for token in sorted(tokens):
        if token in KEYWORD_VARIABLES:
            continue
        word = KEYWORD_HARDCODED.get(token, token.replace("_", " "))
        collector.add_exact("dialogue", "keyword:{" + token + "}", word)
    for rarity in KEYWORD_RARITIES:
        collector.add_exact("dialogue", "keyword:{" + rarity + "}", rarity)


# ---------------------------------------------------------------------------
# 3. プログラム中の文字列リテラル（ilspycmd で逆コンパイルした C#）
# ---------------------------------------------------------------------------

def decompile(game_dir: str, ilspycmd: str, out_dir: str, log) -> None:
    """
    ゲームのプログラム（Assembly-CSharp.dll）を C# に逆コンパイルする（DLL が更新されていなければ前回の結果を使う）。
    出力先は、このツールが作ったもの（印のファイル .source-stamp がある）か、空か、まだ無いときだけ使う。
    --out の指定を誤ったときに、ほかのファイルが入ったフォルダを消してしまわないため。
    """
    dll = os.path.join(game_dir, DATA_DIR_NAME, "Managed", "Assembly-CSharp.dll")
    if not os.path.isfile(dll):
        raise SystemExit("ゲームのプログラムが見つかりません: " + dll)
    stamp = os.path.join(out_dir, ".source-stamp")
    current = f"{os.path.getsize(dll)}:{int(os.path.getmtime(dll))}"
    if os.path.isfile(stamp):
        with open(stamp, encoding="utf-8") as f:
            previous = f.read()
        if previous == current:
            log("  プログラム: 前回の逆コンパイル結果を使います")
            return
        # 印があるのでこのツールが作ったフォルダ。DLL が更新されたか前回が途中で失敗したので、作り直す
        shutil.rmtree(out_dir)
    elif os.path.isdir(out_dir) and os.listdir(out_dir):
        raise SystemExit(
            "逆コンパイルの出力先に、このツールが作ったものではないファイルがあります。消さずに中止します"
            "（空のフォルダか、まだ無いフォルダを --out に指定してください）: " + out_dir
        )
    os.makedirs(out_dir, exist_ok=True)
    # 逆コンパイルが途中で失敗しても次回は作り直せるよう、先に印を書いておく（DLL の情報とは一致しない内容にする）
    with open(stamp, "w", encoding="utf-8") as f:
        f.write("incomplete")
    log("  プログラム: 逆コンパイルしています（数分かかります）…")
    result = subprocess.run([ilspycmd, "-p", "-o", out_dir, dll], capture_output=True, text=True, encoding="utf-8", errors="replace")
    if result.returncode != 0:
        raise SystemExit("ilspycmd が失敗しました（終了コード " + str(result.returncode) + "）:\n" + result.stderr[-2000:])
    with open(stamp, "w", encoding="utf-8") as f:
        f.write(current)


def iter_csharp_strings(source: str):
    """
    C# のソースから文字列リテラルを取り出す。(行番号, 種類, 値) を返す。
    種類は "plain"（通常・逐語的文字列）または "interpolated"（$"…"。差し込み部分は {0}, {1}… に置き換える）。
    コメントと文字リテラルは読み飛ばす。
    """
    i = 0
    line = 1
    size = len(source)
    while i < size:
        c = source[i]
        if c == "\n":
            line += 1
            i += 1
        elif source.startswith("//", i):
            end = source.find("\n", i)
            i = size if end < 0 else end
        elif source.startswith("/*", i):
            end = source.find("*/", i + 2)
            end = size if end < 0 else end + 2
            line += source.count("\n", i, end)
            i = end
        elif c == "'":
            i = skip_char_literal(source, i)
        elif source.startswith('$@"', i) or source.startswith('@$"', i):
            value, end = read_verbatim(source, i + 3, interpolated=True)
            yield line, "interpolated", value
            line += source.count("\n", i, end)
            i = end
        elif source.startswith('$"', i):
            value, end = read_interpolated(source, i + 2)
            yield line, "interpolated", value
            line += source.count("\n", i, end)
            i = end
        elif source.startswith('@"', i):
            value, end = read_verbatim(source, i + 2, interpolated=False)
            yield line, "plain", value
            line += source.count("\n", i, end)
            i = end
        elif c == '"':
            value, end = read_regular(source, i + 1)
            yield line, "plain", value
            i = end
        else:
            i += 1


_ESCAPES = {"n": "\n", "t": "\t", "r": "\r", "\\": "\\", '"': '"', "'": "'", "0": "\0"}


def read_escape(source: str, i: int) -> tuple[str, int]:
    """\\ で始まるエスケープを読む。(文字, 次の位置) を返す。"""
    nxt = source[i + 1] if i + 1 < len(source) else ""
    if nxt == "u":
        return chr(int(source[i + 2:i + 6], 16)), i + 6
    return _ESCAPES.get(nxt, nxt), i + 2


def read_regular(source: str, i: int) -> tuple[str, int]:
    """通常の文字列リテラル（開始の " の次から）を読む。"""
    out = []
    while i < len(source):
        c = source[i]
        if c == "\\":
            ch, i = read_escape(source, i)
            out.append(ch)
        elif c == '"':
            return "".join(out), i + 1
        elif c == "\n":
            break
        else:
            out.append(c)
            i += 1
    return "".join(out), i


def read_verbatim(source: str, i: int, interpolated: bool) -> tuple[str, int]:
    """逐語的文字列（@"…"）を読む。補間付きの場合、差し込み部分は {n} にする。"""
    out = []
    slot = 0
    while i < len(source):
        c = source[i]
        if c == '"':
            if source.startswith('""', i):
                out.append('"')
                i += 2
                continue
            return "".join(out), i + 1
        if interpolated and c == "{":
            if source.startswith("{{", i):
                out.append("{")
                i += 2
                continue
            i = skip_hole(source, i + 1)
            out.append("{" + str(slot) + "}")
            slot += 1
            continue
        if interpolated and source.startswith("}}", i):
            out.append("}")
            i += 2
            continue
        out.append(c)
        i += 1
    return "".join(out), i


def read_interpolated(source: str, i: int) -> tuple[str, int]:
    """補間文字列（$"…"）を読み、差し込み部分を {0}, {1}… に置き換えた書式を返す。"""
    out = []
    slot = 0
    while i < len(source):
        c = source[i]
        if c == "\\":
            ch, i = read_escape(source, i)
            out.append(ch)
        elif c == '"':
            return "".join(out), i + 1
        elif c == "{":
            if source.startswith("{{", i):
                out.append("{")
                i += 2
                continue
            i = skip_hole(source, i + 1)
            out.append("{" + str(slot) + "}")
            slot += 1
        elif source.startswith("}}", i):
            out.append("}")
            i += 2
        elif c == "\n":
            break
        else:
            out.append(c)
            i += 1
    return "".join(out), i


def skip_hole(source: str, i: int) -> int:
    """補間の差し込み部分（{ の次から）を読み飛ばし、対応する } の次の位置を返す。中の括弧や文字列も考慮する。"""
    depth = 0
    while i < len(source):
        c = source[i]
        if c == '"':
            _, i = read_regular(source, i + 1)
            continue
        if c == "'":
            i = skip_char_literal(source, i)
            continue
        if c in "([{":
            depth += 1
        elif c in ")]":
            depth -= 1
        elif c == "}":
            if depth == 0:
                return i + 1
            depth -= 1
        i += 1
    return i


def skip_char_literal(source: str, i: int) -> int:
    """文字リテラル（'a' や '\\n'）を読み飛ばす。"""
    j = i + 1
    if j < len(source) and source[j] == "\\":
        j += 2
        while j < len(source) and source[j] != "'" and j - i < 10:
            j += 1
    else:
        j += 1
    return j + 1 if j < len(source) and source[j] == "'" else i + 1


def looks_like_display_text(value: str) -> bool:
    """コード中の文字列のうち、画面に表示されそうなものか（識別子・パス・キーなどを除く）。"""
    if not is_text(value) or GUID_RE.match(value):
        return False
    stripped = value.strip()
    if IDENTIFIER_RE.match(stripped):
        # 空白の無い識別子のような文字列は、すべて大文字の語（「SELECT」など）だけを残す
        return bool(re.match(r"^[A-Z][A-Z!?.]+$", stripped))
    if re.search(r"(Prefabs?|Assets|Resources)/|\.(prefab|asset|png|json|txt|cs|dll)\b|^[A-Za-z]+\.[A-Za-z]+\(", value):
        return False
    return True


def is_display_word(value: str, code_line: str) -> bool:
    """
    1 語だけの文字列（「Damage」「Newest」など）のうち、画面に表示することがコードの形から分かるものか。
    1 語の文字列は識別子と見分けがつかないため通常は除く（looks_like_display_text）が、次の場所に書かれたものは表示用とみなす。
      - 能力値の欄を作る AddStat("…", …) の最初の引数（「Damage」「Health」）と、見出しを作る AddHeader("…")（「Miscellaneous」）
      - switch 式の腕（=> "…",）。並べ替えの方法の表示名（「Newest」「Rarity」）など
    """
    if not re.fullmatch(r"[A-Z][a-z]+", value):
        return False
    quoted = re.escape('"' + value + '"')
    return bool(re.search(r"Add(?:Stat|Header)\(\s*" + quoted, code_line) or re.search(r"=>\s*" + quoted + r"\s*,\s*$", code_line))


def plural_suffix_variants(value: str, code_line: str) -> list[str]:
    """
    string.Format の書式のうち、複数形の「S」だけを差し込む枠を、"" と "S" で埋めた書式の一覧を返す。
    例: string.Format("{0} MIN{1}", n, (n >= 2) ? "S" : "") の {1} は、単数のとき空になる。
    プラグインのひな形は各枠に 1 文字以上を求めるため、そのままでは単数の表示（「1 MIN」）に当てはまらない。
    そこで「{0} MIN」「{0} MINS」のように、その枠を埋めた書式もひな形として登録する。
    残りの枠の番号は詰めない（訳では元の番号で参照できるようにするため）。
    """
    if not re.search(r'\?\s*"S"\s*:\s*""', code_line):
        return []
    # 大文字の語の直後に空白なしで続く枠（「HR{1}」「MIN{3}」）を、複数形の S の枠とみなす
    slots = list(re.finditer(r"(?<=[A-Z])\{\d+\}", value))
    if not slots:
        return []
    variants = []
    for suffixes in itertools.product(["", "S"], repeat=len(slots)):
        text = value
        # 後ろの枠から置き換えると、前の枠の位置がずれない
        for match, suffix in sorted(zip(slots, suffixes), key=lambda pair: -pair[0].start()):
            text = text[:match.start()] + suffix + text[match.end():]
        variants.append(text)
    return variants


# 文字列の連結（"PRESS {sprite} TO TALK TO " + name など）を見つけるための部品。
# 連結の項は、文字列リテラルか、引数の無い単純な式（変数・プロパティ・引数なしのメソッド呼び出し）に限る。
# 引数付きの呼び出しや演算を含む式は、どこまでが 1 つの項かを正しく判定できないため対象にしない（取りこぼしは許容する）。
CONCAT_LITERAL = r'"(?:[^"\\\n]|\\.)*"'
CONCAT_EXPR = r"[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*(?:\(\))?"
CONCAT_OPERAND = rf"(?:{CONCAT_LITERAL}|{CONCAT_EXPR})"
CONCAT_CHAIN_RE = re.compile(rf"{CONCAT_OPERAND}(?:\s*\+\s*{CONCAT_OPERAND})+")
CONCAT_OPERAND_RE = re.compile(rf"({CONCAT_LITERAL})|({CONCAT_EXPR})")
# 連結の直後に最後の項の続きが来るなら、最後の項を途中で切り出している（"Level " + GetLevel(1) の「GetLevel」で切れるなど）。
# 続きの始まり: 引数付きの呼び出し「(」、添字「[」、メンバー「.」、null 条件「?.」「?[」、型引数「<」、null 免除「!」、後置の「--」。
# 後置の「++」は、後ろに「+」が続く連結として別の判定で除かれる
CONCAT_CONTINUES_RE = re.compile(r"\s*[(\[.?<!-]")


def concatenation_templates(code_line: str) -> list[str]:
    """
    1 行の C# から、文字列リテラルと式を + でつないだ表示文を探し、式の部分を {0}, {1}… にした書式の一覧を返す。
    例: "YOU DON'T HAVE ANY " + text + " STORED IN THE VAULT." → "YOU DON'T HAVE ANY {0} STORED IN THE VAULT."
    ゲームはつないだ後の文を表示するため、原文の一覧には文字列リテラルの断片ではなく、この書式をひな形として載せる。
    次のものは返さない。
      - より長い連結の一部（前後にさらに + が続く。式の項を正しく切り出せていない）
      - 最後の項が途中で切れているもの（後ろに引数付きの呼び出し「(…)」・添字「[…]」・メンバー「.」などが続く）
      - 最初の項が式の途中から始まるもの（直前に「.」がある）
      - 補間文字列（$"…"）・逐語的文字列（@"…"）・string.Format の書式（{0} を含む）を含む連結
      - 固定部分に 3 文字以上続く英字が無いもの（「{sprite} {0}」「{0} or {1}」のような書式は、無関係の文にも当てはまってしまう）
    """
    templates: list[str] = []
    for chain in CONCAT_CHAIN_RE.finditer(code_line):
        if re.search(r"\+\s*$", code_line[:chain.start()]) or re.match(r"\s*\+", code_line[chain.end():]):
            continue
        if CONCAT_CONTINUES_RE.match(code_line, chain.end()):
            continue
        # 直前に「.」があるなら、最初の項はもっと左から続く式の途中（Get(1).Name の「Name」から始まるなど）。
        # その式がさらに長い連結の一部か（"A: " + x.Get<T>().Name + " B" など）を判定できないため使わない
        if re.search(r"\.\s*$", code_line[:chain.start()]):
            continue
        parts: list[str] = []
        slot = 0
        has_literal = False
        valid = True
        for operand in CONCAT_OPERAND_RE.finditer(chain.group(0)):
            if operand.group(1) is not None:
                literal_start = chain.start() + operand.start()
                if literal_start > 0 and code_line[literal_start - 1] in "$@":
                    valid = False
                    break
                value, _ = read_regular(code_line, literal_start + 1)
                if re.search(r"\{\d", value):
                    valid = False
                    break
                parts.append(value)
                has_literal = True
            else:
                parts.append("{" + str(slot) + "}")
                slot += 1
        if not valid or not has_literal or slot == 0:
            continue
        text = "".join(parts)
        literal = re.sub(r"<[^>]*>", "", re.sub(r"\{[A-Za-z0-9_]+\}", "", text))
        if not re.search(r"[A-Za-z]{3,}", literal) or not looks_like_display_text(re.sub(r"\{[A-Za-z0-9_]+\}", "X", text)):
            continue
        templates.append(text)
    return templates


# 能力値の欄を作るメソッド（StatsMenu.AddStat・AddStatZero と ItemDetailsBox.AddStat）の呼び出しの始まり。
# メソッドの定義（「protected void AddStat(string label, …, string suffix = "")」）にも当てはまるが、
# 定義の最後の引数の既定値は空文字列なので、ひな形は作られない
STAT_CALL_RE = re.compile(r"\bAddStat(?:Zero)?\(")
# 単位（suffix）の引数を持つ AddStat のうち、引数が最も少ないもの（StatsMenu.AddStat(label, value, displayPercentage, format, suffix)）の引数の数。
# これより少ない呼び出しは単位を渡していない（最後の引数は数値の書式やラベル）
STAT_SUFFIX_MIN_ARGUMENTS = 5


def split_call_arguments(code_line: str, open_index: int) -> list[str] | None:
    """
    code_line[open_index] の「(」で始まる呼び出しの引数を、最上位の「,」で区切った一覧にして返す（前後の空白は除く）。
    文字列リテラル（通常・逐語的・補間）と文字リテラルの中の「,」や括弧は区切りとみなさない。
    閉じの「)」が同じ行に無ければ None を返す（複数行にわたる呼び出しは扱わない。取りこぼしは許容する）。
    型引数の「<…>」は括弧として数えない（AddStat の引数には現れない。現れた場合は引数の数を誤り、ひな形を作らないことがあるだけ）。
    """
    depth = 0
    start = open_index + 1
    arguments: list[str] = []
    i = open_index
    while i < len(code_line):
        c = code_line[i]
        if c == "'":
            i = skip_char_literal(code_line, i)
            continue
        if code_line.startswith('$@"', i) or code_line.startswith('@$"', i):
            _, i = read_verbatim(code_line, i + 3, interpolated=True)
            continue
        if code_line.startswith('$"', i):
            _, i = read_interpolated(code_line, i + 2)
            continue
        if code_line.startswith('@"', i):
            _, i = read_verbatim(code_line, i + 2, interpolated=False)
            continue
        if c == '"':
            _, i = read_regular(code_line, i + 1)
            continue
        if c in "([{":
            depth += 1
        elif c in ")]}":
            depth -= 1
            if depth == 0:
                arguments.append(code_line[start:i].strip())
                return arguments
        elif c == "," and depth == 1:
            arguments.append(code_line[start:i].strip())
            start = i + 1
        i += 1
    return None


def stat_suffix_templates(code_line: str) -> list[str]:
    """
    1 行の C# から能力値の欄を作る AddStat(…) の呼び出しを探し、最後の引数（単位。suffix）の文字列リテラルから
    「{0}」+ 単位 の書式を作って返す。例: AddStat("Rate of Fire", …, "N2", IsMelee ? string.Empty : " BPS") → "{0} BPS"
    StatsMenu.AddStat は数値の文字列に単位をつないで表示する（statsRowElement.SetValue(text2 + suffix)）ため、
    画面には「1.52 BPS」のような文が出る。単位の文字列（" BPS"）の完全一致の訳だけでは当てはまらないので、
    数値の部分を枠にしたひな形も登録する（2026-12-13 の実機テストの G-4）。
    次のものは返さない。
      - 引数が STAT_SUFFIX_MIN_ARGUMENTS 個より少ない呼び出し（最後の引数が単位ではなく、数値の書式（"N2"）のことがある）
      - 英字が 2 文字以上続かない文字列（数値の書式「N0」「0.###」や空文字列）
      - 波括弧・改行・タブを含む文字列（枠が 1 つのひな形にならない）。
        補間文字列（$"…"）の差し込みは {0} などに置き換わって波括弧を含むので、ここで除かれる
        （差し込みの無い補間文字列は通常の文字列と同じなので、単位として扱う）
      - 閉じの「)」が同じ行に無い呼び出し
    """
    templates: list[str] = []
    for call in STAT_CALL_RE.finditer(code_line):
        arguments = split_call_arguments(code_line, call.end() - 1)
        if arguments is None or len(arguments) < STAT_SUFFIX_MIN_ARGUMENTS:
            continue
        # 最後の引数は「" BPS"」のほか、「IsMelee ? string.Empty : " BPS"」のような式のこともあるので、中の文字列をすべて見る
        for _, _, value in iter_csharp_strings(arguments[-1]):
            if re.search(r"[A-Za-z]{2,}", value) and not re.search(r"[{}\r\n\t]", value):
                templates.append("{0}" + value)
    return templates


def extract_code(decomp_dir: str, collector: Collector, log) -> None:
    """逆コンパイルした C# から、表示用らしい文字列リテラルを集める。"""
    files = 0
    for root, dirs, names in os.walk(decomp_dir):
        relative = os.path.relpath(root, decomp_dir)
        if relative != "." and CODE_SKIP_DIRS.match(relative):
            dirs[:] = []
            continue
        for name in names:
            if not name.endswith(".cs") or name in CODE_SKIP_FILES:
                continue
            path = os.path.join(root, name)
            with open(path, encoding="utf-8", errors="replace") as f:
                source = f.read()
            lines = source.split("\n")
            context = "code:" + os.path.splitext(name)[0]
            for line_number, kind, value in iter_csharp_strings(source):
                text_line = lines[line_number - 1] if line_number - 1 < len(lines) else ""
                if CODE_SKIP_LINE.search(text_line):
                    continue
                if kind == "interpolated" and re.search(r"\{\d+\}", value):
                    # 差し込み枠の外に英語がある書式と、「名前 (個数)」の形の書式だけをひな形にする
                    if is_text(re.sub(r"\{\d+\}", "", value)) or re.fullmatch(r"\{0\} \(\{1\}\)", value):
                        collector.add_template("code", context, value)
                    continue
                if not looks_like_display_text(value) and not is_display_word(value, text_line):
                    continue
                collector.add_exact("code", context, value)
                if re.search(r"\{\d+(:[^}]*)?\}", value):
                    # string.Format の書式: 表示されるのは枠を埋めた後の文なので、ひな形も登録する。
                    # 複数形の S を枠で付ける書式（「{0} MIN{1}」）は、S の有り無しを埋めた形（「{0} MIN」「{0} MINS」）だけを登録し、
                    # 元の書式は登録しない。元の書式の S の枠は、どんな文字列にも当てはまるため、関係のない語にまで当てはまって
                    # 崩れた訳になる（「Proximity Mines」→「Proximity分」）。表示される文は、埋めた形ですべて訳せる。
                    variants = plural_suffix_variants(value, text_line)
                    if not variants:
                        collector.add_template("code", context, value)
                    for variant in variants:
                        collector.add_template("code", context, variant)
                elif "{sprite}" in value:
                    # {sprite} はボタンのアイコン（<sprite=…>）に置き換えてから表示されるので、ひな形も登録する
                    collector.add_template("code", context, value)
                    add_without_edge_sprite(collector, "code", context, value)
            # 文字列の連結で組み立てる表示文と、能力値の欄の「数値 + 単位」（1 行の中で完結するもの）
            for text_line in lines:
                if CODE_SKIP_LINE.search(text_line) or '"' not in text_line:
                    continue
                for template in concatenation_templates(text_line):
                    collector.add_template("code", context, template)
                for template in stat_suffix_templates(text_line):
                    collector.add_template("code", context, template)
            files += 1
    log(f"  プログラム: {files} 個のファイルを読みました")


# ---------------------------------------------------------------------------
# 入口
# ---------------------------------------------------------------------------

def is_within(path: str, folder: str) -> bool:
    """path が folder そのものか、その中にあるかを返す（大文字・小文字と区切り文字の違いは OS の規則に合わせて無視する）。"""
    path_n = os.path.normcase(os.path.realpath(path))
    folder_n = os.path.normcase(os.path.realpath(folder))
    try:
        return os.path.commonpath([path_n, folder_n]) == folder_n
    except ValueError:
        # ドライブが違うなど、共通の親フォルダが無い
        return False


def find_ilspycmd(explicit: str | None) -> str | None:
    """ilspycmd の場所を探す（指定 → PATH の順）。"""
    if explicit:
        return explicit
    return shutil.which("ilspycmd")


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="ゲームから英語の原文を抽出し、翻訳作業用の一覧（work/en/source.tsv）を作ります。")
    parser.add_argument("--game-dir", required=True, help="Deadtime Defenders のインストール先（DeadtimeDefenders.exe のあるフォルダ）")
    parser.add_argument("--out", default=os.path.join(REPO_ROOT, "work"), help="出力先のフォルダ（既定: リポジトリの work/）")
    parser.add_argument("--ilspycmd", help="ilspycmd の実行ファイル（省略時は PATH から探す）")
    parser.add_argument("--unity-version", help="ゲームの Unity のバージョン（省略時は自動判別）")
    parser.add_argument("--skip-code", action="store_true", help="プログラム中の文字列を抽出しない（ilspycmd が無い場合）")
    args = parser.parse_args(argv)

    game_dir = os.path.abspath(args.game_dir)
    if not os.path.isdir(os.path.join(game_dir, DATA_DIR_NAME)):
        print("ゲームのフォルダではありません（" + DATA_DIR_NAME + " がありません）: " + game_dir, file=sys.stderr)
        return 1

    out_dir = os.path.abspath(args.out)
    # 出力にはゲームの文章が入る。リポジトリの中では、git の管理外にしてある work/ の中にだけ書く
    if is_within(out_dir, REPO_ROOT) and not is_within(out_dir, os.path.join(REPO_ROOT, "work")):
        print(
            "出力先がリポジトリの中の work フォルダの外です。ゲームの文章が git の管理対象に入るおそれがあるため中止します"
            "（work の中か、リポジトリの外を指定してください）: " + out_dir,
            file=sys.stderr,
        )
        return 1
    collector = Collector()

    def log(message: str) -> None:
        print(message, flush=True)

    log("ゲームのデータを読んでいます…")
    env, generator, version = load_environment(game_dir, args.unity_version)
    log(f"  Unity {version}")
    extract_assets(env, generator, collector, log)

    if args.skip_code:
        log("プログラム中の文字列は抽出しません（--skip-code）")
    else:
        ilspycmd = find_ilspycmd(args.ilspycmd)
        if not ilspycmd:
            print("ilspycmd が見つかりません。dotnet tool install -g ilspycmd を実行するか、--ilspycmd で場所を指定してください（--skip-code で省略も可）。", file=sys.stderr)
            return 1
        decomp_dir = os.path.join(out_dir, "decomp")
        decompile(game_dir, ilspycmd, decomp_dir, log)
        extract_code(decomp_dir, collector, log)

    add_keywords(collector)

    source_path = os.path.join(out_dir, "en", "source.tsv")
    collector.write(source_path)

    stats = collections.Counter((row.category, row.kind) for row in collector.rows.values())
    lines = [f"{category}\t{kind}\t{count}" for (category, kind), count in sorted(stats.items())]
    lines += [f"ひな形にしなかった書式\t{reason}\t{count}" for reason, count in collector.rejected.most_common()]
    with open(os.path.join(out_dir, "en", "stats.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    log(f"{len(collector.rows)} 行を書き出しました: {source_path}")
    for line in lines:
        log("  " + line)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
