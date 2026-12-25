using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

/// <summary>Loyalty points on counter bills, kept by the customer's mobile number.</summary>
public partial class TradeDocumentService
{
    /// <summary>The 10-digit mobile number points are kept under, or null when there is none.</summary>
    public static string? LoyaltyPhone(string? phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        if (digits.Length == 11 && digits.StartsWith('0')) digits = digits[1..];
        return digits.Length == 10 && digits[0] is >= '6' and <= '9' ? digits : null;
    }

    public static Task<int> LoyaltyBalanceAsync(IAppDbContext db, string phone, CancellationToken ct) =>
        db.Set<LoyaltyEntry>().Where(x => x.Phone == phone).SumAsync(x => x.Points, ct);

    /// <summary>
    /// On posting a counter bill: points used to pay are checked and taken off, and the customer earns points on
    /// the rest. On a counter return: points are taken back for what was returned, and a refund paid out in points
    /// goes back to the customer.
    /// </summary>
    private async Task ApplyLoyaltyAsync(TradeDocument e, CancellationToken ct)
    {
        var inPoints = e.Payments.Where(p => p.Mode == PaymentMode.Points).Sum(p => p.Amount);
        var c = await company.SettingsAsync(ct);
        if (!c.LoyaltyEnabled || !licence.Current.Has(AllBiz.Licensing.LicencePlans.Keys.Loyalty))
        {
            if (inPoints > 0) throw new DomainException("Loyalty points are switched off. Choose another way to pay.");
            return;
        }
        var phone = await LoyaltyPhoneOfAsync(e, ct);
        if (inPoints > 0 && phone is null) throw new DomainException("Enter the customer's 10-digit mobile number to use loyalty points.");

        var points = inPoints / c.LoyaltyPointValue;
        if (points != decimal.Truncate(points))
            throw new DomainException($"Points go in whole points of ₹{c.LoyaltyPointValue:0.##} each: ₹{inPoints:0.##} is not a whole number of points.");

        if (e.Type == DocType.SalesInvoice)
        {
            if (points > 0)
            {
                var balance = await LoyaltyBalanceAsync(db, phone!, ct);
                if (balance < c.LoyaltyMinRedeem)
                    throw new DomainException($"Points can be used once a customer has {c.LoyaltyMinRedeem}; this customer has {balance}.");
                if (points > balance)
                    throw new DomainException($"This customer has {balance} points (₹{balance * c.LoyaltyPointValue:0.##}); the bill uses {points:0}.");
                AddLoyalty(e, phone!, -(int)points, LoyaltyKind.Redeemed);
            }
            var earned = phone is null ? 0 : (int)Math.Floor((e.NetAmount - inPoints) * c.LoyaltyPointsPer100 / 100);
            if (earned > 0) AddLoyalty(e, phone!, earned, LoyaltyKind.Earned);
        }
        else if (e.Type == DocType.SalesReturn && phone is not null)
        {
            if (points > 0) AddLoyalty(e, phone, (int)points, LoyaltyKind.Refunded);
            var back = (int)Math.Floor((e.NetAmount - inPoints) * c.LoyaltyPointsPer100 / 100);
            if (back > 0) AddLoyalty(e, phone, -back, LoyaltyKind.TakenBack);
        }
    }

    /// <summary>Cancelling a counter bill or return undoes its points (the balance may go below zero if they were spent).</summary>
    private async Task ReverseLoyaltyAsync(TradeDocument e, CancellationToken ct)
    {
        var entries = await db.Set<LoyaltyEntry>().Where(x => x.DocumentId == e.Id).ToListAsync(ct);
        var net = entries.Sum(x => x.Points);
        if (net != 0) AddLoyalty(e, entries[0].Phone, -net, LoyaltyKind.Reversed);
    }

    private void AddLoyalty(TradeDocument e, string phone, int points, LoyaltyKind kind) =>
        db.Set<LoyaltyEntry>().Add(new LoyaltyEntry
        {
            Phone = phone, PartyId = e.PartyId, BranchId = e.BranchId, Date = e.Date, Points = points, Kind = kind, DocumentId = e.Id, DocNo = e.DocNo,
        });

    /// <summary>The bill's mobile number; for a registered customer their number; for a return the original bill's.</summary>
    private async Task<string?> LoyaltyPhoneOfAsync(TradeDocument e, CancellationToken ct)
    {
        var phone = LoyaltyPhone(e.PartyPhone);
        if (phone is null && e.PartyId is { } pid)
            phone = LoyaltyPhone(await db.Set<Party>().Where(p => p.Id == pid).Select(p => p.Phone).FirstOrDefaultAsync(ct));
        if (phone is null && e.Type == DocType.SalesReturn)
        {
            var sources = e.Lines.Where(l => l.SourceLineId is not null).Select(l => l.SourceLineId!.Value).ToList();
            var source = await db.Set<TradeLine>().Where(l => sources.Contains(l.Id)).Select(l => l.Document!.Id).FirstOrDefaultAsync(ct);
            if (source > 0)
                phone = await db.Set<LoyaltyEntry>().Where(x => x.DocumentId == source).Select(x => x.Phone).FirstOrDefaultAsync(ct)
                        ?? LoyaltyPhone(await db.Set<TradeDocument>().Where(d => d.Id == source).Select(d => d.PartyPhone).FirstOrDefaultAsync(ct));
        }
        return phone;
    }

    private record LoyaltyOnBill(int Earned, int Redeemed, int Balance);

    /// <summary>Points earned and used on a posted counter bill, and the customer's balance now; null when the bill has none.</summary>
    private async Task<LoyaltyOnBill?> LoyaltyForDtoAsync(TradeDocument d, CancellationToken ct)
    {
        if (d.Channel != SalesChannel.Counter || d.Status == DocStatus.Draft || d.Id <= 0) return null;
        var entries = await db.Set<LoyaltyEntry>().AsNoTracking().Where(x => x.DocumentId == d.Id).ToListAsync(ct);
        if (entries.Count == 0) return null;
        var earned = entries.Where(x => x.Kind == LoyaltyKind.Earned).Sum(x => x.Points);
        var redeemed = -entries.Where(x => x.Kind == LoyaltyKind.Redeemed).Sum(x => x.Points);
        return new LoyaltyOnBill(earned, redeemed, await LoyaltyBalanceAsync(db, entries[0].Phone, ct));
    }
}
