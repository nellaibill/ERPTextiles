using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Trade;

public enum TransportMode { Road = 1, Rail = 2, Air = 3, Ship = 4 }

/// <summary>
/// Why goods leave on a delivery challan, as the e-way bill portal's outward sub-supply types (the numbers are the
/// portal's). A sale goes on the invoice; a challan is for job work (dyeing, printing, stitching), goods sent on
/// approval or ahead of the invoice (Others, with a note), own use, line sales, exhibitions, or a buyer not yet known.
/// </summary>
public enum ChallanPurpose { JobWork = 4, OwnUse = 5, Others = 8, LineSales = 10, RecipientNotKnown = 11, Exhibition = 12 }

public record EwayTransportRequest(TransportMode Mode, int? DistanceKm, string? VehicleNo, string? TransporterName,
    string? TransporterId, string? TransportDocNo, DateOnly? TransportDocDate,
    ChallanPurpose? Purpose = null, string? PurposeNote = null);

public record RecordEwayBillRequest(string EwayBillNo, DateOnly EwayBillDate);

public record EwayBillFile(string FileName, bool BelowThreshold, object Json);

/// <summary>
/// E-way bills for wholesale invoices and delivery challans. Goods worth more than ₹50,000 need one before they move. The shop prepares a file
/// here, uploads it on the government portal (ewaybillgst.gov.in → e-Waybill → Generate Bulk) or types the same details
/// there, then records the 12-digit e-way bill number on the invoice so it prints on the bill and the LR.
/// The file follows the portal's bulk-generation JSON, one bill per file.
/// </summary>
public partial class EwayBillService(IAppDbContext db)
{
    /// <summary>Value above which an e-way bill is needed (inter-state, and intra-state in most states).</summary>
    public const decimal Threshold = 50000m;
    public const string FormatVersion = "1.0.0621";

    private async Task<TradeDocument> DocumentAsync(long id, CancellationToken ct)
    {
        var d = await db.Set<TradeDocument>().Include(x => x.Lines).Include(x => x.Party)
                    .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Document", id);
        if (d.Type is not (DocType.SalesInvoice or DocType.DeliveryChallan))
            throw new DomainException("E-way bills are made from sales invoices and delivery challans.");
        if (d.Status != DocStatus.Posted)
            throw new DomainException($"Post the {(d.Type == DocType.DeliveryChallan ? "challan" : "invoice")} first: an e-way bill needs its number.");
        return d;
    }

