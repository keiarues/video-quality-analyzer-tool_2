# 異なる解像度のFFmpeg直接比較実験

実施日: 2026-12-12

## 目的と結論

解像度をそろえる処理を加えず、配置済みFFmpegへ異なる解像度の動画を直接渡して品質指標を計算できるか確認した。**SSIM・PSNR・XPSNR・VMAFはいずれも入力サイズの不一致で停止した。** FFmpegはこれらのフィルターの前で解像度を自動調整しなかった。比較結果は生成されていない。

## 素材と条件

- FFmpeg・FFprobe: `tools/ffmpeg-9.0.2-essentials_build/bin/` の配置済み実行ファイル。
- 左: `test-data/自動テスト用/400_解像度変更テスト/アニメまとめＰＲ_インタレなし29fps_H265_1280-720.mkv`。
- 右: 同フォルダーの `アニメまとめＰＲ_インタレなし29fps_H265_1920-1080.mkv`。
- FFprobeで確認した両入力の映像はH.265、`yuv420p`、SAR 1:1、平均・公称fps `30000/1001`、開始時刻0秒。解像度だけが1280×720と1920×1080で異なる。両方とも約60秒。
- `scale`、`pad`、`crop`、`setsar`、`fps`、`setpts`などのフィルターは使わない。音声は出力しない。出力は破棄し、最大30フレームで試す。

## 再現コマンド（PowerShell）

リポジトリのルートで実行する。動画パスはそれぞれ一つの引数として渡す。

```powershell
$ff = 'tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe'
$dir = 'test-data/自動テスト用/400_解像度変更テスト'
$left = Join-Path $dir 'アニメまとめＰＲ_インタレなし29fps_H265_1280-720.mkv'
$right = Join-Path $dir 'アニメまとめＰＲ_インタレなし29fps_H265_1920-1080.mkv'
foreach ($metric in @('ssim', 'psnr', 'xpsnr', 'libvmaf')) {
    & $ff -hide_banner -loglevel error -i $left -i $right -filter_complex "[0:v][1:v]$metric" -frames:v 30 -an -f null NUL
    "${metric}: 終了コード $LASTEXITCODE"
}
```

| 指標 | FFmpegの主なエラー | 終了コード |
| --- | --- | ---: |
| SSIM | `Width and height of input videos must be same.` | -22 |
| PSNR | `Width and height of input videos must be same.` | -22 |
| XPSNR | `Width and height of the input videos must match.` | -22 |
| VMAF | `input width must match.` / `input height must match.` | -22 |

対照試験として1280×720の同じ動画を2入力にして`ssim`へ渡すと、30フレームの処理が終了コード0で完了し、`All:1.000000`になった。したがって、上記の停止はFFmpegやフィルターの起動不良ではなく、入力サイズの不一致による。

## 次の検証課題

異なる解像度の品質評価には、比較前に共通の画素格子へ変換する方法と、その変換が評価値へ与える影響を決める必要がある。縦横比が同じ組と異なる組を分け、拡大・縮小・余白・切り抜きの扱いを検証する。今回、比較再生やアプリへの組み込み、実提示fpsは検証していない。
