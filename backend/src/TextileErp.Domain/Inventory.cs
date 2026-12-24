namespace TextileErp.Domain;

public enum DocStatus { Draft, Posted, Cancelled }

/// <summary>A fabric roll ("than") or batch of a variant, with its own barcode, lot number and shade.</summary>
public class Lot : AuditableEntity
{
    public long VariantId { get; set; }
    public ItemVariant? Variant { get; set; }
    public string LotNo { get; set; } = "";
    public string? Shade { get; set; }
    public string Barcode { get; set; } = "";
    public decimal InitialQty { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public string? SourceDocNo { get; set; }
}

/// <summary>
/// The stock ledger. Append-only: every change to stock is a row here, written in the same transaction as the
/// document that caused it. Cancelling a document adds reversing rows instead of deleting.
/// </summary>
public class StockMovement : Entity
{
    public DateOnly Date { get; set; }
    public long BranchId { get; set; }
    public long LocationId { get; set; }
    public long VariantId { get; set; }
    public long? LotId { get; set; }
    public decimal QtyIn { get; set; }
    public decimal QtyOut { get; set; }
    /// <summary>Cost per unit (landed cost for purchases).</summary>
    public decimal Rate { get; set; }
    public string DocType { get; set; } = "";
    public long DocId { get; set; }
    public string DocNo { get; set; } = "";
    public long? DocLineId { get; set; }
    public bool IsReversal { get; set; }
    /// <summary>
    /// This move changed the item's average cost: goods in from a supplier or as opening stock, or back to a supplier.
    /// Cancelling the document undoes that change the same way.
    /// </summary>
    public bool SetsCost { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Current stock per location, variant and lot. Kept in step with the ledger by the posting engine.</summary>
public class StockBalance : Entity
{
    public long LocationId { get; set; }
    public long VariantId { get; set; }
    public long? LotId { get; set; }
    public decimal Quantity { get; set; }
}

public enum StockJournalKind { Opening, Adjustment, Transfer, StockCount }

/// <summary>Opening stock, adjustments, transfers between locations and physical stock counts.</summary>
public class StockJournal : AuditableEntity
{
    public StockJournalKind Kind { get; set; }
    public string? DocNo { get; set; }
    public DateOnly Date { get; set; }
    public long BranchId { get; set; }
    public long FinancialYearId { get; set; }
    public long LocationId { get; set; }
    public Location? Location { get; set; }
    public long? ToLocationId { get; set; }
    public Location? ToLocation { get; set; }
    public DocStatus Status { get; set; }
    public string? Remarks { get; set; }
    public DateTime? PostedAt { get; set; }
    public List<StockJournalLine> Lines { get; set; } = [];

    public static string CodeFor(StockJournalKind k) => k switch
    {
        StockJournalKind.Opening => "OPN",
        StockJournalKind.Adjustment => "ADJ",
        StockJournalKind.Transfer => "TRF",
        _ => "CNT",
    };
}

public class StockJournalLine : Entity
{
    public long StockJournalId { get; set; }
    public int LineNo { get; set; }
    public long VariantId { get; set; }
    public ItemVariant? Variant { get; set; }
    public long? LotId { get; set; }
    public Lot? Lot { get; set; }
    /// <summary>Opening/transfer: quantity. Adjustment: signed change. Stock count: counted quantity.</summary>
    public decimal Qty { get; set; }
    /// <summary>Stock count only: the system quantity at the time of posting.</summary>
    public decimal? SystemQty { get; set; }
    public decimal Rate { get; set; }
    public string? Reason { get; set; }
    /// <summary>Opening stock of lot-tracked items: the roll / lot to create.</summary>
    public string? NewLotNo { get; set; }
    public string? Shade { get; set; }
}
