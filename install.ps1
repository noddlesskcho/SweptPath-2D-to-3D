<#
  Builds Swept Path 2D to 3D for Revit 2024-2027 and installs it as a per-user Autodesk bundle:
    %APPDATA%\Autodesk\ApplicationPlugins\SweptPath2Dto3D.bundle\
  Restart Revit afterwards. Uses the .NET 10 SDK in %USERPROFILE%\.dotnet when present.
#>
param([string[]]$Versions = @('2024', '2025', '2026', '2027'))

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\SweptPath\SweptPath.csproj'
$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

$bundle = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\SweptPath2Dto3D.bundle'
New-Item -ItemType Directory -Force (Join-Path $bundle 'Contents') | Out-Null

foreach ($v in $Versions) {
    Write-Host "Building Revit $v..."
    & $dotnet build $project -c Release "-p:RevitVersion=$v" -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Build failed for Revit $v" }
    $out = Get-ChildItem (Join-Path $root "src\SweptPath\bin\$v\Release") -Directory | Select-Object -First 1
    $dest = Join-Path $bundle "Contents\$v"
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $out.FullName 'SweptPath2Dto3D.dll') $dest -Force
    Copy-Item (Join-Path $root 'bundle\SweptPath2Dto3D.addin') $dest -Force
}

(Get-Content (Join-Path $root 'bundle\PackageContents.xml') -Raw).Replace('__VERSION__', $version) |
    Set-Content (Join-Path $bundle 'PackageContents.xml') -Encoding UTF8

Write-Host "Installed Swept Path 2D to 3D $version to $bundle. Restart Revit to load it."
