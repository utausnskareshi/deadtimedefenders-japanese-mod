<#
.SYNOPSIS
    ビルドに必要な第三者の配布物を公式の配布元から取得し、SHA-256 を検証して third_party へ置きます。

.DESCRIPTION
    取得するもの:
      - BepInEx 5.4.23.6（Windows x64 版）の公式リリース zip … パッチャーにそのまま（無改変で）埋め込む
      - Noto Sans JP（Medium / Black）… 日本語の表示に使うフォント（SIL OFL 1.1）
      - M PLUS Rounded 1c（ExtraBold）… 丸みのある見出し用のフォント（SIL OFL 1.1）
      - UnityDoorstop 4.6.0 のソース … BepInEx に同梱されている LGPL-2.1 の部品。配布時にソースを添えるために使う

    すべてのファイルを固定の SHA-256 と照合し、一致しない場合は失敗させる
    （配布元の改ざんや通信の破損に気づかないまま同梱してしまうことを防ぐため）。
    検証済みのファイルが既にある場合は取得し直さない（何度実行しても同じ結果になる）。

    Windows PowerShell 5.1 で動くように書いている（&& や三項演算子は使わない）。
#>
[CmdletBinding()]
param(
    # 取得先フォルダ（省略時はリポジトリ直下の third_party）
    [string]$OutRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 の Invoke-WebRequest は、進捗表示を出すと極端に遅くなるため止める
$ProgressPreference = 'SilentlyContinue'

$repo = Split-Path -Parent $PSScriptRoot
# Windows PowerShell 5.1 では param の既定値の中で $PSScriptRoot が空になる場合があるため、本体側で解決する
if ([string]::IsNullOrEmpty($OutRoot)) {
    $OutRoot = Join-Path $repo 'third_party'
}
# 相対パスは PowerShell の現在の場所（Set-Location で移った先）を基準に絶対パスにする。
# [IO.Path]::GetFullPath はプロセスの開始フォルダー（管理者の PowerShell では System32 のことが多い）を基準にするため使わない
$outRootProvider = $null
$outRootDrive = $null
$outRootFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutRoot, [ref]$outRootProvider, [ref]$outRootDrive)
if ($outRootProvider.Name -ne 'FileSystem') {
    throw "-OutRoot にはファイルシステムのフォルダーを指定してください: $OutRoot（$($outRootProvider.Name) の場所になります）"
}

# Directory.Build.props から値を 1 つ読む（BepInEx の版とハッシュの定義を 1 か所にまとめるため）
function Get-BuildProperty([string]$Name) {
    $props = New-Object System.Xml.XmlDocument
    $props.Load((Join-Path $repo 'Directory.Build.props'))
    $node = $props.SelectSingleNode("//*[local-name()='$Name']")
    if ($null -eq $node -or [string]::IsNullOrWhiteSpace($node.InnerText)) {
        throw "Directory.Build.props に '$Name' が定義されていません。"
    }
    return $node.InnerText.Trim()
}

$bepInExVersion = Get-BuildProperty 'BepInExVersion'
$bepInExSha256 = (Get-BuildProperty 'BepInExZipSha256').ToLowerInvariant()
$bepInExName = "BepInEx_win_x64_$bepInExVersion"
$notoBase = 'https://raw.githubusercontent.com/notofonts/noto-cjk/Sans2.004/Sans/SubsetOTF/JP'
# Google Fonts のリポジトリは日々更新されるため、取得するファイルの版はコミットで固定する
$mplusBase = 'https://raw.githubusercontent.com/google/fonts/bc0a790ea62a542b47a4ba2478249c0625057ae4/ofl/mplusrounded1c'
# BepInEx に同梱されている UnityDoorstop の版。取得するソースの版で、BepInEx の中の .doorstop_version とも照合する（下の展開の後）
$doorstopVersion = '4.6.0'

