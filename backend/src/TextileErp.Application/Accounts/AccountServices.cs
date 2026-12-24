using System.Linq.Expressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Common;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Accounts;

// ---------------------------------------------------------------- chart of accounts

public record LedgerAccountDto(long Id, string Code, string Name, string Group, AccountType Type, decimal OpeningBalance, bool IsSystem, bool IsActive, uint Version,
    decimal? DepreciationRate = null) : IVersioned;

public class LedgerAccountValidator : AbstractValidator<LedgerAccountDto>
{
    public LedgerAccountValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9_\\-]+$").WithMessage("Use letters, digits, - and _ only.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Group).Must(g => AccountGroups.All.Any(a => a.Group == g)).WithMessage("Choose a group.");
        RuleFor(x => x.DepreciationRate).InclusiveBetween(0, 100).When(x => x.DepreciationRate is not null);
    }
}

public class LedgerAccountService(IAppDbContext db, IEnumerable<IValidator<LedgerAccountDto>> v) : CrudService<LedgerAccount, LedgerAccountDto>(db, v)
{
    protected override string EntityName => "Account";
    protected override Expression<Func<LedgerAccount, LedgerAccountDto>> Projection => x =>
        new LedgerAccountDto(x.Id, x.Code, x.Name, x.Group, x.Type, x.OpeningBalance, x.IsSystem, x.IsActive, x.Version, x.DepreciationRate);
    protected override IQueryable<LedgerAccount> Search(IQueryable<LedgerAccount> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"%{t}%") || EF.Functions.ILike(x.Group, $"%{t}%"));
    protected override IQueryable<LedgerAccount> Order(IQueryable<LedgerAccount> q) => q.OrderBy(x => x.Group).ThenBy(x => x.Name);

    /// <summary>Type filter: "CashBank" (cash and bank accounts), "Expense" (expenses and fixed assets), "Bank", or an account group name.</summary>
    protected override IQueryable<LedgerAccount> Filter(IQueryable<LedgerAccount> q, PageQuery p) => p.Type switch
    {
        null or "" => q,
        "CashBank" => q.Where(x => x.Group == AccountGroups.Cash || x.Group == AccountGroups.Bank),
        "Expense" => q.Where(x => (x.Type == AccountType.Expense && x.Code != SystemAccounts.Purchase && x.Code != SystemAccounts.PurchaseReturn)
                                  || x.Group == AccountGroups.FixedAssets),
        "Bank" => q.Where(x => x.Group == AccountGroups.Bank),
        "NotParty" => q.Where(x => x.Code != SystemAccounts.Debtors && x.Code != SystemAccounts.Creditors),
        var g => q.Where(x => x.Group == g),
    };

    protected override async Task ApplyAsync(LedgerAccount e, LedgerAccountDto d, bool isNew, CancellationToken ct)
    {
        var code = d.Code.Trim().ToUpperInvariant();
        var name = d.Name.Trim();
        await EnsureUniqueAsync(x => x.Code == code, e.Id, "code", "This code is in use.", ct);
        await EnsureUniqueAsync(x => x.Name == name, e.Id, "name", "This name is in use.", ct);
        if (e.IsSystem)
        {
            if (code != e.Code || d.Group != e.Group) throw new DomainException("The code and group of a system account cannot change.");
            if (!d.IsActive) throw new DomainException("System accounts cannot be made inactive.");
        }
        if (code is SystemAccounts.Debtors or SystemAccounts.Creditors && d.OpeningBalance != 0)
            throw new DomainException("Enter customer and supplier opening balances on each party instead.");
        (e.Code, e.Name, e.Group, e.Type, e.OpeningBalance, e.IsActive) =
            (code, name, d.Group, AccountGroups.All.First(a => a.Group == d.Group).Type, Money.R2(d.OpeningBalance), d.IsActive);
        e.DepreciationRate = d.Group == AccountGroups.FixedAssets && d.DepreciationRate is { } r ? Math.Round(r, 2) : null;
    }

    protected override Task BeforeDeleteAsync(LedgerAccount e, CancellationToken ct) =>
        e.IsSystem ? throw new DomainException("System accounts cannot be deleted.") : Task.CompletedTask;
}

// ---------------------------------------------------------------- vouchers

public record VoucherLineDto(long AccountId, string? AccountName, long? PartyId, string? PartyName, decimal Debit, decimal Credit, string? Narration);

