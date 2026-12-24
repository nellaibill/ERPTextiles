<#
.SYNOPSIS
  Builds the Textile ERP for installation on the shop server.

.DESCRIPTION
  Builds the React app, publishes the .NET API as a self-contained Windows x64 app (the server needs no .NET install),
  puts the web app in its wwwroot folder and adds the deploy scripts. Copy the output folder to the server and run
  deploy\install-service.ps1 there.

.EXAMPLE
  .\deploy\publish.ps1
  .\deploy\publish.ps1 -Output D:\Release\TextileErp
#>
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\dist\TextileErp'),
    # Use the node_modules already installed (for a quick rebuild on a developer machine).
    [switch]$SkipInstall
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$Output = [IO.Path]::GetFullPath($Output)

Write-Host "1/4 Building the web app..." -ForegroundColor Cyan
Push-Location (Join-Path $root 'frontend')
try {
    if (-not $SkipInstall) {
        npm ci --no-audit --no-fund
        if ($LASTEXITCODE) { throw "npm ci failed" }
    }
    npm run build
    if ($LASTEXITCODE) { throw "The web app did not build" }
} finally { Pop-Location }

Write-Host "2/4 Publishing the API to $Output ..." -ForegroundColor Cyan
if (Test-Path $Output) {
    # Keep nothing from an older build except what an installed copy would need (there is none in a build folder).
    Remove-Item $Output -Recurse -Force
}
dotnet publish (Join-Path $root 'backend\src\TextileErp.Api') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $Output
if ($LASTEXITCODE) { throw "dotnet publish failed" }

Write-Host "3/4 Adding the web app..." -ForegroundColor Cyan
$www = Join-Path $Output 'wwwroot'
New-Item -ItemType Directory -Force $www | Out-Null
Copy-Item (Join-Path $root 'frontend\dist\*') $www -Recurse -Force
# Development settings and secrets never ship.
Remove-Item (Join-Path $Output 'appsettings.Development.json') -ErrorAction SilentlyContinue
Remove-Item (Join-Path $Output 'App_Data') -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "4/4 Adding the deploy scripts..." -ForegroundColor Cyan
$dep = Join-Path $Output 'deploy'
New-Item -ItemType Directory -Force $dep | Out-Null
Get-ChildItem $PSScriptRoot -Filter *.ps1 | Where-Object Name -ne 'publish.ps1' | Copy-Item -Destination $dep
Copy-Item (Join-Path $root 'docs\DEPLOYMENT.md'), (Join-Path $root 'docs\FIRST_SHOP_TRIAL.md') $Output -ErrorAction SilentlyContinue

$version = (Get-Date -Format 'yyyy.MM.dd.HHmm')
Set-Content (Join-Path $Output 'version.txt') $version
$size = (Get-ChildItem $Output -Recurse | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Done: {0} ({1:N0} MB), version {2}" -f $Output, $size, $version) -ForegroundColor Green
Write-Host "Copy this folder to the server and run, as Administrator:  deploy\install-service.ps1 -CreateDatabase"
