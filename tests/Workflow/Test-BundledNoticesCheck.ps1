#Requires -Version 7
<#
.SYNOPSIS
  Test-BundledNotices.ps1 が、差し替え忘れた条件・通知を見逃さないことを確かめる。

.DESCRIPTION
  今の文書を作業用フォルダへ写し、1 か所ずつ古いままにして実行する。1 件でも期待と違えば失敗する。
  パッケージを復元した後に使う。
#>
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$check = Join-Path $root 'tools/packaging/Test-BundledNotices.ps1'
$lock = Join-Path $root 'src/Calendar.App/packages.lock.json'
$files = 'README.md', 'dist/README.txt', 'dist/THIRD-PARTY-NOTICES.txt', 'dist/WindowsAppSDK-LICENSE.txt', 'dist/WindowsAppSDK-NOTICE.txt', 'src/Calendar.App/Calendar.App.csproj'
$work = Join-Path ([IO.Path]::GetTempPath()) "lo-cal-notices-test-$([guid]::NewGuid().ToString('N'))"
$script:failed = 0

# $change は、写した文書の中身を受け取って書き換えたものを返す。$message が空なら合格するはずの例。
function Assert-Check([string] $case, [string] $file, [scriptblock] $change, [string] $message) {
    $dir = Join-Path $work ([guid]::NewGuid().ToString('N'))
    foreach ($f in $files) {
        New-Item -ItemType Directory -Force (Split-Path (Join-Path $dir $f)) | Out-Null
        Copy-Item (Join-Path $root $f) (Join-Path $dir $f)
    }
    if ($file) {
        $target = Join-Path $dir $file
        $before = Get-Content $target -Raw
        $after = & $change $before
        if ($after -ceq $before) { throw "テストの書き換えが効いていません: $case" }
        Set-Content -NoNewline -Encoding utf8 $target $after
    }
    $errorText = ''
    try { & $check -Path $lock -Root $dir 6>$null } catch { $errorText = $_.Exception.Message }
    $good = $message ? $errorText.Contains($message) : (-not $errorText)
    if ($good) { Write-Host "OK   $case" } else { $script:failed++; Write-Host "NG   $case`n$errorText" }
}

try {
    $notices = 'dist/THIRD-PARTY-NOTICES.txt'
    Assert-Check '今の文書' '' $null ''
    Assert-Check '改行だけ違う' 'dist/WindowsAppSDK-NOTICE.txt' { $args[0] -replace '\r?\n', "`r`n" -replace '\A', "`r`n" } ''
    # リンクと版の表記は新しいまま、全文だけ古い（1 語違う）場合。
    Assert-Check '条件の全文が古い' 'dist/WindowsAppSDK-LICENSE.txt' { $args[0] -creplace 'INSTALLATION AND USE RIGHTS', 'INSTALLATION RIGHTS' } 'dist/WindowsAppSDK-LICENSE.txt の全文'
    Assert-Check 'NOTICE が古い' 'dist/WindowsAppSDK-NOTICE.txt' { $args[0] -creplace 'Do Not Translate', 'Do not translate' } 'dist/WindowsAppSDK-NOTICE.txt が'
    Assert-Check '付録 A が古い' $notices { $args[0] -creplace 'License notice for Slicing-by-8', 'License notice for Slicing' } '付録 A が'
    Assert-Check '付録 B が古い' $notices { $args[0] -creplace 'Do Not Translate', 'Do not translate' } '付録 B が'
    Assert-Check '付録 C が古い' $notices { $args[0] -creplace '(?s)(付録 C: .*?)Redistribution', '$1Distribution' } '付録 C が'
    Assert-Check '付録 C が無い' $notices { $args[0] -creplace '付録 C: ', '付録: ' } '付録 C が見つかりません'
    foreach ($f in 'README.md', 'dist/README.txt', $notices, 'dist/WindowsAppSDK-LICENSE.txt') {
        Assert-Check "$f のリンクが古い" $f { $args[0] -replace 'WinUI/[\d.]+/License', 'WinUI/1.0.0/License' } "$f の Microsoft.WindowsAppSDK.WinUI の版が 1.0.0 です"
    }
    Assert-Check '付録 B の出典の版が古い' $notices { $args[0] -replace 'WinUI [\d.]+', 'WinUI 1.0.0' } 'の版が 1.0.0 です'
    Assert-Check '付録 A の出典の版が古い' $notices { $args[0] -replace 'win-x64 [\d.]+', 'win-x64 10.0.0' } 'の版が 10.0.0 です'
} finally {
    if (Test-Path $work) { Remove-Item -Recurse -Force -LiteralPath $work }
}
if ($script:failed) { throw "$($script:failed) 件が期待と違いました" }
