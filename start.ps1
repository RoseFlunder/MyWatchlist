# Starts MyWatchlist locally on Windows for testing.
#   .\start.ps1                     -> run (asks for the TMDB token once if none is stored)
#   .\start.ps1 -ApiKey "eyJ..."    -> store/replace the TMDB token (user-secrets) and run
#   .\start.ps1 -Lan                -> also reachable from your phone in the same Wi-Fi
#   .\start.ps1 -NoHttps            -> plain HTTP only
#   .\start.ps1 -HttpPort 8080 -HttpsPort 8443
# HTTP (default 5110) works without warnings. HTTPS (default 5111) uses an auto-generated
# self-signed certificate: the browser warns once per device, accept it.
param(
    [string]$ApiKey = "",
    [int]$HttpPort = 5110,
    [int]$HttpsPort = 5111,
    [switch]$Lan,
    [switch]$NoHttps,
    [switch]$NoBrowser
)
$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "src\MyWatchlist\MyWatchlist.csproj"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK not found. Install .NET 11 SDK from https://dot.net"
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

$bindHost = if ($Lan) { "0.0.0.0" } else { "localhost" }
$bind = "http://${bindHost}:$HttpPort"
if ($NoHttps) { $env:Https__Enabled = "false" } else { $bind += ";https://${bindHost}:$HttpsPort" }
$url = "http://localhost:$HttpPort"

if ($Lan) {
    $ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.PrefixOrigin -in 'Dhcp', 'Manual' -and $_.IPAddress -notlike '169.*' } | Select-Object -First 1).IPAddress
    Write-Host "On your phone open:" -ForegroundColor Cyan
    Write-Host "  http://${ip}:$HttpPort   (unencrypted, no warning)" -ForegroundColor Cyan
    if (-not $NoHttps) { Write-Host "  https://${ip}:$HttpsPort  (encrypted, accept the certificate warning once)" -ForegroundColor Cyan }
}

# Open the browser once the HTTP port accepts connections.
if (-not $NoBrowser) {
    Start-Job -ScriptBlock {
        param($u, $p)
        for ($i = 0; $i -lt 90; $i++) {
            try { $c = New-Object Net.Sockets.TcpClient; $c.Connect('localhost', $p); $c.Close(); Start-Process $u; break } catch { Start-Sleep 1 }
        }
    } -ArgumentList $url, $HttpPort | Out-Null
}

Write-Host "Starting MyWatchlist on $url  (Ctrl+C to stop)" -ForegroundColor Green
$env:ASPNETCORE_ENVIRONMENT = "Development"   # needed so user-secrets are loaded
dotnet run --project $project --no-launch-profile --urls $bind
