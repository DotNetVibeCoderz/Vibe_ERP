# User guide

## Finding your way

- The menu shows only what your role may open. Press **Ctrl+K** to jump to a menu, document, customer or item.
- The company name at the top left switches company. Figures, documents and stock belong to one company.
- The icons at the top right show approvals waiting for you, notifications, dark mode and language.

## Documents

![A sales order](../images/document-en.png)

Orders, invoices, payments, stock transfers and payroll all work the same way. The trail next to the number shows where the document is.

| Status | Meaning | What you can do |
| --- | --- | --- |
| Draft | Being written | Edit, submit, cancel |
| Submitted | Waiting for approval | Approve or reject, if it is your turn |
| Approved | Ready to take effect | Post |
| Posted | Journal and stock are recorded | Create the next document, cancel |
| Cancelled | No longer counts | Read only |

- You cannot approve a document you wrote, unless the administrator allows it.
- Cancelling a posted document records a reversal. The original stays visible. It is refused when later documents, such as payments, depend on it.
- The panel on the right holds **Discussion**, **Files** and **History**.
- The printer icon opens a page you can print or save as PDF.

Documents that follow each other are created with one button, with the open quantities filled in:

- Quotation → Sales order → Delivery → Sales invoice → Payment
- Requisition or request for quotation → Purchase order → Goods receipt → Purchase invoice → Payment

Goods that come back: open the delivery and choose **Sales return**, then **Credit note** on the return. For a price reduction without goods, choose **Credit note** on the invoice. Purchasing works the same way with **Purchase return** and **Debit note**. Nothing can be returned or credited twice.

A purchase invoice is compared with the order and the receipt. Quantities above what was received, or prices outside the tolerance, are refused.

## Lists

Every list, of master data and of documents, works the same way.

- **Sort**: click a column title, click again to reverse.
- **Filter**: choose **Column filters** for a field under every title. Text finds a part; `=Bandung` finds exactly that, and `=` alone finds empty ones. Numbers take `>100`, `<=50` and `10..50`. Dates have a from and a to. For a customer or item, type part of its code or name.
- **Group**: choose a column in **Group by**. You see each value with its number of records; click to open it. Dates are grouped by month.
- **Pages**: choose 25 to 250 rows per page, or **Continuous scrolling**, which loads rows while you scroll. The choice is remembered.

**Export** uses the same search, filters and order.

## Import and export

![Item list](../images/list-en.png)

Every master data list has **Export** and **Import** (you need the permission).

1. Choose **Import** and download the template. It lists the columns, required fields and allowed values.
2. Fill it in. `Code` identifies the record: a known code is updated, a new code is created. Columns you leave out are not changed.
3. Choose the file, `.xlsx` or `.csv`. It is checked first, without saving, and you see how many records are new and updated.
4. Choose **Import rows**. Either every row is saved or none. Errors name the row and what to correct.

CSV files may use a comma or a semicolon, and are read as UTF-8.

## Dashboards and reports

- Dashboards can be exported to **PDF** or **Excel** for the period shown. The small table icon on a chart shows its figures.
- Standard reports include profit and loss, balance sheet, cash flow, changes in equity, trial balance, general ledger, receivables and payables aging, fiscal reconciliation, budget against actual, stock valuation, stock card and items to reorder. Each exports to PDF, Excel and CSV.
- **Report designer** builds your own report: pick a data source, columns, filters, groups and formulas, preview it and save it.
- **Dashboard designer** places reports on your own dashboard.

Reports show only what you may see. A shared report does not give anyone extra access.

![Balance sheet](../images/report-en.png)

## Point of sale

![Point of sale](../images/pos-en.png)

Scan a barcode or type a name, set the quantity, take the payment. One step creates the delivery, the invoice and the receipt of cash. The till needs a connection; selling offline is not supported yet.

## Assistant

![Assistant](../images/assistant-en.png)

Available when the administrator has configured a model. Ask in your own words. The assistant reads through the same permissions as you, names its sources, and never changes data by itself: it can propose a draft, which is saved only when you confirm.

## Shortcuts

| Key | Action |
| --- | --- |
| Ctrl+K | Search menus and records |
| Tab, Shift+Tab | Next and previous field |
| Esc | Close a dialog |
