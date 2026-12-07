$ErrorActionPreference = "Stop"

$ProjectName = "Gw2RotationHelper"
$ProjectDir = Split-Path -Parent $PSScriptRoot
$BuildDir = Join-Path $ProjectDir "bin\Release\net48"
$DistDir = Join-Path $ProjectDir "dist"
$BlishModulesDir = Join-Path $env:USERPROFILE "OneDrive\Documentos\Guild Wars 2\addons\blishhud\modules"

# A terminal opened before the SDK was installed does not have dotnet on PATH yet.
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    $DotnetDir = Join-Path $env:ProgramFiles "dotnet"
    if (Test-Path (Join-Path $DotnetDir "dotnet.exe")) { $env:Path += ";$DotnetDir" }
    else { throw "dotnet SDK not found. Install it with: winget install Microsoft.DotNet.SDK.8" }
}

Push-Location $ProjectDir
try {
    # 1. Logic tests (parser, queue, keybind reader), then the Release build
    dotnet run --project (Join-Path $ProjectDir "tests\Gw2RotationHelper.Tests.csproj")
    if ($LASTEXITCODE -ne 0) { throw "Tests failed" }

    dotnet build (Join-Path $ProjectDir "$ProjectName.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }

    # 2. Prepare packaging folder
    if (Test-Path $DistDir) { Remove-Item $DistDir -Recurse -Force }
    New-Item -ItemType Directory -Path $DistDir | Out-Null

    Copy-Item (Join-Path $BuildDir "$ProjectName.dll") -Destination $DistDir
    Copy-Item (Join-Path $ProjectDir "manifest.json") -Destination $DistDir
    $RefDir = Join-Path $ProjectDir "ref"
    if (Test-Path $RefDir) { Copy-Item $RefDir -Destination $DistDir -Recurse }

    # 3. Produce .bhm (a zip archive with a .bhm extension)
    $ZipPath = Join-Path $DistDir "$ProjectName.zip"
    $BhmPath = Join-Path $DistDir "$ProjectName.bhm"
    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    if (Test-Path $BhmPath) { Remove-Item $BhmPath -Force }
    Compress-Archive -Path (Join-Path $DistDir "*") -DestinationPath $ZipPath -Force
    Move-Item -Path $ZipPath -Destination $BhmPath -Force

    # 4. Deploy to the Blish HUD modules folder (OneDrive Documents on this machine)
    if (Test-Path $BlishModulesDir) {
        Copy-Item $BhmPath -Destination (Join-Path $BlishModulesDir "$ProjectName.bhm") -Force
        Write-Host "Deployed to: $(Join-Path $BlishModulesDir "$ProjectName.bhm")" -ForegroundColor Green
    } else {
        Write-Warning "Blish HUD modules folder not found: $BlishModulesDir"
        Write-Warning "The .bhm was still produced at: $BhmPath"
    }

    Write-Host "Build + package complete: $BhmPath" -ForegroundColor Cyan
}
finally {
    Pop-Location
}
