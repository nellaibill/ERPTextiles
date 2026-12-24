namespace TextileErp.Domain;

/// <summary>A billing counter. Each browser at a counter remembers which terminal it is.</summary>
public class PosTerminal : AuditableEntity
{
    public long BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Stock is sold from this location.</summary>
    public long LocationId { get; set; }
    public Location? Location { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum ShiftStatus { Open, Closed }

/// <summary>A cashier's session at a terminal, from opening cash to the closing count (Z report).</summary>
public class PosShift : AuditableEntity
{
    public long BranchId { get; set; }
    public long TerminalId { get; set; }
    public PosTerminal? Terminal { get; set; }
    public long UserId { get; set; }
    public string UserName { get; set; } = "";
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal OpeningCash { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public ShiftStatus Status { get; set; }
    public string? Notes { get; set; }
    public List<PosCashMovement> Movements { get; set; } = [];
}

/// <summary>Cash paid into or taken out of the drawer outside a bill (petty expenses, bank deposit, change float).</summary>
public class PosCashMovement : Entity
{
    public long PosShiftId { get; set; }
    public DateTime At { get; set; }
    /// <summary>Positive = cash in, negative = cash out.</summary>
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    public string UserName { get; set; } = "";
    /// <summary>
    /// The other side in the books (an expense, the bank, capital). Empty means cash only moved
    /// between the drawer and the safe, which the books do not see.
    /// </summary>
    public long? AccountId { get; set; }
}

public enum CreditVoucherStatus { Active, Used, Cancelled }

/// <summary>Earned on a bill; Redeemed to pay one; Refunded back on a return paid out in points; TakenBack on a return; Reversed on cancelling.</summary>
public enum LoyaltyKind { Earned, Redeemed, Refunded, TakenBack, Reversed }

/// <summary>
/// One movement of a customer's loyalty points. Counters know their customers by mobile number, so points are kept
/// by number; a customer's balance is the sum of their entries. Earned on counter bills, used as a payment mode,
/// taken back on returns and reversed when a bill is cancelled.
/// </summary>
public class LoyaltyEntry : AuditableEntity
{
    /// <summary>10-digit mobile number.</summary>
    public string Phone { get; set; } = "";
    public long? PartyId { get; set; }
    public long BranchId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Plus for points earned, minus for points used or taken back.</summary>
    public int Points { get; set; }
    public LoyaltyKind Kind { get; set; }
    public long DocumentId { get; set; }
    public string? DocNo { get; set; }
}

/// <summary>Store credit issued on a counter return, redeemable against a later bill.</summary>
public class CreditVoucher : AuditableEntity
{
    public string Code { get; set; } = "";
    public long BranchId { get; set; }
    public DateOnly IssuedOn { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public decimal Amount { get; set; }
    public decimal Balance { get; set; }
    public long? PartyId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    /// <summary>The return that issued it.</summary>
    public long SourceDocumentId { get; set; }
    public CreditVoucherStatus Status { get; set; }
}
