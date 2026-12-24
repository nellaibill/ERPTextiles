using TextileErp.Domain;
using static TextileErp.Application.Reports.Row;

namespace TextileErp.Application.Reports;

internal static class TradeParams
{
    public static readonly ReportParam From = new("from", "From", "from", Default: "month");
    public static readonly ReportParam To = new("to", "To", "to");
    public static readonly ReportParam Channel = new("channel", "Channel", "select", Default: "",
        Options: [new("", "Counter and wholesale"), new("Counter", "Counter only"), new("Wholesale", "Wholesale only")]);

    /// <summary>Sales invoices count positive, sales returns negative (same for purchases).</summary>
    public const string SalesSign = "CASE WHEN d.type = 'SalesReturn' THEN -1 ELSE 1 END";
    public const string PurchaseSign = "CASE WHEN d.type = 'PurchaseReturn' THEN -1 ELSE 1 END";
    /// <summary>Cost of a sold line: recorded at posting; older lines fall back to today's purchase price.</summary>
    public const string LineCost = "COALESCE(NULLIF(l.cost_rate, 0), NULLIF(v.avg_cost, 0), v.purchase_price)";
}

public class SalesRegisterReport(IAppDbContext db) : IReport
{
    public string Key => "sales-register";
    public string Title => "Sales register";
    public string Group => "Sales";
    public string Description => "Every sales invoice and return with taxable value and GST.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [TradeParams.From, TradeParams.To, TradeParams.Channel, new("partyId", "Customer", "customer")];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            SELECT d.date, d.doc_no AS "docNo", CASE WHEN d.type = 'SalesReturn' THEN 'Return' ELSE 'Invoice' END AS kind, d.channel::text AS channel,
                   COALESCE(p.name, d.party_name, 'Walk-in') AS party, d.party_gstin AS gstin,
                   s * d.taxable_amount AS taxable, s * d.cgst AS cgst, s * d.sgst AS sgst, s * d.igst AS igst,
                   s * (d.other_charges + d.round_off) AS other, s * d.net_amount AS net, d.type::text AS "docType", d.id AS "docId"
            FROM trade_documents d LEFT JOIN parties p ON p.id = d.party_id
            CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2
              AND ($3::text IS NULL OR d.channel = $3) AND ($4::bigint IS NULL OR d.party_id = $4)
            ORDER BY d.date, d.id
            """, ct, a.From, a.To, a["channel"], a.Id("partyId"));
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("date", "Date", ColType.Date), new("docNo", "Bill no."), new("kind", "Type"), new("channel", "Channel"), new("party", "Customer"),
             new("gstin", "GSTIN"), new("taxable", "Taxable", ColType.Money, true), new("cgst", "CGST", ColType.Money, true), new("sgst", "SGST", ColType.Money, true),
             new("igst", "IGST", ColType.Money, true), new("other", "Freight / round off", ColType.Money, true), new("net", "Bill amount", ColType.Money, true)],
            rows.Select(r => r.Link()).ToList());
    }
}

public class PurchaseRegisterReport(IAppDbContext db) : IReport
{
    public string Key => "purchase-register";
    public string Title => "Purchase register";
    public string Group => "Purchase";
    public string Description => "Every purchase invoice and return with the supplier's bill number and GST.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [TradeParams.From, TradeParams.To, new("partyId", "Supplier", "supplier")];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            SELECT d.date, d.doc_no AS "docNo", CASE WHEN d.type = 'PurchaseReturn' THEN 'Return' ELSE 'Invoice' END AS kind,
                   p.name AS party, d.party_gstin AS gstin, d.reference AS "billNo", d.reference_date AS "billDate",
                   s * d.taxable_amount AS taxable, s * d.cgst AS cgst, s * d.sgst AS sgst, s * d.igst AS igst,
                   s * (d.other_charges + d.round_off) AS other, s * d.net_amount AS net, d.type::text AS "docType", d.id AS "docId"
            FROM trade_documents d LEFT JOIN parties p ON p.id = d.party_id
            CROSS JOIN LATERAL (SELECT {TradeParams.PurchaseSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('PurchaseInvoice', 'PurchaseReturn') AND d.date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR d.party_id = $3)
            ORDER BY d.date, d.id
            """, ct, a.From, a.To, a.Id("partyId"));
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("date", "Date", ColType.Date), new("docNo", "Our no."), new("kind", "Type"), new("party", "Supplier"), new("gstin", "GSTIN"),
             new("billNo", "Supplier bill"), new("billDate", "Bill date", ColType.Date),
             new("taxable", "Taxable", ColType.Money, true), new("cgst", "CGST", ColType.Money, true), new("sgst", "SGST", ColType.Money, true),
             new("igst", "IGST", ColType.Money, true), new("other", "Freight / round off", ColType.Money, true), new("net", "Bill amount", ColType.Money, true)],
            rows.Select(r => r.Link()).ToList());
    }
}

