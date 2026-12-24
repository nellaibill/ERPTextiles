namespace TextileErp.Domain;

public enum DocType
{
    PurchaseOrder, GoodsReceipt, PurchaseInvoice, PurchaseReturn,
    Quotation, SalesOrder, DeliveryChallan, SalesInvoice, SalesReturn,
}

public enum SalesChannel { Wholesale, Counter }

/// <summary>How a bill is paid. Points: the customer's loyalty points (counter bills only).</summary>
public enum PaymentMode { Cash, Card, Upi, Bank, CreditVoucher, Credit, Points }

/// <summary>How each document type behaves. One table drives purchase, sales and counter documents.</summary>
public record DocTypeInfo(DocType Type, string Code, string Name, bool IsPurchase, int StockSign, bool PostsLedger, DocType[] Sources)
{
    public bool IsSales => !IsPurchase;
    public bool IsReturn => Type is DocType.PurchaseReturn or DocType.SalesReturn;

    public static readonly IReadOnlyDictionary<DocType, DocTypeInfo> All = new Dictionary<DocType, DocTypeInfo>
    {
        [DocType.PurchaseOrder] = new(DocType.PurchaseOrder, "PO", "Purchase order", true, 0, false, []),
        [DocType.GoodsReceipt] = new(DocType.GoodsReceipt, "GRN", "Goods receipt", true, +1, false, [DocType.PurchaseOrder]),
        [DocType.PurchaseInvoice] = new(DocType.PurchaseInvoice, "PI", "Purchase invoice", true, +1, true, [DocType.PurchaseOrder, DocType.GoodsReceipt]),
        [DocType.PurchaseReturn] = new(DocType.PurchaseReturn, "PR", "Purchase return (debit note)", true, -1, true, [DocType.PurchaseInvoice]),
        [DocType.Quotation] = new(DocType.Quotation, "QT", "Quotation", false, 0, false, []),
        [DocType.SalesOrder] = new(DocType.SalesOrder, "SO", "Sales order", false, 0, false, [DocType.Quotation]),
        [DocType.DeliveryChallan] = new(DocType.DeliveryChallan, "DC", "Delivery challan", false, -1, false, [DocType.SalesOrder]),
        [DocType.SalesInvoice] = new(DocType.SalesInvoice, "SI", "Sales invoice", false, -1, true, [DocType.SalesOrder, DocType.DeliveryChallan]),
        [DocType.SalesReturn] = new(DocType.SalesReturn, "SR", "Sales return (credit note)", false, +1, true, [DocType.SalesInvoice]),
    };

    public static DocTypeInfo Of(DocType t) => All[t];

    /// <summary>Counter bills and counter returns get their own number series.</summary>
    public static string NumberCode(DocType t, SalesChannel c) => (t, c) switch
    {
        (DocType.SalesInvoice, SalesChannel.Counter) => "CS",
        (DocType.SalesReturn, SalesChannel.Counter) => "CR",
        _ => Of(t).Code,
    };

    /// <summary>Sources that already moved the stock, so lines copied from them must not move it again.</summary>
    public static bool MovedStock(DocType source) => source is DocType.GoodsReceipt or DocType.DeliveryChallan;
}

/// <summary>Purchase orders, goods receipts, invoices, returns, quotations, orders, challans and counter bills.</summary>
public class TradeDocument : AuditableEntity
{
    public DocType Type { get; set; }
    public SalesChannel Channel { get; set; }
    public string? DocNo { get; set; }
    public DateOnly Date { get; set; }
    public long BranchId { get; set; }
    public long FinancialYearId { get; set; }
    public long LocationId { get; set; }
    public Location? Location { get; set; }

    public long? PartyId { get; set; }
    public Party? Party { get; set; }
    /// <summary>Snapshot at save time (or the walk-in customer's name at the counter).</summary>
    public string? PartyName { get; set; }
    public string? PartyPhone { get; set; }
    public string? PartyGstin { get; set; }
    public string PlaceOfSupply { get; set; } = "";
    public bool IsInterState { get; set; }

