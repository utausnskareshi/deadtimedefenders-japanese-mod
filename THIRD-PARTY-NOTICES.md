# 第三者のソフトウェアとフォントについて

このパッチのプログラムは MIT ライセンスです（`LICENSE` を参照）。翻訳データは MIT ライセンスの対象外です（`README` の「ライセンス」を参照）。

パッチツール（`DeadtimeDefendersJP-Patcher.exe`）には、以下のオープンソースソフトウェアとフォントを **改変せずに** 埋め込んでおり、
「日本語化する」を押すとゲームフォルダへコピーします。ライセンス文の全文は、配布用 zip とリポジトリの `licenses` フォルダにあります。

## BepInEx 一式

パッチツールには、BepInEx 公式リリースの zip をそのまま埋め込んでいます。

| 項目 | 内容 |
|---|---|
| ファイル | `BepInEx_win_x64_5.4.23.6.zip` |
| 入手元 | https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6 |
| SHA-256 | `6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755` |

ビルド時にこの SHA-256 と一致することを確認しており、パッチツールも起動のたびに同じ値で自己検証します。
zip に含まれる `changelog.txt` だけは、動作に不要なためゲームフォルダへコピーしません。

zip に含まれるソフトウェアと、それぞれのライセンスは次のとおりです。

| ソフトウェア | バージョン | ライセンス | ソースコード | ゲームフォルダに置かれるファイル | ライセンス文 |
|---|---|---|---|---|---|
| BepInEx | 5.4.23.6 | MIT | https://github.com/BepInEx/BepInEx/tree/v5.4.23.6 | `BepInEx\core\BepInEx.dll`、`BepInEx.Preloader.dll` | `BepInEx-LICENSE.txt` |
| BepInEx.Harmony | コミット `d4cdcb4`（タグなし） | MIT | https://github.com/BepInEx/BepInEx.Harmony/tree/d4cdcb4cdeac14a0b77012165f5f5a9f5032a9fa | `BepInEx\core\BepInEx.Harmony.dll`、`0Harmony20.dll`、`HarmonyXInterop.dll` | `BepInEx.Harmony-LICENSE.txt` |
| HarmonyX | 2.9.0 | MIT | https://github.com/BepInEx/HarmonyX/tree/v2.9.0 | `BepInEx\core\0Harmony.dll` | `HarmonyX-LICENSE.txt` |
| MonoMod | 22.01.29.01 | MIT | https://github.com/MonoMod/MonoMod/tree/v22.01.29.01 | `BepInEx\core\MonoMod.RuntimeDetour.dll`、`MonoMod.Utils.dll` | `MonoMod-LICENSE.txt` |
| Mono.Cecil | 0.10.4 | MIT | https://github.com/jbevain/cecil/tree/0.10.4 | `BepInEx\core\Mono.Cecil*.dll` | `Mono.Cecil-LICENSE.txt` |
| UnityDoorstop | 4.6.0 | LGPL-2.1 | https://github.com/NeighTools/UnityDoorstop/tree/v4.6.0 | `winhttp.dll`、`doorstop_config.ini`、`.doorstop_version` | `UnityDoorstop-LICENSE.txt` |

`BepInEx\core` にある `.xml` ファイルは、同じ名前の DLL に付属する説明書きです。

## UnityDoorstop（LGPL-2.1）について

`winhttp.dll` は UnityDoorstop の公式のバイナリで、このパッチでは改変していません。LGPL-2.1 に基づき、次のことをお知らせします。

- ソースコード（v4.6.0）は、このパッチの配布ページ <https://github.com/utausnskareshi/deadtimedefenders-japanese-mod/releases> に
  `UnityDoorstop-4.6.0-src.zip` として置いています。上の表の URL（v4.6.0 のタグ）からも入手できます。
- `winhttp.dll` は独立したファイルとしてゲームフォルダに置かれるので、利用者が自分でビルドしたものに差し替えられます。
- ライセンス文の全文は `licenses\UnityDoorstop-LICENSE.txt` にあります。

## フォント

日本語の表示に、次のフォントを同梱しています。いずれも SIL Open Font License 1.1 に基づいて、フォントファイルを改変せずに同梱しています。
ライセンス文は `licenses` フォルダのほか、ゲームフォルダのフォントと同じ場所（`BepInEx\plugins\DeadtimeDefendersJP\fonts\`）にも置きます。

| フォント | バージョン | 著作権者 | 入手元 | ゲームフォルダに置かれるファイル | ライセンス文 |
|---|---|---|---|---|---|
| Noto Sans JP（Medium、Black） | 2.004 | © 2014-2021 Adobe | https://github.com/notofonts/noto-cjk/tree/Sans2.004/Sans/SubsetOTF/JP | `fonts\NotoSansJP-Medium.otf`、`NotoSansJP-Black.otf` | `NotoSansJP-OFL.txt` |
| M PLUS Rounded 1c（ExtraBold） | 1.060 | Copyright 2016 The Rounded M+ Project Authors. | https://github.com/google/fonts/tree/bc0a790ea62a542b47a4ba2478249c0625057ae4/ofl/mplusrounded1c | `fonts\MPLUSRounded1c-ExtraBold.ttf` | `MPLUSRounded1c-OFL.txt` |

日本語化プラグインは、ゲームの実行中にこれらのフォントから文字の画像をメモリ上で作って表示に使います。改変したフォントファイルを作ったり保存したりはしません。

## 同梱していないもの

- Deadtime Defenders のプログラム、画像、音声、英語の原文などのデータは一切含んでいません。
  翻訳データに含まれるのは、翻訳 ID（英語の原文から計算したハッシュ値）、日本語訳、出どころを示すメモ（ゲーム内部のデータ名）だけです。
- パッチツールの実行に使う .NET Framework 4.8 は Windows の一部のため、同梱していません。

Deadtime Defenders は Arcane Embers をはじめとする権利者の著作物です。このパッチは非公式のもので、権利者とは関係がありません。
