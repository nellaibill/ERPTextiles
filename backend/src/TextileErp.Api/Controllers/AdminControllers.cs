using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application;
using TextileErp.Application.Admin;
using TextileErp.Application.Common;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

[Route("api/v1/admin/users")]
public class UsersController(UserService s, ICurrentUser u) : CrudController<UserDto>(s, u)
{
    protected override string ViewPermission => Permissions.AdminUsers;
    protected override string EditPermission => Permissions.AdminUsers;
}

[Route("api/v1/admin/roles")]
public class RolesController(RoleService s, ICurrentUser u) : CrudController<RoleDto>(s, u)
{
    protected override string ViewPermission => Permissions.AdminRoles;
    protected override string EditPermission => Permissions.AdminRoles;

    public record PermissionItem(string Code, string Label);
    public record PermissionGroup(string Group, PermissionItem[] Items);

    [HttpGet("permissions")]
    public PermissionGroup[] Catalog() =>
        Permissions.Catalog.Select(g => new PermissionGroup(g.Group, g.Items.Select(i => new PermissionItem(i.Code, i.Label)).ToArray())).ToArray();
}

[Route("api/v1/admin")]
public class SetupController(IAppDbContext db, ICurrentUser user, FinancialYearService years, NumberSeriesService series,
    GettingStartedService gettingStarted) : ApiController
{
    /// <summary>How far a new shop has got towards its first bill (the dashboard's checklist).</summary>
    [HttpGet("getting-started")]
    public Task<GettingStartedDto> GettingStarted(CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        return gettingStarted.GetAsync(ct);
    }

    [HttpGet("financial-years")]
    public Task<List<FinancialYear>> FinancialYears(CancellationToken ct) => years.ListAsync(ct);

    [HttpPost("financial-years/{id:long}/close")]
    public async Task<IActionResult> CloseYear(long id, [FromQuery] bool closed, CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        await years.SetClosedAsync(id, closed, ct);
        return NoContent();
    }

    [HttpGet("books-lock")]
    public async Task<BooksLock> BooksLock(CancellationToken ct) => new(await years.LockedUpToAsync(ct));

    [HttpPut("books-lock")]
    public async Task<IActionResult> SetBooksLock(BooksLock dto, CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        await years.SetLockAsync(dto.LockedUpTo, ct);
        return NoContent();
    }

    [HttpGet("number-series")]
    public Task<List<NumberSeriesDto>> Series(CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        return series.ListAsync(ct);
    }

    [HttpPut("number-series/{id:long}")]
    public async Task<IActionResult> UpdateSeries(long id, NumberSeriesUpdate dto, CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        await series.UpdateAsync(id, dto, ct);
        return NoContent();
    }

    public record AuditRow(long Id, DateTime At, string? UserName, string Action, string Entity, string? EntityId, string? Changes);

    [HttpGet("audit")]
    public async Task<PagedResult<AuditRow>> Audit([FromQuery] PageQuery q, [FromQuery] string? entity, CancellationToken ct)
    {
        user.Require(Permissions.AdminAudit);
        var query = db.Set<AuditLog>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(entity)) query = query.Where(a => a.Entity == entity);
        if (!string.IsNullOrWhiteSpace(q.Search))
            query = query.Where(a => EF.Functions.ILike(a.UserName ?? "", $"%{q.Search}%") || a.EntityId == q.Search);
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var items = await query.OrderByDescending(a => a.Id).Skip((Math.Max(1, q.Page) - 1) * size).Take(size)
            .Select(a => new AuditRow(a.Id, a.At, a.UserName, a.Action, a.Entity, a.EntityId, a.Changes)).ToListAsync(ct);
        return new PagedResult<AuditRow>(items, total, q.Page, size);
    }
}

[Route("api/v1/admin/import")]
public class ImportController(Application.Setup.ImportService import, ICurrentUser user) : ApiController
{
    /// <summary>Downloads the Excel template for items, parties or opening stock.</summary>
    [HttpGet("{kind}/template")]
    public IActionResult Template(Application.Setup.ImportKind kind)
    {
        user.Require(kind == Application.Setup.ImportKind.OpeningStock ? Permissions.InventoryEdit : Permissions.MastersEdit);
        return File(import.Template(kind), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"import-{kind.ToString().ToLowerInvariant()}.xlsx");
    }

    /// <summary>Checks (commit=false) or imports (commit=true) an uploaded sheet. Nothing is saved unless every row is valid.</summary>
    [HttpPost("{kind}")]
    [RequestSizeLimit(20_000_000)]
    public async Task<Application.Setup.ImportResult> Import(Application.Setup.ImportKind kind, IFormFile file, [FromQuery] bool commit,
        [FromQuery] DateOnly? date, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        ms.Position = 0;
        return await import.ImportAsync(kind, ms, commit, date, ct);
    }
}
