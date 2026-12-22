using TextileErp.Domain;

namespace TextileErp.Application.Reports;

public record DashboardKpis(decimal TodaySales, int TodayBills, decimal TodayCounter, decimal TodayWholesale, decimal TodayReturns,
    decimal YesterdaySales, decimal MonthSales, decimal LastMonthSameDaySales, decimal MonthTaxable, decimal MonthMargin);
public record DayPoint(DateOnly Date, decimal Counter, decimal Wholesale);
public record NameAmount(string Name, decimal Amount, decimal Qty = 0, int Count = 0);
public record LowStockItem(string Code, string Item, decimal Stock, decimal Reorder, string Uom);
public record Outstanding(decimal Receivable, decimal ReceivableOverdue, decimal Payable, decimal Cash, decimal Bank);

/// <summary>Everything on the home screen. Each part is filled only when the user may see it.</summary>
public record Dashboard(DashboardKpis? Kpis, List<DayPoint>? Trend, List<NameAmount>? Collections, List<NameAmount>? Counters,
    List<NameAmount>? TopItems, List<NameAmount>? TopCategories, List<LowStockItem>? LowStock, int LowStockCount, Outstanding? Outstanding);

public class DashboardService(IAppDbContext db, ICurrentUser user)
{
    public async Task<Dashboard> GetAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var sales = user.Has(Permissions.ReportsView);

        DashboardKpis? kpis = null;
        List<DayPoint>? trend = null;
        List<NameAmount>? collections = null, counters = null, topItems = null, topCategories = null;
        if (sales)
        {
            var k = (await Sql.RowsAsync(db, $"""
                SELECT
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.date = $1), 0) AS today,
                  COUNT(*) FILTER (WHERE d.date = $1 AND d.type = 'SalesInvoice') AS bills,
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.date = $1 AND d.channel = 'Counter'), 0) AS counter,
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.date = $1 AND d.channel = 'Wholesale'), 0) AS wholesale,
                  COALESCE(SUM(d.net_amount) FILTER (WHERE d.date = $1 AND d.type = 'SalesReturn'), 0) AS returns,
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.date = $1 - 1), 0) AS yesterday,
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.date >= $2), 0) AS month,
                  COALESCE(SUM(s * d.taxable_amount) FILTER (WHERE d.date >= $2), 0) AS "monthTaxable",
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.date >= ($2 - INTERVAL '1 month')::date AND d.date <= ($1 - INTERVAL '1 month')::date), 0) AS "lastMonth"
                FROM trade_documents d CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
                WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date >= ($2 - INTERVAL '1 month')::date
                """, ct, today, monthStart))[0];
            var margin = (await Sql.RowsAsync(db, $"""
                SELECT ROUND(COALESCE(SUM(s * (l.taxable_amount - l.qty * {TradeParams.LineCost})), 0), 2) AS m
                FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id JOIN item_variants v ON v.id = l.variant_id
                CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
                WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date >= $1
                """, ct, monthStart))[0].Dec("m");
            kpis = new DashboardKpis(k.Dec("today"), (int)k.Dec("bills"), k.Dec("counter"), k.Dec("wholesale"), k.Dec("returns"),
                k.Dec("yesterday"), k.Dec("month"), k.Dec("lastMonth"), k.Dec("monthTaxable"), margin);

            trend = (await Sql.RowsAsync(db, $"""
                SELECT g::date AS date,
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.channel = 'Counter'), 0) AS counter,
                  COALESCE(SUM(s * d.net_amount) FILTER (WHERE d.channel = 'Wholesale'), 0) AS wholesale
                FROM generate_series($1 - 29, $1, INTERVAL '1 day') g
                LEFT JOIN trade_documents d ON d.date = g::date AND d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn')
                LEFT JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x ON TRUE
                GROUP BY g ORDER BY g
                """, ct, today)).Select(r => new DayPoint((DateOnly)r["date"]!, r.Dec("counter"), r.Dec("wholesale"))).ToList();

            collections = (await Sql.RowsAsync(db, """
                SELECT p.mode AS name, SUM(CASE WHEN d.type = 'SalesReturn' THEN -p.amount ELSE p.amount END) AS amount
                FROM doc_payments p JOIN trade_documents d ON d.id = p.trade_document_id
                WHERE d.status = 'Posted' AND d.channel = 'Counter' AND d.date = $1 GROUP BY 1 ORDER BY 2 DESC
                """, ct, today)).Select(r => new NameAmount(ModeName((string)r["name"]!), r.Dec("amount"))).ToList();

            counters = (await Sql.RowsAsync(db, """
                SELECT t.name, COUNT(*) FILTER (WHERE d.type = 'SalesInvoice') AS bills,
                       SUM(CASE WHEN d.type = 'SalesReturn' THEN -d.net_amount ELSE d.net_amount END) AS amount
                FROM trade_documents d JOIN pos_terminals t ON t.id = d.terminal_id
                WHERE d.status = 'Posted' AND d.date = $1 GROUP BY t.name ORDER BY t.name
                """, ct, today)).Select(r => new NameAmount((string)r["name"]!, r.Dec("amount"), Count: (int)r.Dec("bills"))).ToList();

            var top = await Sql.RowsAsync(db, $"""
                SELECT i.name AS item, c.name AS category, SUM(s * l.taxable_amount) AS amount, SUM(s * l.qty) AS qty
                FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id
                JOIN item_variants v ON v.id = l.variant_id JOIN items i ON i.id = v.item_id JOIN categories c ON c.id = i.category_id
                CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
                WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date > $1 - 30
                GROUP BY i.id, i.name, c.name
                """, ct, today);
            topItems = top.OrderByDescending(r => r.Dec("amount")).Take(8).Select(r => new NameAmount((string)r["item"]!, r.Dec("amount"), r.Dec("qty"))).ToList();
            topCategories = top.GroupBy(r => (string)r["category"]!).Select(g => new NameAmount(g.Key, g.Sum(r => r.Dec("amount"))))
                .OrderByDescending(x => x.Amount).Take(6).ToList();
        }

