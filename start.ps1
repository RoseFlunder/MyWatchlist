# Starts MyWatchlist locally on Windows for testing.
#   .\start.ps1                     -> run (asks for the TMDB token once if none is stored)
#   .\start.ps1 -ApiKey "eyJ..."    -> store/replace the TMDB token (user-secrets) and run
#   .\start.ps1 -Port 8080          -> other port
#   .\start.ps1 -Lan                -> also reachable from your phone in the same Wi-Fi
param(
    [string]$ApiKey = "",
    [int]$Port = 5111,
    [switch]$Lan,
    [switch]$NoBrowser
)
$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "src\MyWatchlist\MyWatchlist.csproj"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK not found. Install .NET 10 SDK from https://dot.net"
}

# TMDB token is kept in .NET user-secrets (outside the repo).
if (-not $ApiKey -and -not $env:Tmdb__ApiKey) {
    $stored = dotnet user-secrets list --project $project 2>$null | Select-String "Tmdb:ApiKey"
    if (-not $stored) {
        $ApiKey = Read-Host "TMDB API Read Access Token (leave empty to start without)"
    }
}
if ($ApiKey) {
    dotnet user-secrets set "Tmdb:ApiKey" $ApiKey --project $project | Out-Null
    Write-Host "TMDB token saved to user-secrets." -ForegroundColor Green
}

$bind = if ($Lan) { "http://0.0.0.0:$Port" } else { "http://localhost:$Port" }
$url = "http://localhost:$Port"
if ($Lan) {
    $ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.PrefixOrigin -in 'Dhcp', 'Manual' -and $_.IPAddress -notlike '169.*' } | Select-Object -First 1).IPAddress
    Write-Host "On your phone open: http://${ip}:$Port  (Windows firewall may ask to allow access)" -ForegroundColor Cyan
}

# Open the browser once the server answers.
if (-not $NoBrowser) {
    Start-Job -ScriptBlock {
        param($u)
        for ($i = 0; $i -lt 60; $i++) {
            try { Invoke-WebRequest $u -UseBasicParsing -TimeoutSec 2 | Out-Null; Start-Process $u; break } catch { Start-Sleep 1 }
        }
    } -ArgumentList $url | Out-Null
}

Write-Host "Starting MyWatchlist on $url  (Ctrl+C to stop)" -ForegroundColor Green
$env:ASPNETCORE_ENVIRONMENT = "Development"   # needed so user-secrets are loaded
dotnet run --project $project --no-launch-profile --urls $bind