public class DailySalesReport(IAppDbContext db) : IReport
{
    public string Key => "daily-sales";
    public string Title => "Daily sales and collection";
    public string Group => "Sales";
    public string Description => "Day-wise counter and wholesale sales, with counter collection by payment mode.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [TradeParams.From, TradeParams.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            WITH docs AS (
              SELECT d.*, {TradeParams.SalesSign} AS s FROM trade_documents d
              WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2),
            pay AS (
              SELECT d.date, p.mode, SUM(d.s * p.amount) AS amt FROM docs d JOIN doc_payments p ON p.trade_document_id = d.id
              WHERE d.channel = 'Counter' GROUP BY d.date, p.mode)
            SELECT d.date,
                   COUNT(*) FILTER (WHERE d.channel = 'Counter' AND d.type = 'SalesInvoice') AS "counterBills",
                   SUM(CASE WHEN d.channel = 'Counter' THEN d.s * d.net_amount ELSE 0 END) AS "counterNet",
                   COUNT(*) FILTER (WHERE d.channel = 'Wholesale' AND d.type = 'SalesInvoice') AS "wholesaleBills",
                   SUM(CASE WHEN d.channel = 'Wholesale' THEN d.s * d.net_amount ELSE 0 END) AS "wholesaleNet",
                   SUM(d.s * d.net_amount) AS total,
                   (SELECT SUM(amt) FROM pay WHERE pay.date = d.date AND mode = 'Cash') AS cash,
                   (SELECT SUM(amt) FROM pay WHERE pay.date = d.date AND mode = 'Card') AS card,
                   (SELECT SUM(amt) FROM pay WHERE pay.date = d.date AND mode = 'Upi') AS upi,
                   (SELECT SUM(amt) FROM pay WHERE pay.date = d.date AND mode IN ('Bank', 'Credit')) AS credit,
                   (SELECT SUM(amt) FROM pay WHERE pay.date = d.date AND mode = 'CreditVoucher') AS voucher
            FROM docs d GROUP BY d.date ORDER BY d.date
            """, ct, a.From, a.To);
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("date", "Date", ColType.Date), new("counterBills", "Counter bills", ColType.Int, true), new("counterNet", "Counter sales", ColType.Money, true),
             new("wholesaleBills", "Invoices", ColType.Int, true), new("wholesaleNet", "Wholesale sales", ColType.Money, true), new("total", "Total sales", ColType.Money, true),
             new("cash", "Cash", ColType.Money, true), new("card", "Card", ColType.Money, true), new("upi", "UPI", ColType.Money, true),
             new("credit", "Bank / credit", ColType.Money, true), new("voucher", "Credit voucher", ColType.Money, true)], rows);
    }
}

public class SalesAnalysisReport(IAppDbContext db) : IReport
{
    public string Key => "sales-analysis";
    public string Title => "Sales by item, category or brand";
    public string Group => "Sales";
    public string Description => "Quantity, value, cost and gross margin, grouped the way you choose.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params =>
    [
        new("groupBy", "Group by", "select", Default: "item",
            Options: [new("item", "Item"), new("variant", "Item + size / colour"), new("category", "Category"), new("brand", "Brand"), new("party", "Customer"), new("month", "Month")]),
        TradeParams.From, TradeParams.To, TradeParams.Channel, new("categoryId", "Category", "category"),
    ];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var (key, label) = a["groupBy"] switch
        {
            "variant" => ("i.name || COALESCE(' ' || NULLIF(concat_ws('/', v.size, v.color), ''), '') || ' [' || v.sku || ']'", "Item / variant"),
            "category" => ("c.name", "Category"),
            "brand" => ("COALESCE(b.name, '(no brand)')", "Brand"),
            "party" => ("COALESCE(p.name, d.party_name, 'Walk-in customers')", "Customer"),
            "month" => ("to_char(d.date, 'YYYY-MM Mon')", "Month"),
            _ => ("i.name || ' (' || i.code || ')'", "Item"),
        };
        var rows = await Sql.RowsAsync(db, $"""
            SELECT {key} AS name, SUM(s * l.qty) AS qty, SUM(s * l.taxable_amount) AS sales, ROUND(SUM(s * l.qty * {TradeParams.LineCost}), 2) AS cost,
                   COUNT(DISTINCT d.id) FILTER (WHERE d.type = 'SalesInvoice') AS bills
            FROM trade_lines l
            JOIN trade_documents d ON d.id = l.trade_document_id
            JOIN item_variants v ON v.id = l.variant_id JOIN items i ON i.id = v.item_id JOIN categories c ON c.id = i.category_id
            LEFT JOIN brands b ON b.id = i.brand_id LEFT JOIN parties p ON p.id = d.party_id
            CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2
              AND ($3::text IS NULL OR d.channel = $3) AND ($4::bigint IS NULL OR i.category_id = $4)
            GROUP BY 1 ORDER BY {(a["groupBy"] == "month" ? "1" : "3 DESC")}
            """, ct, a.From, a.To, a["channel"], a.Id("categoryId"));
        foreach (var r in rows)
        {
            var margin = r.Dec("sales") - r.Dec("cost");
            r["margin"] = margin;
            r["marginPct"] = r.Dec("sales") == 0 ? null : Math.Round(margin / r.Dec("sales") * 100, 2);
        }
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("name", label), new("bills", "Bills", ColType.Int), new("qty", "Qty", ColType.Qty, true), new("sales", "Sales (taxable)", ColType.Money, true),
             new("cost", "Cost", ColType.Money, true), new("margin", "Gross margin", ColType.Money, true), new("marginPct", "Margin %", ColType.Percent)], rows);
    }
}

public class SalesmanReport(IAppDbContext db) : IReport
{
    public string Key => "salesman-performance";
    public string Title => "Salesman performance and incentive";
    public string Group => "Sales";
    public string Description => "Sales per salesman (line-wise at the counter), with incentive at each salesman's rate.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [TradeParams.From, TradeParams.To, TradeParams.Channel];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            SELECT COALESCE(sm.name, '(not recorded)') AS salesman, sm.incentive_percent AS pct,
                   COUNT(DISTINCT d.id) FILTER (WHERE d.type = 'SalesInvoice') AS bills, SUM(s * l.qty) AS qty,
                   SUM(s * l.taxable_amount) AS sales, SUM(s * l.line_total) AS gross
            FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id
            LEFT JOIN salesmans sm ON sm.id = COALESCE(l.salesman_id, d.salesman_id)
            CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2
              AND ($3::text IS NULL OR d.channel = $3)
            GROUP BY sm.id, sm.name, sm.incentive_percent ORDER BY sales DESC
            """, ct, a.From, a.To, a["channel"]);
        foreach (var r in rows) r["incentive"] = Money.R2(r.Dec("sales") * r.Dec("pct") / 100);
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("salesman", "Salesman"), new("bills", "Bills", ColType.Int, true), new("qty", "Qty", ColType.Qty, true), new("sales", "Sales (taxable)", ColType.Money, true),
             new("gross", "Sales incl. GST", ColType.Money, true), new("pct", "Incentive %", ColType.Percent), new("incentive", "Incentive", ColType.Money, true)], rows);
    }
}

