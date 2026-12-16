# Configuration

Settings come from `appsettings.json`, `appsettings.{Environment}.json` and environment variables, in that order. In environment variables write `:` as `__`, for example `Database__Provider`. Keep secrets out of the JSON files.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Database:Provider` | `PostgreSql` | `PostgreSql`, `SqlServer` or `Sqlite` |
| `ConnectionStrings:Default` | | Required, except for SQLite |
| `Database:AutoMigrate` | `true` | Create and upgrade tables at start |
| `Setup:CompanyName`, `Setup:AdminPassword` | | Used once, when the database is empty |
| `Demo:Enabled` | `false` | Load sample data into an empty database |
| `Cache:Provider` | `None` | `None`, `Hybrid` or `Fusion` |
| `Cache:Redis` | | Redis or Valkey address, for example `localhost:6379` |
| `Storage:Provider` | `File` | `File`, `S3` or `Azure` |
| `Storage:Path` | `App_Data/files` | Folder for `File` |
| `DataProtection:Path` | `App_Data/keys` | Keys for sign-in cookies. All nodes need the same folder |
| `Workers:Enabled` | `true` | Run background work in the web host |
| `Plugins:Path`, `Plugins:Trusted` | `plugins` | See [Plugins](plugins.md) |
| `Modules:Disabled` | `[]` | Optional modules to leave out, for example `["iot"]` |
| `RateLimit:ApiPerMinute` | `1200` | Per user |
| `RateLimit:LoginPerMinute` | `15` | Per address |
| `Ai:Endpoint`, `Ai:ApiKey`, `Ai:Model` | | See below |
| `Iot:Mqtt:Host`, `Port`, `Tls`, `User`, `Password` | port `1883` | MQTT broker |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | | Send traces and metrics to an OpenTelemetry collector |

## Databases

PostgreSQL is the recommended choice. SQL Server is supported and tested with the same test suite. SQLite is for demos and development: it allows one writer at a time, and the host refuses to start with it in production unless demo mode is on.

Each provider has its own migrations. They run at start; EF Core takes a lock, so several nodes can start together. To run them yourself, set `Database:AutoMigrate` to `false` and create a script:

```bash
dotnet tool restore
dotnet ef migrations script --idempotent --project src/Providers/BagusErp.Data.PostgreSql -o upgrade.sql
```

Times are stored in UTC and shown in WIB (UTC+7). Other time zones are not configurable yet.

## Cache

The cache is optional. Everything works without it.

| `Cache:Provider` | `Cache:Redis` | Good for |
| --- | --- | --- |
| `None` | | Small installations, finding problems |
| `Hybrid` | empty | One node, only Microsoft packages |
| `Fusion` | empty | One node. Serves the last known value when the database is slow or down |
| `Hybrid` | set | Several nodes that accept values a few minutes old on other nodes |
| `Fusion` | set | Several nodes. A Redis backplane clears the memory of the other nodes at once |

Cached: dashboards, tax rules, tax tables and custom field definitions. A change to the underlying records clears the matching entries. Keys contain the tenant, and dashboard keys also contain company, branch and roles, so nobody receives another user's figures. Stock, balances, journals and permissions checks never come from this cache.

If Redis is down, pages keep working from the database.

## File storage

```bash
# S3 or a compatible server
Storage__Provider=S3
Storage__S3__Bucket=bagus
Storage__S3__Region=ap-southeast-3
Storage__S3__ServiceUrl=https://minio.example.com   # only for compatible servers
Storage__S3__AccessKey=...                          # leave out to use the machine's role
Storage__S3__SecretKey=...

# Azure Blob
Storage__Provider=Azure
Storage__Azure__ConnectionString=...
Storage__Azure__Container=bagus
```

The S3 and Azure adapters compile but have not been run against a real service yet. Try them with your bucket before relying on them.

## AI

Any service with an OpenAI-compatible chat endpoint works, including a local Ollama:

```bash
Ai__Endpoint=http://localhost:11434/v1/
Ai__Model=qwen3
```

Leave `Ai:Endpoint` empty for OpenAI itself. The model must support tool calls. Without `Ai:Model` the assistant is switched off; forecast and unusual transactions work without any model.

Questions and the figures needed to answer them go to the service you configure. E-mail addresses, mobile numbers, NIK and NPWP are masked first. Names of customers and employees are not. Use a local model if these may not leave your network.

## IoT

Set `Iot:Mqtt:Host` to subscribe to `bagus/telemetry/{device code}`; the JSON message carries the device key in `key`. Devices can also send over HTTP to `/api/v1/iot/telemetry/{code}` with the header `X-Device-Key`. Create devices, their keys and alarm limits under **Internet of things > IoT devices**. A value outside the limits opens a ticket.
