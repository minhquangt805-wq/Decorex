using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class CatalogAndCustomService
{
    private readonly AppDbContext _db;
    private readonly IHubContext<CommerceHub> _hub;

    public CatalogAndCustomService(AppDbContext db, IHubContext<CommerceHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    // --- Public Catalog ---
    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct) =>
        await _db.Categories.Where(c => c.IsActive)
            .OrderBy(c => c.NameVi)
            .Select(c => new CategoryDto(c.Id, c.Slug, c.NameVi, c.NameEn))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<OccasionDto>> GetOccasionsAsync(CancellationToken ct) =>
        await _db.Occasions.Where(o => o.IsActive)
            .OrderBy(o => o.DisplayOrder)
            .Select(o => new OccasionDto(o.Id, o.Slug, o.NameVi, o.NameEn, o.DisplayOrder))
            .ToListAsync(ct);

    public async Task<PagedResult<ProductSummaryDto>> SearchProductsAsync(
        string? search,
        string? categorySlug,
        string? occasionSlug,
        string? sortBy,
        bool includeUnpublished,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var q = _db.Products
            .Include(x => x.Category)
            .Include(x => x.Occasion)
            .Include(x => x.Variants)
            .AsQueryable();

        if (!includeUnpublished)
        {
            q = q.Where(x => x.IsPublished && !x.IsDiscontinued);
        }

        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            q = q.Where(x => x.Category.Slug == categorySlug.Trim());
        }

        if (!string.IsNullOrWhiteSpace(occasionSlug))
        {
            q = q.Where(x => x.Occasion != null && x.Occasion.Slug == occasionSlug.Trim());
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(x => x.NameVi.ToLower().Contains(term) || x.NameEn.ToLower().Contains(term) || x.Slug.ToLower().Contains(term));
        }

        q = sortBy?.ToLowerInvariant() switch
        {
            "price_asc" => q.OrderBy(x => x.Variants.Min(v => v.PriceVnd)),
            "price_desc" => q.OrderByDescending(x => x.Variants.Min(v => v.PriceVnd)),
            "oldest" => q.OrderBy(x => x.CreatedAtUtc),
            _ => q.OrderByDescending(x => x.CreatedAtUtc)
        };

        var total = await q.CountAsync(ct);
        var rows = await q.Skip((p - 1) * ps).Take(ps).ToListAsync(ct);

        var items = rows.Select(prod =>
        {
            var minPrice = prod.Variants.Count > 0 ? prod.Variants.Min(v => v.PriceVnd) : 0;
            var bestStatus = prod.Kind == ProductKind.CustomTemplate
                ? ProductAvailabilityStatus.CustomDesign
                : prod.Variants.Any(v => v.ComputeAvailability() == ProductAvailabilityStatus.InStock)
                    ? ProductAvailabilityStatus.InStock
                    : prod.Variants.Any(v => v.ComputeAvailability() == ProductAvailabilityStatus.MadeToOrder)
                        ? ProductAvailabilityStatus.MadeToOrder
                        : ProductAvailabilityStatus.Unavailable;

            return new ProductSummaryDto(
                prod.Id,
                prod.Slug,
                prod.NameVi,
                prod.NameEn,
                prod.Category.Slug,
                prod.Occasion?.Slug,
                prod.Kind,
                prod.IsPublished,
                prod.PrimaryImageUrl,
                minPrice,
                bestStatus);
        }).ToList();

        return PaginationHelper.Create(items, p, ps, total);
    }

    public async Task<ProductDetailDto> GetProductBySlugAsync(string slug, bool includeUnpublished, CancellationToken ct)
    {
        var prod = await _db.Products
            .Include(x => x.Category)
            .Include(x => x.Occasion)
            .Include(x => x.Variants)
            .FirstOrDefaultAsync(x => x.Slug == slug, ct)
            ?? throw new KeyNotFoundException("Product not found.");

        if (!includeUnpublished && (!prod.IsPublished || prod.IsDiscontinued))
        {
            throw new KeyNotFoundException("Product not found.");
        }

        return ToDetailDto(prod);
    }

    // --- Seller Catalog & Inventory Management ---
    public async Task<ProductDetailDto> CreateProductAsync(string sellerId, CreateProductRequest req, CancellationToken ct)
    {
        if (await _db.Products.AnyAsync(p => p.Slug == req.Slug.Trim(), ct))
        {
            throw new DomainException("DUPLICATE_SLUG", "Product slug already exists.", StatusCodes.Status409Conflict);
        }

        var category = await _db.Categories.FindAsync(new object[] { req.CategoryId }, ct)
            ?? throw new KeyNotFoundException("Category not found.");

        var prod = new Product
        {
            Slug = req.Slug.Trim(),
            NameVi = req.NameVi.Trim(),
            NameEn = req.NameEn.Trim(),
            DescriptionVi = req.DescriptionVi.Trim(),
            DescriptionEn = req.DescriptionEn.Trim(),
            CategoryId = category.Id,
            OccasionId = req.OccasionId,
            Kind = req.Kind,
            IsPublished = req.IsPublished
        };

        foreach (var v in req.Variants)
        {
            prod.Variants.Add(new ProductVariant
            {
                Sku = v.Sku.Trim().ToUpperInvariant(),
                NameVi = v.NameVi.Trim(),
                NameEn = v.NameEn.Trim(),
                PriceVnd = v.PriceVnd,
                OnHandQty = v.OnHandQty,
                AllowBackorder = v.AllowBackorder,
                BackorderCapacityLimit = v.BackorderCapacityLimit,
                EstimatedLeadTimeDays = v.EstimatedLeadTimeDays,
                PackingProfileId = v.PackingProfileId
            });
        }

        _db.Products.Add(prod);
        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = sellerId,
            ActorRole = AppRoles.Seller,
            EntityType = "Product",
            EntityId = prod.Id.ToString(),
            Action = "CreateProduct",
            DetailsJson = JsonSerializer.Serialize(new { prod.Slug, VariantCount = prod.Variants.Count })
        });
        await _db.SaveChangesAsync(ct);

        return await GetProductBySlugAsync(prod.Slug, includeUnpublished: true, ct);
    }

    public async Task<ProductVariantDto> AdjustInventoryAsync(string sellerId, Guid variantId, AdjustInventoryRequest req, CancellationToken ct)
    {
        var variant = await _db.ProductVariants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == variantId, ct)
            ?? throw new KeyNotFoundException("Variant not found.");

        var newOnHand = variant.OnHandQty + req.OnHandDelta;
        if (newOnHand < variant.ReservedQty)
        {
            throw new DomainException("NEGATIVE_AVAILABLE_STOCK", $"Cannot reduce on-hand stock below active reservations ({variant.ReservedQty}).");
        }

        variant.OnHandQty = newOnHand;
        if (req.AllowBackorder.HasValue) variant.AllowBackorder = req.AllowBackorder.Value;
        if (req.BackorderCapacityLimit.HasValue) variant.BackorderCapacityLimit = req.BackorderCapacityLimit.Value;
        if (req.PriceVnd.HasValue) variant.PriceVnd = req.PriceVnd.Value;

        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = sellerId,
            ActorRole = AppRoles.Seller,
            EntityType = "ProductVariant",
            EntityId = variant.Id.ToString(),
            Action = "AdjustInventory",
            DetailsJson = JsonSerializer.Serialize(new { req.OnHandDelta, variant.OnHandQty, variant.PriceVnd, req.Reason })
        });
        await _db.SaveChangesAsync(ct);

        return ToVariantDto(variant);
    }

    // --- Custom Design Requests (Private Account-Scoped) ---
    public async Task<CustomRequestDetailDto> CreateCustomRequestAsync(string customerId, CreateCustomRequestDto req, CancellationToken ct)
    {
        var entity = new CustomDesignRequest
        {
            CustomerId = customerId,
            Title = req.Title.Trim(),
            BriefDescription = req.BriefDescription.Trim(),
            TargetBudgetVnd = req.TargetBudgetVnd,
            DesiredDate = req.DesiredDate,
            Status = CustomRequestStatus.Submitted
        };
        _db.CustomDesignRequests.Add(entity);
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<IReadOnlyList<CustomRequestDetailDto>> ListCustomRequestsAsync(string userId, string role, CancellationToken ct)
    {
        var q = _db.CustomDesignRequests
            .Include(r => r.Messages)
            .Include(r => r.Revisions)
            .Include(r => r.Quotes)
            .Include(r => r.Proofs)
            .Include(r => r.CommercializationConsent)
            .AsQueryable();

        if (role == AppRoles.Customer)
        {
            q = q.Where(r => r.CustomerId == userId);
        }
        else if (role != AppRoles.Seller)
        {
            throw new UnauthorizedAccessException("Custom design threads are private to the owning Customer and Seller.");
        }

        var list = await q.OrderByDescending(r => r.UpdatedAtUtc).ToListAsync(ct);
        return list.Select(ToCustomDto).ToList();
    }

    public async Task<CustomRequestDetailDto> GetCustomRequestAsync(Guid requestId, string userId, string role, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, userId, role, ct);
        return ToCustomDto(entity);
    }

    public async Task<CustomDesignMessageDto> AddCustomMessageAsync(Guid requestId, string userId, string role, SendCustomMessageRequest req, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, userId, role, ct);
        var msg = new CustomDesignMessage
        {
            CustomRequestId = entity.Id,
            SenderUserId = userId,
            SenderRole = role,
            Body = req.Body.Trim(),
            AttachmentMediaId = req.AttachmentMediaId
        };
        _db.CustomDesignMessages.Add(msg);
        entity.Messages.Add(msg);
        if (entity.Status == CustomRequestStatus.Submitted) entity.Status = CustomRequestStatus.InDiscussion;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(ct);

        var dto = new CustomDesignMessageDto(msg.Id, msg.SenderUserId, msg.SenderRole, msg.Body, msg.AttachmentMediaId, msg.SentAtUtc);
        await _hub.Clients.Group($"custom:{entity.Id}").SendAsync("CustomMessageReceived", dto, ct);
        return dto;
    }

    public async Task<CustomDesignRevisionDto> ProposeDesignRevisionAsync(Guid requestId, string sellerId, ProposeDesignRevisionRequest req, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        var nextVersion = entity.Revisions.Count + 1;
        var rev = new CustomDesignRevision
        {
            CustomRequestId = entity.Id,
            VersionNumber = nextVersion,
            Summary = req.Summary.Trim(),
            PreviewMediaId = req.PreviewMediaId
        };
        _db.CustomDesignRevisions.Add(rev);
        entity.Revisions.Add(rev);
        entity.Status = CustomRequestStatus.DesignProposed;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        return new CustomDesignRevisionDto(rev.Id, rev.VersionNumber, rev.Summary, rev.PreviewMediaId, rev.IsApprovedByCustomer, rev.ApprovedAtUtc);
    }

    public async Task<CustomRequestDetailDto> ApproveDesignRevisionAsync(Guid requestId, Guid revisionId, string customerId, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var rev = entity.Revisions.FirstOrDefault(r => r.Id == revisionId)
            ?? throw new KeyNotFoundException("Design revision not found.");
        rev.IsApprovedByCustomer = true;
        rev.ApprovedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = CustomRequestStatus.DesignApproved;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<CustomQuoteDto> CreateCustomQuoteAsync(Guid requestId, string sellerId, CreateCustomQuoteRequest req, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        if (req.DepositRequiredVnd > req.ItemPriceVnd)
        {
            throw new DomainException("INVALID_DEPOSIT", "Deposit cannot exceed item price.");
        }

        var quote = new CustomQuote
        {
            CustomRequestId = entity.Id,
            VersionNumber = entity.Quotes.Count + 1,
            ItemPriceVnd = req.ItemPriceVnd,
            EstimatedShippingVnd = req.EstimatedShippingVnd,
            DepositRequiredVnd = req.DepositRequiredVnd,
            EstimatedLeadTimeDays = req.EstimatedLeadTimeDays,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(req.ValidDays)
        };
        _db.CustomQuotes.Add(quote);
        entity.Quotes.Add(quote);
        entity.Status = CustomRequestStatus.Quoted;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        return new CustomQuoteDto(quote.Id, quote.VersionNumber, quote.ItemPriceVnd, quote.EstimatedShippingVnd,
            quote.DepositRequiredVnd, quote.EstimatedLeadTimeDays, quote.ExpiresAtUtc, quote.IsAcceptedByCustomer, quote.AcceptedAtUtc);
    }

    public async Task<CustomRequestDetailDto> AcceptCustomQuoteAsync(Guid requestId, Guid quoteId, string customerId, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var quote = entity.Quotes.FirstOrDefault(q => q.Id == quoteId)
            ?? throw new KeyNotFoundException("Quote not found.");
        if (quote.ExpiresAtUtc < DateTimeOffset.UtcNow)
        {
            throw new DomainException("QUOTE_EXPIRED", "This custom quote has expired.");
        }

        quote.IsAcceptedByCustomer = true;
        quote.AcceptedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = CustomRequestStatus.QuoteAccepted;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<FinishedProofDto> SubmitFinishedProofAsync(Guid requestId, string sellerId, SubmitFinishedProofRequest req, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        var proof = new FinishedProductProof
        {
            CustomRequestId = entity.Id,
            VersionNumber = entity.Proofs.Count + 1,
            Notes = req.Notes.Trim(),
            ProofMediaId = req.ProofMediaId
        };
        _db.FinishedProductProofs.Add(proof);
        entity.Proofs.Add(proof);
        entity.Status = CustomRequestStatus.ProofSubmitted;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        return new FinishedProofDto(proof.Id, proof.VersionNumber, proof.Notes, proof.ProofMediaId, proof.IsApprovedByCustomer, proof.ApprovedAtUtc);
    }

    public async Task<CustomRequestDetailDto> ApproveFinishedProofAsync(Guid requestId, Guid proofId, string customerId, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var proof = entity.Proofs.FirstOrDefault(p => p.Id == proofId)
            ?? throw new KeyNotFoundException("Finished proof not found.");
        proof.IsApprovedByCustomer = true;
        proof.ApprovedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = CustomRequestStatus.ProofApproved;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<CustomRequestDetailDto> RequestCommercializationConsentAsync(Guid requestId, string sellerId, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        if (entity.CommercializationConsent is null)
        {
            var consent = new CommercializationConsent { CustomRequestId = entity.Id };
            _db.CommercializationConsents.Add(consent);
            entity.CommercializationConsent = consent;
        }
        entity.CommercializationConsent.SellerRequested = true;
        entity.CommercializationConsent.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<CustomRequestDetailDto> RespondCommercializationConsentAsync(Guid requestId, string customerId, CommercializationConsentRequest req, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        if (entity.CommercializationConsent is null)
        {
            var consent = new CommercializationConsent { CustomRequestId = entity.Id };
            _db.CommercializationConsents.Add(consent);
            entity.CommercializationConsent = consent;
        }
        entity.CommercializationConsent.CustomerGranted = req.Granted;
        entity.CommercializationConsent.ScopeNotes = req.ScopeNotes?.Trim();
        entity.CommercializationConsent.RespondedAtUtc = DateTimeOffset.UtcNow;
        entity.CommercializationConsent.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    private async Task<CustomDesignRequest> LoadAuthorizedCustomRequestAsync(Guid requestId, string userId, string role, CancellationToken ct)
    {
        var entity = await _db.CustomDesignRequests
            .Include(r => r.Messages)
            .Include(r => r.Revisions)
            .Include(r => r.Quotes)
            .Include(r => r.Proofs)
            .Include(r => r.CommercializationConsent)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");

        if (role == AppRoles.Seller)
        {
            return entity;
        }
        if (role == AppRoles.Customer && entity.CustomerId == userId)
        {
            return entity;
        }

        throw new UnauthorizedAccessException("You do not have access to this private custom design request.");
    }

    private static ProductVariantDto ToVariantDto(ProductVariant v) =>
        new(v.Id, v.Sku, v.NameVi, v.NameEn, v.PriceVnd,
            Math.Max(0, v.OnHandQty - v.ReservedQty),
            v.AllowBackorder,
            Math.Max(0, v.BackorderCapacityLimit - v.BackorderUsedQty),
            v.EstimatedLeadTimeDays,
            v.ComputeAvailability());

    private static ProductDetailDto ToDetailDto(Product p) =>
        new(p.Id, p.Slug, p.NameVi, p.NameEn, p.DescriptionVi, p.DescriptionEn,
            new CategoryDto(p.Category.Id, p.Category.Slug, p.Category.NameVi, p.Category.NameEn),
            p.Occasion is null ? null : new OccasionDto(p.Occasion.Id, p.Occasion.Slug, p.Occasion.NameVi, p.Occasion.NameEn, p.Occasion.DisplayOrder),
            p.Kind, p.IsPublished, p.PrimaryImageUrl,
            p.Variants.Where(v => v.IsActive).OrderBy(v => v.PriceVnd).Select(ToVariantDto).ToList());

    private static CustomRequestDetailDto ToCustomDto(CustomDesignRequest r) =>
        new(r.Id, r.CustomerId, r.Title, r.BriefDescription, r.TargetBudgetVnd, r.DesiredDate,
            r.Status, r.ConvertedOrderId,
            r.CommercializationConsent?.SellerRequested ?? false,
            r.CommercializationConsent?.CustomerGranted,
            r.CreatedAtUtc,
            r.Messages.OrderBy(m => m.SentAtUtc).Select(m => new CustomDesignMessageDto(m.Id, m.SenderUserId, m.SenderRole, m.Body, m.AttachmentMediaId, m.SentAtUtc)).ToList(),
            r.Revisions.OrderBy(v => v.VersionNumber).Select(v => new CustomDesignRevisionDto(v.Id, v.VersionNumber, v.Summary, v.PreviewMediaId, v.IsApprovedByCustomer, v.ApprovedAtUtc)).ToList(),
            r.Quotes.OrderBy(q => q.VersionNumber).Select(q => new CustomQuoteDto(q.Id, q.VersionNumber, q.ItemPriceVnd, q.EstimatedShippingVnd, q.DepositRequiredVnd, q.EstimatedLeadTimeDays, q.ExpiresAtUtc, q.IsAcceptedByCustomer, q.AcceptedAtUtc)).ToList(),
            r.Proofs.OrderBy(p => p.VersionNumber).Select(p => new FinishedProofDto(p.Id, p.VersionNumber, p.Notes, p.ProofMediaId, p.IsApprovedByCustomer, p.ApprovedAtUtc)).ToList());
}
