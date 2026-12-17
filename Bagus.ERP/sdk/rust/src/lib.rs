//! Client for the Bagus ERP API.
//!
//! ```no_run
//! # async fn run() -> Result<(), bagus_erp::Error> {
//! let erp = bagus_erp::Client::new(bagus_erp::Options::client("https://erp.example.com", "id", "secret"));
//! let page = erp.list("partners", &bagus_erp::ListOptions { search: Some("jakarta".into()), ..Default::default() }).await?;
//! for p in &page.items { println!("{}", p["name"]); }
//! # Ok(()) }
//! ```
//!
//! Every POST carries an idempotency key, so a retry after a lost answer never creates a second record. Busy answers (429, 502, 503,
//! 504) are retried with growing pauses, and an expired token is renewed once.
//!
//! Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.

use reqwest::{header, Method, StatusCode};
use serde::{de::DeserializeOwned, Deserialize, Serialize};
use serde_json::{json, Map, Value};
use std::{fmt, time::{Duration, Instant}};
use tokio::sync::Mutex;

/// One master record or document, with field names as in the API.
pub type Record = Map<String, Value>;

/// The id of a record, or an empty string.
pub fn id(record: &Record) -> &str { record.get("id").and_then(Value::as_str).unwrap_or("") }

/// A refused request, or a failure to reach the server. `code` is stable; `message` is for people.
#[derive(Debug, Clone)]
pub struct Error {
    pub status: u16,
    pub code: String,
    pub message: String,
    pub trace_id: Option<String>,
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result { write!(f, "bagus: {} {}: {}", self.status, self.code, self.message) }
}
impl std::error::Error for Error {}

impl Error {
    fn network(e: impl fmt::Display) -> Self { Error { status: 0, code: "network".into(), message: e.to_string(), trace_id: None } }
    fn decode(e: impl fmt::Display) -> Self { Error { status: 0, code: "decode".into(), message: e.to_string(), trace_id: None } }
    fn problem(status: u16, raw: &[u8]) -> Self {
        let p: Value = serde_json::from_slice(raw).unwrap_or(Value::Null);
        let text = |k: &str| p.get(k).and_then(Value::as_str).filter(|s| !s.is_empty()).map(str::to_owned);
        Error {
            status,
            code: text("title").unwrap_or_else(|| "http_error".into()),
            message: text("detail").unwrap_or_else(|| format!("The server answered {status}.")),
            trace_id: text("traceId"),
        }
    }
}

/// Connection settings. Use a client id and secret for integrations.
#[derive(Debug, Clone, Default)]
pub struct Options {
    pub base_url: String,
    pub client_id: Option<String>,
    pub client_secret: Option<String>,
    pub user_name: Option<String>,
    pub password: Option<String>,
    /// A token you already have. It is not renewed.
    pub token: Option<String>,
    /// Default 3. Zero disables retries.
    pub max_retries: Option<u32>,
}

impl Options {
    /// An integration signing in with an API client.
    pub fn client(base_url: &str, client_id: &str, client_secret: &str) -> Self {
        Options { base_url: base_url.into(), client_id: Some(client_id.into()), client_secret: Some(client_secret.into()), ..Default::default() }
    }
    /// A person signing in with user name and password.
    pub fn user(base_url: &str, user_name: &str, password: &str) -> Self {
        Options { base_url: base_url.into(), user_name: Some(user_name.into()), password: Some(password.into()), ..Default::default() }
    }
}

/// Narrows a list. Dates are "YYYY-MM-DD".
#[derive(Debug, Clone, Default)]
pub struct ListOptions {
    pub search: Option<String>,
    pub cursor: Option<String>,
    pub from: Option<String>,
    pub to: Option<String>,
    pub take: Option<u32>,
    pub filters: Vec<(String, String)>,
}

/// One page of records. `next_cursor` is `None` on the last page.
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Page {
    pub items: Vec<Record>,
    pub next_cursor: Option<String>,
}

/// An exported file.
#[derive(Debug, Clone)]
pub struct File {
    pub name: String,
    pub content_type: String,
    pub data: Vec<u8>,
}

