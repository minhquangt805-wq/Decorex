using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Services;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Tags("17. Complete Storefront & Seller Workflows (Frontend-Ready)")]
public sealed class FrontendCompletionController : ControllerBase
{
    private readonly FrontendCompletionService _svc;
    private readonly CheckoutPaymentShippingService _checkout;

    public FrontendCompletionController(FrontendCompletionService svc, CheckoutPaymentShippingService checkout)
    {
        _svc = svc;
        _checkout = checkout;
    }

    // --- Password Recovery ---
    [HttpPost("auth/forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<ActionResult<ForgotPasswordResponse>> ForgotPassword([FromBody] ForgotPasswordRequest req, CancellationToken ct) =>
        Ok(await _svc.ForgotPasswordAsync(req, ct));

    [HttpPost("auth/reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest req, CancellationToken ct)
    {
        await _svc.ResetPasswordAsync(req, ct);
        return NoContent();
    }

    // --- Address Update ---
    [HttpPut("addresses/{addressId:guid}")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomerAddressDto>> UpdateAddress(Guid addressId, [FromBody] UpsertCustomerAddressRequest req, CancellationToken ct) =>
        Ok(await _svc.UpdateCustomerAddressAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, addressId, req, ct));

    // --- Provider Readiness Verification ---
    [HttpPost("store/verify-providers")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProviderConnectionStatusDto>> VerifyProviders(CancellationToken ct) =>
        Ok(await _svc.VerifyProviderConnectionsAsync(ct));

    // --- Full Seller Catalog CRUD ---
    [HttpPut("catalog/products/{productId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductDetailDto>> UpdateProduct(Guid productId, [FromBody] UpdateProductRequest req, CancellationToken ct) =>
        Ok(await _svc.UpdateProductAsync(productId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("catalog/products/{productId:guid}/publish")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductDetailDto>> PublishProduct(Guid productId, CancellationToken ct) =>
        Ok(await _svc.PublishProductAsync(productId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("catalog/products/{productId:guid}/hide")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductDetailDto>> HideProduct(Guid productId, CancellationToken ct) =>
        Ok(await _svc.HideProductAsync(productId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("catalog/products/{productId:guid}/discontinue")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductDetailDto>> DiscontinueProduct(Guid productId, CancellationToken ct) =>
        Ok(await _svc.DiscontinueProductAsync(productId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("catalog/products/{productId:guid}/variants")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(ProductVariantDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductVariantDto>> AddVariant(Guid productId, [FromBody] CreateProductVariantRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _svc.AddVariantAsync(productId, req, ct));

    [HttpPost("catalog/categories")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CategoryDto>> CreateCategory([FromBody] UpsertCategoryRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _svc.UpsertCategoryAsync(null, req, ct));

    [HttpPut("catalog/categories/{categoryId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CategoryDto>> UpdateCategory(Guid categoryId, [FromBody] UpsertCategoryRequest req, CancellationToken ct) =>
        Ok(await _svc.UpsertCategoryAsync(categoryId, req, ct));

    [HttpPost("catalog/occasions")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<OccasionDto>> CreateOccasion([FromBody] UpsertOccasionRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _svc.UpsertOccasionAsync(null, req, ct));

    [HttpPut("catalog/occasions/{occasionId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<OccasionDto>> UpdateOccasion(Guid occasionId, [FromBody] UpsertOccasionRequest req, CancellationToken ct) =>
        Ok(await _svc.UpsertOccasionAsync(occasionId, req, ct));

    [HttpGet("catalog/packing-profiles")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<PackingProfileDto>>> ListPackingProfiles(CancellationToken ct) =>
        Ok(await _svc.ListPackingProfilesAsync(ct));

    [HttpPost("catalog/packing-profiles")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<PackingProfileDto>> CreatePackingProfile([FromBody] UpsertPackingProfileRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _svc.UpsertPackingProfileAsync(null, req, ct));

    // --- Custom Design: Draft Product from Consent (B06), Cancel & Q10 Reminder ---
    [HttpPost("custom-requests/{requestId:guid}/draft-product")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(ProductDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductDetailDto>> DraftProductFromConsent(Guid requestId, [FromQuery] Guid categoryId, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _svc.DraftProductFromCustomRequestAsync(requestId, categoryId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost("custom-requests/{requestId:guid}/cancel")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<IActionResult> CancelCustomRequest(Guid requestId, CancellationToken ct)
    {
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        await _svc.CancelCustomRequestAsync(requestId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, role, ct);
        return NoContent();
    }

    [HttpPost("custom-requests/{requestId:guid}/remind-customer")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<object>> RemindCustomCustomer(Guid requestId, CancellationToken ct) =>
        Ok(new { reminderCount = await _svc.SendCustomReminderAsync(requestId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct) });

    // --- Cart Update Quantity & Guest Cart Merge ---
    [HttpPatch("cart/items/{itemId:guid}")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CartDto>> UpdateCartItemQty(Guid itemId, [FromBody] UpdateCartItemQuantityRequest req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _svc.UpdateCartItemQuantityAsync(customerId, itemId, req.Quantity, ct);
        return Ok(await _checkout.GetCartAsync(customerId, ct));
    }

    [HttpPost("cart/merge")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CartDto>> MergeGuestCart([FromBody] MergeCartRequest req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await _svc.MergeGuestCartAsync(customerId, req, ct);
        return Ok(await _checkout.GetCartAsync(customerId, ct));
    }

    // --- Order Item Preparation (B07), Payment History, After-Sales/Refund Lists & Q06 Delay ---
    [HttpPatch("orders/{orderId:guid}/items/{itemId:guid}/preparation-status")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<IActionResult> UpdateItemPreparation(Guid orderId, Guid itemId, [FromBody] UpdateItemPreparationRequest req, CancellationToken ct)
    {
        await _svc.UpdateOrderItemPreparationAsync(orderId, itemId, req.Status, ct);
        return NoContent();
    }

    [HttpGet("orders/{orderId:guid}/payments")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<IReadOnlyList<PaymentTransactionDto>>> ListOrderPayments(Guid orderId, CancellationToken ct)
    {
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        return Ok(await _svc.ListOrderPaymentsAsync(orderId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, role, ct));
    }

    [HttpGet("after-sales/cases")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<IReadOnlyList<AfterSalesCaseDto>>> ListAfterSalesCases(CancellationToken ct)
    {
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        return Ok(await _svc.ListAfterSalesCasesAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, role, ct));
    }

    [HttpGet("refunds")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<IReadOnlyList<RefundRecordDto>>> ListRefunds(CancellationToken ct)
    {
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer;
        return Ok(await _svc.ListRefundsAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, role, ct));
    }

    [HttpPost("orders/{orderId:guid}/propose-delay")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(AfterSalesCaseDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AfterSalesCaseDto>> ProposeDelay(Guid orderId, [FromBody] ProposeDeadlineDelayRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _svc.ProposeDeadlineDelayAsync(orderId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("after-sales/cases/{caseId:guid}/respond-delay")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<AfterSalesCaseDto>> RespondDelay(Guid caseId, [FromBody] RespondDeadlineDelayRequest req, CancellationToken ct) =>
        Ok(await _svc.RespondDeadlineDelayAsync(caseId, User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    // --- Review Summary, Moderation, Voucher Update & Period Leaderboard ---
    [HttpGet("reviews/product/{productId:guid}/summary")]
    [AllowAnonymous]
    public async Task<ActionResult<ProductReviewSummaryDto>> GetReviewSummary(Guid productId, CancellationToken ct) =>
        Ok(await _svc.GetProductReviewSummaryAsync(productId, ct));

    [HttpGet("reviews/reports")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<ReviewReportDto>>> ListReviewReports(CancellationToken ct) =>
        Ok(await _svc.ListReviewReportsAsync(ct));

    [HttpPatch("reviews/{reviewId:guid}/visibility")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<IActionResult> SetReviewVisibility(Guid reviewId, [FromBody] SetReviewVisibilityRequest req, CancellationToken ct)
    {
        await _svc.SetReviewVisibilityAsync(reviewId, req.IsHidden, ct);
        return NoContent();
    }

    [HttpPut("vouchers/{voucherId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<VoucherDto>> UpdateVoucher(Guid voucherId, [FromBody] UpdateVoucherRequest req, CancellationToken ct) =>
        Ok(await _svc.UpdateVoucherAsync(voucherId, req, ct));

    [HttpGet("leaderboard/{period}")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<LeaderboardEntryDto>>> GetLeaderboardByPeriod(string period, CancellationToken ct) =>
        Ok(await _svc.GetLeaderboardByPeriodAsync(period, ct));
}
