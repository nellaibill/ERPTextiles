# Textile ERP: Implementation Plan

**Version:** 1.0 · **Date:** 21 Dec 2026
**Status:** Phases 0–8 are built and tested. §13 records what was built, where it differs from this plan, and the test and performance results. Phase 9+ is the backlog.

---

## 1. Goal and scope

We are building an ERP that runs on our own premises for a textile business. It covers:

- **Purchase**: buying fabric and garments from suppliers
- **Inventory**: stock across godowns, the showroom and counters
- **Wholesale sales**: B2B orders, dispatch and invoicing
- **Sales counter (POS)**: fast retail billing at the shop counters
- **Accounts**: full double-entry accounting (vouchers, ledgers, trial balance, P&L, balance sheet), with a Tally export
- **Reports and dashboard**: sales, stock, GST and outstanding balances

The app runs on one server PC in the shop. Counter and office PCs open it in a browser over the LAN, and daily billing does not need the internet.

### Assumptions (confirmed, see §12)

| # | Assumption |
|---|------------|
| A1 | The business is a textile **trader**: a retail showroom with billing counters plus wholesale (B2B) sales. Manufacturing and job work come in a later phase. |
| A2 | Tax is **India GST**: HSN codes, CGST + SGST or IGST, and an April–March financial year. Rates live in tables and can depend on price slabs (for example, a garment's rate can depend on its sale value per piece). |
| A3 | We sell **fabric by the meter** (tracked by roll or than and by lot or shade) and **pieces** (sarees, dhotis, readymade garments with size × colour variants). |
| A4 | There is one company now, but we design for **several branches and godowns** from day one. |
| A5 | Hosting is **local**: one Windows machine on the LAN with no cloud dependency. |

---

## 2. Tech stack

| Layer | Choice | Notes |
|---|---|---|
| Backend | **.NET 10 (LTS)**, ASP.NET Core Web API with controllers | SDK 10.0.302 is installed |
| ORM | **EF Core 10 + Npgsql** | Code-first migrations; snake_case table and column names via `EFCore.NamingConventions` |
| Database | **PostgreSQL 18** | The `postgresql-x64-18` service is running locally |
| Validation | FluentValidation | |
| Object mapping | Manual mapping, or Mapster | Avoid AutoMapper and MediatR: both moved to commercial licences in 2025 |
| Auth | ASP.NET Core Identity + JWT (access + refresh tokens) | Authorization is permission-based, not just role checks |
| API docs | Built-in OpenAPI (`Microsoft.AspNetCore.OpenApi`) + Scalar UI | The frontend's API client is generated from this |
| Logging | Serilog (console + rolling file) | |
| Printing | Browser printing with print stylesheets (80 mm thermal, A5, A4) | Built instead of server PDFs, see §13 |
| Barcodes | JsBarcode (browser) | Code128 for labels; scanners type into the POS like a keyboard |
| Frontend | **React 19 + TypeScript + Vite** | Node 24 and npm 11 are installed |
| UI kit | **Ant Design** | Strong data tables, forms and pickers, which suit data-heavy ERP screens |
| Server state | TanStack Query | Caching, paging and refetching |
| Client state | Zustand | POS cart, session and UI preferences |
| Routing | React Router | |
| API client | Hand-written typed client (`frontend/src/api`) | Built instead of orval, see §13 |
| Tests | xUnit: unit tests plus API tests against a throwaway PostgreSQL database; Playwright browser tests in the installed Edge | Vitest for screen logic is still to come |

---

## 3. Architecture

We build a **modular monolith**: one API and one React app, with the code organised by business module. A single team at a single site gains nothing from microservices, and a stock movement and the document that caused it **must commit together in one database transaction**.

```
 Counter PCs / Office PCs (Chrome or Edge)
                 │  HTTP over LAN
                 ▼
 ┌──────────────────────────────────────────────────────────┐
 │ ASP.NET Core 10 API  (also serves the React build)       │
 │                                                          │
 │  Admin │ Masters │ Inventory │ Purchase │ Sales │ POS    │
 │  Accounts │ Reports                                      │
 │                                                          │
 │  Shared: Auth/Permissions · Number series · Posting      │
 │          engine (stock + ledger) · Audit · Printing      │
 └──────────────────────────────────────────────────────────┘
                 │  EF Core (Npgsql)
                 ▼
        PostgreSQL 18  ──►  nightly pg_dump backup
```

### Backend layers (Clean Architecture, kept pragmatic)

| Project | Holds | Depends on |
|---|---|---|
| `TextileErp.Domain` | Entities, enums, value objects, business rules | nothing |
| `TextileErp.Application` | Use-case services per module, DTOs, validators, interfaces | Domain |
| `TextileErp.Infrastructure` | DbContext, EF configurations, migrations, PDF, barcode, file storage | Application |
| `TextileErp.Api` | Controllers, auth, middleware, OpenAPI, static React files | Application, Infrastructure |

Each project has one folder per module, for example `Application/Purchase/GoodsReceipts/`.

---

## 4. Repository layout

```
D:\ERPTextiles
├─ backend/
│  ├─ TextileErp.slnx
│  ├─ src/
│  │  ├─ TextileErp.Domain/
│  │  ├─ TextileErp.Application/
│  │  ├─ TextileErp.Infrastructure/
│  │  └─ TextileErp.Api/
│  └─ tests/
│     └─ TextileErp.Tests/   Unit/ (tax, calculator, rules) and Integration/ (real API + PostgreSQL)
├─ frontend/
│  ├─ e2e/                   Playwright browser tests (playwright.config.ts beside src/)
│  └─ src/
│     ├─ App.tsx, menu.tsx   routes, and the sidebar menu filtered by permission
│     ├─ layout/, auth/      app shell, sign-in, session
│     ├─ pages/              dashboard, pos, docs (all trade documents), inventory, accounts, masters, reports, admin
│     ├─ components/         shared: CrudPage, document form, pickers, charts, print portal, barcode
│     ├─ api/                typed client
│     └─ lib/                formatters (₹, meters), permissions
├─ deploy/             publish, install as a Windows service, backup, restore, scheduled backup
└─ docs/               this plan, DEPLOYMENT.md
```

---

## 5. Functional modules

### 5.1 Admin and setup
- Company, branches, locations (showroom, godown, counter) and financial years (April–March)
- Users, roles and **permissions** (for example `Sales.Invoice.Create` and `Pos.Discount.Override`)
- Document number series per branch and financial year, for example `SI/26-27/00001`
- Settings: rounding, whether stock may go negative, tax-inclusive pricing at POS, print formats
- Audit log: who changed what, and when

### 5.2 Masters
- **Item master**: category and sub-category, brand, material or fabric type, HSN, unit of measure, tax group, and MRP, retail and wholesale prices
- **Variants**: a size × colour matrix for garments; each variant has its own SKU and barcode
- **Fabric**: sold in meters and tracked by **roll or than** and by **lot** (dye lot or shade), with the meters in each roll
- **Units of measure and conversions**: roll → meters, box → pieces, dozen → pieces
- **Parties**: suppliers and customers (GSTIN, state, credit limit and credit days), agents or brokers (commission %), and salesmen
- **Price lists**: retail, wholesale and customer-specific
- **Tax groups and rates**: effective-dated, with price-slab rules
- **Barcode label printing**: per item, variant or roll

### 5.3 Inventory
- An append-only **stock ledger**, with balances kept per item variant × location × lot
- Opening stock, **stock transfers** between locations (dispatched, then received) and **adjustments** (damage, shortage) with a reason
- **Physical stock verification**: scan to count, review the variance, post an adjustment
- Reorder levels, stock aging and dead-stock reports

### 5.4 Purchase
Flow: **Purchase Order → Goods Receipt (GRN) → Purchase Invoice → Supplier Payment**, plus **Purchase Return** (debit note).
- The GRN records rolls or pieces, the meters in each roll and the lot, and prints the barcode labels
- **Landed cost**: freight and packing are spread across the cost of the items
- Tracking of pending POs and of GRNs not yet invoiced
- Supplier outstanding balances and ageing

### 5.5 Wholesale sales (B2B)
Flow: **Quotation → Sales Order → Delivery Challan → Sales Invoice → Receipt**, plus **Sales Return** (credit note).
- A credit limit check on each order and invoice
- Agent or broker commission
- Transport and LR details on dispatch
- GST invoice that applies **IGST or CGST + SGST** according to the place of supply
- Tracking of pending orders and dispatches, and customer outstanding balances and ageing

### 5.6 Sales counter (POS)
- **A keyboard-first billing screen**: scan a barcode or search for an item, enter the quantity in meters or pieces, and tag a salesman on each line
- Tax-inclusive MRP pricing, line and bill discounts (limited by permission) and round-off
- **Split payments**: cash, card, UPI and credit note or voucher redemption
- Hold and recall bills, reprints, and **exchanges and returns** at the counter (which issue a credit note)
- **Shifts**: opening cash, cash in and out, a closing denomination count, and X and Z shift reports
- An 80 mm thermal receipt through browser print, with A5 and A4 invoice formats as options
- Barcode scanners act as keyboard input, so no special driver is needed

### 5.7 Accounts (full, inside this app)
- Chart of accounts (groups: assets, liabilities, income, expenses, capital)
- Double-entry ledger posted automatically from purchases, sales, POS bills, returns, receipts and payments
- Receipt, payment, contra, expense and journal vouchers
- Cash book, bank book, day book, party ledger, receivables and payables ageing
- Trial balance, profit and loss, and balance sheet
- Optional export to Tally, built only if needed

### 5.8 Reports and dashboard
- **Dashboard**: today's sales, collection per counter, top items, low stock and outstanding balances
- Sales and purchase registers; sales by item, category and brand; **salesman performance and incentives**
- Stock summary, stock ledger, movement and aging
- **GST**: HSN summary, plus B2B and B2C summaries for GSTR-1 and a 3B summary
- Export to Excel and PDF

---

## 6. Core design rules (apply everywhere)

1. **Documents have a header and lines**, and their status moves **Draft → Posted → Cancelled**. A posted document is never edited: it is cancelled, or reversed by a return or note. This keeps stock and accounts auditable.
2. **Posting is one transaction.** The document, stock ledger, stock balances and party ledger are all written together or not at all, by one shared posting engine.
3. **The stock ledger is append-only.** Each `stock_movements` row records the item variant, location, lot, quantity in or out, rate and source document. The `stock_balances` table is updated in the same transaction so lookups stay fast.
4. **Never use floating point for numbers.** Money is `numeric(18,2)`, quantities `numeric(18,3)` (for meters) and rates `numeric(18,4)`; in C# they are all `decimal`.
5. **Every transactional row** carries `branch_id` and `financial_year_id`, plus `created_at/by` and `updated_at/by`. Masters are deactivated (`is_active`) rather than deleted.
6. **Optimistic concurrency** uses PostgreSQL's `xmin` column, so two users cannot overwrite each other's changes.
7. **Keys:** primary keys are `bigint` identity columns. Human-facing document numbers come separately from the number series.
8. **Time** is stored as `timestamptz` in UTC and shown in local time.
9. **API:** REST at `/api/v1/{module}/{resource}`, with paging, sorting and filtering done on the server. Errors are returned as RFC 9457 ProblemDetails.
10. **Security:** the API checks permissions on every request. The UI also hides actions the user cannot take, but the API never relies on that.

---

## 7. Database: first cut of the main tables

| Area | Tables |
|---|---|
| Setup | `companies`, `branches`, `locations`, `financial_years`, `number_series`, `settings` |
| Identity | `users`, `roles`, `permissions`, `role_permissions`, `user_branches`, `refresh_tokens`, `audit_logs` |
| Masters | `categories`, `brands`, `uoms`, `uom_conversions`, `hsn_codes`, `tax_groups`, `tax_rates`, `items`, `item_variants`, `item_barcodes`, `price_lists`, `price_list_items`, `parties`, `party_addresses`, `agents`, `salesmen` |
| Inventory | `lots` (rolls or batches), `stock_movements`, `stock_balances`, `stock_transfers` (+ lines), `stock_adjustments` (+ lines), `stock_counts` (+ lines) |
| Purchase | `purchase_orders`, `goods_receipts`, `purchase_invoices`, `purchase_returns` (each with lines), `supplier_payments` |
| Sales | `quotations`, `sales_orders`, `delivery_challans`, `sales_invoices`, `sales_returns` (each with lines), `customer_receipts` |
| POS | `pos_terminals`, `pos_shifts`, `pos_cash_movements`, `held_bills`, `invoice_payments` |
| Accounts | `ledger_accounts`, `vouchers`, `ledger_entries` |

As built, all purchase and sales documents share one pair of tables, `trade_documents` and `trade_lines`, with a `type` column (see §13). Counter bills are sales invoices with `channel = 'Counter'`, and wholesale bills have `channel = 'Wholesale'`. Stock posting, GST reports and sales reports therefore read a single source. The POS tables hold only what is specific to the counter: shifts, cash movements and held bills.

We will write the detailed schema for each module at the start of its phase.

---

## 8. Phased roadmap

We build each feature as a **vertical slice**: migration → API → validation and permission → UI → test. Each phase ends with something we can use and demo.

| Phase | Deliverables | Done when |
|---|---|---|
| **0. Foundation** | Git repo; .NET solution and projects; EF Core + Postgres connection and first migration; login with JWT and refresh tokens; seeded users, roles and permissions; global error handling, logging, OpenAPI and Scalar; React shell (login, sidebar menu filtered by permission, protected routes, generated API client); reusable **list page** and **form page** patterns | We can log in, see the empty dashboard, and an admin can create users and roles |
| **1. Setup and masters** | Company, branch, location, financial year and number series; categories, brands, units of measure, HSN and tax; items, variants and barcodes; parties, salesmen and agents; price lists; barcode label printing | The full catalogue is entered and labels print |
| **2. Inventory core** | **Posting engine** (stock ledger + balances); opening stock; transfers; adjustments; stock enquiry screen | Opening stock is loaded and stock per location is correct |
| **3. Purchase** | PO; GRN with rolls, lots and labels; purchase invoice; return; supplier payment; pending reports | Goods bought → stock goes up → the supplier's outstanding balance is correct |
| **4. Sales counter (POS)** | Billing screen; split payments; hold and recall; returns and exchanges; shifts; thermal printing | A counter can bill a full day and close its shift with the cash matching |
| **5. Wholesale sales** | Quotation, sales order, challan, invoice, return and receipts; credit control; agent commission | An order flows through to the invoice and the customer's outstanding balance is correct |
| **6. Accounts** | Chart of accounts, automatic ledger posting, receipt/payment/contra/expense/journal vouchers, cash and bank books, party ledgers, trial balance, P&L, balance sheet | The trial balance balances, and party and cash balances match the documents |
| **7. Reports and GST** | Dashboard, registers, stock reports, GST summaries, Excel and PDF export | The owner can run the day from the dashboard |
| **8. Go-live hardening** | Deployment as a Windows Service; LAN setup; automated backups and a restore drill; import from Excel or the old system; performance test with realistic volumes; user training | Live in the shop |
| **9+. Enhancements** | Job work and manufacturing (dyeing, printing, stitching: material sent out and received back), e-invoice and e-way bill, loyalty, SMS or WhatsApp bills, accounting export, multi-company, mobile stock-check app, offline POS | Picked from the backlog |

> If the counter is the top priority, Phases 3 and 4 can swap: POS only needs masters and opening stock to work.

---

## 9. Development workflow

- **Git from day one**, with a branch per feature and small commits
- **Local development:** the API runs with `dotnet watch` and the frontend on the Vite dev server (port 5173), which proxies `/api` to the API
- **Migrations:** run `dotnet ef migrations add <Name>` for every schema change, and never edit a migration that has been applied
- **Seed data:** a demo company, items and parties, so every screen has realistic data
- **After each API change**, regenerate the TypeScript client so the frontend and backend never drift apart
- **Definition of done for each feature:** migration, API endpoint, validation, permission, UI screen, a test (posting logic always gets integration tests), and an update to these docs

---

## 10. Deployment on the local network

- **Server PC**: runs PostgreSQL 18 and the API as a **Windows Service** (`UseWindowsService()`). The React build is served from the API's `wwwroot`, so there is one address: `http://<server-ip>:<port>`.
- **Counter PCs**: a Chrome or Edge shortcut to that address, with the thermal printer and barcode scanner attached locally.
- **Network**: a static IP for the server and a Windows Firewall rule for the port.
- **Backups**: a scheduled daily `pg_dump`, copied to an external drive or other off-site storage, with a regular test restore.
- **Power**: a UPS on the server PC protects the database during power cuts.

The step-by-step guide, with the scripts in `deploy/`, is [DEPLOYMENT.md](DEPLOYMENT.md).

---

## 11. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Scope creep (an ERP has no natural end) | Each phase has a strict exit test; new ideas go to the Phase 9+ backlog |
| Stock or ledger mismatches | One posting engine, an append-only ledger, and integration tests on every posting path |
| Tax rate changes | Rates are effective-dated in tables, never hard-coded |
| Slow billing at peak times (festival season) | A keyboard-first POS, indexed barcode lookups, and a load test before go-live |
| Data loss | Daily backups, a UPS and restore drills |
| Licence surprises | Check each library's licence before adopting it |

---

## 12. Decisions (confirmed 21 Dec 2026)

| # | Question | Decision |
|---|---|---|
| 1 | Business type | **Retail and wholesale.** Manufacturing and job work stay in the backlog. |
| 2 | Product mix | **Everything**: fabric by the meter, sarees, dhotis and other pieces, and garments with sizes. |
| 3 | Tax | **India GST.** E-invoice and e-way bill stay in the backlog. |
| 4 | Scale | **One branch for now.** The schema stays branch-aware, but the UI does not focus on several branches or godowns yet. |
| 5 | Existing data | **No existing system.** Provide Excel import for items, parties and opening stock. |
| 6 | Printers | **80 mm thermal** at the counters, **A4 or A5** for wholesale invoices, and a **barcode label printer**. |
| 7 | Accounts | **Full accounting inside this app**: chart of accounts, vouchers, ledgers, trial balance, P&L and balance sheet. A Tally export is optional, built if needed. |
| 8 | Language | **English only** for now. Regional-language bills can be added later. |
| 9 | ₹0 lines (22 Dec 2026) | **Refused on bills to customers**: counter bills, wholesale sales invoices and sales returns will not post with a line worth ₹0 after its own discount (a missing price or a 100% discount). Drafts and held bills may wait for a price. Quotations, orders, challans and purchases are not affected (free goods from a supplier come in at no cost). |

---

## 13. Build status (22 Dec 2026)

### 13.1 What was built

| Phase | Built | Checked by |
|---|---|---|
| **0. Foundation** | JWT sign-in with refresh tokens; permission-based roles (seeded Administrator, Manager, Cashier, Accountant and Storekeeper); audit log; ProblemDetails errors; Serilog; OpenAPI with Scalar at `/api/docs`; React shell with a permission-filtered menu | API scripts, browser |
| **1. Setup and masters** | Company, branches, locations, financial years, number series; categories, brands, units, effective-dated and value-based GST groups; items with size × colour variants and barcodes; parties, agents, salesmen, price lists; label printing | API scripts, browser |
| **2. Inventory** | Posting engine (append-only movements + balances updated in the same transaction); opening stock, transfers, adjustments, physical counts; roll/lot tracking for fabric; stock enquiry and stock ledger | API scripts, tests |
| **3. Purchase** | PO → GRN (rolls with labels) → purchase invoice → return; landed cost with freight; pending orders | API scripts, tests |
| **4. Sales counter** | Billing screen with barcode entry, split payments, hold and recall, returns as credit vouchers, exchanges, shifts with cash in/out and close-out, 80 mm receipts | API scripts, tests, browser |
| **5. Wholesale** | Quotation → sales order → delivery challan → invoice → return; credit limit with an override permission; agent commission; IGST for other states | API scripts, tests |
| **6. Accounts** | Chart of accounts; automatic posting from every document; receipt, payment, contra, expense and journal vouchers; ledgers; trial balance, P&L, balance sheet; FIFO receivables/payables aging; Tally XML export | API scripts, tests |
| **7. Reports and GST** | Dashboard; 24 reports including GSTR-1 (B2B, B2C large and small, credit/debit notes), GSTR-3B with ITC set-off and HSN summary; Excel export and printing | API scripts, tests, browser |
| **8. Go-live** | `deploy/` scripts: publish, install/upgrade as a Windows service, uninstall, nightly backup with a read-back check and retention, restore and restore drill; Excel import for items, parties and opening stock; [DEPLOYMENT.md](DEPLOYMENT.md); automated tests; load test | §13.3, §13.4 |

### 13.2 Where the build differs from this plan

| Plan | Built | Why |
|---|---|---|
| One table per document type (§7) | One `trade_documents` / `trade_lines` pair with a `type`, driven by a per-type rule table (`DocTypeInfo`) | One posting engine and one source for registers and GST; converting an order into a challan or invoice is a copy |
| Supplier payments and customer receipts as Phase 3/5 documents | Receipt and payment **vouchers** (Phase 6) against the party | Money in and out lives in one place; the party ledger is the single source of balances |
| PDFs with QuestPDF | Browser printing with print stylesheets (80 mm, A5, A4); "Save as PDF" when a file is needed | No licence question, and it prints straight to the counter's thermal printer |
| API client generated with orval | Hand-written typed client | Fewer moving parts; worth revisiting if the API grows a lot |
| Application layer free of database specifics | Application runs raw SQL through `IAppDbContext.QueryAsync` (Npgsql) for reports and atomic stock updates | Aggregations are far faster in SQL, and `INSERT … ON CONFLICT` keeps stock right when counters bill the same item at once |
| Two test projects | One `TextileErp.Tests` with `Unit/` and `Integration/` | Simpler build |
| Transfers dispatched and received separately | One-step transfers | One site; an in-transit step can be added if godowns are far apart |
| Stock valuation method open | Stock is valued, and outward cost taken, at the variant's current purchase price. Sales lines store that cost when posted, so margins don't change later | Simple and predictable for a trader; FIFO or weighted average is in the backlog |
| Chart library | Small SVG chart components | No extra dependency; keyboard and screen-reader friendly |
| Negative stock | Refused by default (company setting); fabric rolls can never go negative | Catches mistakes at the counter |
| GSTIN check | Format **and** check character | A one-letter typo would otherwise only fail at GSTR-1 filing |

### 13.3 Automated tests

```powershell
$env:TEXTILE_ERP_TEST_DB = "Host=localhost;Port=5432;Username=postgres;Password=<test server password>"
dotnet test backend/tests/TextileErp.Tests
```

- **34 unit tests** always run: GST slab selection (including the 22 Sep 2025 change and tax-inclusive prices), invoice arithmetic (CGST/SGST/IGST, bill-discount sharing, round-off, landed cost), financial year, GSTIN, rounding, which documents refuse ₹0 lines and what counts as one.
- **13 API tests** run when `TEXTILE_ERP_TEST_DB` points at a PostgreSQL server whose login can create databases. They are skipped otherwise. Each run creates its own database and drops it at the end. **Never point it at a production server.** They cover purchase → sale → cancel (stock, GST and every ledger entry), sales returns and over-returns, eight parallel postings getting unique gap-free numbers, counter billing (shift, exact payment, change, no negative stock), vouchers (balance check, receipt and its cancellation), Excel import (check saves nothing; one bad row stops all), and every report running and exporting, a blank party or branch state, where a mistyped GSTIN is reported, and ₹0 lines (an invoice saves as a draft but will not post, using no number and moving no stock; a counter bill is refused; a free purchase line is accepted).

**Browser tests** (Playwright, in the Microsoft Edge that ships with Windows, so nothing extra is downloaded). They need the API running on a development or test database, because they create items, customers and bills:

```powershell
cd frontend
npm run e2e          # starts the web app if it is not running; signs in as admin / Admin@123
npm run e2e:report   # opens the last run's report, with a trace of any failure
```

Set `E2E_USER` / `E2E_PASSWORD` for other test credentials, or `E2E_BASE_URL=http://localhost:5080` to test a packaged build.

- **Every screen in the menu** (read from `menu.tsx`, so new screens are covered automatically) opens with no console errors, page errors or failed API calls: 46 screens.
- **Counter bill by keyboard**: scan the same barcode twice (one line, quantity 2), F8, type the cash, Enter, check the change and the stock. A short payment cannot complete the bill. An unpriced item is flagged at once, F8 will not open payment, and the bill goes through once a price is typed.
- **Wholesale invoice with a ₹0 line**: flagged with a red rate, refused by the server with the same reason on Post, and posted once priced.
- **Counter returns**: part of a bill returned as a credit voucher (slip printed, stock back, voucher active), the bill then offering only what is left, and the voucher paying towards a new bill alongside UPI until it is used up. A whole bill refunded in cash cannot be returned again; an unknown bill number is reported.
- **Vouchers**: a customer receipt (their balance shown before saving, the ledger entries, the balance reduced) and its cancellation restoring the balance; an expense paid in cash; a journal whose debits and credits differ refused until it balances.
- **Wholesale chain**: a quotation entered by hand (the customer's wholesale rate filled in) made into an order, a part delivery on a challan, the invoice for what was delivered and a return. Each step carries its lines over, stock moves once (at the challan, not again at the invoice), the order shows what is still to deliver, and the customer's account follows the invoice and the credit note. A challan for more than the order has pending is refused; cancelling a challan gives the stock back and reopens the order.
- **Purchase chain**: shirting fabric ordered by the metre (purchase price filled in), received as a roll with a shade (roll number and barcode given, label printed), the order showing what is still to come, the supplier's bill with freight (stock not moved again, the supplier owed the total), part of the roll sent back on a debit note, and the next order starting at the landed cost per metre. An order billed without a goods receipt brings the rolls in at the invoice; a return for more than was bought is refused.
- **Master forms**: a customer with a mistyped GSTIN is refused, saved once corrected with the state taken from the GSTIN, then edited. Categories, brands, units, agents and salesmen are each created from their form and edited.

What the browser tests found (22 Dec 2026), all fixed:
- **The master forms threw away what was typed.** The shared field component did not pass the form's value, change handler and id to the input. New customers, categories, units and the rest could not be saved from the screen, and an edit was silently lost on Save. The labels were also not tied to their inputs (screen readers and label clicks). Earlier checks missed it: the smoke test only opened screens, and the data tests went through the API.
- **A blank state on a customer or branch was refused** by the API's built-in checks before the code that takes it from the GSTIN could run.
- **Server validation messages could vanish.** A message whose field name did not match the form (StateCode against stateCode) was swallowed; on screens with no form only "Please correct the highlighted fields." appeared. The real reasons are now shown.
- **F8 straight after a scan did nothing** until the totals were recalculated (a quarter of a second); it now opens payment as soon as they arrive. If the recalculation failed (for example, not enough stock), F8 kept saying "updating totals" instead of the reason.
- **Wrong form titles**: "New categorie", "New branche", "New customers & supplier" and the like.
- **A fully returned bill gave no clear answer at the counter.** Looking it up showed only a three-second message, "Everything on … has already been processed", and the bill itself never appeared. The bill is now shown with "Everything on … has already been returned." kept on screen.
- **Balances shown on documents were up to 15 seconds old.** After an invoice was posted, the next document for the same customer or supplier still showed the balance from before it, and with it the wrong outstanding amount and credit-limit warning (the server's own credit check was not affected). The balance is now looked up again after every save, post or cancel, and whenever a document opens.
- **A correction typed straight after a refused post could be lost.** A new document is saved before it is posted; the editor then moved to the document's own address and loaded it again from the server, and a quantity typed in that moment was put back to the saved one. The editor now stays as it is when a new document is first saved.
- **"1 roll labels ready"** on the roll label dialogs (purchase documents and stock journals).

### 13.4 Performance (developer PC, PostgreSQL 18 on the same machine)

The load test is in `backend/tests/load/` (scratch database only).

| Scenario | Result |
|---|---|
| Import 1,000 items / 3,000 variants from Excel | check 24 s, import 22 s |
| Opening stock for 3,000 variants | import 2 s, post 2 s |
| 4 counters billing at once, 1–5 lines per bill | ≈ 5,000–6,000 bills a minute, no errors; posting a bill p50 30 ms, p95 50 ms; barcode lookup p50 3–6 ms |
| Same, with 120,000 bills already in the books (≈ 4 months at 1,000 bills a day) | Billing unchanged. Trial balance and balance sheet 0.2 s, GSTR-3B 0.3 s, dashboard 0.5 s, stock summary 1 s, sales register for the year 1.2 s, GSTR-1 B2C 1.7 s; Excel of 121,000 rows 5 s |

There is plenty of headroom for festival peaks. Run the load test again on the real server before go-live.

### 13.5 Still open

- **From Phase 8:** user training, and the load test on the shop's own server.
- **More browser tests**: stock journals (transfers and adjustments) and the Excel import are tested through the API only. Unit tests for the screens' own logic (Vitest) are not written.
- **Item import** costs about 20 ms per item. That is fine for one-off loads; speed it up if imports become routine.
- **Phase 9+ backlog** as in §8: job work, e-invoice and e-way bill, loyalty, WhatsApp bills, multi-company, multi-branch UI, offline POS.
