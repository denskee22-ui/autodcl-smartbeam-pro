<#
.SYNOPSIS
  Builds, tests and packages AutoDCL SmartBeam Pro for Windows x64.
  Output: artifacts\publish\AutoDCL-SmartBeam-Pro.exe and artifacts\AutoDCL-SmartBeam-Pro-Setup-<ver>.exe
.PARAMETER Dotnet   Path to dotnet.exe (.NET 10 SDK). Default: dotnet on PATH, else %USERPROFILE%\.dotnet10\dotnet.exe
.PARAMETER SkipTests  Skip the automated test suite.
#>
param([string]$Dotnet = "", [switch]$SkipTests)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $Dotnet) {
  $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
  $Dotnet = if ($onPath -and (& $onPath.Source --list-sdks | Select-String '^10\.')) { $onPath.Source } else { "$env:USERPROFILE\.dotnet10\dotnet.exe" }
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"
$sln = Join-Path $root "apps\windows\SmartBeam.sln"
$app = Join-Path $root "apps\windows\src\SmartBeam.App\SmartBeam.App.csproj"
$publish = Join-Path $root "artifacts\publish"

& $Dotnet build $sln -c Release
if ($LASTEXITCODE) { throw "Build failed" }
if (-not $SkipTests) {
  & $Dotnet test --project (Join-Path $root "apps\windows\tests\SmartBeam.Tests") -c Release --no-build
  if ($LASTEXITCODE) { throw "Tests failed" }
}
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
& $Dotnet publish $app -c Release -r win-x64 --self-contained true -o $publish `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE) { throw "Publish failed" }
Get-ChildItem $publish | Format-Table Name, Length

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { Write-Warning "Inno Setup 6 not found; installer not built."; return }
& $iscc "/DPublishDir=$publish" (Join-Path $root "installer\SmartBeamPro.iss")
if ($LASTEXITCODE) { throw "Installer build failed" }
Get-ChildItem (Join-Path $root "artifacts") -Filter *.exe | Format-Table Name, Length
