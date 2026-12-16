# Administration

## Users, roles and API clients

Open **Administration > Users and roles**.

- A **role** is a set of permissions. Names follow `{module}.{record}.{action}`, for example `sales.sales-orders.approve`. `*` matches the rest, so `sales.*` covers all of sales.
- A role can also have an **approval limit**: the largest amount its members may approve.
- A **user** has one or more roles and the companies, and optionally the branch, they may work in.
- An **API client** is for another system. Its secret is shown once. Give it a role with only what it needs.

You can only hand out rights that you hold yourself. After several wrong passwords an account is locked for a while. A change of rights takes effect within seconds.

The standard roles are Administrator, Director, Finance Manager, Accountant, Sales Manager, Sales, Purchasing, Warehouse, Production, HR Manager, Cashier and Auditor.

## Second factor (two-step sign-in)

Each person turns it on under **Settings > Second factor**, in the menu under their name: scan the code with an authenticator app, confirm one code, and keep the recovery codes somewhere safe. Each recovery code works once. `Security:RequireMfa` makes it compulsory. If someone loses their phone and codes, reset it for them under **Users and roles**; the reset is recorded in the audit trail.

## Scheduled reports

**Administration > Scheduled reports** sends a report by e-mail every day, week or month. The report runs with the rights of the person who made the schedule, so it stops when that person loses access. To try it at once, call `POST /api/v1/report-schedules/{id}/run`. E-mail must be [configured](configuration.md#e-mail).

## Approval rules

**Administration > Approval rules** decides who approves what. A rule has a document type, a minimum amount, a level and a role. A document passes the levels in order. Without a matching rule, a submitted document is approved at once. By default authors cannot approve their own documents.

![Approvals](../images/approvals-en.png)

## Business parameters

**Settings > Business rules**, in the menu under your name, holds values such as the purchase price tolerance and the BPJS rates. Each value has a start date. Older transactions keep the value of their own date, so never overwrite history to change today's rule.

## Adding fields and record types

- **Entity designer** adds fields to existing records, and creates new record types with their own list, form, API, validation rule and formulas.
- Formulas can read the record's fields and call a small list of functions. They cannot reach files, the network or other data. Example: `to - from`, or a rule such as `qty * price > 1000000`.

## Closing a period

**Finance > Period closing** closes a month. A closed period refuses every posting, from every channel. Run depreciation first. Reopening is possible with the permission and is recorded.

## Audit trail

Every change is recorded with who, when, and the old and new values. Entries are linked by hashes, so **Check integrity** under **Administration > Audit trail** detects altered or removed entries. Verification finds tampering; it does not prevent someone with full database access from rewriting the whole chain. For that, copy the latest hash to a place outside the database regularly.

## Webhooks

**Administration > Webhooks** sends events to another system. The event pattern is a name such as `sales-invoices.posted`, or a prefix such as `sales-*`. A failed delivery is repeated with growing pauses, eight times in total, and then set aside. See [API and SDKs](api-and-sdks.md#webhooks) for the signature.

## Languages and appearance

Screens are available in Indonesian and English. Company colour, corner style and density are under **Settings > Appearance**. A plugin or a translation record can replace any text.
