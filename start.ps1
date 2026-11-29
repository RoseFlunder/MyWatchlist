# Starts MyWatchlist locally on Windows for testing.
#   .\start.ps1                     -> run (asks for the TMDB token once if none is stored)
#   .\start.ps1 -ApiKey "eyJ..."    -> store/replace the TMDB token (user-secrets) and run
#   .\start.ps1 -Port 8443          -> other HTTPS port (plain HTTP runs on Port-1, localhost only)
#   .\start.ps1 -Lan                -> also reachable from your phone in the same Wi-Fi
# HTTPS uses an auto-generated self-signed certificate: the browser shows a warning once, accept it.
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

$httpPort = $Port - 1
$httpsHost = if ($Lan) { "0.0.0.0" } else { "localhost" }
$bind = "https://${httpsHost}:$Port;http://localhost:$httpPort"
$url = "https://localhost:$Port"
if ($Lan) {
    $ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.PrefixOrigin -in 'Dhcp', 'Manual' -and $_.IPAddress -notlike '169.*' } | Select-Object -First 1).IPAddress
    Write-Host "On your phone open: https://${ip}:$Port  (accept the certificate warning once)" -ForegroundColor Cyan
}

# Open the browser once the HTTPS port accepts connections.
if (-not $NoBrowser) {
    Start-Job -ScriptBlock {
        param($u, $p)
        for ($i = 0; $i -lt 90; $i++) {
            try { $c = New-Object Net.Sockets.TcpClient; $c.Connect('localhost', $p); $c.Close(); Start-Process $u; break } catch { Start-Sleep 1 }
        }
    } -ArgumentList $url, $Port | Out-Null
}

Write-Host "Starting MyWatchlist on $url  (Ctrl+C to stop)" -ForegroundColor Green
$env:ASPNETCORE_ENVIRONMENT = "Development"   # needed so user-secrets are loaded
dotnet run --project $project --no-launch-profile --urls $bind
