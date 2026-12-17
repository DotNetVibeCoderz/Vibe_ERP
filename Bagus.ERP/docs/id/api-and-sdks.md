# API dan SDK

Dokumentasi interaktif ada di `/api-docs` pada server Anda; berkas OpenAPI-nya di `/openapi/v1.json`. Semua kanal memakai layanan yang sama, jadi izin dan aturannya identik di mana pun.

## Masuk

```bash
curl -X POST https://erp.example.com/api/token -H "Content-Type: application/json" \
  -d '{"grantType":"client_credentials","clientId":"...","clientSecret":"..."}'
```

Jawabannya berisi `accessToken` dan `expiresIn` (satu jam). Kirim `Authorization: Bearer {token}`. Klien dibuat di **Administrasi > Pengguna dan peran**.

## REST

| Panggilan | Hasil |
| --- | --- |
| `GET /api/v1/{type}` | Satu halaman catatan: `{ items, total, nextCursor }` |
| `POST /api/v1/{type}` | Membuat catatan atau draf |
| `GET`, `PUT`, `DELETE /api/v1/{type}/{id}` | Membaca, mengubah, menonaktifkan |
| `POST /api/v1/{type}/{id}/{action}` | `submit`, `approve`, `reject`, `post`, `cancel`; isi `{ "reason": "..." }` |
| `POST /api/v1/{type}/{id}/convert/{target}` | Dokumen berikutnya sebagai draf |
| `GET /api/v1/{type}/{id}/history`, `/comments`, `/attachments` | Informasi pendamping |
| `GET /api/v1/{type}/groups?by={kolom}` | Jumlah catatan per nilai: `[{ value, filter, count }]`. Menerima filter yang sama |
| `GET /api/v1/{type}/export?format=xlsx` | Data master sebagai `xlsx` atau `csv`. Menerima filter dan urutan yang sama |
| `GET /api/v1/{type}/import-template` | Templat kosong |
| `POST /api/v1/{type}/import?dryRun=true` | Isian formulir `file` |
| `GET /api/v1/reports/{key}`, `/export?format=pdf` | Laporan sebagai JSON atau berkas |
| `GET /api/v1/dashboards/{key}`, `/export?format=pdf` | Dasbor sebagai JSON, `pdf`, atau `xlsx` |
| `GET /api/v1/meta/types` | Semua jenis beserta kolomnya |
| `GET /api/v1/custom/{key}` | Jenis catatan buatan Anda |

Parameter daftar: `search`, `take` (maksimal 200), `cursor`, `sort`, `desc`, `total=true`, `from`, `to`, dan `f.{kolom}=syarat`.

| Syarat | Yang ditemukan |
| --- | --- |
| `f.name=toko` | Teks yang memuatnya, tanpa membedakan huruf besar. `=Toko Maju` persis sama, `=` kosong |
| `f.total=>1000`, `>=`, `<`, `<=` | Angka dan tanggal |
| `f.date=2026-01-01..2026-01-31` | Rentang; kosongkan satu sisi untuk batas terbuka |
| `f.status=Posted` | Pilihan, true atau false |
| `f.partnerId={id atau teks}` | Rujukan lewat id, atau sebagian kode atau namanya |

Gabungkan beberapa syarat pada satu kolom dengan ` && `. Encode nilainya untuk URL.

- **Pengulangan yang aman.** Kirim `Idempotency-Key` pada POST. Pengulangan dengan kunci yang sama mengembalikan jawaban pertama, bukan membuat catatan kedua. Kunci disimpan tujuh hari.
- **Perubahan bersamaan.** Kirim `version` catatan pada PUT. Bila orang lain lebih dulu menyimpan, Anda menerima 409.
- **Galat** mengikuti problem+json. `title` adalah kode yang tetap, `detail` untuk dibaca manusia.

| Status | Kode | Arti |
| --- | --- | --- |
| 401 | | Masuk ulang |
| 403 | `forbidden` | Tidak punya izin |
| 404 | `not_found` | Catatan tidak ada, atau tidak boleh Anda lihat |
| 409 | `conflict` | Sudah diubah orang lain |
| 422 | `validation` dan lainnya | Data atau aturan bisnis; baca `detail` |
| 429 | | Terlalu banyak permintaan; tunggu sesuai `Retry-After` |

## SDK

Semua klien menyediakan panggilan yang sama. Klien masuk dan memperbarui token sendiri, mengulang setelah gangguan jaringan serta 429, 502, 503, dan 504, dan menyertakan kunci idempotensi pada setiap POST.

<details open><summary><b>.NET</b> (<code>sdk/dotnet</code>)</summary>

```csharp
using var erp = new BagusClient(new() { BaseUrl = new("https://erp.example.com"), ClientId = id, ClientSecret = secret });
var order = await erp.CreateAsync("sales-orders", new { partnerId, lines = new[] { new { itemId, qty = 2 } } });
await erp.ActAsync("sales-orders", (string)order["id"]!, "submit");
await foreach (var invoice in erp.AllAsync("sales-invoices", new() { From = new(2026, 1, 1) })) Console.WriteLine(invoice["docNo"]);
```
</details>

<details><summary><b>JavaScript dan TypeScript</b> (<code>sdk/js</code>, Node 18+)</summary>

