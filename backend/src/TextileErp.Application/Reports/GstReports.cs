using TextileErp.Domain;
using static TextileErp.Application.Reports.Row;

namespace TextileErp.Application.Reports;

internal static class GstCols
{
    public const string Group = "GST";
    public static readonly ReportParam From = new("from", "From", "from", Default: "lastMonth");
    public static readonly ReportParam To = new("to", "To", "to", Default: "lastMonthEnd");
    public static ReportColumn[] Tax =>
        [new("taxable", "Taxable value", ColType.Money, true), new("igst", "IGST", ColType.Money, true), new("cgst", "CGST", ColType.Money, true), new("sgst", "SGST", ColType.Money, true)];
    public static string Pos(object? code) => code is string c && c != "" ? $"{c}-{Gst.StateName(c)}" : "";
    /// <summary>B2C invoices above this value to another state are reported one by one (B2CL).</summary>
    public const decimal B2clLimit = 100000m;
}

public class HsnSummaryReport(IAppDbContext db) : IReport
{
    public string Key => "hsn-summary";
    public string Title => "HSN summary";
    public string Group => GstCols.Group;
    public string Description => "HSN-wise quantity, value and tax for GSTR-1 table 12 (sales) or your own records (purchases). Net of returns.";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params =>
        [new("side", "For", "select", Default: "Sales", Options: [new("Sales", "Sales (GSTR-1)"), new("Purchase", "Purchases")]), GstCols.From, GstCols.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var purchase = a["side"] == "Purchase";
        var rows = await Sql.RowsAsync(db, """
            SELECT COALESCE(NULLIF(l.hsn_code, ''), '(none)') AS hsn, MIN(l.description) AS description, COALESCE(MAX(u.gst_uqc), l.uom) AS uqc,
                   l.tax_rate AS rate, SUM(s * l.qty) AS qty, SUM(s * l.line_total) AS total,
                   SUM(s * l.taxable_amount) AS taxable, SUM(s * l.igst) AS igst, SUM(s * l.cgst) AS cgst, SUM(s * l.sgst) AS sgst
            FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id LEFT JOIN uoms u ON u.code = l.uom
            CROSS JOIN LATERAL (SELECT CASE WHEN d.type IN ('SalesReturn', 'PurchaseReturn') THEN -1 ELSE 1 END AS s) x
            WHERE d.status = 'Posted' AND d.type = ANY($3) AND d.date BETWEEN $1 AND $2
            GROUP BY 1, l.uom, l.tax_rate ORDER BY 1, l.tax_rate
            """, ct, a.From, a.To, purchase ? new[] { "PurchaseInvoice", "PurchaseReturn" } : new[] { "SalesInvoice", "SalesReturn" });
        return new ReportResult(purchase ? "HSN summary of purchases" : "HSN summary of sales (GSTR-1 table 12)", ReportArgs.Period(a.From, a.To),
            [new("hsn", "HSN"), new("description", "Description"), new("uqc", "UQC"), new("qty", "Total qty", ColType.Qty), new("rate", "Rate", ColType.Percent),
             new("total", "Total value", ColType.Money, true), .. GstCols.Tax], rows);
    }
}

public class Gstr1B2bReport(IAppDbContext db) : IReport
{
    public string Key => "gstr1-b2b";
    public string Title => "GSTR-1 B2B invoices";
    public string Group => GstCols.Group;
    public string Description => "Invoices to GST-registered customers, rate-wise (GSTR-1 table 4A).";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [GstCols.From, GstCols.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var rows = await Sql.RowsAsync(db, """
            SELECT d.party_gstin AS gstin, COALESCE(p.name, d.party_name) AS party, d.doc_no AS "docNo", d.date, d.net_amount AS value,
                   d.place_of_supply AS pos, 'N' AS rc, l.tax_rate AS rate,
                   SUM(l.taxable_amount) AS taxable, SUM(l.igst) AS igst, SUM(l.cgst) AS cgst, SUM(l.sgst) AS sgst, d.type::text AS "docType", d.id AS "docId"
            FROM trade_documents d JOIN trade_lines l ON l.trade_document_id = d.id LEFT JOIN parties p ON p.id = d.party_id
            WHERE d.status = 'Posted' AND d.type = 'SalesInvoice' AND d.date BETWEEN $1 AND $2 AND COALESCE(d.party_gstin, '') <> ''
            GROUP BY d.id, p.name, l.tax_rate ORDER BY d.date, d.id, l.tax_rate
            """, ct, a.From, a.To);
        foreach (var r in rows) r["pos"] = GstCols.Pos(r["pos"]);
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("gstin", "GSTIN of recipient"), new("party", "Receiver name"), new("docNo", "Invoice no."), new("date", "Invoice date", ColType.Date),
             new("value", "Invoice value", ColType.Money), new("pos", "Place of supply"), new("rc", "Reverse charge"), new("rate", "Rate", ColType.Percent), .. GstCols.Tax],
            rows.Select(r => r.Link()).ToList());
    }
}

