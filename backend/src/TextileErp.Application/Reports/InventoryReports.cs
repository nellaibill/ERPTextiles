using TextileErp.Domain;
using TextileErp.Application.Inventory;
using static TextileErp.Application.Reports.Row;

namespace TextileErp.Application.Reports;

internal static class StockSql
{
    public const string Variant = "i.name || COALESCE(' ' || NULLIF(concat_ws('/', v.size, v.color), ''), '')";
    /// <summary>An item's cost today: its weighted-average cost, or its purchase price before it has one.</summary>
    public const string Cost = "COALESCE(NULLIF(v.avg_cost, 0), v.purchase_price)";
    /// <summary>
    /// Stock value of a group of movements: each moved at its own cost, so the sum is the value at average cost
    /// on that date. Nothing left means no value (drops rounding left in the last paisa).
    /// </summary>
    public const string Value = "CASE WHEN COALESCE(SUM(m.qty_in - m.qty_out), 0) <> 0 THEN SUM((m.qty_in - m.qty_out) * m.rate) ELSE 0 END";
    public static readonly ReportParam Location = new("locationId", "Location", "location");
    public static readonly ReportParam Category = new("categoryId", "Category", "category");
}

public class StockSummaryReport(IAppDbContext db) : IReport
{
    public string Key => "stock-summary";
    public string Title => "Stock summary";
    public string Group => "Inventory";
    public string Description => "Quantity and value of every item on a date (valued at weighted-average cost).";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [new("asOf", "As on", "date"), StockSql.Location, StockSql.Category, new("showZero", "Include zero stock", "bool")];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            SELECT i.code, {StockSql.Variant} AS item, v.sku, c.name AS category, u.code AS uom,
                   COALESCE(SUM(m.qty_in - m.qty_out), 0) AS qty,
                   CASE WHEN COALESCE(SUM(m.qty_in - m.qty_out), 0) <> 0 THEN ROUND({StockSql.Value} / SUM(m.qty_in - m.qty_out), 2)
                        ELSE ROUND({StockSql.Cost}, 2) END AS rate,
                   ROUND({StockSql.Value}, 2) AS value, v.sale_price AS mrp,
                   ROUND(COALESCE(SUM(m.qty_in - m.qty_out), 0) * v.sale_price, 2) AS "saleValue"
            FROM item_variants v JOIN items i ON i.id = v.item_id JOIN categories c ON c.id = i.category_id JOIN uoms u ON u.id = i.uom_id
            LEFT JOIN stock_movements m ON m.variant_id = v.id AND m.date <= $1 AND ($2::bigint IS NULL OR m.location_id = $2)
            WHERE ($3::bigint IS NULL OR i.category_id = $3)
            GROUP BY i.code, i.name, v.id, v.size, v.color, v.sku, c.name, u.code, v.avg_cost, v.purchase_price, v.sale_price
            HAVING $4 OR COALESCE(SUM(m.qty_in - m.qty_out), 0) <> 0
            ORDER BY c.name, i.name, v.sku
            """, ct, a.AsOf, a.Id("locationId"), a.Id("categoryId"), a.Flag("showZero"));
        return new ReportResult(Title, $"As on {a.AsOf:dd-MM-yyyy}",
            [new("code", "Code"), new("item", "Item"), new("sku", "SKU"), new("category", "Category"), new("uom", "Unit"), new("qty", "Stock", ColType.Qty, true),
             new("rate", "Cost rate", ColType.Money), new("value", "Stock value", ColType.Money, true), new("mrp", "Sale price", ColType.Money),
             new("saleValue", "Value at sale price", ColType.Money, true)], rows);
    }
}

public class StockMovementReport(IAppDbContext db) : IReport
{
    public string Key => "stock-movement";
    public string Title => "Stock movement (opening, in, out, closing)";
    public string Group => "Inventory";
    public string Description => "For each item: opening stock, purchases and other receipts, sales and other issues, closing stock.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [TradeParams.From, TradeParams.To, StockSql.Location, StockSql.Category];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, $"""
            SELECT {StockSql.Variant} AS item, v.sku, u.code AS uom,
                   COALESCE(SUM(m.qty_in - m.qty_out) FILTER (WHERE m.date < $1), 0) AS opening,
                   COALESCE(SUM(m.qty_in - m.qty_out) FILTER (WHERE m.date >= $1 AND m.doc_type IN ('GoodsReceipt', 'PurchaseInvoice', 'PurchaseReturn')), 0) AS purchased,
                   COALESCE(SUM(m.qty_out - m.qty_in) FILTER (WHERE m.date >= $1 AND m.doc_type IN ('SalesInvoice', 'DeliveryChallan', 'SalesReturn')), 0) AS sold,
                   COALESCE(SUM(m.qty_in - m.qty_out) FILTER (WHERE m.date >= $1 AND m.doc_type NOT IN ('GoodsReceipt', 'PurchaseInvoice', 'PurchaseReturn', 'SalesInvoice', 'DeliveryChallan', 'SalesReturn')), 0) AS other,
                   COALESCE(SUM(m.qty_in - m.qty_out), 0) AS closing, {StockSql.Value} AS "closingValue"
            FROM item_variants v JOIN items i ON i.id = v.item_id JOIN uoms u ON u.id = i.uom_id
            JOIN stock_movements m ON m.variant_id = v.id AND m.date <= $2 AND ($3::bigint IS NULL OR m.location_id = $3)
            WHERE ($4::bigint IS NULL OR i.category_id = $4)
            GROUP BY i.name, v.id, v.size, v.color, v.sku, u.code
            ORDER BY i.name, v.sku
            """, ct, a.From, a.To, a.Id("locationId"), a.Id("categoryId"));
        foreach (var r in rows) r["value"] = Money.R2(r.Dec("closingValue"));
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("item", "Item"), new("sku", "SKU"), new("uom", "Unit"), new("opening", "Opening", ColType.Qty, true), new("purchased", "Purchased (net)", ColType.Qty, true),
             new("sold", "Sold (net)", ColType.Qty, true), new("other", "Transfers / adjustments", ColType.Qty, true), new("closing", "Closing", ColType.Qty, true),
             new("value", "Closing value", ColType.Money, true)], rows);
    }
}

public class StockLedgerReport(IAppDbContext db) : IReport
{
    public string Key => "stock-ledger";
    public string Title => "Stock ledger (item movement)";
    public string Group => "Inventory";
    public string Description => "Every receipt and issue of an item with running balance.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [new("itemId", "Item", "item", Required: true), TradeParams.From, TradeParams.To, StockSql.Location];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var itemId = a.Id("itemId") ?? throw new DomainException("Choose the item.");
        var data = await Sql.RowsAsync(db, $"""
            SELECT v.id AS vid, {StockSql.Variant} AS variant, m.date, m.doc_no AS "docNo", m.doc_type AS "docType", m.doc_id AS "docId",
                   loc.name AS location, lt.lot_no AS lot, m.qty_in AS "in", m.qty_out AS "out", m.is_reversal AS rev
            FROM stock_movements m JOIN item_variants v ON v.id = m.variant_id JOIN items i ON i.id = v.item_id
            JOIN locations loc ON loc.id = m.location_id LEFT JOIN lots lt ON lt.id = m.lot_id
            WHERE i.id = $1 AND m.date <= $3 AND ($4::bigint IS NULL OR m.location_id = $4) AND m.doc_type <> '{StockMoveTypes.PurchaseCost}'
            ORDER BY v.sku, m.date, m.id
            """, ct, itemId, a.From, a.To, a.Id("locationId"));
        var rows = new List<Dictionary<string, object?>>();
        foreach (var g in data.GroupBy(r => (long)r["vid"]!))
        {
            var before = g.Where(r => (DateOnly)r["date"]! < a.From).ToList();
            var bal = before.Sum(r => r.Dec("in") - r.Dec("out"));
            rows.Add(Styled("group", 0, ("date", null), ("docNo", (string)g.First()["variant"]!)));
            rows.Add(Styled("muted", 0, ("docNo", "Opening"), ("balance", bal)));
            foreach (var r in g.Except(before))
            {
                bal += r.Dec("in") - r.Dec("out");
                var type = (string)r["docType"]!;
                rows.Add(Of(("date", r["date"]), ("docNo", r["docNo"]), ("type", Label(type) + ((bool)r["rev"]! ? " (cancelled)" : "")),
                    ("location", r["location"]), ("lot", r["lot"]), ("in", r.Dec("in") == 0 ? null : r["in"]), ("out", r.Dec("out") == 0 ? null : r["out"]),
                    ("balance", bal), ("_doc", new { type, id = (long)r["docId"]! })));
            }
            rows.Add(Styled("total", 0, ("docNo", "Closing"), ("balance", bal)));
        }
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("date", "Date", ColType.Date), new("docNo", "Doc no."), new("type", "Type"), new("location", "Location"), new("lot", "Roll / lot"),
             new("in", "In", ColType.Qty), new("out", "Out", ColType.Qty), new("balance", "Balance", ColType.Qty)], rows, ShowTotals: false);
    }

    internal static string Label(string docType) => docType switch
    {
        "StockOpening" => "Opening stock",
        "StockTransfer" => "Transfer",
        "StockAdjustment" => "Adjustment",
        "StockStockCount" => "Stock count",
        "GoodsReceipt" => "Goods receipt",
        "PurchaseInvoice" => "Purchase",
        "PurchaseReturn" => "Purchase return",
        "DeliveryChallan" => "Delivery challan",
        "SalesInvoice" => "Sale",
        "SalesReturn" => "Sales return",
        _ => docType,
    };
}

public class StockAgingReport(IAppDbContext db) : IReport
{
    public string Key => "stock-aging";
    public string Title => "Stock aging";
    public string Group => "Inventory";
    public string Description => "How long current stock has been lying, by when it came in (oldest stock assumed sold first).";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [StockSql.Category];

    private static readonly (int Days, string Key, string Title)[] Buckets =
        [(30, "d30", "0–30 days"), (90, "d90", "31–90"), (180, "d180", "91–180"), (365, "d365", "181–365"), (int.MaxValue, "older", "Over a year")];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var stock = await Sql.RowsAsync(db, $"""
            SELECT v.id, {StockSql.Variant} AS item, v.sku, ROUND({StockSql.Cost}, 2) AS rate, SUM(m.qty_in - m.qty_out) AS qty
            FROM stock_movements m JOIN item_variants v ON v.id = m.variant_id JOIN items i ON i.id = v.item_id
            WHERE ($1::bigint IS NULL OR i.category_id = $1)
            GROUP BY v.id, i.name, v.size, v.color, v.sku, v.avg_cost, v.purchase_price HAVING SUM(m.qty_in - m.qty_out) > 0 ORDER BY i.name, v.sku
            """, ct, a.Id("categoryId"));
        // Receipts from outside (not transfers between locations), newest first, excluding cancelled documents.
        var receipts = (await Sql.RowsAsync(db, $"""
            SELECT m.variant_id AS vid, m.date, m.qty_in AS qty FROM stock_movements m
            WHERE m.qty_in > 0 AND NOT m.is_reversal AND m.doc_type NOT IN ('StockTransfer', '{StockMoveTypes.PurchaseCost}')
              AND NOT EXISTS (SELECT 1 FROM stock_movements r WHERE r.is_reversal AND r.doc_type = m.doc_type AND r.doc_id = m.doc_id)
            ORDER BY m.date DESC, m.id DESC
            """, ct)).GroupBy(r => (long)r["vid"]!).ToDictionary(g => g.Key, g => g.ToList());

        var today = IndiaTime.Today;
        var rows = new List<Dictionary<string, object?>>();
        foreach (var s in stock)
        {
            var left = s.Dec("qty");
            var b = new decimal[Buckets.Length];
            var oldest = today;
            foreach (var r in receipts.GetValueOrDefault((long)s["id"]!) ?? [])
            {
                if (left <= 0) break;
                var take = Math.Min(left, r.Dec("qty"));
                var date = (DateOnly)r["date"]!;
                b[Array.FindIndex(Buckets, x => today.DayNumber - date.DayNumber <= x.Days)] += take;
                left -= take;
                oldest = date;
            }
            b[^1] += Math.Max(left, 0);
            var row = Of(("item", s["item"]), ("sku", s["sku"]), ("qty", s["qty"]), ("value", Money.R2(s.Dec("qty") * s.Dec("rate"))), ("since", oldest));
            for (var i = 0; i < Buckets.Length; i++) row[Buckets[i].Key] = b[i] == 0 ? null : b[i];
            rows.Add(row);
        }
        return new ReportResult(Title, $"As on {today:dd-MM-yyyy}",
            [new("item", "Item"), new("sku", "SKU"), new("qty", "Stock", ColType.Qty, true), new("value", "Value", ColType.Money, true),
             .. Buckets.Select(x => new ReportColumn(x.Key, x.Title, ColType.Qty, true)), new("since", "Oldest stock from", ColType.Date)], rows);
    }
}

public class ReorderReport(IAppDbContext db) : IReport
{
    public string Key => "low-stock";
    public string Title => "Low stock (reorder)";
    public string Group => "Inventory";
    public string Description => "Items at or below their reorder level, with average daily sales over the last 30 days.";
    public string Permission => Permissions.ReportsView;
    public IReadOnlyList<ReportParam> Params => [StockSql.Category];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await LowStockAsync(db, a.Id("categoryId"), 1000, ct);
        return new ReportResult(Title, $"As on {IndiaTime.Now:dd-MM-yyyy}",
            [new("code", "Code"), new("item", "Item"), new("category", "Category"), new("uom", "Unit"), new("stock", "Stock", ColType.Qty),
             new("reorder", "Reorder level", ColType.Qty), new("shortfall", "Shortfall", ColType.Qty), new("sold30", "Sold in 30 days", ColType.Qty),
             new("lastCost", "Last cost", ColType.Money)], rows);
    }

    internal static Task<List<Dictionary<string, object?>>> LowStockAsync(IAppDbContext db, long? categoryId, int limit, CancellationToken ct) =>
        Sql.RowsAsync(db, """
            SELECT i.code, i.name AS item, c.name AS category, u.code AS uom, COALESCE(st.qty, 0) AS stock, i.reorder_level AS reorder,
                   i.reorder_level - COALESCE(st.qty, 0) AS shortfall, COALESCE(sold.qty, 0) AS sold30,
                   (SELECT MAX(v.purchase_price) FROM item_variants v WHERE v.item_id = i.id) AS "lastCost"
            FROM items i JOIN categories c ON c.id = i.category_id JOIN uoms u ON u.id = i.uom_id
            LEFT JOIN LATERAL (SELECT SUM(b.quantity) AS qty FROM stock_balances b JOIN item_variants v ON v.id = b.variant_id WHERE v.item_id = i.id) st ON TRUE
            LEFT JOIN LATERAL (SELECT SUM(m.qty_out - m.qty_in) AS qty FROM stock_movements m JOIN item_variants v ON v.id = m.variant_id
                               WHERE v.item_id = i.id AND m.doc_type IN ('SalesInvoice', 'SalesReturn', 'DeliveryChallan') AND m.date > CURRENT_DATE - 30) sold ON TRUE
            WHERE i.is_active AND i.reorder_level > 0 AND COALESCE(st.qty, 0) <= i.reorder_level AND ($1::bigint IS NULL OR i.category_id = $1)
            ORDER BY (i.reorder_level - COALESCE(st.qty, 0)) / i.reorder_level DESC, i.name
            LIMIT $2
            """, ct, categoryId, limit);
}
