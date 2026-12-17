use bagus_erp::{id, Client, Error, ListOptions, Options, Period, Record};
use serde_json::json;
use std::io::{BufRead, BufReader, Read, Write};
use std::net::TcpListener;
use std::sync::{Arc, Mutex};

/// A tiny HTTP server: the token endpoint, then 503, 401 and 201 for the record call. Remembers the idempotency keys.
/// Idempotency keys of the record calls, and the number of sign-ins.
type Seen = Arc<Mutex<(Vec<String>, u32)>>;

fn server() -> (String, Seen) {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let url = format!("http://{}", listener.local_addr().unwrap());
    let seen = Arc::new(Mutex::new((Vec::new(), 0u32)));
    let log = seen.clone();
    std::thread::spawn(move || {
        for stream in listener.incoming() {
            let mut stream = stream.unwrap();
            let mut reader = BufReader::new(stream.try_clone().unwrap());
            let mut line = String::new();
            reader.read_line(&mut line).unwrap();
            let path = line.split_whitespace().nth(1).unwrap_or("").to_owned();
            let (mut length, mut key) = (0usize, String::new());
            loop {
                let mut h = String::new();
                reader.read_line(&mut h).unwrap();
                if h.trim().is_empty() { break; }
                let (name, value) = h.split_once(':').unwrap();
                match name.to_ascii_lowercase().as_str() { "content-length" => length = value.trim().parse().unwrap(), "idempotency-key" => key = value.trim().to_owned(), _ => {} }
            }
            let mut body = vec![0; length];
            reader.read_exact(&mut body).unwrap();
            let (status, text) = {
                let mut s = log.lock().unwrap();
                if path == "/api/token" { s.1 += 1; ("200 OK", r#"{"accessToken":"t","expiresIn":3600}"#.to_owned()) }
                else { s.0.push(key); (["503 Service Unavailable", "401 Unauthorized", "201 Created"][s.0.len() - 1], r#"{"id":"1"}"#.to_owned()) }
            };
            write!(stream, "HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{text}", text.len()).unwrap();
        }
    });
    (url, seen)
}

#[tokio::test]
async fn a_retry_keeps_its_key_and_an_expired_token_is_renewed() {
    let (url, seen) = server();
    let erp = Client::new(Options::user(&url, "u", "p"));
    let made = erp.create("partners", &json!({ "code": "X" })).await.unwrap();
    assert_eq!(id(&made), "1");
    let (keys, tokens) = seen.lock().unwrap().clone();
    assert_eq!(keys.len(), 3);
    assert!(!keys[0].is_empty() && keys[0] == keys[2], "{keys:?}");
    assert_eq!(tokens, 2);
}

/// BAGUS_URL=http://localhost:5080 cargo test -- against a demo server.
#[tokio::test]
async fn round_trip_against_a_demo_server() {
    let Ok(url) = std::env::var("BAGUS_URL") else { eprintln!("set BAGUS_URL to run against a demo server"); return };
    let erp = Client::new(Options::user(&url, "admin", "Demo12345!"));
    let code = format!("RS-{}", std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_secs());
    let p = erp.create("partners", &json!({ "code": code, "name": "Dari Rust", "isCustomer": true })).await.unwrap();
    let u = erp.update("partners", id(&p), &json!({ "name": "Diubah", "version": p["version"] })).await.unwrap();
    assert_eq!(u["name"], "Diubah");
    let conflict: Error = erp.update("partners", id(&p), &json!({ "name": "x", "version": p["version"] })).await.unwrap_err();
    assert_eq!((conflict.status, conflict.code.as_str()), (409, "conflict"));
    let page = erp.list("partners", &ListOptions { filters: vec![("code".into(), code.clone())], ..Default::default() }).await.unwrap();
    assert_eq!(page.items.len(), 1);
    assert!(erp.all("journals", &ListOptions::default()).await.unwrap().len() > 250);
    let items = erp.list("items", &ListOptions { search: Some("TG-001".into()), ..Default::default() }).await.unwrap();
    let so = erp.create("sales-orders", &json!({ "partnerId": id(&p), "lines": [{ "itemId": id(&items.items[0]), "qty": 1 }] })).await.unwrap();
    let so: Record = erp.act("sales-orders", id(&so), "submit", None).await.unwrap();
    assert_ne!(so["status"], "Draft");
    let dry = erp.import("partners", "p.csv", format!("code,name\n{code}-2,Impor\n").into_bytes(), true).await.unwrap();
    assert!(!dry.applied && dry.created == 1);
    let bad = erp.import("partners", "p.csv", b"code,name\n,Tanpa kode\n".to_vec(), false).await.unwrap();
    assert!(!bad.errors.is_empty());
    let pdf = erp.export_dashboard("executive", "pdf", &Period::default()).await.unwrap();
    assert!(pdf.data.starts_with(b"%PDF"));
    let stock: serde_json::Value = erp.call("inventory-stock-on-hand", &json!({ "itemCode": "TG-001" })).await.unwrap();
    assert!(stock["qty"].is_number());
    erp.report("trial-balance", &Period::default()).await.unwrap();
    erp.deactivate("partners", id(&p)).await.unwrap();
}
