using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Accounts;
using TextileErp.Domain;
using static TextileErp.Application.Reports.Row;

namespace TextileErp.Application.Reports;

internal static class Fin
{
    public const string Group = "Accounts";
    public static readonly ReportParam AsOf = new("asOf", "As on", "date");
    public static readonly ReportParam From = new("from", "From", "from");
    public static readonly ReportParam To = new("to", "To", "to");
    /// <summary>Show a debit-positive amount in the right column.</summary>
    public static (object? Dr, object? Cr) Split(decimal v) => v >= 0 ? (v == 0 ? null : v, null) : (null, -v);
}

public class TrialBalanceReport(BooksService books) : IReport
{
    public string Key => "trial-balance";
    public string Title => "Trial balance";
    public string Group => Fin.Group;
    public string Description => "Closing balance of every account; debits equal credits.";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [Fin.AsOf];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var asOf = a.AsOf;
        var fyStart = FinancialYear.For(asOf).start;
        var accounts = await books.AccountsAsync(ct);
        var openings = await books.OpeningsAsync(accounts, asOf, ct);
        var all = await books.MovementsAsync(null, asOf, ct);
        var year = await books.MovementsAsync(fyStart, asOf, ct);
        var openingStock = await books.StockValueAsync(fyStart, asOf, ct);
        var initialStock = await books.InitialStockAsync(asOf, ct);

        var rows = new List<Dictionary<string, object?>>();
        decimal priorRevenue = 0;
        foreach (var g in accounts.GroupBy(x => x.Group).OrderBy(x => Order(x.Key)))
        {
            var lines = new List<(string Name, decimal Bal)>();
            foreach (var acc in g.OrderBy(x => x.Name))
            {
                decimal bal;
                if (BooksService.IsRevenue(acc))
                {
                    var (dr, cr) = year.GetValueOrDefault(acc.Id);
                    var (adr, acr) = all.GetValueOrDefault(acc.Id);
                    bal = dr - cr;
                    priorRevenue += (adr - acr) - bal;
                }
                else
                {
                    var (dr, cr) = all.GetValueOrDefault(acc.Id);
                    bal = openings.GetValueOrDefault(acc.Id) + dr - cr;
                }
                if (bal != 0) lines.Add((acc.Name, bal));
            }
            if (lines.Count == 0) continue;
            rows.Add(Styled("group", 0, ("account", g.Key)));
            foreach (var (name, bal) in lines)
            {
                var (dr, cr) = Fin.Split(bal);
                rows.Add(Of(("account", name), ("debit", dr), ("credit", cr), ("_indent", 1)));
            }
        }
        if (openingStock != 0)
        {
            var (dr, cr) = Fin.Split(openingStock);
            rows.Insert(0, Of(("account", "Opening stock"), ("debit", dr), ("credit", cr)));
        }
        // Earlier years' profit or loss (income and expenses of past years, adjusted for the stock carried in).
        var prior = priorRevenue - (openingStock - initialStock);
        if (prior != 0)
        {
            var (dr, cr) = Fin.Split(prior);
            rows.Add(Of(("account", "Profit & loss of earlier years"), ("debit", dr), ("credit", cr)));
        }
        return new ReportResult(Title, $"As on {asOf:dd-MM-yyyy}",
            [new("account", "Account"), new("debit", "Debit", ColType.Money, true), new("credit", "Credit", ColType.Money, true)], rows);
    }

    internal static int Order(string group) => Array.FindIndex(AccountGroups.All, x => x.Group == group) is var i and >= 0 ? i : 99;
}

public class ProfitLossReport(BooksService books) : IReport
{
    public string Key => "profit-loss";
    public string Title => "Profit & loss";
    public string Group => Fin.Group;
    public string Description => "Trading and profit & loss account for a period, with gross and net profit.";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [Fin.From, Fin.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var (from, to) = (a.From, a.To);
        var accounts = await books.AccountsAsync(ct);
        var mov = await books.MovementsAsync(from, to, ct);
        var opening = await books.StockValueAsync(from, to, ct);
        var closing = await books.StockValueAsync(to.AddDays(1), to, ct);
        var p = await PnL.BuildAsync(accounts, mov, opening, closing);
        return new ReportResult(Title, ReportArgs.Period(from, to),
            [new("particulars", "Particulars"), new("amount", "Amount", ColType.Money), new("total", "Total", ColType.Money)], p.Rows, ShowTotals: false);
    }
}

