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
- The printer icon opens a page to print, and **Download PDF** for a file in the standard layout. With a [print template](#print-templates) you choose how it looks.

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

- **Calendar**: choose **Calendar by …** to see the records on the days of a date field. Filters keep working.
- **Views**: choose **Views > Save this view** to keep the search, filters, order, grouping and calendar under a name. A view can open by itself when you go to the list. With the permission `platform.views.share` you can save one for everybody.

**Export** uses the same search, filters and order.

## Import and export

![Item list](../images/list-en.png)

Every master data list has **Export** and **Import** (you need the permission).

1. Choose **Import** and download the template. It lists the columns, required fields and allowed values.
2. Fill it in. `Code` identifies the record: a known code is updated, a new code is created. Columns you leave out are not changed.
3. Choose the file, `.xlsx` or `.csv`. It is checked first, without saving, and you see how many records are new and updated.
4. Choose **Import rows**. Either every row is saved or none. Errors name the row and what to correct.

CSV files may use a comma or a semicolon, and are read as UTF-8.

## Serial numbers and extra costs

- Switch on **Serial numbers** for an item, and every receipt, delivery, transfer and return asks for one number per unit. Separate them with a comma or a new line, or write a range: `SN001..SN020`. **Inventory > Serial numbers** shows where each unit is.
- Freight, duty and insurance: make a **Landed cost** and choose the goods receipts. The cost is shared by value or quantity and raises the stock value. The part for goods already sold goes to cost of goods sold.

## Production schedule

**Manufacturing > Production schedule** plans the open work orders over the hours each work center has, most urgent first. **Save these dates** writes the planned dates to the orders. Weekends are skipped; public holidays are not.

## Sales commission

1. Under **Salespeople**, enter the percentage and when it is earned: when the invoice is posted or when it is paid. With a user name, new documents of that user get the salesperson by themselves. With a partner, the commission becomes a bill you can pay.
2. Make a **Sales commission** document. It lists every invoice that had none yet. You may change the rate of a line; lines come back when you remove them, so enter 0% to pay nothing.
3. Post it. A later credit note takes its share back in the next run.

## Print templates

**Administration > Print templates** holds your own layouts, in HTML with placeholders such as `{{ doc.docNo }}`. Choose a document type to start from a working example, and see the result with a real document next to it. `{{ words raw.total }}` writes an amount in words. One template per type can be the standard. Templates cannot run scripts or load anything from outside; put a logo in as a `data:` address.

## Selling more

- **Payment terms** split an invoice into instalments, such as 30% now and 70% after 60 days. Give one to a customer or supplier, or choose it on the document. Each instalment has its own due date in the agings. A credit note reduces the last instalments first.
- **Promotions** give a discount on an item, a category or everything, for a period and from a minimum quantity. A discount typed in by hand stays. With a coupon code the promotion is given only to documents that carry the code; **Uses allowed** limits how many invoices may use it.
- **Sales contracts** agree prices and quantities for a period. **Order from the contract** makes an order with the agreed prices; orders cannot exceed what is left.
- **Bundles**: an item of type *Bundle* lists its parts. Delivering it takes the parts out of stock; a return brings them back.
- **Territories** group customers and can name a salesperson, who is then filled in on their documents. **Sales targets** set net sales per salesperson or territory for a period; the report *Sales against targets* shows how far each is.
- **Recurring documents**: on any document choose **Repeat** to make a copy every few days, weeks, months or years, until a date. A monthly invoice with an end date is a subscription. When a copy cannot be made, the schedule stops and its owner is told why.
- **Payment requests** send a customer a link to pay an invoice. The link shows the amount and how to transfer. A payment service can confirm the payment, which books the receipt at once (see the configuration).

## Cashier shifts

A cashier opens a shift with the cash in the drawer. Sales at the point of sale count for the open shift of that cashier and cash account. At the end, enter the cash counted and post the shift: the difference goes to account 6250. Set the parameter `sales.pos.require-shift` to `true` to refuse sales without an open shift.

## Employees' expenses

A **cash advance** gives an employee money for costs to come. An **expense claim** lists what was spent, with the receipts as files; it uses the advance first, and the rest is paid from the account you choose or owed to the employee (2350). The costs count for the cost center of the employee unless a line names another one.

## Stock and warehouse

- **Batches** with an expiry date: enter it on the goods receipt. A delivery without a batch takes the batches that expire first, and never an expired one. **Inventory > Batches** lists them.
- **Units**: under *Units of items*, give an item more units, such as a box of 24 pieces. Documents can then use the unit; prices and quantities on the line are in that unit and stock counts in the base unit.
- **Variants**: on an item, **Make variants** with one attribute per line, such as `Size: S, M, L`. Every combination that does not exist yet becomes an item with the prices of the original.
- **Reservations**: with the parameter `sales.reserve-stock` set to `true`, a posted sales order sets its stock aside. Other deliveries cannot take it; the order's own deliveries use it. *Stock free to promise* shows what is left.
- The *Pick list* lists what to take for deliveries that are not posted yet, and the *Put-away list* where received goods go, both in the order of a walk past the storage bins.
- Deliveries have a **carrier**, a tracking number, packages and weight.
- **Barcode screen** (Inventory > Barcode screen): count stock on a phone or with a scanner, including box barcodes of item units, and save it as a draft stock count.
- **Drop shipping**: on a posted sales order, *Drop ship from a supplier* makes the purchase order; *The supplier delivered* on that order posts the delivery without stock; its invoice is the cost of the sale.
- **Subcontracting**: a work order with a subcontractor takes the materials from the warehouse at their site; its fee becomes their bill.
- **Shop floor**: operations of released work orders per work center, started, paused and finished with the hours worked. **Engineering changes** replace the materials of a bill and keep the old revision. The **master production schedule** adds planned quantities that MRP counts.

## Production and maintenance

- A bill of materials line can be a **by-product**, such as sawdust, which comes out of production and takes a share of the cost. **Disassemble** on a work order takes finished items apart into their materials.
- **Equipment** with an interval gets a draft preventive maintenance order three days before it is due. Posting an order issues the spare parts and moves the next date. The hours down are kept on the order.
- A failed quality inspection opens a **non-conformance**. It closes only when its cause and what prevents it are written down.
- *Quotation comparison* puts the quotations of one requisition side by side and marks the lowest; the vendor evaluation shows returns and prices above the order.

## People

- **Pay components** add allowances or deductions per employee and period; earnings can be taxable or not. **Employee loans** are paid out from cash and deducted from the salary each month until repaid.
- **With THR** on a payroll run pays the religious holiday allowance with that month: a month's wage after twelve months of service, a twelfth for each whole month before. It is taxed with the month.
- **Shifts** and their assignments record working hours. With the parameter `hr.overtime-needs-approval`, payroll pays only overtime that an approved **overtime request** covers. `hr.leave-carry-over-days` carries unused leave into the next year.
- **Recruitment**: job openings and applicants by stage; **Hire** makes the applicant an employee with the salary of the opening and starts the onboarding checklist. **Onboarding and exit** checklists post only when every task is done; an exit sets the last day.
- **Appraisals** score weighted goals; **training** gives its skill to those who pass.
- **My page** shows an employee their leave, payslips and requests, and lets them ask for leave and overtime. Enter the user name on the employee and give the role `hr.self.use`.

## Service

- **Service levels** set, per priority and optionally per customer, within how many hours a ticket is answered and solved. Tickets show their deadlines and whether they are late; *Service levels reached* sums it up. Hours are calendar hours.
- **Appointments** cannot overlap for one person. **Service visits** record the work at the customer and can close the ticket. *Planned hours per person* shows the next two weeks.
- An item with **Warranty (months)** gets a warranty per serial number when it is delivered.
- **Vehicles** collect their costs (fuel, service, toll), booked from cash; *Vehicle costs* shows the cost per kilometre.
- **Rentals** lend items for a daily rate, as far as the warehouse has them free; **Take back and invoice** drafts the invoice for the days used.
- **Signatures**: on any document, **Ask for a signature** gives a link. The signer sees the document, draws a signature and signs; the hash of the document is kept, and a link to a document that changed afterwards refuses to sign. This is an electronic signature, not a certified one (PSrE).

## Outside the company

- **Portal**: give a customer or supplier a user with the role *Customer portal* and choose their partner in *Portal for partner* (Users and roles). They see their invoices, orders and tickets, download each as PDF, pay an open invoice by link and open tickets. Suppliers see their purchase orders and confirm the delivery day. They see nothing else; the demo has the user `pelanggan`.
- **Web shop**: items marked *In the web shop* are offered in the portal at their sales price. An order arrives as a submitted sales order, priced and taxed like any other.
- **E-mail campaigns** go to partners who *accept newsletters*, optionally only customers or one city. Posting sends them, at most 5,000 at a time. Each mail ends with a link that takes the partner off the list.
- **Surveys** have rating, choice and text questions. Saving gives a link anyone can answer without signing in; *Survey results* shows the answers per question.
- **WhatsApp**: make a connection with the code `whatsapp`, the address `https://graph.facebook.com/v21.0/` and the access token as *Bearer*, and set the parameter `crm.whatsapp-phone-id` to the id of the sending number. The function *Send a WhatsApp message* then works in workflows and over the API. WhatsApp only delivers free text within 24 hours of the customer's last message.
- **Documents** keep contracts, certificates and procedures with folder, tags, partner and expiry; the files are attachments of the record, the newest first.
- **Knowledge base** (Administration): articles with simple marks (`#` heading, `-` list, `**bold**`). Published articles can be searched by staff; those for customers are meant for the portal.

## Documents and AI

- **Ask the documents** (Artificial intelligence) answers questions from published articles and from the PDF and text files of stored documents. It names the pieces it used; you only get answers from records you may read. Without a model configured the page tells you so.
- **Read an invoice** reads a supplier's invoice (a PDF with text, or a photo) into a draft purchase invoice. The supplier is found by tax number or name, the items by code or name. Check the warnings, choose what was not found, then **Create draft**. Prices written the Indonesian way (18.500) are read correctly.

## Signing in with a passkey

In **Settings > Passkeys**, add a passkey: your phone, laptop or security key asks for a fingerprint, face or PIN. Afterwards **Sign in with a passkey** on the login page needs no password. A passkey counts as two factors. Remove a passkey there when a device is lost.

## Warehouse in 3D and on the desktop

- On **3D warehouse**, the arrows walk the aisles at eye height. In a browser with a VR headset, **Enter VR** shows the warehouse around you; the trigger moves to the next aisle.
- **Bagus ERP Desktop** (Windows, macOS, Linux, from the release) signs in to the server and shows the racks in 3D with live stock. Click a bin or a row to see its item. For a screen in the warehouse it can sign in by itself (`BAGUS_URL`, `BAGUS_USER`, `BAGUS_PASSWORD`).

## Dashboards and reports

- Dashboards can be exported to **PDF** or **Excel** for the period shown. The small table icon on a chart shows its figures.
- Standard reports include profit and loss, balance sheet, cash flow, changes in equity, trial balance, general ledger, receivables and payables aging, fiscal reconciliation, budget against actual, stock valuation, stock card and items to reorder. Each exports to PDF, Excel and CSV.
- **Report designer** builds your own report: pick a data source, columns, filters, groups and formulas, preview it and save it.
- **Dashboard designer** places reports on your own dashboard.

Reports show only what you may see. A shared report does not give anyone extra access.

![Balance sheet](../images/report-en.png)

## Point of sale

![Point of sale](../images/pos-en.png)

Scan a barcode or type a name, set the quantity, take the payment. One step creates the delivery, the invoice and the receipt of cash. 

### The till that works offline

![Offline till](../images/till-en.png)

**Point of sale > Till that works offline** opens a separate page for a shop with an unreliable connection. Open it once while connected; after that it starts, sells and prints without one.

- Sales made offline are kept on the device and sent when the connection returns. **Waiting to be sent** shows how many there are. Each is booked once, on its own day and at the price the customer paid.
- The server may refuse a sale, for instance because stock has run out. It stays on the list with the reason: correct the cause and choose **Try again**.
- Do not clear the browser data while sales are waiting: they exist only there. Sales older than 31 days are refused.
- It needs https (or localhost), and a currency without cents such as the rupiah.

## Assistant

![Assistant](../images/assistant-en.png)

Available when the administrator has configured a model. Ask in your own words. The assistant reads through the same permissions as you, names its sources, and never changes data by itself: it can propose a draft, which is saved only when you confirm.

- **Chats** are kept on the left, newest first, and only you see them. **New chat** starts another one; the bin icon deletes one; **Clear** removes the messages and files of the open chat but keeps it.
- **Model**: when several models are configured, pick one per chat. A model marked *text only* cannot read pictures.
- **Files**: the paper clip attaches pictures and documents (PDF, Word, Excel, PowerPoint, CSV and more), up to 10 at a time. Ask about a receipt photo, a contract or a price list; later questions in the same chat can still use them.
- **Examples** on an empty chat show what to ask; a click puts the question in the box.
- Answers show tables, code, pictures, video and audio players and links. **Copy** copies an answer as text, and each code block has its own copy button.
- **Enter** sends; **Shift+Enter** starts a new line.

## Shortcuts

| Key | Action |
| --- | --- |
| Ctrl+K | Search menus and records |
| Tab, Shift+Tab | Next and previous field |
| Esc | Close a dialog |
