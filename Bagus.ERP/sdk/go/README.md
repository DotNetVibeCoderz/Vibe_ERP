# bagus

Go client for Bagus ERP. No dependencies, Go 1.23 or later.

```go
erp := bagus.New(bagus.Options{BaseURL: "https://erp.example.com", ClientID: id, ClientSecret: secret})
page, err := erp.List(ctx, "partners", bagus.ListOptions{Search: "jakarta"})
```

Test with `BAGUS_URL=http://localhost:5080 go test ./...` against a demo server.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