/// The outcome of an import. Nothing is saved when `errors` is not empty.
#[derive(Debug, Clone, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct ImportResult {
    pub rows: u32,
    pub created: u32,
    pub updated: u32,
    pub applied: bool,
    pub errors: Vec<Value>,
}

/// Limits a report. Dates are "YYYY-MM-DD"; `None` means the server's default.
#[derive(Debug, Clone, Default)]
pub struct Period {
    pub from: Option<String>,
    pub to: Option<String>,
}

struct Token {
    value: String,
    expires: Instant,
}

/// A client for one server. Cheap to share: wrap it in an `Arc`.
pub struct Client {
    o: Options,
    http: reqwest::Client,
    token: Mutex<Option<Token>>,
}

fn query(pairs: &[(&str, Option<&str>)]) -> String {
    let q: Vec<String> = pairs.iter().filter_map(|(k, v)| v.filter(|v| !v.is_empty()).map(|v| format!("{}={}", urlencoding::encode(k), urlencoding::encode(v)))).collect();
    if q.is_empty() { String::new() } else { format!("?{}", q.join("&")) }
}

impl Period {
    fn pairs(&self) -> Vec<(&str, Option<&str>)> { vec![("from", self.from.as_deref()), ("to", self.to.as_deref())] }
}

impl Client {
    /// Creates a client. No request is made until the first call.
    pub fn new(mut o: Options) -> Self {
        o.base_url = o.base_url.trim_end_matches('/').to_owned();
        let http = reqwest::Client::builder().timeout(Duration::from_secs(60)).build().expect("an HTTP client");
        Client { o, http, token: Mutex::new(None) }
    }

    pub async fn list(&self, kind: &str, o: &ListOptions) -> Result<Page, Error> {
        let take = o.take.map(|t| t.to_string());
        let mut pairs = vec![("search", o.search.as_deref()), ("cursor", o.cursor.as_deref()), ("from", o.from.as_deref()), ("to", o.to.as_deref()), ("take", take.as_deref())];
        let filters: Vec<(String, &str)> = o.filters.iter().map(|(k, v)| (format!("f.{k}"), v.as_str())).collect();
        pairs.extend(filters.iter().map(|(k, v)| (k.as_str(), Some(*v))));
        self.json(Method::GET, &format!("{kind}{}", query(&pairs)), None).await
    }

    /// Reads every page, 200 records at a time.
    pub async fn all(&self, kind: &str, o: &ListOptions) -> Result<Vec<Record>, Error> {
        let mut o = ListOptions { take: Some(200), ..o.clone() };
        let mut all = Vec::new();
        loop {
            let page = self.list(kind, &o).await?;
            all.extend(page.items);
            match page.next_cursor.filter(|c| !c.is_empty()) { Some(c) => o.cursor = Some(c), None => return Ok(all) }
        }
    }

    pub async fn get(&self, kind: &str, id: &str) -> Result<Record, Error> { self.json(Method::GET, &format!("{kind}/{id}"), None).await }

    /// Adds a record or a draft document.
    pub async fn create(&self, kind: &str, record: &impl Serialize) -> Result<Record, Error> { self.json(Method::POST, kind, Some(to_value(record)?)).await }

    /// Changes a record. Send its "version" to detect changes made by others (409 conflict).
    pub async fn update(&self, kind: &str, id: &str, record: &impl Serialize) -> Result<Record, Error> { self.json(Method::PUT, &format!("{kind}/{id}"), Some(to_value(record)?)).await }

    /// Retires master data. Documents are cancelled instead.
    pub async fn deactivate(&self, kind: &str, id: &str) -> Result<(), Error> { self.send(Method::DELETE, &format!("{kind}/{id}"), None).await.map(|_| ()) }

    /// Runs submit, approve, reject, post or cancel.
    pub async fn act(&self, kind: &str, id: &str, action: &str, reason: Option<&str>) -> Result<Record, Error> {
        self.json(Method::POST, &format!("{kind}/{id}/{action}"), Some(json!({ "reason": reason }))).await
    }

