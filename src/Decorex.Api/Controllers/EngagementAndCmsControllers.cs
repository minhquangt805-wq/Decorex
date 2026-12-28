using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Services;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1/reviews")]
[Tags("11. Product Reviews (Shopee Functional Parity)")]
public sealed class ReviewsController : ControllerBase
{
    private readonly EngagementAndSupportService _service;

    public ReviewsController(EngagementAndSupportService service) => _service = service;

    [HttpGet("product/{productId:guid}")]
    [AllowAnonymous]
    public async Task<ActionResult<PagedResult<ProductReviewDto>>> ListByProduct(
        Guid productId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await _service.ListProductReviewsAsync(productId, page, pageSize, ct));

    [HttpGet("product/{productId:guid}/eligible-orders")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<IReadOnlyList<ReviewEligibleOrderDto>>> EligibleOrders(Guid productId,CancellationToken ct) =>
        Ok(await _service.ListReviewEligibleOrdersAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!,productId,ct));

    [HttpGet("manage")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<PagedResult<ManagedReviewDto>>> Manage([FromQuery]int page=1,[FromQuery]int pageSize=20,CancellationToken ct=default) =>
        Ok(await _service.ListManagedReviewsAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!,User.IsInRole(AppRoles.Seller),page,pageSize,ct));

    [HttpPost]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(ProductReviewDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductReviewDto>> Create([FromBody] CreateReviewRequest req, CancellationToken ct)
    {
        var created = await _service.CreateVerifiedReviewAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("{reviewId:guid}/reply")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductReviewDto>> Reply(Guid reviewId, [FromBody] SellerReplyReviewRequest req, CancellationToken ct) =>
        Ok(await _service.ReplyToReviewAsync(reviewId, req, ct));

    [HttpPost("{reviewId:guid}/report")]
    [Authorize]
    public async Task<IActionResult> Report(Guid reviewId, [FromBody] ReportReviewRequest req, CancellationToken ct)
    {
        await _service.ReportReviewAsync(reviewId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1")]
[Tags("12. Membership, Vouchers & Leaderboards")]
public sealed class LoyaltyAndVouchersController : ControllerBase
{
    private readonly EngagementAndSupportService _service;

    public LoyaltyAndVouchersController(EngagementAndSupportService service) => _service = service;

    [HttpGet("vouchers/manage")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<VoucherDto>>> ListManagedVouchers(CancellationToken ct) =>
        Ok(await _service.ListManagedVouchersAsync(ct));

    [HttpGet("vouchers")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<VoucherDto>>> ListVouchers(CancellationToken ct) =>
        Ok(await _service.ListActiveVouchersAsync(ct));

    [HttpGet("vouchers/my-wallet")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<IReadOnlyList<VoucherDto>>> ListMyVoucherWallet(CancellationToken ct) =>
        Ok(await _service.ListCustomerVoucherWalletAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("vouchers")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(VoucherDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<VoucherDto>> CreateVoucher([FromBody] CreateVoucherRequest req, CancellationToken ct)
    {
        var created = await _service.CreateVoucherAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpGet("membership/me")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<MembershipSummaryDto>> GetMyMembership(CancellationToken ct) =>
        Ok(await _service.GetCustomerMembershipAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpGet("leaderboard")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<LeaderboardEntryDto>>> GetLeaderboard(CancellationToken ct) =>
        Ok(await _service.GetLeaderboardAsync(ct));
}

[ApiController]
[Route("api/v1/notifications")]
[Authorize]
[Tags("13. Notifications")]
public sealed class NotificationsController : ControllerBase
{
    private readonly EngagementAndSupportService _service;

    public NotificationsController(EngagementAndSupportService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<NotificationDto>>> List(CancellationToken ct) =>
        Ok(await _service.ListNotificationsAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("{notificationId:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid notificationId, CancellationToken ct)
    {
        await _service.MarkNotificationReadAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, notificationId, ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await _service.MarkAllNotificationsReadAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1")]
[Tags("14. CMS, Policies, Analytics, Audit & Read-Only AI")]
public sealed class CmsPoliciesAnalyticsAiController : ControllerBase
{
    private readonly EngagementAndSupportService _service;

    public CmsPoliciesAnalyticsAiController(EngagementAndSupportService service) => _service = service;

    [HttpGet("cms/blocks")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<CmsBlockDto>>> ListCmsBlocks([FromQuery] bool includeDrafts = false, CancellationToken ct = default) =>
        Ok(await _service.ListCmsBlocksAsync(includeDrafts && User.IsInRole(AppRoles.Seller), ct));

    [HttpPut("cms/blocks")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CmsBlockDto>> UpsertCmsBlock([FromBody] UpsertCmsBlockRequest req, CancellationToken ct) =>
        Ok(await _service.UpsertCmsBlockAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpGet("policies")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<PolicyDocumentDto>>> ListPolicies([FromQuery] bool includeDrafts = false, CancellationToken ct = default)
    {
        var canSeeDrafts = includeDrafts && (User.IsInRole(AppRoles.Owner) || User.IsInRole(AppRoles.Seller));
        return Ok(await _service.ListPoliciesAsync(canSeeDrafts, ct));
    }

    [HttpGet("policies/registration")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<RegistrationPolicyItemDto>>> GetRegistrationPolicies(CancellationToken ct) =>
        Ok(await _service.GetRegistrationPoliciesAsync(ct));

    [HttpPost("policies/{slug}/accept")]
    [Authorize]
    public async Task<IActionResult> AcceptPolicy(string slug, [FromBody] AcceptPolicyVersionRequest req, CancellationToken ct)
    {
        await _service.AcceptPolicyVersionAsync(slug, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return NoContent();
    }

    [HttpPut("policies/{slug}")]
    [Authorize(Policy = AppPolicies.OwnerOrSeller)]
    public async Task<ActionResult<PolicyDocumentDto>> UpdatePolicy(string slug, [FromBody] UpdatePolicyRequest req, CancellationToken ct)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Owner;
        return Ok(await _service.UpdatePolicyAsync(slug, actorId, role, req, ct));
    }

    [HttpGet("analytics/summary")]
    [Authorize(Policy = AppPolicies.OwnerOrSeller)]
    public async Task<ActionResult<AnalyticsSummaryDto>> GetAnalytics(CancellationToken ct) =>
        Ok(await _service.GetAnalyticsSummaryAsync(ct));

    [HttpGet("audit-events")]
    [Authorize(Policy = AppPolicies.OwnerOnly)]
    public async Task<ActionResult<PagedResult<AuditEventDto>>> ListAuditEvents(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await _service.ListAuditEventsAsync(page, pageSize, ct));

    [HttpPost("ai/ask")]
    [AllowAnonymous]
    [EnableRateLimiting("ai-limit")]
    public async Task<ActionResult<AiSupportQueryResponse>> AskAi([FromBody] AiSupportQueryRequest req, CancellationToken ct) =>
        Ok(await _service.AskAiSupportAsync(req, User.FindFirstValue(ClaimTypes.NameIdentifier), User.IsInRole(AppRoles.Customer), ct));
}
