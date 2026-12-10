param(
    [ValidateSet('100', '200', '300', '400')][string]$Theme,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$workspace = Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_HOME = Join-Path $workspace '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $workspace '.nuget-packages'
$dotnet = Join-Path $workspace 'tools/dotnet/dotnet.exe'
$project = Join-Path $workspace 'tests/VideoQualityAnalyzer.Smoke'
$runner = Join-Path $workspace 'tests/VideoQualityAnalyzer.Smoke/bin/Release/net10.0/VideoQualityAnalyzer.Smoke.dll'

if (-not $NoBuild) {
    & $dotnet build $project -c Release --no-restore -m:1 /nodeReuse:false
    if ($LASTEXITCODE -ne 0) { throw 'テーマ別素材検証のビルドに失敗しました。' }
}
$arguments = @($runner, $workspace, '--themed-fixtures')
if ($Theme) { $arguments += @('--theme', $Theme) }
& $dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'テーマ別素材検証に失敗しました。' }
Write-Output 'テーマ別素材の自動確認が完了しました。'
