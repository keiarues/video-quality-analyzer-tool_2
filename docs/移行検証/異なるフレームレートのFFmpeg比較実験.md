# 異なるフレームレートのFFmpeg比較実験

実施日: 2026-12-11

## 結論

FFmpeg単体で異なるフレームレートの2本を比較できた。両入力を**共通の時刻軸と出力fpsに変換してから**`ssim`へ渡す。生成した30/60 fpsの同一画素素材では90組のSSIMが1.000000となり、配置済みの約29.97/59.94 fps素材でも3秒間の90組を評価できた。

この結果はFFmpegでの品質比較の実現性を示す。現在のアプリの同fps・同解像度CFR制限は変更していない。比較再生、コマ送り、品質評価への組み込みは別の検証が必要。

## 使用環境と素材

- 配置済み`tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe`と`ffprobe.exe`を使用。
- 生成素材: `testsrc2`の160×90、30 fps、3秒をFFV1で保存し、`fps=60`で各フレームを複製した60 fps版を作成。両方とも開始PTSは0。
- 実動画: `test-data/自動テスト用/300_インタレース比較/アニメまとめＰＲ_H265_インタレ解除_29fps.mkv`と同フォルダーの`アニメまとめＰＲ_H265_インタレ解除_59fps.mkv`。両方1440×1080、開始PTSは0。`ffprobe`の公称・平均fpsは前者が`30000/1001`、後者が`19001/317`（約59.94）。冒頭PTSは前者が0、0.033、0.067秒、後者が0、0.017、0.033、0.050、0.067秒。

## 再現コマンド（PowerShell）

リポジトリのルートで実行する。`-t 3`は今回の短い検証区間であり、実利用では共通の比較区間を指定する。

```powershell
$ff = 'tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe'
$out = 'measurement-results/frame-rate-feasibility'
New-Item -ItemType Directory -Force $out | Out-Null
$dir = 'test-data/自動テスト用/300_インタレース比較'
$left = "$dir/アニメまとめＰＲ_H265_インタレ解除_29fps.mkv"
$right = "$dir/アニメまとめＰＲ_H265_インタレ解除_59fps.mkv"
& $ff -hide_banner -loglevel info -t 3 -i $left -t 3 -i $right -filter_complex '[0:v]setpts=PTS-STARTPTS,fps=30000/1001,format=yuv420p[a];[1:v]setpts=PTS-STARTPTS,fps=30000/1001,format=yuv420p[b];[a][b]ssim=stats_file=measurement-results/frame-rate-feasibility/real-ssim.log' -an -f null NUL
```

`setpts=PTS-STARTPTS`は各映像の開始位置を0に合わせる。`fps=30000/1001`は共通時刻軸の出力フレームを作り、59.94 fps側から約半数を選ぶ。`format=yuv420p`は両側の画素形式を一致させる。素材に開始時刻差、異なる解像度、色特性の差がある場合は、このコマンドをそのまま適用せず、それぞれの整合方法を決める必要がある。

## 実行結果

| 条件 | 比較組数 | SSIM All | 結果 |
| --- | ---: | ---: | --- |
| 生成30 fps対60 fps、両側を30 fpsへ変換 | 90 | 1.000000 | 複製元と同じ画素の組を比較できた |
| 実動画29.97 fps対約59.94 fps、両側を`30000/1001`へ変換 | 90 | 0.988511 | FFmpeg終了コード0、フレーム別ログ90行 |
| 同じ実動画で`fps`変換を省略 | 91 | 0.988478 | 実行自体は成功したが、比較組数と値が変わった |

生成素材のコマンドは次のとおり。比較には上記コマンドの入力を生成素材に置き換え、両側の`fps`を`30`にした。

```powershell
& $ff -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=160x90:rate=30:duration=3' -c:v ffv1 -level 3 -y 'measurement-results/frame-rate-feasibility/synthetic-30.mkv'
& $ff -hide_banner -loglevel error -i 'measurement-results/frame-rate-feasibility/synthetic-30.mkv' -vf 'fps=60' -c:v ffv1 -level 3 -y 'measurement-results/frame-rate-feasibility/synthetic-60.mkv'
```

`fps`変換を省いた結果も数値を出せるが、比較時刻と終端の扱いを固定していない。品質値として採用する前に共通時刻軸を明示する必要がある。また、59.94 fps側にしか存在しない中間時刻の映像は、今回の29.97 fps基準の評価には入らない。フレーム複製や間引きの方針、開始・終端のPTS、VFRでの対応、異なる色特性・解像度、再生中の同期と実提示fpsは未検証。

次は専用テスト画面で、元PTSと共通時刻軸の対応、再生・一時停止・コマ送り、品質評価値の扱いを検証する。