# 取得対象の一覧。Path は取得先フォルダからの相対パス。
# ハッシュ値は、公式の配布元（HTTPS）から取得したファイルで確かめた値を固定している。
$dependencies = @(
    [pscustomobject]@{
        Name   = "BepInEx $bepInExVersion (Windows x64)"
        Url    = "https://github.com/BepInEx/BepInEx/releases/download/v$bepInExVersion/$bepInExName.zip"
        Path   = "bepinex\$bepInExName.zip"
        Sha256 = $bepInExSha256
    },
    [pscustomobject]@{
        Name   = 'Noto Sans JP Medium'
        Url    = "$notoBase/NotoSansJP-Medium.otf"
        Path   = 'fonts\NotoSansJP-Medium.otf'
        Sha256 = 'f396a3b57256e4515be9cb41f7aac54766d654890082a9f1b5c2451b5c093d8a'
    },
    [pscustomobject]@{
        Name   = 'Noto Sans JP Black'
        Url    = "$notoBase/NotoSansJP-Black.otf"
        Path   = 'fonts\NotoSansJP-Black.otf'
        Sha256 = '3aa30b0956510f4205f759ab3079a5b658310ebcda2577f290466ea51c948819'
    },
    [pscustomobject]@{
        Name   = 'M PLUS Rounded 1c ExtraBold'
        Url    = "$mplusBase/MPLUSRounded1c-ExtraBold.ttf"
        Path   = 'fonts\MPLUSRounded1c-ExtraBold.ttf'
        Sha256 = '990f04475a93ef0c7a3fadbaa3307d449172c75ca7c0f9bd754c614b93190e15'
    },
    [pscustomobject]@{
        Name   = "UnityDoorstop $doorstopVersion ソース（LGPL-2.1）"
        Url    = "https://github.com/NeighTools/UnityDoorstop/archive/refs/tags/v$doorstopVersion.zip"
        Path   = "sources\UnityDoorstop-$doorstopVersion-src.zip"
        Sha256 = '95a3d62f5cb2fc792f1dfc61e6b09f78e685e0966401e6f9e6fa58540249e0ea'
    }
)

# ファイルの SHA-256 を小文字 16 進で返す
function Get-Sha256Hex([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# 1 件分を取得する。検証済みのファイルが既にあれば何もしない。
function Get-Dependency($Dependency) {
    $target = Join-Path $outRootFull $Dependency.Path
    $targetDir = Split-Path -Parent $target
    New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

    if ((Test-Path -LiteralPath $target) -and ((Get-Sha256Hex $target) -eq $Dependency.Sha256)) {
        Write-Host "[skip] $($Dependency.Name)（取得済み）"
        return
    }

    Write-Host "[get ] $($Dependency.Name)"
    # 通信が途中で切れたときに壊れたファイルが残らないよう、一時ファイルに保存して検証してから正式な名前に変える。
    # 一時ファイルは OS の一時フォルダに置く（Invoke-WebRequest の -OutFile はパスに [ ] を含むと書き込めないため）。
    $partial = Join-Path ([IO.Path]::GetTempPath()) ('ddjp-' + [Guid]::NewGuid().ToString('N') + '.partial')
    # 一時フォルダと取得先が別のドライブだと、移動は「コピーして元を消す」になり、途中で止まると不完全なファイルが正式な名前で残りうる。
    # そこで、取得先と同じフォルダにいったんコピーして照合し直し、同じドライブの中での名前の変更（途中の状態が無い）で正式な名前にする
    $staged = $target + '.partial'
    try {
        # GitHub は TLS 1.2 以上が必須。古い既定値のままの環境でも失敗しないよう明示する
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        try {
            Invoke-WebRequest -Uri $Dependency.Url -OutFile $partial -UseBasicParsing
        }
        catch {
            throw "ダウンロードに失敗しました: $($Dependency.Url)`n原因: $($_.Exception.Message)"
        }

        $actual = Get-Sha256Hex $partial
        if ($actual -ne $Dependency.Sha256) {
            throw "SHA-256 が一致しません: $($Dependency.Name)`n期待値: $($Dependency.Sha256)`n実際値: $actual`n配布元の内容が変わった可能性があります。内容を確認してから fetch-deps.ps1 の固定値を更新してください。"
        }
        [IO.File]::Copy($partial, $staged, $true)
        $stagedHash = Get-Sha256Hex $staged
        if ($stagedHash -ne $Dependency.Sha256) {
            throw "取得先へのコピーで内容が変わりました: $($Dependency.Name)（$staged）`n期待値: $($Dependency.Sha256)`n実際値: $stagedHash`nディスクの空き容量などを確認してから、もう一度実行してください。"
        }
        # ここまで来た既存のファイルは照合に失敗したもの（壊れている）なので、消してから正式な名前にする
        if (Test-Path -LiteralPath $target) {
            Remove-Item -LiteralPath $target -Force
        }
        [IO.File]::Move($staged, $target)
    }
    finally {
        if (Test-Path -LiteralPath $partial) {
            Remove-Item -LiteralPath $partial -Force
        }
        if (Test-Path -LiteralPath $staged) {
            Remove-Item -LiteralPath $staged -Force
        }
    }
}

foreach ($dependency in $dependencies) {
    Get-Dependency $dependency
}

# zip の中のすべてのファイルが、同じ大きさで展開先にそろっているかを返す
# （展開した後に消されたり書き換えられたりしたファイルに気づくため。フォルダの項目は数えない）
function Test-ExtractedComplete([string]$ZipFile, [string]$Directory) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($ZipFile)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName.EndsWith('/') -or $entry.FullName.EndsWith('\')) {
                continue
            }
            $path = Join-Path $Directory $entry.FullName.Replace('/', '\')
            if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
                return $false
            }
            if ((Get-Item -LiteralPath $path).Length -ne $entry.Length) {
                return $false
            }
        }
    }
    finally {
        $archive.Dispose()
    }
    return $true
}

