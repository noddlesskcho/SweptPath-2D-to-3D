<#
.SYNOPSIS
  Builds the Swept Path 2D to 3D bundle, the install zip and (when Inno Setup is available) the setup .exe,
  for Revit 2024, 2025, 2026 and 2027.

.DESCRIPTION
  Bundle layout (loaded by Revit from %APPDATA%\Autodesk\ApplicationPlugins):
    SweptPath2Dto3D.bundle\
      PackageContents.xml
      Contents\<year>\SweptPath2Dto3D.addin, SweptPath2Dto3D.dll

  Outputs in artifacts\:
    SweptPath2Dto3D-<version>.zip         bundle + Install.cmd / Uninstall.cmd / README.txt
    SweptPath2Dto3D-Setup-<version>.exe   single-file installer (needs Inno Setup 6: ISCC.exe)

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File packaging\build-package.ps1
#>
$ErrorActionPreference = 'Stop'
$root      = Split-Path -Parent $PSScriptRoot
$packaging = $PSScriptRoot
$project   = Join-Path $root 'src\SweptPath\SweptPath.csproj'
$artifacts = Join-Path $root 'artifacts'
$build     = Join-Path $artifacts 'build'
$bundle    = Join-Path $artifacts 'SweptPath2Dto3D.bundle'
$years     = '2024', '2025', '2026', '2027'

# dotnet: prefer the per-user .NET 10 SDK used for development.
$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'Version not found in SweptPath.csproj.' }
Write-Host "Swept Path 2D to 3D $version"

# 1. Clean Release builds, one per Revit version.
foreach ($path in $build, $bundle) { if (Test-Path $path) { Remove-Item $path -Recurse -Force } }
foreach ($year in $years) {
    & $dotnet build $project -c Release -p:RevitVersion=$year -o (Join-Path $build $year) --no-incremental --nologo -v:minimal
    if ($LASTEXITCODE -ne 0) { throw "Build failed: Revit $year" }
}

# 2. Bundle.
foreach ($year in $years) {
    $dest = Join-Path $bundle "Contents\$year"
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $build "$year\SweptPath2Dto3D.dll") $dest
    Copy-Item (Join-Path $root 'bundle\SweptPath2Dto3D.addin') $dest
}
(Get-Content (Join-Path $root 'bundle\PackageContents.xml') -Raw).Replace('__VERSION__', $version) |
    Set-Content (Join-Path $bundle 'PackageContents.xml') -Encoding UTF8

# 3. Check: every year has the add-in and its DLL, and no Revit API DLL was copied by mistake.
foreach ($year in $years) {
    foreach ($file in 'SweptPath2Dto3D.dll', 'SweptPath2Dto3D.addin') {
        if (-not (Test-Path (Join-Path $bundle "Contents\$year\$file"))) { throw "Missing Contents\$year\$file" }
    }
}
if (Get-ChildItem $bundle -Recurse -Filter 'RevitAPI*.dll') { throw 'Revit API DLLs must not be shipped.' }

# 4. Zip with install scripts.
$zipRoot = Join-Path $artifacts 'zip'
if (Test-Path $zipRoot) { Remove-Item $zipRoot -Recurse -Force }
New-Item -ItemType Directory -Force $zipRoot | Out-Null
Copy-Item $bundle $zipRoot -Recurse
Copy-Item (Join-Path $packaging 'install\*') $zipRoot
$zip = Join-Path $artifacts "SweptPath2Dto3D-$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $zipRoot '*') -DestinationPath $zip
Remove-Item $zipRoot -Recurse -Force
Write-Host "Zip:       $zip"

# 5. Setup .exe (Inno Setup 6).
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($iscc) {
    & $iscc "/DAppVersion=$version" "/DBundleDir=$bundle" "/DOutputDir=$artifacts" /Q (Join-Path $packaging 'installer.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
    Write-Host "Installer: $(Join-Path $artifacts "SweptPath2Dto3D-Setup-$version.exe")"
}
else {
    Write-Host 'Inno Setup 6 not found: setup .exe skipped (the zip is complete).'
}
