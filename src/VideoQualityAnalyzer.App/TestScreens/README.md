# 開発用テスト画面

通常利用の画面と区別するため、専用検証画面をこのフォルダーに置く。

| ファイル | 検証対象 | 起動引数 |
|---|---|---|
| FolderDropTestWindow.cs | フォルダー登録 | `--test-folder-drop` |
| GroupFolderDropTestWindow.cs | グループ名への単一フォルダ入力と不正なドロップの拒否 | `--test-group-folder-drop --auto` |
| FfmpegDownloadTestWindow.cs | FFmpegの取得 | `--test-ffmpeg-download` |
| SettingsWindow.Verification.cs | 設定画面の無効な入力・保存拒否・自動検出・バージョン表示とダウンロード検証 | `--verify-settings-detection`、`--verify-ffmpeg-settings` |
| CsvExportTestWindow.cs | 品質CSVの保存・読み戻し | `--test-csv-export --auto` |
| ShortcutTestWindow.cs | キー割り当てとホイール対象領域の専用画面検証 | `--test-shortcuts --auto` |
| ResolutionEncodingTestWindow.cs | 解像度変更なしのSAR維持と、640×360・SAR 1:1への実エンコード | `--test-encoding-resolution --auto` |
| MainWindow/MainWindow.ShortcutVerification.cs | 主画面のプレビュー・再生UI・グラフ・両一覧のフォーカス判定 | `--verify-main-shortcuts` |
| MainWindow/MainWindow.StartupVerification.cs | 主画面の高密度寸法、映像とグラフの最小化、一覧幅の復元 | `--verify-main-density` など |
| GraphPlaybackTestWindow.cs | グラフ表示中の再生 | `--graph-playback-test` |
| GraphImageSaveWindow.Verification.cs | グラフ画像保存画面のサンプル・画像出力、画像テーマの即時切り替え | `--test-graph-image --auto` |
| NewQualityMetricsTestWindow.cs | XPSNRの全編・部分評価とCSV列。同fps・異fpsの実動画を使用 | `--test-new-quality-metrics --auto 元動画 比較動画` |
| DisplayRasterEvaluationTestWindow.cs | 元動画のSARを反映した表示画素で異解像度の4指標・部分区間と通常APIを検証 | `--test-display-raster-evaluation --auto 元動画 比較動画` |
| MixedComparisonTestWindow.cs | 異解像度・異fpsのCFR動画を共通時刻にそろえ、左右の元解像度画像、差分用表示格子、ワイプ・ヒートマップ・再生操作と途中シークを検証 | `--test-mixed-comparison --auto 元動画 比較動画`、長時間は`--long`を追加 |
| EvaluationStartWarningTestWindow.cs | 異fps・異解像度・画素の縦横比の警告文と同条件の非表示を検証 | `--test-evaluation-start-warning --auto` |
| DarkPaletteTestWindow.cs | 共通の暗色配色。実グラフ・操作部品・一覧と、メニュー・選択欄の展開画像を確認 | `--test-dark-palette --auto` |
| FrameGraphSmoothingTestWindow.cs | 模擬SSIMの10系列を使い、移動平均線と全グラフ表示を独立に切り替える。個別選択時は全グラフ表示オフで他系列を非表示、オンで薄く表示 | `--test-frame-graph-smoothing`、`--test-frame-graph-smoothing --auto` |
| FileGraphGroupLabelsTestWindow.cs | 12点・3グループと未設定の接続、端点名と評価値の配置、小数2桁の数値表記、選択点の輪郭線4と数値の太字、密集時の数値省略 | `--test-file-graph-groups`、`--test-file-graph-groups --auto` |
| FluentThemeTestWindow.cs | Fluent Darkの標準部品と展開メニュー・コンボボックスの画像を確認 | `--test-fluent-theme --auto` |
| DisplayStyleTestWindow.cs | 4つのThemeModeと対応パレット、標準部品、タブの選択表示、グラフ色、設定値の保存・読み込みを確認 | `--test-display-style --auto --theme Light` など |
| UiSizingTestWindow.cs | Windows 11基準の文字サイズ・標準部品の最小高さ・標準テンプレートを4テーマで確認 | `--test-ui-sizing --auto --theme Light` など |
| UiDensityComparisonTestWindow.cs | 変更前14・前段階12・現行の高密度12を同じ内容で横並びに比較。`--auto`で配置と画像を確認 | `--test-ui-density`、`--test-ui-density --auto --theme System` |
| SettingsWindow.Verification.cs | 表示スタイルの選択肢と保存済み選択の復元 | `--verify-display-style-settings` |
| App.TestScreens.cs | 専用テスト画面の起動分岐 | `--test-*` など |
| App.Verification.cs | グラフ準備・評価・比較などの検証起動分岐 | `--verify-*` など |
| MainWindow/ | 主画面の検証専用partialクラス | `--verify-main-*` など |
| MainWindow/MainWindow.PreviewVerification.cs など | 主画面のプレビュー・評価とグラフ・比較・一覧の機能別検証 | `--verify-preview-controls`、`--verify-main-*` |
| MainWindow/MainWindow.LibraryFilesVerification.cs | 同時・重複追加、失敗時の予約解除、選択維持、個別・全削除中の登録 | `--verify-concurrent-add` |

起動引数の詳細や入力ファイルは `App.TestScreens.cs`、`App.Verification.cs`、検証ツールを参照。名前空間と起動方法は変更していない。SDKの標準ファイル収集でビルドされるため、移動後も開発用引数で起動できる。この整理は配布物からテスト機能を除外するものではない。

通常利用でも使う画面・部品は用途別フォルダーに置く。配置は[アプリのソース配置](../README.md)を参照。通常画面の操作を確認するpartialクラスも通常画面と同じ名前空間で維持する。
