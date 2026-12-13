$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$pubDir = Join-Path $root 'publish_winx64'
$outDir = Join-Path $root 'release_out'

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

Write-Host "1. Publishing ThermalBar single-file win-x64..."
dotnet publish (Join-Path $root 'ThermalBar.csproj') `
    -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $pubDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$version = '1.3.0'
$payloadExe = Join-Path $pubDir 'ThermalBar.exe'
$portableZip = Join-Path $outDir "ThermalBar-Portable-v$version-win-x64.zip"
if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
Compress-Archive -Path $payloadExe -DestinationPath $portableZip -CompressionLevel Optimal

Write-Host "2. Compiling native .NET 4.8 Universal Setup Wizard (ThermalBar-Setup-v$version-win-x64.exe)..."
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

$setupExe = Join-Path $outDir "ThermalBar-Setup-v$version-win-x64.exe"
$setupCs = Join-Path $PSScriptRoot 'SetupApp.cs'

& $csc /nologo /target:winexe /platform:x64 /optimize+ `
    /out:$setupExe `
    /resource:"$payloadExe,ThermalBar.exe" `
    /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    $setupCs
if ($LASTEXITCODE -ne 0) { throw "csc compilation failed" }

Get-Item $setupExe, $portableZip | Select-Object Name, Length | Format-Table -AutoSize
