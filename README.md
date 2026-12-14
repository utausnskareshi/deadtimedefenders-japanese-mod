# Deadtime Defenders 日本語化パッチ（非公式）

Epic Games版 **Deadtime Defenders** の画面表示を日本語にする、非公式のファン制作パッチです。

- ボタン 1 つで日本語化でき、同じボタンでいつでも元に戻せます。
- ゲーム本体のファイルは書き換えません（ゲームフォルダにファイルを追加するだけです）。
- セーブデータには一切触れません。パッチツールもゲーム内のプラグインも、インターネットに接続しません。

> **ご注意**
> このパッチは Arcane Embers の公式のものではありません。利用は自己責任でお願いします。
> このパッチについて、ゲームの開発元へ問い合わせないでください。

## 動作環境

- Windows 10 / 11（64bit）
- Epic Games版 Deadtime Defenders（動作確認: バージョン 1.0.6）
  - 新しい Epic Games Launcher と従来の Epic Games Launcher の、どちらでインストールしたものにも対応しています。
- 追加でインストールが必要なものはありません。動作に必要な .NET Framework 4.8 は、Windows 10 / 11 に標準で入っています。

## 使い方

1. [Releases](https://github.com/utausnskareshi/deadtimedefenders-japanese-mod/releases) から最新の配布 zip をダウンロードし、**すべて展開**します（zip の中から直接実行しないでください）。
2. ゲームが起動している場合は終了します。
3. `DeadtimeDefendersJP-Patcher.exe` を実行します。
   - ゲームがインストールされていない場合は、その旨を表示して終了します。
4. **「日本語化する」** を押します。
5. いつもどおり Epic Games Launcher からゲームを起動すると、日本語で表示されます。

### 元に戻す

もう一度 `DeadtimeDefendersJP-Patcher.exe` を実行し、**「元に戻す」** を押します（日本語化した後は、ボタンが「元に戻す」に変わっています）。
追加したファイルと、ゲームの起動時に BepInEx が作ったファイル（ログや設定ファイル）をすべて取り除き、
ゲームフォルダが日本語化する前と同じ状態になったかを照合して、結果を表示します。

### 「要修復」「更新があります」と表示されたら

| 表示 | 意味 | 対処 |
|---|---|---|
| 要修復 | 追加したファイルの一部が無くなったか、内容が変わっています。 | 「修復する」を押すと、いったん元に戻してから日本語化し直します。 |
| 日本語化済み（更新があります） | 古い版のパッチツールで日本語化しています。 | 「更新する」を押すと、新しい版の内容に入れ替えます。 |

### 初回実行時の警告について

このツールにはコード署名が無いため、初回実行時に「Windows によって PC が保護されました」と表示されることがあります。
「詳細情報」→「実行」で起動できます。
zip が壊れていたり書き換えられたりしていないかは、同時に配布している `.sha256` の値と、zip の SHA-256 を比べて確認できます。

```powershell
Get-FileHash .\DeadtimeDefendersJP-Patcher-v1.0.0.zip -Algorithm SHA256
```

## 日本語化される範囲

メニュー、設定画面、操作説明、アイテム・武器・敵・図鑑の名前と説明、会話、チュートリアル、カットシーンの文章、実績やバウンティなど、
ゲームが文字として表示するテキスト（約 1,800 件）を日本語にします。

- キャラクター・敵・武器の名前と、レア度（コモン、レア、エピック…）はカタカナで表記しています。
- 翻訳は画面に表示する直前に行います。ゲームの内部のデータやセーブデータは英語のままなので、元に戻しても遊んでいたデータはそのまま使えます。

次のものは日本語になりません。

- 画像に描き込まれた文字（タイトルロゴなど）。
- ゲーム内のお知らせ欄（インターネットから配信される内容のため）。
- プレイヤーが入力した名前など、入力欄の文字。
- ゲームの更新で新しく追加された文言（翻訳が追加されるまで英語で表示されます）。

## 注意事項

- **ゲームの更新**: ゲームが更新されると、新しい文言が英語のまま表示されたり、一部が日本語にならなくなったりすることがあります。
  その場合も、ゲームは英語の表示のまま遊べます。パッチツールを実行して状態を確認し、必要なら新しい版のパッチをお使いください。
- **他の MOD との併用**: 既に BepInEx 5 を導入している場合は、BepInEx には手を加えず、日本語化プラグインだけを追加・削除します。
  このパッチで日本語化した後に他のプラグインを追加した場合は、「元に戻す」を押しても BepInEx 本体は残します（他のプラグインが動かなくならないようにするためです）。
  BepInEx 6 や、`winhttp.dll` を使う別の MOD ローダーとは併用できません。
- **ウイルス対策ソフトの警告**: `winhttp.dll` は、ゲームの起動時に BepInEx を読み込ませるためのファイルです（UnityDoorstop の公式のもので、改変していません）。
  「正規のプログラムに別の DLL を読み込ませる」という動作のため、誤検出されることがあります。心配な場合は、使用をやめて「元に戻す」を実行してください。
- **翻訳の作成方法**: 翻訳は AI（Claude）を用いて作成し、用語の統一と機械的な検証を行っています。
  誤訳や不自然な表現が残っている可能性があります。修正の提案を歓迎します。

## うまくいかないとき

| 症状 | 対処 |
|---|---|
| 「Deadtime Defenders が見つかりませんでした」と表示される | Epic Games版がインストール済みか確認してください。Steam 版など、Epic Games版以外には対応していません。 |
| 「ゲームが起動中です」と表示される | ゲームを終了してから、もう一度実行してください。 |
| 「管理者としてこのツールを起動し直しますか？」と表示される | ゲームフォルダに書き込む権限がありません（Program Files などにインストールしている場合）。「はい」を押すと、管理者として起動し直します。 |
| 日本語にならない | パッチツールを実行し、「日本語化済み」と表示されるか確認してください。「要修復」なら「修復する」を押します。 |
| 文字が □ になる・表示が崩れる | 「元に戻す」→「日本語化する」をやり直してください。改善しない場合は、ゲームフォルダの `BepInEx\LogOutput.log` を添えて報告してください。 |

Epic Games Launcher の「確認」（ファイルの検証）を実行しても、このパッチが追加したファイルは削除されません。取り除くには「元に戻す」を使ってください。

## 何が追加されるのか

ゲームのフォルダ（`DeadtimeDefenders.exe` がある場所）に、次のものが追加されます。既にあるファイルを上書きすることはありません。

| 追加されるもの | 役割 |
|---|---|
| `winhttp.dll`、`doorstop_config.ini`、`.doorstop_version` | ゲームの起動時に BepInEx を読み込むためのもの（UnityDoorstop） |
| `BepInEx\core\` | MOD を読み込む仕組み（BepInEx 5.4.23.6、公式リリースのまま） |
| `BepInEx\plugins\DeadtimeDefendersJP\DeadtimeDefendersJP.Plugin.dll` | 日本語化プラグイン |
| `BepInEx\plugins\DeadtimeDefendersJP\translations\` | 翻訳データ |
| `BepInEx\plugins\DeadtimeDefendersJP\fonts\` | 日本語フォント（Noto Sans JP、M PLUS Rounded 1c）とそのライセンス |
| `DeadtimeDefendersJP-install.json` | 何を追加したかの記録（元に戻すときに使います） |

ゲームを起動すると、BepInEx が `BepInEx\config\` や `BepInEx\LogOutput.log` などを自動で作ります。これらも「元に戻す」で削除されます。

## 設定

一度ゲームを起動すると、`BepInEx\config\ddjp.japanese.cfg` が作られます。メモ帳で編集できます。

| 項目 | 既定値 | 内容 |
|---|---|---|
| `[Display]` の `ShrinkToFit` | `true` | 日本語の文が枠に収まらず「…」で省略されるとき、その表示だけ文字を縮めて全文を表示します（元の大きさの半分まで）。`false` にすると省略されたまま表示します。 |
| `[Debug]` の `LogUntranslated` | `false` | `true` にすると、翻訳の無い文字列を `BepInEx\LogOutput.log` に `[未翻訳]` として書き出します（翻訳の追加に協力いただくとき用）。 |

## コマンドラインから使う

画面を出さずに操作することもできます。

```text
DeadtimeDefendersJP-Patcher.exe --status     検出したゲームと現在の状態を表示します
DeadtimeDefendersJP-Patcher.exe --apply      日本語化します
DeadtimeDefendersJP-Patcher.exe --restore    元に戻します
DeadtimeDefendersJP-Patcher.exe --repair     修復します（古い版で日本語化していた場合は更新します）
DeadtimeDefendersJP-Patcher.exe --help       使い方を表示します
```

終了コード: 0 = 成功、1 = ゲームが見つからない、2 = 失敗、3 = ゲームが起動中、5 = 権限不足、64 = 引数の誤り

このツールは画面のあるアプリのため、コマンド プロンプトや PowerShell で直接実行すると、終了を待たずに次の入力に戻ります（バッチファイルの中では終了を待ちます）。終了を待って終了コードを受け取るには、次のように実行してください。

```text
コマンド プロンプト: start "" /wait DeadtimeDefendersJP-Patcher.exe --apply   （終了コードは %ERRORLEVEL%）
PowerShell: (Start-Process .\DeadtimeDefendersJP-Patcher.exe -ArgumentList '--apply' -Wait -PassThru -NoNewWindow).ExitCode
```

## 仕組み

- MOD ローダー [BepInEx](https://github.com/BepInEx/BepInEx) を使い、ゲームの起動時に日本語化プラグインを読み込みます。
- プラグインは、ゲームが文字を画面に表示する直前に、翻訳データにある文言を日本語に置き換えます。翻訳の無い文言は英語のまま表示します。
- 日本語の文字は、同梱のフォントから実行時にフォントを作り、ゲームのフォントの代替（フォールバック）として登録して表示します。
  本文は Noto Sans JP Medium、見出しは Noto Sans JP Black、丸みのある見出し用の書体は M PLUS Rounded 1c ExtraBold で表示します。
- 日本語は英語より 1 文字の幅が広いため、名前などが枠に収まらず「…」で省略されることがあります。
  その場合は、省略された表示だけ文字を縮めて全文を表示します（設定 `ShrinkToFit` で無効にできます）。
- パッチツールは、日本語化する前のゲームフォルダの状態と、何を追加したかを記録し、「元に戻す」ではその記録に従って取り除きます。

## 翻訳の修正に協力する

翻訳データは [translations/ja](translations/ja) にあります。タブ区切りのテキストファイル（UTF-8）で、1 行が 1 つの文言です。

```text
翻訳 ID<TAB>日本語訳<TAB>メモ（ゲーム内の出どころ）
```

- 翻訳 ID は、英語の原文から計算したハッシュ値です。リポジトリにはゲームの英語の原文を含めていません。
  原文との対応表は、ゲームをお持ちの方が手元で作れます（後述の「翻訳作業用のツール」）。
- 訳の中の `\n` は改行です。`{0}` や `{HERO}` などの目印と、`<color=…>` などのタグは、原文と同じ数だけ残してください。
- ゲームフォルダの `BepInEx\plugins\DeadtimeDefendersJP\translations\` の中のファイルを書き換えると、次の起動から反映されます。
  ただし書き換えると、パッチツールでは「要修復」と表示されます（「修復する」を押すと配布時の内容に戻ります）。

## ビルド方法

必要なもの: Windows、.NET SDK 8 以降、Epic Games版 Deadtime Defenders のインストール。
プラグインのビルドにゲームの DLL を参照するためです。ゲームのファイルは参照するだけで、リポジトリにも配布物にも含めません。

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1
```

BepInEx・フォントなどの取得と検証（SHA-256）、ビルド、配布用 zip の作成までを行い、`dist` フォルダに出力します。

| フォルダ | 内容 |
|---|---|
| `src\DeadtimeDefendersJP.Plugin` | ゲーム内で動く BepInEx プラグイン（翻訳、フォント） |
| `src\DeadtimeDefendersJP.Core` | ゲームの検出、適用、復元のロジック |
| `src\DeadtimeDefendersJP.Patcher` | パッチツール本体（画面とコマンドライン） |
| `translations\ja` | 翻訳データ |
| `tools` | ビルド、依存物の取得、翻訳作業用のスクリプト |
| `licenses` | 同梱しているソフトウェアとフォントのライセンス文 |

### 翻訳作業用のツール

必要なもの: Python 3.12 以降、[ILSpy のコマンドライン版](https://github.com/icsharpcode/ILSpy)（`dotnet tool install -g ilspycmd`）。

```powershell
python -m pip install -r tools\requirements.txt
python tools\extract_en.py --game-dir "<ゲームのフォルダ>"   # 原文の一覧を work\en\source.tsv に作る
python tools\build_translations.py                          # work\ja\out\*.tsv の訳を translations\ja に取り込む（既にある訳は残す。作業結果で上書きするには --overwrite）
python tools\translation_qa.py                              # 目印・タグの過不足などを調べ、work\qa\report.txt に書く
```

`work` フォルダにはゲームの英語の原文が入ります。`.gitignore` で除外しています。コミットや公開はしないでください。

## 免責事項

- このパッチは非公式のもので、Arcane Embers とは関係がありません。
- ゲームの開発元が MOD の利用を明示的に許可しているわけではありません。利用は自己責任でお願いします。
- このパッチの利用によって生じたいかなる損害についても、作者は責任を負いません。

## ライセンス

- このリポジトリのプログラム（ソースコード、スクリプト、ビルド用のファイル）は [MIT ライセンス](LICENSE) です。
- **翻訳データ（`translations` フォルダ）は MIT ライセンスの対象外です。**
  翻訳データはゲームの文章をもとにした二次的著作物で、もとの文章の権利はゲームの権利者に帰属します。
  ゲームを所有する方が、日本語で遊ぶために利用することを目的として提供しています。
- 同梱している第三者のソフトウェアとフォントのライセンスは、[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照してください。

## 権利について

- Deadtime Defenders およびその名称・内容に関する権利は、Arcane Embers をはじめとする権利者に帰属します。
- このリポジトリと配布物には、ゲーム本体のファイル（プログラム、画像、音声、英語の原文）を含めていません。
  翻訳データに含まれるのは、翻訳 ID（ハッシュ値）、日本語訳、出どころを示すメモ（ゲーム内部のデータ名）だけです。
- 権利者から要請があった場合は、速やかに公開を停止します。
