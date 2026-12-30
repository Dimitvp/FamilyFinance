#!/usr/bin/env bash
# The only thing the GitHub Actions key for the relay may run on the server.
#
# The deploy user is in the docker group, which equals root on the host, so its key is tied to this script:
#   /usr/local/bin/relay-deploy     root:root, mode 755 (a copy of this file)
#   ~deploy/.ssh/authorized_keys    command="/usr/local/bin/relay-deploy",restrict ssh-ed25519 AAAA... relay-deploy
# docker-compose.prod.yml and .env are never taken from the caller, because a compose file can mount the whole host.
#
# Usage: relay-deploy ping | check <sha256 of docker-compose.prod.yml> | load < image.tar.gz | up
set -euo pipefail

APP_DIR=${RELAY_APP_DIR:-/opt/familyfinance-relay}
COMPOSE_FILE=docker-compose.prod.yml
IMAGE=familyfinance-relay:latest

fail() {
  echo "::error::$1"
  exit 1
}

check() {
  local expected=${1:-} actual

  actual=$(sha256sum < "$APP_DIR/$COMPOSE_FILE" | cut -d' ' -f1)
  [ "$expected" = "$actual" ] ||
    fail "Not deployed. $COMPOSE_FILE differs from the one on the server; copy it to $APP_DIR by hand first."

  grep -qE '^RELAY_DB_PASSWORD=.' "$APP_DIR/.env" ||
    fail "Not deployed. Add RELAY_DB_PASSWORD to $APP_DIR/.env on the server."
}

# An image archive can carry any tag, including those of the other sites on this server. Put such tags back.
load() {
  local before output ref previous foreign=()

  before=$(docker images --no-trunc --format '{{.Repository}}:{{.Tag}} {{.ID}}')
  output=$(gunzip | docker load)

  while read -r ref; do
    [ "$ref" = "$IMAGE" ] && continue
    foreign+=("$ref")
    previous=$(awk -v ref="$ref" '$1 == ref { print $2; exit }' <<< "$before")
    if [ -n "$previous" ]; then
      docker tag "$previous" "$ref"
    else
      docker rmi "$ref" > /dev/null
    fi
  done < <(sed -n 's/^Loaded image: //p' <<< "$output")

  [ ${#foreign[@]} -eq 0 ] || fail "Not deployed. The archive also holds other images: ${foreign[*]}"
}

up() {
  cd "$APP_DIR"
  docker compose -f "$COMPOSE_FILE" up -d --no-build
}

# With a forced command the caller's own command line arrives here instead of as arguments. It is only split, never evaluated.
if [ -n "${SSH_ORIGINAL_COMMAND:-}" ]; then
  read -r -a request <<< "$SSH_ORIGINAL_COMMAND"
  [ "${request[0]##*/}" = relay-deploy ] || fail "Not allowed."
  set -- "${request[@]:1}"
fi

case "${1:-}" in
  ping) ;;
  check) check "${2:-}" ;;
  load) load ;;
  up) up ;;
  *) fail "Not allowed." ;;
esac
