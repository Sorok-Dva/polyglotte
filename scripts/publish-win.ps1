# Windows package (run on Windows, PowerShell 5.1 or 7; also used by the release workflow):
#   dist/win-x64/Polyglotte.exe   single self-contained exe (.NET runtime and native libraries included, icon)
#   dist/Polyglotte-win-x64.zip   Polyglotte.exe + README.txt (FR/EN: VB-CABLE, first-run wizard)
# Version: <Version> in Directory.Build.props.
# Option: -Dotnet <path> (default: dotnet from the PATH).
param(
    [string]$Dotnet = "dotnet"
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$props = Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props')
if ($props -notmatch '<Version>([^<]+)</Version>') { throw "Version not found in Directory.Build.props" }
$version = $Matches[1].Trim()

$dist = Join-Path $root 'dist'
$out = Join-Path $dist 'win-x64'
$zip = Join-Path $dist 'Polyglotte-win-x64.zip'
if (Test-Path -LiteralPath $out) { Remove-Item -Recurse -Force -LiteralPath $out }
if (Test-Path -LiteralPath $zip) { Remove-Item -Force -LiteralPath $zip }
New-Item -ItemType Directory -Force -Path $out | Out-Null

Write-Host "== Publish win-x64 (Polyglotte $version)"
$project = Join-Path $root 'src/Polyglotte.App/Polyglotte.App.csproj'
& $Dotnet publish $project -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

$exe = Join-Path $out 'Polyglotte.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Polyglotte.exe is missing from $out" }

# README with the version filled in, CRLF line endings (Notepad), UTF-8 without BOM.
$readme = [IO.File]::ReadAllText((Join-Path $root 'packaging/windows/README.txt'), [Text.Encoding]::UTF8)
$readme = $readme.Replace('{VERSION}', $version) -replace "`r?`n", "`r`n"
[IO.File]::WriteAllText((Join-Path $out 'README.txt'), $readme, (New-Object Text.UTF8Encoding $false))

Write-Host "== Archive"
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
Get-ChildItem -LiteralPath $out | Format-Table Name, Length -AutoSize | Out-String | Write-Host
Write-Host ("Archive: {0} ({1} bytes)" -f $zip, (Get-Item -LiteralPath $zip).Length)
