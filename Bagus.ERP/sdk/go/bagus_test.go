package bagus

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"testing"
	"time"
)

// BAGUS_URL=http://localhost:5080 go test ./...
func TestRoundTrip(t *testing.T) {
	url := os.Getenv("BAGUS_URL")
	if url == "" {
		t.Skip("set BAGUS_URL")
	}
	ctx, c, code := context.Background(), New(Options{BaseURL: url, UserName: "admin", Password: "Demo12345!"}), fmt.Sprintf("GO-%d", time.Now().Unix())
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	p, err := c.Create(ctx, "partners", Record{"code": code, "name": "Dari Go", "isCustomer": true})
	must(err)
	u, err := c.Update(ctx, "partners", p.ID(), Record{"name": "Diubah", "version": p["version"]})
	must(err)
	if u["name"] != "Diubah" {
		t.Fatal(u)
	}
	var e *Error
	if _, err = c.Update(ctx, "partners", p.ID(), Record{"name": "x", "version": p["version"]}); !errors.As(err, &e) || e.Status != 409 || e.Code != "conflict" {
		t.Fatal(err)
	}
	page, err := c.List(ctx, "partners", ListOptions{Filters: map[string]string{"code": code}})
	must(err)
	if len(page.Items) != 1 {
		t.Fatal(len(page.Items))
	}
	n := 0
	for _, err := range c.All(ctx, "journals", ListOptions{}) {
		must(err)
		n++
	}
	if n <= 250 {
		t.Fatal(n)
	}
	items, err := c.List(ctx, "items", ListOptions{Search: "TG-001"})
	must(err)
	so, err := c.Create(ctx, "sales-orders", Record{"partnerId": p.ID(), "lines": []Record{{"itemId": items.Items[0].ID(), "qty": 1}}})
	must(err)
	so, err = c.Act(ctx, "sales-orders", so.ID(), "submit", "")
	must(err)
	if so["status"] == "Draft" {
		t.Fatal(so["status"])
	}
	r, err := c.Import(ctx, "partners", "p.csv", []byte("code,name\n"+code+"-2,Impor\n"), true)
	must(err)
	if r.Applied || r.Created != 1 {
		t.Fatal(r)
	}
	r, err = c.Import(ctx, "partners", "p.csv", []byte("code,name\n,Tanpa kode\n"), false)
	must(err)
	if len(r.Errors) == 0 {
		t.Fatal("expected errors")
	}
	f, err := c.ExportDashboard(ctx, "executive", "pdf", Period{})
	must(err)
	if !bytes.HasPrefix(f.Data, []byte("%PDF")) {
		t.Fatal(f.Name)
	}
	var stock struct{ Qty *float64 }
	must(c.Call(ctx, "inventory-stock-on-hand", Record{"itemCode": "TG-001"}, &stock))
	if stock.Qty == nil {
		t.Fatal("no stock")
	}
	_, err = c.Report(ctx, "trial-balance", Period{})
	must(err)
	must(c.Deactivate(ctx, "partners", p.ID()))
}

func TestRetryKeepsKeyAndRenewsToken(t *testing.T) {
	keys, tokens := []string{}, 0
	s := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/api/token" {
			tokens++
			fmt.Fprint(w, `{"accessToken":"t","expiresIn":3600}`)
			return
		}
		keys = append(keys, r.Header.Get("Idempotency-Key"))
		w.WriteHeader([]int{503, 401, 201}[len(keys)-1])
		fmt.Fprint(w, `{"id":"1"}`)
	}))
	defer s.Close()
	p, err := New(Options{BaseURL: s.URL}).Create(context.Background(), "partners", Record{})
	if err != nil || p.ID() != "1" || len(keys) != 3 || keys[0] == "" || keys[0] != keys[2] || tokens != 2 {
		t.Fatal(err, p, keys, tokens)
	}
}
