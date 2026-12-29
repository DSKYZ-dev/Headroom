@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the .NET Framework 4.x compiler at %CSC%
  exit /b 1
)
if not exist "vendor\webview2\Microsoft.Web.WebView2.Core.dll" (
  echo Could not find the WebView2 libraries in vendor\webview2
  exit /b 1
)
if not exist "dist" mkdir "dist"
copy /Y "vendor\webview2\Microsoft.Web.WebView2.Core.dll" "dist\" >nul
copy /Y "vendor\webview2\Microsoft.Web.WebView2.WinForms.dll" "dist\" >nul
copy /Y "vendor\webview2\WebView2Loader.dll" "dist\" >nul
"%CSC%" -nologo -target:winexe -platform:x64 -optimize+ -codepage:65001 -out:"dist\Headroom.exe" ^
  -win32manifest:"src\Headroom\app.manifest" ^
  -win32icon:"assets\headroom.ico" ^
  -resource:"assets\headroom.ico",Headroom.assets.headroom.ico ^
  -lib:"vendor\webview2" ^
  -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll ^
  -r:System.Management.dll -r:System.Web.Extensions.dll -r:System.Security.dll -r:System.Net.Http.dll -r:System.IO.Compression.dll ^
  -r:Microsoft.Web.WebView2.Core.dll -r:Microsoft.Web.WebView2.WinForms.dll ^
  "src\Headroom\*.cs"
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
if exist "dist\ui" rmdir /S /Q "dist\ui"
xcopy "ui" "dist\ui" /E /I /Q /Y >nul
if errorlevel 1 (
  echo BUILD FAILED - could not copy the interface files
  exit /b 1
)
if not exist "dist\ui\assets" mkdir "dist\ui\assets"
copy /Y "assets\brand\dafe-mark.svg" "dist\ui\assets\dafe-mark.svg" >nul
if errorlevel 1 (
  echo BUILD FAILED - could not copy the DAFE Productions mark
  exit /b 1
)
if not exist "dist\licenses" mkdir "dist\licenses"
if exist "vendor\xvirus\LICENSE.txt" copy /Y "vendor\xvirus\LICENSE.txt" "dist\licenses\Xvirus-LICENSE.txt" >nul
if exist "THIRD_PARTY_NOTICES.md" copy /Y "THIRD_PARTY_NOTICES.md" "dist\" >nul
if exist "LICENSE" copy /Y "LICENSE" "dist\" >nul
copy /Y "vendor\webview2\LICENSE.txt" "dist\licenses\WebView2-LICENSE.txt" >nul
copy /Y "vendor\webview2\NOTICE.txt" "dist\licenses\WebView2-NOTICE.txt" >nul
echo BUILD OK - dist\Headroom.exe
exit /b 0
