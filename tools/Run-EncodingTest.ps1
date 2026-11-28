param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $root 'tools/dotnet/dotnet.exe'
$ffmpeg = Join-Path $root 'tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe'
$sampleDirectory = Join-Path $root 'measurement-results/encoding-test'
$sample = Join-Path $sampleDirectory 'source.ts'
$app = Join-Path $root 'src/VideoQualityAnalyzer.App/bin/Release/net10.0-windows/VideoQualityAnalyzer.dll'
$temporaryBefore = @(Get-ChildItem -Path ([IO.Path]::GetTempPath()) -Directory -Filter 'VideoQualityAnalyzer-encoding-*' |
    ForEach-Object FullName)

if (-not $NoBuild) {
    & $dotnet build (Join-Path $root 'src/VideoQualityAnalyzer.App/VideoQualityAnalyzer.App.csproj') -c Release --no-restore -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

New-Item -ItemType Directory -Force -Path $sampleDirectory | Out-Null
& $ffmpeg -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=64x64:rate=60000/1001' `
    -frames:v 60 -vf 'tinterlace=interleave_top' -c:v mpeg2video -flags +ildct+ilme `
    -f mpegts -y $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet $app --test-encoding --auto $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $dotnet $app --test-encoding --auto --field $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $dotnet $app --test-encoding --auto --yadif --cbr $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $dotnet $app --test-encoding --auto --quality --encoder libx265 $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $dotnet $app --test-encoding --auto --no-deinterlace --encoder ffv1 $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
foreach ($selectedEncoder in @('libx265', 'libaom-av1', 'mpeg2video')) {
    & $dotnet $app --test-encoding --auto --cbr --encoder $selectedEncoder $sample
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
foreach ($selectedEncoder in @('libx264', 'libaom-av1', 'mpeg2video')) {
    & $dotnet $app --test-encoding --auto --quality --encoder $selectedEncoder $sample
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
foreach ($selectedEncoder in @('ffv1', 'libx265', 'libaom-av1', 'mpeg2video')) {
    & $dotnet $app --test-encoding --auto --encoder $selectedEncoder $sample
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
$saved = Join-Path $sampleDirectory '保存比較.mkv'
$savedReference = Join-Path $sampleDirectory '保存比較_基準.mkv'
Remove-Item -LiteralPath $saved, $savedReference -ErrorAction SilentlyContinue
& $dotnet $app --test-encoding --auto --save $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (-not (Test-Path -LiteralPath $saved) -or -not (Test-Path -LiteralPath $savedReference)) {
    throw '保存モードの出力が見つかりません。'
}
$temporaryAfter = @(Get-ChildItem -Path ([IO.Path]::GetTempPath()) -Directory -Filter 'VideoQualityAnalyzer-encoding-*' |
    Where-Object { $temporaryBefore -notcontains $_.FullName })
if ($temporaryAfter.Count -ne 0) { throw '一時出力が画面終了後も残っています。' }
exit $LASTEXITCODE
