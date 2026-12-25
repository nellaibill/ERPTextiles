using System.Linq.Expressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Accounts;
using TextileErp.Application.Common;
using TextileErp.Application.Setup;
using TextileErp.Application.Trade;
using TextileErp.Domain;

namespace TextileErp.Application.Pos;

public record PosTerminalDto(long Id, string Code, string Name, long LocationId, string? LocationName, bool IsActive, uint Version) : IVersioned;

public class PosTerminalValidator : AbstractValidator<PosTerminalDto>
{
    public PosTerminalValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(10);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(60);
        RuleFor(x => x.LocationId).GreaterThan(0).WithMessage("Choose the location stock is sold from.");
    }
}

public class PosTerminalService(IAppDbContext db, IEnumerable<IValidator<PosTerminalDto>> v, ICurrentUser user) : CrudService<PosTerminal, PosTerminalDto>(db, v)
{
    protected override string EntityName => "Terminal";
    protected override Expression<Func<PosTerminal, PosTerminalDto>> Projection => x =>
        new PosTerminalDto(x.Id, x.Code, x.Name, x.LocationId, x.Location!.Name, x.IsActive, x.Version);
    protected override IQueryable<PosTerminal> Search(IQueryable<PosTerminal> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"%{t}%"));
    protected override IQueryable<PosTerminal> Filter(IQueryable<PosTerminal> q, PageQuery p) => q.Where(x => x.BranchId == user.BranchId);

    protected override async Task ApplyAsync(PosTerminal e, PosTerminalDto d, bool isNew, CancellationToken ct)
    {
        if (isNew) e.BranchId = user.BranchId;
        if (!await Db.Set<Location>().AnyAsync(l => l.Id == d.LocationId && l.BranchId == e.BranchId, ct))
            throw new DomainException("Choose a location of this branch.");
        var code = d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.BranchId == e.BranchId && x.Code == code, e.Id, "code", "This code is in use.", ct);
        (e.Code, e.Name, e.LocationId, e.IsActive) = (code, d.Name.Trim(), d.LocationId, d.IsActive);
    }
}

public record ShiftDto(long Id, long TerminalId, string? TerminalName, string UserName, DateTime OpenedAt, DateTime? ClosedAt,
    decimal OpeningCash, decimal? ExpectedCash, decimal? CountedCash, decimal? Difference, ShiftStatus Status, string? Notes);
public record CashMovementDto(DateTime At, decimal Amount, string Reason, string UserName);
public record ModeTotal(PaymentMode Mode, decimal Sales, decimal Refunds, decimal Net);
public record ShiftReport(ShiftDto Shift, int Bills, int Returns, int CancelledBills, int HeldBills, decimal SalesAmount, decimal ReturnsAmount,
    decimal NetSales, decimal Tax, decimal Discounts, List<ModeTotal> Payments, List<CashMovementDto> Movements,
    decimal CashSales, decimal CashRefunds, decimal CashIn, decimal CashOut, decimal ExpectedCash);
public record OpenShiftRequest(long TerminalId, decimal OpeningCash);
public record CloseShiftRequest(decimal CountedCash, string? Notes);
public record CashMovementRequest(decimal Amount, string Reason, long? AccountId = null);
public record LoyaltyStatusDto(bool Enabled, string? Phone, int Balance, decimal PointValue, int MinRedeem, decimal Worth, bool CanUse);

public record CreditVoucherDto(long Id, string Code, DateOnly IssuedOn, DateOnly? ExpiresOn, decimal Amount, decimal Balance,
    string? CustomerName, string? CustomerPhone, CreditVoucherStatus Status, string? SourceDocNo);

