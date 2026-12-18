#!/usr/bin/env bash
# Installs or updates Bagus ERP as a systemd service on Linux (Ubuntu, Debian, Fedora, RHEL, Rocky, Alma, openSUSE).
#
#   curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-linux.sh | sudo bash -s -- --demo
#   sudo bash install-linux.sh --with-postgres --domain erp.example.com --company "PT Contoh"
#
# Run again to update: the settings in /etc/bagus-erp.env and the data in /var/lib/bagus-erp stay.
# Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
set -euo pipefail

REPO=DotNetVibeCoderz/Vibe_ERP
VERSION="" PACKAGE="" DEMO=false WITH_POSTGRES=false PROVIDER="" CONNECTION="" DOMAIN="" PORT=5080
COMPANY="My Company" ADMIN_PASSWORD="" PREFIX=/opt/bagus-erp DATA=/var/lib/bagus-erp ENV_FILE=/etc/bagus-erp.env UNINSTALL=false PURGE=false

usage() {
  cat <<EOF
Usage: sudo bash install-linux.sh [options]
  --demo                 SQLite with sample data, to try it out
  --with-postgres        install PostgreSQL on this server and use it
  --database P --connection C
                         use an existing database: P is PostgreSql, SqlServer or MySql (also for MariaDB), C its connection string
  --domain NAME          public name; Caddy is installed and serves HTTPS with Let's Encrypt
  --port N               port of the app on this server (default 5080)
  --company NAME         name of the first company
  --admin-password P     password of 'admin' on a new installation (default: generated and shown once)
  --version V            release to install (default: the latest)
  --package FILE         install from a downloaded bagus-erp-host-V.zip
  --uninstall [--purge]  remove the service; --purge also deletes the data and settings
EOF
  exit "${1:-0}"
}

while [ $# -gt 0 ]; do
  case "$1" in
    --demo) DEMO=true ;;
    --with-postgres) WITH_POSTGRES=true ;;
    --database) PROVIDER="$2"; shift ;;
    --connection) CONNECTION="$2"; shift ;;
    --domain) DOMAIN="$2"; shift ;;
    --port) PORT="$2"; shift ;;
    --company) COMPANY="$2"; shift ;;
    --admin-password) ADMIN_PASSWORD="$2"; shift ;;
    --version) VERSION="${2#v}"; shift ;;
    --package) PACKAGE="$2"; shift ;;
    --uninstall) UNINSTALL=true ;;
    --purge) PURGE=true ;;
    -h|--help) usage ;;
    *) echo "Unknown option $1" >&2; usage 1 ;;
  esac
  shift
done

say() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }
random() { tr -dc 'A-Za-z0-9' </dev/urandom | head -c "$1" || true; }
[ "$(id -u)" = 0 ] || die "Run as root, for example with sudo."
command -v systemctl >/dev/null || die "This script needs systemd."

if command -v apt-get >/dev/null; then PM=apt; elif command -v dnf >/dev/null; then PM=dnf; elif command -v yum >/dev/null; then PM=yum; elif command -v zypper >/dev/null; then PM=zypper; else PM=""; fi
install_packages() {
  case "$PM" in
    apt) DEBIAN_FRONTEND=noninteractive apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq "$@" ;;
    dnf|yum) "$PM" install -y -q "$@" ;;
    zypper) zypper --non-interactive install "$@" ;;
    *) die "Install $* yourself, then run this again." ;;
  esac
}

if $UNINSTALL; then
  say "Removing the service"
  systemctl disable --now bagus-erp 2>/dev/null || true
  rm -f /etc/systemd/system/bagus-erp.service /etc/caddy/Caddyfile.d/bagus-erp.caddy
  systemctl daemon-reload
  rm -rf "$PREFIX" "$PREFIX.previous"
  if $PURGE; then rm -rf "$DATA" "$ENV_FILE"; userdel bagus-erp 2>/dev/null || true; say "Data and settings deleted"; else say "Data kept in $DATA and settings in $ENV_FILE"; fi
  exit 0
fi

FIRST=true; [ -f "$ENV_FILE" ] && FIRST=false
if $FIRST && ! $DEMO && ! $WITH_POSTGRES && [ -z "$CONNECTION" ]; then
  die "Choose a database: --demo, --with-postgres, or --database PostgreSql|SqlServer|MySql --connection '...'"
