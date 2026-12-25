using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Accounts;
using TextileErp.Application.Common;
using TextileErp.Application.Inventory;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

/// <summary>
/// One engine for every purchase and sales document. Drafts can be edited freely; posting assigns the number
/// and writes the document, stock and ledger in a single transaction; cancelling reverses stock and ledger.
/// </summary>
public partial class TradeDocumentService(IAppDbContext db, ICurrentUser user, FinancialYearService years, NumberSeriesService series,
    StockPostingService stock, LotService lots, LedgerPostingService ledger, PartyBalanceService balances, CompanyService company,
    AllBiz.Licensing.LicenceService licence)
{
    /// <summary>Purchase orders and goods receipts, and sales orders and delivery challans, are in the Gold plan.</summary>
    private void RequirePlanFor(DocType type)
    {
        var feature = type switch
        {
            DocType.PurchaseOrder or DocType.GoodsReceipt => AllBiz.Licensing.LicencePlans.Keys.PurchaseOrders,
            DocType.SalesOrder or DocType.DeliveryChallan => AllBiz.Licensing.LicencePlans.Keys.Wholesale,
            _ => null,
        };
        if (feature is not null) licence.RequireFeature(feature);
    }

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<TradeListRow>> ListAsync(TradeListQuery q, CancellationToken ct)
    {
        var query = db.Set<TradeDocument>().AsNoTracking().Where(d => d.BranchId == user.BranchId && d.Type == q.Type);
        if (q.Channel is { } ch) query = query.Where(d => d.Channel == ch);
        if (q.Status is { } st) query = query.Where(d => d.Status == st);
        if (q.PartyId is > 0) query = query.Where(d => d.PartyId == q.PartyId);
        if (q.From is { } f) query = query.Where(d => d.Date >= f);
        if (q.To is { } t) query = query.Where(d => d.Date <= t);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(d => EF.Functions.ILike(d.DocNo ?? "", $"%{s}%") || EF.Functions.ILike(d.PartyName ?? "", $"%{s}%")
                                     || EF.Functions.ILike(d.Reference ?? "", $"%{s}%") || d.PartyPhone == s);
        }
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var items = await query.OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
            .Skip((Math.Max(1, q.Page) - 1) * size).Take(size)
            .Select(d => new TradeListRow(d.Id, d.Type, d.Channel, d.DocNo, d.Date, d.PartyName, d.Reference, d.TaxableAmount,
                d.NetAmount, d.Status, d.Lines.Count, d.DueDate))
            .ToListAsync(ct);
        return new PagedResult<TradeListRow>(items, total, q.Page, size);
    }

    public async Task<TradeDocumentDto> GetAsync(long id, CancellationToken ct)
    {
        var d = await LoadAsync(id, tracking: false, ct);
        return await ToDtoAsync(d, ct);
    }

    /// <summary>Recalculates a document on screen without saving it.</summary>
    public async Task<TradeDocumentDto> CalculateAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        var e = new TradeDocument { BranchId = user.BranchId, Status = DocStatus.Draft };
        await ApplyAsync(e, dto, preview: true, ct);
        await CalculateTotalsAsync(e, ct);
        return await ToDtoAsync(e, ct);
    }

    // ---------------------------------------------------------------- drafts

    public async Task<TradeDocumentDto> SaveAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        var e = await SaveCoreAsync(dto, ct);
        return await GetAsync(e.Id, ct);
    }

    /// <summary>Saves and posts in one transaction (sales counter checkout).</summary>
    public async Task<TradeDocumentDto> SaveAndPostAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await SaveCoreAsync(dto, ct);
        await PostDocumentAsync(e, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    private async Task<TradeDocument> SaveCoreAsync(TradeDocumentDto dto, CancellationToken ct)
    {
        RequirePlanFor(dto.Type);
        TradeDocument e;
        if (dto.Id == 0)
        {
            e = new TradeDocument { BranchId = user.BranchId, Status = DocStatus.Draft };
            db.Set<TradeDocument>().Add(e);
        }
        else
        {
            e = await LoadAsync(dto.Id, tracking: true, ct);
            if (e.Status != DocStatus.Draft) throw new DomainException("Only drafts can be edited.");
            if (e.Type != dto.Type) throw new DomainException("The document type cannot change.");
            if (dto.Version > 0) db.Entry(e).Property(x => x.Version).OriginalValue = dto.Version;
        }
        await ApplyAsync(e, dto, preview: false, ct);
        await CalculateTotalsAsync(e, ct);
        await db.SaveChangesAsync(ct);
        return e;
    }

    public async Task DeleteDraftAsync(long id, CancellationToken ct)
    {
        var e = await LoadAsync(id, tracking: true, ct);
        if (e.Status != DocStatus.Draft) throw new DomainException("Posted documents cannot be deleted; cancel them instead.");
        db.Set<TradeDocument>().Remove(e);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A new document pre-filled with the pending lines of a source (PO → GRN, SO → challan, invoice → return …).</summary>
    public async Task<TradeDocumentDto> ConvertAsync(long sourceId, DocType target, CancellationToken ct)
    {
        RequirePlanFor(target);
        var src = await LoadAsync(sourceId, tracking: false, ct);
        if (!DocTypeInfo.Of(target).Sources.Contains(src.Type))
            throw new DomainException($"A {DocTypeInfo.Of(target).Name.ToLower()} cannot be made from a {src.Info.Name.ToLower()}.");
        if (src.Status != DocStatus.Posted) throw new DomainException("Post the source document first.");

        var consumed = await ConsumedAsync(src.Lines.Select(l => l.Id).ToList(), null, ct);
        var lines = src.Lines.Select(l => (l, pending: l.Qty - consumed.GetValueOrDefault(l.Id))).Where(x => x.pending > 0).ToList();
        if (lines.Count == 0)
            throw new DomainException(DocTypeInfo.Of(target).IsReturn
                ? $"Everything on {src.DocNo} has already been returned."
                : $"Everything on {src.DocNo} has already been processed.");

        var srcDto = await ToDtoAsync(src, ct);
        var template = srcDto with
        {
            Id = 0, Type = target, DocNo = null, Status = DocStatus.Draft, Date = IndiaTime.Today,
            DueDate = null, PostedAt = null, CancelReason = null, Version = 0, Payments = [], Tendered = 0, ChangeGiven = 0,
            ShiftId = null, TerminalId = null, BillDiscount = target is DocType.SalesReturn or DocType.PurchaseReturn ? 0 : src.BillDiscount,
            OtherCharges = target is DocType.SalesReturn or DocType.PurchaseReturn ? 0 : src.OtherCharges,
            Lines = lines.Select(x => srcDto.Lines.First(dl => dl.Id == x.l.Id) with
            {
                Id = 0, Qty = x.pending, SourceLineId = x.l.Id, PendingQty = null, SourceDocNo = src.DocNo,
                // Inward documents from orders still need new lots; everything else keeps the source lot.
                LotId = target == DocType.GoodsReceipt || (target == DocType.PurchaseInvoice && src.Type == DocType.PurchaseOrder) ? null : x.l.LotId,
            }).ToList(),
        };
        return await CalculateAsync(template, ct);
    }

    // ---------------------------------------------------------------- posting

    public async Task<TradeDocumentDto> PostAsync(long id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LoadAsync(id, tracking: true, ct);
        await PostDocumentAsync(e, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Posts a loaded, tracked draft. The caller owns the transaction.</summary>
    internal async Task PostDocumentAsync(TradeDocument e, CancellationToken ct)
    {
        if (e.Status != DocStatus.Draft) throw new DomainException("This document is already posted.");
        RequirePlanFor(e.Type);
        if (e.Lines.Count == 0) throw new DomainException("Add at least one item.");
        var info = e.Info;
        if (info.PostsLedger && string.IsNullOrEmpty(e.PlaceOfSupply))
            throw new DomainException("Set your company's GSTIN or state in Admin → Company before posting invoices.");
        var fy = await years.ForDateAsync(e.Date, ct);
        e.FinancialYearId = fy.Id;
        await CalculateTotalsAsync(e, ct);
        if (e.RefusesZeroValueLines && e.ZeroValueLines() is { Count: > 0 } zero) throw new DomainException(ZeroLinesMessage(zero));

        await CheckSourceQuantitiesAsync(e, ct);
        if (e.Type == DocType.SalesInvoice && e.Channel == SalesChannel.Counter || e.Type == DocType.SalesReturn && e.Channel == SalesChannel.Counter)
        {
            var paid = e.Payments.Sum(p => p.Amount);
            if (paid != e.NetAmount) throw new DomainException($"Payments ({paid:0.00}) must equal the bill amount ({e.NetAmount:0.00}).");
            if (e.Payments.Any(p => p.Mode == PaymentMode.Credit) && e.PartyId is null)
                throw new DomainException("Choose a customer to bill on credit.");
        }
        if (e.Type == DocType.SalesInvoice) await CheckCreditLimitAsync(e, ct);

        e.DocNo = await series.NextAsync(DocTypeInfo.NumberCode(e.Type, e.Channel), e.BranchId, fy, ct);
        e.Status = DocStatus.Posted;
        e.PostedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (info.StockSign != 0) await PostStockAsync(e, ct);
        if (info.PostsLedger) await PostLedgerAsync(e, ct);
        await OnPostedAsync(e, ct);
    }

    /// <summary>"Line 2 (Cotton saree, Red) comes to ₹0. …" naming every such line, so a long invoice is fixed in one go.</summary>
    internal static string ZeroLinesMessage(IReadOnlyList<TradeLine> zero)
    {
        var named = zero.Take(5).Select(l => $"line {l.LineNo} ({l.Description})").ToList();
        if (zero.Count > 5) named.Add($"{zero.Count - 5} more");
        var list = named.Count == 1 ? named[0] : $"{string.Join(", ", named.SkipLast(1))} and {named[^1]}";
        return zero.Count == 1
            ? $"{char.ToUpperInvariant(list[0])}{list[1..]} comes to ₹0. A bill cannot carry a ₹0 line: enter its price, or remove it."
            : $"{char.ToUpperInvariant(list[0])}{list[1..]} come to ₹0. A bill cannot carry ₹0 lines: enter their prices, or remove them.";
    }

    private async Task PostStockAsync(TradeDocument e, CancellationToken ct)
    {
        var sign = e.Info.StockSign;
        var sourceTypes = await SourceTypesAsync(e, ct);
        var moves = new List<StockMove>();
        var billedReceipts = new List<TradeLine>();
        foreach (var l in e.Lines)
        {
            // Remember the latest landed cost as the item's purchase price (an invoice may add freight to a receipt).
            if (e.Type is DocType.GoodsReceipt or DocType.PurchaseInvoice && l.CostRate > 0) l.Variant!.PurchasePrice = Money.R2(l.CostRate);
            // Sales keep the cost at the time of sale (the average cost), for margin reports.
            if (!e.Info.IsPurchase) l.CostRate = Money.R2(l.Variant!.CurrentCost);
            if (l.SourceLineId is { } src && sourceTypes.TryGetValue(src, out var srcType) && DocTypeInfo.MovedStock(srcType))
            {
                if (e.Type == DocType.PurchaseInvoice && srcType == DocType.GoodsReceipt) billedReceipts.Add(l);
                continue;
            }
            var tracked = l.Variant!.Item!.TrackLots;
            if (tracked && l.LotId is null)
            {
                if (sign < 0) throw new DomainException($"Line {l.LineNo} ({l.Description}): choose the roll / lot.");
                l.LotId = (await lots.CreateAsync(l.VariantId, l.NewLotNo, l.Shade, l.Qty, e.Date, e.DocNo, ct)).Id;
            }
            // Goods from or back to a supplier move at their own landed cost and change the average; the rest move at it.
            var rate = e.Info.IsPurchase && l.CostRate > 0 ? l.CostRate : l.Variant.CurrentCost;
            moves.Add(new StockMove(e.LocationId, l.VariantId, l.LotId, sign * l.Qty, rate, l.Id, SetsCost: e.Info.IsPurchase));
        }
        await db.SaveChangesAsync(ct);
        await stock.PostAsync(e.Type.ToString(), e.Id, e.DocNo!, e.Date, e.BranchId, moves, ct);
        if (billedReceipts.Count > 0) await CarryInvoiceCostAsync(e, billedReceipts, ct);
    }

    /// <summary>
    /// An invoice for goods already received can cost more or less than the receipt did: freight, or a rate the
    /// supplier changed. The difference goes into the value of the goods still in stock, and so into the average
    /// cost, the same as when the invoice brings the goods in itself. Goods already sold keep the cost they went
    /// out at; their share stays in purchases in the books.
    /// </summary>
    private async Task CarryInvoiceCostAsync(TradeDocument e, List<TradeLine> lines, CancellationToken ct)
    {
        var srcIds = lines.Select(l => l.SourceLineId!.Value).ToList();
        var received = await db.Set<StockMovement>().AsNoTracking()
            .Where(m => m.DocType == nameof(DocType.GoodsReceipt) && !m.IsReversal && m.QtyIn > 0 && m.DocLineId != null && srcIds.Contains(m.DocLineId.Value))
            .Select(m => new { Line = m.DocLineId!.Value, m.LocationId, m.LotId, m.Rate })
            .ToListAsync(ct);
        var variantIds = lines.Select(l => l.VariantId).Distinct().ToList();
        var held = await db.Set<StockBalance>().Where(b => variantIds.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { g.Key, Qty = g.Sum(b => b.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        var moves = new List<StockMove>();
        foreach (var l in lines)
        {
            var r = received.FirstOrDefault(m => m.Line == l.SourceLineId);
            var qty = Math.Min(l.Qty, held.GetValueOrDefault(l.VariantId));
            var rate = Math.Round(l.CostRate, 4);
            if (r is null || rate <= 0 || qty <= 0 || Math.Abs((rate - r.Rate) * qty) < 0.01m) continue;
            held[l.VariantId] -= qty;
            moves.Add(new StockMove(r.LocationId, l.VariantId, r.LotId, -qty, r.Rate, l.Id, SetsCost: true));
            moves.Add(new StockMove(r.LocationId, l.VariantId, r.LotId, qty, rate, l.Id, SetsCost: true));
        }
        if (moves.Count > 0) await stock.PostAsync(StockMoveTypes.PurchaseCost, e.Id, e.DocNo!, e.Date, e.BranchId, moves, ct);
    }

    private async Task PostLedgerAsync(TradeDocument e, CancellationToken ct)
    {
        var j = await ledger.BuilderAsync(ct);
        var p = e.PartyId;
        switch (e.Type)
        {
            case DocType.PurchaseInvoice:
                j.Dr(SystemAccounts.Purchase, e.TaxableAmount).Dr(SystemAccounts.InputCgst, e.Cgst).Dr(SystemAccounts.InputSgst, e.Sgst)
                 .Dr(SystemAccounts.InputIgst, e.Igst).Dr(SystemAccounts.FreightInward, e.OtherCharges).Dr(SystemAccounts.RoundOff, e.RoundOff)
                 .Cr(SystemAccounts.Creditors, e.NetAmount, p);
                break;
            case DocType.PurchaseReturn:
                j.Dr(SystemAccounts.Creditors, e.NetAmount, p).Cr(SystemAccounts.PurchaseReturn, e.TaxableAmount)
                 .Cr(SystemAccounts.InputCgst, e.Cgst).Cr(SystemAccounts.InputSgst, e.Sgst).Cr(SystemAccounts.InputIgst, e.Igst)
                 .Cr(SystemAccounts.FreightInward, e.OtherCharges).Cr(SystemAccounts.RoundOff, e.RoundOff);
                break;
            case DocType.SalesInvoice:
                if (e.Channel == SalesChannel.Counter)
                    foreach (var pay in e.Payments) j.Dr(PaymentAccount(pay.Mode), pay.Amount, pay.Mode == PaymentMode.Credit ? p : null);
                else j.Dr(SystemAccounts.Debtors, e.NetAmount, p);
                j.Cr(SystemAccounts.Sales, e.TaxableAmount).Cr(SystemAccounts.OutputCgst, e.Cgst).Cr(SystemAccounts.OutputSgst, e.Sgst)
                 .Cr(SystemAccounts.OutputIgst, e.Igst).Cr(SystemAccounts.FreightOutward, e.OtherCharges).Cr(SystemAccounts.RoundOff, e.RoundOff);
                break;
            case DocType.SalesReturn:
                j.Dr(SystemAccounts.SalesReturn, e.TaxableAmount).Dr(SystemAccounts.OutputCgst, e.Cgst).Dr(SystemAccounts.OutputSgst, e.Sgst)
                 .Dr(SystemAccounts.OutputIgst, e.Igst).Dr(SystemAccounts.FreightOutward, e.OtherCharges).Dr(SystemAccounts.RoundOff, e.RoundOff);
                if (e.Channel == SalesChannel.Counter)
                    foreach (var pay in e.Payments) j.Cr(PaymentAccount(pay.Mode), pay.Amount, pay.Mode == PaymentMode.Credit ? p : null);
                else j.Cr(SystemAccounts.Debtors, e.NetAmount, p);
                break;
        }
        await ledger.PostAsync(e.Type.ToString(), e.Id, e.DocNo!, e.Date, e.BranchId, e.FinancialYearId, j.Lines,
            $"{e.Info.Name} {e.DocNo} - {e.PartyName}", ct);
    }

    public static string PaymentAccount(PaymentMode mode) => mode switch
    {
        PaymentMode.Cash => SystemAccounts.Cash,
        PaymentMode.Card => SystemAccounts.Card,
        PaymentMode.Upi => SystemAccounts.Upi,
        PaymentMode.Bank => SystemAccounts.Bank,
        PaymentMode.CreditVoucher => SystemAccounts.CreditVouchers,
        PaymentMode.Points => SystemAccounts.LoyaltyRedeemed,
        _ => SystemAccounts.Debtors,
    };

    private async Task CheckCreditLimitAsync(TradeDocument e, CancellationToken ct)
    {
        if (e.PartyId is null || e.Channel == SalesChannel.Counter && e.Payments.All(p => p.Mode != PaymentMode.Credit)) return;
        var limit = await db.Set<Party>().Where(x => x.Id == e.PartyId).Select(x => x.CreditLimit).FirstAsync(ct);
        if (limit <= 0) return;
        var balance = await balances.BalanceAsync(e.PartyId.Value, ct);
        if (balance + e.NetAmount > limit && !user.Has(Permissions.SalesCreditOverride))
            throw new DomainException($"Credit limit exceeded: outstanding {balance:N2} + this bill {e.NetAmount:N2} is over the limit of {limit:N2}.");
    }

    // ---------------------------------------------------------------- cancelling

    public async Task<TradeDocumentDto> CancelAsync(long id, string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LoadAsync(id, tracking: true, ct);
        if (e.Status != DocStatus.Posted) throw new DomainException("Only posted documents can be cancelled.");
        await years.ForDateAsync(e.Date, ct);

        var lineIds = e.Lines.Select(l => l.Id).ToList();
        var dependents = await db.Set<TradeLine>()
            .Where(l => l.SourceLineId != null && lineIds.Contains(l.SourceLineId.Value) && l.Document!.Status != DocStatus.Cancelled)
            .Select(l => l.Document!.DocNo ?? "a draft").Distinct().ToListAsync(ct);
        if (dependents.Count > 0)
            throw new DomainException($"Cancel or delete {string.Join(", ", dependents)} first: it was made from this document.");

        await OnCancellingAsync(e, ct);
        e.Status = DocStatus.Cancelled;
        e.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Cancelled" : reason.Trim();
        await db.SaveChangesAsync(ct);
        if (e.Info.StockSign != 0) await stock.ReverseAsync(e.Type.ToString(), e.Id, e.Date, ct);
        if (e.Type == DocType.PurchaseInvoice) await stock.ReverseAsync(StockMoveTypes.PurchaseCost, e.Id, e.Date, ct);
        if (e.Info.PostsLedger) await ledger.ReverseAsync(e.Type.ToString(), e.Id, e.Date, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Extension points used by the sales counter (credit vouchers), in TradeDocumentService.Hooks.cs.</summary>
    private partial Task OnPostedAsync(TradeDocument e, CancellationToken ct);
    private partial Task OnCancellingAsync(TradeDocument e, CancellationToken ct);

    // ---------------------------------------------------------------- building a document from a DTO

    private async Task ApplyAsync(TradeDocument e, TradeDocumentDto d, bool preview, CancellationToken ct)
    {
        var info = DocTypeInfo.Of(d.Type);
        e.Type = d.Type;
        e.Channel = d.Channel == SalesChannel.Counter && d.Type is DocType.SalesInvoice or DocType.SalesReturn
            ? SalesChannel.Counter : SalesChannel.Wholesale;
        e.Date = d.Date;

        var branch = await db.Set<Branch>().AsNoTracking().FirstAsync(b => b.Id == e.BranchId, ct);
        if (!await db.Set<Location>().AnyAsync(l => l.Id == d.LocationId && l.BranchId == e.BranchId, ct))
            throw new DomainException("Choose a location of this branch.");
        e.LocationId = d.LocationId;

        Party? party = null;
        if (d.PartyId is > 0)
        {
            party = await db.Set<Party>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == d.PartyId, ct)
                    ?? throw new DomainException("The party no longer exists.");
            if (info.IsPurchase && !party.IsSupplier) throw new DomainException($"{party.Name} is not a supplier.");
            if (info.IsSales && !party.IsCustomer) throw new DomainException($"{party.Name} is not a customer.");
            e.PartyId = party.Id;
            e.PartyName = party.Name;
            e.PartyPhone = party.Phone ?? d.PartyPhone;
            e.PartyGstin = party.Gstin;
        }
        else
        {
            if (e.Channel != SalesChannel.Counter) throw new DomainException(info.IsPurchase ? "Choose the supplier." : "Choose the customer.");
            e.PartyId = null;
            e.PartyName = string.IsNullOrWhiteSpace(d.PartyName) ? "Cash customer" : d.PartyName.Trim();
            e.PartyPhone = d.PartyPhone?.Trim();
            e.PartyGstin = null;
        }

        var home = branch.StateCode != "" ? branch.StateCode : (await company.SettingsAsync(ct)).StateCode;
        var partyState = party?.StateCode ?? "";
        e.PlaceOfSupply = info.IsPurchase ? home : (partyState != "" ? partyState : home);
        e.IsInterState = home != "" && partyState != "" && partyState != home;

        e.Reference = d.Reference;
        e.ReferenceDate = d.ReferenceDate;
        e.DueDate = d.Type is DocType.PurchaseInvoice or DocType.SalesInvoice
            ? d.DueDate ?? (party is { CreditDays: > 0 } ? d.Date.AddDays(party.CreditDays) : d.Date)
            : null;
        e.PriceIncludesTax = d.PriceIncludesTax;
        e.AgentId = info.IsSales ? d.AgentId ?? party?.AgentId : null;
        e.AgentCommissionPercent = e.AgentId is null ? 0
            : d.AgentCommissionPercent > 0 ? d.AgentCommissionPercent
            : await db.Set<Agent>().Where(a => a.Id == e.AgentId).Select(a => a.CommissionPercent).FirstOrDefaultAsync(ct);
        e.SalesmanId = d.SalesmanId;
        (e.Transport, e.VehicleNo, e.LrNo, e.Remarks) = (d.Transport, d.VehicleNo, d.LrNo, d.Remarks);
        e.BillDiscount = d.BillDiscount;
        e.OtherCharges = d.OtherCharges;
        (e.TerminalId, e.ShiftId, e.Tendered, e.ChangeGiven) = (d.TerminalId, d.ShiftId, d.Tendered, d.ChangeGiven);

        await ApplyLinesAsync(e, d, ct);

        e.Payments.Clear();
        if (e.Channel == SalesChannel.Counter)
        {
            e.Payments.AddRange((d.Payments ?? []).Where(p => p.Amount != 0)
                .Select(p => new DocPayment { Mode = p.Mode, Amount = Money.R2(p.Amount), Reference = p.Reference?.Trim() }));
            if (e.Payments.Any(p => p.Amount < 0)) throw new DomainException("Payment amounts cannot be negative.");
            await ApplyCounterAsync(e, d, preview, ct);
        }
        else (e.TerminalId, e.ShiftId, e.Tendered, e.ChangeGiven) = (null, null, 0, 0);
    }

    private async Task ApplyLinesAsync(TradeDocument e, TradeDocumentDto d, CancellationToken ct)
    {
        var variantIds = d.Lines.Select(l => l.VariantId).Distinct().ToList();
        var variants = await db.Set<ItemVariant>().Include(v => v.Item).ThenInclude(i => i!.Uom)
            .Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);

        var sourceIds = d.Lines.Where(l => l.SourceLineId is not null).Select(l => l.SourceLineId!.Value).Distinct().ToList();
        var sources = await db.Set<TradeLine>().AsNoTracking().Where(l => sourceIds.Contains(l.Id))
            .Select(l => new { l.Id, l.VariantId, l.Document!.Type, l.Document.PartyId, l.Document.Status, l.Document.BranchId })
            .ToDictionaryAsync(l => l.Id, ct);

        var allowed = DocTypeInfo.Of(d.Type).Sources;
        var settings = await company.SettingsAsync(ct);
        string Describe(ItemVariant v)
        {
            var name = v.DisplayName(v.Item!.Name);
            var details = settings.ShowItemFieldsOnBill ? settings.ItemDetails(v.Item).Select(x => $"{x.Label}: {x.Value}").ToList() : [];
            return details.Count == 0 ? name : $"{name} ({string.Join(", ", details)})";
        }
        e.Lines.Clear();
        var lineNo = 0;
        foreach (var l in d.Lines)
        {
            lineNo++;
            if (!variants.TryGetValue(l.VariantId, out var v)) throw new DomainException($"Line {lineNo}: the item no longer exists.");
            if (l.Qty <= 0) throw new DomainException($"Line {lineNo} ({v.DisplayName(v.Item!.Name)}): enter a quantity.");
            if (l.Rate < 0) throw new DomainException($"Line {lineNo}: the rate cannot be negative.");
            if (l.SourceLineId is { } sid)
            {
                if (!sources.TryGetValue(sid, out var s) || !allowed.Contains(s.Type) || s.Status != DocStatus.Posted
                    || s.VariantId != l.VariantId || s.BranchId != e.BranchId || s.PartyId != e.PartyId)
                    throw new DomainException($"Line {lineNo}: the linked source document line is not valid for this document.");
            }

            var line = new TradeLine
            {
                LineNo = lineNo, VariantId = v.Id, Variant = v,
                LotId = v.Item!.TrackLots ? l.LotId : null,
                NewLotNo = v.Item.TrackLots ? l.NewLotNo?.Trim() : null,
                Shade = v.Item.TrackLots ? l.Shade?.Trim() : null,
                Description = Describe(v), HsnCode = v.Item.HsnCode, Uom = v.Item.Uom!.Code,
                Qty = l.Qty, Rate = Money.R2(l.Rate), DiscountPercent = Math.Clamp(l.DiscountPercent, 0, 100),
                DiscountAmount = l.DiscountPercent > 0 ? 0 : l.DiscountAmount,
                SalesmanId = l.SalesmanId ?? e.SalesmanId, SourceLineId = l.SourceLineId,
            };
            e.Lines.Add(line);
        }
    }

    private async Task CalculateTotalsAsync(TradeDocument e, CancellationToken ct)
    {
        var groupIds = e.Lines.Select(l => l.Variant!.Item!.TaxGroupId).Distinct().ToList();
        var slabs = await db.Set<TaxSlab>().AsNoTracking().Where(s => groupIds.Contains(s.TaxGroupId)).ToListAsync(ct);
        var byGroup = slabs.GroupBy(s => s.TaxGroupId).ToDictionary(g => g.Key, g => (IReadOnlyCollection<TaxSlab>)g.ToList());
        var groupOf = e.Lines.GroupBy(l => l.VariantId).ToDictionary(g => g.Key, g => g.First().Variant!.Item!.TaxGroupId);
        var settings = await company.SettingsAsync(ct);
        DocumentCalculator.Calculate(e, vid => byGroup.GetValueOrDefault(groupOf[vid]) ?? [], settings.RoundOffTotals);
    }

    // ---------------------------------------------------------------- source quantities

    /// <summary>How much of each source line has been used by other (non-cancelled) documents.</summary>
    private async Task<Dictionary<long, decimal>> ConsumedAsync(IReadOnlyCollection<long> sourceLineIds, long? excludeDocId, CancellationToken ct) =>
        await db.Set<TradeLine>().Where(l => l.SourceLineId != null && sourceLineIds.Contains(l.SourceLineId.Value)
                                             && l.Document!.Status != DocStatus.Cancelled && l.TradeDocumentId != excludeDocId)
            .GroupBy(l => l.SourceLineId!.Value).Select(g => new { g.Key, Qty = g.Sum(l => l.Qty) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

    private async Task CheckSourceQuantitiesAsync(TradeDocument e, CancellationToken ct)
    {
        var linked = e.Lines.Where(l => l.SourceLineId is not null).ToList();
        if (linked.Count == 0) return;
        var ids = linked.Select(l => l.SourceLineId!.Value).Distinct().ToList();
        var ordered = await db.Set<TradeLine>().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Qty, ct);
        var used = await ConsumedAsync(ids, e.Id, ct);
        foreach (var g in linked.GroupBy(l => l.SourceLineId!.Value))
        {
            var left = ordered[g.Key] - used.GetValueOrDefault(g.Key);
            if (g.Sum(l => l.Qty) > left)
                throw new DomainException($"{g.First().Description}: only {left:0.###} is pending on the source document.");
        }
    }

    private async Task<Dictionary<long, DocType>> SourceTypesAsync(TradeDocument e, CancellationToken ct)
    {
        var ids = e.Lines.Where(l => l.SourceLineId is not null).Select(l => l.SourceLineId!.Value).ToList();
        return ids.Count == 0 ? []
            : await db.Set<TradeLine>().Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, l.Document!.Type })
                .ToDictionaryAsync(x => x.Id, x => x.Type, ct);
    }

    // ---------------------------------------------------------------- loading and mapping

    private async Task<TradeDocument> LoadAsync(long id, bool tracking, CancellationToken ct)
    {
        var q = db.Set<TradeDocument>()
            .Include(d => d.Lines.OrderBy(l => l.LineNo)).ThenInclude(l => l.Variant).ThenInclude(v => v!.Item).ThenInclude(i => i!.Uom)
            .Include(d => d.Lines).ThenInclude(l => l.Lot)
            .Include(d => d.Payments).Include(d => d.Location).Include(d => d.Party)
            .AsSplitQuery();
        if (!tracking) q = q.AsNoTracking();
        return await q.FirstOrDefaultAsync(d => d.Id == id && d.BranchId == user.BranchId, ct) ?? throw new NotFoundException("Document", id);
    }

    /// <summary>
    /// What is still owed on a posted sales invoice to a customer. Receipts aren't tied to bills, so, as in the aging
    /// report and the overdue check, they settle the customer's oldest bills first: the bill keeps whatever part of the
    /// customer's balance falls on it when the balance is laid over their bills from the newest back. Cancelled
    /// documents (an entry and its reversal) are left out.
    /// </summary>
    private async Task<decimal?> BalanceDueAsync(TradeDocument d, CancellationToken ct)
    {
        if (d.Type != DocType.SalesInvoice || d.Status != DocStatus.Posted || d.PartyId is not { } partyId) return null;
        var opening = await db.Set<Party>().Where(p => p.Id == partyId).Select(p => p.OpeningBalance).FirstAsync(ct);
        var entries = await db.Set<LedgerEntry>().AsNoTracking().Where(e => e.PartyId == partyId)
            .Select(e => new { e.Id, e.Date, e.Debit, e.Credit, e.SourceType, e.SourceId, e.IsReversal }).ToListAsync(ct);
        var reversed = entries.Where(e => e.IsReversal).Select(e => (e.SourceType, e.SourceId)).ToHashSet();
        entries = entries.Where(e => !reversed.Contains((e.SourceType, e.SourceId))).ToList();
        var left = opening + entries.Sum(e => e.Debit - e.Credit);
        foreach (var bill in entries.Where(e => e.Debit > e.Credit).OrderByDescending(e => e.Date).ThenByDescending(e => e.Id))
        {
            var take = Math.Max(0, Math.Min(left, bill.Debit - bill.Credit));
            if (bill.SourceType == nameof(DocType.SalesInvoice) && bill.SourceId == d.Id) return take;
            left -= take;
        }
        return 0;
    }

    private async Task<TradeDocumentDto> ToDtoAsync(TradeDocument d, CancellationToken ct)
    {
        Dictionary<long, decimal> consumed = [];
        var ids = d.Lines.Where(l => l.Id > 0).Select(l => l.Id).ToList();
        if (d.Status == DocStatus.Posted && ids.Count > 0) consumed = await ConsumedAsync(ids, null, ct);

        var srcIds = d.Lines.Where(l => l.SourceLineId is not null).Select(l => l.SourceLineId!.Value).Distinct().ToList();
        var srcNos = srcIds.Count == 0 ? []
            : await db.Set<TradeLine>().Where(l => srcIds.Contains(l.Id)).Select(l => new { l.Id, l.Document!.DocNo })
                .ToDictionaryAsync(x => x.Id, x => x.DocNo, ct);

        var lotIds = d.Lines.Where(l => l.LotId is not null && l.Lot is null).Select(l => l.LotId!.Value).ToList();
        var lotMap = lotIds.Count == 0 ? []
            : await db.Set<Lot>().AsNoTracking().Where(l => lotIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);

        var party = d.Party ?? (d.PartyId is { } pid ? await db.Set<Party>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid, ct) : null);
        var address = party is null ? null
            : string.Join(", ", new[] { party.Address, party.City, party.Pincode }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var location = d.Location?.Name ?? await db.Set<Location>().Where(l => l.Id == d.LocationId).Select(l => l.Name).FirstOrDefaultAsync(ct);

        var salesmanIds = d.Lines.Where(l => l.SalesmanId is not null).Select(l => l.SalesmanId!.Value)
            .Append(d.SalesmanId ?? 0).Where(x => x > 0).Distinct().ToList();
        var salesmen = salesmanIds.Count == 0 ? []
            : await db.Set<Salesman>().AsNoTracking().Where(s => salesmanIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => new { s.Code, s.Name }, ct);
        var loyalty = await LoyaltyForDtoAsync(d, ct);
        var balanceDue = await BalanceDueAsync(d, ct);
        var billedBy = d.CreatedBy is { } uid
            ? await db.Set<User>().AsNoTracking().Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;

        return new TradeDocumentDto(d.Id, d.Type, d.Channel, d.DocNo, d.Date, d.LocationId, location, d.PartyId, d.PartyName, d.PartyPhone,
            d.PartyGstin, address, d.PlaceOfSupply, d.IsInterState, d.Status, d.Reference, d.ReferenceDate, d.DueDate, d.PriceIncludesTax,
            d.AgentId, d.AgentCommissionPercent, d.SalesmanId, d.Transport, d.VehicleNo, d.LrNo, d.Remarks,
            d.GrossAmount, d.LineDiscount, d.BillDiscount, d.TaxableAmount, d.Cgst, d.Sgst, d.Igst, d.OtherCharges, d.RoundOff, d.NetAmount,
            d.TerminalId, d.ShiftId, d.Tendered, d.ChangeGiven, d.CancelReason, d.PostedAt,
            d.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var lot = l.Lot ?? (l.LotId is { } lid ? lotMap.GetValueOrDefault(lid) : null);
                return new TradeLineDto(l.Id, l.VariantId, l.Description, l.Variant?.Sku, l.HsnCode, l.Uom, l.Variant?.Item?.TrackLots ?? false,
                    l.LotId, lot?.LotNo, lot?.Barcode, l.NewLotNo, l.Shade ?? lot?.Shade, l.Qty, l.Rate, l.DiscountPercent, l.DiscountAmount,
                    l.TaxableAmount, l.TaxRate, l.Cgst, l.Sgst, l.Igst, l.LineTotal, l.SalesmanId, l.SourceLineId,
                    d.Status == DocStatus.Posted ? l.Qty - consumed.GetValueOrDefault(l.Id) : null,
                    l.SourceLineId is { } s ? srcNos.GetValueOrDefault(s) : null,
                    l.SalesmanId is { } sm ? salesmen.GetValueOrDefault(sm)?.Code : null);
            }).ToList(),
            d.Payments.Select(p => new PaymentDto(p.Mode, p.Amount, p.Reference)).ToList(), d.Version, d.EwayBillNo, d.EwayBillDate,
            string.IsNullOrWhiteSpace(billedBy) ? null : billedBy,
            d.SalesmanId is { } bsm ? salesmen.GetValueOrDefault(bsm)?.Name : null,
            loyalty?.Earned, loyalty?.Redeemed, loyalty?.Balance, balanceDue);
    }
}
