from datetime import date, timedelta

from erp import erp

today = date.today()
total = 0.0
for invoice in erp.all("sales-invoices", from_=today - timedelta(days=30), to=today, filters={"status": "Posted"}):
    total += invoice["total"]
    print(invoice["docNo"], invoice["date"], f"{invoice['total']:18,.2f}")
print(f"Total: {total:,.2f}")
