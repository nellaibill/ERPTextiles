using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Accounts;

// ---------------------------------------------------------------- bank reconciliation

public record BankRecoRow(long EntryId, DateOnly Date, string DocNo, string SourceType, long SourceId, string? Party, string? Reference,
    string? Narration, decimal Deposit, decimal Withdrawal, DateOnly? ClearedOn);

/// <summary>
/// Books against the bank statement on a date: the balance in the books, less deposits the bank has not credited yet,
/// plus cheques and transfers the bank has not paid yet, is what the statement should show.
/// </summary>
public record BankReco(long AccountId, string AccountName, DateOnly AsOf, decimal BookBalance, decimal DepositsNotCleared, decimal PaymentsNotCleared,
    decimal BankBalance, List<BankRecoRow> Pending, List<BankRecoRow> RecentlyCleared);

public record ClearEntry(long EntryId, DateOnly? ClearedOn);
public record ClearEntriesRequest(long AccountId, List<ClearEntry> Entries);

public class BankReconciliationService(IAppDbContext db)
{
    public async Task<BankReco> GetAsync(long accountId, DateOnly asOf, CancellationToken ct)
    {
        var account = await BankAccountAsync(accountId, ct);
        var all = db.Set<LedgerEntry>().AsNoTracking().Where(e => e.AccountId == accountId && e.Date <= asOf);
        var book = account.OpeningBalance + await all.SumAsync(e => e.Debit - e.Credit, ct);

        var open = await all.Where(e => e.ClearedOn == null || e.ClearedOn > asOf).ToListAsync(ct);
        // A cancelled bill or voucher whose money never reached the bank: the entry and its reversal cancel out, so neither is pending.
        var cancelled = open.GroupBy(e => (e.SourceType, e.SourceId))
            .Where(g => g.Any(e => e.IsReversal) && g.Sum(e => e.Debit - e.Credit) == 0)
            .SelectMany(g => g).Select(e => e.Id).ToHashSet();
        var pending = open.Where(e => !cancelled.Contains(e.Id)).OrderBy(e => e.Date).ThenBy(e => e.Id).ToList();

        var cleared = await db.Set<LedgerEntry>().AsNoTracking()
            .Where(e => e.AccountId == accountId && e.ClearedOn != null && e.ClearedOn <= asOf && e.ClearedOn > asOf.AddDays(-45))
            .OrderByDescending(e => e.ClearedOn).ThenByDescending(e => e.Id).Take(300).ToListAsync(ct);

        var rows = await RowsAsync(pending.Concat(cleared).ToList(), ct);
        var deposits = pending.Sum(e => e.Debit);
        var payments = pending.Sum(e => e.Credit);
        return new BankReco(account.Id, account.Name, asOf, Money.R2(book), deposits, payments, Money.R2(book - deposits + payments),
            pending.Select(e => rows[e.Id]).ToList(), cleared.Select(e => rows[e.Id]).ToList());
    }

