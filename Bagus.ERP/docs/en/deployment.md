# Deployment

| Size | Shape |
| --- | --- |
| Small | One server: web host with built-in worker, PostgreSQL, reverse proxy |
| Medium | Two or more web nodes, separate worker, separate database, Redis or Valkey |
| Large | Kubernetes with the Helm chart and a managed database |

What was tried: the published host runs in production mode on PostgreSQL, the separate worker delivers events, CI builds the Docker images and starts the compose file, and the Helm chart passes `helm lint` and renders. The systemd unit and a real cluster have not been run yet.

## Install scripts

`deploy/install` has one script per platform; they are also attached to each release. All of them install or update in one go, keep settings and data on an update, and print the password of `admin` on the first start.

| Script | Installs | Where things go |
| --- | --- | --- |
| `install-linux.sh` | systemd service `bagus-erp`, ASP.NET Core runtime, optionally PostgreSQL (`--with-postgres`) and Caddy with HTTPS (`--domain`) | `/opt/bagus-erp`, data `/var/lib/bagus-erp`, settings `/etc/bagus-erp.env` |
| `install-macos.sh` | launchd service `com.gravicode.bagus-erp` running as your user, optionally PostgreSQL from Homebrew | `/usr/local/bagus-erp`, data and `settings.env` in `/usr/local/var/bagus-erp` |
| `install-windows.ps1` | Windows service `BagusERP` as Local Service, ASP.NET Core runtime | `C:\Program Files\BagusERP`, data and `settings.json` in `C:\ProgramData\BagusERP` |
| `install-docker.sh` | the compose stack above, built from the source of the release | `~/bagus-erp`, settings in `~/bagus-erp/.env` |
| `install-kubernetes.sh` | images built and pushed to your registry, a secret, and the Helm chart | your cluster |

- Downloads are checked against the SHA-256 that GitHub records for each release file. `--package` (`-Package`) installs from a file you downloaded, `--version` a given release, `--uninstall` removes the service and `--purge` also the data.
- The service listens on `127.0.0.1`. Signing in from other computers needs HTTPS: on Linux `--domain` sets up Caddy; elsewhere put IIS, Caddy or Nginx in front.
- The scripts are run on clean Ubuntu, Windows and macOS machines in CI, and the Docker script starts the compose stack there. The Kubernetes script was not run against a cluster.

## Docker Compose

```bash
cd deploy/docker
cp .env.example .env      # set the passwords
docker compose up -d --build
```

This starts the web host, the worker, PostgreSQL, Valkey and Caddy, which serves HTTPS. With `SITE_ADDRESS=localhost` the browser warns about a local certificate. Use a public name that points to the server to get a real one.

## Linux service

```bash
dotnet publish src/Host/BagusErp.Web -c Release -o /opt/bagus-erp
sudo cp deploy/systemd/bagus-erp.service /etc/systemd/system/
sudo systemctl enable --now bagus-erp
```

Put Nginx, Caddy or Apache in front for HTTPS. It must forward WebSockets and the `X-Forwarded-For` and `X-Forwarded-Proto` headers.

## Windows and IIS

Install the .NET 10 Hosting Bundle, publish the web host, and point a site at the folder. Enable the WebSocket feature, set the application pool to *No Managed Code*, start mode *AlwaysRunning* and idle time-out `0`, so background work keeps running. Give the pool's account write access to `App_Data`.

## Development with Aspire

`dotnet run --project src/Host/BagusErp.AppHost` starts PostgreSQL and Redis in containers, the web host and the worker, with one dashboard for logs, traces and metrics. It needs Docker or Podman and is meant for development; `Demo=false` starts without sample data.

## Documentation site

`dotnet tool restore` and `dotnet docfx docs/docfx.json` build both languages of this documentation into `artifacts/docs-site`, with search.

## Kubernetes

```bash
kubectl create secret generic bagus-erp \
  --from-literal=ConnectionStrings__Default="Host=...;Database=bagus;Username=...;Password=..." \
  --from-literal=Setup__AdminPassword="..."
helm install erp deploy/helm/bagus-erp --set image.web=... --set image.worker=... --set ingress.host=erp.example.com
```

Build and push the images first; there are no public ones.

## More than one node

- **Sticky sessions.** A screen keeps a live connection to one node. The load balancer must send a browser to the same node.
- **Shared folders.** `DataProtection:Path` must be the same folder on every node, and so must `Storage:Path` when files are on disk.
- **Worker.** Set `Workers:Enabled=false` on the web nodes and run `BagusErp.Worker`. Running several is safe: each event is claimed by one of them.
- **Live updates.** Every web node follows the event table, so no SignalR backplane is needed.
- **Cache.** Use `Fusion` with Redis.

## Health and monitoring

| Address | Meaning |
| --- | --- |
| `/health/live` | The process answers |
| `/health/ready` | The database answers |

Logs go to standard output. Set `OTEL_EXPORTER_OTLP_ENDPOINT` for traces and metrics. Watch the number of events with status `DeadLetter` in the `outbox` table.

## Backup and restore

Back up three things together: the database, the file storage, and the `DataProtection:Path` folder (without it everyone has to sign in again and set up two-step sign-in again). [Bagus Toolbox](toolbox.md) does all three in one checked, optionally encrypted file (`bagus backup`), and moves a whole installation to a new server (`bagus move`).

```bash
pg_dump -Fc bagus > bagus-$(date +%F).dump
pg_restore --clean --if-exists -d bagus bagus-2026-12-16.dump
```

A backup counts only after a test restore. After restoring, open the trial balance and run the audit trail check.

## Upgrades

1. Read [CHANGELOG.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/CHANGELOG.md) and make a backup.
2. Try the new version on a copy of the database.
3. Replace the program and start it. Migrations run automatically.

Migrations only go forward. To go back, restore the backup.

## Security checklist

- HTTPS only, database not reachable from outside.
- The first administrator password changed, demo mode off.
- Secrets in environment variables or a secret store, not in files under source control.
- `Plugins:Trusted` lists only plugins you reviewed.
- `Security:RequireMfa` on, or single sign-on with a second step at the provider.
- `Email:AllowedDomains` set when reports are sent by e-mail, and `Antivirus:Host` set when many people upload files.
- `DataProtection:Path` readable by the service account only: its keys are not encrypted on disk.