    /// Creates the next document as a draft, for example an invoice from a delivery.
    pub async fn convert(&self, kind: &str, id: &str, target: &str) -> Result<Record, Error> { self.json(Method::POST, &format!("{kind}/{id}/convert/{target}"), None).await }

    /// xlsx or csv.
    pub async fn export(&self, kind: &str, format: &str) -> Result<File, Error> { self.file(&format!("{kind}/export{}", query(&[("format", Some(format))]))).await }

    /// Loads .xlsx or .csv. Either every row is saved or none; with `dry_run` nothing is saved.
    pub async fn import(&self, kind: &str, file_name: &str, data: Vec<u8>, dry_run: bool) -> Result<ImportResult, Error> {
        let path = format!("{kind}/import?dryRun={dry_run}");
        let part = || reqwest::multipart::Form::new().part("file", reqwest::multipart::Part::bytes(data.clone()).file_name(file_name.to_owned()));
        match self.request(Method::POST, &path, Body::Form(&part)).await {
            Ok((_, raw)) => serde_json::from_slice(&raw).map_err(Error::decode),
            Err((e, raw)) if e.status == 422 => serde_json::from_slice::<ImportResult>(&raw).ok().filter(|r| !r.errors.is_empty()).ok_or(e),
            Err((e, _)) => Err(e),
        }
    }

    pub async fn report(&self, key: &str, p: &Period) -> Result<Record, Error> { self.json(Method::GET, &format!("reports/{key}{}", query(&p.pairs())), None).await }

    /// xlsx, pdf or csv.
    pub async fn export_report(&self, key: &str, format: &str, p: &Period) -> Result<File, Error> {
        let mut pairs = p.pairs();
        pairs.push(("format", Some(format)));
        self.file(&format!("reports/{key}/export{}", query(&pairs))).await
    }

    pub async fn dashboard(&self, key: &str, p: &Period) -> Result<Record, Error> { self.json(Method::GET, &format!("dashboards/{key}{}", query(&p.pairs())), None).await }

    /// pdf or xlsx.
    pub async fn export_dashboard(&self, key: &str, format: &str, p: &Period) -> Result<File, Error> {
        let mut pairs = p.pairs();
        pairs.push(("format", Some(format)));
        self.file(&format!("dashboards/{key}/export{}", query(&pairs))).await
    }

    /// Runs a function of the ERP or of a plugin.
    pub async fn call<T: DeserializeOwned>(&self, function: &str, input: &impl Serialize) -> Result<T, Error> {
        self.json(Method::POST, &format!("functions/{}", urlencoding::encode(function)), Some(to_value(input)?)).await
    }

    /// Calls any endpoint under /api/v1 and decodes the JSON answer.
    pub async fn json<T: DeserializeOwned>(&self, method: Method, path: &str, body: Option<Value>) -> Result<T, Error> {
        let (_, raw) = self.send(method, path, body).await?;
        serde_json::from_slice(if raw.is_empty() { b"null" } else { &raw }).map_err(Error::decode)
    }

    async fn file(&self, path: &str) -> Result<File, Error> {
        let (headers, data) = self.send(Method::GET, path, None).await?;
        let text = |h: header::HeaderName| headers.get(h).and_then(|v| v.to_str().ok()).unwrap_or("").to_owned();
        let disposition = text(header::CONTENT_DISPOSITION);
        let name = disposition.split(';').map(str::trim).find_map(|p| p.strip_prefix("filename=")).map(|n| n.trim_matches('"').to_owned()).unwrap_or_else(|| "export".into());
        Ok(File { name, content_type: text(header::CONTENT_TYPE), data })
    }

    async fn send(&self, method: Method, path: &str, body: Option<Value>) -> Result<(header::HeaderMap, Vec<u8>), Error> {
        self.request(method, path, match &body { Some(v) => Body::Json(v), None => Body::None }).await.map_err(|(e, _)| e)
    }