    /// <summary>Sets (or with no date, clears) the date each entry appears in the bank statement.</summary>
    public async Task<int> ClearAsync(ClearEntriesRequest r, CancellationToken ct)
    {
        await BankAccountAsync(r.AccountId, ct);
        if (r.Entries is not { Count: > 0 }) throw new DomainException("Tick the entries the bank statement shows.");
        var ids = r.Entries.Select(e => e.EntryId).Distinct().ToList();
        var entries = await db.Set<LedgerEntry>().Where(e => ids.Contains(e.Id) && e.AccountId == r.AccountId).ToDictionaryAsync(e => e.Id, ct);
        if (entries.Count != ids.Count) throw new DomainException("Some entries are not in this bank account. Refresh and try again.");
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var c in r.Entries)
        {
            var e = entries[c.EntryId];
            if (c.ClearedOn is { } d && d < e.Date) throw new DomainException($"{e.DocNo}: the bank date cannot be before the entry date ({e.Date:dd-MM-yyyy}).");
            if (c.ClearedOn > today) throw new DomainException("The bank date cannot be in the future.");
            e.ClearedOn = c.ClearedOn;
        }
        await db.SaveChangesAsync(ct);
        return entries.Count;
    }

    private async Task<LedgerAccount> BankAccountAsync(long id, CancellationToken ct)
    {
        var a = await db.Set<LedgerAccount>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Account", id);
        return a.Group == AccountGroups.Bank ? a : throw new DomainException("Choose a bank account: reconciliation is for accounts in the Bank Accounts group.");
    }

    /// <summary>Who each entry was with and its cheque / UTR reference, from the voucher or bill that posted it.</summary>
    private async Task<Dictionary<long, BankRecoRow>> RowsAsync(List<LedgerEntry> entries, CancellationToken ct)
    {
        var voucherIds = entries.Where(e => e.SourceType == "Voucher").Select(e => e.SourceId).Distinct().ToList();
        var vouchers = await db.Set<Voucher>().AsNoTracking().Where(v => voucherIds.Contains(v.Id))
            .Select(v => new { v.Id, Party = v.Party != null ? v.Party.Name : null, v.Reference }).ToDictionaryAsync(v => v.Id, ct);
        var docIds = entries.Where(e => e.SourceType != "Voucher" && e.SourceType != "PosCash").Select(e => e.SourceId).Distinct().ToList();
        var docs = await db.Set<TradeDocument>().AsNoTracking().Where(d => docIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Type, Party = d.Party != null ? d.Party.Name : d.PartyName, Refs = d.Payments.Where(p => p.Reference != null).Select(p => p.Reference) })
            .ToListAsync(ct);
        var docMap = docs.ToDictionary(d => (d.Type.ToString(), d.Id));

        return entries.DistinctBy(e => e.Id).ToDictionary(e => e.Id, e =>
        {
            string? party = null, reference = null;
            if (e.SourceType == "Voucher" && vouchers.TryGetValue(e.SourceId, out var v)) (party, reference) = (v.Party, v.Reference);
            else if (docMap.TryGetValue((e.SourceType, e.SourceId), out var d)) (party, reference) = (d.Party, string.Join(", ", d.Refs));
            return new BankRecoRow(e.Id, e.Date, e.DocNo, e.SourceType, e.SourceId, party, string.IsNullOrEmpty(reference) ? null : reference,
                e.Narration, e.Debit, e.Credit, e.ClearedOn);
        });
    }
}

// ---------------------------------------------------------------- fixed asset register and depreciation

public record AssetRow(long AccountId, string Name, decimal? Rate, decimal Opening, decimal Additions, decimal AdditionsUnder180Days, decimal Sold,
    decimal Depreciation, decimal Closing, decimal Proposed);

public record AssetRegister(string Year, DateOnly Start, DateOnly End, long? DepreciationVoucherId, string? DepreciationVoucherNo, decimal ProposedTotal,
    List<AssetRow> Rows);

public record PostDepreciationRequest(DateOnly? YearEnd);

