using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Services;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1/support")]
[Authorize]
[Tags("6b. Support Chat & AI Escalation")]
public sealed class SupportChatController : ControllerBase
{
    private readonly SupportChatService _service;

    public SupportChatController(SupportChatService service) => _service = service;

    [HttpGet("my-conversation")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<SupportConversationDto>> GetOrCreateMyConversation(CancellationToken ct) =>
        Ok(await _service.GetOrCreateMySupportConversationAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpGet("conversations/{conversationId:guid}/messages")]
    public async Task<ActionResult<SupportMessagePageDto>> GetMessages(
        Guid conversationId,
        [FromQuery] DateTimeOffset? beforeUtc = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.GetMessagesAsync(conversationId, userId, role, beforeUtc, limit, ct));
    }

    [HttpPost("conversations/{conversationId:guid}/messages")]
    [ProducesResponseType(typeof(SupportMessageDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<SupportMessageDto>> SendMessage(
        Guid conversationId, [FromBody] SendSupportMessageRequest req, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        var msg = await _service.SendMessageAsync(conversationId, userId, role, req, ct);
        return StatusCode(StatusCodes.Status201Created, msg);
    }

    [HttpPost("conversations/{conversationId:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid conversationId, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        await _service.MarkReadAsync(conversationId, userId, role, ct);
        return NoContent();
    }

    [HttpPost("conversations/{conversationId:guid}/resolve")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<SupportConversationDto>> ResolveConversation(Guid conversationId, CancellationToken ct)
    {
        return Ok(await _service.SetConversationStatusAsync(conversationId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, AppRoles.Seller, Domain.Enums.SupportThreadStatus.Resolved, ct));
    }

    [HttpPost("conversations/{conversationId:guid}/reopen")]
    public async Task<ActionResult<SupportConversationDto>> ReopenConversation(Guid conversationId, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.SetConversationStatusAsync(conversationId, userId, role, Domain.Enums.SupportThreadStatus.Open, ct));
    }

    [HttpPost("escalate-from-ai")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(SupportMessageDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<SupportMessageDto>> EscalateFromAi([FromBody] EscalateAiToSellerRequest req, CancellationToken ct)
    {
        var msg = await _service.EscalateFromAiAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return StatusCode(StatusCodes.Status201Created, msg);
    }

    private (string UserId, string Role) GetCaller()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller
            : User.IsInRole(AppRoles.Owner) ? AppRoles.Owner
            : AppRoles.Customer;
        return (userId, role);
    }
}

[ApiController]
[Route("api/v1/seller/inbox")]
[Authorize(Policy = AppPolicies.SellerOnly)]
[Tags("6b. Support Chat & AI Escalation")]
public sealed class SellerInboxController : ControllerBase
{
    private readonly SupportChatService _service;

    public SellerInboxController(SupportChatService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SellerUnifiedInboxItemDto>>> GetUnifiedInbox(CancellationToken ct) =>
        Ok(await _service.GetSellerUnifiedInboxAsync(ct));
}

[ApiController]
[Route("api/v1/custom-requests/{requestId:guid}")]
[Authorize]
[Tags("6. Custom Design Requests, Approvals & Quotations")]
public sealed class CustomDesignAmendmentsController : ControllerBase
{
    private readonly SupportChatService _service;

    public CustomDesignAmendmentsController(SupportChatService service) => _service = service;

    [HttpPost("start-production")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> StartProduction(Guid requestId, CancellationToken ct) =>
        Ok(await _service.StartCustomProductionAsync(requestId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpGet("amendments")]
    public async Task<ActionResult<IReadOnlyList<CustomAmendmentDto>>> ListAmendments(Guid requestId, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : User.IsInRole(AppRoles.Owner) ? AppRoles.Owner : AppRoles.Customer;
        return Ok(await _service.ListCustomAmendmentsAsync(requestId, userId, role, ct));
    }

    [HttpPost("amendments")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(CustomAmendmentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<CustomAmendmentDto>> ProposeAmendment(Guid requestId, [FromBody] ProposeCustomAmendmentRequest req, CancellationToken ct)
    {
        var created = await _service.ProposeCustomAmendmentAsync(requestId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("amendments/{amendmentId:guid}/respond")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomAmendmentDto>> RespondAmendment(Guid requestId, Guid amendmentId, [FromBody] RespondCustomAmendmentRequest req, CancellationToken ct) =>
        Ok(await _service.RespondCustomAmendmentAsync(requestId, amendmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));
}