public record VoucherDto(long Id, VoucherType Type, string? DocNo, DateOnly Date, DocStatus Status, long? CashBankAccountId, string? CashBankName,
    long? PartyId, string? PartyName, long? AccountId, decimal Amount, PaymentMode? Mode, string? Reference, string? Narration,
    List<VoucherLineDto> Lines, string? CancelReason, DateTime? PostedAt, uint Version, decimal TdsAmount = 0, string? TdsSection = null,
    string? PartyPan = null) : IVersioned;

public record VoucherRow(long Id, VoucherType Type, string DocNo, DateOnly Date, string? Party, string? Account, decimal Amount, string? Reference,
    string? Narration, DocStatus Status);

/// <summary>Receipts, payments, contra, expenses and journals. Each voucher posts to the ledger when saved; cancelling reverses it.</summary>
public class VoucherService(IAppDbContext db, ICurrentUser user, FinancialYearService years, NumberSeriesService series, LedgerPostingService ledger)
{
    public async Task<PagedResult<VoucherRow>> ListAsync(VoucherType? type, PageQuery p, DateOnly? from, DateOnly? to, long? partyId, CancellationToken ct)
    {
        var q = db.Set<Voucher>().AsNoTracking().Where(v => v.BranchId == user.BranchId);
        if (type is { } t) q = q.Where(v => v.Type == t);
        if (from is { } f) q = q.Where(v => v.Date >= f);
        if (to is { } tt) q = q.Where(v => v.Date <= tt);
        if (partyId is > 0) q = q.Where(v => v.PartyId == partyId);
        if (!string.IsNullOrWhiteSpace(p.Search))
        {
            var s = p.Search.Trim();
            q = q.Where(v => EF.Functions.ILike(v.DocNo, $"%{s}%") || EF.Functions.ILike(v.Narration ?? "", $"%{s}%")
                             || EF.Functions.ILike(v.Reference ?? "", $"%{s}%") || EF.Functions.ILike(v.Party!.Name, $"%{s}%"));
        }
        var size = Math.Clamp(p.PageSize, 1, 200);
        var accounts = db.Set<LedgerAccount>();
        var items = await q.OrderByDescending(v => v.Date).ThenByDescending(v => v.Id).Skip((Math.Max(1, p.Page) - 1) * size).Take(size)
            .Select(v => new VoucherRow(v.Id, v.Type, v.DocNo, v.Date, v.Party != null ? v.Party.Name : null,
                accounts.Where(a => a.Id == v.CashBankAccountId).Select(a => a.Name).FirstOrDefault(),
                v.Amount, v.Reference, v.Narration, v.Status))
            .ToListAsync(ct);
        return new PagedResult<VoucherRow>(items, await q.CountAsync(ct), p.Page, size);
    }

    public async Task<VoucherDto> GetAsync(long id, CancellationToken ct)
    {
        var v = await db.Set<Voucher>().AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).Include(x => x.Party)
                    .FirstOrDefaultAsync(x => x.Id == id && x.BranchId == user.BranchId, ct) ?? throw new NotFoundException("Voucher", id);
        var accountIds = v.Lines.Select(l => l.AccountId).Append(v.CashBankAccountId ?? 0).Distinct().ToList();
        var names = await db.Set<LedgerAccount>().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var partyIds = v.Lines.Where(l => l.PartyId != null).Select(l => l.PartyId!.Value).Distinct().ToList();
        var parties = await db.Set<Party>().Where(p => partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var counter = v.Lines.FirstOrDefault(l => l.AccountId != v.CashBankAccountId && l.PartyId == null);
        return new VoucherDto(v.Id, v.Type, v.DocNo, v.Date, v.Status, v.CashBankAccountId, v.CashBankAccountId is { } cb ? names.GetValueOrDefault(cb) : null,
            v.PartyId, v.Party?.Name, v.PartyId is null ? counter?.AccountId : null, v.Amount, v.Mode, v.Reference, v.Narration,
            v.Lines.Select(l => new VoucherLineDto(l.AccountId, names.GetValueOrDefault(l.AccountId), l.PartyId,
                l.PartyId is { } pid ? parties.GetValueOrDefault(pid) : null, l.Debit, l.Credit, l.Narration)).ToList(),
            v.CancelReason, v.PostedAt, v.Version, v.TdsAmount, v.TdsSection, v.Party?.Pan);
    }

    public Task<VoucherDto> CreateAsync(VoucherDto d, CancellationToken ct) => CreateAsync(d, depreciation: false, ct);

