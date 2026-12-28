using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Services;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize]
[Tags("10. Shipping, COD Settlement & After-Sales Refunds")]
public sealed class Cluster6ShippingAndExchangeController : ControllerBase
{
    private readonly Cluster6ExchangeReviewService _service;

    public Cluster6ShippingAndExchangeController(Cluster6ExchangeReviewService service) => _service = service;

    [HttpGet("orders/{orderId:guid}/address-amendments")]
    [ProducesResponseType(typeof(IReadOnlyList<AddressAmendmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AddressAmendmentDto>>> ListAddressAmendments(Guid orderId, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.ListAddressAmendmentsAsync(orderId, userId, role, ct));
    }

    [HttpPost("orders/{orderId:guid}/address-amendments")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(AddressAmendmentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AddressAmendmentDto>> RequestAddressAmendment(Guid orderId, [FromBody] CreateAddressAmendmentRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _service.CreateAddressAmendmentAsync(orderId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("orders/{orderId:guid}/address-amendments/{amendmentId:guid}/review")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<AddressAmendmentDto>> ReviewAddressAmendment(Guid orderId, Guid amendmentId, [FromBody] ReviewAddressAmendmentRequest req, CancellationToken ct) =>
        Ok(await _service.ReviewAddressAmendmentAsync(orderId, amendmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("orders/{orderId:guid}/address-amendments/{amendmentId:guid}/respond")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<AddressAmendmentDto>> RespondAddressAmendment(Guid orderId, Guid amendmentId, [FromBody] RespondAddressAmendmentRequest req, CancellationToken ct) =>
        Ok(await _service.RespondAddressAmendmentAsync(orderId, amendmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpGet("shipments/{shipmentId:guid}/manual-quote")]
    [ProducesResponseType(typeof(ManualCarrierQuoteDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ManualCarrierQuoteDto>> GetManualCarrierQuote(Guid shipmentId, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.GetManualCarrierQuoteAsync(shipmentId, userId, role, ct));
    }

    [HttpPost("shipments/{shipmentId:guid}/manual-quote")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ManualCarrierQuoteDto>> ProposeManualCarrierQuote(Guid shipmentId, [FromBody] ProposeManualCarrierQuoteRequest req, CancellationToken ct) =>
        Ok(await _service.ProposeManualCarrierQuoteAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("shipments/{shipmentId:guid}/manual-quote/respond")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<ManualCarrierQuoteDto>> RespondManualCarrierQuote(Guid shipmentId, [FromBody] RespondManualCarrierQuoteRequest req, CancellationToken ct) =>
        Ok(await _service.RespondManualCarrierQuoteAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpGet("after-sales/{caseId:guid}/exchange")]
    [ProducesResponseType(typeof(ExchangeCaseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ExchangeCaseDto>> GetExchange(Guid caseId, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.GetExchangeCaseAsync(caseId, userId, role, ct));
    }

    [HttpPost("after-sales/exchanges")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(ExchangeCaseDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ExchangeCaseDto>> OpenExchange([FromBody] OpenExchangeCaseRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _service.OpenExchangeCaseAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("after-sales/{caseId:guid}/exchange/propose")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ExchangeCaseDto>> ProposeExchange(Guid caseId, [FromBody] ProposeExchangeQuoteRequest req, CancellationToken ct) =>
        Ok(await _service.ProposeExchangeQuoteAsync(caseId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("after-sales/{caseId:guid}/exchange/respond")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<ExchangeCaseDto>> RespondExchange(Guid caseId, [FromBody] RespondExchangeQuoteRequest req, CancellationToken ct) =>
        Ok(await _service.RespondExchangeQuoteAsync(caseId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("after-sales/{caseId:guid}/exchange/receive-return")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ExchangeCaseDto>> ReceiveExchangeReturn(Guid caseId, [FromBody] ReceiveExchangeReturnRequest req, CancellationToken ct) =>
        Ok(await _service.ReceiveExchangeReturnAsync(caseId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("after-sales/{caseId:guid}/exchange/dispatch-replacement")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ExchangeCaseDto>> DispatchReplacement(Guid caseId, CancellationToken ct) =>
        Ok(await _service.DispatchExchangeReplacementAsync(caseId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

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
[Route("api/v1/reviews")]
[Authorize]
[Tags("11. Product Reviews (Shopee Functional Parity)")]
public sealed class Cluster6ReviewsExtensionController : ControllerBase
{
    private readonly Cluster6ExchangeReviewService _service;

    public Cluster6ReviewsExtensionController(Cluster6ExchangeReviewService service) => _service = service;

    [HttpPost("{reviewId:guid}/supplement")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<ReviewDetailExtendedDto>> AddSupplement(Guid reviewId, [FromBody] AddReviewSupplementRequest req, CancellationToken ct) =>
        Ok(await _service.AddReviewSupplementAsync(reviewId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("{reviewId:guid}/moderate")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ReviewDetailExtendedDto>> Moderate(Guid reviewId, [FromBody] ModerateReviewRequest req, CancellationToken ct) =>
        Ok(await _service.ModerateReviewAsync(reviewId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("{reviewId:guid}/appeal")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<ReviewDetailExtendedDto>> Appeal(Guid reviewId, [FromBody] AppealReviewModerationRequest req, CancellationToken ct) =>
        Ok(await _service.AppealReviewModerationAsync(reviewId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));
}