# BepInEx は zip のままではビルド時に参照できないため、検証済みの zip を展開しておく。
# 展開済みの印（検証した zip の SHA-256）が一致し、zip の中のファイルがすべてそろっていれば展開し直さない。
$zipPath = Join-Path $outRootFull "bepinex\$bepInExName.zip"
$extractDir = Join-Path $outRootFull "bepinex\$bepInExName"
$markerPath = Join-Path $extractDir '.extracted_from_sha256'
# 印は Get-Content -Raw ではなく ReadAllText で読む（空のファイルだと Get-Content -Raw は $null を返し、.Trim() が例外になるため）
$extracted = (Test-Path -LiteralPath $markerPath -PathType Leaf) -and
    ([IO.File]::ReadAllText($markerPath).Trim() -eq $bepInExSha256) -and
    (Test-ExtractedComplete $zipPath $extractDir)
if (-not $extracted) {
    if (Test-Path -LiteralPath $extractDir) {
        Remove-Item -LiteralPath $extractDir -Recurse -Force
    }
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir
    [IO.File]::WriteAllText($markerPath, $bepInExSha256, (New-Object Text.UTF8Encoding $false))
    Write-Host "[done] BepInEx を展開しました: $extractDir"
}

# BepInEx に同梱されている UnityDoorstop の版が、取得したソースの版と同じであることを確かめる
# （BepInEx だけを更新して、配布に添えるソースが古い版のままになるのを防ぐため。LGPL-2.1 は対応するソースの提供を求めている）
$doorstopVersionPath = Join-Path $extractDir '.doorstop_version'
if (-not (Test-Path -LiteralPath $doorstopVersionPath -PathType Leaf)) {
    throw "BepInEx の中に UnityDoorstop の版の記録（.doorstop_version）がありません: $doorstopVersionPath"
}
$bundledDoorstopVersion = [IO.File]::ReadAllText($doorstopVersionPath).Trim()
if ($bundledDoorstopVersion -ne $doorstopVersion) {
    throw "BepInEx に同梱されている UnityDoorstop の版（$bundledDoorstopVersion）が、取得したソースの版（$doorstopVersion）と違います。fetch-deps.ps1 のソースの版とハッシュ、build.ps1 のソースのファイル名、THIRD-PARTY-NOTICES.md の版を更新してください。"
}

Write-Host "[done] 依存物の取得と検証が完了しました: $outRootFull"