public class AgentCommissionReport(IAppDbContext db) : IReport
{
    public string Key => "agent-commission";
    public string Title => "Agent / broker commission";
    public string Group => "Sales";
    public string Description => "Wholesale invoices booked through agents, with commission on the taxable value.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [TradeParams.From, TradeParams.To, new("agentId", "Agent", "agent")];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var data = await Sql.RowsAsync(db, $"""
            SELECT ag.name AS agent, d.date, d.doc_no AS "docNo", p.name AS party, s * d.taxable_amount AS taxable, s * d.net_amount AS net,
                   d.agent_commission_percent AS pct, ROUND(s * d.taxable_amount * d.agent_commission_percent / 100, 2) AS commission,
                   d.type::text AS "docType", d.id AS "docId"
            FROM trade_documents d JOIN agents ag ON ag.id = d.agent_id LEFT JOIN parties p ON p.id = d.party_id
            CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2
              AND ($3::bigint IS NULL OR d.agent_id = $3)
            ORDER BY ag.name, d.date, d.id
            """, ct, a.From, a.To, a.Id("agentId"));
        var rows = new List<Dictionary<string, object?>>();
        foreach (var g in data.GroupBy(r => (string)r["agent"]!))
        {
            rows.Add(Styled("group", 0, ("date", null), ("docNo", g.Key)));
            rows.AddRange(g.Select(r => { r.Remove("agent"); return r.Link(); }));
            rows.Add(Styled("total", 0, ("docNo", $"Total {g.Key}"), ("taxable", g.Sum(r => r.Dec("taxable"))), ("net", g.Sum(r => r.Dec("net"))),
                ("commission", g.Sum(r => r.Dec("commission")))));
        }
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("docNo", "Invoice"), new("date", "Date", ColType.Date), new("party", "Customer"), new("taxable", "Taxable", ColType.Money, true),
             new("net", "Bill amount", ColType.Money, true), new("pct", "Rate", ColType.Percent), new("commission", "Commission", ColType.Money, true)], rows);
    }
}

public class PendingOrdersReport(IAppDbContext db) : IReport
{
    public string Key => "pending-orders";
    public string Title => "Pending orders";
    public string Group => "Sales";
    public string Description => "Order lines not yet fully delivered (sales) or received (purchase).";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params =>
    [
        new("orderType", "Orders", "select", Default: "SalesOrder", Options: [new("SalesOrder", "Sales orders"), new("PurchaseOrder", "Purchase orders")]),
        new("partyId", "Party", "party"),
    ];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var type = a["orderType"] == "PurchaseOrder" ? "PurchaseOrder" : "SalesOrder";
        var rows = await Sql.RowsAsync(db, """
            SELECT d.doc_no AS "docNo", d.date, p.name AS party, l.description AS item, l.qty AS ordered, COALESCE(c.qty, 0) AS done,
                   l.qty - COALESCE(c.qty, 0) AS pending, l.rate, ROUND((l.qty - COALESCE(c.qty, 0)) * l.rate, 2) AS value,
                   CURRENT_DATE - d.date AS days, d.type::text AS "docType", d.id AS "docId"
            FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id LEFT JOIN parties p ON p.id = d.party_id
            LEFT JOIN LATERAL (SELECT SUM(x.qty) AS qty FROM trade_lines x JOIN trade_documents xd ON xd.id = x.trade_document_id
                               WHERE x.source_line_id = l.id AND xd.status <> 'Cancelled') c ON TRUE
            WHERE d.status = 'Posted' AND d.type = $1 AND l.qty > COALESCE(c.qty, 0) AND ($2::bigint IS NULL OR d.party_id = $2)
            ORDER BY d.date, d.id, l.line_no
            """, ct, type, a.Id("partyId"));
        var purchase = type == "PurchaseOrder";
        return new ReportResult(purchase ? "Pending purchase orders" : "Pending sales orders", $"As on {IndiaTime.Now:dd-MM-yyyy}",
            [new("docNo", "Order"), new("date", "Date", ColType.Date), new("party", purchase ? "Supplier" : "Customer"), new("item", "Item"),
             new("ordered", "Ordered", ColType.Qty), new("done", purchase ? "Received" : "Delivered", ColType.Qty), new("pending", "Pending", ColType.Qty, true),
             new("rate", "Rate", ColType.Money), new("value", "Pending value", ColType.Money, true), new("days", "Days old", ColType.Int)],
            rows.Select(r => r.Link()).ToList());
    }
}

public class BillProfitReport(IAppDbContext db) : IReport
{
    public string Key => "bill-profit";
    public string Title => "Profit by bill";
    public string Group => "Sales";
    public string Description => "Each sales bill and return with its cost and gross profit, lowest margin first to spot bills sold too cheap.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params =>
    [
        TradeParams.From, TradeParams.To, TradeParams.Channel, new("partyId", "Customer", "customer"),
        new("sort", "Order", "select", Default: "margin", Options: [new("margin", "Lowest margin first"), new("date", "By date"), new("profit", "Highest profit first")]),
    ];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            SELECT d.date, d.doc_no AS "docNo", CASE WHEN d.type = 'SalesReturn' THEN 'Return' ELSE 'Invoice' END AS kind, d.channel::text AS channel,
                   COALESCE(p.name, d.party_name, 'Walk-in') AS party, s * d.taxable_amount AS sales,
                   ROUND(s * SUM(l.qty * {TradeParams.LineCost}), 2) AS cost, s * d.net_amount AS net, d.type::text AS "docType", d.id AS "docId"
            FROM trade_documents d
            JOIN trade_lines l ON l.trade_document_id = d.id JOIN item_variants v ON v.id = l.variant_id
            LEFT JOIN parties p ON p.id = d.party_id
            CROSS JOIN LATERAL (SELECT {TradeParams.SalesSign} AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2
              AND ($3::text IS NULL OR d.channel = $3) AND ($4::bigint IS NULL OR d.party_id = $4)
            GROUP BY d.id, p.name, s
            """, ct, a.From, a.To, a["channel"], a.Id("partyId"));
        foreach (var r in rows)
        {
            var profit = r.Dec("sales") - r.Dec("cost");
            r["profit"] = profit;
            r["marginPct"] = r.Dec("sales") == 0 ? null : Math.Round(profit / r.Dec("sales") * 100, 2);
        }
        rows = a["sort"] switch
        {
            "date" => rows.OrderBy(r => (DateOnly)r["date"]!).ThenBy(r => (long)r["docId"]!).ToList(),
            "profit" => rows.OrderByDescending(r => r.Dec("profit")).ToList(),
            _ => rows.OrderBy(r => r["marginPct"] as decimal? ?? decimal.MaxValue).ToList(),
        };
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("date", "Date", ColType.Date), new("docNo", "Bill no."), new("kind", "Type"), new("channel", "Channel"), new("party", "Customer"),
             new("sales", "Sales (taxable)", ColType.Money, true), new("cost", "Cost", ColType.Money, true), new("profit", "Gross profit", ColType.Money, true),
             new("marginPct", "Margin %", ColType.Percent), new("net", "Bill amount", ColType.Money, true)],
            rows.Select(r => r.Link()).ToList());
    }
}
