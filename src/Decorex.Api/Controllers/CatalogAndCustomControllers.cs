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

    [HttpGet("products")]
    [AllowAnonymous]
    public async Task<ActionResult<PagedResult<ProductSummaryDto>>> SearchProducts(
        [FromQuery] string? search,
        [FromQuery] string? category,
        [FromQuery] string? occasion,
        [FromQuery] string? sortBy,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var includeUnpublished = User.IsInRole(AppRoles.Seller) || User.IsInRole(AppRoles.Owner);
        return Ok(await _service.SearchProductsAsync(search, category, occasion, sortBy, includeUnpublished, page, pageSize, ct));
    }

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

    [HttpPatch("variants/{variantId:guid}/inventory")]
    [Authorize(Policy = AppPolicies.SellerOnly)]
    public async Task<ActionResult<ProductVariantDto>> AdjustInventory(Guid variantId, [FromBody] AdjustInventoryRequest req, CancellationToken ct)
    {
        var sellerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        return Ok(await _service.AdjustInventoryAsync(sellerId, variantId, req, ct));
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
