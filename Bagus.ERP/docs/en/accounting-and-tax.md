# Accounting and tax

> All rates and tables are starting values. Have a tax consultant check them before you file anything.

## What posting records

| Document | Debit | Credit |
| --- | --- | --- |
| Goods receipt | 1310 Inventory | 2120 Goods received, not invoiced |
| Purchase invoice | 2120 and 1410 Input VAT | 2110 Payables |
| Delivery | 5110 Cost of goods sold | 1310 Inventory |
| Sales invoice | 1210 Receivables | 4110/4120 Revenue and 2210 Output VAT |
| Payment received | Cash or bank, and 1420 if the customer withheld tax | 1210 Receivables |
| Payment made | 2110 Payables | Cash or bank, and 2230 for tax you withheld |
| Work order, materials | 1320 Work in process | 1310 Inventory, and 5140 for conversion cost |
| Work order, finished item | 1310 Inventory | 1320 Work in process |
| Sales return | 1310 Inventory, at the cost of the delivery | 5110 Cost of goods sold |
| Credit note | 4110/4120 Revenue and 2210 Output VAT | 1210 Receivables. What exceeds the open amount becomes a payable to the customer |
| Purchase return | 2120 Goods received, not invoiced | 1310 Inventory; a difference in cost goes to 5120 |
| Debit note | 2110 Payables. What exceeds the open amount becomes a claim on the supplier | 2120 or expense, and 1410 Input VAT |
| Depreciation | 6310 Depreciation | Accumulated depreciation |
| Payroll | 6110, 6120 Expense | 2310, 2220, 2320 Liabilities |

Accounts are found by a **system key** on the account, not by number, so you can renumber the chart. A price difference between receipt and invoice goes to 5120. Payments without an invoice are booked as advances. Differences in exchange rate are booked when a foreign currency invoice is paid. Open foreign balances are not revalued at month end yet.

Every journal balances, belongs to an open period and cannot be changed after posting. Corrections are reversing journals.

## Stock cost

Each item uses moving average or FIFO. Stock cannot become negative: a delivery that needs more than is available is refused as a whole, also when several people post at the same moment.

## VAT (PPN)

| Code | Rule from 1 January 2025 | Transaction code |
| --- | --- | --- |
| `PPN` | 12% of 11/12 of the price, 11% in effect | 04 |
| `PPN-MEWAH` | 12% of the price | 01 |
| `PPN-EKSPOR` | 0% | |
| `NON-PPN` | None | 08 |

Open **Finance > Tax rules** to see the lines. To apply a new rate, **add a line** with its start date. The document's date decides which line counts. Never edit an old line: past documents would no longer match their filing. Credit and debit notes use the rule of the date of the original invoice.

PPnBM (luxury goods sales tax) is not calculated.

## Withholding tax

`PPH23` (2%) and `PPH4-2` (10%) are entered on the payment and booked as a liability; tax that customers withhold from you becomes prepaid tax. Withholding slips (bukti potong) are not produced yet.

## PPh 21 and BPJS

Monthly PPh 21 uses the average effective rates (TER A, B and C) by family status. December, or an employee's last month, is recalculated over the year with Article 17. Employees without an NPWP are not handled separately, so check them by hand. BPJS rates and wage ceilings are parameters with a start date.

## e-Faktur

**Indonesian localization > e-Faktur** creates an XML file of the posted sales invoices of a period for import into Coretax. The file follows the published structure, but has not been validated against the official schema or imported into Coretax. Try it with a few invoices first.

## Financial reports

Profit and loss, balance sheet, cash flow, changes in equity, trial balance, general ledger, aging, and a fiscal reconciliation. Book corrections for the tax return as journals in the **Fiscal** book: the reconciliation shows commercial, correction and fiscal figures side by side, and the commercial reports stay unchanged. A consolidated trial balance adds up companies; transactions between companies must be eliminated with a journal.

## Closing a month

1. Post or cancel open documents.
2. Reconcile the bank statements.
3. Run depreciation and payroll.
4. Check that inventory in the stock valuation equals account 1310, and the agings equal 1210 and 2110.
5. Close the period.
