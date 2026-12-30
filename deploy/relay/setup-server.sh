#!/usr/bin/env bash
# One-time server setup for the relay (run as a user with sudo). Safe to run again.
#  - a 'deploy' user in the docker group; the GitHub key can run only /usr/local/bin/relay-deploy
#  - /opt/familyfinance-relay owned by it
#  - nginx for sync.svara.bg -> 127.0.0.1:8090, and a certificate from certbot
# The public key is put in place of __PUBKEY__ by the command that sends this script; nothing secret is in here.
# First copy relay-deploy.sh to /usr/local/bin/relay-deploy (root:root, mode 755).
set -euo pipefail

DOMAIN="sync.svara.bg"
PORT=8090
PUBKEY='__PUBKEY__'
DEPLOY_SCRIPT=/usr/local/bin/relay-deploy
AUTHORIZED_KEYS=/home/deploy/.ssh/authorized_keys

case "$PUBKEY" in ssh-ed25519\ *) ;; *) echo "No public key was filled in." >&2; exit 1 ;; esac
[ -x "$DEPLOY_SCRIPT" ] || { echo "Install relay-deploy.sh as $DEPLOY_SCRIPT first." >&2; exit 1; }

if ss -ltn "( sport = :$PORT )" | grep -q ":$PORT" \
   && ! docker ps --format '{{.Image}} {{.Ports}}' | grep -q "familyfinance-relay.*:$PORT->"; then
  echo "Port $PORT is already in use - stopping so nothing else is disturbed." >&2
  exit 1
fi

id deploy >/dev/null 2>&1 || adduser --disabled-password --gecos "" deploy
usermod -aG docker deploy
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
touch "$AUTHORIZED_KEYS"
# Replace any earlier line with this key, so that it never stays without the limit.
KEY_BODY=$(awk '{ print $2 }' <<< "$PUBKEY")
OTHER_KEYS=$(grep -vF "$KEY_BODY" "$AUTHORIZED_KEYS" || true)
{
  [ -z "$OTHER_KEYS" ] || echo "$OTHER_KEYS"
  echo "command=\"$DEPLOY_SCRIPT\",restrict $PUBKEY"
} > "$AUTHORIZED_KEYS"
chown deploy:deploy "$AUTHORIZED_KEYS"
chmod 600 "$AUTHORIZED_KEYS"
install -d -o deploy -g deploy /opt/familyfinance-relay
echo "✓ deploy user and /opt/familyfinance-relay"

cat > /etc/nginx/sites-available/$DOMAIN <<NGINX
server {
    listen 80;
    server_name $DOMAIN;
    client_max_body_size 2m;

    location / {
        proxy_pass http://127.0.0.1:$PORT;
        proxy_set_header Host \$host;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
    }
}
NGINX
ln -sf /etc/nginx/sites-available/$DOMAIN /etc/nginx/sites-enabled/$DOMAIN
nginx -t
systemctl reload nginx
echo "✓ nginx for $DOMAIN"

SERVER_IP=$(curl -4 -s https://ifconfig.me || hostname -I | awk '{print $1}')
DOMAIN_IP=$(getent ahostsv4 "$DOMAIN" | awk 'NR==1 {print $1}')
if [ "$DOMAIN_IP" != "$SERVER_IP" ]; then
  echo "! $DOMAIN points to '${DOMAIN_IP:-nothing}', not to this server ($SERVER_IP). Fix the DNS record, then run this again for the certificate." >&2
  exit 2
fi

certbot --nginx -d "$DOMAIN" --non-interactive --redirect
echo "✓ HTTPS for $DOMAIN - done."
