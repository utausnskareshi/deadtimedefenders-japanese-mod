<#
.SYNOPSIS
    Deadtime Defenders 日本語化パッチャーをビルドし、配布用 zip を作ります。

.DESCRIPTION
    行うこと:
      1. 第三者の配布物（BepInEx・フォント・UnityDoorstop のソース）を取得し、SHA-256 を検証する
      2. ゲームのインストール先を検出する（プラグインのビルドにゲームの DLL を「参照するだけ」に使うため）
      3. プラグインとパッチャーをビルドする
      4. dist フォルダに配布用 zip と、その SHA-256 を出力する
         （UnityDoorstop のソース zip も dist に置く。GitHub のリリースに添付する）
         配布用 zip を作るときは、最初に前回の zip・SHA-256・作業フォルダを消す。途中で失敗したら作りかけのものも消すので、
         失敗した後の dist に、配布物の候補に見えるもの（欠けた zip や、どの zip とも合わない SHA-256）は残らない。

    必要なもの: .NET SDK 8 以降、および Deadtime Defenders（Epic Games版）のインストール。
    ゲームのファイルは参照するだけで、変更も同梱もしません。

.PARAMETER Configuration
    ビルド構成。既定は Release。

.PARAMETER GameDir
    Deadtime Defenders のインストール先（DeadtimeDefenders.exe があるフォルダ）。省略すると自動で検出します。

.PARAMETER SkipPackage
    配布用 zip を作りません（プラグインとパッチャーのビルドだけを行います）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\build.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$GameDir = '',
    [switch]$SkipPackage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repo 'Directory.Build.props'
$localPropsPath = Join-Path $repo 'local.props'
$solutionPath = Join-Path $repo 'DeadtimeDefendersJP.sln'
$exeName = 'DeadtimeDefendersJP-Patcher.exe'

# Directory.Build.props から値を 1 つ読む（バージョン等の定義を 1 か所にまとめるため）
function Get-BuildProperty([string]$Name) {
    $props = New-Object System.Xml.XmlDocument
    $props.Load($propsPath)
    $node = $props.SelectSingleNode("//*[local-name()='$Name']")
    if ($null -eq $node -or [string]::IsNullOrWhiteSpace($node.InnerText)) {
        throw "Directory.Build.props に '$Name' が定義されていません。"
    }
    return $node.InnerText.Trim()
}

# 外部コマンドを実行し、失敗（終了コードが 0 以外）なら何をしていたかを添えて止める
function Invoke-Checked([string]$What, [scriptblock]$Command) {
    Write-Host ''
    Write-Host "=== $What ==="
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "$What に失敗しました（終了コード $LASTEXITCODE）。上の出力を確認してください。"
    }
}

# 文書を配布用 zip に入れる名前（○○.txt）で書き出す。文書の中でほかの文書を指す名前
# （README・README.md・LICENSE・THIRD-PARTY-NOTICES.md・RELEASE-NOTES.md）も、zip の中の名前（○○.txt）に置き換える。
#   - 前後に英数字・「.」「-」「\」「/」が付いた名前（BepInEx-LICENSE.txt、URL の一部など）は別のものなので置き換えない
#   - 大文字・小文字を区別する（MIT License の「License」などを置き換えないため）
#   - 文字コードは UTF-8（BOM なし）のまま、改行もそのまま。UTF-8 として読めない文書はビルドを止める
function Copy-DocumentForPackage([string]$Source, [string]$Destination) {
    $utf8 = New-Object Text.UTF8Encoding($false, $true)
    $text = [IO.File]::ReadAllText($Source, $utf8)
    $text = $text -creplace '(?<![\w.\\/-])(README|LICENSE|THIRD-PARTY-NOTICES|RELEASE-NOTES)(\.md)?(?![\w.\\/-])', '$1.txt'
    [IO.File]::WriteAllText($Destination, $text, $utf8)
}

# ビルド済みの Core を使ってゲームを検出し、インストール先を返す（見つからなければ $null）。
# パッチャー本体と同じ検出処理を使うことで、ビルド時と実行時の判定がずれないようにしている。
function Find-GameDir([string]$CoreDll) {
    # ファイルをロックしないよう、バイト列として読み込む（同じ PowerShell で続けてビルドできるようにするため）
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($CoreDll))
    $sourcesType = $assembly.GetType('DeadtimeDefendersJP.Core.Detection.DetectionSources', $true)
    $detectorType = $assembly.GetType('DeadtimeDefendersJP.Core.Detection.GameDetector', $true)
    $sources = $sourcesType.GetMethod('FromSystem').Invoke($null, @())
    $log = [Action[string]] { param($message) Write-Host "  $message" }
    $games = $detectorType.GetMethod('Detect').Invoke($null, @($sources, $log))
    foreach ($game in $games) {
        Write-Host "  $($game.DisplayName) を参照します: $($game.RootPath)"
        return $game.RootPath
    }
    return $null
}

