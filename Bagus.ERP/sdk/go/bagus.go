// Package bagus is a client for the Bagus ERP API. It uses only the standard library.
package bagus

import (
	"bytes"
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"iter"
	"mime"
	"mime/multipart"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"sync"
	"time"
)

// Record is one master record or document, with field names as in the API.
type Record map[string]any

// ID returns the record's id.
func (r Record) ID() string { s, _ := r["id"].(string); return s }

// Error is a refused request. Code is stable; Message is for people.
type Error struct {
	Status  int
	Code    string
	Message string
	TraceID string
}

func (e *Error) Error() string { return fmt.Sprintf("bagus: %d %s: %s", e.Status, e.Code, e.Message) }

// Options holds the connection settings. Use ClientID and ClientSecret for integrations.
type Options struct {
	BaseURL                string
	ClientID, ClientSecret string
	UserName, Password     string
	Token                  string // A token you already have. It is not renewed.
	MaxRetries             int    // Default 3. Negative disables retries.
	HTTPClient             *http.Client
}

// Client is safe for concurrent use.
type Client struct {
	o       Options
	mu      sync.Mutex
	token   string
	expires time.Time
}

// New creates a client. No request is made until the first call.
func New(o Options) *Client {
	o.BaseURL = strings.TrimRight(o.BaseURL, "/")
	if o.HTTPClient == nil {
		o.HTTPClient = &http.Client{Timeout: 60 * time.Second}
	}
	if o.MaxRetries == 0 {
		o.MaxRetries = 3
	}
	return &Client{o: o, token: o.Token}
}

// ListOptions narrows a list. From and To are "YYYY-MM-DD".
type ListOptions struct {
	Search, Cursor, From, To string
	Take                     int
	Filters                  map[string]string
}

// Page is one page of records. NextCursor is empty on the last page.
type Page struct {
	Items      []Record `json:"items"`
	NextCursor string   `json:"nextCursor"`
}

// File is an exported file.
type File struct {
	Name, ContentType string
	Data              []byte
}

// ImportResult describes an import. Nothing is saved when Errors is not empty.
type ImportResult struct {
	Rows, Created, Updated int
	Applied                bool
	Errors                 []map[string]any
}

// Period limits a report. Dates are "YYYY-MM-DD"; empty means the server's default.
type Period struct{ From, To string }

func (p Period) values() url.Values { return values("from", p.From, "to", p.To) }

func values(kv ...string) url.Values {
	v := url.Values{}
	for i := 0; i < len(kv); i += 2 {
		if kv[i+1] != "" {
			v.Set(kv[i], kv[i+1])
		}
	}
	return v
}

func (c *Client) List(ctx context.Context, typ string, o ListOptions) (*Page, error) {
	v := values("search", o.Search, "cursor", o.Cursor, "from", o.From, "to", o.To)
	if o.Take > 0 {
		v.Set("take", strconv.Itoa(o.Take))
	}
	for k, f := range o.Filters {
		v.Set("f."+k, f)
	}
	p := &Page{}
	return p, c.Do(ctx, http.MethodGet, typ+"?"+v.Encode(), nil, p)
}

// All reads every page as you iterate. It stops after the first error.
func (c *Client) All(ctx context.Context, typ string, o ListOptions) iter.Seq2[Record, error] {
	return func(yield func(Record, error) bool) {
		o.Take = 200
		for {
			p, err := c.List(ctx, typ, o)
			if err != nil {
				yield(nil, err)
				return
			}
			for _, r := range p.Items {
				if !yield(r, nil) {
					return
				}
			}
			if o.Cursor = p.NextCursor; o.Cursor == "" {
				return
			}
		}
	}
}

func (c *Client) record(ctx context.Context, method, path string, body any) (Record, error) {
	r := Record{}
	return r, c.Do(ctx, method, path, body, &r)
}

func (c *Client) Get(ctx context.Context, typ, id string) (Record, error) {
	return c.record(ctx, http.MethodGet, typ+"/"+id, nil)
}

// Create adds a record or a draft document.
func (c *Client) Create(ctx context.Context, typ string, record any) (Record, error) {
	return c.record(ctx, http.MethodPost, typ, record)
}

