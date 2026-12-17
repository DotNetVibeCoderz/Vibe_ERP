# Getting started

## Run the demo

Install the .NET 10 SDK, then:

```bash
dotnet run --project src/Host/BagusErp.Web --launch-profile demo
```

The first start creates a SQLite database with sample data in `src/Host/BagusErp.Web/App_Data`, which takes a few seconds. Open <http://localhost:5080>. Demo users are listed in the [README](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/README.md#try-it-from-the-source). To start over, stop the program and delete `App_Data`.

## A five-minute tour

1. Sign in as `sales`. Open **Sales > Sales orders > New**, choose a customer, add an item and save. The document is a draft.
2. Choose **Submit**. Small orders are approved at once; larger ones wait for a manager.
3. Sign in as `gudang` and open the order. **Create delivery** makes a draft with the open quantities. Submit and post it. Stock goes down and the cost of goods is booked.
4. Sign in as `akuntan`, open the delivery and create the invoice. Post it. Receivables, revenue and VAT are booked.
5. Open the invoice's **History** tab to see who did what.

## Start with your own company

Use PostgreSQL or SQL Server and turn demo mode off:

```bash
export ASPNETCORE_ENVIRONMENT=Production
export Database__Provider=PostgreSql
export ConnectionStrings__Default="Host=localhost;Database=bagus;Username=bagus;Password=..."
export Setup__CompanyName="PT Maju Bersama"
export Setup__AdminPassword="a long first password"
dotnet run --project src/Host/BagusErp.Web --no-launch-profile
```

The first start creates the tables, the Indonesian chart of accounts, the tax rules, the standard roles and the user `admin`. Without `Setup__AdminPassword` a random password is written to the log once.

In production the sign-in cookie needs HTTPS. Put a reverse proxy in front, as described in [Deployment](deployment.md).

Next steps, in this order:

1. Change the administrator's password under **Settings**, in the menu under your name.
2. Complete the company's name, address and NPWP under **Administration > Companies**.
3. Have an accountant check the chart of accounts and a tax consultant check the tax rules.
4. Import partners, items and warehouses from Excel ([how](user-guide.md#import-and-export)).
5. Enter opening balances as a journal and opening stock as a stock count.
6. Create users and give each the smallest role that fits ([Administration](administration.md)).
