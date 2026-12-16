# bagus-erp

JavaScript and TypeScript client for [Bagus ERP](../../README.md). No dependencies, Node 18 or later.

```ts
import { BagusClient } from "bagus-erp";
const erp = new BagusClient({ baseUrl: "https://erp.example.com", clientId, clientSecret });
const { items } = await erp.list("partners", { search: "jakarta" });
```

More in the [API guide](../../docs/en/api-and-sdks.md) · [Panduan API](../../docs/id/api-and-sdks.md). Test with `BAGUS_URL=http://localhost:5080 npm test` against a demo server.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
