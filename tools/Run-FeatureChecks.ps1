param([switch]$NoBuild, [ValidateSet("Release", "ThemeVerification")][string]$OutputFolder = "Release")

$ErrorActionPreference = 'Stop'
$workspace = Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_HOME = Join-Path $workspace '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $workspace '.nuget-packages'
$dotnet = Join-Path $workspace 'tools/dotnet/dotnet.exe'
$app = Join-Path $workspace "src/VideoQualityAnalyzer.App/bin/$OutputFolder/net10.0-windows/VideoQualityAnalyzer.dll"
$smokeTarget = if ($OutputFolder -eq "Release") { "net10.0" } else { "net10.0-windows" }
$smoke = Join-Path $workspace "tests/VideoQualityAnalyzer.Smoke/bin/$OutputFolder/$smokeTarget/VideoQualityAnalyzer.Smoke.dll"

if (-not $NoBuild) {
    [string[]]$outputArguments = @()
    if ($OutputFolder -ne "Release") { $outputArguments = @("-p:OutputPath=bin/$OutputFolder/net10.0-windows/") }
    & $dotnet build (Join-Path $workspace 'VideoQualityAnalyzer.Wpf.sln') -c Release --no-restore -m:1 /nodeReuse:false @outputArguments
    if ($LASTEXITCODE -ne 0) { throw 'ビルドに失敗しました。' }
}
& (Join-Path $workspace 'tests/Run-Tests.ps1') -NoRestore
if ($LASTEXITCODE -ne 0) { throw 'MSTestに失敗しました。' }
& $dotnet $smoke $workspace --quality-test
if ($LASTEXITCODE -ne 0) { throw '品質評価の実計算試験に失敗しました。' }
& $dotnet $smoke $workspace --vfr-fixtures
if ($LASTEXITCODE -ne 0) { throw 'VFR実素材の判定に失敗しました。' }
$fixtureRoot = Join-Path $workspace 'test-data/自動テスト用'
$vfrRoot = Join-Path $fixtureRoot '500_可変フレームレートのテスト'
& $dotnet $app --verify-main-vfr (Join-Path $fixtureRoot 'アニメまとめＰＲ_インタレなし29fps.mkv') `
    (Join-Path $vfrRoot 'アニメまとめＰＲ_VFR_間引き.mp4') (Join-Path $vfrRoot 'アニメまとめＰＲ_VFR_平均fps誤表示.mkv')
if ($LASTEXITCODE -ne 0) { throw '主画面のVFR判定に失敗しました。' }
& $dotnet $app --test-quality-statistics --auto
if ($LASTEXITCODE -ne 0) { throw '詳細統計の専用画面試験に失敗しました。' }
& $dotnet $app --verify-initial-preview
if ($LASTEXITCODE -ne 0) { throw '初期プレビューのタブ表示試験に失敗しました。' }
& $dotnet $app --verify-groups
if ($LASTEXITCODE -ne 0) { throw 'グループ設定画面の試験に失敗しました。' }
$red = Join-Path $workspace 'measurement-results/quality-smoke/red.mkv'
$blue = Join-Path $workspace 'measurement-results/quality-smoke/blue.mkv'
& $dotnet $app --verify-main-evaluation $red $blue
if ($LASTEXITCODE -ne 0) { throw '主画面の評価開始・中止の試験に失敗しました。' }
& $dotnet $app --verify-evaluation $red $blue
if ($LASTEXITCODE -ne 0) { throw '評価結果の再利用・グラフ画面の試験に失敗しました。' }
& $dotnet $app --verify-graph-image-save $red $blue
if ($LASTEXITCODE -ne 0) { throw '主画面のグラフ画像保存試験に失敗しました。' }
# シークとグラフの試験では先頭の基準動画と続く2本で比較再生する。VFR素材も一覧試験に残す。
$videos = Get-ChildItem -LiteralPath (Join-Path $workspace 'test-data/自動テスト用/500_比較再生と品質評価') -File |
    Where-Object { $_.Extension -in '.mkv', '.mp4' } |
    Sort-Object { $_.Name -notlike "*_reference.mkv" }, { $_.Name -like "*VFR*" }, Name |
    Select-Object -ExpandProperty FullName
& $dotnet $app --verify-main-features @videos
if ($LASTEXITCODE -ne 0) { throw '主画面の選択・結果破棄の試験に失敗しました。' }
& $dotnet $app --verify-main-seek @videos
if ($LASTEXITCODE -ne 0) { throw 'シークバーの試験に失敗しました。' }
& $dotnet $app --verify-main-graphs @videos
if ($LASTEXITCODE -ne 0) { throw '主画面グラフの試験に失敗しました。' }
& $dotnet $app --verify-main-comparison @videos
if ($LASTEXITCODE -ne 0) { throw '主画面に統合した比較機能の試験に失敗しました。' }
& (Join-Path $workspace 'tools/Run-ComparisonOperations.ps1') -MainApp -OutputFolder $OutputFolder
if ($LASTEXITCODE -ne 0) { throw '比較操作試験に失敗しました。' }
Write-Output '完成版への組み込み機能の自動確認がすべて完了しました。'
