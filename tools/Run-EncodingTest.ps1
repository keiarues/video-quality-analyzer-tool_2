param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = Join-Path $root 'tools/dotnet/dotnet.exe'
$ffmpeg = Join-Path $root 'tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe'
$sampleDirectory = Join-Path $root 'measurement-results/encoding-test'
$sample = Join-Path $sampleDirectory 'source.ts'
$ffprobe = Join-Path $root 'tools/ffmpeg-9.0.2-essentials_build/bin/ffprobe.exe'
$app = Join-Path $root 'src/VideoQualityAnalyzer.App/bin/Release/net10.0-windows/VideoQualityAnalyzer.dll'

if (-not $NoBuild) {
    & $dotnet build (Join-Path $root 'src/VideoQualityAnalyzer.App/VideoQualityAnalyzer.App.csproj') -c Release --no-restore -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

New-Item -ItemType Directory -Force -Path $sampleDirectory | Out-Null
& $ffmpeg -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=64x64:rate=60000/1001' `
    -frames:v 60 -vf 'tinterlace=interleave_top' -c:v mpeg2video -flags +ildct+ilme `
    -f mpegts -y $sample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

function Invoke-EncodingCase {
    param([string[]]$CaseArguments = @(), [int]$ExpectedFrames = 60,
        [string]$SamplePath = $sample, [string[]]$ExpectedAudioCodecs = @())
    $encoderIndex = [Array]::IndexOf($CaseArguments, '--encoder')
    $selectedEncoder = if ($encoderIndex -ge 0) { $CaseArguments[$encoderIndex + 1] } else { 'ffv1' }
    $codec = switch -Regex ($selectedEncoder) {
        '^(libx264|h264_)' { 'H264'; break }
        '^(libx265|hevc_)' { 'H265'; break }
        '^(libaom-av1|libsvtav1|av1_)' { 'AV1'; break }
        '^mpeg2' { 'MPEG2'; break }
        default { 'FFV1' }
    }
    $rate = if ($selectedEncoder -eq 'ffv1') { '可逆' }
        elseif ($CaseArguments -contains '--quality') { '品質23' }
        else { '4000kbps' }
    $reference = if ($CaseArguments -contains '--reference') { '_REF' } else { '' }
    $stem = [IO.Path]::GetFileNameWithoutExtension($SamplePath)
    $encoded = Join-Path $sampleDirectory "${stem}${reference}_${codec}_${rate}.mkv"
    Remove-Item -LiteralPath $encoded -ErrorAction SilentlyContinue
    & $dotnet $app --test-encoding --auto @CaseArguments $SamplePath
    if ($LASTEXITCODE -ne 0) { throw "エンコード画面の自動試験に失敗しました: $CaseArguments" }
    if (-not (Test-Path -LiteralPath $encoded)) { throw '入力動画と同じ場所に出力が見つかりません。' }
    $frameCount = & $ffprobe -v error -select_streams v:0 -count_frames `
        -show_entries stream=nb_read_frames -of 'default=noprint_wrappers=1:nokey=1' $encoded
    if ($LASTEXITCODE -ne 0 -or [int]$frameCount -ne $ExpectedFrames) {
        throw "出力のフレーム数が一致しません: $frameCount / $ExpectedFrames"
    }
    $streams = & $ffprobe -v error -show_entries stream=codec_type,codec_name -of json $encoded |
        ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw '出力の音声ストリームを確認できません。' }
    $actualAudioCodecs = @($streams.streams | Where-Object codec_type -eq 'audio' |
        ForEach-Object codec_name)
    if ($actualAudioCodecs.Count -ne $ExpectedAudioCodecs.Count -or
        (Compare-Object $actualAudioCodecs $ExpectedAudioCodecs)) {
        throw "出力の音声コーデックが一致しません: $($actualAudioCodecs -join ',')"
    }
}

Invoke-EncodingCase
Invoke-EncodingCase -CaseArguments @('--bwdif')
Invoke-EncodingCase -CaseArguments @('--reference')
Invoke-EncodingCase -CaseArguments @('--field') -ExpectedFrames 120
Invoke-EncodingCase -CaseArguments @('--yadif', '--cbr')
Invoke-EncodingCase -CaseArguments @('--quality', '--encoder', 'libx265')
Invoke-EncodingCase -CaseArguments @('--no-deinterlace', '--encoder', 'ffv1')
foreach ($selectedEncoder in @('libx265', 'libaom-av1', 'mpeg2video')) {
    Invoke-EncodingCase -CaseArguments @('--cbr', '--encoder', $selectedEncoder)
}
foreach ($selectedEncoder in @('libx264', 'libaom-av1', 'mpeg2video')) {
    Invoke-EncodingCase -CaseArguments @('--quality', '--encoder', $selectedEncoder)
}
foreach ($selectedEncoder in @('ffv1', 'libx265', 'libaom-av1', 'mpeg2video')) {
    Invoke-EncodingCase -CaseArguments @('--encoder', $selectedEncoder)
}

$audioSample = Join-Path $sampleDirectory 'source-audio.ts'
& $ffmpeg -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=64x64:rate=30' `
    -f lavfi -i 'sine=frequency=440:sample_rate=48000' `
    -f lavfi -i 'sine=frequency=880:sample_rate=48000' `
    -map 0:v -map 1:a -map 2:a -t 0.5 -c:v mpeg2video -c:a:0 mp2 -c:a:1 ac3 -f mpegts -y $audioSample
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Invoke-EncodingCase -SamplePath $audioSample -ExpectedFrames 15 -ExpectedAudioCodecs @('mp2', 'ac3')
exit 0
