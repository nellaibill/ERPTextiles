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
public class DashboardController(DashboardService dashboard) : ApiController
{
    [HttpGet]
    public Task<Dashboard> Get(CancellationToken ct) => dashboard.GetAsync(ct);
}
