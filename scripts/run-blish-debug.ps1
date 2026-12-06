# Run Blish HUD in debug mode so the "Reload Module" button is available in-game.
# Update $BlishExe to the actual path of Blish HUD.exe on this machine.
$BlishExe = "C:\Users\weesc\Blish.HUD\Blish HUD.exe"

if (-not (Test-Path $BlishExe)) {
    Write-Warning "Blish HUD.exe not found at: $BlishExe"
    Write-Warning "Edit scripts/run-blish-debug.ps1 and set `$BlishExe to the correct path."
    exit 1
}

Start-Process -FilePath $BlishExe -ArgumentList "--debug"