// Update changes a record. Send its "version" to detect changes made by others.
func (c *Client) Update(ctx context.Context, typ, id string, record any) (Record, error) {
	return c.record(ctx, http.MethodPut, typ+"/"+id, record)
}

// Deactivate retires master data. Documents are cancelled instead.
func (c *Client) Deactivate(ctx context.Context, typ, id string) error {
	return c.Do(ctx, http.MethodDelete, typ+"/"+id, nil, nil)
}

// Act runs submit, approve, reject, post or cancel.
func (c *Client) Act(ctx context.Context, typ, id, action, reason string) (Record, error) {
	return c.record(ctx, http.MethodPost, typ+"/"+id+"/"+action, map[string]string{"reason": reason})
}

// Convert creates the next document as a draft, for example an invoice from a delivery.
func (c *Client) Convert(ctx context.Context, typ, id, target string) (Record, error) {
	return c.record(ctx, http.MethodPost, typ+"/"+id+"/convert/"+target, nil)
}

func (c *Client) Export(ctx context.Context, typ, format string) (*File, error) {
	return c.file(ctx, typ+"/export?"+values("format", format).Encode())
}

// Import loads .xlsx or .csv. Either every row is saved or none; with dryRun nothing is saved.
func (c *Client) Import(ctx context.Context, typ, fileName string, data []byte, dryRun bool) (*ImportResult, error) {
	var b bytes.Buffer
	w := multipart.NewWriter(&b)
	f, err := w.CreateFormFile("file", fileName)
	if err != nil {
		return nil, err
	}
	f.Write(data)
	w.Close()
	_, raw, status, err := c.send(ctx, http.MethodPost, fmt.Sprintf("%s/import?dryRun=%t", typ, dryRun), b.Bytes(), w.FormDataContentType())
	if err != nil && status != http.StatusUnprocessableEntity {
		return nil, err
	}
	r := &ImportResult{}
	if e := json.Unmarshal(raw, r); e != nil || (err != nil && r.Errors == nil) {
		return nil, err
	}
	return r, nil
}

func (c *Client) Report(ctx context.Context, key string, p Period) (Record, error) {
	return c.record(ctx, http.MethodGet, "reports/"+key+"?"+p.values().Encode(), nil)
}

// ExportReport returns xlsx, pdf or csv.
func (c *Client) ExportReport(ctx context.Context, key, format string, p Period) (*File, error) {
	v := p.values()
	v.Set("format", format)
	return c.file(ctx, "reports/"+key+"/export?"+v.Encode())
}

func (c *Client) Dashboard(ctx context.Context, key string, p Period) (Record, error) {
	return c.record(ctx, http.MethodGet, "dashboards/"+key+"?"+p.values().Encode(), nil)
}

// ExportDashboard returns pdf or xlsx.
func (c *Client) ExportDashboard(ctx context.Context, key, format string, p Period) (*File, error) {
	v := p.values()
	v.Set("format", format)
	return c.file(ctx, "dashboards/"+key+"/export?"+v.Encode())
}

// Call runs a function of the ERP or of a plugin and decodes its result into out, which may be nil.
func (c *Client) Call(ctx context.Context, function string, input, out any) error {
	if input == nil {
		input = struct{}{}
	}
	return c.Do(ctx, http.MethodPost, "functions/"+url.PathEscape(function), input, out)
}

// Do calls any endpoint under /api/v1 and decodes the JSON answer into out.
func (c *Client) Do(ctx context.Context, method, path string, body, out any) error {
	var data []byte
	if body != nil {
		var err error
		if data, err = json.Marshal(body); err != nil {
			return err
		}
	}
	_, raw, _, err := c.send(ctx, method, path, data, "application/json")
	if err != nil || out == nil || len(raw) == 0 {
		return err
	}
	return json.Unmarshal(raw, out)
}

func (c *Client) file(ctx context.Context, path string) (*File, error) {
	h, raw, _, err := c.send(ctx, http.MethodGet, path, nil, "")
	if err != nil {
		return nil, err
	}
	f := &File{Name: "export", ContentType: h.Get("Content-Type"), Data: raw}
	if _, p, e := mime.ParseMediaType(h.Get("Content-Disposition")); e == nil && p["filename"] != "" {
		f.Name = p["filename"]
	}
	return f, nil
}

