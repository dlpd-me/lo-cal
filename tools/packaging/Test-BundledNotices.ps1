#Requires -Version 7
<#
.SYNOPSIS
  配布物に添える使用許諾条件と第三者通知が、実際に使う版のものかを確かめる。

.DESCRIPTION
  版は Directory.Packages.props の指定ではなく、解決した結果から読む。復元済みの NuGet パッケージに入っている
  原文と、文書に載せた全文を突き合わせ、版の表記とリンクもすべて同じ版を指しているか確かめる。
  リンクだけ新しくして、全文を差し替え忘れた場合も止める。比べるときは改行の違いと前後の空行を無視する。
  パッケージを復元した後に使う（.NET ランタイムは、win-x64 の自己完結の復元で入る）。

.PARAMETER Path
  解決した版の読み取り元。packages.lock.json（更新 PR での確認）か、
  発行で Native AOT のコンパイラに渡した入力の一覧 Calendar.ilc.rsp（配布物での確認。パッケージのパスから版を読む）。

.PARAMETER Root
  文書を読むリポジトリのフォルダ。テストで差し替えるためのもの。
#>
param(
    [Parameter(Mandatory)] [string] $Path,
    [string] $Root = (Join-Path $PSScriptRoot '../..')
)

$ErrorActionPreference = 'Stop'
$winui = 'Microsoft.WindowsAppSDK.WinUI'
$webview = 'Microsoft.Web.WebView2'
$runtime = 'Microsoft.NETCore.App.Runtime.NativeAOT.win-x64'

$isLock = (Split-Path $Path -Leaf) -eq 'packages.lock.json'
$source = Get-Content $Path -Raw
if ($isLock) { $json = $source | ConvertFrom-Json }
function Get-ResolvedVersion([string] $package) {
    $found = if ($isLock) {
        $json.dependencies.PSObject.Properties.Value | ForEach-Object { $_.$package.resolved }
    } else {
        [regex]::Matches($source, "(?i)[\\/]$([regex]::Escape($package))[\\/]([^\\/]+)[\\/]") | ForEach-Object { $_.Groups[1].Value }
    }
    $found = @($found | Where-Object { $_ } | Sort-Object -Unique)
    if ($found.Count -ne 1) { throw "$Path から $package の版を 1 つに決められません: '$($found -join ', ')'" }
    $found[0]
}

[xml]$proj = Get-Content (Join-Path $Root 'src/Calendar.App/Calendar.App.csproj')
$versions = @{
    $winui   = Get-ResolvedVersion $winui
    $webview = Get-ResolvedVersion $webview
    # ランタイムはロックに載らない。発行に使った版がこの指定と同じかは、ワークフローが別に確かめる。
    $runtime = @($proj.Project.PropertyGroup.BundledNetRuntimeVersion | Where-Object { $_ })[0]
}
if (-not $versions[$runtime]) { throw 'Calendar.App.csproj から BundledNetRuntimeVersion を読めません' }

$locals = dotnet nuget locals global-packages --list
if ("$locals" -notmatch 'global-packages:\s*(.+?)\s*$') { throw "NuGet のパッケージの置き場所を読めません: $locals" }
$packages = $Matches[1]

function Read-Text([string] $file) { (Get-Content -LiteralPath $file -Raw -Encoding utf8) -replace '\r\n?', "`n" }
function Read-Original([string] $package, [string] $file) {
    $full = Join-Path $packages $package.ToLowerInvariant() $versions[$package] $file
    if (-not (Test-Path -LiteralPath $full)) { throw "復元済みのパッケージに原文がありません: $full" }
    (Read-Text $full).Trim("`n")
}

$docs = @{}
foreach ($name in 'README.md', 'dist/README.txt', 'dist/THIRD-PARTY-NOTICES.txt', 'dist/WindowsAppSDK-LICENSE.txt', 'dist/WindowsAppSDK-NOTICE.txt') {
    $docs[$name] = Read-Text (Join-Path $Root $name)
}
$notices = $docs['dist/THIRD-PARTY-NOTICES.txt']
$problems = [Collections.Generic.List[string]]::new()

# 「パッケージ名/版」「パッケージ名 版」の表記が、すべて使う版を指しているか。
function Assert-Version([string] $doc, [string] $package) {
    $found = @([regex]::Matches($docs[$doc], [regex]::Escape($package) + '[/ ]v?(\d+\.\d+[0-9A-Za-z.-]*)') | ForEach-Object { $_.Groups[1].Value })
    if (-not $found) { $problems.Add("$doc に $package の版がありません") }
    foreach ($v in $found | Where-Object { $_ -ne $versions[$package] } | Sort-Object -Unique) {
        $problems.Add("$doc の $package の版が $v です（使うのは $($versions[$package])）")
    }
}
foreach ($doc in 'README.md', 'dist/README.txt', 'dist/THIRD-PARTY-NOTICES.txt', 'dist/WindowsAppSDK-LICENSE.txt') { Assert-Version $doc $winui }
Assert-Version 'dist/THIRD-PARTY-NOTICES.txt' $webview
Assert-Version 'dist/THIRD-PARTY-NOTICES.txt' $runtime

# 載せた全文が原文と同じか。
function Assert-Text([string] $where, $actual, [string] $package, [string] $file) {
    if ($null -eq $actual) { $problems.Add("$where が見つかりません") }
    elseif ($actual.Trim("`n") -cne (Read-Original $package $file)) {
        $problems.Add("$where が $package $($versions[$package]) の $file の原文と違います")
    }
}
# 付録 X の見出し（罫線・題・出典・罫線）の後から、次の付録かファイルの終わりまで。
function Get-Appendix([string] $letter) {
    $m = [regex]::Match($notices, "(?s)\n={20,}\n付録 ${letter}: [^\n]*\n出典: [^\n]*\n={20,}\n(.*?)(?=\n={20,}\n付録 [A-Z]: |\z)")
    if ($m.Success) { $m.Groups[1].Value }
}
$license = [regex]::Match($docs['dist/WindowsAppSDK-LICENSE.txt'], '(?s)\n以下、[^\n]* の原文\n-{20,}\n(.*)\z')
Assert-Text 'dist/WindowsAppSDK-LICENSE.txt の全文' ($license.Success ? $license.Groups[1].Value : $null) $winui 'license.txt'
Assert-Text 'dist/WindowsAppSDK-NOTICE.txt' $docs['dist/WindowsAppSDK-NOTICE.txt'] $winui 'NOTICE.txt'
Assert-Text 'dist/THIRD-PARTY-NOTICES.txt の付録 A' (Get-Appendix 'A') $runtime 'THIRD-PARTY-NOTICES.TXT'
Assert-Text 'dist/THIRD-PARTY-NOTICES.txt の付録 B' (Get-Appendix 'B') $winui 'NOTICE.txt'
Assert-Text 'dist/THIRD-PARTY-NOTICES.txt の付録 C' (Get-Appendix 'C') $webview 'LICENSE.txt'

if ($problems) { throw "同梱する条件・通知が使う版と合っていません:`n  $($problems -join "`n  ")" }
Write-Host "同梱する条件・通知は、使う版の原文と一致しています（Windows App SDK $($versions[$winui])・WebView2 $($versions[$webview])・.NET $($versions[$runtime])）"
