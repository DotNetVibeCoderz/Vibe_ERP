# API and SDKs

Interactive documentation is at `/api-docs` on your server; the OpenAPI file is at `/openapi/v1.json`. All channels use the same services, so permissions and rules are identical everywhere.

## Sign in

```bash
curl -X POST https://erp.example.com/api/token -H "Content-Type: application/json" \
  -d '{"grantType":"client_credentials","clientId":"...","clientSecret":"..."}'
```

The answer holds `accessToken` and `expiresIn` (one hour). Send `Authorization: Bearer {token}`. Create clients under **Administration > Users and roles**. A token for a person (`grantType` `password`) also needs `otp` when two-step sign-in is on; prefer a client for programs.

## REST

| Call | Result |
| --- | --- |
| `GET /api/v1/{type}` | A page of records: `{ items, total, nextCursor }` |
| `POST /api/v1/{type}` | Create a record or a draft |
| `GET`, `PUT`, `DELETE /api/v1/{type}/{id}` | Read, change, deactivate |
| `POST /api/v1/{type}/{id}/{action}` | `submit`, `approve`, `reject`, `post`, `cancel`; body `{ "reason": "..." }` |
| `POST /api/v1/{type}/{id}/convert/{target}` | Next document as a draft |
| `GET /api/v1/{type}/{id}/history`, `/comments`, `/attachments` | Side information |
| `GET /api/v1/{type}/groups?by={field}` | Number of records per value: `[{ value, filter, count }]`. Takes the same filters |
| `GET /api/v1/{type}/export?format=xlsx` | Master data as `xlsx` or `csv`. Takes the same filters and order |
| `GET /api/v1/{type}/import-template` | Empty template |
| `POST /api/v1/{type}/import?dryRun=true` | Form field `file` |
| `GET /api/v1/reports/{key}`, `/export?format=pdf` | Report as JSON or file |
| `GET /api/v1/dashboards/{key}`, `/export?format=pdf` | Dashboard as JSON, `pdf` or `xlsx` |
| `GET /api/v1/meta/types` | All types with their fields |
| `GET /api/v1/custom/{key}` | Your own record types |

List parameters: `search`, `take` (up to 200), `cursor`, `sort`, `desc`, `total=true`, `from`, `to`, and `f.{field}=condition`.

| Condition | Finds |
| --- | --- |
| `f.name=toko` | Text that contains it, ignoring case. `=Toko Maju` is exact, `=` is empty |
| `f.total=>1000`, `>=`, `<`, `<=` | Numbers and dates |
| `f.date=2026-01-01..2026-01-31` | A range; leave one side out for an open end |
| `f.status=Posted` | Choices, true or false |
| `f.partnerId={id or text}` | A reference by id, or by part of its code or name |

Join conditions on one field with ` && `. Encode the values for the URL.

- **Safe repeats.** Send an `Idempotency-Key` with a POST. A repeat with the same key returns the first answer instead of creating a second record. Keys are kept for seven days.
- **Concurrent edits.** Send the record's `version` with a PUT. If someone else saved first you receive 409.
- **Errors** follow problem+json. `title` is a stable code, `detail` is for people.

| Status | Code | Meaning |
| --- | --- | --- |
| 401 | | Sign in again |
| 403 | `forbidden` | The permission is missing |
| 404 | `not_found` | No such record, or not visible to you |
| 409 | `conflict` | Changed by someone else |
| 422 | `validation` and others | The data or a business rule; read `detail` |
| 429 | | Too many requests; wait for `Retry-After` |

## SDKs

All clients offer the same calls. They sign in and renew by themselves, repeat after network errors and 429, 502, 503 and 504, and send an idempotency key with every POST.

<details open><summary><b>.NET</b> (<code>sdk/dotnet</code>)</summary>

```csharp
using var erp = new BagusClient(new() { BaseUrl = new("https://erp.example.com"), ClientId = id, ClientSecret = secret });
var order = await erp.CreateAsync("sales-orders", new { partnerId, lines = new[] { new { itemId, qty = 2 } } });
await erp.ActAsync("sales-orders", (string)order["id"]!, "submit");
await foreach (var invoice in erp.AllAsync("sales-invoices", new() { From = new(2026, 1, 1) })) Console.WriteLine(invoice["docNo"]);
```
</details>

<details><summary><b>JavaScript and TypeScript</b> (<code>sdk/js</code>, Node 18+)</summary>

```ts
import { BagusClient, BagusError } from "bagus-erp";
const erp = new BagusClient({ baseUrl: "https://erp.example.com", clientId, clientSecret });
const order = await erp.create("sales-orders", { partnerId, lines: [{ itemId, qty: 2 }] });
await erp.act("sales-orders", order.id, "submit");
for await (const invoice of erp.all("sales-invoices", { from: "2026-01-01" })) console.log(invoice.docNo);
```

Keep the client secret on a server, never in a web page.
</details>

<details><summary><b>Python</b> (<code>sdk/python</code>, 3.9+, no dependencies)</summary>

