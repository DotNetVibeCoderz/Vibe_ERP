# bagus-erp

Rust client for Bagus ERP. Async, on `reqwest` with rustls; Rust 1.80 or later.

```toml
[dependencies]
bagus-erp = { git = "https://github.com/DotNetVibeCoderz/Vibe_ERP", tag = "bagus-erp-v1.1.0" }
tokio = { version = "1", features = ["macros", "rt-multi-thread"] }
```

```rust
use bagus_erp::{id, Client, ListOptions, Options};
use serde_json::json;

#[tokio::main]
async fn main() -> Result<(), bagus_erp::Error> {
    let erp = Client::new(Options::client("https://erp.example.com", "client-id", "client-secret"));
    let page = erp.list("partners", &ListOptions { search: Some("jakarta".into()), ..Default::default() }).await?;
    let order = erp.create("sales-orders", &json!({ "partnerId": id(&page.items[0]), "lines": [] })).await?;
    erp.act("sales-orders", id(&order), "submit", None).await?;
    Ok(())
}
```

Lists, `all` for every page, get, create, update, deactivate, document actions, conversions, export and import, reports, dashboards and functions; anything else through `json`. Every POST carries an idempotency key, busy answers are retried, and an expired token is renewed once.

Test with `cargo test`; with `BAGUS_URL=http://localhost:5080` the round trip runs against a demo server.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
