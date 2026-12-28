using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Tags("12. Membership, Vouchers & Leaderboards")]
public sealed class Cluster7_8LeaderboardController : ControllerBase
{
    private readonly LoyaltyLeaderboardService _service;

    public Cluster7_8LeaderboardController(LoyaltyLeaderboardService service) => _service = service;

    [HttpGet("leaderboard/v2")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<LeaderboardPublicEntryDto>>> GetPublicLeaderboard(
        [FromQuery] LeaderboardPeriodType period = LeaderboardPeriodType.Monthly,
        [FromQuery] string? periodKey = null,
        [FromQuery] int topN = 10,
        CancellationToken ct = default) =>
        Ok(await _service.GetPublicLeaderboardAsync(period, periodKey, topN, ct));

    [HttpGet("leaderboard/v2/my-rank")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<MyLeaderboardRankDto>> GetMyRank(
        [FromQuery] LeaderboardPeriodType period = LeaderboardPeriodType.Monthly,
        [FromQuery] string? periodKey = null,
        CancellationToken ct = default) =>
        Ok(await _service.GetMyLeaderboardRankAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, period, periodKey, ct));

    [HttpGet("seller/leaderboard/reward-rules")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<LeaderboardRewardRuleDto?>> GetRewardRule(CancellationToken ct) =>
        Ok(await _service.GetMonthlyWinnerRuleAsync(ct));

    [HttpPut("seller/leaderboard/reward-rules")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<LeaderboardRewardRuleDto>> UpsertRewardRule([FromBody] UpsertLeaderboardRewardRuleRequest req, CancellationToken ct) =>
        Ok(await _service.UpsertRewardRuleAsync(req, ct));

    [HttpPost("seller/leaderboard/finalize")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<FinalizeLeaderboardPeriodResponse>> FinalizePeriod([FromBody] FinalizeLeaderboardPeriodRequest req, CancellationToken ct) =>
        Ok(await _service.FinalizePeriodAndGrantRewardsAsync(req, ct));

    [HttpPost("seller/spend-ledger/reconcile-order/{orderId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<IActionResult> ReconcileCompletedOrder(Guid orderId, CancellationToken ct)
    {
        await _service.ReconcileCompletedOrderToLedgerAsync(orderId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
        return NoContent();
    }
}
