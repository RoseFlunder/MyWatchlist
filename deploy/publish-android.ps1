# Builds the Android app (.apk) and makes it downloadable from the server's Status page.
#   ./deploy/publish-android.ps1                              -> build + copy to the local (Windows) server
#   ./deploy/publish-android.ps1 -Target pi@raspi.local -> also copy to the Raspberry Pi server
# The APK is signed with the .NET Android debug key – fine for installing it yourself (sideloading).
param(
    [string]$Target = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "publish/android"

dotnet publish (Join-Path $root "src/MyWatchlist.App/MyWatchlist.App.csproj") -f net11.0-android -c Release -o $out
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

$apk = Join-Path $out "MyWatchlist.apk"
$signed = Get-ChildItem $out -Filter "*-Signed.apk" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Copy-Item $signed.FullName $apk -Force
Write-Host "APK: $apk"

# Local server (start.ps1): downloads folder next to the database.
$localDownloads = Join-Path $root "src/MyWatchlist/App_Data/downloads"
New-Item -ItemType Directory -Force $localDownloads | Out-Null
Copy-Item $apk $localDownloads -Force
Write-Host "Copied to the local server -> Status page shows 'Install the Android app'."

if ($Target) {
    Write-Host "Copying to ${Target} ..."
    scp $apk "${Target}:~/MyWatchlist.apk"
    ssh -t $Target "sudo install -D -o mywatchlist -g mywatchlist -m 644 ~/MyWatchlist.apk /var/lib/mywatchlist/downloads/MyWatchlist.apk && rm ~/MyWatchlist.apk"
    Write-Host "Done. The Pi's Status page now offers the APK."
}
