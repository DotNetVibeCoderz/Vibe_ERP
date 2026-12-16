# BagusApp

Lists the posted sales invoices of the last 30 days. Change it into your own job.

1. In the ERP, open **Administration > Users and roles** and create an API client. Give its role only the permissions this program needs (`sales.sales-invoices.read`).
2. Set `BAGUS_URL`, `BAGUS_CLIENT_ID` and `BAGUS_CLIENT_SECRET` in the environment. `.env.example` shows the names. Keep the secret out of source control.
3. Run `python -m pip install -r requirements.txt`, then `python main.py`.
