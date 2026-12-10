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

## 24 fps素材を追加した検証（2026-12-11）

`test-data/自動テスト用/アニメまとめＰＲ_インタレなし24fps.mkv`を追加して、同フォルダーの`アニメまとめＰＲ_インタレなし29fps.mkv`と冒頭3秒を比較した。両方FFV1、1440×1080、yuv420p、開始PTSは0。`ffprobe`の公称・平均fpsはそれぞれ`24/1`と`30000/1001`。冒頭PTSは24 fps側が0、0.042、0.083、0.125秒、29.97 fps側が0、0.033、0.067、0.100秒だった。

| 共通時刻軸のfps | 比較組数 | SSIM All | フレーム別の結果 |
| --- | ---: | ---: | --- |
| 24 | 72 | 1.000000 | 72組すべて`All:1.000000` |
| `30000/1001` | 90 | 0.999233 | 72組が`All:1.000000`、18組に差（最小0.993426） |

24 fps基準の両側を同じフィルターで`framemd5`出力し、72行のフレーム時刻・バイト数・MD5を照合した結果、不一致は0だった。この区間の一致はSSIMの丸め表示だけでなく、復号後の画素ハッシュでも確認できた。

実行した比較コマンド。`$rate`を`'24'`と`'30000/1001'`のそれぞれにして実行した。`$tag`はログ名用に`'24'`または`'2997'`を指定する。

```powershell
$ff = 'tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe'
$dir = 'test-data/自動テスト用'
$left = "$dir/アニメまとめＰＲ_インタレなし24fps.mkv"
$right = "$dir/アニメまとめＰＲ_インタレなし29fps.mkv"
$out = 'measurement-results/frame-rate-feasibility'
New-Item -ItemType Directory -Force $out | Out-Null
$rate = '24'
$tag = '24'
$filter = "[0:v]setpts=PTS-STARTPTS,fps=$rate,format=yuv420p[a];[1:v]setpts=PTS-STARTPTS,fps=$rate,format=yuv420p[b];[a][b]ssim=stats_file=$out/real-24-vs-2997-at-$tag.log"
& $ff -hide_banner -loglevel info -t 3 -i $left -t 3 -i $right -filter_complex $filter -an -f null NUL
```

画素照合は各入力に`-t 3 -vf 'setpts=PTS-STARTPTS,fps=24,format=yuv420p' -an -f framemd5`を適用し、コメント行を除いた72行を比較した。

24 fpsを基準にすると今回の72組は一致した。一方、29.97 fpsを基準にすると24 fps側にない時刻のフレームも評価され、18組に差が現れた。これは比較が失敗したことを意味しない。どちらの時刻軸を品質評価の基準とするかで、対象フレームと評価値が変わることを示す。2素材の生成履歴、VFRや再生時の対応は今回検証していない。

## 全編の対応とシーク後のPTS位相（2026-12-11）

同じ24 fps・29.97 fpsのFFV1素材について、24 fpsを共通時刻軸とし、0秒以上60秒未満の全1,440組を`framemd5`で比較した。両側とも1,440枚を出力し、時刻・サイズ・画素MD5の不一致は0。`ssim`も1,440組、`All:1.000000`だった。フレーム時刻と枚数を固定するため、入力の`-t 60`だけに頼らず、`fps=24`の**後**に`trim=duration=60`を置く。入力に`-t 60`だけを指定した試行では、29.97 fps側が終端に1枚多い1,441枚となった。

```powershell
# $left、$rightは上記24 fpsと29.97 fpsの入力パス
& $ff -hide_banner -loglevel info -i $left -i $right -filter_complex '[0:v]setpts=PTS-STARTPTS,fps=24,trim=duration=60,format=yuv420p[a];[1:v]setpts=PTS-STARTPTS,fps=24,trim=duration=60,format=yuv420p[b];[a][b]ssim' -an -f null NUL
```

入力シーク後に`setpts=PTS-STARTPTS,fps=24`を適用すると、29.97 fps側のfps変換の位相がシーク先で再開する。先頭から連続復号した結果と、15秒・30秒・45秒・59秒から各3枚を照合すると、それぞれ2/3・0/3・2/3・1/3枚しかMD5が一致しなかった。24 fps側は各位置3/3枚一致。したがって、シーク後に単純にPTSを0へ戻す方法は採用できない。

`-copyts`で元PTSを保持し、対象時刻の約1秒前から入力を読み、絶対時刻の24 fps格子を作ってから必要な区間を`trim`で抜くと一致した。次の例は30秒、0始まりの**720番目**から3枚を取得する。

```powershell
& $ff -hide_banner -loglevel error -copyts -ss 29 -i $right -vf 'fps=24,trim=start=30:end=30.125,format=yuv420p' -an -f framemd5 -y 'measurement-results/frame-rate-feasibility/seek-preserve-pts-30.framemd5'
```

0始まりの共通フレーム番号0、1、7、359、719、1081、1437の各位置から3枚を抽出し、先頭からの全編復号結果と照合した。24 fps側・29.97 fps側の計14条件すべてで3/3枚のMD5が一致した。入力シーク位置は対象時刻の整数秒より1秒前とした。これは指定した位置と素材での確認であり、全ての形式・キーフレーム間隔で1秒の先読みが十分とは限らない。

現在のアプリの比較再生・コマ送りは同fpsのCFR素材に限定したままであり、この結果をそのまま再生中の左右同期や実提示fpsの確認とは扱わない。

## 専用テスト画面の比較操作（2026-12-11）

`--test-mixed-frame-rate`専用画面を追加した。24 fpsと29.97 fpsの2本をFFmpegの独立入力とし、`-copyts`で元PTSを維持する。各入力を24 fpsの共通格子へ合わせてから対象時刻を`trim`し、640×480へ縮小した左右画像を並べて表示する。再生・一時停止・前後1コマ・共通フレーム番号によるシークを操作できる。比較用の音声は出さない。通常の比較画面には接続していない。

