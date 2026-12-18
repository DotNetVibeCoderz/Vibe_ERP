# Configuration

Settings come from `appsettings.json`, `appsettings.{Environment}.json` and environment variables, in that order. In environment variables write `:` as `__`, for example `Database__Provider`. Keep secrets out of the JSON files.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Database:Provider` | `PostgreSql` | `PostgreSql`, `SqlServer`, `MySql` (also for MariaDB) or `Sqlite` |
| `Database:ServerVersion` | | MySQL or MariaDB only, such as `8.4.0-mysql` or `11.4.0-mariadb`. Empty asks the server at start |
| `ConnectionStrings:Default` | | Required, except for SQLite |
| `Database:AutoMigrate` | `true` | Create and upgrade tables at start |
| `Setup:CompanyName`, `Setup:AdminPassword` | | Used once, when the database is empty |
| `Demo:Enabled` | `false` | Load sample data into an empty database |
| `Cache:Provider` | `None` | `None`, `Hybrid` or `Fusion` |
| `Cache:Redis` | | Redis or Valkey address, for example `localhost:6379` |
| `Storage:Provider` | `File` | `File`, `S3` or `Azure` |
| `Storage:Path` | `App_Data/files` | Folder for `File` |
| `DataProtection:Path` | `App_Data/keys` | Keys for sign-in cookies and for the secrets of two-step sign-in. All nodes need the same folder; include it in backups |
| `App:BaseUrl` | | Public address, for links in e-mails |
| `Security:RequireMfa` | `false` | Everyone has to set up two-step sign-in |
| `Oidc:*`, `Email:*`, `Antivirus:*` | | See below |
| `Workers:Enabled` | `true` | Run background work in the web host |
| `Plugins:Path`, `Plugins:Trusted` | `plugins` | See [Plugins](plugins.md) |
| `Plugins:AllowUpload` | `false` | Accept plugins over the API. See [Plugins](plugins.md#installing-without-access-to-the-server) |
| `Workflows:AllowPrivateNetwork` | `false` | Let workflows call http and addresses in the own network. For testing; see [Workflows](workflows.md#connections) |
| `Modules:Disabled` | `[]` | Optional modules to leave out, for example `["iot"]` |
| `RateLimit:ApiPerMinute` | `1200` | Per user |
| `RateLimit:LoginPerMinute` | `15` | Per address |
| `Ai:Endpoint`, `Ai:ApiKey`, `Ai:Model`, `Ai:Models` | | See below |
| `Iot:Mqtt:Host`, `Port`, `Tls`, `User`, `Password` | port `1883` | MQTT broker |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | | Send traces and metrics to an OpenTelemetry collector |

## Databases

PostgreSQL is the recommended choice. SQL Server, MySQL 8.0+ and MariaDB 10.11+ are supported and tested with the same test suite. SQLite is for demos and development: it allows one writer at a time, and the host refuses to start with it in production unless demo mode is on.

Each provider has its own migrations. They run at start; EF Core takes a lock, so several nodes can start together. To run them yourself, set `Database:AutoMigrate` to `false` and create a script:

```bash
dotnet tool restore
dotnet ef migrations script --idempotent --project src/Providers/BagusErp.Data.PostgreSql -o upgrade.sql
```

### MySQL and MariaDB

Both use `Database:Provider=MySql` and the same migrations, through the MIT-licensed EF Core 10 provider [Microting.EntityFrameworkCore.MySql](https://github.com/microting/Pomelo.EntityFrameworkCore.MySql) (the continuation of Pomelo). Use InnoDB, which is the default. Tables are created in `utf8mb4`.

```bash
export Database__Provider=MySql
export ConnectionStrings__Default="Server=db;Database=bagus;User ID=bagus;Password=..."
export Database__ServerVersion=11.4.0-mariadb   # optional; saves one round trip at start
```

The user needs rights to create and change tables in that database. Bagus ERP starts every transaction in `READ COMMITTED`, as on PostgreSQL and SQL Server, and locks stock rows with `SELECT ... FOR UPDATE`, so two postings cannot both take the last stock. Back up with `mysqldump --single-transaction` or `mariadb-dump --single-transaction`.

Times are stored in UTC and shown in the time zone of the company, `Asia/Jakarta` unless you change it under **Administration > Companies**. "Today" on a new document and in a report is the date in that zone.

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

# Google Cloud Storage
Storage__Provider=Gcs
Storage__Gcs__Bucket=bagus
Storage__Gcs__CredentialsFile=/secrets/service-account.json   # leave out to use the machine's service account

# Azure Blob
Storage__Provider=Azure
Storage__Azure__ConnectionString=...
Storage__Azure__Container=bagus
```

