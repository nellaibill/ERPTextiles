using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Common;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Inventory;

public record StockJournalLineDto(long Id, long VariantId, string? VariantName, string? Sku, string? Uom, bool TrackLots,
    long? LotId, string? LotNo, string? LotBarcode, decimal Qty, decimal? SystemQty, decimal Rate, string? Reason, string? NewLotNo, string? Shade);

public record StockJournalDto(long Id, StockJournalKind Kind, string? DocNo, DateOnly Date, long LocationId, string? LocationName,
    long? ToLocationId, string? ToLocationName, DocStatus Status, string? Remarks, List<StockJournalLineDto> Lines, uint Version) : IVersioned;

public record StockJournalRow(long Id, StockJournalKind Kind, string? DocNo, DateOnly Date, string Location, string? ToLocation,
    DocStatus Status, int Lines, decimal TotalQty, string? Remarks);

public class StockJournalService(IAppDbContext db, ICurrentUser user, FinancialYearService years, NumberSeriesService series,
    StockPostingService stock, StockQueryService query, LotService lots)
{
    public async Task<PagedResult<StockJournalRow>> ListAsync(StockJournalKind kind, PageQuery p, CancellationToken ct)
    {
        var q = db.Set<StockJournal>().AsNoTracking().Where(j => j.Kind == kind && j.BranchId == user.BranchId);
        if (!string.IsNullOrWhiteSpace(p.Search)) q = q.Where(j => EF.Functions.ILike(j.DocNo ?? "", $"%{p.Search}%") || EF.Functions.ILike(j.Remarks ?? "", $"%{p.Search}%"));
        var total = await q.CountAsync(ct);
        var size = Math.Clamp(p.PageSize, 1, 200);
        var items = await q.OrderByDescending(j => j.Date).ThenByDescending(j => j.Id).Skip((Math.Max(1, p.Page) - 1) * size).Take(size)
            .Select(j => new StockJournalRow(j.Id, j.Kind, j.DocNo, j.Date, j.Location!.Name, j.ToLocation != null ? j.ToLocation.Name : null,
                j.Status, j.Lines.Count, j.Lines.Sum(l => l.Qty), j.Remarks)).ToListAsync(ct);
        return new PagedResult<StockJournalRow>(items, total, p.Page, size);
    }

    public async Task<StockJournalDto> GetAsync(long id, CancellationToken ct) =>
        await db.Set<StockJournal>().AsNoTracking().Where(j => j.Id == id && j.BranchId == user.BranchId)
            .Select(j => new StockJournalDto(j.Id, j.Kind, j.DocNo, j.Date, j.LocationId, j.Location!.Name, j.ToLocationId,
                j.ToLocation != null ? j.ToLocation.Name : null, j.Status, j.Remarks,
                j.Lines.OrderBy(l => l.LineNo).Select(l => new StockJournalLineDto(l.Id, l.VariantId,
                    l.Variant!.Item!.Name + (l.Variant.Size != null ? " - " + l.Variant.Size : "") + (l.Variant.Color != null ? " - " + l.Variant.Color : ""),
                    l.Variant.Sku, l.Variant.Item.Uom!.Code, l.Variant.Item.TrackLots, l.LotId, l.Lot != null ? l.Lot.LotNo : null,
                    l.Lot != null ? l.Lot.Barcode : null, l.Qty, l.SystemQty, l.Rate, l.Reason, l.NewLotNo, l.Shade)).ToList(), j.Version))
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Stock journal", id);

    public async Task<StockJournalDto> SaveAsync(StockJournalDto d, CancellationToken ct)
    {
        StockJournal j;
        if (d.Id == 0)
        {
            j = new StockJournal { Kind = d.Kind, BranchId = user.BranchId, Status = DocStatus.Draft };
            db.Set<StockJournal>().Add(j);
        }
        else
        {
            j = await db.Set<StockJournal>().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == d.Id && x.BranchId == user.BranchId, ct)
                ?? throw new NotFoundException("Stock journal", d.Id);
            if (j.Status != DocStatus.Draft) throw new DomainException("Only drafts can be edited.");
            if (d.Version > 0) db.Entry(j).Property(x => x.Version).OriginalValue = d.Version;
        }

        if (d.Lines.Count == 0) throw new DomainException("Add at least one item.");
        if (d.Kind == StockJournalKind.Transfer)
        {
            if (d.ToLocationId is null or 0) throw new DomainException("Choose the location to transfer to.");
            if (d.ToLocationId == d.LocationId) throw new DomainException("Transfer to a different location.");
        }
        var locIds = new[] { d.LocationId, d.ToLocationId ?? d.LocationId };
        if (await db.Set<Location>().CountAsync(l => locIds.Contains(l.Id) && l.BranchId == user.BranchId, ct) != locIds.Distinct().Count())
            throw new DomainException("Choose locations of this branch.");

        var fy = await years.ForDateAsync(d.Date, ct);
        (j.Date, j.FinancialYearId, j.LocationId, j.ToLocationId, j.Remarks) =
            (d.Date, fy.Id, d.LocationId, d.Kind == StockJournalKind.Transfer ? d.ToLocationId : null, d.Remarks);

        var variantIds = d.Lines.Select(l => l.VariantId).Distinct().ToList();
        var tracked = await db.Set<ItemVariant>().Where(v => variantIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Item!.TrackLots }).ToDictionaryAsync(v => v.Id, v => v.TrackLots, ct);

        j.Lines.Clear();
        var lineNo = 0;
        foreach (var l in d.Lines)
        {
            if (!tracked.TryGetValue(l.VariantId, out var trackLots)) throw new DomainException("An item on the list no longer exists.");
            if (l.Qty == 0 && d.Kind != StockJournalKind.StockCount) throw new DomainException($"Line {lineNo + 1}: enter a quantity.");
            if (l.Qty < 0 && d.Kind is StockJournalKind.Opening or StockJournalKind.Transfer or StockJournalKind.StockCount)
                throw new DomainException($"Line {lineNo + 1}: quantity cannot be negative.");
            if (trackLots && l.LotId is null && d.Kind != StockJournalKind.Opening)
                throw new DomainException($"Line {lineNo + 1}: choose the roll / lot.");
            j.Lines.Add(new StockJournalLine
            {
                LineNo = ++lineNo, VariantId = l.VariantId, LotId = trackLots ? l.LotId : null, Qty = Money.R3(l.Qty), Rate = l.Rate,
                Reason = l.Reason, NewLotNo = trackLots ? l.NewLotNo : null, Shade = trackLots ? l.Shade : null,
            });
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(j.Id, ct);
    }

    public async Task<StockJournalDto> PostAsync(long id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await db.Set<StockJournal>().Include(x => x.Lines).ThenInclude(l => l.Variant)
                    .FirstOrDefaultAsync(x => x.Id == id && x.BranchId == user.BranchId, ct)
                ?? throw new NotFoundException("Stock journal", id);
        if (j.Status != DocStatus.Draft) throw new DomainException("This entry is already posted.");

        var fy = await years.ForDateAsync(j.Date, ct);
        j.DocNo = await series.NextAsync(StockJournal.CodeFor(j.Kind), j.BranchId, fy, ct);

        var moves = new List<StockMove>();
        foreach (var l in j.Lines)
        {
            // Opening stock, and stock found with a rate entered, come in at that rate and change the average cost.
            // Everything else moves at the average cost.
            var cost = l.Variant!.CurrentCost;
            var rate = l.Rate > 0 ? l.Rate : cost;
            switch (j.Kind)
            {
                case StockJournalKind.Opening:
                    if (l.LotId is null && await IsTrackedAsync(l.VariantId, ct))
                        l.LotId = (await lots.CreateAsync(l.VariantId, l.NewLotNo, l.Shade, l.Qty, j.Date, j.DocNo, ct)).Id;
                    moves.Add(new StockMove(j.LocationId, l.VariantId, l.LotId, l.Qty, rate, l.Id, SetsCost: true));
                    break;
                case StockJournalKind.Adjustment:
                    var found = l.Qty > 0 && l.Rate > 0;
                    moves.Add(new StockMove(j.LocationId, l.VariantId, l.LotId, l.Qty, found ? l.Rate : cost, l.Id, SetsCost: found));
                    break;
                case StockJournalKind.Transfer:
                    moves.Add(new StockMove(j.LocationId, l.VariantId, l.LotId, -l.Qty, cost, l.Id));
                    moves.Add(new StockMove(j.ToLocationId!.Value, l.VariantId, l.LotId, l.Qty, cost, l.Id));
                    break;
                case StockJournalKind.StockCount:
                    l.SystemQty = await query.AvailableAsync(l.VariantId, j.LocationId, l.LotId, ct);
                    moves.Add(new StockMove(j.LocationId, l.VariantId, l.LotId, l.Qty - l.SystemQty.Value, cost, l.Id));
                    break;
            }
        }

        j.Status = DocStatus.Posted;
        j.PostedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await stock.PostAsync($"Stock{j.Kind}", j.Id, j.DocNo, j.Date, j.BranchId, moves, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(j.Id, ct);
    }

    public async Task<StockJournalDto> CancelAsync(long id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await db.Set<StockJournal>().FirstOrDefaultAsync(x => x.Id == id && x.BranchId == user.BranchId, ct)
                ?? throw new NotFoundException("Stock journal", id);
        if (j.Status != DocStatus.Posted) throw new DomainException("Only posted entries can be cancelled.");
        await years.ForDateAsync(j.Date, ct);
        j.Status = DocStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        await stock.ReverseAsync($"Stock{j.Kind}", j.Id, j.Date, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(j.Id, ct);
    }

    public async Task DeleteDraftAsync(long id, CancellationToken ct)
    {
        var j = await db.Set<StockJournal>().FirstOrDefaultAsync(x => x.Id == id && x.BranchId == user.BranchId, ct)
                ?? throw new NotFoundException("Stock journal", id);
        if (j.Status != DocStatus.Draft) throw new DomainException("Posted entries cannot be deleted; cancel them instead.");
        db.Set<StockJournal>().Remove(j);
        await db.SaveChangesAsync(ct);
    }

    private Task<bool> IsTrackedAsync(long variantId, CancellationToken ct) =>
        db.Set<ItemVariant>().Where(v => v.Id == variantId).Select(v => v.Item!.TrackLots).FirstAsync(ct);
}