    public DocStatus Status { get; set; }
    /// <summary>Supplier's bill number, customer's PO number, etc.</summary>
    public string? Reference { get; set; }
    public DateOnly? ReferenceDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public bool PriceIncludesTax { get; set; }
    public long? AgentId { get; set; }
    public decimal AgentCommissionPercent { get; set; }
    public long? SalesmanId { get; set; }
    public string? Transport { get; set; }
    public string? VehicleNo { get; set; }
    public string? LrNo { get; set; }
    /// <summary>Transporter's GSTIN or TRANSIN, for the e-way bill.</summary>
    public string? TransporterId { get; set; }
    public int? TransportDistanceKm { get; set; }
    /// <summary>12-digit e-way bill number from the government portal, printed on the invoice.</summary>
    public string? EwayBillNo { get; set; }
    public DateOnly? EwayBillDate { get; set; }
    public string? Remarks { get; set; }

    public decimal GrossAmount { get; set; }
    public decimal LineDiscount { get; set; }
    public decimal BillDiscount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal OtherCharges { get; set; }
    public decimal RoundOff { get; set; }
    public decimal NetAmount { get; set; }

    // Sales counter
    public long? TerminalId { get; set; }
    public long? ShiftId { get; set; }
    public decimal Tendered { get; set; }
    public decimal ChangeGiven { get; set; }

    public DateTime? PostedAt { get; set; }
    public string? CancelReason { get; set; }

    public List<TradeLine> Lines { get; set; } = [];
    public List<DocPayment> Payments { get; set; } = [];

    public DocTypeInfo Info => DocTypeInfo.Of(Type);
    public decimal TaxAmount => Cgst + Sgst + Igst;

    /// <summary>
    /// Bills to customers (sales invoices, counter or wholesale, and credit notes) may not carry a line worth ₹0:
    /// it is almost always a missing price. Purchases may (free goods from a supplier come in at no cost).
    /// </summary>
    public bool RefusesZeroValueLines => Type is DocType.SalesInvoice or DocType.SalesReturn;

    /// <summary>Lines worth nothing after their own discount. Call after <see cref="DocumentCalculator.Calculate"/>.</summary>
    public List<TradeLine> ZeroValueLines() =>
        Lines.Where(l => Money.R2(l.Qty * l.Rate) - l.DiscountAmount <= 0).OrderBy(l => l.LineNo).ToList();
}

public class TradeLine : Entity
{
    public long TradeDocumentId { get; set; }
    public TradeDocument? Document { get; set; }
    public int LineNo { get; set; }
    public long VariantId { get; set; }
    public ItemVariant? Variant { get; set; }
    public long? LotId { get; set; }
    public Lot? Lot { get; set; }
    /// <summary>Inward documents: lot / roll number to create for lot-tracked items.</summary>
    public string? NewLotNo { get; set; }
    public string? Shade { get; set; }