/// <summary>Shifts, cash drawer and credit vouchers for the sales counter. Bills themselves go through <see cref="TradeDocumentService"/>.</summary>
public class PosService(IAppDbContext db, ICurrentUser user, TradeDocumentService docs, LedgerPostingService ledger, FinancialYearService years,
    AllBiz.Licensing.LicenceService licence)
{
    private static readonly Expression<Func<PosShift, ShiftDto>> ShiftProjection = s => new ShiftDto(s.Id, s.TerminalId, s.Terminal!.Name, s.UserName,
        s.OpenedAt, s.ClosedAt, s.OpeningCash, s.ExpectedCash, s.CountedCash, s.CountedCash - s.ExpectedCash, s.Status, s.Notes);

    public Task<ShiftDto?> CurrentShiftAsync(long terminalId, CancellationToken ct) =>
        db.Set<PosShift>().AsNoTracking().Where(s => s.TerminalId == terminalId && s.BranchId == user.BranchId && s.Status == ShiftStatus.Open)
            .Select(ShiftProjection).FirstOrDefaultAsync(ct);

    public async Task<PagedResult<ShiftDto>> ShiftsAsync(PageQuery p, long? terminalId, CancellationToken ct)
    {
        var q = db.Set<PosShift>().AsNoTracking().Where(s => s.BranchId == user.BranchId);
        if (terminalId is > 0) q = q.Where(s => s.TerminalId == terminalId);
        var size = Math.Clamp(p.PageSize, 1, 200);
        return new PagedResult<ShiftDto>(
            await q.OrderByDescending(s => s.OpenedAt).Skip((Math.Max(1, p.Page) - 1) * size).Take(size).Select(ShiftProjection).ToListAsync(ct),
            await q.CountAsync(ct), p.Page, size);
    }

    public async Task<ShiftDto> OpenShiftAsync(OpenShiftRequest r, CancellationToken ct)
    {
        user.Require(Permissions.PosShift);
        if (r.OpeningCash < 0) throw new DomainException("Opening cash cannot be negative.");
        if (!await db.Set<PosTerminal>().AnyAsync(t => t.Id == r.TerminalId && t.BranchId == user.BranchId && t.IsActive, ct))
            throw new DomainException("Choose an active terminal of this branch.");
        if (await db.Set<PosShift>().AnyAsync(s => s.TerminalId == r.TerminalId && s.Status == ShiftStatus.Open, ct))
            throw new DomainException("A shift is already open at this counter.");
        var s = new PosShift
        {
            BranchId = user.BranchId, TerminalId = r.TerminalId, UserId = user.RequireUserId(), UserName = user.UserName ?? "",
            OpenedAt = DateTime.UtcNow, OpeningCash = Money.R2(r.OpeningCash), Status = ShiftStatus.Open,
        };
        db.Set<PosShift>().Add(s);
        await db.SaveChangesAsync(ct);
        return await db.Set<PosShift>().Where(x => x.Id == s.Id).Select(ShiftProjection).FirstAsync(ct);
    }

    public async Task<ShiftReport> AddCashMovementAsync(long shiftId, CashMovementRequest r, CancellationToken ct)
    {
        user.Require(Permissions.PosShift);
        if (r.Amount == 0) throw new DomainException("Enter an amount.");
        if (string.IsNullOrWhiteSpace(r.Reason)) throw new DomainException("Enter a reason.");
        var s = await OpenShiftAsync(shiftId, ct);
        var m = new PosCashMovement
        {
            At = DateTime.UtcNow, Amount = Money.R2(r.Amount), Reason = r.Reason.Trim(), UserName = user.UserName ?? "", AccountId = r.AccountId,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        s.Movements.Add(m);
        await db.SaveChangesAsync(ct);
        if (r.AccountId is { } accountId)
        {
            var account = await db.Set<LedgerAccount>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.IsActive, ct)
                          ?? throw new DomainException("Choose an active account.");
            if (account.Code == SystemAccounts.Cash) throw new DomainException("Choose the other account, not Cash.");
            var j = await ledger.BuilderAsync(ct);
            if (m.Amount > 0) j.Dr(SystemAccounts.Cash, m.Amount).CrId(account.Id, m.Amount);
            else j.DrId(account.Id, -m.Amount).Cr(SystemAccounts.Cash, -m.Amount);
            var today = IndiaTime.Today;
            var fy = await years.ForDateAsync(today, ct);
            await ledger.PostAsync("PosCash", m.Id, $"SHIFT-{s.Id}", today, s.BranchId, fy.Id, j.Lines,
                $"Counter cash {(m.Amount > 0 ? "in" : "out")}: {m.Reason}", ct);
        }
        await tx.CommitAsync(ct);
        return await ReportAsync(shiftId, ct);
    }

    public async Task<ShiftReport> CloseShiftAsync(long shiftId, CloseShiftRequest r, CancellationToken ct)
    {
        user.Require(Permissions.PosShift);
        var s = await OpenShiftAsync(shiftId, ct);
        var report = await ReportAsync(shiftId, ct);
        (s.ExpectedCash, s.CountedCash, s.Notes, s.ClosedAt, s.Status) =
            (report.ExpectedCash, Money.R2(r.CountedCash), r.Notes?.Trim(), DateTime.UtcNow, ShiftStatus.Closed);
        await db.SaveChangesAsync(ct);
        return await ReportAsync(shiftId, ct);
    }

    /// <summary>X report while the shift is open, Z report once it is closed.</summary>
    public async Task<ShiftReport> ReportAsync(long shiftId, CancellationToken ct)
    {
        var shift = await db.Set<PosShift>().AsNoTracking().Where(s => s.Id == shiftId && s.BranchId == user.BranchId)
                        .Select(ShiftProjection).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Shift", shiftId);
        var bills = db.Set<TradeDocument>().AsNoTracking().Where(d => d.ShiftId == shiftId);
        var posted = await bills.Where(d => d.Status == DocStatus.Posted)
            .Select(d => new { d.Type, d.NetAmount, Tax = d.Cgst + d.Sgst + d.Igst, Discount = d.LineDiscount + d.BillDiscount }).ToListAsync(ct);
        var payments = await db.Set<DocPayment>().AsNoTracking()
            .Join(bills.Where(d => d.Status == DocStatus.Posted), p => p.TradeDocumentId, d => d.Id, (p, d) => new { p.Mode, p.Amount, d.Type })
            .ToListAsync(ct);
        var movements = await db.Set<PosCashMovement>().AsNoTracking().Where(m => m.PosShiftId == shiftId).OrderBy(m => m.At)
            .Select(m => new CashMovementDto(m.At, m.Amount, m.Reason, m.UserName)).ToListAsync(ct);

        bool IsSale(DocType t) => t == DocType.SalesInvoice;
        var sales = posted.Where(x => IsSale(x.Type)).ToList();
        var returns = posted.Where(x => !IsSale(x.Type)).ToList();
        var modes = payments.GroupBy(p => p.Mode).Select(g =>
        {
            var s = g.Where(x => IsSale(x.Type)).Sum(x => x.Amount);
            var r = g.Where(x => !IsSale(x.Type)).Sum(x => x.Amount);
            return new ModeTotal(g.Key, s, r, s - r);
        }).OrderBy(m => m.Mode).ToList();
        var cashSales = payments.Where(p => p.Mode == PaymentMode.Cash && IsSale(p.Type)).Sum(p => p.Amount);
        var cashRefunds = payments.Where(p => p.Mode == PaymentMode.Cash && !IsSale(p.Type)).Sum(p => p.Amount);
        var cashIn = movements.Where(m => m.Amount > 0).Sum(m => m.Amount);
        var cashOut = -movements.Where(m => m.Amount < 0).Sum(m => m.Amount);

        return new ShiftReport(shift,
            sales.Count, returns.Count,
            await bills.CountAsync(d => d.Status == DocStatus.Cancelled, ct),
            await bills.CountAsync(d => d.Status == DocStatus.Draft, ct),
            sales.Sum(x => x.NetAmount), returns.Sum(x => x.NetAmount), sales.Sum(x => x.NetAmount) - returns.Sum(x => x.NetAmount),
            sales.Sum(x => x.Tax) - returns.Sum(x => x.Tax), sales.Sum(x => x.Discount),
            modes, movements, cashSales, cashRefunds, cashIn, cashOut,
            shift.OpeningCash + cashSales - cashRefunds + cashIn - cashOut);
    }

    public async Task<TradeDocumentDto> CheckoutAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        user.Authorize(dto.Type, SalesChannel.Counter, TradeAction.Post);
        if (dto.Type is not (DocType.SalesInvoice or DocType.SalesReturn)) throw new DomainException("Only bills and returns are made at the counter.");
        return await docs.SaveAndPostAsync(dto with { Channel = SalesChannel.Counter, Date = IndiaTime.Today }, ct);
    }

    /// <summary>Parks a bill as a draft to finish later.</summary>
    public Task<TradeDocumentDto> HoldAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        user.Authorize(DocType.SalesInvoice, SalesChannel.Counter, TradeAction.Edit);
        return docs.SaveAsync(dto with { Type = DocType.SalesInvoice, Channel = SalesChannel.Counter }, ct);
    }

    public Task<List<TradeListRow>> HeldAsync(long terminalId, CancellationToken ct) =>
        db.Set<TradeDocument>().AsNoTracking()
            .Where(d => d.BranchId == user.BranchId && d.TerminalId == terminalId && d.Channel == SalesChannel.Counter && d.Status == DocStatus.Draft)
            .OrderBy(d => d.Id)
            .Select(d => new TradeListRow(d.Id, d.Type, d.Channel, d.DocNo, d.Date, d.PartyName, d.Reference, d.TaxableAmount, d.NetAmount,
                d.Status, d.Lines.Count, d.DueDate))
            .ToListAsync(ct);

    /// <summary>A customer's loyalty points, by mobile number, for the counter's payment screen.</summary>
    public async Task<LoyaltyStatusDto> LoyaltyAsync(string? phone, CancellationToken ct)
    {
        var c = await db.Set<Company>().AsNoTracking().OrderBy(x => x.Id).FirstAsync(ct);
        c.LoyaltyEnabled &= licence.Current.Has(AllBiz.Licensing.LicencePlans.Keys.Loyalty);
        var number = TradeDocumentService.LoyaltyPhone(phone);
        var balance = c.LoyaltyEnabled && number is not null ? await TradeDocumentService.LoyaltyBalanceAsync(db, number, ct) : 0;
        return new LoyaltyStatusDto(c.LoyaltyEnabled, number, balance, c.LoyaltyPointValue, c.LoyaltyMinRedeem,
            Math.Max(0, balance) * c.LoyaltyPointValue, c.LoyaltyEnabled && balance > 0 && balance >= c.LoyaltyMinRedeem);
    }

    public async Task<CreditVoucherDto> VoucherAsync(string code, CancellationToken ct)
    {
        var c = code.Trim().ToUpperInvariant();
        return await db.Set<CreditVoucher>().AsNoTracking().Where(v => v.Code == c)
                   .Select(v => new CreditVoucherDto(v.Id, v.Code, v.IssuedOn, v.ExpiresOn, v.Amount, v.Balance, v.CustomerName, v.CustomerPhone, v.Status,
                       db.Set<TradeDocument>().Where(d => d.Id == v.SourceDocumentId).Select(d => d.DocNo).FirstOrDefault()))
                   .FirstOrDefaultAsync(ct)
               ?? throw new DomainException($"Credit voucher '{code}' was not found.");
    }

    public async Task<PagedResult<CreditVoucherDto>> VouchersAsync(PageQuery p, CancellationToken ct)
    {
        var q = db.Set<CreditVoucher>().AsNoTracking().Where(v => v.BranchId == user.BranchId);
        if (!string.IsNullOrWhiteSpace(p.Search))
        {
            var s = p.Search.Trim();
            q = q.Where(v => EF.Functions.ILike(v.Code, $"%{s}%") || EF.Functions.ILike(v.CustomerName ?? "", $"%{s}%") || v.CustomerPhone == s);
        }
        if (p.Active == true) q = q.Where(v => v.Status == CreditVoucherStatus.Active);
        var size = Math.Clamp(p.PageSize, 1, 200);
        var items = await q.OrderByDescending(v => v.Id).Skip((Math.Max(1, p.Page) - 1) * size).Take(size)
            .Select(v => new CreditVoucherDto(v.Id, v.Code, v.IssuedOn, v.ExpiresOn, v.Amount, v.Balance, v.CustomerName, v.CustomerPhone, v.Status,
                db.Set<TradeDocument>().Where(d => d.Id == v.SourceDocumentId).Select(d => d.DocNo).FirstOrDefault()))
            .ToListAsync(ct);
        return new PagedResult<CreditVoucherDto>(items, await q.CountAsync(ct), p.Page, size);
    }

    private async Task<PosShift> OpenShiftAsync(long shiftId, CancellationToken ct)
    {
        var s = await db.Set<PosShift>().Include(x => x.Movements).FirstOrDefaultAsync(x => x.Id == shiftId && x.BranchId == user.BranchId, ct)
                ?? throw new NotFoundException("Shift", shiftId);
        if (s.Status != ShiftStatus.Open) throw new DomainException("This shift is already closed.");
        return s;
    }
}
