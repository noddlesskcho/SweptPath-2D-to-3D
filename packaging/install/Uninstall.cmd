@echo off
rem Removes Swept Path 2D to 3D for the current Windows user. Close Revit first.
set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\SweptPath2Dto3D.bundle"
if exist "%TARGET%" rmdir /s /q "%TARGET%"
echo Swept Path 2D to 3D is removed.
pause
