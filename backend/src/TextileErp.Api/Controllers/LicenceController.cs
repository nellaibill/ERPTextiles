using AllBiz.Licensing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

public record InstallLicenceRequest(string Text);

/// <summary>Settings → Licence: what this installation may use, and adding a licence file.</summary>
[Route("api/v1/licence")]
public class LicenceController(LicenceService licence, IAppDbContext db, ICurrentUser user) : ApiController
{
    /// <summary>Any signed-in user: the screens hide what the plan doesn't include and show the warning banner.</summary>
    [HttpGet]
    public async Task<LicenceSummary> Get(CancellationToken ct) => await SummaryAsync(ct);

    [HttpPost]
    public async Task<ActionResult<LicenceSummary>> Install(InstallLicenceRequest req, CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        try { licence.Install(req.Text ?? ""); }
        catch (LicenceFileException e) { throw new DomainException(e.Message); }
        return await SummaryAsync(ct);
    }

    private async Task<LicenceSummary> SummaryAsync(CancellationToken ct) =>
        LicenceSummary.From(licence,
            loginsUsed: await db.Set<User>().CountAsync(u => u.IsActive, ct),
            branchesUsed: await db.Set<Branch>().CountAsync(b => b.IsActive, ct));
}
