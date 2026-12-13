@echo off
chcp 65001 >nul
cd /d "%~dp0"
set "DOTNET_ROOT=%~dp0tools\dotnet"

if "%~1"=="" (
    set "LEFT=%~dp0test-data\自動テスト用\アニメまとめＰＲ_インタレなし24fps.mkv"
    set "RIGHT=%~dp0test-data\自動テスト用\400_解像度変更テスト\アニメまとめＰＲ_インタレなし29fps_H265_1280-720.mkv"
) else (
    if "%~2"=="" goto usage
    set "LEFT=%~1"
    set "RIGHT=%~2"
)

if not exist "%LEFT%" goto missing
if not exist "%RIGHT%" goto missing
"%DOTNET_ROOT%\dotnet.exe" build "%~dp0src\VideoQualityAnalyzer.App\VideoQualityAnalyzer.App.csproj" -c Release --no-restore -m:1 -p:UseSharedCompilation=false
if errorlevel 1 goto failed
"%DOTNET_ROOT%\dotnet.exe" "%~dp0src\VideoQualityAnalyzer.App\bin\Release\net10.0-windows\VideoQualityAnalyzer.dll" --test-mixed-comparison "%LEFT%" "%RIGHT%" %3 %4
if errorlevel 1 goto failed
exit /b 0

:usage
echo 動画を2本とも指定してください。省略時は配置済みの異解像度・異fps動画を使います。
goto failed

:missing
echo 指定した動画が見つかりません。

:failed
pause
exit /b 1
