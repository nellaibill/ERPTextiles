using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

/// <summary>Sales counter rules: terminal and shift, discount permission, and credit vouchers.</summary>
public partial class TradeDocumentService
{
    private async Task ApplyCounterAsync(TradeDocument e, TradeDocumentDto d, bool preview, CancellationToken ct)
    {
        // Counter prices are shelf prices (usually GST-inclusive). A return keeps the original bill's basis.
        if (e.Type == DocType.SalesInvoice) e.PriceIncludesTax = (await company.SettingsAsync(ct)).PosPriceIncludesTax;
        if (preview && d.TerminalId is null) return;

        var terminal = await db.Set<PosTerminal>().AsNoTracking()
                           .FirstOrDefaultAsync(t => t.Id == d.TerminalId && t.BranchId == e.BranchId && t.IsActive, ct)
                       ?? throw new DomainException("Choose this counter's terminal first.");
        var shiftId = await db.Set<PosShift>().Where(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open)
            .Select(s => (long?)s.Id).FirstOrDefaultAsync(ct) ?? throw new DomainException("Open a shift at this counter first.");
        (e.TerminalId, e.ShiftId, e.LocationId) = (terminal.Id, shiftId, terminal.LocationId);

        if (e.Type == DocType.SalesInvoice && !user.Has(Permissions.PosDiscount))
        {
            var below = e.Lines.FirstOrDefault(l => l.DiscountPercent > 0 || l.DiscountAmount > 0 || l.Rate < l.Variant!.SalePrice);
            if (below is not null || e.BillDiscount > 0)
                throw new DomainException($"You need the 'Pos.Discount' permission to give a discount{(below is null ? "" : $" ({below.Description})")}.");
        }

        var cash = e.Payments.Where(p => p.Mode == PaymentMode.Cash).Sum(p => p.Amount);
        e.Tendered = Money.R2(Math.Max(d.Tendered, cash));
        e.ChangeGiven = e.Type == DocType.SalesInvoice ? e.Tendered - cash : 0;
    }

    private async partial Task OnPostedAsync(TradeDocument e, CancellationToken ct)
    {
        if (e.Channel != SalesChannel.Counter) return;
        await ApplyLoyaltyAsync(e, ct);
        foreach (var p in e.Payments.Where(p => p.Mode == PaymentMode.CreditVoucher))
        {
            if (e.Type == DocType.SalesInvoice)
            {
                var v = await FindVoucherAsync(p.Reference, ct);
                if (v.Status != CreditVoucherStatus.Active || v.Balance <= 0) throw new DomainException($"Credit voucher {v.Code} is {v.Status.ToString().ToLower()}.");
                if (v.ExpiresOn is { } exp && exp < e.Date) throw new DomainException($"Credit voucher {v.Code} expired on {exp:dd-MM-yyyy}.");
                if (p.Amount > v.Balance) throw new DomainException($"Credit voucher {v.Code} has only ₹{v.Balance:N2} left.");
                v.Balance -= p.Amount;
                if (v.Balance == 0) v.Status = CreditVoucherStatus.Used;
                p.Reference = v.Code;
            }
            else
            {
                var fy = await years.ForDateAsync(e.Date, ct);
                var code = await series.NextAsync("CV", e.BranchId, fy, ct);
                db.Set<CreditVoucher>().Add(new CreditVoucher
                {
                    Code = code, BranchId = e.BranchId, IssuedOn = e.Date, Amount = p.Amount, Balance = p.Amount, PartyId = e.PartyId,
                    CustomerName = e.PartyName, CustomerPhone = e.PartyPhone, SourceDocumentId = e.Id, Status = CreditVoucherStatus.Active,
                });
                p.Reference = code;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private async partial Task OnCancellingAsync(TradeDocument e, CancellationToken ct)
    {
        if (e.Channel != SalesChannel.Counter) return;
        await ReverseLoyaltyAsync(e, ct);
        foreach (var p in e.Payments.Where(p => p.Mode == PaymentMode.CreditVoucher))
        {
            var v = await FindVoucherAsync(p.Reference, ct);
            if (e.Type == DocType.SalesInvoice)
            {
                v.Balance += p.Amount;
                if (v.Status == CreditVoucherStatus.Used) v.Status = CreditVoucherStatus.Active;
            }
            else
            {
                if (v.Balance != v.Amount || v.Status != CreditVoucherStatus.Active)
                    throw new DomainException($"Credit voucher {v.Code} has already been used, so this return cannot be cancelled.");
                v.Balance = 0;
                v.Status = CreditVoucherStatus.Cancelled;
            }
        }
    }

    private async Task<CreditVoucher> FindVoucherAsync(string? code, CancellationToken ct)
    {
        var c = code?.Trim().ToUpperInvariant() ?? "";
        return await db.Set<CreditVoucher>().FirstOrDefaultAsync(v => v.Code == c, ct)
               ?? throw new DomainException($"Credit voucher '{code}' was not found.");
    }
}