```python
from bagus_erp import BagusClient, BagusError
erp = BagusClient("https://erp.example.com", client_id=..., client_secret=...)
order = erp.create("sales-orders", {"partnerId": partner_id, "lines": [{"itemId": item_id, "qty": 2}]})
erp.act("sales-orders", order["id"], "submit")
for invoice in erp.all("sales-invoices", from_="2026-01-01"):
    print(invoice["docNo"])
```
</details>

<details><summary><b>Go</b> (<code>sdk/go</code>, 1.23+, no dependencies)</summary>

```go
erp := bagus.New(bagus.Options{BaseURL: "https://erp.example.com", ClientID: id, ClientSecret: secret})
order, err := erp.Create(ctx, "sales-orders", bagus.Record{"partnerId": partnerID, "lines": []bagus.Record{{"itemId": itemID, "qty": 2}}})
order, err = erp.Act(ctx, "sales-orders", order.ID(), "submit", "")
for invoice, err := range erp.All(ctx, "sales-invoices", bagus.ListOptions{From: "2026-01-01"}) { /* ... */ }
```
</details>

<details><summary><b>Java</b> (<code>sdk/java</code>, 17+, no dependencies)</summary>

```java
BagusClient erp = BagusClient.withClient("https://erp.example.com", id, secret);
var order = erp.create("sales-orders", map("partnerId", partnerId, "lines", List.of(map("itemId", itemId, "qty", 2))));
erp.act("sales-orders", (String) order.get("id"), "submit", null);
for (var invoice : erp.all("sales-invoices", BagusClient.Query.all())) System.out.println(invoice.get("docNo"));
```
</details>

<details><summary><b>Rust</b> (<code>sdk/rust</code>, 1.80+, async on reqwest)</summary>

```rust
let erp = Client::new(Options::client("https://erp.example.com", id, secret));
let order = erp.create("sales-orders", &json!({ "partnerId": partner_id, "lines": [{ "itemId": item_id, "qty": 2 }] })).await?;
erp.act("sales-orders", bagus_erp::id(&order), "submit", None).await?;
for invoice in erp.all("sales-invoices", &ListOptions { from: Some("2026-01-01".into()), ..Default::default() }).await? { println!("{}", invoice["docNo"]); }
```
</details>

The .NET client is on nuget.org as `BagusErp.Client`, and Go can fetch `github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go`. The Python client is on PyPI (`pip install bagus-erp`) and the JavaScript client on npm (`npm install bagus-erp`). The Java client is on Maven Central as `com.gravicode:bagus-erp`. The Rust crate is attached to each GitHub release (`bagus-erp-{version}.crate`) and can be used from the repository with `bagus-erp = { git = "https://github.com/DotNetVibeCoderz/Vibe_ERP", tag = "bagus-erp-v{version}" }`; it is not on crates.io yet.

## Command line

```bash
export BAGUS_URL=https://erp.example.com BAGUS_CLIENT_ID=... BAGUS_CLIENT_SECRET=...
bagus types                                   # record types; "bagus types items" shows the fields
bagus list sales-orders --filter status=Approved --take 10
bagus create partners --data '{"code":"C-100","name":"Toko Maju","isCustomer":true}'
bagus act sales-orders {id} post
bagus export items --format csv -o items.csv
bagus import items items.csv --dry-run
bagus report balance-sheet --from 2026-01-01 --to 2026-12-31 --format pdf
bagus dashboard executive -o executive.pdf
bagus ask "Which customers are overdue?"
```

`--json` prints JSON for scripts. The exit code is 1 when something fails.

## OData for BI tools

Power BI, Excel and other tools read every type you may read at `/api/v1/odata` (OData v4, read only). Make an API client with read permissions and sign in with **Basic**: its client id and secret. `$select`, `$filter` (eq, ne, gt, ge, lt, le, contains, startswith, joined by `and`), `$orderby` on one field, `$top`, `$skip` and `$count` work; pages hold 1000 rows with a next link. Type names use underscores: `sales_invoices`.

## Passkeys

`POST /api/v1/me/passkeys/options` starts adding a passkey and `POST /api/v1/me/passkeys` saves the answer of the authenticator; `GET` lists and `DELETE /api/v1/me/passkeys/{id}` removes. Signing in with one uses `/account/passkey/options` and `/account/passkey/login`.

## Webhooks

A delivery is a POST with this body:

```json
{ "id": "01a2...", "type": "sales-invoices.posted", "occurredAt": "2026-12-16T03:00:00Z", "data": { "id": "...", "docNo": "INV-202612-0001" } }
```

The header `X-Bagus-Signature` is `sha256=` followed by the HMAC-SHA256 of `{X-Bagus-Timestamp}.{raw body}` with the webhook's secret. A receiver should:

1. Compute the signature from the raw body and compare in constant time.
2. Refuse timestamps older than five minutes.
3. Ignore an `id` it has already handled, because deliveries can repeat.
4. Answer with a 2xx status within ten seconds and do slow work afterwards.

`dotnet new bagus-webhook` creates a receiver that does this.

## SignalR and gRPC

- **SignalR**: connect to `/hubs/live?access_token=...` and listen for `event`. Messages contain the type, id and number only; read the record over REST for the details.
- **gRPC**: the contract is [erp.proto](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/src/Host/BagusErp.Web/Protos/erp.proto), with `Get`, `List` (streaming), `Save` and `Transition`. Send the bearer token as metadata.