        List<LowStockItem>? low = null;
        var lowCount = 0;
        if (user.Has(Permissions.InventoryView))
        {
            var rows = await ReorderReport.LowStockAsync(db, null, 1000, ct);
            lowCount = rows.Count;
            low = rows.Take(8).Select(r => new LowStockItem((string)r["code"]!, (string)r["item"]!, r.Dec("stock"), r.Dec("reorder"), (string)r["uom"]!)).ToList();
        }

        Outstanding? outstanding = null;
        if (user.Has(Permissions.AccountsView))
        {
            var o = (await Sql.RowsAsync(db, """
                WITH bal AS (
                  SELECT p.id, p.type, p.opening_balance + COALESCE(SUM(e.debit - e.credit), 0) AS b
                  FROM parties p LEFT JOIN ledger_entries e ON e.party_id = p.id GROUP BY p.id)
                SELECT COALESCE(SUM(b) FILTER (WHERE b > 0), 0) AS recv, COALESCE(-SUM(b) FILTER (WHERE b < 0), 0) AS pay,
                  (SELECT COALESCE(SUM(a.opening_balance), 0) + COALESCE((SELECT SUM(e.debit - e.credit) FROM ledger_entries e JOIN ledger_accounts x ON x.id = e.account_id WHERE x."group" = 'Cash-in-Hand'), 0)
                     FROM ledger_accounts a WHERE a."group" = 'Cash-in-Hand') AS cash,
                  (SELECT COALESCE(SUM(a.opening_balance), 0) + COALESCE((SELECT SUM(e.debit - e.credit) FROM ledger_entries e JOIN ledger_accounts x ON x.id = e.account_id WHERE x."group" = 'Bank Accounts'), 0)
                     FROM ledger_accounts a WHERE a."group" = 'Bank Accounts') AS bank
                FROM bal
                """, ct))[0];
            // Overdue: wholesale invoices past their due date, less what has been received (oldest first).
            var overdue = (await Sql.RowsAsync(db, """
                WITH bal AS (
                  SELECT p.id, p.opening_balance + COALESCE(SUM(e.debit - e.credit), 0) AS b
                  FROM parties p LEFT JOIN ledger_entries e ON e.party_id = p.id GROUP BY p.id HAVING p.opening_balance + COALESCE(SUM(e.debit - e.credit), 0) > 0),
                notdue AS (
                  SELECT d.party_id, SUM(d.net_amount) AS amt FROM trade_documents d
                  WHERE d.status = 'Posted' AND d.type = 'SalesInvoice' AND d.channel = 'Wholesale' AND d.due_date >= $1 GROUP BY d.party_id)
                SELECT COALESCE(SUM(GREATEST(bal.b - COALESCE(n.amt, 0), 0)), 0) AS overdue FROM bal LEFT JOIN notdue n ON n.party_id = bal.id
                """, ct, today))[0].Dec("overdue");
            outstanding = new Outstanding(o.Dec("recv"), overdue, o.Dec("pay"), o.Dec("cash"), o.Dec("bank"));
        }

        return new Dashboard(kpis, trend, collections, counters, topItems, topCategories, low, lowCount, outstanding);
    }

    private static string ModeName(string m) => m switch { "Upi" => "UPI", "CreditVoucher" => "Credit voucher", "Credit" => "On account", _ => m };
}
