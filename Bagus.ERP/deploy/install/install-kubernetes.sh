#!/usr/bin/env bash
# Installs or updates Bagus ERP on Kubernetes with the Helm chart. The images are built from the source of the release and pushed to
# your registry, because Bagus ERP does not publish images. The database is yours: give a PostgreSQL or SQL Server connection.
#
#   bash install-kubernetes.sh --registry ghcr.io/my-org --domain erp.example.com \
#     --connection "Host=db.internal;Database=bagus;Username=bagus;Password=..."
#
# Needs docker (with buildx), kubectl pointing at the cluster, and helm. Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
set -euo pipefail

REPO=DotNetVibeCoderz/Vibe_ERP
VERSION="" REGISTRY="" DOMAIN="" CONNECTION="" PROVIDER=PostgreSql NAMESPACE=bagus-erp RELEASE=bagus-erp COMPANY="My Company"
ADMIN_PASSWORD="" SOURCE="" STORAGE_CLASS="" REDIS="" SKIP_BUILD=false
usage() {
  cat <<EOF
Usage: bash install-kubernetes.sh --registry REGISTRY --domain NAME --connection C [options]
  --registry R         where the images are pushed, such as ghcr.io/my-org (you must be logged in)
  --domain NAME        host name of the ingress
  --connection C       connection string of the database
  --database P         PostgreSql (default) or SqlServer
  --redis HOST:PORT    Redis or Valkey shared by the web pods (recommended with more than one)
  --storage-class S    a storage class with ReadWriteMany for the shared data
  --namespace N        default bagus-erp
  --company NAME       name of the first company
  --admin-password P   password of 'admin' (default: generated and shown once)
  --version V          release (default: the latest)
  --source PATH        build from this source folder instead of downloading
  --skip-build         the images of this version are already in the registry
EOF
  exit "${1:-0}"
}
while [ $# -gt 0 ]; do
  case "$1" in
    --registry) REGISTRY="${2%/}"; shift ;; --domain) DOMAIN="$2"; shift ;; --connection) CONNECTION="$2"; shift ;;
    --database) PROVIDER="$2"; shift ;; --redis) REDIS="$2"; shift ;; --storage-class) STORAGE_CLASS="$2"; shift ;;
    --namespace) NAMESPACE="$2"; shift ;; --company) COMPANY="$2"; shift ;; --admin-password) ADMIN_PASSWORD="$2"; shift ;;
    --version) VERSION="${2#v}"; shift ;; --source) SOURCE="$2"; shift ;; --skip-build) SKIP_BUILD=true ;;
    -h|--help) usage ;; *) echo "Unknown option $1" >&2; usage 1 ;;
  esac
  shift
done
say() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }
random() { LC_ALL=C tr -dc 'A-Za-z0-9' </dev/urandom | head -c "$1" || true; }

for tool in kubectl helm; do command -v "$tool" >/dev/null || die "$tool is missing."; done
$SKIP_BUILD || command -v docker >/dev/null || die "docker is missing (or use --skip-build)."
[ -n "$REGISTRY" ] && [ -n "$DOMAIN" ] || usage 1
kubectl cluster-info >/dev/null || die "kubectl cannot reach a cluster."

WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
if [ -z "$SOURCE" ]; then
  if [ -z "$VERSION" ]; then
    VERSION=$(curl -fsSL "https://api.github.com/repos/$REPO/releases/latest" | grep -o '"tag_name": *"bagus-erp-v[^"]*"' | sed 's/.*bagus-erp-v//; s/"//')
    [ -n "$VERSION" ] || die "Could not find the latest release. Give --version."
  fi
  say "Downloading the source of Bagus ERP $VERSION"
  curl -fsSL -o "$WORK/source.tar.gz" "https://github.com/$REPO/archive/refs/tags/bagus-erp-v$VERSION.tar.gz"
  tar xzf "$WORK/source.tar.gz" -C "$WORK"
  SOURCE=$(echo "$WORK"/Vibe_ERP-*/Bagus.ERP)
fi
[ -n "$VERSION" ] || VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$SOURCE/Directory.Build.props")

if ! $SKIP_BUILD; then
  for target in web worker; do
    say "Building and pushing $REGISTRY/bagus-erp-$target:$VERSION"
    docker build -f "$SOURCE/deploy/docker/Dockerfile" --target "$target" -t "$REGISTRY/bagus-erp-$target:$VERSION" "$SOURCE"
    docker push "$REGISTRY/bagus-erp-$target:$VERSION"
  done
fi

kubectl get namespace "$NAMESPACE" >/dev/null 2>&1 || kubectl create namespace "$NAMESPACE" >/dev/null
FIRST=false
if ! kubectl -n "$NAMESPACE" get secret bagus-erp >/dev/null 2>&1; then
  [ -n "$CONNECTION" ] || die "Give --connection for a new installation."
  FIRST=true
  [ -n "$ADMIN_PASSWORD" ] || ADMIN_PASSWORD=$(random 16)
  say "Creating the secret with the connection and the first password"
  kubectl -n "$NAMESPACE" create secret generic bagus-erp \
    --from-literal=ConnectionStrings__Default="$CONNECTION" --from-literal=Setup__AdminPassword="$ADMIN_PASSWORD" \
    --from-literal=Setup__CompanyName="$COMPANY" >/dev/null
fi

say "Installing the Helm chart"
ARGS=(--namespace "$NAMESPACE" --set "image.web=$REGISTRY/bagus-erp-web" --set "image.worker=$REGISTRY/bagus-erp-worker" --set "image.tag=$VERSION"
      --set "ingress.host=$DOMAIN" --set "env.Database__Provider=$PROVIDER" --set "env.App__BaseUrl=https://$DOMAIN")
[ -n "$REDIS" ] && ARGS+=(--set "env.Cache__Redis=$REDIS")
[ -n "$STORAGE_CLASS" ] && ARGS+=(--set "data.storageClassName=$STORAGE_CLASS")
helm upgrade --install "$RELEASE" "$SOURCE/deploy/helm/bagus-erp" "${ARGS[@]}" --wait --timeout 15m

echo
say "Bagus ERP is installed at https://$DOMAIN"
$FIRST && echo "  Sign in: admin / $ADMIN_PASSWORD  (change it after signing in)"
echo "  The ingress expects the TLS secret bagus-erp-tls (for example from cert-manager). Pods: kubectl -n $NAMESPACE get pods"