$version = Get-BuildProperty 'Version'
$bepInExVersion = Get-BuildProperty 'BepInExVersion'
Write-Host "Deadtime Defenders 日本語化パッチャー $version をビルドします（BepInEx $bepInExVersion を同梱）。"

# 配布用 zip の作成で作るもの
$packageName = "DeadtimeDefendersJP-Patcher-v$version"
$distDir = Join-Path $repo 'dist'
$stageDir = Join-Path $distDir $packageName
$zipPath = Join-Path $distDir "$packageName.zip"
$hashPath = "$zipPath.sha256"
# zip は一時的な名前で作り、検証が済んでから正式な名前にする（途中で失敗したときに、欠けた zip が正式な名前で残らないようにするため）
$partialZipPath = "$zipPath.partial"

# 前回の配布用 zip・SHA-256・作りかけの zip・作業フォルダを消す。
# 1 つを消せなくても残りは消す（正式な名前の zip と SHA-256 を先に消す）。消せなかったものがあれば、最後にまとめて知らせる
function Remove-PackageOutputs {
    $failures = @()
    foreach ($output in @($zipPath, $hashPath, $partialZipPath, $stageDir)) {
        if (Test-Path -LiteralPath $output) {
            try {
                Remove-Item -LiteralPath $output -Recurse -Force
            }
            catch {
                $failures += "$output（$($_.Exception.Message)）"
            }
        }
    }
    if ($failures.Count -gt 0) {
        throw "dist の次のものを消せませんでした。ほかのプログラムが使っていないか確かめてください: $($failures -join '、')"
    }
}

# 配布用 zip を作るときは、ビルドの前に前回のものを消す。ビルドで止まったときに、
# 今のソースと合わない前回の zip が、同じ名前のまま配布物の候補として残らないようにするため
if (-not $SkipPackage) {
    Remove-PackageOutputs
}

# --- 1. 第三者の配布物の取得と検証 ---
Invoke-Checked '第三者の配布物の取得と検証' {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'tools\fetch-deps.ps1')
}

# --- 2. ゲームの検出（Core はゲームに依存しないので先にビルドできる） ---
Invoke-Checked 'パッケージの復元' {
    & dotnet restore $solutionPath -nologo -v quiet
}
Invoke-Checked 'Core のビルド' {
    & dotnet build (Join-Path $repo 'src\DeadtimeDefendersJP.Core\DeadtimeDefendersJP.Core.csproj') -c $Configuration -nologo -v quiet --no-restore
}

if ([string]::IsNullOrEmpty($GameDir)) {
    Write-Host ''
    Write-Host '=== ゲームの検出 ==='
    $GameDir = Find-GameDir (Join-Path $repo "src\DeadtimeDefendersJP.Core\bin\$Configuration\net48\DeadtimeDefendersJP.Core.dll")
    if ([string]::IsNullOrEmpty($GameDir)) {
        throw 'Deadtime Defenders が見つかりません。プラグインのビルドにはゲームの DLL が必要です。-GameDir でインストール先を指定してください。'
    }
}
else {
    # 指定されたパスは、PowerShell の現在の場所を基準に絶対パスにしてから使う。
    # MSBuild は相対パスをプロジェクトのフォルダを基準に解釈するため、そのまま渡すと、下の存在の確認とビルドとで別の場所を指してしまう
    try {
        $GameDir = (Resolve-Path -LiteralPath $GameDir -ErrorAction Stop).ProviderPath
    }
    catch {
        throw "-GameDir に指定されたフォルダが見つかりません: $GameDir（$($_.Exception.Message)）"
    }
}
# MSBuild は参照の解決の途中で、パスの中の「%」と 16 進数 2 桁の並び（%41 など）をもう一度文字に戻してしまう。
# エスケープしても、そのようなパスにあるゲームの DLL は参照できない（MSBuild の制約）ため、分かりにくいコンパイルエラーになる前に止める
if ($GameDir -match '%[0-9A-Fa-f]{2}') {
    throw "ゲームのフォルダのパスに「%」と 16 進数 2 桁の並びがあり、MSBuild の制約でビルドに使えません: $GameDir`n「%」を含まない場所にジャンクション（mklink /J）を作り、そのパスを -GameDir に指定してください。"
}
if (-not (Test-Path -LiteralPath (Join-Path $GameDir 'DeadtimeDefenders_Data\Managed\Assembly-CSharp.dll'))) {
    throw "指定されたフォルダに DeadtimeDefenders_Data\Managed\Assembly-CSharp.dll がありません: $GameDir"
}

