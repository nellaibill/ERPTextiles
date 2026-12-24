using System.Globalization;
using ClosedXML.Excel;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Inventory;
using TextileErp.Application.Masters;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public enum ImportKind { Items, Parties, OpeningStock }

public record ImportError(int Row, string Message);
public record ImportResult(bool Committed, int Rows, int Created, int Updated, List<ImportError> Errors, List<string> Notes);

/// <summary>
/// Loads items, parties and opening stock from Excel. Every row goes through the same service and validation as the screens.
/// A preview runs the whole import inside a transaction and rolls it back, so the result shows exactly what would happen.
/// Nothing is saved unless every row is valid.
/// </summary>
public class ImportService(IAppDbContext db, ICurrentUser user, ItemService items, PartyService parties, CategoryService categories,
    BrandService brands, StockJournalService journals)
{
    private static readonly Dictionary<ImportKind, (string Sheet, string[] Columns, string[] Example)> Templates = new()
    {
        [ImportKind.Items] = ("Items",
            ["Item code", "Item name*", "Category*", "Brand", "Material", "HSN*", "Unit*", "GST group*", "Kind (Piece/Fabric)", "Track rolls (Y/N)",
             "Reorder level", "Size", "Colour", "SKU", "Barcode", "MRP", "Sale price*", "Wholesale price", "Purchase price",
             "Extra detail 1", "Extra detail 2", "Extra detail 3"],
            ["", "Cotton Saree", "Sarees", "Handloom", "Cotton", "5208", "PCS", "GST 5% (fabrics)", "Piece", "N", "5", "", "Red", "", "", "1500", "1450", "1200", "900",
             "", "", ""]),
        [ImportKind.Parties] = ("Parties",
            ["Code", "Name*", "Type* (Customer/Supplier/Both)", "GSTIN", "PAN", "State code", "Address", "City", "Pincode", "Phone", "Email",
             "Contact person", "Credit limit", "Credit days", "Opening balance", "Dr/Cr"],
            ["", "Sri Murugan Textiles", "Customer", "33ABCDE1234F1Z7", "", "33", "12 Main Road", "Madurai", "625001", "9876543210", "", "Mr. Kumar",
             "100000", "30", "25000", "Dr"]),
        [ImportKind.OpeningStock] = ("Opening stock",
            ["Location code*", "SKU or barcode*", "Qty*", "Cost rate", "Roll / lot no", "Shade"],
            ["SHOWROOM", "SAR001-RED", "12", "900", "", ""]),
    };

    public byte[] Template(ImportKind kind)
    {
        var (sheet, cols, example) = Templates[kind];
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheet);
        for (var i = 0; i < cols.Length; i++)
        {
            ws.Cell(1, i + 1).Value = cols[i];
            ws.Cell(1, i + 1).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EDE9FE"));
            ws.Cell(2, i + 1).Value = example[i];
            ws.Cell(2, i + 1).Style.Font.SetFontColor(XLColor.Gray);
        }
        ws.Cell(4, 1).Value = "Row 2 is an example: replace or delete it. Columns marked * are required. Keep the header row as it is.";
        ws.Cell(4, 1).Style.Font.SetItalic();
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
        AddLists(wb, kind);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>A second sheet with the values the lookups accept.</summary>
    private void AddLists(XLWorkbook wb, ImportKind kind)
    {
        var ws = wb.Worksheets.Add("Valid values");
        void Column(int col, string title, IEnumerable<string> values)
        {
            ws.Cell(1, col).Value = title;
            ws.Cell(1, col).Style.Font.SetBold();
            var r = 2;
            foreach (var v in values) ws.Cell(r++, col).Value = v;
        }
        switch (kind)
        {
            case ImportKind.Items:
                Column(1, "Categories (new ones are created)", db.Set<Category>().OrderBy(c => c.Name).Select(c => c.Name).ToList());
                Column(2, "Units", db.Set<Uom>().OrderBy(u => u.Code).Select(u => u.Code + " - " + u.Name).ToList());
                Column(3, "GST groups", db.Set<TaxGroup>().Where(t => t.IsActive).OrderBy(t => t.Name).Select(t => t.Name).ToList());
                Column(4, "Brands (new ones are created)", db.Set<Brand>().OrderBy(b => b.Name).Select(b => b.Name).ToList());
                break;
            case ImportKind.Parties:
                Column(1, "State codes", Gst.States.Select(s => $"{s.Key} - {s.Value}"));
                break;
            case ImportKind.OpeningStock:
                Column(1, "Locations", db.Set<Location>().Where(l => l.BranchId == user.BranchId).OrderBy(l => l.Code).Select(l => l.Code + " - " + l.Name).ToList());
                break;
        }
        ws.Columns().AdjustToContents();
    }

    public async Task<ImportResult> ImportAsync(ImportKind kind, Stream file, bool commit, DateOnly? date, CancellationToken ct)
    {
        user.Require(kind == ImportKind.OpeningStock ? Permissions.InventoryEdit : Permissions.MastersEdit);
        List<Dictionary<string, string>> rows;
        try { rows = Read(file, Templates[kind].Columns); }
        catch (Exception e) when (e is not DomainException) { throw new DomainException("This is not an Excel (.xlsx) file the app can read."); }
        if (rows.Count == 0) throw new DomainException("The sheet has no data rows under the header.");
        if (rows.Count > 20000) throw new DomainException("Import at most 20,000 rows at a time.");

        var errors = new List<ImportError>();
        var notes = new List<string>();
        int created = 0, updated = 0;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            switch (kind)
            {
                case ImportKind.Items: (created, updated) = await ItemsAsync(rows, errors, notes, ct); break;
                case ImportKind.Parties: (created, updated) = await PartiesAsync(rows, errors, ct); break;
                case ImportKind.OpeningStock: created = await OpeningStockAsync(rows, date ?? DateOnly.FromDateTime(DateTime.Today), errors, notes, ct); break;
            }
        }
        catch (DbUpdateException e)
        {
            await tx.RollbackAsync(ct);
            throw new DomainException($"The database refused the import ({e.InnerException?.Message ?? e.Message}). Nothing was saved.");
        }

        var ok = errors.Count == 0;
        if (commit && ok) await tx.CommitAsync(ct);
        else await tx.RollbackAsync(ct);
        db.ChangeTracker.Clear();
        return new ImportResult(commit && ok, rows.Count, created, updated, errors.OrderBy(e => e.Row).ToList(), notes);
    }

    // ------------------------------------------------------------ items

    private async Task<(int, int)> ItemsAsync(List<Dictionary<string, string>> rows, List<ImportError> errors, List<string> notes, CancellationToken ct)
    {
        var cats = await db.Set<Category>().ToDictionaryAsync(c => c.Name.ToLower(), c => c.Id, ct);
        var brandIds = await db.Set<Brand>().ToDictionaryAsync(b => b.Name.ToLower(), b => b.Id, ct);
        var uoms = await db.Set<Uom>().ToListAsync(ct);
        var taxes = await db.Set<TaxGroup>().Where(t => t.IsActive).ToListAsync(ct);
        int created = 0, updated = 0;

        // One item per code (or per name when there is no code); each row is a variant.
        foreach (var g in rows.Select((r, i) => (Row: r, No: i + 2))
                     .GroupBy(x => x.Row["Item code"] is { Length: > 0 } c ? "#" + c.ToUpperInvariant() : x.Row["Item name*"].ToLowerInvariant()))
        {
            var (first, rowNo) = g.First();
            try
            {
                var name = Required(first, "Item name*");
                var catName = Required(first, "Category*");
                if (!cats.TryGetValue(catName.ToLower(), out var catId))
                {
                    catId = (await categories.CreateAsync(new CategoryDto(0, catName, null, null, true, 0), ct)).Id;
                    cats[catName.ToLower()] = catId;
                    notes.Add($"New category: {catName}");
                }
                long? brandId = null;
                if (first["Brand"] is { Length: > 0 } brandName)
                {
                    if (!brandIds.TryGetValue(brandName.ToLower(), out var b))
                    {
                        b = (await brands.CreateAsync(new BrandDto(0, brandName, true, 0), ct)).Id;
                        brandIds[brandName.ToLower()] = b;
                        notes.Add($"New brand: {brandName}");
                    }
                    brandId = b;
                }
                // Collect every lookup problem on the row, so one round of corrections is enough.
                var problems = new List<string>();
                var unit = first["Unit*"];
                var uom = uoms.FirstOrDefault(u => u.Code.Equals(unit, StringComparison.OrdinalIgnoreCase) || u.Name.Equals(unit, StringComparison.OrdinalIgnoreCase));
                if (uom is null) problems.Add(unit == "" ? "Unit is required." : $"Unknown unit '{unit}'.");
                var taxName = first["GST group*"];
                var tax = taxes.FirstOrDefault(t => t.Name.Equals(taxName, StringComparison.OrdinalIgnoreCase));
                if (tax is null) problems.Add(taxName == "" ? "GST group is required." : $"Unknown GST group '{taxName}'.");
                var kind = ItemKind.Piece;
                if (first["Kind (Piece/Fabric)"] is { Length: > 0 } k && !Enum.TryParse(k, true, out kind)) problems.Add("Kind must be Piece or Fabric.");
                if (!System.Text.RegularExpressions.Regex.IsMatch(first["HSN*"], "^[0-9]{4,8}$")) problems.Add("HSN must be 4 to 8 digits.");
                foreach (var (r, no) in g)
                    foreach (var col in new[] { "MRP", "Sale price*", "Wholesale price", "Purchase price" })
                        try { Num(r, col, no, required: col.EndsWith('*')); }
                        catch (DomainException e) { problems.Add(g.Count() > 1 ? $"Row {no}: {e.Message}" : e.Message); }
                if (problems.Count > 0) throw new DomainException(string.Join(" ", problems.Distinct()) + " See the Valid values sheet.");

                var code = first["Item code"] is { Length: > 0 } c ? c.Trim().ToUpperInvariant() : null;
                // Match an existing item by code, or by its exact name when the sheet gives no code.
                var existing = code is not null ? await items.FindByCodeAsync(code, ct) : await items.FindByNameAsync(name, ct);
                var variants = new List<VariantDto>();
                foreach (var (r, no) in g)
                {
                    var sku = r["SKU"] is { Length: > 0 } s ? s.Trim().ToUpperInvariant() : null;
                    var old = existing?.Variants.FirstOrDefault(v => (sku != null && v.Sku == sku)
                                                                     || (sku == null && v.Size == Opt(r["Size"]) && v.Color == Opt(r["Colour"])));
                    variants.Add(new VariantDto(old?.Id ?? 0, sku ?? old?.Sku, Opt(r["Barcode"]) ?? old?.Barcode, Opt(r["Size"]), Opt(r["Colour"]),
                        Num(r, "MRP", no), Num(r, "Sale price*", no, required: true), Num(r, "Wholesale price", no), Num(r, "Purchase price", no), true));
                }
                if (existing is not null)
                    variants.AddRange(existing.Variants.Where(v => variants.All(n => n.Id != v.Id)));

                var dto = new ItemDto(existing?.Id ?? 0, code, name, existing?.Description, catId, null, brandId, null, Opt(first["Material"]),
                    first["HSN*"], uom!.Id, null, tax!.Id, null, kind, Flag(first["Track rolls (Y/N)"]) || kind == ItemKind.Fabric,
                    Num(first, "Reorder level", rowNo), true, variants, existing?.Version ?? 0,
                    // Extra details (named in company settings): a blank cell keeps what the item already has.
                    Opt(first["Extra detail 1"]) ?? existing?.Field1, Opt(first["Extra detail 2"]) ?? existing?.Field2, Opt(first["Extra detail 3"]) ?? existing?.Field3);
                if (existing is null) { await items.CreateAsync(dto, ct); created++; }
                else { await items.UpdateAsync(existing.Id, dto, ct); updated++; }
            }
            catch (Exception e) when (e is DomainException or ValidationException or NotFoundException)
            {
                errors.Add(new ImportError(rowNo, $"{first["Item name*"]}: {Message(e)}"));
                db.ChangeTracker.Clear(); // drop the half-applied row; earlier rows are already in the transaction
            }
        }
        return (created, updated);
    }

    // ------------------------------------------------------------ parties

    private async Task<(int, int)> PartiesAsync(List<Dictionary<string, string>> rows, List<ImportError> errors, CancellationToken ct)
    {
        var existing = await db.Set<Party>().AsNoTracking().Select(p => new { p.Id, p.Code, p.Name, p.Gstin, p.Version }).ToListAsync(ct);
        int created = 0, updated = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var no = i + 2;
            try
            {
                var name = Required(r, "Name*");
                var type = Enum.TryParse<PartyType>(Required(r, "Type* (Customer/Supplier/Both)"), true, out var t)
                    ? t : throw new DomainException("Type must be Customer, Supplier or Both.");
                var gstin = Opt(r["GSTIN"])?.ToUpperInvariant();
                var state = Opt(r["State code"])?.PadLeft(2, '0') ?? (gstin is { Length: >= 2 } ? gstin[..2] : null)
                            ?? throw new DomainException("Enter the state code (or a GSTIN).");
                if (!Gst.States.ContainsKey(state)) throw new DomainException($"Unknown state code '{state}'.");
                var code = Opt(r["Code"])?.ToUpperInvariant();
                var match = existing.FirstOrDefault(p => (code != null && p.Code == code) || (gstin != null && p.Gstin == gstin)
                                                         || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                var opening = Num(r, "Opening balance", no);
                if (opening != 0 && Opt(r["Dr/Cr"]) is { } side)
                    opening = side.Equals("Cr", StringComparison.OrdinalIgnoreCase) ? -Math.Abs(opening)
                        : side.Equals("Dr", StringComparison.OrdinalIgnoreCase) ? Math.Abs(opening) : throw new DomainException("Dr/Cr must be Dr or Cr.");

                var dto = new PartyDto(match?.Id ?? 0, code ?? match?.Code, name, type, gstin, Opt(r["PAN"])?.ToUpperInvariant(), state,
                    Opt(r["Address"]), Opt(r["City"]), Opt(r["Pincode"]), Opt(r["Phone"]), Opt(r["Email"]), Opt(r["Contact person"]),
                    Num(r, "Credit limit", no), (int)Num(r, "Credit days", no), null, null, null, opening, true, match?.Version ?? 0);
                if (match is null)
                {
                    var p = await parties.CreateAsync(dto, ct);
                    existing.Add(new { p.Id, Code = p.Code ?? "", p.Name, p.Gstin, p.Version });
                    created++;
                }
                else
                {
                    await parties.UpdateAsync(match.Id, dto, ct);
                    updated++;
                }
            }
            catch (Exception e) when (e is DomainException or ValidationException or NotFoundException)
            {
                errors.Add(new ImportError(no, $"{r["Name*"]}: {Message(e)}"));
                db.ChangeTracker.Clear();
            }
        }
        return (created, updated);
    }

    // ------------------------------------------------------------ opening stock

    private async Task<int> OpeningStockAsync(List<Dictionary<string, string>> rows, DateOnly date, List<ImportError> errors, List<string> notes, CancellationToken ct)
    {
        var locations = await db.Set<Location>().Where(l => l.BranchId == user.BranchId).ToDictionaryAsync(l => l.Code.ToUpper(), ct);
        var lines = new Dictionary<long, List<StockJournalLineDto>>();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var no = i + 2;
            try
            {
                var loc = Required(r, "Location code*").ToUpperInvariant();
                if (!locations.TryGetValue(loc, out var location)) throw new DomainException($"Unknown location '{loc}'.");
                var key = Required(r, "SKU or barcode*").Trim();
                var v = await db.Set<ItemVariant>().AsNoTracking().Include(x => x.Item)
                            .FirstOrDefaultAsync(x => x.Sku == key.ToUpper() || x.Barcode == key, ct)
                        ?? throw new DomainException($"No item with SKU or barcode '{key}'.");
                var qty = Num(r, "Qty*", no, required: true);
                if (qty <= 0) throw new DomainException("Qty must be more than zero.");
                var rate = r["Cost rate"] is { Length: > 0 } ? Num(r, "Cost rate", no) : v.PurchasePrice;
                var lot = Opt(r["Roll / lot no"]);
                if (v.Item!.TrackLots && lot is null) notes.Add($"Row {no}: {v.Sku} is tracked by roll; a roll number will be generated.");
                (lines.TryGetValue(location.Id, out var list) ? list : lines[location.Id] = []).Add(
                    new StockJournalLineDto(0, v.Id, null, null, null, v.Item.TrackLots, null, null, null, qty, null, rate, "Opening stock import",
                        v.Item.TrackLots ? lot : null, v.Item.TrackLots ? Opt(r["Shade"]) : null));
            }
            catch (Exception e) when (e is DomainException or ValidationException)
            {
                errors.Add(new ImportError(no, Message(e)));
            }
        }
        if (errors.Count > 0) return 0;

        var count = 0;
        foreach (var (locationId, list) in lines)
        {
            await journals.SaveAsync(new StockJournalDto(0, StockJournalKind.Opening, null, date, locationId, null, null, null, DocStatus.Draft,
                "Imported from Excel", list, 0), ct);
            notes.Add($"Draft opening stock journal for {locations.Values.First(l => l.Id == locationId).Name}: {list.Count} lines. Review and post it under Inventory → Opening stock.");
            count += list.Count;
        }
        return count;
    }

    // ------------------------------------------------------------ helpers

    private static List<Dictionary<string, string>> Read(Stream file, string[] columns)
    {
        using var wb = new XLWorkbook(file);
        var ws = wb.Worksheets.First();
        var header = ws.Row(1).CellsUsed().ToDictionary(c => c.GetString().Trim(), c => c.Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);
        var missing = columns.Where(c => c.EndsWith('*') && !header.ContainsKey(c)).ToList();
        if (missing.Count > 0) throw new DomainException($"Missing columns: {string.Join(", ", missing)}. Start from the template.");
        var rows = new List<Dictionary<string, string>>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
        {
            var row = columns.ToDictionary(c => c, c => header.TryGetValue(c, out var col) ? ws.Cell(r, col).GetFormattedString().Trim() : "");
            if (row.Values.All(string.IsNullOrEmpty)) continue;
            if (row.Values.First(v => v != "").StartsWith("Row 2 is an example")) continue;
            rows.Add(row);
        }
        return rows;
    }

    private static string Required(Dictionary<string, string> r, string col) =>
        r[col] is { Length: > 0 } v ? v : throw new DomainException($"{col.TrimEnd('*')} is required.");

    private static string? Opt(string v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static bool Flag(string v) => v.Trim().ToUpperInvariant() is "Y" or "YES" or "TRUE" or "1";

    private static decimal Num(Dictionary<string, string> r, string col, int row, bool required = false)
    {
        var s = r[col].Replace(",", "").Replace("₹", "").Trim();
        if (s == "") return required ? throw new DomainException($"{col.TrimEnd('*')} is required.") : 0;
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d
            : throw new DomainException($"{col.TrimEnd('*')} '{r[col]}' is not a number.");
    }

    private static string Message(Exception e) => e is ValidationException v
        ? string.Join("; ", v.Errors.Select(x => x.ErrorMessage).Distinct())
        : e.Message;
}
