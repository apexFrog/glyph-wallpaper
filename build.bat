@echo off
chcp 65001 >nul
cd /d "%~dp0"
dotnet publish app\GlyphWallpaper.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
if errorlevel 1 (
  echo Build failed!
  pause
  exit /b 1
)
echo.
echo Done: dist\GlyphWallpaper.exe
pause