```powershell
$exe = 'src/VideoQualityAnalyzer.App/bin/Release/net10.0-windows/VideoQualityAnalyzer.exe'
$left = (Resolve-Path 'test-data/自動テスト用/アニメまとめＰＲ_インタレなし24fps.mkv').Path
$right = (Resolve-Path 'test-data/自動テスト用/アニメまとめＰＲ_インタレなし29fps.mkv').Path
& $exe --test-mixed-frame-rate $left $right
```

`--auto`を加えた自動試験では、共通フレーム番号0・1・7・359・719・1081・1437の7位置で左右の縮小後のBGRA画素が全て一致した。719→720と720→719の前後1コマ、再生による番号の前進、一時停止後150 msの番号保持も合格。結果は`measurement-results/frame-rate-feasibility/dedicated-screen.json`に入力パスなしで保存する。アプリのビットマップへ渡す画素を照合したもので、実ディスプレイへの提示時刻・fpsや、ユーザーによる画面の目視確認ではない。

Releaseソリューションビルドは警告0・エラー0。`tests/Run-Tests.ps1 -NoRestore`はMSTest 83件とエンコード画面18条件が合格した。最初の制限付き実行ではテストホストが停止したため中断し、再実行で結果を取得した。

## 品質指標とフレーム時刻の基準（2026-12-11）

専用画面に「3秒の品質値を比較」を追加し、24 fpsと`30000/1001` fpsの両方を共通格子として冒頭3秒のSSIM・PSNR・VMAFを計算した。画面の`--auto`検証でも同じ計算を実行し、各指標のフレーム数と完全一致数を確認する。

| 共通時刻軸 | 評価組数 | SSIM平均 | PSNR有限値の組数 | PSNR有限値だけの平均 | VMAF平均 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 24 fps | 72 | 1.000000 | 0 | 算出不可 | 97.762329 |
| `30000/1001` fps | 90 | 0.999233 | 18 | 50.119444 dB | 97.491330 |

24 fps基準では72組の画素が全て一致するため、PSNRは全組無限大。VMAFは同一画素でも100にはならず、ここでは97.762329だった。29.97 fps基準では72組が画素一致し、追加の時刻18組に差が出た。FFmpegが出す29.97 fps基準の全体PSNRは56.747377 dBだが、上表の50.119444 dBは既存`QualityEvaluationService.ParseStats`と同じく**有限値18組だけの算術平均**であり、定義が異なる。24 fps基準では既存パーサーは集計可能なPSNR値がないとして結果を返さない。

実験用CSVは`measurement-results/frame-rate-feasibility/quality-screen-24.csv`と`quality-screen-2997.csv`にUTF-8 BOM付きで保存する。各行は共通格子上の0始まりの番号と、その番号を基準fpsで割った時刻、3指標を記録する。PSNR無限大は文字列「無限大」として残し、有限値の平均と混同しない。例えば29.97 fps基準の番号2は0.066733秒でSSIM 0.996568、PSNR 48.49 dB。24 fps基準の番号2は0.083333秒でSSIM 1.000000、PSNR無限大。同じ番号でも指す時刻は違う。

この組で24 fps動画を元動画として画質を評価するなら、元動画の24 fps時刻を基準にするのが妥当。29.97 fps格子の追加18組の差はフレームの配置間隔の違いを含み、圧縮による画素劣化だけを表さない。一般化する際は、元動画のPTSを評価基準とする方法と、フレームの重複・欠落を別に測る方法を分けて検証する必要がある。この時点では通常画面の評価経路とCSV出力は変更していなかった。VFR、音声同期、実提示fpsも未検証。

## 確定仕様（2026-12-11）

異なるfpsのCFR動画の画質評価は、元動画・比較動画の役割にかかわらず**低い方のfps**を共通時刻軸に採用する。24 fpsと29.97 fpsの組では24 fps、29.97 fpsと約59.94 fpsの組では29.97 fpsを使う。全編・部分評価のフレーム番号と時刻、グラフ、フレームCSVにも同じ軸を使う。これは利用者が確定した完成版の仕様であり、両方のfpsを試した上記の実験結果は比較資料として残す。

## 異コーデック素材での専用画面検証と通常画面への組み込み

`--test-mixed-codec-evaluation --auto`で冒頭3秒の全編評価（VMAF・SSIM・PSNR）、2区間の部分評価（SSIM）、左右を逆にした全編評価を実行した。FFmpegでは両入力を`setpts=PTS-STARTPTS,fps=<低い方のfps>,trim=duration=<共通長>,settb=AVTB,setpts=N/(fps*TB)`へ通し、部分評価は共通格子上の番号で選択する。

| 入力 | 共通fps | 全編組数 | 部分組数 | SSIM平均 | VMAF平均 | PSNR有限値平均 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| FFV1 24 fps / H.265 29.97 fps | 24 | 72 | 24 | 0.987548 | 96.066297 | 44.931667 dB |
| FFV1 29.97 fps / H.265 59.94 fps | 29.97 | 90 | 24 | 0.984526 | 95.377444 | 43.910444 dB |

部分評価のフレーム番号とSSIM値は全編評価の同じ番号と一致し、左右を逆にしても共通fpsと組数は変わらなかった。結果は`measurement-results/frame-rate-feasibility/mixed-codec-dedicated.json`に残した。通常画面でも`--verify-main-mixed-evaluation`を2組で実行し、3秒の部分評価が72組と90組になり、一覧、グラフ、フレームCSVの時刻を確認した。VFR、異解像度の評価と物理画面の実提示fpsは未検証。VFRは別途検討する。
