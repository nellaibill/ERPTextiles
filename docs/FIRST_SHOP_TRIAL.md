# First shop: trial and go-live checklist

For whoever installs Textile ERP at the first paying shop. [DEPLOYMENT.md](DEPLOYMENT.md) has the install details; this
list is the order to do things in and what "working" looks like at each step. Tick each box with a name and date.

## 1. Before the visit

Ask the shop for these a few days before, so the visit is spent testing, not collecting:

- [ ] Legal name, GSTIN, state, full address with PIN code, phone, bank details, UPI ID, logo (PNG or JPEG), the
      owner's WhatsApp number, and the invoice footer they want.
- [ ] Number of counters, and the make and model of every printer: counter receipt printer (80 or 58 mm roll), A4 or A5
      printer for wholesale invoices, barcode label printer (50 × 25 mm labels) or A4 sticker sheets, barcode scanner.
- [ ] Item list in Excel if they have one (or their old software's export), a stock count for opening stock with cost
      prices, and what each customer and supplier owes on the go-live date. Most new shops have no list: that is fine,
      the items are typed in while the stock is counted (section 6).
- [ ] A UPS for the server, and a USB drive or external disk that stays with the owner for backup copies.

On the developer PC:

- [ ] `main` is pushed and its tests pass.
- [ ] `.\deploy\publish.ps1`, then note the version in `dist\TextileErp\version.txt`.
- [ ] Copy the package and the PostgreSQL 18 installer to a USB drive.

## 2. Install (about an hour)

- [ ] Server: fixed IP on the router, on the UPS, Windows network set to **Private**.
- [ ] PostgreSQL 18, then `.\deploy\install-service.ps1 -CreateDatabase` (DEPLOYMENT.md section 3).
- [ ] From every counter PC, `http://<server-ip>:5080/api/health` shows `"status":"ok"`.
- [ ] Sign in as `admin` and set the owner's own password (the app insists before anything else works).
- [ ] `.\deploy\schedule-backup.ps1 -At 22:00 -CopyTo <USB or second disk>`, and check its first run in `backups\backup.log`.

## 3. Shop setup

- [ ] **Administration → Company & settings**: everything from section 1, the counter receipt paper (80 or 58 mm),
      the Shop UPI ID and the Owner's WhatsApp.
- [ ] **Administration → Number series**: the shop's invoice prefixes (the app refuses any that could pass GST's
      16 characters).
- [ ] **Administration → Users**: one login per person; counter staff get the *Cashier* role only.
- [ ] **Administration → POS terminals**: one per counter.

## 4. Printer trial, on the shop's own printers

Browser print settings for every printer: the right printer selected, **Margins: None**, **Scale: 100**.

| Printer | Print this | It works when |
|---|---|---|
| Counter receipt (80 or 58 mm) | A cash sale from **Sales counter → Billing** with "Print receipt" ticked | Nothing is cut off at the edges; shop name, GSTIN, HSN, CGST and SGST lines read clearly; the paper cuts after the bill. If it is cut off, check the paper width setting in Company & settings |
| UPI QR on a bill | A credit sale, or a bill paid in part | The customer's UPI app scans it and shows the shop's name and the exact amount due. The owner may pay ₹1 to see it reach their account |
| A4 or A5 | A wholesale GST invoice with 30 or more lines, a delivery challan and a purchase order, from **Print** on each | Every line, the totals, the amount in words and the bank details print; a long invoice runs on to a second page cleanly |
| Barcode labels | 10 labels from **Inventory → Barcode labels**, "Label printer" (or "A4 sticker sheet") | The counter scanner reads every label first time and the price is right; sheet labels line up with the stickers |
| Barcode scanner | Scan in Billing, and press F2 then scan in a wholesale invoice | The item is added each time |
| WhatsApp | Send a bill, and the **Day summary** from the dashboard to the owner | The message opens on the phone with the right text and amounts |

Write down each printer's model and the settings that worked:

| Printer | Model | Settings that worked |
|---|---|---|
| Counter receipt | | |
| A4 / A5 | | |
| Labels | | |

Optional, for counters only: to print receipts without the print dialog, start Chrome on that PC with
`--kiosk-printing` (for example a desktop shortcut to `chrome.exe --kiosk-printing http://<server-ip>:5080/pos`).
The receipt printer must be that PC's default printer.

## 5. Practice day, then a clean start

- [ ] `.\deploy\backup.ps1 -Tag clean-setup` (everything set up, nothing billed yet).
- [ ] Staff practise for an hour with made-up entries: counter sales in cash, UPI and card; a wholesale invoice on
      credit; a sales return and an exchange; a purchase invoice; a receipt from a customer; a payment to a supplier;
      a stock transfer; the shift close; the day summary.
- [ ] Note every question staff ask; fix the setup or show them again.
- [ ] `.\deploy\restore.ps1 -File C:\TextileErp\backups\<the clean-setup file>.dump` so the practice entries are gone
      and bill numbers start from 1.

## 6. Load the real data

The dashboard's **Getting started** list shows the owner what is done and what is next, until the first bill.

- [ ] **No item list (most new shops):** count the shop shelf by shelf in **Inventory → Opening stock → New**. An item
      not in the list yet is added with **New item** on the same screen: name, category (the HSN code and GST fill in
      from another item of that category), the sizes and colours (**Generate variants**), then the quantity in hand,
      cost and prices of each size. **Save and add another** keeps the category, HSN and GST for the next item.
- [ ] **Or, with a list in Excel:** items and opening stock from Excel (DEPLOYMENT.md section 5).
- [ ] Either way, the cost price on each opening-stock line becomes that item's average cost, so get it right.
- [ ] **Price tags** on the opening stock prints one barcode tag per piece (fabric sold by length is left out; rolls
      get roll labels). Tag every piece before the first bill. Goods bought later get theirs from **Price tags** on the
      goods receipt or purchase invoice.
- [ ] Customer and supplier opening balances.
- [ ] **Reports → Stock summary** total and the debtors and creditors totals agree with the owner's figures.

## 7. Go-live day

- [ ] The first bill is `SI/26-27/00001` (or the shop's own prefix).
- [ ] Their auditor (CA) checks one printed GST invoice and one credit note.
- [ ] Evening: the day summary goes to the owner, and `backup.log` shows the night's backup.

## 8. First week and every month

- [ ] Each evening of the first week: check the backup ran, and ask staff what was slow or confusing.
- [ ] Once a month: a restore drill (`restore.ps1 -Drill`, DEPLOYMENT.md section 4).
- [ ] Once a month, after GSTR-1 and GSTR-3B are filed: **Administration → Financial years → Lock up to** the end of
      that month. Nothing dated in a locked month can then be added or cancelled.