```ts
import { BagusClient, BagusError } from "bagus-erp";
const erp = new BagusClient({ baseUrl: "https://erp.example.com", clientId, clientSecret });
const order = await erp.create("sales-orders", { partnerId, lines: [{ itemId, qty: 2 }] });
await erp.act("sales-orders", order.id, "submit");
for await (const invoice of erp.all("sales-invoices", { from: "2026-01-01" })) console.log(invoice.docNo);
```

Simpan rahasia klien di server, jangan pernah di halaman web.
</details>

<details><summary><b>Python</b> (<code>sdk/python</code>, 3.9+, tanpa dependensi)</summary>

```python
from bagus_erp import BagusClient, BagusError
erp = BagusClient("https://erp.example.com", client_id=..., client_secret=...)
order = erp.create("sales-orders", {"partnerId": partner_id, "lines": [{"itemId": item_id, "qty": 2}]})
erp.act("sales-orders", order["id"], "submit")
for invoice in erp.all("sales-invoices", from_="2026-01-01"):
    print(invoice["docNo"])
```
</details>

<details><summary><b>Go</b> (<code>sdk/go</code>, 1.23+, tanpa dependensi)</summary>

```go
erp := bagus.New(bagus.Options{BaseURL: "https://erp.example.com", ClientID: id, ClientSecret: secret})
order, err := erp.Create(ctx, "sales-orders", bagus.Record{"partnerId": partnerID, "lines": []bagus.Record{{"itemId": itemID, "qty": 2}}})
order, err = erp.Act(ctx, "sales-orders", order.ID(), "submit", "")
for invoice, err := range erp.All(ctx, "sales-invoices", bagus.ListOptions{From: "2026-01-01"}) { /* ... */ }
```
</details>

<details><summary><b>Java</b> (<code>sdk/java</code>, 17+, tanpa dependensi)</summary>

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

Klien .NET ada di nuget.org sebagai `BagusErp.Client`, dan Go bisa mengambil `github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go`. Klien Python ada di PyPI (`pip install bagus-erp`) dan klien JavaScript di npm (`npm install bagus-erp`). Klien Java ada di Maven Central sebagai `com.gravicode:bagus-erp`. Crate Rust dilampirkan di setiap rilis GitHub (`bagus-erp-{versi}.crate`) dan bisa dipakai dari repositori dengan `bagus-erp = { git = "https://github.com/DotNetVibeCoderz/Vibe_ERP", tag = "bagus-erp-v{versi}" }`; belum ada di crates.io.

## Baris perintah

```bash
export BAGUS_URL=https://erp.example.com BAGUS_CLIENT_ID=... BAGUS_CLIENT_SECRET=...
bagus types                                   # jenis catatan; "bagus types items" menampilkan kolomnya
bagus list sales-orders --filter status=Approved --take 10
bagus create partners --data '{"code":"C-100","name":"Toko Maju","isCustomer":true}'
bagus act sales-orders {id} post
bagus export items --format csv -o items.csv
bagus import items items.csv --dry-run
bagus report balance-sheet --from 2026-01-01 --to 2026-12-31 --format pdf
bagus dashboard executive -o eksekutif.pdf
bagus ask "Pelanggan mana yang menunggak?"
```

`--json` mencetak JSON untuk skrip. Kode keluarnya 1 bila ada yang gagal.

## OData untuk alat BI

Power BI, Excel, dan alat lain membaca setiap tipe yang boleh Anda baca di `/api/v1/odata` (OData v4, hanya baca). Buat klien API dengan izin baca lalu masuk dengan **Basic**: client id dan secret-nya. `$select`, `$filter` (eq, ne, gt, ge, lt, le, contains, startswith, digabung dengan `and`), `$orderby` pada satu field, `$top`, `$skip`, dan `$count` bisa dipakai; satu halaman berisi 1000 baris dengan tautan berikutnya. Nama tipe memakai garis bawah: `sales_invoices`.

## Passkey

`POST /api/v1/me/passkeys/options` memulai penambahan passkey dan `POST /api/v1/me/passkeys` menyimpan jawaban authenticator; `GET` menampilkan daftar dan `DELETE /api/v1/me/passkeys/{id}` menghapus. Masuk dengan passkey memakai `/account/passkey/options` dan `/account/passkey/login`.

## Webhook

Satu pengiriman berupa POST dengan isi:

```json
{ "id": "01a2...", "type": "sales-invoices.posted", "occurredAt": "2026-12-16T03:00:00Z", "data": { "id": "...", "docNo": "INV-202612-0001" } }
```

Header `X-Bagus-Signature` berisi `sha256=` diikuti HMAC-SHA256 dari `{X-Bagus-Timestamp}.{isi mentah}` dengan rahasia webhook. Penerima sebaiknya:

1. Menghitung tanda tangan dari isi mentah dan membandingkannya dalam waktu konstan.
2. Menolak timestamp yang lebih tua dari lima menit.
3. Mengabaikan `id` yang sudah pernah diproses, karena pengiriman bisa berulang.
4. Menjawab dengan status 2xx dalam sepuluh detik, lalu mengerjakan hal yang lama sesudahnya.

`dotnet new bagus-webhook` membuat penerima yang melakukan semua ini.

## SignalR dan gRPC

- **SignalR**: sambungkan ke `/hubs/live?access_token=...` dan dengarkan `event`. Pesannya hanya berisi jenis, id, dan nomor; baca rinciannya lewat REST.
- **gRPC**: kontraknya [erp.proto](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/src/Host/BagusErp.Web/Protos/erp.proto), dengan `Get`, `List` (streaming), `Save`, dan `Transition`. Kirim bearer token sebagai metadata.