/// <summary>Builds the vertical trading and P&L statement; also gives the net profit to the balance sheet.</summary>
internal static class PnL
{
    public record Result(List<Dictionary<string, object?>> Rows, decimal NetProfit);

    public static Task<Result> BuildAsync(List<LedgerAccount> accounts, Dictionary<long, (decimal Debit, decimal Credit)> mov, decimal openingStock, decimal closingStock)
    {
        var rows = new List<Dictionary<string, object?>>();
        decimal Bal(LedgerAccount x) { var (dr, cr) = mov.GetValueOrDefault(x.Id); return dr - cr; }
        List<(string Name, decimal Amt)> Group(string g, bool credit) =>
            accounts.Where(x => x.Group == g).Select(x => (x.Name, credit ? -Bal(x) : Bal(x))).Where(x => x.Item2 != 0).OrderBy(x => x.Name).ToList();

        var sales = Group(AccountGroups.Sales, credit: true);
        var purchases = Group(AccountGroups.Purchase, credit: false);
        var direct = Group(AccountGroups.DirectExpenses, credit: false);
        var incomes = Group(AccountGroups.IndirectIncomes, credit: true);
        var expenses = Group(AccountGroups.IndirectExpenses, credit: false);

        rows.Add(Styled("header", 0, ("particulars", "Trading account")));
        rows.Add(Styled("group", 0, ("particulars", "Sales")));
        rows.AddRange(sales.Select(s => Of(("particulars", s.Name), ("amount", s.Amt), ("_indent", 1))));
        var netSales = sales.Sum(s => s.Amt);
        rows.Add(Styled("total", 0, ("particulars", "Net sales"), ("total", netSales)));

        rows.Add(Styled("group", 0, ("particulars", "Cost of goods sold")));
        rows.Add(Of(("particulars", "Opening stock"), ("amount", openingStock), ("_indent", 1)));
        rows.AddRange(purchases.Select(s => Of(("particulars", s.Name), ("amount", s.Amt), ("_indent", 1))));
        rows.AddRange(direct.Select(s => Of(("particulars", s.Name), ("amount", s.Amt), ("_indent", 1))));
        rows.Add(Of(("particulars", "Less: closing stock"), ("amount", -closingStock), ("_indent", 1)));
        var cogs = openingStock + purchases.Sum(x => x.Amt) + direct.Sum(x => x.Amt) - closingStock;
        rows.Add(Styled("total", 0, ("particulars", "Cost of goods sold"), ("total", cogs)));
        var gross = netSales - cogs;
        rows.Add(Styled("total", 0, ("particulars", gross >= 0 ? "Gross profit" : "Gross loss"), ("total", gross)));

        rows.Add(Styled("header", 0, ("particulars", "Profit & loss account")));
        if (incomes.Count > 0)
        {
            rows.Add(Styled("group", 0, ("particulars", "Add: other income")));
            rows.AddRange(incomes.Select(s => Of(("particulars", s.Name), ("amount", s.Amt), ("_indent", 1))));
        }
        rows.Add(Styled("group", 0, ("particulars", "Less: expenses")));
        rows.AddRange(expenses.Select(s => Of(("particulars", s.Name), ("amount", s.Amt), ("_indent", 1))));
        var net = gross + incomes.Sum(x => x.Amt) - expenses.Sum(x => x.Amt);
        rows.Add(Styled("total", 0, ("particulars", net >= 0 ? "Net profit" : "Net loss"), ("total", net)));
        if (netSales != 0)
            rows.Add(Styled("muted", 0, ("particulars", $"Gross margin {gross / netSales * 100:0.0}% · net margin {net / netSales * 100:0.0}% of net sales")));
        return Task.FromResult(new Result(rows, net));
    }
}

public class BalanceSheetReport(BooksService books) : IReport
{
    public string Key => "balance-sheet";
    public string Title => "Balance sheet";
    public string Group => Fin.Group;
    public string Description => "What the business owns and owes on a date, with profit carried to capital.";
    public string Permission => Permissions.ReportsFinancial;
    public IReadOnlyList<ReportParam> Params => [Fin.AsOf];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var asOf = a.AsOf;
        var accounts = await books.AccountsAsync(ct);
        var openings = await books.OpeningsAsync(accounts, asOf, ct);
        var all = await books.MovementsAsync(null, asOf, ct);
        var closingStock = await books.StockValueAsync(asOf.AddDays(1), asOf, ct);
        var initialStock = await books.InitialStockAsync(asOf, ct);

