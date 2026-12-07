<#
.SYNOPSIS
    Runs the logic tests, builds the Release module and packages it as dist\Gw2RotationHelper.bhm.

.DESCRIPTION
    Machine-independent: unlike build-deploy.ps1 it does not copy anything into a Blish HUD folder.
    Used by the GitHub Actions release workflow, and handy for building a package locally.

.PARAMETER ExpectedVersion
    When given (for example "0.3.0" from the tag v0.3.0), the script fails if manifest.json has a
    different version. This stops a tag from shipping a package that still says an older version.

.PARAMETER SkipTests
    Skip the logic tests. Not recommended for a release.
#>
[CmdletBinding()]
param(
    [string]$ExpectedVersion = "",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

# A terminal opened before the SDK was installed does not have dotnet on PATH yet (CI already has it).
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $DotnetDir = Join-Path $env:ProgramFiles "dotnet"
    if (Test-Path (Join-Path $DotnetDir "dotnet.exe")) { $env:Path += ";$DotnetDir" }
    else { throw "dotnet SDK not found. Install it with: winget install Microsoft.DotNet.SDK.8" }
}

$ProjectName = "Gw2RotationHelper"
$ProjectDir = Split-Path -Parent $PSScriptRoot
$Csproj = Join-Path $ProjectDir "$ProjectName.csproj"
$TestsProj = Join-Path $ProjectDir "tests\Gw2RotationHelper.Tests.csproj"
$BuildDir = Join-Path $ProjectDir "bin\Release\net48"
$DistDir = Join-Path $ProjectDir "dist"
$StageDir = Join-Path $DistDir "stage"
$BhmPath = Join-Path $DistDir "$ProjectName.bhm"

Push-Location $ProjectDir
try {
    $manifest = Get-Content (Join-Path $ProjectDir "manifest.json") -Raw | ConvertFrom-Json
    if ($ExpectedVersion -and $manifest.version -ne $ExpectedVersion) {
        throw "manifest.json says version '$($manifest.version)' but the release is '$ExpectedVersion'. Update manifest.json before tagging."
    }

    if (-not $SkipTests) {
        Write-Host "==> Logic tests" -ForegroundColor Cyan
        dotnet run --project $TestsProj -c Release
        if ($LASTEXITCODE -ne 0) { throw "Logic tests failed." }
    }

    Write-Host "==> Build (Release)" -ForegroundColor Cyan
    dotnet build $Csproj -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE." }

    $dll = Join-Path $BuildDir "$ProjectName.dll"
    if (-not (Test-Path $dll)) { throw "Build output not found: $dll" }

    Write-Host "==> Package" -ForegroundColor Cyan
    if (Test-Path $DistDir) { Remove-Item $DistDir -Recurse -Force }
    New-Item -ItemType Directory -Path $StageDir | Out-Null

    # A .bhm is a zip with the module at its root: the dll, manifest.json and ref\ when there are assets.
    # Blish HUD itself is provided by the host and must not be shipped.
    Copy-Item $dll $StageDir
    Copy-Item (Join-Path $ProjectDir "manifest.json") $StageDir

    $refFiles = @()
    $refDir = Join-Path $ProjectDir "ref"
    if (Test-Path $refDir) { $refFiles = @(Get-ChildItem $refDir -File | Where-Object { $_.Name -ne ".gitkeep" }) }
    if ($refFiles.Count -gt 0) {
        $stageRef = Join-Path $StageDir "ref"
        New-Item -ItemType Directory -Path $stageRef | Out-Null
        $refFiles | Copy-Item -Destination $stageRef
    }

    $zipPath = Join-Path $DistDir "$ProjectName.zip"
    Compress-Archive -Path (Join-Path $StageDir "*") -DestinationPath $zipPath -Force
    Move-Item $zipPath $BhmPath -Force
    Remove-Item $StageDir -Recurse -Force

    Write-Host "==> Verify archive" -ForegroundColor Cyan
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($BhmPath)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName })
    }
    finally { $archive.Dispose() }

    foreach ($required in @("manifest.json", "$ProjectName.dll")) {
        if ($entries -notcontains $required) { throw "Package is missing '$required'. Entries: $($entries -join ', ')" }
    }

    $sizeKb = [math]::Round((Get-Item $BhmPath).Length / 1KB, 1)
    Write-Host "Package ready: $BhmPath ($sizeKb KB, version $($manifest.version))" -ForegroundColor Green
}
finally {
    Pop-Location
}
