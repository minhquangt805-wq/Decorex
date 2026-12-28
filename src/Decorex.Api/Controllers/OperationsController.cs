using System.Security.Claims;
using Decorex.Api.Services;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Tags("16. Seller Operations, Reconciliation & Maintenance")]
public sealed class OperationsController : ControllerBase
{
    private readonly OperationalMaintenanceService _ops;
    private readonly IHostEnvironment _env;

    public OperationsController(OperationalMaintenanceService ops, IHostEnvironment env)
    {
        _ops = ops;
        _env = env;
    }

    [HttpGet("seller/action-center")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<SellerActionCenterDto>> GetActionCenter(CancellationToken ct) =>
        Ok(await _ops.GetSellerActionCenterAsync(ct));

    [HttpGet("seller/action-center/queue")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<Decorex.Api.Contracts.ActionCenterItemDto>>> GetActionCenterQueue(CancellationToken ct) =>
        Ok(await _ops.GetSellerActionCenterQueueAsync(ct));

    [HttpGet("payments/unmatched")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<UnmatchedPaymentDto>>> ListUnmatchedPayments(CancellationToken ct) =>
        Ok(await _ops.ListUnmatchedPaymentsAsync(ct));

    [HttpPost("payments/transactions/{transactionId:guid}/reconcile")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<UnmatchedPaymentDto>> ReconcileUnmatched(
        Guid transactionId,
        [FromBody] ReconcilePaymentRequest req,
        CancellationToken ct) =>
        Ok(await _ops.ReconcileUnmatchedPaymentAsync(transactionId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("operations/run-maintenance")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<MaintenanceRunSummaryDto>> RunMaintenance(
        [FromQuery] int autoCompleteDays = 7,
        [FromQuery] string? yearMonth = null,
        CancellationToken ct = default)
    {
        // Guard Q05 & closed-period overrides in Production (J05 / J11 / A-P1-4)
        var safeDays = _env.IsProduction() ? Math.Max(7, autoCompleteDays) : Math.Max(0, autoCompleteDays);
        var safeYearMonth = _env.IsProduction() ? null : yearMonth;
        var released = await _ops.ReleaseExpiredReservationsAsync(ct);
        var autoCompleted = await _ops.AutoCompleteDeliveredOrdersAsync(safeDays, ct);
        var dispatched = await _ops.DispatchPendingOutboxMessagesAsync(ct);
        var snapshots = await _ops.RecalculateMonthlyMembershipSnapshotsAsync(safeYearMonth, ct);
        return Ok(new MaintenanceRunSummaryDto(released, autoCompleted, dispatched, snapshots));
    }
}