    internal async Task<VoucherDto> CreateAsync(VoucherDto d, bool depreciation, CancellationToken ct)
    {
        var fy = await years.ForDateAsync(d.Date, ct);
        var resolve = await ledger.AccountResolverAsync(ct);
        var accounts = await db.Set<LedgerAccount>().AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        LedgerAccount Account(long? id, string what) =>
            id is { } x && accounts.TryGetValue(x, out var a) && a.IsActive ? a : throw new DomainException($"Choose the {what}.");
        LedgerAccount CashBank(long? id, string what)
        {
            var a = Account(id, what);
            return a.IsCashOrBank ? a : throw new DomainException($"The {what} must be a cash or bank account.");
        }

        Party? party = null;
        if (d.PartyId is > 0)
            party = await db.Set<Party>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == d.PartyId, ct) ?? throw new DomainException("The party no longer exists.");
        long PartyAccount(Party p, bool receiving) =>
            p.IsCustomer && (!p.IsSupplier || receiving) ? resolve(SystemAccounts.Debtors) : resolve(SystemAccounts.Creditors);

        var amount = Money.R2(d.Amount);
        var tds = Money.R2(d.TdsAmount);
        if (tds < 0) throw new DomainException("TDS cannot be negative.");
        if (tds > 0)
        {
            if (d.Type is not (VoucherType.Receipt or VoucherType.Payment or VoucherType.Expense))
                throw new DomainException("TDS goes on a receipt, payment or expense voucher.");
            if (d.Type is VoucherType.Receipt or VoucherType.Payment && party is null)
                throw new DomainException("Choose the party: TDS is deducted on a payment to or from a party.");
            if (!TdsSections.IsValid(d.TdsSection)) throw new DomainException("Choose the TDS section.");
            // 20% is the highest rate a trader meets (a payee with no PAN): more is a typing slip.
            if (d.Type != VoucherType.Expense && tds > (amount + tds) * 0.2m)
                throw new DomainException("The TDS is more than 20% of the amount: enter the amount actually received or paid, and the TDS separately.");
        }
        var lines = new List<VoucherLine>();
        void Add(long account, long? partyId, decimal debit, decimal credit, string? narration = null) =>
            lines.Add(new VoucherLine { LineNo = lines.Count + 1, AccountId = account, PartyId = partyId, Debit = Money.R2(debit), Credit = Money.R2(credit), Narration = narration });

