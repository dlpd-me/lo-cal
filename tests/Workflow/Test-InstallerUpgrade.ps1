#Requires -Version 7
<#
.SYNOPSIS
  インストーラーの上書き更新で、旧版のファイル（言語別のファイルと、入れなくなった DLL など）の片付けが正しく働くことを確かめる。

.DESCRIPTION
  旧版が入っている状態を一時フォルダーに作り、実際のインストーラーをそこへ無人で実行する。
  製品と同じ AppId の登録（HKCU）を書き換え、スタートメニューにも残るので、使い捨ての CI のランナーでだけ動かす。
#>
param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $PublishDir
)
$ErrorActionPreference = 'Stop'
# 製品と同じ AppId の登録を書き換えて消すので、使い捨てのランナー以外と、登録が既にある環境では、何も変えずに止める。
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'インストール済みの Lo-Cal の登録を書き換えるので、GitHub が用意する使い捨てのランナー以外では動かしません'
}

$Setup = (Resolve-Path $Setup).Path
$PublishDir = (Resolve-Path $PublishDir).Path
$muiNames = 'Microsoft.ui.xaml.dll.mui', 'Microsoft.UI.Xaml.Phone.dll.mui'
$kept = 'ja-JP', 'en-us', 'en-GB'
$iss = Get-Content (Join-Path $PSScriptRoot '../../installer/Calendar.iss') -Raw
if ($iss -notmatch "(?s)function OldWinUiLanguages: String;.*?Result :=(.*?);") { throw 'Calendar.iss から旧版の言語の一覧を読めません' }
$old = @(($Matches[1] -replace "[\s'+]", '').Split(',', [StringSplitOptions]::RemoveEmptyEntries))
$obsolete = @(Get-Content (Join-Path $PSScriptRoot '../../installer/obsolete-files.txt') | Where-Object { $_ -and $_ -notmatch ';' })
$work = Join-Path ([IO.Path]::GetTempPath()) "lo-cal-upgrade-test-$([guid]::NewGuid().ToString('N'))"
$outside = Join-Path $work 'outside'
$script:failed = 0
if ($iss -notmatch '(?m)^AppId=\{(\{.+\})\s*$') { throw 'Calendar.iss から AppId を読めません' }
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$($Matches[1])_is1"
$existing = @($uninstallKey, $uninstallKey.Replace('HKCU:', 'HKLM:'), $uninstallKey.Replace('HKCU:\Software', 'HKLM:\Software\WOW6432Node') |
    Where-Object { Test-Path -LiteralPath $_ })
if ($existing) { throw "Lo-Cal が既にインストールされているので、何も変えずに止めます: $($existing -join ', ')" }

function Assert([string] $case, [bool] $good) {
    if ($good) { Write-Host "OK   $case" } else { $script:failed++; Write-Host "NG   $case" }
}

function Add-Mui([string] $dir) {
    New-Item -ItemType Directory -Force $dir | Out-Null
    foreach ($n in $muiNames) { Set-Content -LiteralPath (Join-Path $dir $n) 'old' }
}

function Test-Mui([string] $dir) { @($muiNames | Where-Object { Test-Path -LiteralPath (Join-Path $dir $_) }).Count -eq 2 }

# インストーラーが残す登録。フォルダーを 1 つだけ指す。
function Set-Registration([string] $app) {
    New-Item -Path $uninstallKey -Force | Out-Null
    Set-ItemProperty -LiteralPath $uninstallKey -Name 'Inno Setup: App Path' -Value $app
    Set-ItemProperty -LiteralPath $uninstallKey -Name 'UninstallString' -Value "`"$app\unins000.exe`""
}

function Clear-Registration { if (Test-Path -LiteralPath $uninstallKey) { Remove-Item -LiteralPath $uninstallKey -Recurse } }

# 旧版が入っている状態（登録と本体を含む）。af-ZA と link は、外のフォルダーを指すジャンクションにする。
function New-OldInstall([string] $name) {
    $app = New-OldFiles $name
    foreach ($f in 'Calendar.exe', 'Calendar.pri', 'MainWindow.xbf', 'unins000.exe') { Set-Content (Join-Path $app $f) 'old' }
    Set-Registration $app
    return $app
}

# 旧版が入れていて今は入れないものと同じ名前のファイル。インストーラーが本体を見分けるファイルは含まない。
function New-OldFiles([string] $name) {
    $app = Join-Path $work $name
    foreach ($l in $old + $kept) { if ($l -ne 'af-ZA') { Add-Mui (Join-Path $app $l) } }
    Set-Content (Join-Path $app 'de-DE/user.txt') 'user'
    Add-Mui (Join-Path $app 'plugins')
    foreach ($f in $obsolete) {
        New-Item -ItemType Directory -Force (Split-Path (Join-Path $app $f)) | Out-Null
        Set-Content -LiteralPath (Join-Path $app $f) 'old'
    }
    Set-Content (Join-Path $app 'user.dll') 'user'
    foreach ($l in 'af-ZA', 'link') { New-Item -ItemType Junction -Path (Join-Path $app $l) -Target $outside | Out-Null }
    return $app
}

function Invoke-Setup([string] $app) {
    $log = "$app.log"
    $p = Start-Process $Setup "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /CURRENTUSER /DIR=`"$app`" /LOG=`"$log`"" -PassThru -Wait
    return $p.ExitCode
}