func (c *Client) send(ctx context.Context, method, path string, body []byte, contentType string) (http.Header, []byte, int, error) {
	// Every POST carries a key, so a retry after a lost response cannot create a second record.
	key := ""
	if method == http.MethodPost {
		b := make([]byte, 16)
		rand.Read(b)
		key = hex.EncodeToString(b)
	}
	renewed := false
	for attempt := 0; ; attempt++ {
		token, err := c.auth(ctx)
		if err != nil {
			return nil, nil, 0, err
		}
		req, err := http.NewRequestWithContext(ctx, method, c.o.BaseURL+"/api/v1/"+path, bytes.NewReader(body))
		if err != nil {
			return nil, nil, 0, err
		}
		req.Header.Set("Authorization", "Bearer "+token)
		if key != "" {
			req.Header.Set("Idempotency-Key", key)
		}
		if body != nil {
			req.Header.Set("Content-Type", contentType)
		}
		wait := time.Duration(250<<attempt) * time.Millisecond
		res, err := c.o.HTTPClient.Do(req)
		if err == nil {
			raw, readErr := io.ReadAll(res.Body)
			res.Body.Close()
			s := res.StatusCode
			switch {
			case s < 300 && readErr == nil:
				return res.Header, raw, s, nil
			case s == http.StatusUnauthorized && !renewed && c.o.Token == "":
				renewed = true
				attempt--
				c.mu.Lock()
				c.expires = time.Time{}
				c.mu.Unlock()
				continue
			case s >= 300 && (attempt >= c.o.MaxRetries || (s != 429 && s != 502 && s != 503 && s != 504)):
				return nil, raw, s, problem(s, raw)
			}
			if n, e := strconv.Atoi(res.Header.Get("Retry-After")); e == nil {
				wait = time.Duration(n) * time.Second
			}
			err = readErr
		}
		if err != nil && attempt >= c.o.MaxRetries {
			return nil, nil, 0, err
		}
		select {
		case <-ctx.Done():
			return nil, nil, 0, ctx.Err()
		case <-time.After(wait):
		}
	}
}

func problem(status int, raw []byte) *Error {
	var p struct{ Title, Detail, TraceID string }
	json.Unmarshal(raw, &p)
	if p.Title == "" {
		p.Title = "http_error"
	}
	if p.Detail == "" {
		p.Detail = fmt.Sprintf("The server answered %d.", status)
	}
	return &Error{status, p.Title, p.Detail, p.TraceID}
}

func (c *Client) auth(ctx context.Context) (string, error) {
	if c.o.Token != "" {
		return c.o.Token, nil
	}
	c.mu.Lock()
	defer c.mu.Unlock()
	if time.Now().Before(c.expires) {
		return c.token, nil
	}
	in := map[string]string{"grantType": "password", "userName": c.o.UserName, "password": c.o.Password}
	if c.o.ClientID != "" {
		in = map[string]string{"grantType": "client_credentials", "clientId": c.o.ClientID, "clientSecret": c.o.ClientSecret}
	}
	body, _ := json.Marshal(in)
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, c.o.BaseURL+"/api/token", bytes.NewReader(body))
	if err != nil {
		return "", err
	}
	req.Header.Set("Content-Type", "application/json")
	res, err := c.o.HTTPClient.Do(req)
	if err != nil {
		return "", err
	}
	defer res.Body.Close()
	if res.StatusCode != http.StatusOK {
		if res.StatusCode == http.StatusTooManyRequests {
			return "", &Error{res.StatusCode, "too_many_requests", "Too many sign-ins. Wait a minute and try again.", ""}
		}
		return "", &Error{res.StatusCode, "unauthorized", "Sign-in failed. Check the credentials.", ""}
	}
	var t struct {
		AccessToken string
		ExpiresIn   int
	}
	if err := json.NewDecoder(res.Body).Decode(&t); err != nil {
		return "", err
	}
	c.token, c.expires = t.AccessToken, time.Now().Add(time.Duration(t.ExpiresIn-60)*time.Second)
	return c.token, nil
}
