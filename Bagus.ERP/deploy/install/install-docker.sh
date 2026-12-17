#!/usr/bin/env bash
# Starts Bagus ERP with Docker Compose: web host, worker, PostgreSQL, Valkey and Caddy for HTTPS. Works on Linux, macOS and
# Windows (WSL or Git Bash) wherever Docker with the compose plugin runs. The images are built from the source of the release.
#
#   curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-docker.sh | bash -s -- --domain erp.example.com
#
# Run again to update to a newer release; the volumes with the database and files stay.
# Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
set -euo pipefail

REPO=DotNetVibeCoderz/Vibe_ERP
VERSION="" DIR="${BAGUS_DIR:-$HOME/bagus-erp}" DOMAIN=localhost COMPANY="My Company" DEMO=false SOURCE="" ADMIN_PASSWORD="" DOWN=false
usage() {
  cat <<EOF
Usage: bash install-docker.sh [options]
  --domain NAME        public name for HTTPS with Let's Encrypt (default localhost, with a local certificate)
  --company NAME       name of the first company
  --admin-password P   password of 'admin' (default: generated and shown once)
  --demo               fill the database with sample data
  --version V          release to install (default: the latest)
  --dir PATH           where the files and settings go (default ~/bagus-erp)
  --source PATH        use this source folder (the Bagus.ERP folder of a checkout) instead of downloading
  --down               stop the containers; the volumes stay
EOF
  exit "${1:-0}"
}
while [ $# -gt 0 ]; do
  case "$1" in
    --domain) DOMAIN="$2"; shift ;; --company) COMPANY="$2"; shift ;; --admin-password) ADMIN_PASSWORD="$2"; shift ;;
    --demo) DEMO=true ;; --version) VERSION="${2#v}"; shift ;; --dir) DIR="$2"; shift ;; --source) SOURCE="$2"; shift ;;
    --down) DOWN=true ;; -h|--help) usage ;; *) echo "Unknown option $1" >&2; usage 1 ;;
  esac
  shift
done
say() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }
random() { LC_ALL=C tr -dc 'A-Za-z0-9' </dev/urandom | head -c "$1" || true; }

command -v docker >/dev/null || die "Install Docker first: https://docs.docker.com/get-docker/"
docker compose version >/dev/null 2>&1 || die "The Docker compose plugin is missing: https://docs.docker.com/compose/install/"
mkdir -p "$DIR"
COMPOSE="$DIR/source/deploy/docker"
if $DOWN; then (cd "$COMPOSE" && docker compose down); exit 0; fi

if [ -n "$SOURCE" ]; then
  say "Using the source in $SOURCE"
  rm -rf "$DIR/source"; mkdir -p "$DIR/source"; (cd "$SOURCE" && tar cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=App_Data --exclude=artifacts --exclude=target .) | (cd "$DIR/source" && tar xf -)
else
  if [ -z "$VERSION" ]; then
    VERSION=$(curl -fsSL "https://api.github.com/repos/$REPO/releases/latest" | grep -o '"tag_name": *"bagus-erp-v[^"]*"' | sed 's/.*bagus-erp-v//; s/"//')
    [ -n "$VERSION" ] || die "Could not find the latest release. Give --version."
  fi
  say "Downloading the source of Bagus ERP $VERSION"
  WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
  curl -fsSL -o "$WORK/source.tar.gz" "https://github.com/$REPO/archive/refs/tags/bagus-erp-v$VERSION.tar.gz"
  tar xzf "$WORK/source.tar.gz" -C "$WORK"
  rm -rf "$DIR/source"; mv "$WORK"/Vibe_ERP-*/Bagus.ERP "$DIR/source"
fi
[ -f "$COMPOSE/compose.yaml" ] || die "The source has no deploy/docker/compose.yaml."

# Settings live outside the source, so an update keeps them.
SETTINGS="$DIR/.env"
FIRST=false
if [ ! -f "$SETTINGS" ]; then
  FIRST=true
  [ -n "$ADMIN_PASSWORD" ] || ADMIN_PASSWORD=$(random 16)
  umask 077
  cat > "$SETTINGS" <<EOF
SITE_ADDRESS=$DOMAIN
POSTGRES_PASSWORD=$(random 32)
ADMIN_PASSWORD=$ADMIN_PASSWORD
COMPANY_NAME=$COMPANY
DEMO=$DEMO
EOF
fi
cp "$SETTINGS" "$COMPOSE/.env"

say "Building and starting (the first build takes several minutes)"
(cd "$COMPOSE" && docker compose up -d --build)

ADDRESS=$(grep '^SITE_ADDRESS=' "$SETTINGS" | cut -d= -f2)
say "Waiting for https://$ADDRESS"
for _ in $(seq 150); do curl -skf "https://$ADDRESS/health/ready" >/dev/null 2>&1 && break; sleep 3; done
curl -skf "https://$ADDRESS/health/ready" >/dev/null || { (cd "$COMPOSE" && docker compose logs --tail 40 web) >&2; die "Bagus ERP did not start. The log is above."; }

echo
say "Bagus ERP is running at https://$ADDRESS"
if $FIRST; then
  if $DEMO; then echo "  Sign in: admin / Demo12345!"; else echo "  Sign in: admin / $ADMIN_PASSWORD  (change it after signing in)"; fi
fi
echo "  Settings: $SETTINGS    Logs: cd $COMPOSE && docker compose logs -f web"
