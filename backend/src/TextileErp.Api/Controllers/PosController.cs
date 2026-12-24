using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Common;
using TextileErp.Application.Pos;
using TextileErp.Application.Trade;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

[Route("api/v1/pos/terminals")]
public class PosTerminalsController(PosTerminalService service, ICurrentUser user) : CrudController<PosTerminalDto>(service, user)
{
    protected override string ViewPermission => Permissions.PosBill;
    protected override string EditPermission => Permissions.AdminSettings;
}

[Route("api/v1/pos")]
public class PosController(PosService pos, ICurrentUser user) : ApiController
{
    private void CanUseCounter()
    {
        if (!user.Has(Permissions.PosBill) && !user.Has(Permissions.PosShift) && !user.Has(Permissions.SalesView))
            throw new ForbiddenException("You need the 'Pos.Bill' permission.");
    }

    [HttpGet("shift")]
    public async Task<ActionResult<ShiftDto?>> CurrentShift([FromQuery] long terminalId, CancellationToken ct)
    {
        CanUseCounter();
        return Ok(await pos.CurrentShiftAsync(terminalId, ct));
    }

    [HttpGet("shifts")]
    public Task<PagedResult<ShiftDto>> Shifts([FromQuery] PageQuery q, [FromQuery] long? terminalId, CancellationToken ct)
    {
        CanUseCounter();
        return pos.ShiftsAsync(q, terminalId, ct);
    }

    [HttpPost("shifts")]
    public Task<ShiftDto> Open(OpenShiftRequest r, CancellationToken ct) => pos.OpenShiftAsync(r, ct);

    [HttpGet("shifts/{id:long}/report")]
    public Task<ShiftReport> Report(long id, CancellationToken ct)
    {
        CanUseCounter();
        return pos.ReportAsync(id, ct);
    }

    [HttpPost("shifts/{id:long}/cash")]
    public Task<ShiftReport> Cash(long id, CashMovementRequest r, CancellationToken ct) => pos.AddCashMovementAsync(id, r, ct);

    [HttpPost("shifts/{id:long}/close")]
    public Task<ShiftReport> Close(long id, CloseShiftRequest r, CancellationToken ct) => pos.CloseShiftAsync(id, r, ct);

    /// <summary>Saves and posts a counter bill or return in one step.</summary>
    [HttpPost("checkout")]
    public Task<TradeDocumentDto> Checkout(TradeDocumentDto dto, CancellationToken ct) => pos.CheckoutAsync(dto, ct);

    [HttpPost("hold")]
    public Task<TradeDocumentDto> Hold(TradeDocumentDto dto, CancellationToken ct) => pos.HoldAsync(dto, ct);

    [HttpGet("held")]
    public Task<List<TradeListRow>> Held([FromQuery] long terminalId, CancellationToken ct)
    {
        CanUseCounter();
        return pos.HeldAsync(terminalId, ct);
    }

    [HttpGet("loyalty")]
    public Task<LoyaltyStatusDto> Loyalty([FromQuery] string? phone, CancellationToken ct)
    {
        CanUseCounter();
        return pos.LoyaltyAsync(phone, ct);
    }

    [HttpGet("vouchers/lookup")]
    public Task<CreditVoucherDto> Voucher([FromQuery] string code, CancellationToken ct)
    {
        CanUseCounter();
        return pos.VoucherAsync(code, ct);
    }

    [HttpGet("vouchers")]
    public Task<PagedResult<CreditVoucherDto>> Vouchers([FromQuery] PageQuery q, CancellationToken ct)
    {
        CanUseCounter();
        return pos.VouchersAsync(q, ct);
    }
}
