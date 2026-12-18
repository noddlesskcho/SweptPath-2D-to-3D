@echo off
rem Installs Swept Path 2D to 3D for the current Windows user (Revit 2024-2027). Close Revit first.
tasklist /FI "IMAGENAME eq Revit.exe" | findstr /I "Revit.exe" >nul
if not errorlevel 1 (
  echo Revit is running. Close Revit, then run Install.cmd again.
  pause
  exit /b 1
)
set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\SweptPath2Dto3D.bundle"
if exist "%TARGET%\Contents" rmdir /s /q "%TARGET%\Contents"
robocopy "%~dp0SweptPath2Dto3D.bundle" "%TARGET%" /E /NFL /NDL /NJH /NJS >nul
if errorlevel 8 (
  echo Install failed.
  pause
  exit /b 1
)
echo Swept Path 2D to 3D is installed. Start Revit and look on the Pnyx Tools tab.
pause
