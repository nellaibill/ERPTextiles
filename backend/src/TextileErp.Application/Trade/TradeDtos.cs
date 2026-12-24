using TextileErp.Application.Common;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

public record TradeLineDto(
    long Id, long VariantId, string? Description, string? Sku, string? HsnCode, string? Uom, bool TrackLots,
    long? LotId, string? LotNo, string? LotBarcode, string? NewLotNo, string? Shade,
    decimal Qty, decimal Rate, decimal DiscountPercent, decimal DiscountAmount,
    decimal TaxableAmount, decimal TaxRate, decimal Cgst, decimal Sgst, decimal Igst, decimal LineTotal,
    long? SalesmanId, long? SourceLineId, decimal? PendingQty, string? SourceDocNo, string? SalesmanCode = null);

public record PaymentDto(PaymentMode Mode, decimal Amount, string? Reference);

public record TradeDocumentDto(
    long Id, DocType Type, SalesChannel Channel, string? DocNo, DateOnly Date, long LocationId, string? LocationName,
    long? PartyId, string? PartyName, string? PartyPhone, string? PartyGstin, string? PartyAddress,
    string? PlaceOfSupply, bool IsInterState, DocStatus Status,
    string? Reference, DateOnly? ReferenceDate, DateOnly? DueDate, bool PriceIncludesTax,
    long? AgentId, decimal AgentCommissionPercent, long? SalesmanId,
    string? Transport, string? VehicleNo, string? LrNo, string? Remarks,
    decimal GrossAmount, decimal LineDiscount, decimal BillDiscount, decimal TaxableAmount,
    decimal Cgst, decimal Sgst, decimal Igst, decimal OtherCharges, decimal RoundOff, decimal NetAmount,
    long? TerminalId, long? ShiftId, decimal Tendered, decimal ChangeGiven, string? CancelReason, DateTime? PostedAt,
    List<TradeLineDto> Lines, List<PaymentDto> Payments, uint Version,
    string? EwayBillNo = null, DateOnly? EwayBillDate = null,
    // For the printed bill: who made it, and the bill's salesman.
    string? BilledBy = null, string? SalesmanName = null,
    // Counter bills: loyalty points earned and used on this bill, and the customer's balance now.
    int? LoyaltyEarned = null, int? LoyaltyRedeemed = null, int? LoyaltyBalance = null,
    // Posted sales invoice to a customer: what is still owed on it today (payments settle the oldest bills first).
    decimal? BalanceDue = null) : IVersioned;

public record TradeListRow(long Id, DocType Type, SalesChannel Channel, string? DocNo, DateOnly Date, string? PartyName,
    string? Reference, decimal TaxableAmount, decimal NetAmount, DocStatus Status, int Lines, DateOnly? DueDate);

public record TradeListQuery(DocType Type, SalesChannel? Channel = null, int Page = 1, int PageSize = 25, string? Search = null,
    DocStatus? Status = null, long? PartyId = null, DateOnly? From = null, DateOnly? To = null);

public record CancelRequest(string? Reason);
