using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Reports;
using TextileErp.Domain;

namespace TextileErp.Application.Accounts;

/// <summary>
/// Figures the financial statements are built from. Amounts are "debit-positive": a credit balance is negative.
/// Stock is valued at weighted-average cost, each movement at the cost it moved at (periodic inventory, as in Tally); stock entered through
/// opening-stock journals counts as opening stock whatever its date.
/// </summary>
public class BooksService(IAppDbContext db)
{
    public Task<List<LedgerAccount>> AccountsAsync(CancellationToken ct) => db.Set<LedgerAccount>().AsNoTracking().ToListAsync(ct);

    /// <summary>Debit and credit totals per account for entries dated within the range (either end optional).</summary>
    public async Task<Dictionary<long, (decimal Debit, decimal Credit)>> MovementsAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var q = db.Set<LedgerEntry>().AsNoTracking();
        if (from is { } f) q = q.Where(e => e.Date >= f);
        if (to is { } t) q = q.Where(e => e.Date <= t);
        return await q.GroupBy(e => e.AccountId).Select(g => new { g.Key, Dr = g.Sum(e => e.Debit), Cr = g.Sum(e => e.Credit) })
            .ToDictionaryAsync(x => x.Key, x => (x.Dr, x.Cr), ct);
    }

    /// <summary>Party opening balances belong to Sundry Debtors (customers) or Sundry Creditors (suppliers).</summary>
    public async Task<(decimal Debtors, decimal Creditors)> PartyOpeningsAsync(CancellationToken ct)
    {
        var rows = await db.Set<Party>().AsNoTracking().Where(p => p.OpeningBalance != 0).Select(p => new { p.Type, p.OpeningBalance }).ToListAsync(ct);
        decimal debtors = 0, creditors = 0;
        foreach (var p in rows)
        {
            var toDebtors = p.Type == PartyType.Customer || (p.Type == PartyType.Both && p.OpeningBalance > 0);
            if (toDebtors) debtors += p.OpeningBalance;
            else creditors += p.OpeningBalance;
        }
        return (debtors, creditors);
    }

    /// <summary>Opening balance of each account, debit-positive, with party openings and the opening difference folded in.</summary>
    public async Task<Dictionary<long, decimal>> OpeningsAsync(List<LedgerAccount> accounts, DateOnly upTo, CancellationToken ct)
    {
        var map = accounts.ToDictionary(a => a.Id, a => a.OpeningBalance);
        var (debtors, creditors) = await PartyOpeningsAsync(ct);
        var dr = accounts.First(a => a.Code == SystemAccounts.Debtors).Id;
        var cr = accounts.First(a => a.Code == SystemAccounts.Creditors).Id;
        map[dr] += debtors;
        map[cr] += creditors;
        // Whatever does not balance (including opening stock) is shown as "Difference in opening balances" under capital.
        var diff = -(map.Values.Sum() + await InitialStockAsync(upTo, ct));
        map[accounts.First(a => a.Code == SystemAccounts.OpeningDifference).Id] += diff;
        return map;
    }

    /// <summary>
    /// Value of stock moved before <paramref name="before"/>, plus opening-stock entries dated up to <paramref name="openingUpTo"/>.
    /// Each movement carries the cost it moved at (weighted average), so a past date keeps its value when prices change later.
    /// </summary>
    public async Task<decimal> StockValueAsync(DateOnly before, DateOnly openingUpTo, CancellationToken ct) =>
        (await db.QueryAsync(
            $"""
            SELECT COALESCE(SUM(value), 0) FROM (
                SELECT {StockSql.Value} AS value FROM stock_movements m
                WHERE m.date < $1 OR (m.doc_type = 'StockOpening' AND m.date <= $2)
                GROUP BY m.variant_id) s
            """, r => Money.R2(r.GetDecimal(0)), ct, before, openingUpTo))[0];

    /// <summary>Stock that came in through opening-stock journals (part of the opening position).</summary>
    public async Task<decimal> InitialStockAsync(DateOnly upTo, CancellationToken ct) =>
        (await db.QueryAsync(
            """
            SELECT COALESCE(SUM((m.qty_in - m.qty_out) * m.rate), 0)
            FROM stock_movements m
            WHERE m.doc_type = 'StockOpening' AND m.date <= $1
            """, r => Money.R2(r.GetDecimal(0)), ct, upTo))[0];

    public static bool IsRevenue(LedgerAccount a) => a.Type is AccountType.Income or AccountType.Expense;
}