Tested against Azure Blob Storage, a Ceph server and Versity S3 Gateway. AWS S3 itself has not been tried. With a compatible server, `ServiceUrl` is the address without the bucket name.

## Single sign-on

Any OpenID Connect provider works, such as Entra ID, Google Workspace or Keycloak. Register the address `https://erp.example.com/signin-oidc` there.

```bash
Oidc__Authority=https://login.microsoftonline.com/{tenant}/v2.0
Oidc__ClientId=...
Oidc__ClientSecret=...
Oidc__Name="Company account"    # text on the button
Oidc__AutoCreateRole=           # role code for unknown people; empty refuses them
Oidc__TrustEmail=false          # true only if the provider checks addresses but does not send email_verified
```

The first sign-in links the account to the user with the same verified e-mail address. Roles stay in Bagus ERP. Two-step sign-in of Bagus ERP is not asked after single sign-on: require it at the provider.

## E-mail

```bash
Email__Host=smtp.example.com
Email__Port=587
Email__Security=StartTls        # StartTls, SslOnConnect or None
Email__UserName=...
Email__Password=...
Email__From=erp@example.com
Email__AllowedDomains__0=example.com   # optional: scheduled reports go to these domains only
App__BaseUrl=https://erp.example.com
```

Without `Email:Host` nothing is sent. Notifications go to people who left e-mail on in their settings. Set `Email:AllowedDomains` in production, so a schedule cannot send figures outside the company.

## Antivirus

Set `Antivirus:Host` and `Antivirus:Port` (3310) to a ClamAV daemon to check every attachment before it is stored. When the scanner does not answer, uploads are refused.

## AI

Any service with an OpenAI-compatible chat endpoint works, including a local Ollama:

```bash
Ai__Endpoint=http://localhost:11434/v1/
Ai__Model=qwen3
```

Leave `Ai:Endpoint` empty for OpenAI itself. The model must support tool calls. Without a model the assistant is switched off; forecast and unusual transactions work without any model.

### Several models

`Ai:Models` lists the models users can choose from in the assistant. The first one is the default and also answers the other AI features (asking the documents, reading invoices, AI workflow steps). `Ai:Model` still works and becomes the first entry.

```json
"Ai": {
  "Models": [
    { "Key": "gpt", "Name": "GPT-5 mini", "Endpoint": "https://NAME.openai.azure.com/openai/v1/", "ApiKey": "...", "Model": "gpt-5-mini" },
    { "Key": "claude", "Name": "Claude Sonnet 5.5", "Provider": "Anthropic", "ApiKey": "...", "Model": "claude-sonnet-5-5",
      "Headers": { "anthropic-workspace-id": "..." } },
    { "Key": "local", "Name": "Qwen3 (local)", "Endpoint": "http://localhost:11434/v1/", "Model": "qwen3", "Vision": false }
  ]
}
```

| Field | Meaning |
| --- | --- |
| `Key` | Kept in each chat; defaults to `Model` |
| `Name` | Shown in the model picker; defaults to `Model` |
| `Provider` | `OpenAI` (default) for any OpenAI-compatible endpoint: OpenAI, Azure OpenAI (`/openai/v1/`), Ollama, DeepSeek, Gemini, OpenRouter, Hugging Face. `Anthropic` for Claude |
| `Endpoint`, `ApiKey`, `Model` | As above; an entry needs a key or an endpoint |
| `Vision` | `true` (default) when the model reads pictures. Pictures are refused for the others |
| `MaxOutputTokens` | Upper limit of an answer; Anthropic uses 8192 when empty |
| `Headers` | Extra request headers, such as `anthropic-workspace-id` |

As environment variables: `Ai__Models__0__Model=gpt-5-mini`, `Ai__Models__1__Provider=Anthropic` and so on.

### Files in the chat

