# Builds a signed Android App Bundle (.aab) for upload to the Google Play Console.
#
# Signing uses your existing upload key. By default the settings come from the key.properties of your
# Flutter journal app (storeFile, keyAlias, storePassword, keyPassword) – the same file Gradle reads.
# Passwords are only passed to the build via process environment variables, never printed or written anywhere.
#
#   ./deploy/publish-play.ps1
#   ./deploy/publish-play.ps1 -KeyProperties "C:\path\to\other\key.properties"
param(
    [string]$KeyProperties = "C:\_DEV\Flutter\journal_app\android\key.properties",
    # Play needs a higher version code for every upload: minutes since 2026-01-01 always increases.
    [int]$VersionCode = [int]([DateTime]::UtcNow - [DateTime]'2026-01-01').TotalMinutes,
    # Shown to users; the last part is the git commit count (each part must stay below 65536).
    [string]$VersionName = "1.0.$((git -C $PSScriptRoot rev-list --count HEAD).Trim())"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "publish/play"

if (-not (Test-Path $KeyProperties)) { throw "key.properties not found: $KeyProperties" }

# key.properties: simple "name=value" lines (Java properties as written by Flutter's setup).
$props = @{}
foreach ($line in Get-Content $KeyProperties) {
    if ($line -match '^\s*([^#=\s]+)\s*=\s*(.*?)\s*$') { $props[$Matches[1]] = $Matches[2] }
}
foreach ($k in 'storeFile', 'keyAlias', 'storePassword', 'keyPassword') {
    if (-not $props[$k]) { throw "key.properties has no '$k'" }
}

# storeFile is relative to the Gradle app module (android/app) in Flutter projects.
$keyStore = $props.storeFile
if (-not [IO.Path]::IsPathRooted($keyStore)) {
    $keyStore = Join-Path (Join-Path (Split-Path $KeyProperties -Parent) "app") $keyStore
}
if (-not (Test-Path $keyStore)) { throw "Keystore not found: $keyStore" }

# Remove bundles of earlier builds, so an old one (with an already used version code) can't be uploaded by mistake.
New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem $out -Filter "*.aab" | Remove-Item -Force
$started = Get-Date

# Hand the passwords to the build without putting them on the command line.
$env:MYWATCHLIST_STORE_PASS = $props.storePassword
$env:MYWATCHLIST_KEY_PASS = $props.keyPassword
try {
    dotnet publish (Join-Path $root "src/MyWatchlist.App/MyWatchlist.App.csproj") -f net11.0-android -c Release -o $out `
        -p:AndroidPackageFormat=aab `
        -p:AndroidKeyStore=true `
        -p:AndroidSigningKeyStore="$keyStore" `
        -p:AndroidSigningKeyAlias=$($props.keyAlias) `
        -p:AndroidSigningStorePass=env:MYWATCHLIST_STORE_PASS `
        -p:AndroidSigningKeyPass=env:MYWATCHLIST_KEY_PASS `
        -p:ApplicationVersion=$VersionCode `
        -p:ApplicationDisplayVersion=$VersionName
    if ($LASTEXITCODE -ne 0) { throw "publish failed" }
}
finally {
    Remove-Item Env:MYWATCHLIST_STORE_PASS, Env:MYWATCHLIST_KEY_PASS -ErrorAction SilentlyContinue
}

$aab = Get-ChildItem $out -Filter "*-Signed.aab" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $aab -or $aab.LastWriteTime -lt $started) { throw "No new signed .aab was produced in $out" }

# The build also leaves an unsigned bundle next to it, which Play rejects ("bundles must be signed").
# Keep only the signed one, so the wrong file can't be picked for upload.
Get-ChildItem $out -Filter "*.aab" | Where-Object { $_.Name -notlike "*-Signed.aab" } | Remove-Item -Force
Write-Host ""
Write-Host "Upload this file in the Play Console (version $VersionName, code $VersionCode):" -ForegroundColor Green
Write-Host "  $($aab.FullName)" -ForegroundColor Green
