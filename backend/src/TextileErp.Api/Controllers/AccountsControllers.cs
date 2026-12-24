using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Accounts;
using TextileErp.Application.Common;
using TextileErp.Application.Reports;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

[Route("api/v1/accounts/ledgers")]
public class LedgerAccountsController(LedgerAccountService service, ICurrentUser user) : CrudController<LedgerAccountDto>(service, user)
{
    protected override string ViewPermission => Permissions.MastersView;
    protected override string EditPermission => Permissions.AccountsEdit;

    [HttpGet("groups")]
    public IEnumerable<object> Groups() => AccountGroups.All.Select(g => new { group = g.Group, type = g.Type });
}

[Route("api/v1/accounts")]
public class AccountsController(VoucherService vouchers, TallyExportService tally, ICurrentUser user) : ApiController
{
    [HttpGet("vouchers")]
    public Task<PagedResult<VoucherRow>> List([FromQuery] VoucherType? type, [FromQuery] PageQuery q, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] long? partyId, CancellationToken ct)
    {
        user.Require(Permissions.AccountsView);
        return vouchers.ListAsync(type, q, from, to, partyId, ct);
    }

    [HttpGet("vouchers/{id:long}")]
    public Task<VoucherDto> Get(long id, CancellationToken ct)
    {
        user.Require(Permissions.AccountsView);
        return vouchers.GetAsync(id, ct);
    }

    /// <summary>Creates and posts a voucher.</summary>
    [HttpPost("vouchers")]
    public Task<VoucherDto> Create(VoucherDto dto, CancellationToken ct)
    {
        user.Require(Permissions.AccountsPost);
        return vouchers.CreateAsync(dto, ct);
    }

    [HttpPost("vouchers/{id:long}/cancel")]
    public Task<VoucherDto> Cancel(long id, Application.Trade.CancelRequest req, CancellationToken ct)
    {
        user.Require(Permissions.AccountsPost);
        return vouchers.CancelAsync(id, req.Reason, ct);
    }

    [HttpGet("tally-export")]
    public async Task<IActionResult> Tally([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct)
    {
        user.Require(Permissions.ReportsFinancial);
        var (bytes, name) = await tally.ExportAsync(from, to, ct);
        return File(bytes, "application/xml", name);
    }
}

/// <summary>Bank reconciliation, the fixed asset register and the year-end depreciation journal.</summary>
[Route("api/v1/accounts")]
public class BooksController(BankReconciliationService bank, FixedAssetService assets, ICurrentUser user) : ApiController
{
    [HttpGet("bank-reco")]
    public Task<BankReco> BankReco([FromQuery] long accountId, [FromQuery] DateOnly? asOf, CancellationToken ct)
    {
        user.Require(Permissions.AccountsView);
        return bank.GetAsync(accountId, asOf ?? IndiaTime.Today, ct);
    }

    /// <summary>Marks entries as seen in the bank statement on a date (no date = not yet in the bank).</summary>
    [HttpPost("bank-reco")]
    public async Task<object> Clear(ClearEntriesRequest req, CancellationToken ct)
    {
        user.Require(Permissions.AccountsPost);
        return new { updated = await bank.ClearAsync(req, ct) };
    }

    [HttpGet("fixed-assets")]
    public Task<AssetRegister> Register([FromQuery] DateOnly? inYear, CancellationToken ct)
    {
        user.Require(Permissions.AccountsView);
        return assets.RegisterAsync(inYear ?? IndiaTime.Today, ct);
    }

    [HttpPost("fixed-assets/depreciation")]
    public Task<VoucherDto> Depreciate(PostDepreciationRequest req, CancellationToken ct)
    {
        user.Require(Permissions.AccountsPost);
        return assets.PostAsync(req, ct);
    }

    [HttpGet("tds-sections")]
    public object TdsSections() => Domain.TdsSections.All.Select(x => new { value = x.Code, label = x.Label });
}

[Route("api/v1/reports")]
public class ReportsController(ReportService reports) : ApiController
{
    [HttpGet]
    public List<ReportInfo> List() => reports.Available();

    [HttpGet("{key}")]
    public Task<ReportResult> Run(string key, CancellationToken ct) => reports.RunAsync(key, Args(), ct);

    [HttpGet("{key}/excel")]
    public async Task<IActionResult> Excel(string key, CancellationToken ct)
    {
        var (bytes, name) = await reports.ExcelAsync(key, Args(), ct);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    private ReportArgs Args() => new(Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString()));
}

[Route("api/v1/dashboard")]
public class DashboardController(DashboardService dashboard, DaySummaryService days) : ApiController
{
    [HttpGet]
    public Task<Dashboard> Get(CancellationToken ct) => dashboard.GetAsync(ct);

    /// <summary>One day's sales, GST, money and dues as WhatsApp text for the owner. Today when no date is given.</summary>
    [HttpGet("day-summary")]
    public Task<DaySummary> DaySummary([FromQuery] DateOnly? date, CancellationToken ct) => days.GetAsync(date, ct);
}
