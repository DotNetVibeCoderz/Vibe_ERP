#!/usr/bin/env bash
# Installs or updates Bagus ERP on macOS as a launchd service that starts with the Mac.
#
#   curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-macos.sh | sudo bash -s -- --demo
#
# Run again to update: settings and data in /usr/local/var/bagus-erp stay.
# Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
set -euo pipefail

REPO=DotNetVibeCoderz/Vibe_ERP
VERSION="" PACKAGE="" DEMO=false WITH_POSTGRES=false PROVIDER="" CONNECTION="" PORT=5080 COMPANY="My Company" ADMIN_PASSWORD=""
PREFIX=/usr/local/bagus-erp DATA=/usr/local/var/bagus-erp LABEL=com.gravicode.bagus-erp PLIST=/Library/LaunchDaemons/com.gravicode.bagus-erp.plist
UNINSTALL=false PURGE=false

usage() {
  cat <<EOF
Usage: sudo bash install-macos.sh [options]
  --demo                 SQLite with sample data, to try it out
  --with-postgres        install PostgreSQL with Homebrew and use it
  --database P --connection C   an existing database: P is PostgreSql, SqlServer or MySql (also for MariaDB)
  --port N               port (default 5080)
  --company NAME         name of the first company
  --admin-password P     password of 'admin' on a new installation (default: generated and shown once)
  --version V            release to install (default: the latest)
  --package FILE         install from a downloaded bagus-erp-host-V.zip
  --uninstall [--purge]  remove the service; --purge also deletes data and settings
EOF
  exit "${1:-0}"
}
while [ $# -gt 0 ]; do
  case "$1" in
    --demo) DEMO=true ;; --with-postgres) WITH_POSTGRES=true ;;
    --database) PROVIDER="$2"; shift ;; --connection) CONNECTION="$2"; shift ;;
    --port) PORT="$2"; shift ;; --company) COMPANY="$2"; shift ;; --admin-password) ADMIN_PASSWORD="$2"; shift ;;
    --version) VERSION="${2#v}"; shift ;; --package) PACKAGE="$2"; shift ;;
    --uninstall) UNINSTALL=true ;; --purge) PURGE=true ;; -h|--help) usage ;;
    *) echo "Unknown option $1" >&2; usage 1 ;;
  esac
  shift
done

say() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }
# A finite source: reading /dev/urandom until head closes the pipe can run forever where SIGPIPE is ignored.
random() { openssl rand -base64 48 | LC_ALL=C tr -dc 'A-Za-z0-9' | cut -c1-"$1"; }
[ "$(id -u)" = 0 ] || die "Run as root, for example with sudo."
OWNER=${SUDO_USER:-}
[ -n "$OWNER" ] && [ "$OWNER" != root ] || die "Run with sudo from your own account: the service runs as that user."

if $UNINSTALL; then
  launchctl bootout system "$PLIST" 2>/dev/null || true
  rm -f "$PLIST"; rm -rf "$PREFIX" "$PREFIX.previous"
  if $PURGE; then rm -rf "$DATA"; say "Data and settings deleted"; else say "Data and settings kept in $DATA"; fi
  exit 0
fi

SETTINGS="$DATA/settings.env"
FIRST=true; [ -f "$SETTINGS" ] && FIRST=false
if $FIRST && ! $DEMO && ! $WITH_POSTGRES && [ -z "$CONNECTION" ]; then
  die "Choose a database: --demo, --with-postgres, or --database PostgreSql|SqlServer|MySql --connection '...'"
fi

WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
if [ -z "$PACKAGE" ]; then
  if [ -z "$VERSION" ]; then
    VERSION=$(curl -fsSL "https://api.github.com/repos/$REPO/releases/latest" | grep -o '"tag_name": *"bagus-erp-v[^"]*"' | sed 's/.*bagus-erp-v//; s/"//')
    [ -n "$VERSION" ] || die "Could not find the latest release. Give --version."
  fi
  NAME="bagus-erp-host-$VERSION.zip"
  say "Downloading Bagus ERP $VERSION"
  curl -fSL --progress-bar -o "$WORK/$NAME" "https://github.com/$REPO/releases/download/bagus-erp-v$VERSION/$NAME"
  WANTED=$(curl -fsSL "https://api.github.com/repos/$REPO/releases/tags/bagus-erp-v$VERSION" | tr -d '\n' \
    | grep -o "\"name\": *\"$NAME\"[^{}]*{[^{}]*}[^{}]*\"digest\": *\"sha256:[0-9a-f]*\"" | grep -o 'sha256:[0-9a-f]*' | cut -d: -f2 || true)
  if [ -n "$WANTED" ]; then
    [ "$(shasum -a 256 "$WORK/$NAME" | cut -d' ' -f1)" = "$WANTED" ] || die "The download does not match the checksum of the release."
    say "Checksum matches"
  else echo "Warning: the release gives no checksum; the file was not verified." >&2; fi
  PACKAGE="$WORK/$NAME"
fi
[ -f "$PACKAGE" ] || die "$PACKAGE does not exist."

