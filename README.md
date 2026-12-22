# Textile ERP

Purchase, wholesale sales, a sales counter (POS), stock and full accounting for a textile business: fabric by the meter with rolls and shades, sarees, dhotis and sized garments. India GST, one branch, run on the shop's own network.

- **Counter billing**: barcode scanning, split payments, hold and recall, returns as credit vouchers, shifts with cash in/out and close-out, 80 mm thermal receipts.
- **Wholesale and purchase**: quotation → order → challan → invoice → return, purchase order → goods receipt → invoice; credit limits, agents and commission, IGST for other states.
- **Stock**: opening stock, transfers, adjustments, physical counts, roll/lot tracking, barcode labels.
- **Accounts**: chart of accounts, vouchers, ledgers, trial balance, P&L, balance sheet, GSTR-1 and GSTR-3B summaries.
- **Reports** (24), dashboard, Excel import for items, parties and opening stock, roles and permissions, audit log.

## Stack

| Part | Technology |
|---|---|
| API | .NET 10 (ASP.NET Core), EF Core, FluentValidation, Serilog |
| Database | PostgreSQL |
| Web app | React 19, TypeScript, Vite, Ant Design, TanStack Query |
| Tests | xUnit (unit and API tests), Playwright (browser tests in Microsoft Edge) |

## Run it on a developer PC

You need the .NET 10 SDK, Node.js 22 or later, and PostgreSQL.

```powershell
# API on http://localhost:5080. It creates and migrates the database on first start.
cd backend/src/TextileErp.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=textile_erp;Username=postgres;Password=<your password>"
dotnet run

# Web app on http://localhost:5173 (in a second terminal)
cd frontend
npm install
npm run dev
```

Sign in as **admin / Admin@123**; you are asked to choose a new password at first sign-in. Then set the company's GSTIN and state under Administration → Company before posting invoices.

## Tests

```powershell
# Unit tests always run. The API tests run when TEXTILE_ERP_TEST_DB points at a PostgreSQL server whose login can
# create databases; each run makes its own database and drops it. Never point it at a production server.
$env:TEXTILE_ERP_TEST_DB = "Host=localhost;Port=5432;Username=postgres;Password=<test server password>"
dotnet test backend/tests/TextileErp.Tests

# Browser tests, with the API running on a development database (they create items, customers and bills).
cd frontend
npm run e2e
```

## Documents

- [Implementation plan and build status](docs/IMPLEMENTATION_PLAN.md): design, phases, decisions, what the tests cover.
- [Installing and running it at the shop](docs/DEPLOYMENT.md): Windows service install, backups and restore drills, upgrades.