# MSBuild が特別に扱う文字（% $ @ ' ;）を %XX の形にする。そのまま書くと、$(…) や @(…) が展開されたり、
# %XX が別の文字に戻されたり、; で値が分けられたりして、フォルダの名前によってはゲームの DLL を参照できなくなるため。
# % は最初に置き換える（後から足した %XX の % を二重に置き換えないため）
function ConvertTo-MSBuildEscaped([string]$Value) {
    return $Value.Replace('%', '%25').Replace('$', '%24').Replace('@', '%40').Replace("'", '%27').Replace(';', '%3B')
}

# 検出結果を local.props に書き出す（Visual Studio などから直接ビルドするときにも使われる）。
# 先に MSBuild のエスケープ、次に XML のエスケープをする（読むときは XML、MSBuild の順に元に戻されるため）
$localProps = @"
<Project>
  <!-- 開発者ごとのローカル設定（コミットしない）。tools\build.ps1 が自動生成する。 -->
  <PropertyGroup>
    <GameDir>$([Security.SecurityElement]::Escape((ConvertTo-MSBuildEscaped $GameDir)))</GameDir>
  </PropertyGroup>
</Project>
"@
[IO.File]::WriteAllText($localPropsPath, $localProps, (New-Object Text.UTF8Encoding $false))

# --- 3. プラグインとパッチャーのビルド（パッチャーのビルドがプラグインのビルドも行う） ---
Invoke-Checked 'プラグインとパッチャーのビルド' {
    & dotnet build (Join-Path $repo 'src\DeadtimeDefendersJP.Patcher\DeadtimeDefendersJP.Patcher.csproj') -c $Configuration -nologo -v quiet --no-restore
}

if ($SkipPackage) {
    Write-Host ''
    Write-Host 'ビルドが完了しました（配布用 zip は作っていません）。'
    return
}

# --- 4. 配布用 zip の作成 ---
Write-Host ''
Write-Host '=== 配布用 zip の作成 ==='
$exePath = Join-Path $repo "src\DeadtimeDefendersJP.Patcher\bin\$Configuration\net48\$exeName"

# BepInEx に同梱されている UnityDoorstop（LGPL-2.1）の版。リリースに添えるソースは、この版のものでなければならない。
# 版を直書きすると、BepInEx の版上げのときに古い版のソースを黙って添えてしまうため、展開した BepInEx の .doorstop_version から決める
# （tools\fetch-deps.ps1 が、この版と取得したソースの版が同じことと、ソースの SHA-256 を確かめている）
$doorstopVersionPath = Join-Path $repo "third_party\bepinex\BepInEx_win_x64_$bepInExVersion\.doorstop_version"
if (-not (Test-Path -LiteralPath $doorstopVersionPath -PathType Leaf)) {
    throw "BepInEx の中に UnityDoorstop の版の記録（.doorstop_version）がありません: $doorstopVersionPath"
}
$doorstopVersion = [IO.File]::ReadAllText($doorstopVersionPath).Trim()
$doorstopSourceName = "UnityDoorstop-$doorstopVersion-src.zip"
$doorstopSource = Join-Path $repo "third_party\sources\$doorstopSourceName"
if (-not (Test-Path -LiteralPath $doorstopSource -PathType Leaf)) {
    throw "同梱する UnityDoorstop $doorstopVersion のソース（$doorstopSourceName）がありません: $doorstopSource`ntools\fetch-deps.ps1 のソースの版とハッシュを更新してください。"
}
# 配布用 zip に入る THIRD-PARTY-NOTICES.md の UnityDoorstop の版（表の行と「## UnityDoorstop」の節に書いた版・ソースの名前・タグ）も、
# 同梱する版とすべて同じであることを確かめる
$noticesText = [IO.File]::ReadAllText((Join-Path $repo 'THIRD-PARTY-NOTICES.md'), (New-Object Text.UTF8Encoding($false, $true)))
$doorstopRows = @([regex]::Matches($noticesText, '(?m)^\|\s*UnityDoorstop\s*\|.*$'))
$doorstopSection = [regex]::Match($noticesText, '(?ms)^## UnityDoorstop.*?(?=^## |\z)')
if ($doorstopRows.Count -eq 0 -or -not $doorstopSection.Success) {
    throw 'THIRD-PARTY-NOTICES.md に、UnityDoorstop の表の行か「## UnityDoorstop」の節がありません。'
}
$noticeVersions = @(@($doorstopRows) + @($doorstopSection) | ForEach-Object { [regex]::Matches($_.Value, '\d+(?:\.\d+){2,}') } | ForEach-Object { $_.Value })
$wrongNoticeVersions = @($noticeVersions | Where-Object { $_ -ne $doorstopVersion } | Sort-Object -Unique)
if ($noticeVersions.Count -eq 0) {
    throw 'THIRD-PARTY-NOTICES.md の UnityDoorstop の表の行と節に、版が書かれていません。'
}
if ($wrongNoticeVersions.Count -gt 0) {
    throw "THIRD-PARTY-NOTICES.md の UnityDoorstop の版（$($wrongNoticeVersions -join ', ')）が、同梱する版（$doorstopVersion）と合っていません。表・ソースの名前・タグの版を更新してください。"
}
$doorstopSourceCopy = Join-Path $distDir $doorstopSourceName

