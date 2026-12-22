using System.Globalization;
using ClosedXML.Excel;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Application.Reports;

public enum ColType { Text, Money, Qty, Int, Date, Percent }

public record ReportColumn(string Key, string Title, ColType Type = ColType.Text, bool Total = false);

/// <summary>
/// A parameter the report screen asks for. Types: date, from, to, party, customer, supplier, account, location,
/// category, item, agent, salesman, select, bool.
/// </summary>
public record ReportParam(string Name, string Label, string Type, bool Required = false, string? Default = null, List<ReportOption>? Options = null);
public record ReportOption(string Value, string Label);
public record ReportInfo(string Key, string Title, string Group, string Description, List<ReportParam> Params);

/// <summary>
/// A table any report returns. Row keys match column keys; "_style" (group, total, header, muted) and "_indent" (0–3) shape the
/// look, "_doc" ({type, id}) lets the screen open the source document.
/// </summary>
public record ReportResult(string Title, string? Subtitle, List<ReportColumn> Columns, List<Dictionary<string, object?>> Rows, bool ShowTotals = true);

public interface IReport
{
    string Key { get; }
    string Title { get; }
    string Group { get; }
    string Description { get; }
    string Permission { get; }
    IReadOnlyList<ReportParam> Params { get; }
    Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct);
}

/// <summary>Report parameters from the query string, with typed accessors and sensible defaults.</summary>
public class ReportArgs(IReadOnlyDictionary<string, string?> values)
{
    public string? this[string name] => values.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    public DateOnly Date(string name, DateOnly fallback) =>
        this[name] is { } s && DateOnly.TryParse(s, CultureInfo.InvariantCulture, out var d) ? d : fallback;
    public long? Id(string name) => this[name] is { } s && long.TryParse(s, out var v) && v > 0 ? v : null;
    public bool Flag(string name) => this[name] is "true" or "1" or "on";

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    /// <summary>"from" defaults to the start of the current financial year, "to" and "asOf" to today.</summary>
    public DateOnly From => Date("from", FinancialYear.For(Today).start);
    public DateOnly To => Date("to", Today);
    public DateOnly AsOf => Date("asOf", Today);

    public static string Period(DateOnly from, DateOnly to) => $"{from:dd-MM-yyyy} to {to:dd-MM-yyyy}";
}

public static class Row
{
    public static Dictionary<string, object?> Of(params (string Key, object? Value)[] cells) => cells.ToDictionary(c => c.Key, c => c.Value);
    public static Dictionary<string, object?> Styled(string style, int indent, params (string Key, object? Value)[] cells)
    {
        var r = Of(cells);
        r["_style"] = style;
        if (indent > 0) r["_indent"] = indent;
        return r;
    }
}

public static class Sql
{
    /// <summary>Runs a query and returns each row as column alias → value (date columns as DateOnly). Quote aliases to keep camelCase.</summary>
    public static Task<List<Dictionary<string, object?>>> RowsAsync(IAppDbContext db, string sql, CancellationToken ct, params object?[] args) =>
        db.QueryAsync(sql, r =>
        {
            var d = new Dictionary<string, object?>(r.FieldCount);
            for (var i = 0; i < r.FieldCount; i++)
                d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetDataTypeName(i) == "date" ? r.GetFieldValue<DateOnly>(i) : r.GetValue(i);
            return d;
        }, ct, args);

    public static decimal Dec(this Dictionary<string, object?> row, string key) => row.GetValueOrDefault(key) switch
    {
        null => 0,
        decimal d => d,
        long l => l,
        int i => i,
        double x => (decimal)x,
        var o => Convert.ToDecimal(o, CultureInfo.InvariantCulture),
    };

    /// <summary>Moves the document id/type columns into the "_doc" link the report screen understands.</summary>
    public static Dictionary<string, object?> Link(this Dictionary<string, object?> row, string typeKey = "docType", string idKey = "docId")
    {
        if (row.Remove(typeKey, out var t) & row.Remove(idKey, out var id) && t is string type && id is long docId)
            row["_doc"] = new { type, id = docId };
        return row;
    }
}

public class ReportService(IEnumerable<IReport> reports, ICurrentUser user, CompanyService company)
{
    public List<ReportInfo> Available() => reports
        .Where(r => user.Has(r.Permission))
        .OrderBy(r => r.Group).ThenBy(r => r.Title)
        .Select(r => new ReportInfo(r.Key, r.Title, r.Group, r.Description, r.Params.ToList()))
        .ToList();