DOTNET=/usr/local/share/dotnet/dotnet
if ! [ -x "$DOTNET" ] || ! "$DOTNET" --list-runtimes 2>/dev/null | grep -q '^Microsoft.AspNetCore.App 10\.'; then
  say "Installing the ASP.NET Core 10 runtime"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$WORK/dotnet-install.sh"
  bash "$WORK/dotnet-install.sh" --channel 10.0 --runtime aspnetcore --install-dir /usr/local/share/dotnet >/dev/null
fi

if $WITH_POSTGRES && $FIRST; then
  say "Installing PostgreSQL with Homebrew"
  BREW=$(sudo -u "$OWNER" -i command -v brew || true)
  [ -n "$BREW" ] || die "Install Homebrew (https://brew.sh) first, or use --database and --connection."
  sudo -u "$OWNER" -i "$BREW" install postgresql@17 >/dev/null
  sudo -u "$OWNER" -i "$BREW" services start postgresql@17 >/dev/null
  PG=$(sudo -u "$OWNER" -i "$BREW" --prefix postgresql@17)/bin
  for _ in $(seq 30); do sudo -u "$OWNER" "$PG/pg_isready" -q -h 127.0.0.1 && break; sleep 1; done
  DB_PASSWORD=$(random 32)
  sudo -u "$OWNER" "$PG/psql" -h 127.0.0.1 -d postgres -v ON_ERROR_STOP=1 -q <<SQL
DO \$\$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'bagus') THEN CREATE ROLE bagus LOGIN PASSWORD '$DB_PASSWORD';
  ELSE ALTER ROLE bagus PASSWORD '$DB_PASSWORD'; END IF;
END \$\$;
SELECT 'CREATE DATABASE bagus OWNER bagus' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'bagus')\gexec
SQL
  PROVIDER=PostgreSql; CONNECTION="Host=127.0.0.1;Database=bagus;Username=bagus;Password=$DB_PASSWORD"
fi

say "Installing into $PREFIX"
launchctl bootout system "$PLIST" 2>/dev/null || true
rm -rf "$PREFIX.previous"; [ -d "$PREFIX" ] && mv "$PREFIX" "$PREFIX.previous"
mkdir -p "$PREFIX" && ditto -x -k "$PACKAGE" "$PREFIX" && mkdir -p "$PREFIX/App_Data"
[ -f "$PREFIX/BagusErp.Web.dll" ] || die "The package has no BagusErp.Web.dll."
mkdir -p "$DATA"/{keys,files,plugins,logs}
chown -R "$OWNER" "$DATA" "$PREFIX/App_Data"; chmod 700 "$DATA"

if $FIRST; then
  [ -n "$ADMIN_PASSWORD" ] || ADMIN_PASSWORD=$(random 16)
  if $DEMO; then PROVIDER=Sqlite; CONNECTION="Data Source=$DATA/bagus.db"; fi
  umask 077
  cat > "$SETTINGS" <<EOF
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:$PORT
App__BaseUrl=http://localhost:$PORT
Database__Provider=$PROVIDER
ConnectionStrings__Default=$CONNECTION
DataProtection__Path=$DATA/keys
Storage__Path=$DATA/files
Plugins__Path=$DATA/plugins
Setup__CompanyName=$COMPANY
Setup__AdminPassword=$ADMIN_PASSWORD
Demo__Enabled=$DEMO
EOF
  chown "$OWNER" "$SETTINGS"
fi

# launchd has no environment file, so the settings are written into the plist; edit settings.env and run this again to change them.
{
  cat <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>$LABEL</string>
  <key>UserName</key><string>$OWNER</string>
  <key>WorkingDirectory</key><string>$PREFIX</string>
  <key>ProgramArguments</key><array><string>$DOTNET</string><string>$PREFIX/BagusErp.Web.dll</string></array>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><true/>
  <key>StandardOutPath</key><string>$DATA/logs/bagus-erp.log</string>
  <key>StandardErrorPath</key><string>$DATA/logs/bagus-erp.log</string>
  <key>EnvironmentVariables</key><dict>
EOF
  while IFS='=' read -r key value; do
    case "$key" in ''|\#*) continue ;; esac
    value=${value//&/&amp;}; value=${value//</&lt;}; value=${value//>/&gt;}
    printf '    <key>%s</key><string>%s</string>\n' "$key" "$value"
  done < "$SETTINGS"
  printf '  </dict>\n</dict></plist>\n'
} > "$PLIST"
chmod 600 "$PLIST"; chown root:wheel "$PLIST"
launchctl bootstrap system "$PLIST"

say "Starting (the first start prepares the database, which can take a minute)"
for _ in $(seq 150); do curl -sf "http://127.0.0.1:$PORT/health/ready" >/dev/null && break; sleep 2; done
curl -sf "http://127.0.0.1:$PORT/health/ready" >/dev/null || { tail -n 40 "$DATA/logs/bagus-erp.log" >&2; die "Bagus ERP did not start. The log is above."; }

echo
say "Bagus ERP is running at http://localhost:$PORT"
if $FIRST; then
  if $DEMO; then echo "  Sign in: admin / Demo12345!"; else echo "  Sign in: admin / $ADMIN_PASSWORD  (change it after signing in)"; fi
fi
echo "  Settings: $SETTINGS (run this script again after a change)    Log: $DATA/logs/bagus-erp.log"