    /// <summary>Saves the transport details on the invoice and returns the file to upload on the e-way bill portal.</summary>
    public async Task<EwayBillFile> FileAsync(long id, EwayTransportRequest req, CancellationToken ct)
    {
        var d = await DocumentAsync(id, ct);
        var challan = d.Type == DocType.DeliveryChallan;
        var co = await db.Set<Company>().AsNoTracking().FirstAsync(ct);
        var branch = await db.Set<Branch>().AsNoTracking().FirstAsync(b => b.Id == d.BranchId, ct);

        var vehicle = Regex.Replace(req.VehicleNo ?? "", @"[\s-]", "").ToUpperInvariant();
        var transporterId = (req.TransporterId ?? "").Trim().ToUpperInvariant();
        var problems = new List<string>();
        if (req.DistanceKm is < 0 or > 4000) problems.Add("Distance must be between 0 and 4000 km (0 lets the portal work it out from the PIN codes).");
        if (req.Mode == TransportMode.Road && vehicle.Length == 0 && transporterId.Length == 0)
            problems.Add("Give the vehicle number, or the transporter's id if the transporter will add the vehicle.");
        if (vehicle.Length > 0 && !VehicleNo().IsMatch(vehicle)) problems.Add($"Vehicle number {vehicle} doesn't look right (e.g. TN39AB1234).");
        if (transporterId.Length > 0 && transporterId.Length != 15) problems.Add("Transporter id must be 15 characters (their GSTIN or TRANSIN).");
        if (req.Mode != TransportMode.Road && string.IsNullOrWhiteSpace(req.TransportDocNo))
            problems.Add("For rail, air or ship give the transport document number (RR, airway bill or bill of lading).");
        var purposeNote = (req.PurposeNote ?? "").Trim();
        if (challan && (req.Purpose is null || !Enum.IsDefined(req.Purpose.Value)))
            problems.Add("Choose why the goods are going on this challan: job work, sent on approval (others), own use and so on.");
        if (challan && req.Purpose == ChallanPurpose.Others && purposeNote.Length == 0)
            problems.Add("Say in a few words why the goods are going, e.g. \"Sale on approval\".");

        var fromGstin = branch.Gstin ?? co.Gstin;
        var fromPin = Pin(co.Pincode);
        var fromState = State(branch.StateCode) ?? State(co.StateCode);
        if (string.IsNullOrWhiteSpace(fromGstin)) problems.Add("Your GSTIN is missing (Admin → Company).");
        if (fromPin is null) problems.Add("Your 6-digit PIN code is missing (Admin → Company).");
        if (fromState is null) problems.Add("Your state is missing (Admin → Company).");

        var p = d.Party ?? throw new DomainException("The invoice has no customer.");
        var toPin = Pin(p.Pincode);
        var toState = State(d.PlaceOfSupply) ?? State(p.StateCode);
        if (toPin is null) problems.Add($"{p.Name}'s 6-digit PIN code is missing. Add it in Masters → Parties.");
        if (toState is null) problems.Add($"{p.Name}'s state is missing.");
        var hsnMissing = d.Lines.Where(l => Hsn(l.HsnCode) is null).Select(l => l.Description).Distinct().ToList();
        if (hsnMissing.Count > 0) problems.Add($"HSN code missing for: {string.Join(", ", hsnMissing)}.");
        if (problems.Count > 0) throw new DomainException(string.Join(" ", problems));

        d.VehicleNo = vehicle.Length > 0 ? vehicle : null;
        if (!string.IsNullOrWhiteSpace(req.TransporterName)) d.Transport = req.TransporterName.Trim();
        d.TransporterId = transporterId.Length > 0 ? transporterId : null;
        d.TransportDistanceKm = req.DistanceKm ?? 0;
        if (!string.IsNullOrWhiteSpace(req.TransportDocNo)) d.LrNo = req.TransportDocNo.Trim();
        await db.SaveChangesAsync(ct);

        var uqc = await db.Set<Uom>().AsNoTracking().ToDictionaryAsync(u => u.Code, u => u.GstUqc, ct);
        static string D(DateOnly x) => x.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var inter = d.IsInterState;
        var items = d.Lines.OrderBy(l => l.LineNo).Select((l, i) => new
        {
            itemNo = i + 1,
            productName = Cut(l.Description, 100),
            productDesc = Cut(string.IsNullOrWhiteSpace(l.Shade) ? l.Description : $"{l.Description} shade {l.Shade}", 100),
            hsnCode = Hsn(l.HsnCode)!.Value,
            quantity = l.Qty,
            qtyUnit = uqc.GetValueOrDefault(l.Uom) ?? "OTH",
            taxableAmount = l.TaxableAmount,
            sgstRate = inter ? 0 : l.TaxRate / 2,
            cgstRate = inter ? 0 : l.TaxRate / 2,
            igstRate = inter ? l.TaxRate : 0,
            cessRate = 0,
            cessNonAdvol = 0,
        }).ToList();
        var toGstin = string.IsNullOrWhiteSpace(d.PartyGstin) ? "URP" : d.PartyGstin.ToUpperInvariant();
        var bill = new
        {
            userGstin = fromGstin,
            supplyType = "O",
            subSupplyType = challan ? (int)req.Purpose!.Value : 1,
            subSupplyDesc = challan && req.Purpose == ChallanPurpose.Others ? Cut(purposeNote, 20) : "",
            docType = challan ? "CHL" : "INV",
            docNo = d.DocNo,
            docDate = D(d.Date),
            transactionType = 1,
            fromGstin,
            fromTrdName = Cut(co.LegalName ?? co.Name, 100),
            fromAddr1 = Cut(branch.Address ?? co.Address ?? "", 120),
            fromAddr2 = "",
            fromPlace = Cut(branch.City ?? co.City ?? "", 50),
            fromPincode = fromPin!.Value,
            actFromStateCode = fromState!.Value,
            fromStateCode = fromState!.Value,
            toGstin,
            toTrdName = Cut(d.PartyName ?? p.Name, 100),
            toAddr1 = Cut(p.Address ?? "", 120),
            toAddr2 = "",
            toPlace = Cut(p.City ?? "", 50),
            toPincode = toPin!.Value,
            actToStateCode = toState!.Value,
            toStateCode = toGstin == "URP" ? toState!.Value : State(toGstin[..2]) ?? toState!.Value,
            totalValue = d.TaxableAmount,
            cgstValue = d.Cgst,
            sgstValue = d.Sgst,
            igstValue = d.Igst,
            cessValue = 0m,
            cessNonAdvolValue = 0m,
            otherValue = d.OtherCharges + d.RoundOff,
            totInvValue = d.NetAmount,
            transMode = (int)req.Mode,
            transDistance = req.DistanceKm ?? 0,
            transporterName = d.Transport ?? "",
            transporterId = d.TransporterId ?? "",
            transDocNo = req.TransportDocNo?.Trim() ?? "",
            transDocDate = req.TransportDocDate is { } td ? D(td) : "",
            vehicleNo = d.VehicleNo ?? "",
            vehicleType = "R",
            mainHsnCode = items.OrderByDescending(x => x.taxableAmount).First().hsnCode,
            itemList = items,
        };
        return new EwayBillFile($"ewaybill-{Regex.Replace(d.DocNo ?? d.Id.ToString(), "[^A-Za-z0-9]", "-")}.json",
            d.NetAmount <= Threshold, new { version = FormatVersion, billLists = new[] { bill } });
    }