Users can attach up to 10 files of 20 MB each to a question: pictures (PNG, JPEG, GIF, WebP) and documents (PDF, Word, Excel, PowerPoint, text, Markdown, CSV, JSON, XML, HTML, RTF, EPUB, YAML). Documents are turned into Markdown with [MarkItDotNet](https://github.com/elbruno/ElBruno.MarkItDotNet) once, when they arrive, and kept with the chat. A short document goes to the model whole. Of a longer one only the pieces that best match the question go (BM25 over pieces of about 1,200 characters, 16,000 characters in all, with the opening of each file), so a long contract costs a few thousand tokens per question instead of all of it. The latest four pictures of a chat go along with each question, so follow-up questions about them work. Files are stored like attachments, checked by the antivirus when one is configured, and removed when the chat is cleared or deleted.

Questions and the figures needed to answer them go to the service you configure. E-mail addresses, mobile numbers, NIK and NPWP are masked first. Names of customers and employees are not. Use a local model if these may not leave your network.

## IoT

Set `Iot:Mqtt:Host` to subscribe to `bagus/telemetry/{device code}`; the JSON message carries the device key in `key`. Devices can also send over HTTP to `/api/v1/iot/telemetry/{code}` with the header `X-Device-Key`. Create devices, their keys and alarm limits under **Internet of things > IoT devices**. A value outside the limits opens a ticket.

## More languages

`Localization__Cultures__0=ar-SA` adds a language. Its texts come from a module or plugin with `i18n/ar.json`; missing texts show in English. Right-to-left languages get a mirrored layout. Dates stay in the Gregorian calendar.

## Passkeys

Passkeys belong to the address people use. Behind a proxy that changes the host, set `Passkeys__Domain` to the public host name (for example `erp.example.com`).

## Sensor history

Readings are summed up per hour and device, and raw readings older than `Iot__KeepRawDays` (30) are removed after that. Set 0 to keep them all.

## Payment reminders and payment links

- `finance.reminder-days` (parameter): days after the due date at which customers are reminded by e-mail, for example `3, 14, 30`. Each invoice gets each level once. Needs e-mail; a customer can be switched off with **Send payment reminders**.
- `finance.transfer-instructions` (parameter): the text on the payment page, such as bank and account number.
- `Payments:Secret` (setting, at least 16 characters): signs confirmations sent to `POST /api/v1/pay/callback/signed`. The header `X-Signature` is the hex HMAC-SHA256 of the body `{"token": "...", "amount": 100000, "reference": "..."}`. A plugin can add a provider of its own by implementing `IPaymentGateway`.

### Indonesian payment services

Five services are built in. Each is offered once its keys are set; on a payment request, **Payment service** takes its code. They use the sandbox unless `Production` is `true`, take Rupiah only, and the page of the service shows every method it offers (virtual accounts, QRIS, e-wallets, cards, convenience stores). Point the notification (webhook) of the service to `{App:BaseUrl}/api/v1/pay/callback/{code}`; Duitku and iPaymu are told this address with each link.

| Service | Code | Settings | How a confirmation is checked |
| --- | --- | --- | --- |
| Midtrans (Snap) | `midtrans` | `Payments__Midtrans__ServerKey`, `SignatureKey` (since October 2026 a key of its own; defaults to the server key), `PreviousSignatureKey` while rotating | SHA-512 signature of the notification |
| Xendit (Invoices) | `xendit` | `Payments__Xendit__SecretKey`, `CallbackToken` (the verification token of the webhook settings) | Callback token in `x-callback-token` |
| DOKU (Checkout) | `doku` | `Payments__Doku__ClientId`, `SecretKey` | HMAC-SHA256 signature of the headers and body |
| Duitku (POP) | `duitku` | `Payments__Duitku__MerchantCode`, `ApiKey` | HMAC-SHA256 signature, version 2 |
| iPaymu | `ipaymu` | `Payments__Ipaymu__Va`, `ApiKey` | The transaction is asked back from iPaymu |

`Payments__{Service}__Production=true` switches to the live service, and `ExpiryDays` (7) sets how long a link stays valid. A confirmation that is genuine but not a payment (pending, expired, failed) is answered and not booked; a payment is booked once, however often it is repeated. Use a clearing account of the service as **Paid into** when the service pays out later, so the receipt and the payout can be matched.

These were tested against fakes that answer like each service, following its documentation of December 2026. They were not run against the sandboxes; try one payment per service in its sandbox before going live.
- `App:BaseUrl` (setting) is the start of the payment links.
