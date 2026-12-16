# bagus-erp

Python client for Bagus ERP. No dependencies, Python 3.9 or later.

```python
from bagus_erp import BagusClient
erp = BagusClient("https://erp.example.com", client_id="...", client_secret="...")
for partner in erp.all("partners", search="jakarta"):
    print(partner["code"], partner["name"])
```

Test with `BAGUS_URL=http://localhost:5080 python -m unittest discover -s tests` against a demo server.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