fi

for tool in curl unzip; do command -v "$tool" >/dev/null || install_packages "$tool"; done

# The package
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
if [ -z "$PACKAGE" ]; then
  if [ -z "$VERSION" ]; then
    VERSION=$(curl -fsSL "https://api.github.com/repos/$REPO/releases/latest" | grep -o '"tag_name": *"bagus-erp-v[^"]*"' | sed 's/.*bagus-erp-v//; s/"//')
    [ -n "$VERSION" ] || die "Could not find the latest release. Give --version."
  fi
  NAME="bagus-erp-host-$VERSION.zip"
  say "Downloading Bagus ERP $VERSION"
  curl -fSL --progress-bar -o "$WORK/$NAME" "https://github.com/$REPO/releases/download/bagus-erp-v$VERSION/$NAME"
  # GitHub records a SHA-256 for each release file; the download must match it.
  WANTED=$(curl -fsSL "https://api.github.com/repos/$REPO/releases/tags/bagus-erp-v$VERSION" | tr -d '\n' \
    | grep -o "\"name\": *\"$NAME\"[^{}]*{[^{}]*}[^{}]*\"digest\": *\"sha256:[0-9a-f]*\"" | grep -o 'sha256:[0-9a-f]*' | cut -d: -f2 || true)
  if [ -n "$WANTED" ]; then
    [ "$(sha256sum "$WORK/$NAME" | cut -d' ' -f1)" = "$WANTED" ] || die "The download does not match the checksum of the release."
    say "Checksum matches"
  else
    echo "Warning: the release gives no checksum; the file was not verified." >&2
  fi
  PACKAGE="$WORK/$NAME"
fi
[ -f "$PACKAGE" ] || die "$PACKAGE does not exist."

# .NET runtime
if ! command -v dotnet >/dev/null || ! dotnet --list-runtimes 2>/dev/null | grep -q '^Microsoft.AspNetCore.App 10\.'; then
  say "Installing the ASP.NET Core 10 runtime"
  case "$PM" in apt) install_packages ca-certificates libicu-dev >/dev/null || true ;; dnf|yum) install_packages libicu >/dev/null || true ;; esac
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$WORK/dotnet-install.sh"
  bash "$WORK/dotnet-install.sh" --channel 10.0 --runtime aspnetcore --install-dir /usr/share/dotnet >/dev/null
  ln -sf /usr/share/dotnet/dotnet /usr/bin/dotnet
fi
DOTNET=$(command -v dotnet)

# PostgreSQL
if $WITH_POSTGRES && $FIRST; then
  say "Installing PostgreSQL"
  case "$PM" in
    apt) install_packages postgresql ;;
    dnf|yum) install_packages postgresql-server; [ -f /var/lib/pgsql/data/PG_VERSION ] || postgresql-setup --initdb ;;
    zypper) install_packages postgresql-server ;;
    *) die "Install PostgreSQL yourself and use --database PostgreSql --connection." ;;
  esac
  systemctl enable --now postgresql
  DB_PASSWORD=$(random 32)
  # Password sign-in on localhost; RHEL-like systems use ident there by default.
  HBA=$(su - postgres -c "psql -tAc 'SHOW hba_file'" | tr -d ' ')
  if ! grep -q 'bagus-erp' "$HBA"; then
    sed -i "1i host bagus bagus 127.0.0.1/32 scram-sha-256 # bagus-erp\nhost bagus bagus ::1/128 scram-sha-256 # bagus-erp" "$HBA"
    systemctl reload postgresql
  fi
  su - postgres -c "psql -v ON_ERROR_STOP=1 -q" <<SQL
DO \$\$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'bagus') THEN CREATE ROLE bagus LOGIN PASSWORD '$DB_PASSWORD';
  ELSE ALTER ROLE bagus PASSWORD '$DB_PASSWORD'; END IF;
END \$\$;
SELECT 'CREATE DATABASE bagus OWNER bagus' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'bagus')\gexec
SQL
  PROVIDER=PostgreSql
  CONNECTION="Host=127.0.0.1;Database=bagus;Username=bagus;Password=$DB_PASSWORD"
fi