        long? cashBank = null;
        switch (d.Type)
        {
            case VoucherType.Receipt or VoucherType.Payment:
            {
                if (amount <= 0) throw new DomainException("Enter the amount.");
                cashBank = CashBank(d.CashBankAccountId, d.Type == VoucherType.Receipt ? "cash or bank account received into" : "cash or bank account paid from").Id;
                var receiving = d.Type == VoucherType.Receipt;
                long other;
                if (party is not null) other = PartyAccount(party, receiving);
                else
                {
                    var a = Account(d.AccountId, receiving ? "party or account received from" : "party or account paid to");
                    if (a.Code is SystemAccounts.Debtors or SystemAccounts.Creditors) throw new DomainException("Choose the party instead of the debtors / creditors account.");
                    if (a.IsCashOrBank) throw new DomainException("Use a contra voucher to move money between cash and bank.");
                    other = a.Id;
                }
                // With TDS the party is settled for the full amount: the cash moved plus the tax deducted from it.
                if (receiving)
                {
                    Add(cashBank.Value, null, amount, 0);
                    if (tds > 0) Add(resolve(SystemAccounts.TdsReceivable), null, tds, 0, $"TDS u/s {d.TdsSection} deducted by {party!.Name}");
                    Add(other, party?.Id, 0, amount + tds);
                }
                else
                {
                    Add(other, party?.Id, amount + tds, 0);
                    Add(cashBank.Value, null, 0, amount);
                    if (tds > 0) Add(resolve(SystemAccounts.TdsPayable), null, 0, tds, $"TDS u/s {d.TdsSection} deducted from {party!.Name}");
                }
                break;
            }
            case VoucherType.Contra:
            {
                if (amount <= 0) throw new DomainException("Enter the amount.");
                var from = CashBank(d.CashBankAccountId, "account the money leaves");
                var to = CashBank(d.AccountId, "account the money goes to");
                if (from.Id == to.Id) throw new DomainException("Choose two different accounts.");
                cashBank = from.Id;
                Add(to.Id, null, amount, 0);
                Add(from.Id, null, 0, amount);
                party = null;
                break;
            }
            case VoucherType.Expense:
            {
                cashBank = CashBank(d.CashBankAccountId, "cash or bank account paid from").Id;
                var items = d.Lines is { Count: > 0 }
                    ? d.Lines.Where(l => l.Debit > 0).Select(l => (l.AccountId, l.Debit, l.Narration)).ToList()
                    : [(d.AccountId ?? 0, amount, (string?)null)];
                if (items.Count == 0) throw new DomainException("Enter at least one expense.");
                foreach (var (acc, amt, note) in items)
                {
                    var a = Account(acc, "expense account");
                    if (a.Type != AccountType.Expense && a.Type != AccountType.Asset) throw new DomainException($"{a.Name} is not an expense account.");
                    if (a.IsCashOrBank) throw new DomainException("Use a contra voucher to move money between cash and bank.");
                    Add(a.Id, null, amt, 0, note);
                }
                var total = lines.Sum(l => l.Debit);
                if (tds > total * 0.2m) throw new DomainException("The TDS is more than 20% of the expense: check the figures.");
                amount = total - tds;
                Add(cashBank.Value, null, 0, amount);
                if (tds > 0) Add(resolve(SystemAccounts.TdsPayable), null, 0, tds, $"TDS u/s {d.TdsSection}");
                party = null;
                break;
            }
            case VoucherType.Journal:
            {
                foreach (var l in d.Lines ?? [])
                {
                    if (l.Debit < 0 || l.Credit < 0 || (l.Debit > 0) == (l.Credit > 0))
                        throw new DomainException("Each line needs either a debit or a credit amount.");
                    long acc;
                    if (l.PartyId is > 0)
                    {
                        var p = await db.Set<Party>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == l.PartyId, ct) ?? throw new DomainException("A party no longer exists.");
                        acc = PartyAccount(p, receiving: l.Credit > 0);
                    }
                    else
                    {
                        var a = Account(l.AccountId, "account on every line");
                        if (a.Code is SystemAccounts.Debtors or SystemAccounts.Creditors) throw new DomainException("Choose the party instead of the debtors / creditors account.");
                        acc = a.Id;
                    }
                    Add(acc, l.PartyId is > 0 ? l.PartyId : null, l.Debit, l.Credit, l.Narration);
                }
                if (lines.Count < 2) throw new DomainException("A journal needs at least two lines.");
                if (lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit))
                    throw new DomainException($"Debits ({lines.Sum(l => l.Debit):N2}) and credits ({lines.Sum(l => l.Credit):N2}) must be equal.");
                amount = lines.Sum(l => l.Debit);
                party = null;
                break;
            }
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = new Voucher
        {
            Type = d.Type, Date = d.Date, BranchId = user.BranchId, FinancialYearId = fy.Id, Status = DocStatus.Posted, CashBankAccountId = cashBank,
            PartyId = party?.Id, Amount = amount, Mode = d.Mode, Reference = d.Reference?.Trim(), Narration = d.Narration?.Trim(),
            PostedAt = DateTime.UtcNow, Lines = lines, TdsAmount = tds, TdsSection = tds > 0 ? d.TdsSection : null, IsDepreciation = depreciation,
            DocNo = await series.NextAsync(Voucher.CodeFor(d.Type), user.BranchId, fy, ct),
        };
        db.Set<Voucher>().Add(v);
        await db.SaveChangesAsync(ct);
        var narration = v.Narration ?? $"{d.Type} {(party is null ? "" : party.Name)}".Trim();
        await ledger.PostAsync("Voucher", v.Id, v.DocNo, v.Date, v.BranchId, v.FinancialYearId,
            lines.Select(l => new LedgerLine(l.AccountId, l.PartyId, l.Debit, l.Credit, l.Narration ?? narration)).ToList(), narration, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(v.Id, ct);
    }

    public async Task<VoucherDto> CancelAsync(long id, string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await db.Set<Voucher>().FirstOrDefaultAsync(x => x.Id == id && x.BranchId == user.BranchId, ct) ?? throw new NotFoundException("Voucher", id);
        if (v.Status != DocStatus.Posted) throw new DomainException("This voucher is already cancelled.");
        await years.ForDateAsync(v.Date, ct);
        v.Status = DocStatus.Cancelled;
        v.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Cancelled" : reason.Trim();
        await db.SaveChangesAsync(ct);
        await ledger.ReverseAsync("Voucher", v.Id, v.Date, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }
}
