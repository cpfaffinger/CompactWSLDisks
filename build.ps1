<#
.SYNOPSIS
    Baut CompactWSLDisks (Release), fuehrt die Tests aus und legt die fertige EXE in dist\ ab.
.PARAMETER SkipTests
    Tests ueberspringen.
.PARAMETER Version
    Versionsnummer (z. B. 1.2.3) fuer alle Assemblies. Ohne Angabe gilt der Wert aus
    Directory.Build.props.
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [string]$Version
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$sln = Join-Path $root "CompactWSLDisks.sln"
$dist = Join-Path $root "dist"

$buildArgs = @($sln, "-c", "Release", "-nologo")
if ($Version) {
    $buildArgs += "-p:Version=$Version"
    Write-Host "==> Version $Version" -ForegroundColor Cyan
}

Write-Host "==> Build (Release)" -ForegroundColor Cyan
dotnet build @buildArgs
if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen." }

if (-not $SkipTests) {
    Write-Host "==> Tests" -ForegroundColor Cyan
    dotnet test $sln -c Release -nologo --no-build
    if ($LASTEXITCODE -ne 0) { throw "Tests fehlgeschlagen." }
}

Write-Host "==> dist\ befuellen" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $dist | Out-Null
foreach ($proj in "CompactWSLDisks", "CompactWSLDisks.UI") {
    $bin = Join-Path $root "src\$proj\bin\Release\net48"
    Copy-Item (Join-Path $bin "$proj.exe") $dist -Force
    Copy-Item (Join-Path $bin "$proj.exe.config") $dist -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $bin "$proj.pdb") $dist -Force -ErrorAction SilentlyContinue
}
$coreBin = Join-Path $root "src\CompactWSLDisks.Core\bin\Release\net48"
Copy-Item (Join-Path $coreBin "CompactWSLDisks.Core.dll") $dist -Force
Copy-Item (Join-Path $coreBin "CompactWSLDisks.Core.pdb") $dist -Force -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root "README.md") $dist -Force

Write-Host "Fertig: $dist (CompactWSLDisks.exe = Konsole, CompactWSLDisks.UI.exe = WPF)" -ForegroundColor Green
