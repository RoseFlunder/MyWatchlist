#!/usr/bin/env bash
# Update MyWatchlist on the Pi from git:  bash deploy/pi-update.sh   (run as your normal user, not root)
#
#   1. git pull            (skip with --no-pull)
#   2. build the server    (self-contained, so the running service doesn't depend on the SDK)
#   3. swap it in          (service stops only for the few seconds of copying)
#
# If the build fails, nothing is stopped and the old version keeps running.
set -euo pipefail

REPO="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$REPO/publish/pi-build"
export DOTNET_ROOT=/usr/share/dotnet
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export PATH="$DOTNET_ROOT:$PATH"

if [ "$(id -u)" -eq 0 ]; then
  echo "Run this as your normal user (it uses sudo only for installing):  bash deploy/pi-update.sh" >&2
  exit 1
fi

cd "$REPO"
if [ "${1:-}" != "--no-pull" ]; then
  echo ">> git pull"
  git pull --ff-only
fi
echo ">> Version: $(git log -1 --format='%h %s (%cr)')"

echo ">> Building the server (takes 1–2 minutes on a Pi 4)"
rm -rf "$OUT"
dotnet publish src/MyWatchlist/MyWatchlist.csproj -c Release -r linux-arm64 --self-contained true \
  -p:DebugType=None -o "$OUT" -nologo -v quiet

echo ">> Installing to /opt/mywatchlist"
# Pick up changes to the service definition, too.
if ! cmp -s deploy/mywatchlist.service /etc/systemd/system/mywatchlist.service; then
  sudo install -m 644 deploy/mywatchlist.service /etc/systemd/system/mywatchlist.service
  sudo systemctl daemon-reload
fi
sudo systemctl stop mywatchlist || true
sudo rsync -a --delete "$OUT/" /opt/mywatchlist/
sudo chmod +x /opt/mywatchlist/MyWatchlist
# Don't let `set -e` end the script here: on failure we want to show the log below.
sudo systemctl start mywatchlist || true

sleep 3
if systemctl is-active --quiet mywatchlist; then
  IP="$(hostname -I | awk '{print $1}')"
  echo ">> Running. Open http://$(hostname).local:5000  (or http://$IP:5000)"
else
  echo ">> Service failed to start – last log lines:" >&2
  sudo journalctl -u mywatchlist -n 60 --no-pager >&2
  exit 1
fi
