@echo off
cd /d "%~dp0"
set "DOTNET_ROOT=%~dp0tools\dotnet"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
"%DOTNET_ROOT%\dotnet.exe" build "%~dp0src\VideoQualityAnalyzer.App\VideoQualityAnalyzer.App.csproj" -c Release --no-restore -m:1 /nodeReuse:false
if errorlevel 1 goto failed
"%DOTNET_ROOT%\dotnet.exe" "%~dp0src\VideoQualityAnalyzer.App\bin\Release\net10.0-windows\VideoQualityAnalyzer.dll" --test-frame-graph-smoothing %*
if errorlevel 1 goto failed
exit /b 0
:failed
pause
exit /b 1