try {
    # 前回のものは、ビルドの前に消してある。念のため、ここでも消してから作る
    Remove-PackageOutputs
    # 別の版の UnityDoorstop のソースが残っていると、リリースに添えるものを取り違えるおそれがあるので消す
    if (Test-Path -LiteralPath $distDir) {
        Get-ChildItem -LiteralPath $distDir -File -Filter 'UnityDoorstop-*-src.zip' | Remove-Item -Force
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $stageDir 'licenses') | Out-Null

    Copy-Item -LiteralPath $exePath -Destination $stageDir
    # 文書は、ダブルクリックでメモ帳が開くよう .txt として同梱する。
    # 文書の中でほかの文書を名前で示している箇所（「THIRD-PARTY-NOTICES.md を参照」「`LICENSE` を参照」など）も zip の中の名前に合わせる
    $documentNames = [ordered]@{
        'README.md'              = 'README.txt'
        'LICENSE'                = 'LICENSE.txt'
        'THIRD-PARTY-NOTICES.md' = 'THIRD-PARTY-NOTICES.txt'
        'RELEASE-NOTES.md'       = 'RELEASE-NOTES.txt'
    }
    foreach ($documentName in $documentNames.Keys) {
        Copy-DocumentForPackage (Join-Path $repo $documentName) (Join-Path $stageDir $documentNames[$documentName])
    }
    # ライセンス文書は 1 つも欠かさず同梱する。Copy-Item -Path はパスの [ ] をワイルドカードと解釈するため、
    # リポジトリのパスに [ ] が含まれると何もコピーせずに成功してしまう。-LiteralPath で列挙してからコピーし、件数も確かめる。
    $licenseFiles = @(Get-ChildItem -LiteralPath (Join-Path $repo 'licenses') -File)
    if ($licenseFiles.Count -eq 0) {
        throw 'licenses フォルダにライセンス文書がありません。'
    }
    $licenseFiles | Copy-Item -Destination (Join-Path $stageDir 'licenses')
    $stagedLicenseCount = @(Get-ChildItem -LiteralPath (Join-Path $stageDir 'licenses') -File).Count
    if ($stagedLicenseCount -ne $licenseFiles.Count) {
        throw "ライセンス文書の同梱に失敗しました（$($licenseFiles.Count) 個中 $stagedLicenseCount 個）。"
    }

    # 同梱データ（BepInEx の zip とプラグイン一式）の自己検証が通ること（exe が正しく組み上がっていること）を確かめる。
    # --help は同梱データを読まないため、読み込みと SHA-256 の照合を行う --status で確かめる。
    # 終了コード: 0=ゲームを検出、1=ゲームが見つからない（ビルド環境では起こりうるので合格）、それ以外=同梱データの異常など
    Write-Host '  作成した exe の自己検証（--status）:'
    $check = Start-Process -FilePath (Join-Path $stageDir $exeName) -ArgumentList '--status' -Wait -PassThru -NoNewWindow
    if ($check.ExitCode -ne 0 -and $check.ExitCode -ne 1) {
        throw "作成した exe の自己検証に失敗しました（終了コード $($check.ExitCode)）。上の出力を確認してください。"
    }

    # zip の中のパスは、ZIP の仕様どおり「/」で区切る。
    # ZipFile.CreateFromDirectory は Windows PowerShell 5.1（.NET Framework）では「\」区切りの名前を作り、
    # Windows 標準以外の展開ツールで警告や展開の失敗が起こることがあるため、1 ファイルずつ名前を決めて追加する。
    # 展開すると「DeadtimeDefendersJP-Patcher-vX.Y.Z」フォルダ 1 つにまとまるよう、名前の先頭にパッケージ名を付ける。
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stageRoot = (Get-Item -LiteralPath $stageDir).FullName.TrimEnd('\') + '\'
    $stagedFiles = @(Get-ChildItem -LiteralPath $stageDir -Recurse -File | Sort-Object FullName)
    # 配布用フォルダの中身が、期待する一覧と完全に一致することを確かめる
    # （同梱し忘れたもの、紛れ込んだもの、自己検証の実行で作られたファイルなどを zip に入れないため）
    $expectedPackageFiles = @(
        $exeName
        'README.txt'
        'LICENSE.txt'
        'THIRD-PARTY-NOTICES.txt'
        'RELEASE-NOTES.txt'
        'licenses\BepInEx-LICENSE.txt'
        'licenses\BepInEx.Harmony-LICENSE.txt'
        'licenses\HarmonyX-LICENSE.txt'
        'licenses\MPLUSRounded1c-OFL.txt'
        'licenses\Mono.Cecil-LICENSE.txt'
        'licenses\MonoMod-LICENSE.txt'
        'licenses\NotoSansJP-OFL.txt'
        'licenses\UnityDoorstop-LICENSE.txt'
    )
    $stagedNames = @($stagedFiles | ForEach-Object { $_.FullName.Substring($stageRoot.Length) })
    $missingFiles = @($expectedPackageFiles | Where-Object { $stagedNames -notcontains $_ })
    $unexpectedFiles = @($stagedNames | Where-Object { $expectedPackageFiles -notcontains $_ })
    if ($missingFiles.Count -gt 0 -or $unexpectedFiles.Count -gt 0) {
        throw "配布用フォルダの中身が想定と違います。足りないもの: [$($missingFiles -join ', ')]　想定外のもの: [$($unexpectedFiles -join ', ')]"
    }
    $archive = [IO.Compression.ZipFile]::Open($partialZipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $stagedFiles) {
            if (-not $file.FullName.StartsWith($stageRoot, [StringComparison]::OrdinalIgnoreCase)) {
                throw "zip に入れるファイルが配布用フォルダの外を指しています: $($file.FullName)"
            }
            $entryName = $packageName + '/' + $file.FullName.Substring($stageRoot.Length).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally {
        $archive.Dispose()
    }

    # できた zip を開き直し、すべてのファイルが「/」区切りの名前で入っていることを確かめる
    $reader = [IO.Compression.ZipFile]::OpenRead($partialZipPath)
    try {
        $entryNames = @($reader.Entries | ForEach-Object { $_.FullName })
    }
    finally {
        $reader.Dispose()
    }
    $badNames = @($entryNames | Where-Object { $_.Contains('\') })
    if ($entryNames.Count -ne $stagedFiles.Count -or $badNames.Count -gt 0) {
        throw "zip の作成結果が想定と違います（ファイル $($stagedFiles.Count) 個に対して項目 $($entryNames.Count) 個、「\」を含む名前 $($badNames.Count) 個）。"
    }

    # 検証が済んだ zip を正式な名前にし（同じフォルダの中での名前の変更なので、途中の状態が無い）、その SHA-256 を書く
    $zipHash = (Get-FileHash -LiteralPath $partialZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::Move($partialZipPath, $zipPath)
    Set-Content -LiteralPath $hashPath -Value "$zipHash  $packageName.zip" -Encoding ascii

    # BepInEx に同梱されている UnityDoorstop（LGPL-2.1）のソース。GitHub のリリースに配布用 zip と一緒に添付する。
    Copy-Item -LiteralPath $doorstopSource -Destination $doorstopSourceCopy -Force
}
catch {
    # 作りかけのもの（zip・SHA-256・作業フォルダ・ソースの写し）を消してから、元の失敗を伝える。
    # 後始末の失敗で元の理由が隠れないよう、後始末の失敗は警告にとどめる
    $packageError = $_
    try {
        Remove-PackageOutputs
        if (Test-Path -LiteralPath $doorstopSourceCopy) {
            Remove-Item -LiteralPath $doorstopSourceCopy -Force
        }
    }
    catch {
        Write-Warning "失敗の後始末で、dist の一部を消せませんでした（手で消してください）: $($_.Exception.Message)"
    }
    throw $packageError
}

Write-Host "  zip    : $zipPath"
Write-Host "  サイズ : $([Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1KB)) KB"
Write-Host "  SHA-256: $zipHash"
Write-Host "  リリースに添付するソース: $doorstopSourceCopy"
Write-Host ''
Write-Host 'ビルドが完了しました。'