        // Profit to date (all years): income less expenses, plus the growth in stock since the opening position.
        var revenue = accounts.Where(BooksService.IsRevenue).Sum(x => { var (dr, cr) = all.GetValueOrDefault(x.Id); return dr - cr; });
        var profit = -revenue + (closingStock - initialStock);

        decimal Bal(LedgerAccount x) { var (dr, cr) = all.GetValueOrDefault(x.Id); return openings.GetValueOrDefault(x.Id) + dr - cr; }
        var rows = new List<Dictionary<string, object?>>();

        void Section(string title, AccountType[] types, bool creditSide, List<(string Name, decimal Amt)> extra)
        {
            rows.Add(Styled("header", 0, ("particulars", title)));
            decimal sectionTotal = 0;
            foreach (var g in AccountGroups.All.Where(x => types.Contains(x.Type)))
            {
                var items = accounts.Where(x => x.Group == g.Group).Select(x => (x.Name, Amt: creditSide ? -Bal(x) : Bal(x))).Where(x => x.Amt != 0).OrderBy(x => x.Name).ToList();
                if (g.Group == AccountGroups.Capital) items.AddRange(extra);
                if (g.Group == AccountGroups.CurrentAssets && !creditSide && closingStock != 0) items.Insert(0, ("Closing stock", closingStock));
                if (items.Count == 0) continue;
                var total = items.Sum(x => x.Amt);
                rows.Add(Styled("group", 0, ("particulars", g.Group), ("total", total)));
                rows.AddRange(items.Select(i => Of(("particulars", i.Name), ("amount", i.Amt), ("_indent", 1))));
                sectionTotal += total;
            }
            rows.Add(Styled("total", 0, ("particulars", $"Total {title.ToLower()}"), ("total", sectionTotal)));
        }

        Section("Capital and liabilities", [AccountType.Equity, AccountType.Liability], creditSide: true, [(profit >= 0 ? "Profit & loss (to date)" : "Loss (to date)", profit)]);
        Section("Assets", [AccountType.Asset], creditSide: false, []);
        return new ReportResult(Title, $"As on {asOf:dd-MM-yyyy}",
            [new("particulars", "Particulars"), new("amount", "Amount", ColType.Money), new("total", "Total", ColType.Money)], rows, ShowTotals: false);
    }
}

public class DayBookReport(IAppDbContext db) : IReport
{
    public string Key => "day-book";
    public string Title => "Day book";
    public string Group => Fin.Group;
    public string Description => "Every accounting entry in a period, in order.";
    public string Permission => Permissions.AccountsView;
    public IReadOnlyList<ReportParam> Params => [new("from", "From", "from", Default: "today"), new("to", "To", "to")];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var fromDate = a.Date("from", ReportArgs.Today);
        var toDate = a.To;
        var rows = await (from e in db.Set<LedgerEntry>().AsNoTracking()
                          join acc in db.Set<LedgerAccount>() on e.AccountId equals acc.Id
                          join p in db.Set<Party>() on e.PartyId equals p.Id into pj
                          from p in pj.DefaultIfEmpty()
                          where e.Date >= fromDate && e.Date <= toDate
                          orderby e.Date, e.Id
                          select new { e.Date, e.DocNo, e.SourceType, e.SourceId, Account = acc.Name, Party = p != null ? p.Name : null, e.Debit, e.Credit, e.Narration, e.IsReversal })
            .Take(5000).ToListAsync(ct);
        return new ReportResult(Title, ReportArgs.Period(fromDate, toDate),
            [new("date", "Date", ColType.Date), new("docNo", "Doc no."), new("type", "Type"), new("account", "Account"), new("party", "Party"),
             new("debit", "Debit", ColType.Money, true), new("credit", "Credit", ColType.Money, true), new("narration", "Narration")],
            rows.Select(r => Of(("date", r.Date), ("docNo", r.DocNo), ("type", SourceLabel(r.SourceType) + (r.IsReversal ? " (cancelled)" : "")),
                ("account", r.Account), ("party", r.Party), ("debit", r.Debit == 0 ? null : r.Debit), ("credit", r.Credit == 0 ? null : r.Credit),
                ("narration", r.Narration), ("_doc", DocLink(r.SourceType, r.SourceId)))).ToList());
    }

    internal static string SourceLabel(string s) => s switch
    {
        "SalesInvoice" => "Sales",
        "SalesReturn" => "Sales return",
        "PurchaseInvoice" => "Purchase",
        "PurchaseReturn" => "Purchase return",
        "PosCash" => "Counter cash",
        _ => s,
    };

    internal static object? DocLink(string sourceType, long id) =>
        Enum.TryParse<DocType>(sourceType, out _) ? new { type = sourceType, id } : sourceType == "Voucher" ? new { type = "Voucher", id } : null;
}

