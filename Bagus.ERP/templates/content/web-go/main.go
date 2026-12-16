// Command bagusapp is a public order tracking page and a webhook receiver.
package main

import (
	"cmp"
	"context"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"html/template"
	"io"
	"log"
	"net/http"
	"os"
	"strconv"
	"strings"
	"sync"
	"time"

	bagus "github.com/DotNetVibeCoderz/Vibe_ERP/Bagus.ERP/sdk/go"
)

var page = template.Must(template.New("page").Parse(`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Track your order</title><style>body{font:16px/1.5 system-ui,sans-serif;max-width:34rem;margin:12vh auto;padding:0 1rem;color:#16203a}h1{font-size:1.5rem}form{display:grid;gap:.7rem}label{display:grid;gap:.2rem}input,button{font:inherit;padding:.6rem;border:1px solid #b9c2d6;border-radius:8px}button{background:#2b59c3;color:#fff;border:0}.result{margin-top:1.4rem;padding:1rem;border-radius:8px;background:#eef2fb}</style>
<h1>Track your order</h1><form method="post"><label>Order number <input name="number" required maxlength="40"></label><label>Customer code <input name="customer" required maxlength="40"></label><button>Show status</button></form>
{{if .Searched}}<p class="result">{{with .Order}}Order <b>{{.docNo}}</b> of {{.date}}: <b>{{.status}}</b>{{else}}No order matches this number and customer code.{{end}}</p>{{end}}</html>`))

type app struct {
	erp    *bagus.Client
	secret string
	mu     sync.Mutex
	// Deliveries are repeated after a failure. Store the ids in your database when this app has more than one instance.
	seen map[string]time.Time
}

func (a *app) first(ctx context.Context, typ, field, value string) (bagus.Record, error) {
	if value == "" {
		return nil, nil
	}
	p, err := a.erp.List(ctx, typ, bagus.ListOptions{Take: 5, Filters: map[string]string{field: "=" + value}})
	if err != nil {
		return nil, err
	}
	for _, r := range p.Items {
		if s, _ := r[field].(string); strings.EqualFold(s, value) {
			return r, nil
		}
	}
	return nil, nil
}

// findOrder returns nil when the number and the customer code do not belong together. Do not tell visitors which of the two was wrong.
func (a *app) findOrder(ctx context.Context, number, customer string) (bagus.Record, error) {
	order, err := a.first(ctx, "sales-orders", "docNo", number)
	if err != nil {
		return nil, err
	}
	partner, err := a.first(ctx, "partners", "code", customer)
	if err != nil || order == nil || partner == nil || order["partnerId"] != partner["id"] {
		return nil, err
	}
	return order, nil
}

func (a *app) home(w http.ResponseWriter, r *http.Request) {
	data := struct {
		Searched bool
		Order    bagus.Record
	}{}
	if r.Method == http.MethodPost {
		r.Body = http.MaxBytesReader(w, r.Body, 2000)
		order, err := a.findOrder(r.Context(), strings.TrimSpace(r.PostFormValue("number")), strings.TrimSpace(r.PostFormValue("customer")))
		if err != nil {
			log.Print(err)
			http.Error(w, "Something went wrong. Try again later.", http.StatusInternalServerError)
			return
		}
		data.Searched, data.Order = true, order
	}
	if err := page.Execute(w, data); err != nil {
		log.Print(err)
	}
}

func (a *app) webhook(w http.ResponseWriter, r *http.Request) {
	body, err := io.ReadAll(http.MaxBytesReader(w, r.Body, 1_000_000))
	timestamp := r.Header.Get("X-Bagus-Timestamp")
	sent, bad := strconv.ParseInt(timestamp, 10, 64)
	if err != nil || bad != nil || a.secret == "" || time.Since(time.Unix(sent, 0)).Abs() > 5*time.Minute {
		w.WriteHeader(http.StatusUnauthorized)
		return
	}
	mac := hmac.New(sha256.New, []byte(a.secret))
	mac.Write([]byte(timestamp + "." + string(body)))
	if !hmac.Equal([]byte("sha256="+hex.EncodeToString(mac.Sum(nil))), []byte(r.Header.Get("X-Bagus-Signature"))) {
		w.WriteHeader(http.StatusUnauthorized)
		return
	}
	var event struct {
		ID, Type string
		Data     json.RawMessage
	}
	if json.Unmarshal(body, &event) != nil {
		w.WriteHeader(http.StatusBadRequest)
		return
	}
	a.mu.Lock()
	defer a.mu.Unlock()
	for id, at := range a.seen {
		if time.Since(at) > time.Hour {
			delete(a.seen, id)
		}
	}
	if _, known := a.seen[event.ID]; !known {
		a.seen[event.ID] = time.Now()
		log.Printf("%s %s", event.Type, event.Data)
	}
}

func main() {
	a := &app{erp: connect(), secret: os.Getenv("BAGUS_WEBHOOK_SECRET"), seen: map[string]time.Time{}}
	http.HandleFunc("/{$}", a.home)
	http.HandleFunc("POST /bagus", a.webhook)
	address := "localhost:" + cmp.Or(os.Getenv("PORT"), "5090")
	log.Print("http://" + address)
	log.Fatal(http.ListenAndServe(address, nil))
}