function Assert-Upgraded([string] $case, [string] $app, [string[]] $remaining, [string[]] $remainingFiles = @()) {
    $left = @($old | Where-Object { Test-Path -LiteralPath (Join-Path $app $_) })
    Assert "${case}: 旧版の言語のフォルダーが消える（残り: $($left -join ', ')）" (-not (Compare-Object $remaining $left))
    $leftFiles = @($obsolete | Where-Object { Test-Path -LiteralPath (Join-Path $app $_) })
    Assert "${case}: 旧版だけのファイルが消える（残り: $($leftFiles -join ', ')）" (($leftFiles -join '|') -eq ($remainingFiles -join '|'))
    Assert "${case}: 空になった旧版のフォルダーが消える" ('NpuDetect\NPUDetect.dll' -in $remainingFiles -or -not (Test-Path (Join-Path $app 'NpuDetect')))
    Assert "${case}: 一覧に無いファイルに触れない" (Test-Path (Join-Path $app 'user.dll'))
    $wrong = @(Get-ChildItem $PublishDir -Recurse -File | Where-Object {
        $installed = Join-Path $app ([IO.Path]::GetRelativePath($PublishDir, $_.FullName))
        -not (Test-Path -LiteralPath $installed) -or (Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $_.FullName).Hash
    })
    Assert "${case}: 残す言語を含む全ファイルが発行物と一致する（違い: $($wrong.Count) 件）" ($wrong.Count -eq 0)
    Assert "${case}: 利用者のファイルが残る" ((Get-ChildItem (Join-Path $app 'de-DE')).Name -join ',' -eq 'user.txt')
    Assert "${case}: 言語ではないフォルダーに触れない" (Test-Mui (Join-Path $app 'plugins'))
    Assert "${case}: ジャンクションの先に触れない" (Test-Mui $outside)
}

# Lo-Cal の旧インストール先と確認できないフォルダーでは、同じ名前のファイルを 1 つも消さない。
function Assert-Untouched([string] $case, [string] $app) {
    $code = Invoke-Setup $app
    Assert "${case}: 終了コードが 0（$code）" ($code -eq 0)
    $lost = @($obsolete | Where-Object { (Get-Content -LiteralPath (Join-Path $app $_) -ErrorAction Ignore) -ne 'old' })
    Assert "${case}: 同じ名前のファイルがそのまま残る（違い: $($lost -join ', ')）" ($lost.Count -eq 0)
    $lost = @($old | Where-Object { -not (Test-Mui (Join-Path $app $_)) })
    Assert "${case}: 同じ名前の言語別のファイルも残る（無い: $($lost -join ', ')）" ($lost.Count -eq 0)
}