public class LedgerReport(IAppDbContext db, BooksService books) : IReport
{
    public string Key => "ledger";
    public string Title => "Ledger";
    public string Group => Fin.Group;
    public string Description => "Statement of one account or one customer / supplier with running balance (cash book, bank book, party ledger).";
    public string Permission => Permissions.AccountsView;
    public IReadOnlyList<ReportParam> Params => [new("accountId", "Account", "account"), new("partyId", "or party", "party"), Fin.From, Fin.To];

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var (from, to) = (a.From, a.To);
        var partyId = a.Id("partyId");
        var accountId = a.Id("accountId");
        if (partyId is null && accountId is null) throw new DomainException("Choose an account or a party.");

        var q = db.Set<LedgerEntry>().AsNoTracking();
        string title;
        decimal opening;
        if (partyId is { } pid)
        {
            var party = await db.Set<Party>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid, ct) ?? throw new NotFoundException("Party", pid);
            q = q.Where(e => e.PartyId == pid);
            title = $"{party.Name} ({party.Code})";
            opening = party.OpeningBalance + (await q.Where(e => e.Date < from).SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0);
        }
        else
        {
            var accounts = await books.AccountsAsync(ct);
            var acc = accounts.FirstOrDefault(x => x.Id == accountId) ?? throw new NotFoundException("Account", accountId!.Value);
            q = q.Where(e => e.AccountId == acc.Id);
            title = acc.Name;
            var before = await q.Where(e => e.Date < from).SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0;
            if (BooksService.IsRevenue(acc))
                // Income and expense accounts start each financial year at zero.
                opening = await q.Where(e => e.Date < from && e.Date >= FinancialYear.For(from).start).SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0;
            else
                opening = (await books.OpeningsAsync(accounts, to, ct)).GetValueOrDefault(acc.Id) + before;
        }

        var (start, end) = (from, to);
        var entries = await (from e in q
                             join acc in db.Set<LedgerAccount>() on e.AccountId equals acc.Id
                             where e.Date >= start && e.Date <= end
                             orderby e.Date, e.Id
                             select new { e.Date, e.DocNo, e.SourceType, e.SourceId, e.Narration, e.Debit, e.Credit, e.IsReversal, Account = acc.Name })
            .ToListAsync(ct);

        var rows = new List<Dictionary<string, object?>> { Styled("muted", 0, ("particulars", "Opening balance"), ("balance", Math.Abs(opening)), ("drcr", DrCr(opening))) };
        var bal = opening;
        foreach (var e in entries)
        {
            bal += e.Debit - e.Credit;
            rows.Add(Of(("date", e.Date), ("docNo", e.DocNo), ("type", DayBookReport.SourceLabel(e.SourceType) + (e.IsReversal ? " (cancelled)" : "")),
                ("particulars", partyId is null ? e.Narration : $"{e.Narration}"), ("debit", e.Debit == 0 ? null : e.Debit), ("credit", e.Credit == 0 ? null : e.Credit),
                ("balance", Math.Abs(bal)), ("drcr", DrCr(bal)), ("_doc", DayBookReport.DocLink(e.SourceType, e.SourceId))));
        }
        rows.Add(Styled("total", 0, ("particulars", "Closing balance"), ("debit", entries.Sum(e => e.Debit)), ("credit", entries.Sum(e => e.Credit)),
            ("balance", Math.Abs(bal)), ("drcr", DrCr(bal))));
        return new ReportResult($"Ledger: {title}", ReportArgs.Period(from, to),
            [new("date", "Date", ColType.Date), new("docNo", "Doc no."), new("type", "Type"), new("particulars", "Particulars"),
             new("debit", "Debit", ColType.Money), new("credit", "Credit", ColType.Money), new("balance", "Balance", ColType.Money), new("drcr", "")],
            rows, ShowTotals: false);
    }

    private static string DrCr(decimal v) => v > 0 ? "Dr" : v < 0 ? "Cr" : "";
}