    public string Description { get; set; } = "";
    public string HsnCode { get; set; } = "";
    public string Uom { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal Rate { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal BillDiscountShare { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>Landed cost per unit excluding GST (purchases).</summary>
    public decimal CostRate { get; set; }
    public long? SalesmanId { get; set; }
    /// <summary>The order / challan / invoice line this line was copied from.</summary>
    public long? SourceLineId { get; set; }
}

/// <summary>A WhatsApp message sent to a party (payment reminder, bill), so the next person sees it was done.</summary>
public class ReminderLog : AuditableEntity
{
    public string Kind { get; set; } = "";
    public long PartyId { get; set; }
    public long? DocumentId { get; set; }
    public decimal Amount { get; set; }
}

public class DocPayment : Entity
{
    public long TradeDocumentId { get; set; }
    public PaymentMode Mode { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Card last digits, UPI reference, or the credit voucher code redeemed.</summary>
    public string? Reference { get; set; }
}

/// <summary>Tax and totals for a document. The server always recalculates; the client only previews.</summary>
public static class DocumentCalculator
{
    public static void Calculate(TradeDocument d, Func<long, IReadOnlyCollection<TaxSlab>> slabsFor, bool roundOff)
    {
        var afterLineDiscount = new decimal[d.Lines.Count];
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            l.Qty = Money.R3(l.Qty);
            var gross = Money.R2(l.Qty * l.Rate);
            l.DiscountAmount = l.DiscountPercent > 0 ? Money.R2(gross * l.DiscountPercent / 100) : Money.R2(l.DiscountAmount);
            l.DiscountAmount = Math.Clamp(l.DiscountAmount, 0, Math.Max(gross, 0));
            afterLineDiscount[i] = gross - l.DiscountAmount;
        }

        // The bill discount is shared across lines in proportion to value, so each line's GST is on its real price.
        var sum = afterLineDiscount.Sum();
        d.BillDiscount = Math.Clamp(Money.R2(d.BillDiscount), 0, Math.Max(sum, 0));
        var remaining = d.BillDiscount;
        var lastIndex = Array.FindLastIndex(afterLineDiscount, v => v > 0);
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var share = sum <= 0 ? 0 : i == lastIndex ? remaining : Money.R2(d.BillDiscount * afterLineDiscount[i] / sum);
            share = Math.Min(share, afterLineDiscount[i]);
            d.Lines[i].BillDiscountShare = share;
            remaining -= share;
        }

        foreach (var (l, i) in d.Lines.Select((l, i) => (l, i)))
        {
            var net = afterLineDiscount[i] - l.BillDiscountShare;
            var unit = l.Qty > 0 ? net / l.Qty : 0;
            l.TaxRate = TaxRules.Rate(slabsFor(l.VariantId), d.Date, unit, d.PriceIncludesTax);
            var exact = d.PriceIncludesTax ? net * 100 / (100 + l.TaxRate) : net;
            if (d.IsInterState)
            {
                l.Igst = Money.R2(exact * l.TaxRate / 100);
                (l.Cgst, l.Sgst) = (0, 0);
            }
            else
            {
                // CGST and SGST are each half the rate on the same value, so they are always equal.
                l.Cgst = l.Sgst = Money.R2(exact * l.TaxRate / 200);
                l.Igst = 0;
            }
            // With tax-inclusive prices the taxable value absorbs the rounding so the line still totals the shelf price.
            l.TaxableAmount = d.PriceIncludesTax ? net - l.Cgst - l.Sgst - l.Igst : net;
            l.LineTotal = l.TaxableAmount + l.Cgst + l.Sgst + l.Igst;
        }

        d.GrossAmount = d.Lines.Sum(l => Money.R2(l.Qty * l.Rate));
        d.LineDiscount = d.Lines.Sum(l => l.DiscountAmount);
        d.TaxableAmount = d.Lines.Sum(l => l.TaxableAmount);
        d.Cgst = d.Lines.Sum(l => l.Cgst);
        d.Sgst = d.Lines.Sum(l => l.Sgst);
        d.Igst = d.Lines.Sum(l => l.Igst);
        d.OtherCharges = Money.R2(d.OtherCharges);

        var total = d.TaxableAmount + d.Cgst + d.Sgst + d.Igst + d.OtherCharges;
        var net2 = roundOff ? Math.Round(total, 0, MidpointRounding.AwayFromZero) : total;
        d.RoundOff = net2 - total;
        d.NetAmount = net2;

        // Landed cost per unit: taxable value plus a value-based share of freight and other charges.
        if (d.Info.IsPurchase)
        {
            foreach (var l in d.Lines)
            {
                var charges = d.TaxableAmount > 0 ? d.OtherCharges * l.TaxableAmount / d.TaxableAmount : 0;
                l.CostRate = l.Qty > 0 ? Math.Round((l.TaxableAmount + charges) / l.Qty, 4) : 0;
            }
        }
    }
}