    async fn request(&self, method: Method, path: &str, body: Body<'_>) -> Result<(header::HeaderMap, Vec<u8>), (Error, Vec<u8>)> {
        // Every POST carries a key, so a retry after a lost answer cannot create a second record.
        let key = (method == Method::POST).then(|| {
            let mut b = [0u8; 16];
            getrandom::getrandom(&mut b).expect("random bytes");
            b.iter().map(|x| format!("{x:02x}")).collect::<String>()
        });
        let retries = self.o.max_retries.unwrap_or(3);
        let mut renewed = false;
        let mut attempt = 0u32;
        loop {
            let token = self.auth().await.map_err(|e| (e, Vec::new()))?;
            let mut req = self.http.request(method.clone(), format!("{}/api/v1/{}", self.o.base_url, path)).bearer_auth(&token);
            if let Some(k) = &key { req = req.header("Idempotency-Key", k); }
            req = match &body { Body::Json(v) => req.json(v), Body::Form(make) => req.multipart(make()), Body::None => req };
            let mut wait = Duration::from_millis(250 << attempt.min(6));
            match req.send().await {
                Ok(res) => {
                    let status = res.status();
                    let headers = res.headers().clone();
                    let raw = res.bytes().await.map(|b| b.to_vec());
                    match raw {
                        Ok(raw) if status.is_success() => return Ok((headers, raw)),
                        Ok(_) if status == StatusCode::UNAUTHORIZED && !renewed && self.o.token.is_none() => {
                            renewed = true;
                            *self.token.lock().await = None;
                            continue;
                        }
                        Ok(raw) if attempt >= retries || !matches!(status.as_u16(), 429 | 502 | 503 | 504) => return Err((Error::problem(status.as_u16(), &raw), raw)),
                        Ok(_) => {
                            if let Some(s) = headers.get(header::RETRY_AFTER).and_then(|v| v.to_str().ok()).and_then(|v| v.parse::<u64>().ok()) { wait = Duration::from_secs(s); }
                        }
                        Err(e) if attempt >= retries => return Err((Error::network(e), Vec::new())),
                        Err(_) => {}
                    }
                }
                Err(e) if attempt >= retries => return Err((Error::network(e), Vec::new())),
                Err(_) => {}
            }
            attempt += 1;
            tokio::time::sleep(wait).await;
        }
    }

    async fn auth(&self) -> Result<String, Error> {
        if let Some(t) = &self.o.token { return Ok(t.clone()); }
        let mut slot = self.token.lock().await;
        if let Some(t) = slot.as_ref().filter(|t| Instant::now() < t.expires) { return Ok(t.value.clone()); }
        let input = match (&self.o.client_id, &self.o.client_secret) {
            (Some(id), Some(secret)) => json!({ "grantType": "client_credentials", "clientId": id, "clientSecret": secret }),
            _ => json!({ "grantType": "password", "userName": self.o.user_name, "password": self.o.password }),
        };
        let res = self.http.post(format!("{}/api/token", self.o.base_url)).json(&input).send().await.map_err(Error::network)?;
        match res.status() {
            StatusCode::OK => {}
            StatusCode::TOO_MANY_REQUESTS => return Err(Error { status: 429, code: "too_many_requests".into(), message: "Too many sign-ins. Wait a minute and try again.".into(), trace_id: None }),
            s => return Err(Error { status: s.as_u16(), code: "unauthorized".into(), message: "Sign-in failed. Check the credentials.".into(), trace_id: None }),
        }
        #[derive(Deserialize)]
        #[serde(rename_all = "camelCase")]
        struct Answer { access_token: String, expires_in: u64 }
        let a: Answer = res.json().await.map_err(Error::decode)?;
        let value = a.access_token.clone();
        *slot = Some(Token { value: a.access_token, expires: Instant::now() + Duration::from_secs(a.expires_in.saturating_sub(60)) });
        Ok(value)
    }
}

enum Body<'a> {
    None,
    Json(&'a Value),
    Form(&'a dyn Fn() -> reqwest::multipart::Form),
}

fn to_value(v: &impl Serialize) -> Result<Value, Error> { serde_json::to_value(v).map_err(Error::decode) }