public class Gstr1B2cReport(IAppDbContext db) : IReport
{
    public string Key => "gstr1-b2c";
    public string Title => "GSTR-1 B2C (large and small)";
    public string Group => GstCols.Group;
    public string Description => "Sales to unregistered customers: large inter-state invoices one by one (table 5), the rest summarised by state and rate (table 7).";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [GstCols.From, GstCols.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var lines = await Sql.RowsAsync(db, """
            SELECT d.id, d.type::text AS type, d.doc_no AS "docNo", d.date, d.net_amount AS value, d.place_of_supply AS pos, d.is_inter_state AS inter,
                   l.tax_rate AS rate, SUM(l.taxable_amount) AS taxable, SUM(l.igst) AS igst, SUM(l.cgst) AS cgst, SUM(l.sgst) AS sgst
            FROM trade_documents d JOIN trade_lines l ON l.trade_document_id = d.id
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2 AND COALESCE(d.party_gstin, '') = ''
            GROUP BY d.id, l.tax_rate ORDER BY d.date, d.id
            """, ct, a.From, a.To);
        bool Large(Dictionary<string, object?> r) => (string)r["type"]! == "SalesInvoice" && (bool)r["inter"]! && r.Dec("value") > GstCols.B2clLimit;

        var rows = new List<Dictionary<string, object?>> { Styled("header", 0, ("name", $"B2C large: inter-state invoices above ₹{GstCols.B2clLimit:N0} (table 5)")) };
        foreach (var r in lines.Where(Large))
            rows.Add(Of(("name", r["docNo"]), ("date", r["date"]), ("value", r["value"]), ("pos", GstCols.Pos(r["pos"])), ("rate", r["rate"]),
                ("taxable", r["taxable"]), ("igst", r["igst"]), ("cgst", r["cgst"]), ("sgst", r["sgst"]), ("_doc", new { type = "SalesInvoice", id = (long)r["id"]! })));
        rows.Add(Styled("header", 0, ("name", "B2C small: summary by place of supply and rate, net of returns (table 7)")));
        foreach (var g in lines.Where(r => !Large(r)).GroupBy(r => ((string)r["pos"]!, r.Dec("rate"), (bool)r["inter"]!)).OrderBy(g => g.Key.Item1).ThenBy(g => g.Key.Item2))
        {
            decimal Sum(string k) => g.Sum(r => ((string)r["type"]! == "SalesReturn" ? -1 : 1) * r.Dec(k));
            rows.Add(Of(("name", g.Key.Item3 ? "Inter-state" : "Intra-state"), ("pos", GstCols.Pos(g.Key.Item1)), ("rate", g.Key.Item2),
                ("taxable", Sum("taxable")), ("igst", Sum("igst")), ("cgst", Sum("cgst")), ("sgst", Sum("sgst"))));
        }
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("name", "Invoice / type"), new("date", "Date", ColType.Date), new("value", "Invoice value", ColType.Money), new("pos", "Place of supply"),
             new("rate", "Rate", ColType.Percent), .. GstCols.Tax], rows);
    }
}

public class Gstr1CdnReport(IAppDbContext db) : IReport
{
    public string Key => "gstr1-cdn";
    public string Title => "GSTR-1 credit notes (sales returns)";
    public string Group => GstCols.Group;
    public string Description => "Sales returns as credit notes: registered customers (table 9B CDNR) and unregistered (CDNUR).";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [GstCols.From, GstCols.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var data = await Sql.RowsAsync(db, """
            SELECT COALESCE(d.party_gstin, '') <> '' AS registered, d.party_gstin AS gstin, COALESCE(p.name, d.party_name, 'Walk-in') AS party,
                   d.doc_no AS "docNo", d.date, d.net_amount AS value, d.place_of_supply AS pos, l.tax_rate AS rate,
                   (SELECT string_agg(DISTINCT sd.doc_no, ', ') FROM trade_lines x JOIN trade_lines sl ON sl.id = x.source_line_id
                      JOIN trade_documents sd ON sd.id = sl.trade_document_id WHERE x.trade_document_id = d.id) AS original,
                   SUM(l.taxable_amount) AS taxable, SUM(l.igst) AS igst, SUM(l.cgst) AS cgst, SUM(l.sgst) AS sgst, d.type::text AS "docType", d.id AS "docId"
            FROM trade_documents d JOIN trade_lines l ON l.trade_document_id = d.id LEFT JOIN parties p ON p.id = d.party_id
            WHERE d.status = 'Posted' AND d.type = 'SalesReturn' AND d.date BETWEEN $1 AND $2
            GROUP BY d.id, p.name, l.tax_rate ORDER BY 1 DESC, d.date, d.id
            """, ct, a.From, a.To);
        var rows = new List<Dictionary<string, object?>>();
        foreach (var g in data.GroupBy(r => (bool)r["registered"]!))
        {
            rows.Add(Styled("header", 0, ("gstin", g.Key ? "Registered customers (CDNR)" : "Unregistered customers (CDNUR)")));
            rows.AddRange(g.Select(r => { r.Remove("registered"); r["pos"] = GstCols.Pos(r["pos"]); return r.Link(); }));
        }
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("gstin", "GSTIN"), new("party", "Customer"), new("docNo", "Note no."), new("date", "Note date", ColType.Date), new("original", "Against invoice"),
             new("value", "Note value", ColType.Money), new("pos", "Place of supply"), new("rate", "Rate", ColType.Percent), .. GstCols.Tax], rows);
    }
}

