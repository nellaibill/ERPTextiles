using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;
using static TextileErp.Application.Reports.Row;

namespace TextileErp.Application.Reports;

/// <summary>
/// TDS on receipts, payments and expenses. "Deducted by us" is what must be deposited by the 7th of the next month and
/// filed in Form 26Q; "deducted by customers" is what to match against Form 26AS before claiming it.
/// </summary>
public class TdsReport(IAppDbContext db) : IReport
{
    public string Key => "tds";
    public string Title => "TDS register";
    public string Group => Fin.Group;
    public string Description => "Tax deducted at source: by us from suppliers, agents and the landlord (to deposit), and by customers from us (to claim).";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params =>
    [
        Fin.From, Fin.To,
        new("side", "Show", "select", Default: "us", Options: [new("us", "Deducted by us (to deposit)"), new("customers", "Deducted by customers (to claim)")]),
    ];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var (from, to) = (a.From, a.To);
        var byCustomers = a["side"] == "customers";
        var q = db.Set<Voucher>().AsNoTracking()
            .Where(v => v.Status == DocStatus.Posted && v.TdsAmount > 0 && v.Date >= from && v.Date <= to)
            .Where(v => byCustomers ? v.Type == VoucherType.Receipt : v.Type != VoucherType.Receipt);
        var list = await q.OrderBy(v => v.Date).ThenBy(v => v.Id)
            .Select(v => new { v.Date, v.DocNo, v.Type, Party = v.Party != null ? v.Party.Name : null, Pan = v.Party != null ? v.Party.Pan : null,
                v.Narration, v.TdsSection, v.Amount, v.TdsAmount })
            .ToListAsync(ct);

        var rows = list.Select(v => Of(("date", v.Date), ("docNo", v.DocNo), ("party", v.Party ?? v.Narration ?? v.Type.ToString()),
            ("pan", v.Pan ?? (v.Party is null ? null : "PAN missing")), ("section", v.TdsSection), ("gross", v.Amount + v.TdsAmount),
            ("rate", v.Amount + v.TdsAmount == 0 ? null : Math.Round(v.TdsAmount / (v.Amount + v.TdsAmount) * 100, 2)),
            ("tds", v.TdsAmount), ("net", v.Amount))).ToList();

        // Monthly totals: what to deposit (challan 281) or to find in Form 26AS.
        foreach (var m in list.GroupBy(v => new { v.Date.Year, v.Date.Month }).OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month))
        {
            var month = new DateOnly(m.Key.Year, m.Key.Month, 1);
            var due = m.Key.Month == 3 ? new DateOnly(m.Key.Year, 4, 30) : month.AddMonths(1).AddDays(6);
            rows.Add(Styled("muted", 0, ("party", $"{month:MMM yyyy}: {m.Sum(x => x.TdsAmount):N2}" + (byCustomers ? "" : $", deposit by {due:dd-MM-yyyy}"))));
        }

        return new ReportResult(byCustomers ? "TDS deducted by customers" : "TDS deducted by us", ReportArgs.Period(from, to),
        [
            new("date", "Date", ColType.Date), new("docNo", "Voucher"), new("party", "Party / payee"), new("pan", "PAN"), new("section", "Section"),
            new("gross", byCustomers ? "Amount settled" : "Amount paid", ColType.Money, true), new("rate", "Rate %", ColType.Percent),
            new("tds", "TDS", ColType.Money, true), new("net", byCustomers ? "Received" : "Paid", ColType.Money, true),
        ], rows);
    }
}