    /// <summary>Records the e-way bill number the portal gave, so it prints on the invoice.</summary>
    public async Task RecordAsync(long id, RecordEwayBillRequest req, CancellationToken ct)
    {
        var d = await DocumentAsync(id, ct);
        var no = Regex.Replace(req.EwayBillNo ?? "", @"\s", "");
        if (!Regex.IsMatch(no, @"^\d{12}$")) throw new DomainException("An e-way bill number has 12 digits.");
        var today = IndiaTime.Today;
        if (req.EwayBillDate < d.Date || req.EwayBillDate > today) throw new DomainException("The e-way bill date must be between the bill date and today.");
        if (await db.Set<TradeDocument>().AnyAsync(x => x.EwayBillNo == no && x.Id != id, ct))
            throw new DomainException("This e-way bill number is already on another invoice or challan.");
        d.EwayBillNo = no;
        d.EwayBillDate = req.EwayBillDate;
        await db.SaveChangesAsync(ct);
    }

    public async Task ClearAsync(long id, CancellationToken ct)
    {
        var d = await DocumentAsync(id, ct);
        d.EwayBillNo = null;
        d.EwayBillDate = null;
        await db.SaveChangesAsync(ct);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
    private static int? Pin(string? s) => s is not null && Regex.IsMatch(s.Trim(), @"^[1-9]\d{5}$") ? int.Parse(s.Trim()) : null;
    private static int? State(string? s) => int.TryParse(s, out var v) && v is >= 1 and <= 99 ? v : null;
    private static int? Hsn(string? s) => s is not null && Regex.IsMatch(s.Trim(), @"^\d{4,8}$") ? int.Parse(s.Trim()) : null;

    [GeneratedRegex(@"^[A-Z]{2}\d{1,2}[A-Z]{0,3}\d{1,4}$|^TMP[A-Z0-9]{4,12}$|^\d{2}BH\d{4}[A-Z]{1,2}$")]
    private static partial Regex VehicleNo();
}
