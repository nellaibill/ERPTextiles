using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Accounts;

public record LedgerLine(long AccountId, long? PartyId, decimal Debit, decimal Credit, string? Narration = null);

/// <summary>Builds balanced journal lines by account code. Negative amounts switch to the other side.</summary>
public class JournalBuilder(Func<string, long> accountId)
{
    private readonly List<LedgerLine> _lines = [];
    public IReadOnlyList<LedgerLine> Lines => _lines;

    public JournalBuilder Dr(string code, decimal amount, long? party = null) => Add(accountId(code), party, amount);
    public JournalBuilder Cr(string code, decimal amount, long? party = null) => Add(accountId(code), party, -amount);
    public JournalBuilder DrId(long account, decimal amount, long? party = null) => Add(account, party, amount);
    public JournalBuilder CrId(long account, decimal amount, long? party = null) => Add(account, party, -amount);

    private JournalBuilder Add(long account, long? party, decimal signed)
    {
        if (signed != 0) _lines.Add(new LedgerLine(account, party, signed > 0 ? signed : 0, signed < 0 ? -signed : 0));
        return this;
    }
}

/// <summary>Writes double-entry ledger lines. Rejects anything that does not balance.</summary>
public class LedgerPostingService(IAppDbContext db)
{
    private Dictionary<string, long>? _codes;

    public async Task<Func<string, long>> AccountResolverAsync(CancellationToken ct)
    {
        _codes ??= await db.Set<LedgerAccount>().AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        return code => _codes.TryGetValue(code, out var id) ? id : throw new DomainException($"System account {code} is missing.");
    }

    public async Task<JournalBuilder> BuilderAsync(CancellationToken ct) => new(await AccountResolverAsync(ct));

    public async Task PostAsync(string sourceType, long sourceId, string docNo, DateOnly date, long branchId, long financialYearId,
        IReadOnlyList<LedgerLine> lines, string? narration, CancellationToken ct, bool isReversal = false)
    {
        var debit = lines.Sum(l => l.Debit);
        var credit = lines.Sum(l => l.Credit);
        if (Math.Abs(debit - credit) > 0.005m)
            throw new DomainException($"The entry does not balance (debit {debit:0.00}, credit {credit:0.00}).");

        var now = DateTime.UtcNow;
        foreach (var l in lines.Where(l => l.Debit != 0 || l.Credit != 0))
            db.Set<LedgerEntry>().Add(new LedgerEntry
            {
                Date = date, BranchId = branchId, FinancialYearId = financialYearId, AccountId = l.AccountId, PartyId = l.PartyId,
                Debit = Money.R2(l.Debit), Credit = Money.R2(l.Credit), SourceType = sourceType, SourceId = sourceId, DocNo = docNo,
                Narration = l.Narration ?? narration, IsReversal = isReversal, CreatedAt = now,
            });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Adds reversing entries (debit and credit swapped) for everything a source posted.</summary>
    public async Task ReverseAsync(string sourceType, long sourceId, DateOnly date, CancellationToken ct)
    {
        var original = await db.Set<LedgerEntry>().AsNoTracking()
            .Where(e => e.SourceType == sourceType && e.SourceId == sourceId && !e.IsReversal).ToListAsync(ct);
        if (original.Count == 0) return;
        var lines = original.Select(e => new LedgerLine(e.AccountId, e.PartyId, e.Credit, e.Debit, "Cancelled: " + e.Narration)).ToList();
        await PostAsync(sourceType, sourceId, original[0].DocNo, date, original[0].BranchId, original[0].FinancialYearId, lines, null, ct, isReversal: true);
    }
}

public record PartyStanding(long PartyId, decimal Balance, decimal CreditLimit, int CreditDays, decimal Overdue, DateOnly? OldestDue);

public class PartyBalanceService(IAppDbContext db, LedgerPostingService ledger)
{
    /// <summary>Balance, credit limit and how much of it is past due (unpaid invoices beyond their due date, oldest first).</summary>
    public async Task<PartyStanding> StandingAsync(long partyId, CancellationToken ct)
    {
        var party = await db.Set<Party>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == partyId, ct) ?? throw new NotFoundException("Party", partyId);
        var balance = await BalanceAsync(partyId, ct);
        // Payments settle the oldest invoices first (FIFO), so what is still owed sits on the newest ones.
        var invoices = await db.Set<TradeDocument>().AsNoTracking()
            .Where(d => d.PartyId == partyId && d.Status == DocStatus.Posted && d.Type == DocType.SalesInvoice && d.Channel == SalesChannel.Wholesale)
            .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
            .Select(d => new { d.NetAmount, d.DueDate, d.Date }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.Today);
        decimal left = Math.Max(balance, 0), overdue = 0;
        DateOnly? oldest = null;
        foreach (var inv in invoices)
        {
            if (left <= 0) break;
            var open = Math.Min(left, inv.NetAmount);
            left -= open;
            if ((inv.DueDate ?? inv.Date) < today)
            {
                overdue += open;
                oldest = inv.DueDate ?? inv.Date;
            }
        }
        return new PartyStanding(partyId, balance, party.CreditLimit, party.CreditDays, overdue, oldest);
    }

    /// <summary>Party balance: positive = they owe us, negative = we owe them. Includes the opening balance.</summary>
    public async Task<decimal> BalanceAsync(long partyId, CancellationToken ct)
    {
        var resolve = await ledger.AccountResolverAsync(ct);
        var accounts = new[] { resolve(SystemAccounts.Debtors), resolve(SystemAccounts.Creditors) };
        var opening = await db.Set<Party>().Where(p => p.Id == partyId).Select(p => p.OpeningBalance).FirstOrDefaultAsync(ct);
        var movement = await db.Set<LedgerEntry>().Where(e => e.PartyId == partyId && accounts.Contains(e.AccountId))
            .SumAsync(e => (decimal?)(e.Debit - e.Credit), ct) ?? 0;
        return opening + movement;
    }
}