# Files
say "Installing into $PREFIX"
id bagus-erp >/dev/null 2>&1 || useradd --system --home-dir "$DATA" --shell /usr/sbin/nologin bagus-erp
systemctl stop bagus-erp 2>/dev/null || true
rm -rf "$PREFIX.previous"; [ -d "$PREFIX" ] && mv "$PREFIX" "$PREFIX.previous"
mkdir -p "$PREFIX" && unzip -q "$PACKAGE" -d "$PREFIX" && mkdir -p "$PREFIX/App_Data"
[ -f "$PREFIX/BagusErp.Web.dll" ] || die "The package has no BagusErp.Web.dll."
mkdir -p "$DATA"/{keys,files,plugins}
chown -R root:root "$PREFIX"; chown -R bagus-erp:bagus-erp "$DATA"; chmod 750 "$DATA"

BASE_URL="http://localhost:$PORT"; [ -n "$DOMAIN" ] && BASE_URL="https://$DOMAIN"
if $FIRST; then
  [ -n "$ADMIN_PASSWORD" ] || ADMIN_PASSWORD=$(random 16)
  if $DEMO; then PROVIDER=Sqlite; CONNECTION="Data Source=$DATA/bagus.db"; fi
  umask 077
  cat > "$ENV_FILE" <<EOF
# Settings of Bagus ERP. Restart after a change: systemctl restart bagus-erp
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:$PORT
ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
App__BaseUrl=$BASE_URL
Database__Provider=$PROVIDER
ConnectionStrings__Default=$CONNECTION
DataProtection__Path=$DATA/keys
Storage__Path=$DATA/files
Plugins__Path=$DATA/plugins
Setup__CompanyName=$COMPANY
Setup__AdminPassword=$ADMIN_PASSWORD
Demo__Enabled=$DEMO
EOF
  chmod 600 "$ENV_FILE"
fi

cat > /etc/systemd/system/bagus-erp.service <<EOF
[Unit]
Description=Bagus ERP
After=network-online.target postgresql.service
Wants=network-online.target

[Service]
Type=notify
WorkingDirectory=$PREFIX
ExecStart=$DOTNET $PREFIX/BagusErp.Web.dll
EnvironmentFile=$ENV_FILE
User=bagus-erp
ReadWritePaths=$DATA
ProtectSystem=strict
ProtectHome=true
NoNewPrivileges=true
PrivateTmp=true
Restart=always
RestartSec=5
TimeoutStartSec=300

[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable --now bagus-erp >/dev/null

# HTTPS
if [ -n "$DOMAIN" ]; then
  say "Serving https://$DOMAIN with Caddy"
  command -v caddy >/dev/null || install_packages caddy || die "Install Caddy (https://caddyserver.com/docs/install), then run this again."
  mkdir -p /etc/caddy/Caddyfile.d
  printf '%s {\n\treverse_proxy 127.0.0.1:%s\n}\n' "$DOMAIN" "$PORT" > /etc/caddy/Caddyfile.d/bagus-erp.caddy
  grep -q 'import Caddyfile.d/\*' /etc/caddy/Caddyfile 2>/dev/null || echo 'import Caddyfile.d/*.caddy' >> /etc/caddy/Caddyfile
  systemctl enable --now caddy >/dev/null && systemctl reload caddy
fi

say "Starting (the first start prepares the database, which can take a minute)"
for _ in $(seq 150); do curl -sf "http://127.0.0.1:$PORT/health/ready" >/dev/null && break; sleep 2; done
if ! curl -sf "http://127.0.0.1:$PORT/health/ready" >/dev/null; then
  journalctl -u bagus-erp -n 40 --no-pager >&2
  die "Bagus ERP did not start. The log is above; settings are in $ENV_FILE."
fi

echo
say "Bagus ERP is running"
if [ -n "$DOMAIN" ]; then echo "  Open:      https://$DOMAIN"
else
  echo "  On this server: http://localhost:$PORT"
  echo "  From your computer: ssh -L $PORT:localhost:$PORT <this server>, then http://localhost:$PORT"
  echo "  For other people, run again with --domain <name> to serve HTTPS."
fi
if $FIRST; then
  if $DEMO; then echo "  Sign in:   admin / Demo12345! (and the other demo users)"; else echo "  Sign in:   admin / $ADMIN_PASSWORD  (change it after signing in)"; fi
fi
echo "  Settings:  $ENV_FILE    Data: $DATA    Log: journalctl -u bagus-erp -f"