/// <summary>
/// Fixed assets are accounts in the "Fixed Assets" group, bought through expense, payment or journal vouchers. Depreciation follows
/// the income-tax written-down-value method: the rate on the opening value plus additions, half the rate on additions used for less
/// than 180 days in the year, nothing on what was sold. It is posted once a year as a journal: Dr Depreciation, Cr each asset.
/// </summary>
public class FixedAssetService(IAppDbContext db, VoucherService vouchers)
{
    public async Task<AssetRegister> RegisterAsync(DateOnly inYear, CancellationToken ct)
    {
        var (start, end, code) = FinancialYear.For(inYear);
        var accounts = await db.Set<LedgerAccount>().AsNoTracking().Where(a => a.Group == AccountGroups.FixedAssets).OrderBy(a => a.Name).ToListAsync(ct);
        var ids = accounts.Select(a => a.Id).ToList();
        var depIds = await db.Set<Voucher>().AsNoTracking().Where(v => v.IsDepreciation).Select(v => v.Id).ToListAsync(ct);
        var posted = await db.Set<Voucher>().AsNoTracking()
            .Where(v => v.IsDepreciation && v.Status == DocStatus.Posted && v.Date >= start && v.Date <= end)
            .Select(v => new { v.Id, v.DocNo }).FirstOrDefaultAsync(ct);

        var before = await db.Set<LedgerEntry>().AsNoTracking().Where(e => ids.Contains(e.AccountId) && e.Date < start)
            .GroupBy(e => e.AccountId).Select(g => new { g.Key, Net = g.Sum(e => e.Debit - e.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Net, ct);
        var year = await db.Set<LedgerEntry>().AsNoTracking().Where(e => ids.Contains(e.AccountId) && e.Date >= start && e.Date <= end).ToListAsync(ct);

        var rows = new List<AssetRow>();
        foreach (var a in accounts)
        {
            var opening = a.OpeningBalance + before.GetValueOrDefault(a.Id);
            decimal full = 0, half = 0, sold = 0, dep = 0;
            // One figure per bill or voucher, so a cancelled purchase (entry plus reversal) adds nothing.
            foreach (var g in year.Where(e => e.AccountId == a.Id).GroupBy(e => (e.SourceType, e.SourceId)))
            {
                var net = g.Sum(e => e.Debit - e.Credit);
                if (g.Key.SourceType == "Voucher" && depIds.Contains(g.Key.SourceId)) dep -= net;
                else if (net > 0)
                {
                    var usedDays = end.DayNumber - g.Min(e => e.Date).DayNumber + 1;
                    if (usedDays >= 180) full += net; else half += net;
                }
                else sold -= net;
            }
            var closing = opening + full + half - sold - dep;
            if (opening == 0 && full == 0 && half == 0 && sold == 0 && dep == 0 && a.DepreciationRate is null && !a.IsActive) continue;
            rows.Add(new AssetRow(a.Id, a.Name, a.DepreciationRate, Money.R2(opening), Money.R2(full + half), Money.R2(half), Money.R2(sold),
                Money.R2(dep), Money.R2(closing), posted is null ? Proposed(a.DepreciationRate, opening, full, half, sold, closing) : 0));
        }
        return new AssetRegister(code, start, end, posted?.Id, posted?.DocNo, rows.Sum(r => r.Proposed), rows);
    }

    internal static decimal Proposed(decimal? rate, decimal opening, decimal full, decimal half, decimal sold, decimal closing)
    {
        if (rate is not > 0 || closing <= 0) return 0;
        // Sales come out of the full-rate block first, then out of the half-rate additions.
        var block = opening + full - sold;
        if (block < 0) { half += block; block = 0; }
        var dep = block * rate.Value / 100 + Math.Max(0, half) * rate.Value / 200;
        return Money.R2(Math.Min(dep, closing));
    }

    public async Task<VoucherDto> PostAsync(PostDepreciationRequest r, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var end = FinancialYear.For(r.YearEnd ?? today).end;
        if (end > today)
            throw new DomainException($"Depreciation is a year-end entry: post it on or after {end:dd-MM-yyyy}, once the year's purchases and sales are in. The register shows the proposed figures meanwhile.");
        var reg = await RegisterAsync(end, ct);
        if (reg.DepreciationVoucherNo is { } no)
            throw new DomainException($"Depreciation for {reg.Year} is already posted ({no}). Cancel that journal to post it again.");
        var lines = reg.Rows.Where(x => x.Proposed > 0).ToList();
        if (lines.Count == 0)
            throw new DomainException("Nothing to depreciate: set a depreciation rate on your fixed-asset accounts in the chart of accounts.");

        var depAccount = await db.Set<LedgerAccount>().AsNoTracking().Where(a => a.Code == SystemAccounts.Depreciation).Select(a => a.Id).FirstAsync(ct);
        var total = lines.Sum(x => x.Proposed);
        var journal = new VoucherDto(0, VoucherType.Journal, null, end, DocStatus.Posted, null, null, null, null, null, total, null, $"DEP {reg.Year}",
            $"Depreciation for {reg.Year} (written-down value method)",
            [new VoucherLineDto(depAccount, null, null, null, total, 0, $"Depreciation {reg.Year}"),
             .. lines.Select(x => new VoucherLineDto(x.AccountId, null, null, null, 0, x.Proposed, $"{x.Rate:0.##}% on {x.Name}"))],
            null, null, 0);
        return await vouchers.CreateAsync(journal, depreciation: true, ct);
    }
}
