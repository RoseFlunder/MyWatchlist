#!/usr/bin/env bash
# Run on the Raspberry Pi from the uploaded publish folder:  sudo bash ./install.sh
set -euo pipefail
SRC="$(cd "$(dirname "$0")" && pwd)"

id mywatchlist &>/dev/null || useradd --system --no-create-home --shell /usr/sbin/nologin mywatchlist
mkdir -p /opt/mywatchlist /var/lib/mywatchlist
chown mywatchlist:mywatchlist /var/lib/mywatchlist

systemctl stop mywatchlist 2>/dev/null || true
cp -r "$SRC"/. /opt/mywatchlist/
chmod +x /opt/mywatchlist/MyWatchlist
cp /opt/mywatchlist/mywatchlist.service /etc/systemd/system/mywatchlist.service

if [ ! -f /etc/mywatchlist.env ]; then
  echo "Tmdb__ApiKey=PUT_YOUR_TMDB_READ_ACCESS_TOKEN_HERE" > /etc/mywatchlist.env
  chmod 600 /etc/mywatchlist.env
  echo ">> Edit /etc/mywatchlist.env and set your TMDB token, then: sudo systemctl restart mywatchlist"
fi

systemctl daemon-reload
systemctl enable --now mywatchlist
systemctl --no-pager status mywatchlist | head -n 5
IP="$(hostname -I | awk '{print $1}')"
echo ">> Open http://$IP:5000 on your phone (or https://$IP:5001 encrypted – accept the certificate warning once)"