/// <summary>Outstanding amounts by age. Payments settle the oldest bills first.</summary>
public abstract class AgingReport(IAppDbContext db) : IReport
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    public string Group => Fin.Group;
    public abstract string Description { get; }
    public string Permission => Permissions.AccountsView;
    public IReadOnlyList<ReportParam> Params => [Fin.AsOf];
    protected abstract bool Receivable { get; }

    public async Task<ReportResult> RunAsync(ReportArgs a, CancellationToken ct)
    {
        var asOf = a.AsOf;
        var sign = Receivable ? 1 : -1;
        var parties = await db.Set<Party>().AsNoTracking()
            .Where(p => Receivable ? p.Type != PartyType.Supplier : p.Type != PartyType.Customer)
            .Select(p => new { p.Id, p.Name, p.Phone, p.City, p.OpeningBalance }).ToListAsync(ct);
        var entries = await db.Set<LedgerEntry>().AsNoTracking().Where(e => e.PartyId != null && e.Date <= asOf)
            .Select(e => new { PartyId = e.PartyId!.Value, e.Date, e.Debit, e.Credit }).ToListAsync(ct);
        var byParty = entries.GroupBy(e => e.PartyId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<Dictionary<string, object?>>();
        foreach (var p in parties)
        {
            var list = byParty.GetValueOrDefault(p.Id) ?? [];
            var outstanding = sign * (p.OpeningBalance + list.Sum(e => e.Debit - e.Credit));
            if (outstanding <= 0) continue;
            // Bills (debits for customers, credits for suppliers), newest first, absorb what is outstanding.
            var bills = list.Select(e => (e.Date, Amt: sign * (e.Debit - e.Credit))).Where(x => x.Amt > 0)
                .OrderByDescending(x => x.Date).ToList();
            if (sign * p.OpeningBalance > 0) bills.Add((DateOnly.MinValue, sign * p.OpeningBalance));
            var buckets = new decimal[4];
            DateOnly? oldest = null;
            var left = outstanding;
            foreach (var (date, amt) in bills)
            {
                if (left <= 0) break;
                var take = Math.Min(left, amt);
                left -= take;
                var days = date == DateOnly.MinValue ? 999 : asOf.DayNumber - date.DayNumber;
                buckets[days <= 30 ? 0 : days <= 60 ? 1 : days <= 90 ? 2 : 3] += take;
                oldest = date == DateOnly.MinValue ? null : date;
            }
            if (left > 0) buckets[3] += left;
            rows.Add(Of(("party", p.Name), ("phone", p.Phone), ("city", p.City), ("total", outstanding),
                ("d30", buckets[0]), ("d60", buckets[1]), ("d90", buckets[2]), ("over90", buckets[3]), ("oldest", oldest)));
        }
        rows = rows.OrderByDescending(r => (decimal)r["total"]!).ToList();
        return new ReportResult(Title, $"As on {asOf:dd-MM-yyyy}",
            [new("party", Receivable ? "Customer" : "Supplier"), new("phone", "Phone"), new("city", "City"), new("total", "Outstanding", ColType.Money, true),
             new("d30", "0–30 days", ColType.Money, true), new("d60", "31–60", ColType.Money, true), new("d90", "61–90", ColType.Money, true),
             new("over90", "Over 90", ColType.Money, true), new("oldest", "Oldest unpaid bill", ColType.Date)], rows);
    }
}

public class ReceivablesReport(IAppDbContext db) : AgingReport(db)
{
    public override string Key => "receivables";
    public override string Title => "Receivables (customer outstanding)";
    public override string Description => "What each customer owes, by age.";
    protected override bool Receivable => true;
}

public class PayablesReport(IAppDbContext db) : AgingReport(db)
{
    public override string Key => "payables";
    public override string Title => "Payables (supplier outstanding)";
    public override string Description => "What you owe each supplier, by age.";
    protected override bool Receivable => false;
}
