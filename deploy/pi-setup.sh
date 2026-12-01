#!/usr/bin/env bash
# One-time setup of MyWatchlist on a Raspberry Pi (64-bit Raspberry Pi OS), building from this git checkout.
#
#   git clone <your-repo-url> ~/MyWatchlist
#   cd ~/MyWatchlist
#   sudo bash deploy/pi-setup.sh
#
# Afterwards, updates are just:  bash deploy/pi-update.sh
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
  echo "Please run with sudo:  sudo bash deploy/pi-setup.sh" >&2
  exit 1
fi
REPO="$(cd "$(dirname "$0")/.." && pwd)"
BUILD_USER="${SUDO_USER:-$(stat -c %U "$REPO")}"
DOTNET_DIR=/usr/share/dotnet

echo ">> System packages (ICU for .NET, rsync for deploying)"
apt-get update
apt-get install -y --no-install-recommends ca-certificates curl git libicu-dev rsync

echo ">> .NET 11 SDK (system-wide in $DOTNET_DIR; the server targets .NET 11)"
if ! "$DOTNET_DIR/dotnet" --list-sdks 2>/dev/null | grep -q '^11\.'; then
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 11.0 --install-dir "$DOTNET_DIR"
  rm -f /tmp/dotnet-install.sh
fi
ln -sf "$DOTNET_DIR/dotnet" /usr/local/bin/dotnet
cat > /etc/profile.d/dotnet.sh <<EOF
export DOTNET_ROOT=$DOTNET_DIR
export DOTNET_CLI_TELEMETRY_OPTOUT=1
EOF
dotnet --list-sdks

echo ">> Service user and folders"
id mywatchlist &>/dev/null || useradd --system --no-create-home --shell /usr/sbin/nologin mywatchlist
mkdir -p /opt/mywatchlist /var/lib/mywatchlist/downloads
chown -R mywatchlist:mywatchlist /var/lib/mywatchlist

echo ">> Secrets file /etc/mywatchlist.env"
if [ ! -f /etc/mywatchlist.env ]; then
  cat > /etc/mywatchlist.env <<'EOF'
# TMDB "API Read Access Token"
Tmdb__ApiKey=PUT_YOUR_TMDB_READ_ACCESS_TOKEN_HERE
# Optional: protects the app sync API (enter the same token in the app's settings)
#SyncApi__Token=
EOF
  chmod 600 /etc/mywatchlist.env
  NEED_KEY=1
fi

echo ">> systemd service"
install -m 644 "$REPO/deploy/mywatchlist.service" /etc/systemd/system/mywatchlist.service
systemctl daemon-reload
systemctl enable mywatchlist

echo ">> First build + start (as $BUILD_USER)"
sudo -u "$BUILD_USER" bash "$REPO/deploy/pi-update.sh" --no-pull

if [ "${NEED_KEY:-0}" = 1 ]; then
  echo
  echo ">> Now put your TMDB token into /etc/mywatchlist.env:"
  echo "     sudo nano /etc/mywatchlist.env && sudo systemctl restart mywatchlist"
fi
