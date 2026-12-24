using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

public record LineProfit(int LineNo, string? Description, decimal Qty, decimal Taxable, decimal CostRate, decimal Cost, decimal Profit);
public record DocProfit(decimal Taxable, decimal Cost, decimal Profit, decimal? MarginPercent, bool Estimated, List<LineProfit> Lines);

/// <summary>
/// What a bill earns: its taxable value less the cost of the goods. A posted bill uses the cost recorded when it was
/// posted; a draft or quotation uses each item's current purchase price, so the owner sees the margin while billing.
/// </summary>
public class DocProfitService(IAppDbContext db)
{
    public async Task<DocProfit> ForAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        if (DocTypeInfo.Of(dto.Type).IsPurchase) throw new DomainException("Profit is shown on sales documents.");
        Dictionary<long, decimal> recorded = [];
        var posted = false;
        if (dto.Id > 0)
        {
            var saved = await db.Set<TradeDocument>().AsNoTracking().Where(d => d.Id == dto.Id)
                .Select(d => new { d.Status, Lines = d.Lines.Select(l => new { l.Id, l.CostRate }) }).FirstOrDefaultAsync(ct);
            if (saved is { Status: DocStatus.Posted })
            {
                posted = true;
                recorded = saved.Lines.Where(l => l.CostRate > 0).ToDictionary(l => l.Id, l => l.CostRate);
            }
        }
        var ids = dto.Lines.Select(l => l.VariantId).Distinct().ToList();
        var prices = await db.Set<ItemVariant>().AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.AvgCost > 0 ? v.AvgCost : v.PurchasePrice, ct);
        var lines = dto.Lines.Select((l, i) =>
        {
            var rate = posted && recorded.TryGetValue(l.Id, out var r) ? r : prices.GetValueOrDefault(l.VariantId);
            var cost = Money.R2(l.Qty * rate);
            return new LineProfit(i + 1, l.Description, l.Qty, l.TaxableAmount, rate, cost, l.TaxableAmount - cost);
        }).ToList();
        var taxable = lines.Sum(l => l.Taxable);
        var total = lines.Sum(l => l.Cost);
        // A return gives back the margin it once earned.
        var sign = dto.Type == DocType.SalesReturn ? -1 : 1;
        return new DocProfit(sign * taxable, sign * total, sign * (taxable - total),
            taxable == 0 ? null : Math.Round((taxable - total) / taxable * 100, 2), !posted, lines);
    }
}
