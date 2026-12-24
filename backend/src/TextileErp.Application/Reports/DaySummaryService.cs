using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Reports;

/// <summary>One day's figures for the owner, and the same as WhatsApp text. Parts the user may not see are null.</summary>
public record DaySummary(DateOnly Date, string? OwnerPhone, int Bills, decimal Sales, decimal Counter, decimal Wholesale, decimal Returns,
    decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst, List<NameAmount> AtBilling, decimal OnCredit, decimal Purchases,
    decimal? Received, decimal? PaidOut, decimal? Receivable, decimal? Payable, decimal? Cash, int? LowStock, List<NameAmount> Top, string Text);

/// <summary>
/// The owner's end-of-day message: sales by channel, GST on them, how the bills were paid, money received and paid,
/// purchases, what customers and suppliers owe, cash in hand, low stock and the day's best sellers. Accounts figures need
/// the accounts permission and low stock the inventory permission; without them those lines are left out.
/// </summary>
public class DaySummaryService(IAppDbContext db, ICurrentUser user)
{
    private static readonly string[] MoneyModes = [nameof(PaymentMode.Cash), nameof(PaymentMode.Upi), nameof(PaymentMode.Card), nameof(PaymentMode.Bank)];

    public async Task<DaySummary> GetAsync(DateOnly? date, CancellationToken ct)
    {
        user.Require(Permissions.ReportsView);
        var today = IndiaTime.Today;
        var d = date ?? today;
        var company = await db.Set<Company>().AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Name, c.OwnerPhone }).FirstAsync(ct);

        var s = (await Sql.RowsAsync(db, $"""
            SELECT COUNT(*) FILTER (WHERE d.type = 'SalesInvoice') AS bills,
              COALESCE(SUM(x.s * d.net_amount), 0) AS sales,
              COALESCE(SUM(x.s * d.net_amount) FILTER (WHERE d.channel = 'Counter'), 0) AS counter,
              COALESCE(SUM(x.s * d.net_amount) FILTER (WHERE d.channel = 'Wholesale'), 0) AS wholesale,
              COALESCE(SUM(d.net_amount) FILTER (WHERE d.type = 'SalesReturn'), 0) AS returns,
              COALESCE(SUM(x.s * d.taxable_amount), 0) AS taxable,
              COALESCE(SUM(x.s * d.cgst), 0) AS cgst, COALESCE(SUM(x.s * d.sgst), 0) AS sgst, COALESCE(SUM(x.s * d.igst), 0) AS igst
            FROM trade_documents d CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date = $1
            """, ct, d))[0];

        var paid = await Sql.RowsAsync(db, """
            SELECT p.mode AS mode, SUM(CASE WHEN d.type = 'SalesReturn' THEN -p.amount ELSE p.amount END) AS amount
            FROM doc_payments p JOIN trade_documents d ON d.id = p.trade_document_id
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date = $1 GROUP BY 1
            """, ct, d);
        var atBilling = paid.Where(r => MoneyModes.Contains((string)r["mode"]!) && r.Dec("amount") != 0)
            .Select(r => new NameAmount(ModeName((string)r["mode"]!), r.Dec("amount"))).OrderByDescending(x => x.Amount).ToList();
        // Left to collect: whatever the day's bills were not settled with at billing (money, a credit note or points).
        // Counter bills put "on account" and wholesale invoices billed without payment both count.
        var settled = paid.Where(r => (string)r["mode"]! != nameof(PaymentMode.Credit)).Sum(r => r.Dec("amount"));

        var purchases = (await Sql.RowsAsync(db, """
            SELECT COALESCE(SUM(CASE WHEN d.type = 'PurchaseReturn' THEN -d.net_amount ELSE d.net_amount END), 0) AS p
            FROM trade_documents d WHERE d.status = 'Posted' AND d.type IN ('PurchaseInvoice', 'PurchaseReturn') AND d.date = $1
            """, ct, d))[0].Dec("p");

        var top = (await Sql.RowsAsync(db, $"""
            SELECT i.name AS item, SUM(x.s * l.qty) AS qty, MIN(l.uom) AS uom, SUM(x.s * l.taxable_amount) AS amount
            FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id
            JOIN item_variants v ON v.id = l.variant_id JOIN items i ON i.id = v.item_id
            CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date = $1
            GROUP BY i.id, i.name HAVING SUM(x.s * l.qty) > 0 ORDER BY amount DESC LIMIT 3
            """, ct, d)).Select(r => new NameAmount($"{r["item"]} ×{Qty(r.Dec("qty"))}{Unit((string?)r["uom"])}", r.Dec("amount"), r.Dec("qty"))).ToList();

        decimal? received = null, paidOut = null, receivable = null, payable = null, cash = null;
        if (user.Has(Permissions.AccountsView))
        {
            var vouchers = await db.Set<Voucher>().AsNoTracking().Where(v => v.Status == DocStatus.Posted && v.Date == d)
                .GroupBy(v => v.Type).Select(g => new { Type = g.Key, Amount = g.Sum(v => v.Amount) }).ToListAsync(ct);
            received = vouchers.Where(v => v.Type == VoucherType.Receipt).Sum(v => v.Amount);
            paidOut = vouchers.Where(v => v.Type is VoucherType.Payment or VoucherType.Expense).Sum(v => v.Amount);
            var o = (await Sql.RowsAsync(db, """
                WITH bal AS (
                  SELECT p.id, p.opening_balance + COALESCE(SUM(e.debit - e.credit), 0) AS b
                  FROM parties p LEFT JOIN ledger_entries e ON e.party_id = p.id GROUP BY p.id)
                SELECT COALESCE(SUM(b) FILTER (WHERE b > 0), 0) AS recv, COALESCE(-SUM(b) FILTER (WHERE b < 0), 0) AS pay,
                  (SELECT COALESCE(SUM(a.opening_balance), 0) + COALESCE((SELECT SUM(e.debit - e.credit) FROM ledger_entries e JOIN ledger_accounts x ON x.id = e.account_id WHERE x."group" = 'Cash-in-Hand'), 0)
                     FROM ledger_accounts a WHERE a."group" = 'Cash-in-Hand') AS cash
                FROM bal
                """, ct))[0];
            (receivable, payable, cash) = (o.Dec("recv"), o.Dec("pay"), o.Dec("cash"));
        }
        int? lowStock = user.Has(Permissions.InventoryView) ? (await ReorderReport.LowStockAsync(db, null, 1000, ct)).Count : null;

        var (bills, sales, counter, wholesale, returns) = ((int)s.Dec("bills"), s.Dec("sales"), s.Dec("counter"), s.Dec("wholesale"), s.Dec("returns"));
        var onCredit = Math.Max(0, sales - settled);
        var (taxable, cgst, sgst, igst) = (s.Dec("taxable"), s.Dec("cgst"), s.Dec("sgst"), s.Dec("igst"));
        var now = d == today ? "" : " (now)";

        var t = new StringBuilder();
        t.AppendLine($"*{company.Name}*");
        t.AppendLine($"Day summary, {d.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture)}");
        t.AppendLine();
        var channels = counter != 0 && wholesale != 0 ? $" (counter {Inr(counter)} · wholesale {Inr(wholesale)})" : "";
        t.AppendLine($"🧾 Sales: {bills} bill{(bills == 1 ? "" : "s")}, {Inr(sales)}{channels}{(returns > 0 ? $" · returns {Inr(returns)}" : "")}");
        var split = igst != 0 ? $"CGST {Inr(cgst)} · SGST {Inr(sgst)} · IGST {Inr(igst)}" : $"CGST {Inr(cgst)} · SGST {Inr(sgst)}";
        t.AppendLine($"🧮 GST: {Inr(cgst + sgst + igst)} ({split}) on {Inr(taxable)}");
        var collected = atBilling.Sum(x => x.Amount);
        t.AppendLine($"💰 Paid at billing: {Inr(collected)}{(atBilling.Count > 0 ? " – " + string.Join(" · ", atBilling.Select(x => $"{x.Name} {Inr(x.Amount)}")) : "")}");
        if (onCredit != 0) t.AppendLine($"📝 On credit, to collect: {Inr(onCredit)}");
        if (received is not null) t.AppendLine($"📥 Received from customers: {Inr(received.Value)}");
        if (paidOut is not null && paidOut != 0) t.AppendLine($"📤 Paid out: {Inr(paidOut.Value)}");
        if (purchases != 0) t.AppendLine($"📦 Purchases: {Inr(purchases)}");
        if (receivable is not null) t.AppendLine($"📒 Customers owe {Inr(receivable.Value)} · You owe suppliers {Inr(payable!.Value)}{now}");
        if (cash is not null) t.AppendLine($"💵 Cash in hand{now}: {Inr(cash.Value)}");
        if (lowStock > 0) t.AppendLine($"⚠️ Low stock: {lowStock} item{(lowStock == 1 ? "" : "s")}");
        if (top.Count > 0) t.AppendLine($"⭐ Top: {string.Join(", ", top.Select(x => x.Name))}");

        return new DaySummary(d, company.OwnerPhone, bills, sales, counter, wholesale, returns, taxable, cgst, sgst, igst, atBilling, onCredit,
            purchases, received, paidOut, receivable, payable, cash, lowStock, top, t.ToString().TrimEnd());
    }

    private static readonly NumberFormatInfo Indian = new() { NumberGroupSizes = [3, 2], NumberGroupSeparator = ",", NumberDecimalSeparator = ".", NegativeSign = "-" };

    /// <summary>₹1,23,456 (paise only when there are some).</summary>
    public static string Inr(decimal v) => "₹" + v.ToString(v == decimal.Round(v) ? "N0" : "N2", Indian);

    private static string Qty(decimal q) => q.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Unit(string? uom) => string.IsNullOrWhiteSpace(uom) || uom.Equals("PCS", StringComparison.OrdinalIgnoreCase) ? "" : " " + uom.ToLowerInvariant();
    private static string ModeName(string m) => m switch { "Upi" => "UPI", _ => m };
}
