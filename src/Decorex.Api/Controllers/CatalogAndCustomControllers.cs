using System.Security.Claims;
using Decorex.Api.Contracts;
using Decorex.Api.Services;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Decorex.Api.Controllers;

[ApiController]
[Route("api/v1/catalog")]
[Tags("5. Catalog, Occasions & Inventory")]
public sealed class CatalogController : ControllerBase
{
    private readonly CatalogAndCustomService _service;

    public CatalogController(CatalogAndCustomService service) => _service = service;

    [HttpGet("categories")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<CategoryDto>>> GetCategories(CancellationToken ct) =>
        Ok(await _service.GetCategoriesAsync(ct));

    [HttpGet("occasions")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<OccasionDto>>> GetOccasions(CancellationToken ct) =>
        Ok(await _service.GetOccasionsAsync(ct));

    [HttpGet("recipients")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<RecipientGroupDto>>> GetRecipients(CancellationToken ct) =>
        Ok(await _service.GetRecipientGroupsAsync(ct));

    [HttpPost("recipients")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(RecipientGroupDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<RecipientGroupDto>> CreateRecipient([FromBody] UpsertRecipientGroupRequest req, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _service.UpsertRecipientGroupAsync(null, req, ct));

    [HttpPut("recipients/{id:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<RecipientGroupDto>> UpdateRecipient(Guid id, [FromBody] UpsertRecipientGroupRequest req, CancellationToken ct) =>
        Ok(await _service.UpsertRecipientGroupAsync(id, req, ct));

    [HttpGet("facets")]
    [AllowAnonymous]
    public async Task<ActionResult<CatalogFacetsDto>> GetFacets(CancellationToken ct) =>
        Ok(await _service.GetCatalogFacetsAsync(ct));

    [HttpGet("products")]
    [AllowAnonymous]
    public async Task<ActionResult<PagedResult<ProductSummaryDto>>> SearchProducts(
        [FromQuery] string? search,
        [FromQuery] string? category,
        [FromQuery] string? occasion,
        [FromQuery] string? occasions,
        [FromQuery] string? recipients,
        [FromQuery] string? colors,
        [FromQuery] string? sizes,
        [FromQuery] long? minPriceVnd,
        [FromQuery] long? maxPriceVnd,
        [FromQuery] string? availability,
        [FromQuery] string? showroomStock,
        [FromQuery] string? sortBy,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var includeUnpublished = User.IsInRole(AppRoles.Seller) || User.IsInRole(AppRoles.Owner);
        return Ok(await _service.SearchProductsAsync(
            search, category, occasion, sortBy, includeUnpublished, page, pageSize, ct,
            occasions, recipients, colors, sizes, minPriceVnd, maxPriceVnd, availability, showroomStock));
    }

    [HttpGet("best-sellers")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<BestSellerDto>>> GetBestSellers(CancellationToken ct) =>
        Ok(await _service.GetBestSellersAsync(ct));

    [HttpGet("products/{slug}")]
    [AllowAnonymous]
    public async Task<ActionResult<ProductDetailDto>> GetProductBySlug(string slug, CancellationToken ct)
    {
        var includeUnpublished = User.IsInRole(AppRoles.Seller) || User.IsInRole(AppRoles.Owner);
        return Ok(await _service.GetProductBySlugAsync(slug, includeUnpublished, ct));
    }

    [HttpPost("products")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    [ProducesResponseType(typeof(ProductDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductDetailDto>> CreateProduct([FromBody] CreateProductRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var created = await _service.CreateProductAsync(sellerId, req, ct);
        return CreatedAtAction(nameof(GetProductBySlug), new { slug = created.Slug }, created);
    }

    [HttpPut("products/{productId:guid}/gallery")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductDetailDto>> UpdateGallery(Guid productId, [FromBody] UpdateProductGalleryRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateProductGalleryAsync(productId, sellerId, req, ct));
    }

    [HttpPut("products/{productId:guid}/tags")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductDetailDto>> UpdateTags(Guid productId, [FromBody] UpdateProductTagsRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.UpdateProductTagsAsync(productId, sellerId, req, ct));
    }

    [HttpGet("products/{productId:guid}/variants/manage")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<VariantManagementDto>>> ManageVariants(Guid productId, CancellationToken ct) =>
        Ok(await _service.ListVariantManagementAsync(productId, ct));

    [HttpPut("variants/{variantId:guid}")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<VariantManagementDto>> UpdateVariant(Guid variantId, [FromBody] UpdateVariantManagementRequest req, CancellationToken ct) =>
        Ok(await _service.UpdateVariantManagementAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, variantId, req, ct));

    [HttpPatch("variants/{variantId:guid}/inventory")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductVariantDto>> AdjustInventory(Guid variantId, [FromBody] AdjustInventoryRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.AdjustInventoryAsync(sellerId, variantId, req, ct));
    }

    [HttpGet("variants/{variantId:guid}/movements")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<IReadOnlyList<InventoryMovementDto>>> ListInventoryMovements(Guid variantId, CancellationToken ct) =>
        Ok(await _service.ListInventoryMovementsAsync(variantId, ct));

    [HttpPost("large-quantity-requests")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(LargeQuantityRequestDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<LargeQuantityRequestDto>> CreateLargeQuantityRequest([FromBody] CreateLargeQuantityRequest req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var created = await _service.CreateLargeQuantityRequestAsync(customerId, req, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpGet("large-quantity-requests")]
    [Authorize]
    public async Task<ActionResult<IReadOnlyList<LargeQuantityRequestDto>>> ListLargeQuantityRequests(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var role = User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : User.IsInRole(AppRoles.Owner) ? AppRoles.Owner : AppRoles.Customer;
        return Ok(await _service.ListLargeQuantityRequestsAsync(userId, role, ct));
    }

    [HttpPost("large-quantity-requests/{id:guid}/propose")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<LargeQuantityRequestDto>> ProposeLargeQuantity(Guid id, [FromBody] ProposeLargeQuantityRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.ProposeLargeQuantityAsync(id, sellerId, req, ct));
    }

    [HttpGet("large-quantity-requests/{id:guid}/proposals")]
    [Authorize(Policy = AppPolicies.SellerOrCustomer)]
    public async Task<ActionResult<IReadOnlyList<LargeQuantityProposalDto>>> ListLargeQuantityProposals(Guid id, CancellationToken ct) =>
        Ok(await _service.ListLargeQuantityProposalsAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier)!, User.IsInRole(AppRoles.Seller) ? AppRoles.Seller : AppRoles.Customer, ct));

    [HttpPost("large-quantity-requests/{id:guid}/respond")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<LargeQuantityRequestDto>> RespondLargeQuantity(Guid id, [FromBody] RespondLargeQuantityRequest req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.RespondLargeQuantityAsync(id, customerId, req, ct));
    }
}

[ApiController]
[Route("api/v1/wishlist")]
[Authorize(Policy = AppPolicies.CustomerOnly)]
[Tags("5. Catalog, Occasions & Inventory")]
public sealed class WishlistController : ControllerBase
{
    private readonly CatalogAndCustomService _service;

    public WishlistController(CatalogAndCustomService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<WishlistItemDto>>> List(CancellationToken ct) =>
        Ok(await _service.GetWishlistAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct));

    [HttpPost]
    public async Task<ActionResult<WishlistItemDto>> Upsert([FromBody] UpsertWishlistItemRequest req, CancellationToken ct) =>
        Ok(await _service.UpsertWishlistItemAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpDelete("{variantId:guid}")]
    public async Task<IActionResult> Remove(Guid variantId, CancellationToken ct)
    {
        await _service.RemoveWishlistItemAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, variantId, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/custom-requests")]
[Authorize]
[Tags("6. Custom Design Requests, Approvals & Quotations")]
public sealed class CustomRequestsController : ControllerBase
{
    private readonly CatalogAndCustomService _service;

    public CustomRequestsController(CatalogAndCustomService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CustomRequestDetailDto>>> List(CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.ListCustomRequestsAsync(userId, role, ct));
    }

    [HttpGet("{requestId:guid}")]
    public async Task<ActionResult<CustomRequestDetailDto>> Get(Guid requestId, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.GetCustomRequestAsync(requestId, userId, role, ct));
    }

    [HttpPost]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    [ProducesResponseType(typeof(CustomRequestDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<CustomRequestDetailDto>> Create([FromBody] CreateCustomRequestDto req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var created = await _service.CreateCustomRequestAsync(customerId, req, ct);
        return CreatedAtAction(nameof(Get), new { requestId = created.Id }, created);
    }

    [HttpGet("{requestId:guid}/messages")]
    public async Task<ActionResult<CustomDesignMessagePageDto>> GetMessages(
        Guid requestId,
        [FromQuery] DateTimeOffset? beforeUtc = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.GetCustomMessagesAsync(requestId, userId, role, beforeUtc, limit, ct));
    }

    [HttpPost("{requestId:guid}/messages")]
    public async Task<ActionResult<CustomDesignMessageDto>> SendMessage(Guid requestId, [FromBody] SendCustomMessageRequest req, CancellationToken ct)
    {
        var (userId, role) = GetCaller();
        return Ok(await _service.AddCustomMessageAsync(requestId, userId, role, req, ct));
    }

    [HttpPost("{requestId:guid}/revisions")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CustomDesignRevisionDto>> ProposeRevision(Guid requestId, [FromBody] ProposeDesignRevisionRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.ProposeDesignRevisionAsync(requestId, sellerId, req, ct));
    }

    [HttpPost("{requestId:guid}/revisions/{revisionId:guid}/approve")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> ApproveRevision(Guid requestId, Guid revisionId, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.ApproveDesignRevisionAsync(requestId, revisionId, customerId, ct));
    }

    [HttpPost("{requestId:guid}/quotes")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CustomQuoteDto>> CreateQuote(Guid requestId, [FromBody] CreateCustomQuoteRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.CreateCustomQuoteAsync(requestId, sellerId, req, ct));
    }

    [HttpPost("{requestId:guid}/quotes/{quoteId:guid}/accept")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> AcceptQuote(Guid requestId, Guid quoteId, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.AcceptCustomQuoteAsync(requestId, quoteId, customerId, ct));
    }

    [HttpPost("{requestId:guid}/proofs")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<FinishedProofDto>> SubmitProof(Guid requestId, [FromBody] SubmitFinishedProofRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.SubmitFinishedProofAsync(requestId, sellerId, req, ct));
    }

    [HttpPost("{requestId:guid}/proofs/{proofId:guid}/approve")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> ApproveProof(Guid requestId, Guid proofId, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.ApproveFinishedProofAsync(requestId, proofId, customerId, ct));
    }

    [HttpPost("{requestId:guid}/revisions/{versionId:guid}/request-changes")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> RequestRevisionChanges(Guid requestId, Guid versionId, [FromBody] RequestCustomVersionChanges req, CancellationToken ct) =>
        Ok(await _service.RequestVersionChangesAsync(requestId, versionId, "revision", User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("{requestId:guid}/quotes/{versionId:guid}/request-changes")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> RequestQuoteChanges(Guid requestId, Guid versionId, [FromBody] RequestCustomVersionChanges req, CancellationToken ct) =>
        Ok(await _service.RequestVersionChangesAsync(requestId, versionId, "quote", User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("{requestId:guid}/proofs/{versionId:guid}/reject")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> RejectProof(Guid requestId, Guid versionId, [FromBody] RequestCustomVersionChanges req, CancellationToken ct) =>
        Ok(await _service.RequestVersionChangesAsync(requestId, versionId, "proof", User.FindFirstValue(ClaimTypes.NameIdentifier)!, req, ct));

    [HttpPost("{requestId:guid}/commercialization-consent/request")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> RequestConsent(Guid requestId, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.RequestCommercializationConsentAsync(requestId, sellerId, ct));
    }

    [HttpPost("{requestId:guid}/commercialization-consent/respond")]
    [Authorize(Policy = AppPolicies.CustomerOnly)]
    public async Task<ActionResult<CustomRequestDetailDto>> RespondConsent(Guid requestId, [FromBody] CommercializationConsentRequest req, CancellationToken ct)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.RespondCommercializationConsentAsync(requestId, customerId, req, ct));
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
