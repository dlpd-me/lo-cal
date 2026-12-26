#Requires -Version 7
<#
.SYNOPSIS
  ci.yml の release ジョブが、想定外の成果物で公開に進まないことを確かめる。

.DESCRIPTION
  release はタグの push でしか動かず、checkout もしない（スクリプトを外のファイルに出せない）。
  そこで ci.yml から「成果物の ID を確かめる」「添付するファイルを確かめる」の run を取り出し、
  作業用フォルダに置いた偽の成果物に対して実行する。1 件でも期待と違えば失敗する。
#>
$ErrorActionPreference = 'Stop'
# 子プロセスの日本語の出力を読むため（Windows の既定は OEM のコードページ）。
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$workflow = Get-Content (Join-Path $PSScriptRoot '../../.github/workflows/ci.yml')
$pwsh = (Get-Process -Id $PID).Path
$work = Join-Path ([IO.Path]::GetTempPath()) "lo-cal-release-test-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
$script:failed = 0

# 指定した名前のステップの「run: |」の中身を取り出す。
function Export-Step([string] $name, [string] $path) {
    $start = [array]::IndexOf($workflow, "      - name: $name")
    if ($start -lt 0) { throw "ci.yml にステップがありません: $name" }
    $i = $start + 1
    while ($workflow[$i] -ne '        run: |') {
        $i++
        if ($i -ge $workflow.Count -or $workflow[$i] -like '      - *') { throw "ステップに run: | がありません: $name" }
    }
    $lines = for ($i++; $i -lt $workflow.Count -and $workflow[$i] -match '^(\s{10}|\s*$)'; $i++) { $workflow[$i] -replace '^ {10}', '' }
    # Actions の shell: pwsh と同じく、エラーで止まるようにする。理由は折り返しや装飾の無い形で出す。
    @("`$ErrorActionPreference = 'stop'", 'trap { [Console]::Out.WriteLine($_.Exception.Message); exit 1 }') + $lines | Set-Content -Encoding utf8 $path
}

$idStep = Join-Path $work 'id.ps1'
$filesStep = Join-Path $work 'files.ps1'
Export-Step '成果物の ID を確かめる' $idStep
Export-Step '添付するファイルを確かめる' $filesStep

function Assert-Step([string] $case, [string] $step, [hashtable] $vars, [string[]] $files, [bool] $pass, [string] $message) {
    $dir = Join-Path $work ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory (Join-Path $dir 'artifacts') | Out-Null
    foreach ($f in $files) { New-Item -Force -ItemType File (Join-Path $dir "artifacts/$f") -Value $f | Out-Null }
    $envFile = Join-Path $dir 'github-env.txt'
    $all = @{ GITHUB_ENV = $envFile } + $vars
    foreach ($k in $all.Keys) { Set-Item "env:$k" $all[$k] }
    Push-Location $dir
    try { $output = (& $pwsh -NoProfile -File $step 2>&1 | Out-String); $ok = $LASTEXITCODE -eq 0 }
    finally { Pop-Location; foreach ($k in $all.Keys) { Remove-Item "env:$k" -ErrorAction Ignore } }

    # 止まるべきときは、別のエラーではなく狙った理由で止まり、一覧も渡していないこと。
    $good = $ok -eq $pass
    if (-not $pass) { $good = $good -and $output.Contains($message) -and -not (Test-Path $envFile) }
    elseif ($message) { $good = $good -and ((Get-Content $envFile -Raw).Trim() -ceq $message) }
    if ($good) { Write-Host "OK   $case" }
    else { $script:failed++; Write-Host "NG   $case`n$output" }
}

foreach ($id in '17850784908', '1') { Assert-Step "ID を受け付ける: '$id'" $idStep @{ ARTIFACT_ID = $id } @() $true '' }
foreach ($id in '', ' ', '0', '-1', '1,2', "1`n", 'abc') {
    Assert-Step "ID を拒否する: '$($id -replace "`n", '\n')'" $idStep @{ ARTIFACT_ID = $id } @() $false '成果物の ID が正の整数 1 つではありません'
}

$setup = 'Calendar-Setup-v1.2.3-win-x64.exe'
$full = 'Calendar-v1.2.3-win-x64.zip'
$update = 'Calendar-Update-v1.2.3-win-x64.zip'
$note = 'UPDATE-BASE.txt'
$with = @{ TAG = 'v1.2.3'; VERSION = '1.2.3'; BASE_VERSION = '1.2.2'; UPDATE_SKIPPED = '' }
$without = @{ TAG = 'v1.2.3'; VERSION = '1.2.3'; BASE_VERSION = '1.2.2'; UPDATE_SKIPPED = '削除されたファイルがある' }
$noBase = @{ TAG = 'v1.2.3'; VERSION = '1.2.3'; BASE_VERSION = ''; UPDATE_SKIPPED = '' }
$wrongTag = @{ TAG = 'v1.2.4'; VERSION = '1.2.3'; BASE_VERSION = ''; UPDATE_SKIPPED = '' }
$mismatch = '成果物が想定と違います'

Assert-Step '差分 zip あり' $filesStep $with @($setup, $full, $update, $note) $true "RELEASE_FILES=[`"$setup`",`"$full`",`"$update`"]"
Assert-Step '差分 zip を作らなかった' $filesStep $without @($setup, $full) $true "RELEASE_FILES=[`"$setup`",`"$full`"]"
Assert-Step '基準の版が無い' $filesStep $noBase @($setup, $full) $true "RELEASE_FILES=[`"$setup`",`"$full`"]"
Assert-Step '必須のフル zip がサブフォルダにある' $filesStep $without @($setup, "sub/$full") $false $mismatch
Assert-Step '控えがサブフォルダにある' $filesStep $with @($setup, $full, $update, "sub/$note") $false $mismatch
Assert-Step '同じ名前がサブフォルダにもある' $filesStep $without @($setup, $full, "sub/$full") $false $mismatch
Assert-Step 'フル zip が無い' $filesStep $without @($setup) $false $mismatch
Assert-Step '何も無い' $filesStep $without @() $false $mismatch
Assert-Step '余分なファイルがある' $filesStep $without @($setup, $full, 'extra.exe') $false $mismatch
Assert-Step '大文字小文字が違う' $filesStep $without @($setup, $full.ToLowerInvariant()) $false $mismatch
Assert-Step '差分 zip を作ったはずなのに無い' $filesStep $with @($setup, $full) $false $mismatch
Assert-Step '作らなかったはずの差分 zip がある' $filesStep $without @($setup, $full, $update, $note) $false $mismatch
Assert-Step 'タグと版が違う' $filesStep $wrongTag @($setup, $full) $false '一致しません'

Remove-Item -Recurse -Force -LiteralPath $work
if ($script:failed) { throw "$($script:failed) 件が期待と違いました" }
# 最後のケースの子プロセスの終了コード（止まるべき例なので 1）を、呼び出し側に残さない。
exit 0
