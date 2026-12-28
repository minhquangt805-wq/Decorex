using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1/cart")]
[Authorize(Policy = AppPolicies.CustomerOnly)]
[Tags("7. Cart & Checkout")]
public sealed class CartController : ControllerBase
{
    private readonly CheckoutPaymentShippingService _service;

    public CartController(CheckoutPaymentShippingService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<CartDto>> GetCart(CancellationToken ct) =>
        Ok(await _service.GetCartAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("items")]
    public async Task<ActionResult<CartDto>> AddItem([FromBody] AddCartItemRequest req, CancellationToken ct) =>
        Ok(await _service.AddCartItemAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpDelete("items/{itemId:guid}")]
    public async Task<ActionResult<CartDto>> RemoveItem(Guid itemId, CancellationToken ct) =>
        Ok(await _service.RemoveCartItemAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, itemId, ct));
}

[ApiController]
[Route("api/v1")]
[Tags("8. Orders, Payments & Shipping Adjustments")]
public sealed class CheckoutAndOrdersController : ControllerBase
{
    private readonly CheckoutPaymentShippingService _service;

    public CheckoutAndOrdersController(CheckoutPaymentShippingService service) => _service = service;

    [HttpPost("checkout/preview")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CheckoutPreviewResponse>> Preview([FromBody] CheckoutPreviewRequest req, CancellationToken ct) =>
        Ok(await _service.PreviewCheckoutAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("checkout/suggest-vouchers")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<SuggestedVoucherComboDto>> SuggestVouchers([FromBody] CheckoutPreviewRequest req, CancellationToken ct) =>
        Ok(await _service.SuggestBestVouchersAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("orders")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<OrderDetailDto>> PlaceOrder([FromBody] PlaceOrderRequest req, CancellationToken ct)
    {
        var created = await _service.PlaceOrderAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return CreatedAtAction(nameof(GetOrder), new { orderId = created.Id }, created);
    }

    [HttpGet("orders")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<PagedResult<OrderDetailDto>>> ListOrders(
        [FromQuery] OrderStatus? status,
        [FromQuery] string? orderNumber = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        return Ok(await _service.ListOrdersAsync(userId, role, status, page, pageSize, ct, orderNumber));
    }

    [HttpGet("orders/{orderId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<OrderDetailDto>> GetOrder(Guid orderId, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        return Ok(await _service.GetOrderAsync(orderId, userId, role, ct));
    }

    [HttpGet("orders/{orderId:guid}/obligations/{obligationId:guid}/payment-instructions")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PaymentInstructionsDto>> PaymentInstructions(Guid orderId, Guid obligationId, CancellationToken ct) =>
        Ok(await _service.GetPaymentInstructionsAsync(orderId, obligationId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("orders/{orderId:guid}/shipping-adjustments")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<PaymentObligationDto>> ProposeShippingAdjustment(
        Guid orderId, [FromBody] ProposeCustomShippingAdjustmentRequest req, CancellationToken ct) =>
        Ok(await _service.ProposeCustomShippingAdjustmentAsync(orderId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("orders/{orderId:guid}/shipping-adjustments/{obligationId:guid}/approve")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<PaymentObligationDto>> ApproveShippingAdjustment(Guid orderId, Guid obligationId, CancellationToken ct) =>
        Ok(await _service.ApproveCustomShippingAdjustmentAsync(orderId, obligationId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));
}

[ApiController]
[Route("api/v1/webhooks")]
[Tags("9. External Provider Webhooks")]
public sealed class WebhooksController : ControllerBase
{
    private readonly CheckoutPaymentShippingService _service;

    public WebhooksController(CheckoutPaymentShippingService service) => _service = service;

    [HttpPost("sepay")]
    [AllowAnonymous]
    [EnableRateLimiting("webhook-limit")]
    [ProducesResponseType(typeof(WebhookProcessingResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<WebhookProcessingResult>> ReceiveSePayWebhook(
        [FromHeader(Name = "Authorization")] string? authorization,
        [FromBody] SePayWebhookPayload payload,
        CancellationToken ct) =>
        Ok(await _service.ProcessSePayWebhookAsync(authorization, payload, ct));
}

[ApiController]
[Route("api/v1")]
[Tags("10. Shipping, COD Settlement & After-Sales Refunds")]
public sealed class ShipmentsAndAfterSalesController : ControllerBase
{
    private readonly CheckoutPaymentShippingService _service;

    public ShipmentsAndAfterSalesController(CheckoutPaymentShippingService service) => _service = service;

    [HttpPost("shipments/{shipmentId:guid}/dispatch")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ShipmentDto>> Dispatch(Guid shipmentId, [FromBody] DispatchShipmentRequest req, CancellationToken ct) =>
        Ok(await _service.DispatchShipmentAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("shipments/{shipmentId:guid}/reconcile-dispatch")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ShipmentDto>> ReconcileUnknownDispatch(Guid shipmentId, CancellationToken ct) =>
        Ok(await _service.ReconcileUnknownShipmentDispatchAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("shipments/{shipmentId:guid}/delivered")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ShipmentDto>> MarkDelivered(Guid shipmentId, [FromQuery] string? evidenceReference, CancellationToken ct) =>
        Ok(await _service.MarkShipmentDeliveredAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, evidenceReference, ct));

    [HttpPost("shipments/{shipmentId:guid}/exception")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ShipmentDto>> ReportException(Guid shipmentId, [FromBody] ReportShipmentExceptionRequest req, CancellationToken ct) =>
        Ok(await _service.ReportShipmentExceptionAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("shipments/{shipmentId:guid}/confirm-receipt")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<ShipmentDto>> ConfirmReceipt(Guid shipmentId, CancellationToken ct) =>
        Ok(await _service.CustomerConfirmReceiptAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("shipments/{shipmentId:guid}/cod-collection")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ShipmentDto>> RecordCodCollection(Guid shipmentId, [FromBody] RecordCodCollectionRequest req, CancellationToken ct) =>
        Ok(await _service.RecordCodCollectionAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("shipments/{shipmentId:guid}/cod-remittance")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ShipmentDto>> RecordCodRemittance(Guid shipmentId, [FromBody] RecordCodRemittanceRequest req, CancellationToken ct) =>
        Ok(await _service.RecordCodRemittanceAsync(shipmentId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("after-sales/cases")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    [ProducesResponseType(typeof(AfterSalesCaseDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AfterSalesCaseDto>> OpenCase([FromBody] OpenAfterSalesCaseRequest req, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        var created = await _service.OpenAfterSalesCaseAsync(userId, role, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("after-sales/cases/{caseId:guid}/resolve")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<AfterSalesCaseDto>> ResolveCase(Guid caseId, [FromBody] ResolveAfterSalesCaseRequest req, CancellationToken ct) =>
        Ok(await _service.ResolveAfterSalesCaseAsync(caseId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("refunds")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(RefundRecordDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<RefundRecordDto>> CreateRefund([FromBody] CreateRefundRequest req, CancellationToken ct)
    {
        var created = await _service.CreateAndExecuteRefundAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("refunds/{refundId:guid}/approve")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<RefundRecordDto>> ApprovePendingRefund(Guid refundId, CancellationToken ct) =>
        Ok(await _service.ApprovePendingRefundAsync(refundId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("refunds/{refundId:guid}/execution-failure")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<RefundRecordDto>> ReportRefundFailure(Guid refundId, [FromBody] ReportRefundExecutionFailureRequest req, CancellationToken ct) =>
        Ok(await _service.ReportRefundExecutionFailureAsync(refundId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("refunds/{refundId:guid}/reconcile-not-executed")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<RefundRecordDto>> ResolveUnknownRefund(Guid refundId, [FromBody] ResolveUnknownRefundRequest req, CancellationToken ct) =>
        Ok(await _service.ResolveUnknownRefundAsync(refundId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("refunds/{refundId:guid}/confirm-payout")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<RefundRecordDto>> ConfirmManualRefundPayout(
        Guid refundId, [FromQuery] string externalReference, CancellationToken ct) =>
        Ok(await _service.ConfirmManualRefundPayoutAsync(refundId, externalReference, ct));
}