    public Task<ReportResult> RunAsync(string key, ReportArgs args, CancellationToken ct)
    {
        var r = reports.FirstOrDefault(x => x.Key == key) ?? throw new NotFoundException("Report", 0);
        user.Require(r.Permission);
        return r.RunAsync(args, ct);
    }

    public async Task<(byte[] Bytes, string FileName)> ExcelAsync(string key, ReportArgs args, CancellationToken ct)
    {
        var result = await RunAsync(key, args, ct);
        var c = await company.SettingsAsync(ct);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Sheet(result.Title));
        ws.Cell(1, 1).Value = c.Name;
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);
        ws.Cell(2, 1).Value = result.Title;
        ws.Cell(2, 1).Style.Font.SetBold();
        if (result.Subtitle is not null) ws.Cell(3, 1).Value = result.Subtitle;

        const int head = 5;
        for (var i = 0; i < result.Columns.Count; i++)
        {
            var cell = ws.Cell(head, i + 1);
            cell.Value = result.Columns[i].Title;
            cell.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EDE9FE"));
            if (result.Columns[i].Type is not ColType.Text and not ColType.Date) cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        }

        var rowNo = head;
        foreach (var row in result.Rows)
        {
            rowNo++;
            var style = row.GetValueOrDefault("_style") as string;
            var indent = row.GetValueOrDefault("_indent") is int n ? n : 0;
            for (var i = 0; i < result.Columns.Count; i++)
            {
                var col = result.Columns[i];
                var cell = ws.Cell(rowNo, i + 1);
                SetValue(cell, col.Type, row.GetValueOrDefault(col.Key));
                if (i == 0 && indent > 0) cell.Style.Alignment.SetIndent(indent);
                if (style is "group" or "total" or "header") cell.Style.Font.SetBold();
                if (style == "total") cell.Style.Border.SetTopBorder(XLBorderStyleValues.Thin);
                if (style == "muted") cell.Style.Font.SetFontColor(XLColor.Gray);
            }
        }

        if (result.ShowTotals && result.Columns.Any(x => x.Total) && result.Rows.Count > 0)
        {
            rowNo++;
            ws.Cell(rowNo, 1).Value = "Total";
            for (var i = 0; i < result.Columns.Count; i++)
            {
                var col = result.Columns[i];
                if (!col.Total) continue;
                var sum = result.Rows.Where(r => r.GetValueOrDefault("_style") is null or "muted").Sum(r => ToDecimal(r.GetValueOrDefault(col.Key)));
                SetValue(ws.Cell(rowNo, i + 1), col.Type, sum);
            }
            ws.Row(rowNo).Style.Font.SetBold();
            ws.Row(rowNo).Style.Border.SetTopBorder(XLBorderStyleValues.Thin);
        }

        // Formats go on whole columns at once, and widths are measured on the first rows only: per-cell styling and
        // measuring every row made a 20,000-row register take over 10 seconds.
        for (var i = 0; i < result.Columns.Count && rowNo > head; i++)
        {
            var range = ws.Range(head + 1, i + 1, rowNo, i + 1);
            switch (result.Columns[i].Type)
            {
                case ColType.Money: range.Style.NumberFormat.Format = "#,##0.00;-#,##0.00"; break;
                case ColType.Qty: range.Style.NumberFormat.Format = "#,##0.###"; break;
                case ColType.Percent: range.Style.NumberFormat.Format = "0.00\"%\""; break;
                case ColType.Int: range.Style.NumberFormat.Format = "0"; break;
                case ColType.Date: range.Style.DateFormat.Format = "dd-mm-yyyy"; break;
            }
        }
        ws.SheetView.FreezeRows(head);
        ws.Columns().AdjustToContents(head, Math.Min(rowNo, head + 500), 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return (ms.ToArray(), $"{Sheet(result.Title)} {DateTime.Now:yyyy-MM-dd}.xlsx");
    }

    private static void SetValue(IXLCell cell, ColType type, object? v)
    {
        if (v is null) return;
        switch (type)
        {
            case ColType.Money or ColType.Qty or ColType.Int or ColType.Percent when v is not string:
                cell.Value = ToDecimal(v);
                break;
            case ColType.Date when v is DateOnly d:
                cell.Value = d.ToDateTime(TimeOnly.MinValue);
                break;
            default:
                cell.Value = Convert.ToString(v, CultureInfo.InvariantCulture);
                break;
        }
    }

    private static decimal ToDecimal(object? v) => v switch
    {
        null => 0,
        decimal d => d,
        int i => i,
        long l => l,
        double db => (decimal)db,
        _ => decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var x) ? x : 0,
    };

    private static string Sheet(string title)
    {
        var s = new string(title.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray());
        return s.Length > 31 ? s[..31] : s;
    }
}