public class Gstr3bReport(IAppDbContext db) : IReport
{
    public string Key => "gstr3b";
    public string Title => "GSTR-3B summary";
    public string Group => GstCols.Group;
    public string Description => "Outward tax, input tax credit and the tax payable in cash after set-off, for filing GSTR-3B.";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [GstCols.From, GstCols.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var t = (await Sql.RowsAsync(db, """
            SELECT CASE WHEN d.type IN ('SalesInvoice', 'SalesReturn') THEN 'out' ELSE 'in' END AS side, l.tax_rate > 0 AS taxed,
                   SUM(s * l.taxable_amount) AS taxable, SUM(s * l.igst) AS igst, SUM(s * l.cgst) AS cgst, SUM(s * l.sgst) AS sgst
            FROM trade_lines l JOIN trade_documents d ON d.id = l.trade_document_id
            CROSS JOIN LATERAL (SELECT CASE WHEN d.type IN ('SalesReturn', 'PurchaseReturn') THEN -1 ELSE 1 END AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn', 'PurchaseInvoice', 'PurchaseReturn') AND d.date BETWEEN $1 AND $2
            GROUP BY 1, 2
            """, ct, a.From, a.To)).ToList();
        var interB2c = await Sql.RowsAsync(db, """
            SELECT d.place_of_supply AS pos, SUM(s * d.taxable_amount) AS taxable, SUM(s * d.igst) AS igst
            FROM trade_documents d CROSS JOIN LATERAL (SELECT CASE WHEN d.type = 'SalesReturn' THEN -1 ELSE 1 END AS s) x
            WHERE d.status = 'Posted' AND d.type IN ('SalesInvoice', 'SalesReturn') AND d.date BETWEEN $1 AND $2
              AND d.is_inter_state AND COALESCE(d.party_gstin, '') = ''
            GROUP BY 1 ORDER BY 1
            """, ct, a.From, a.To);

        decimal Get(string side, bool taxed, string k) => t.Where(r => (string)r["side"]! == side && (bool)r["taxed"]! == taxed).Sum(r => r.Dec(k));
        var (oI, oC, oS) = (Get("out", true, "igst"), Get("out", true, "cgst"), Get("out", true, "sgst"));
        var (iI, iC, iS) = (Get("in", true, "igst") + Get("in", false, "igst"), Get("in", true, "cgst") + Get("in", false, "cgst"), Get("in", true, "sgst") + Get("in", false, "sgst"));

        // Set-off order under the CGST Act: IGST credit against IGST, then CGST, then SGST; CGST credit against CGST then IGST;
        // SGST credit against SGST then IGST. CGST and SGST credit never cross.
        var (pI, pC, pS) = (oI, oC, oS);
        var (cI, cC, cS) = (iI, iC, iS);
        static void Use(ref decimal credit, ref decimal payable) { var u = Math.Min(credit, payable); credit -= u; payable -= u; }
        Use(ref cI, ref pI); Use(ref cI, ref pC); Use(ref cI, ref pS);
        Use(ref cC, ref pC); Use(ref cC, ref pI);
        Use(ref cS, ref pS); Use(ref cS, ref pI);

        var rows = new List<Dictionary<string, object?>>
        {
            Styled("header", 0, ("section", "3.1 Outward supplies")),
            Of(("section", "3.1(a)"), ("description", "Outward taxable supplies (other than zero rated, nil rated and exempted)"),
                ("taxable", Get("out", true, "taxable")), ("igst", oI), ("cgst", oC), ("sgst", oS)),
            Of(("section", "3.1(c)"), ("description", "Other outward supplies (nil rated, exempted)"), ("taxable", Get("out", false, "taxable"))),
            Styled("header", 0, ("section", "3.2 Inter-state supplies to unregistered persons")),
        };
        rows.AddRange(interB2c.Select(r => Of(("section", ""), ("description", GstCols.Pos(r["pos"])), ("taxable", r["taxable"]), ("igst", r["igst"]))));
        rows.AddRange(
        [
            Styled("header", 0, ("section", "4 Eligible ITC")),
            Of(("section", "4(A)(5)"), ("description", "All other ITC (purchases, net of purchase returns)"), ("taxable", Get("in", true, "taxable") + Get("in", false, "taxable")),
                ("igst", iI), ("cgst", iC), ("sgst", iS)),
            Styled("header", 0, ("section", "6.1 Payment of tax")),
            Styled("total", 0, ("section", ""), ("description", "Tax payable in cash after set-off"), ("igst", pI), ("cgst", pC), ("sgst", pS)),
            Styled("muted", 0, ("section", ""), ("description", "ITC carried forward"), ("igst", cI), ("cgst", cC), ("sgst", cS)),
        ]);
        return new ReportResult(Title, ReportArgs.Period(a.From, a.To),
            [new("section", "Table"), new("description", "Nature of supplies"), .. GstCols.Tax], rows, ShowTotals: false);
    }
}
