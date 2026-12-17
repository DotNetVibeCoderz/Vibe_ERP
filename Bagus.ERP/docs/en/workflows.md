# Workflows

A workflow runs steps on its own: after an event, on a schedule, when someone starts it, or when another system calls its address. It can ask people, wait for days, call web services and work through lists. It is drawn on a canvas, in the browser under **Administration → Workflows**, with `bagus workflow design`, or in Bagus App Generator.

A workflow acts with the current rights of the person who published it last. When that person leaves or loses a right, the workflow stops at the step that needs it.

## Starting from a ready-made workflow

**Workflows** lists six ready-made workflows: a purchase request with two approvals, a late payment reminder, completing a new customer, handing over work before leave, ordering items that run low, and orders from a web shop. Opening one makes an unsaved copy; nothing runs until it is published.

## The canvas

- Drag a step from the palette onto the canvas, or click the **+** under a step. Drag from a port to another step to connect it; click a line to remove it in the panel on the right.
- Ctrl+Z and Ctrl+Y undo and redo, Ctrl+C and Ctrl+V copy steps, **Arrange** lays everything out again. The mouse wheel scrolls, with Ctrl it zooms; `0` shows everything.
- Problems are shown while drawing, on the step and in the toolbar. A workflow with problems can be saved as a draft, not published.
- **Save** keeps a draft. **Publish** makes it the version that runs. Runs that are under way keep the version they started with.

## Steps

| Group | Step | What it does |
| --- | --- | --- |
| Flow | If | Two ways out, *yes* and *no*, by a condition such as `total > 10000000` |
| | Choose a path | One way out per value, and *otherwise* |
| | Side by side, Bring together | Several branches at the same time; *Bring together* waits for all branches that are under way |
| | For each | Repeats a branch for every line or found record, at most 500 |
| | Wait | For a period (`3 days`, `4 hours`), until a date, or for an event, with a *too late* way out |
| | Stop | Ends the whole workflow |
| People | Ask someone | A task with choices and optional questions, for user names, `role:Name` and `manager`, separated by commas, or a value such as `{user}`. `manager` is the manager, set under **Users**, of the person who started the run; for a run started by an event, of the person who made the record. One or all must answer. Reminders, a time to answer and escalation to someone else |
| | Notify | A message in the ERP, and by e-mail for people who want that |
| | Send email | To any address, with the document as PDF or a report attached if you like |
| Records | Find records, Create record, Change record | As the owner of the workflow, with its permissions |
| | Submit, post or cancel | On a document. Approval limits still apply: approving stays with people |
| | Make next document, Add comment, Attach report | Such as an invoice from a delivery |
| Systems | Call function | Business logic of a module or plugin, also **Ask the AI model** (`ai-ask`) |
| | Call web service | Through a connection, see below |
| | Run workflow | Another workflow that starts by hand; optionally waits for its result |
| | Publish event, Set values | For webhooks and other workflows; values for later steps |

Every step can have a condition (*Only when*), a number of repeats after an error, and an *on error* way out. A step whose result is named, for example `balance`, makes its fields available to later steps as `{balance_receivableOverdue}`.

## Values

`{field}` is replaced by a value: a field of the record that started the workflow, a question of the start form, or a result of an earlier step. A value that starts with `=` is calculated: `=amount * 1.1`. The panel *Values you can use* lists everything that is known at a step; click a field first, then a value.

## Trying and following runs

**Try** runs the steps as they are on the canvas and then undoes everything. Nobody is asked, nothing is e-mailed and no web service is called; those steps use their *Sample result*. Click a step afterwards to see what it received and gave.

**Runs** shows the latest runs. Opening one shows the path it took on the canvas, the step it waits at, and the error of a failed step. A failed run can be continued from the failed step after the cause is fixed; steps that were done are not repeated. The **Workflows** tab on a record page lists the runs about that record.

## Tasks

Everybody's open tasks are under **Tasks**, with a count in the top bar. A task shows its explanation, the record it is about and the questions. It can be answered or handed over to another active person of the company.

## Connections

An administrator adds outside services under **Administration → Connections**: a base address and a way to sign in (none, token, user name and password, a header, or OAuth client credentials). Secrets are stored encrypted and never shown again. Changing the address to another server requires entering the secret again.

A workflow can call only addresses below the base address of a connection. Addresses must use https and lead to a public server; `Workflows:AllowPrivateNetwork` = `true` allows http and addresses in the own network, for testing.

## Starting from another system

A workflow that starts by **Webhook** gets a secret address after it is published:

```bash
curl -X POST https://erp.example.com/api/v1/hooks/<key> -H "Content-Type: application/json" -H "Idempotency-Key: order-1001" -d '{"number":"1001"}'
```

The body (at most 256 KB) is available as values. A repeated call with the same `Idempotency-Key` starts nothing new. Anyone with the address can start the workflow, so treat it like a password; publishing again with a new key is not needed unless it leaks, in which case delete and recreate the workflow.

## Workflows as files

Workflows can be kept in source control as `.workflow.json` files:

```bash
bagus workflow design approvals/purchase.workflow.json   # draw it in the browser; saving writes the file
bagus workflow push approvals/*.workflow.json            # create or update on the server
bagus workflow pull -o workflows                         # save the server's workflows as files
bagus workflow try purchase-approval --data '{"amount":5000000}'
```

`bagus workflow design` opens the same canvas on this computer only, at an address with a random part, and passes on only workflow calls to the ERP with your own rights. In Bagus App Generator, **Design workflow** appears in the toolbar when a `.workflow.json` file is open.

## API

| Call | |
| --- | --- |
| `GET /api/v1/workflows/catalog` | Steps, types, functions, connections and texts for a designer |
| `POST /api/v1/workflows/check` | Problems of a design |
| `POST /api/v1/workflows/try`, `/workflows/{id}/try` | Try a design or a saved workflow |
| `POST /api/v1/workflows/{id}/start` | Start by hand, with `recordId` and `input` |
| `GET /api/v1/workflows/runs?workflowId=&recordId=`, `/runs/{id}` | Runs; `retry` and `cancel` on a run |
| `GET /api/v1/workflow-tasks`, `/workflow-tasks/{id}` | Own tasks; `answer` and `delegate` |
| `GET /api/v1/workflows/templates` | Ready-made workflows |
