# Builds a self-contained Linux ARM build for the Raspberry Pi (no .NET install needed on the Pi).
#   ./deploy/publish-pi.ps1                      -> 64-bit Raspberry Pi OS (recommended, Pi 3/4/5)
#   ./deploy/publish-pi.ps1 -Runtime linux-arm   -> 32-bit Raspberry Pi OS
# Optionally copy it straight to the Pi:
#   ./deploy/publish-pi.ps1 -Target pi@raspberrypi.local
param(
    [string]$Runtime = "linux-arm64",
    [string]$Target = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "publish/$Runtime"

dotnet publish (Join-Path $root "src/MyWatchlist/MyWatchlist.csproj") `
    -c Release -r $Runtime --self-contained true `
    -p:PublishTrimmed=false -p:DebugType=None `
    -o $out
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

Copy-Item (Join-Path $PSScriptRoot "mywatchlist.service") $out -Force
Copy-Item (Join-Path $PSScriptRoot "install.sh") $out -Force
Write-Host "Published to $out"

if ($Target) {
    Write-Host "Copying to ${Target}:~/mywatchlist-upload ..."
    ssh $Target "mkdir -p ~/mywatchlist-upload"
    scp -r "$out/*" "${Target}:~/mywatchlist-upload/"
    Write-Host "Done. On the Pi run:  sudo bash ~/mywatchlist-upload/install.sh  (first time see README)"
}