try {
    Assert "旧版の言語の一覧に、残す言語が無い（$($old.Count) 言語）" ($old.Count -gt 0 -and -not ($old | Where-Object { $_ -in $kept }))
    $shipped = @($obsolete | Where-Object { Test-Path -LiteralPath (Join-Path $PublishDir $_) })
    Assert "旧版だけのファイルの一覧（$($obsolete.Count) 件）に、今の版のファイルが無い（$($shipped -join ', ')）" ($obsolete.Count -gt 0 -and -not $shipped)
    Add-Mui $outside

    # 使用中で消せないファイルが 1 つあっても、更新は成功し、そのファイルだけが残る。
    $app = New-OldInstall 'success'
    $lock = [IO.File]::Open((Join-Path $app 'fr-FR/Microsoft.ui.xaml.dll.mui'), 'Open', 'Read', 'None')
    $lockDll = [IO.File]::Open((Join-Path $app 'mscorlib.dll'), 'Open', 'Read', 'None')
    try { $code = Invoke-Setup $app } finally { $lock.Dispose(); $lockDll.Dispose() }
    Assert "成功: 終了コードが 0（$code）" ($code -eq 0)
    Assert-Upgraded '成功' $app 'af-ZA', 'de-DE', 'fr-FR' 'mscorlib.dll'
    Assert '成功: 消せなかったファイルをログに残す' (Select-String -LiteralPath "$app.log" -SimpleMatch 'fr-FR\Microsoft.ui.xaml.dll.mui' -Quiet)

    # コピーの途中で失敗させる。中止も、同じくロールバックして ssPostInstall に進まない。
    $app = New-OldInstall 'failure'
    $lock = [IO.File]::Open((Join-Path $app 'Calendar.pri'), 'Open', 'Read', 'None')
    try { $code = Invoke-Setup $app } finally { $lock.Dispose() }
    Assert "失敗: 終了コードが 0 ではない（$code）" ($code -ne 0)
    $lost = @($old + $kept | Where-Object { -not (Test-Mui (Join-Path $app $_)) })
    Assert "失敗: 旧版の全言語の文言が残る（無い: $($lost -join ', ')）" ($lost.Count -eq 0)

    $lostFiles = @($obsolete | Where-Object { -not (Test-Path -LiteralPath (Join-Path $app $_)) })
    Assert "失敗: 旧版だけのファイルも残る（無い: $($lostFiles -join ', ')）" ($lostFiles.Count -eq 0)

    $code = Invoke-Setup $app
    Assert "再試行: 終了コードが 0（$code）" ($code -eq 0)
    Assert-Upgraded '再試行' $app 'af-ZA', 'de-DE'

    # インストーラー自身が書いた登録と、今の版のファイルでも、旧版と確認できる（Native AOT の版どうしの更新）。NpuDetect がリンクなら、その先に触れない。
    $app = Join-Path $work 'registered'
    Clear-Registration
    $code = Invoke-Setup $app
    Assert "実際の登録: 新規インストールの終了コードが 0（$code）" ($code -eq 0)
    New-Item -ItemType Junction -Path (Join-Path $app 'NpuDetect') -Target $outside | Out-Null
    New-OldFiles 'registered' | Out-Null
    $code = Invoke-Setup $app
    Assert "実際の登録: 終了コードが 0（$code）" ($code -eq 0)
    Assert-Upgraded '実際の登録' $app 'af-ZA', 'de-DE' 'NpuDetect\NPUDetect.dll'
    Assert '実際の登録: リンクの先の NPUDetect.dll が残る' (Test-Path (Join-Path $outside 'NPUDetect.dll'))

    # ほかのアプリのフォルダーを選んだとき。
    $app = New-OldFiles 'other-app'
    Clear-Registration
    Assert-Untouched '登録なし' $app

    $app = New-OldFiles 'other-place'
    Set-Registration (New-OldInstall 'elsewhere')
    Assert-Untouched '登録が別の場所' $app

    # 登録は残っているが、Lo-Cal は無くなり、ほかのアプリが入っている。
    $app = New-OldFiles 'no-body'
    Set-Registration $app
    Assert-Untouched '本体なし' $app

    # 登録が既にある環境では、このスクリプト自身が登録に触れずに止まる。
    Set-Registration 'C:\guard-test'
    $message = try { & $PSCommandPath -Setup $Setup -PublishDir $PublishDir; '止まらなかった' } catch { "$_" }
    Assert "既存の登録の保護: 始める前に止まる（$message）" ($message -like '*既にインストールされている*')
    Assert '既存の登録の保護: 登録が変わらない' ((Get-ItemProperty -LiteralPath $uninstallKey).'Inno Setup: App Path' -eq 'C:\guard-test')

    if ($script:failed) { Get-ChildItem $work -Filter *.log | ForEach-Object { Write-Host "--- $($_.Name)"; Get-Content $_ -Tail 60 } }
} finally {
    Clear-Registration
    if (Test-Path $work) { Remove-Item -Recurse -Force -LiteralPath $work }
}
if ($script:failed) { throw "$($script:failed) 件が期待と違いました" }
