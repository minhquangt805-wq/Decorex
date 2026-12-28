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

    public async Task<IReadOnlyList<RecipientGroupDto>> GetRecipientGroupsAsync(CancellationToken ct) =>
        await _db.RecipientGroups.Where(r => r.IsActive)
            .OrderBy(r => r.DisplayOrder)
            .Select(r => new RecipientGroupDto(r.Id, r.Slug, r.NameVi, r.NameEn, r.DisplayOrder))
            .ToListAsync(ct);

    public async Task<RecipientGroupDto> UpsertRecipientGroupAsync(Guid? id, UpsertRecipientGroupRequest req, CancellationToken ct)
    {
        var rec = id.HasValue ? await _db.RecipientGroups.FindAsync(new object[] { id.Value }, ct) : null;
        if (rec is null)
        {
            rec = new RecipientGroup { Slug = req.Slug.Trim().ToLowerInvariant() };
            _db.RecipientGroups.Add(rec);
        }
        rec.NameVi = req.NameVi.Trim();
        rec.NameEn = req.NameEn.Trim();
        rec.DisplayOrder = req.DisplayOrder;
        rec.IsActive = req.IsActive;
        await _db.SaveChangesAsync(ct);
        return new RecipientGroupDto(rec.Id, rec.Slug, rec.NameVi, rec.NameEn, rec.DisplayOrder);
    }

    public async Task<PagedResult<ProductSummaryDto>> SearchProductsAsync(
        string? search,
        string? categorySlug,
        string? occasionSlug,
        string? sortBy,
        bool includeUnpublished,
        int page,
        int pageSize,
        CancellationToken ct,
        string? occasionsCsv = null,
        string? recipientsCsv = null,
        string? colorsCsv = null,
        string? sizesCsv = null,
        long? minPriceVnd = null,
        long? maxPriceVnd = null,
        string? availabilityCsv = null,
        string? showroomStock = null)
    {
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var q = _db.Products
            .Include(x => x.Category)
            .Include(x => x.Occasion)
            .Include(x => x.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(x => x.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .Include(x => x.Variants)
            .AsQueryable();

        if (!includeUnpublished)
        {
            q = q.Where(x => x.IsPublished && !x.IsDiscontinued);
        }

        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var catSlug = categorySlug.Trim().ToLowerInvariant();
            q = q.Where(x => x.Category.Slug.ToLower() == catSlug);
        }

        // Multi-occasion OR filter (supports both legacy `occasion` and new comma-separated `occasions`)
        var occList = ParseCsvLower(occasionsCsv);
        if (!string.IsNullOrWhiteSpace(occasionSlug)) occList.Add(occasionSlug.Trim().ToLowerInvariant());
        if (occList.Count > 0)
        {
            q = q.Where(x =>
                (x.Occasion != null && occList.Contains(x.Occasion.Slug.ToLower())) ||
                x.ProductOccasions.Any(po => occList.Contains(po.Occasion.Slug.ToLower())));
        }

        // Multi-recipient OR filter
        var recList = ParseCsvLower(recipientsCsv);
        if (recList.Count > 0)
        {
            q = q.Where(x => x.ProductRecipients.Any(pr => recList.Contains(pr.RecipientGroup.Slug.ToLower())));
        }

        // Accent-insensitive search (C03 / B)
        if (!string.IsNullOrWhiteSpace(search))
        {
            var norm = TextNormalizer.NormalizeSearch(search);
            var raw = search.Trim().ToLowerInvariant();
            q = q.Where(x =>
                x.NormalizedSearchText.Contains(norm) ||
                x.NameVi.ToLower().Contains(raw) ||
                x.NameEn.ToLower().Contains(raw) ||
                x.Slug.ToLower().Contains(raw) ||
                x.Variants.Any(v => v.IsActive && v.Sku.ToLower().Contains(raw)));
        }

        // Showroom physical stock is distinct from fulfillment availability. Omit it for legacy catalog/custom searches.
        var showroom = showroomStock?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(showroom) && showroom is not ("all" or "instock" or "outofstock"))
            throw new DomainException("INVALID_SHOWROOM_STOCK", "showroomStock must be all, inStock, or outOfStock.", StatusCodes.Status400BadRequest);
        if (!string.IsNullOrEmpty(showroom))
        {
            q = q.Where(x => x.Kind != ProductKind.CustomTemplate && x.Variants.Any(v => v.IsActive));
            if (showroom == "outofstock")
                q = q.Where(x => !x.Variants.Any(v => v.IsActive && (v.OnHandQty - v.ReservedQty - v.CommittedQty) > 0));
        }
        var showroomInStock = showroom == "instock";

        // Same-Variant DB Filter (C03 / G13): ALL supplied variant-level filters (color, size, price, availability)
        // MUST match on the SAME active ProductVariant BEFORE pagination! (OR within group, AND across groups).
        // NO rating filter, NO lead-time filter.
        var colorList = ParseCsvLower(colorsCsv);
        var sizeList = ParseCsvLower(sizesCsv);
        var availList = ParseCsvLower(availabilityCsv);
        var hasVariantFilter = showroomInStock || colorList.Count > 0 || sizeList.Count > 0 || minPriceVnd.HasValue || maxPriceVnd.HasValue || availList.Count > 0;
        if (hasVariantFilter)
        {
            var wantInStock = availList.Contains("instock");
            var wantMadeToOrder = availList.Contains("madetoorder");
            var wantCustom = availList.Contains("customdesign");
            var wantUnavailable = availList.Contains("unavailable");
            var filterAvail = availList.Count > 0;

            q = q.Where(x => x.Variants.Any(v =>
                v.IsActive &&
                (!showroomInStock || (v.OnHandQty - v.ReservedQty - v.CommittedQty) > 0) &&
                (colorList.Count == 0 || (v.ColorCode != null && colorList.Contains(v.ColorCode.ToLower()))) &&
                (sizeList.Count == 0 || (v.SizeCode != null && sizeList.Contains(v.SizeCode.ToLower()))) &&
                (!minPriceVnd.HasValue || v.PriceVnd >= minPriceVnd.Value) &&
                (!maxPriceVnd.HasValue || v.PriceVnd <= maxPriceVnd.Value) &&
                (!filterAvail ||
                    (wantCustom && x.Kind == ProductKind.CustomTemplate) ||
                    (wantInStock && x.Kind != ProductKind.CustomTemplate && (v.OnHandQty - v.ReservedQty - v.CommittedQty) > 0) ||
                    (wantMadeToOrder && x.Kind != ProductKind.CustomTemplate && (v.OnHandQty - v.ReservedQty - v.CommittedQty) <= 0 && v.AllowBackorder && (v.BackorderCapacityLimit - v.BackorderUsedQty) > 0) ||
                    (wantUnavailable && x.Kind != ProductKind.CustomTemplate && (v.OnHandQty - v.ReservedQty - v.CommittedQty) <= 0 && (!v.AllowBackorder || (v.BackorderCapacityLimit - v.BackorderUsedQty) <= 0)))));
        }

        q = sortBy?.ToLowerInvariant() switch
        {
            // Both directions sort by the same displayed ProductSummaryDto.MinPriceVnd, not the highest option.
            // Equal displayed prices have a stable tie-breaker before pagination; inactive variants are excluded.
            "price_asc" => q.OrderBy(x => x.Variants.Where(v => v.IsActive).Min(v => (long?)v.PriceVnd) ?? 0).ThenBy(x => x.Id),
            "price_desc" => q.OrderByDescending(x => x.Variants.Where(v => v.IsActive).Min(v => (long?)v.PriceVnd) ?? 0).ThenBy(x => x.Id),
            "oldest" => q.OrderBy(x => x.CreatedAtUtc),
            _ => q.OrderByDescending(x => x.CreatedAtUtc)
        };

        var total = await q.CountAsync(ct);
        var rows = await q.Skip((p - 1) * ps).Take(ps).ToListAsync(ct);

        var items = rows.Select(ToPublicProductSummary).ToList();
        return PaginationHelper.Create(items, p, ps, total);
    }

    /// <summary>
    /// Lifetime retained units from delivered/completed ordinary order lines. Count across variants;
    /// deduct confirmed/financially settled returns and returned exchange units. Replacement dispatch
    /// is not an independent sale. No rankings for zero sales, unpublished/discontinued products,
    /// custom templates, or products without active variants. Stable GUID tie-breaker.
    /// </summary>
    public async Task<IReadOnlyList<BestSellerDto>> GetBestSellersAsync(CancellationToken ct)
    {
        var sales =
            from item in _db.OrderItems.AsNoTracking()
            join order in _db.Orders.AsNoTracking() on item.OrderId equals order.Id
            join variant in _db.ProductVariants.AsNoTracking() on item.VariantId equals (Guid?)variant.Id
            join product in _db.Products.AsNoTracking() on variant.ProductId equals product.Id
            where (order.Status == OrderStatus.Delivered || order.Status == OrderStatus.Completed)
                && !item.IsCustom && item.Quantity > 0
                && product.IsPublished && !product.IsDiscontinued && product.Kind != ProductKind.CustomTemplate
                && product.Variants.Any(v => v.IsActive)
                // Real store does not run simulation adapters; also reject simulated paid sales defensively.
                && !_db.PaymentTransactions.Any(t => t.OrderId == order.Id && t.IsSimulated && t.Status == PaymentTransactionStatus.Verified)
                && !(from obligation in _db.PaymentObligations
                     join allocation in _db.PaymentAllocations on obligation.Id equals allocation.PaymentObligationId
                     join payment in _db.PaymentTransactions on allocation.PaymentTransactionId equals payment.Id
                     where obligation.OrderId == order.Id && payment.IsSimulated && payment.Status == PaymentTransactionStatus.Verified
                     select allocation.Id).Any()
            let returned = _db.AfterSalesCases.Where(c => c.OrderId == order.Id && c.OrderItemId == item.Id
                && (c.Type == AfterSalesType.Return || c.Type == AfterSalesType.Exchange)
                && c.AffectedQty > 0 && c.Status != AfterSalesStatus.Rejected
                && (c.StockRestored || (c.ReturnReceivedAtUtc.HasValue && c.InspectionPassed)
                    || (c.Type == AfterSalesType.Return && _db.RefundRecords.Any(r => r.AfterSalesCaseId == c.Id
                         && (r.Status == RefundStatus.Executed || r.Status == RefundStatus.Reconciled)))))
                .Sum(c => (long?)c.AffectedQty) ?? 0L
            let retained = (long)item.Quantity - returned
            where retained > 0
            group retained by product.Id into productSales
            select new { ProductId = productSales.Key, SoldQuantity = productSales.Sum() };

        var top = await sales.OrderByDescending(x => x.SoldQuantity).ThenBy(x => x.ProductId).Take(3).ToListAsync(ct);
        if (top.Count == 0) return Array.Empty<BestSellerDto>();
        var ids = top.Select(x => x.ProductId).ToArray();
        var products = await _db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id) && p.IsPublished && !p.IsDiscontinued && p.Kind != ProductKind.CustomTemplate && p.Variants.Any(v => v.IsActive))
            .Include(p => p.Category).Include(p => p.Occasion)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .Include(p => p.Variants).ToDictionaryAsync(p => p.Id, ct);

        return top.Where(x => products.ContainsKey(x.ProductId))
            .Select((x, index) => new BestSellerDto(index + 1, x.SoldQuantity, ToPublicProductSummary(products[x.ProductId])))
            .ToList();
    }

    private static ProductSummaryDto ToPublicProductSummary(Product prod)
    {
        var activeVariants = prod.Variants.Where(v => v.IsActive).ToList();
        var minPrice = activeVariants.Count > 0 ? activeVariants.Min(v => v.PriceVnd) : 0;
        var bestStatus = prod.Kind == ProductKind.CustomTemplate
            ? ProductAvailabilityStatus.CustomDesign
            : activeVariants.Any(v => v.ComputeAvailability() == ProductAvailabilityStatus.InStock)
                ? ProductAvailabilityStatus.InStock
                : activeVariants.Any(v => v.ComputeAvailability() == ProductAvailabilityStatus.MadeToOrder)
                    ? ProductAvailabilityStatus.MadeToOrder
                    : ProductAvailabilityStatus.Unavailable;

        var occSlugs = prod.ProductOccasions.Select(po => po.Occasion.Slug).Distinct().ToList();
        if (prod.Occasion is not null && !occSlugs.Contains(prod.Occasion.Slug)) occSlugs.Insert(0, prod.Occasion.Slug);
        var recSlugs = prod.ProductRecipients.Select(pr => pr.RecipientGroup.Slug).Distinct().ToList();

        return new ProductSummaryDto(
            prod.Id,
            prod.Slug,
            prod.NameVi,
            prod.NameEn,
            prod.Category.Slug,
            prod.Occasion?.Slug ?? occSlugs.FirstOrDefault(),
            prod.Kind,
            prod.IsPublished,
            prod.PrimaryImageUrl,
            minPrice,
            bestStatus,
            occSlugs,
            recSlugs);
    }

    public async Task<CatalogFacetsDto> GetCatalogFacetsAsync(CancellationToken ct)
    {
        var products = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Occasion)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .Include(p => p.Variants)
            .Where(p => p.IsPublished && !p.IsDiscontinued)
            .ToListAsync(ct);

        var categories = products.GroupBy(p => p.Category.Slug)
            .Select(g => new FacetOptionDto(g.Key, g.First().Category.NameVi, g.First().Category.NameEn, g.Count()))
            .OrderBy(x => x.NameVi).ToList();

        var occMap = new Dictionary<string, (string Vi, string En, HashSet<Guid> Prods)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in products)
        {
            foreach (var o in p.ProductOccasions.Select(x => x.Occasion).Concat(p.Occasion is null ? Array.Empty<Occasion>() : new[] { p.Occasion }))
            {
                if (!occMap.TryGetValue(o.Slug, out var entry)) occMap[o.Slug] = entry = (o.NameVi, o.NameEn, new HashSet<Guid>());
                entry.Prods.Add(p.Id);
            }
        }
        var occasions = occMap.Select(kv => new FacetOptionDto(kv.Key, kv.Value.Vi, kv.Value.En, kv.Value.Prods.Count)).OrderBy(x => x.NameVi).ToList();

        var recMap = new Dictionary<string, (string Vi, string En, HashSet<Guid> Prods)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in products)
        {
            foreach (var r in p.ProductRecipients.Select(x => x.RecipientGroup))
            {
                if (!recMap.TryGetValue(r.Slug, out var entry)) recMap[r.Slug] = entry = (r.NameVi, r.NameEn, new HashSet<Guid>());
                entry.Prods.Add(p.Id);
            }
        }
        var recipients = recMap.Select(kv => new FacetOptionDto(kv.Key, kv.Value.Vi, kv.Value.En, kv.Value.Prods.Count)).OrderBy(x => x.NameVi).ToList();

        var colorMap = new Dictionary<string, (string Vi, string En, HashSet<Guid> Prods)>(StringComparer.OrdinalIgnoreCase);
        var sizeMap = new Dictionary<string, (string Vi, string En, HashSet<Guid> Prods)>(StringComparer.OrdinalIgnoreCase);
        var avails = new HashSet<string>();
        long minPrice = long.MaxValue, maxPrice = 0;

        foreach (var p in products)
        {
            foreach (var v in p.Variants.Where(x => x.IsActive))
            {
                if (v.PriceVnd < minPrice) minPrice = v.PriceVnd;
                if (v.PriceVnd > maxPrice) maxPrice = v.PriceVnd;
                avails.Add(v.ComputeAvailability().ToString());
                if (!string.IsNullOrWhiteSpace(v.ColorCode))
                {
                    if (!colorMap.TryGetValue(v.ColorCode, out var ce)) colorMap[v.ColorCode] = ce = (v.ColorNameVi ?? v.ColorCode, v.ColorNameEn ?? v.ColorCode, new HashSet<Guid>());
                    ce.Prods.Add(p.Id);
                }
                if (!string.IsNullOrWhiteSpace(v.SizeCode))
                {
                    if (!sizeMap.TryGetValue(v.SizeCode, out var se)) sizeMap[v.SizeCode] = se = (v.SizeNameVi ?? v.SizeCode, v.SizeNameEn ?? v.SizeCode, new HashSet<Guid>());
                    se.Prods.Add(p.Id);
                }
            }
        }

        return new CatalogFacetsDto(
            categories, occasions, recipients,
            colorMap.Select(kv => new FacetOptionDto(kv.Key, kv.Value.Vi, kv.Value.En, kv.Value.Prods.Count)).OrderBy(x => x.NameVi).ToList(),
            sizeMap.Select(kv => new FacetOptionDto(kv.Key, kv.Value.Vi, kv.Value.En, kv.Value.Prods.Count)).OrderBy(x => x.Code).ToList(),
            avails.OrderBy(x => x).ToList(),
            minPrice == long.MaxValue ? 0 : minPrice,
            maxPrice);
    }

    public async Task<ProductDetailDto> GetProductBySlugAsync(string slug, bool includeUnpublished, CancellationToken ct)
    {
        var prod = await _db.Products
            .Include(x => x.Category)
            .Include(x => x.Occasion)
            .Include(x => x.Images)
            .Include(x => x.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(x => x.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .Include(x => x.Variants)
            .FirstOrDefaultAsync(x => x.Slug == slug, ct)
            ?? throw new KeyNotFoundException("Product not found.");

        if (!includeUnpublished && (!prod.IsPublished || prod.IsDiscontinued))
        {
            throw new KeyNotFoundException("Product not found.");
        }

        return ToDetailDto(prod);
    }

    public async Task<ProductDetailDto> UpdateProductGalleryAsync(Guid productId, string sellerId, UpdateProductGalleryRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var prod = await _db.Products.Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");

        if (req.Images.Count > 30) throw new DomainException("GALLERY_LIMIT", "Limit the product gallery to 30 images.");
        if (prod.IsPublished && req.Images.Count == 0) throw new DomainException("PUBLISHED_GALLERY_EMPTY", "Hide the product before removing its last image.", StatusCodes.Status409Conflict);
        foreach (var img in req.Images.Where(i => i.MediaId.HasValue))
        {
            var media = await _db.PrivateMediaAssets.SingleOrDefaultAsync(m => m.Id == img.MediaId!.Value, ct);
            if (media is null || media.Scope != MediaAccessScope.PublicCatalog ||
                (media.RelatedEntityId.HasValue && media.RelatedEntityId.Value != productId) ||
                !string.Equals(img.ImageUrl.Trim(), $"/api/v1/media/{media.Id}", StringComparison.OrdinalIgnoreCase))
                throw new DomainException("INVALID_GALLERY_MEDIA", "Only verified public catalog media belonging to this product may be used.");
        }
        _db.ProductImages.RemoveRange(prod.Images);
        var ordered = req.Images.OrderBy(i => i.DisplayOrder).ToList();
        var coverSet = false;
        var anyCover = ordered.Any(i => i.IsCover);
        foreach (var (img, idx) in ordered.Select((x, i) => (x, i)))
        {
            var isCover = (img.IsCover || (!anyCover && idx == 0)) && !coverSet;
            if (isCover) coverSet = true;
            _db.ProductImages.Add(new ProductImage
            {
                ProductId = prod.Id,
                MediaId = img.MediaId,
                ImageUrl = img.ImageUrl.Trim(),
                AltTextVi = img.AltTextVi.Trim(),
                AltTextEn = img.AltTextEn.Trim(),
                DisplayOrder = idx,
                IsCover = isCover
            });
        }
        var coverUrl = ordered.FirstOrDefault(x => x.IsCover)?.ImageUrl ?? ordered.FirstOrDefault()?.ImageUrl;
        prod.PrimaryImageUrl = string.IsNullOrWhiteSpace(coverUrl) ? null : coverUrl.Trim();
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetProductBySlugAsync(prod.Slug, includeUnpublished: true, ct);
    }

    public async Task<ProductDetailDto> UpdateProductTagsAsync(Guid productId, string sellerId, UpdateProductTagsRequest req, CancellationToken ct)
    {
        var prod = await _db.Products
            .Include(p => p.ProductOccasions)
            .Include(p => p.ProductRecipients)
            .FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");

        if (req.OccasionIds is not null)
        {
            var distinctOccIds = await ValidateAndResolveOccasionIdsAsync(null, req.OccasionIds, ct);
            _db.ProductOccasions.RemoveRange(prod.ProductOccasions);
            foreach (var oid in distinctOccIds)
            {
                _db.ProductOccasions.Add(new ProductOccasion { ProductId = prod.Id, OccasionId = oid });
            }
            // Coherent nullable legacy pointer: empty list clears OccasionId to null (never preserves stale pointer or Guid.Empty!)
            prod.OccasionId = distinctOccIds.Count > 0 ? distinctOccIds[0] : null;
        }

        if (req.RecipientGroupIds is not null)
        {
            var distinctRecIds = await ValidateAndResolveRecipientGroupIdsAsync(req.RecipientGroupIds, ct);
            _db.ProductRecipients.RemoveRange(prod.ProductRecipients);
            foreach (var rid in distinctRecIds)
            {
                _db.ProductRecipients.Add(new ProductRecipient { ProductId = prod.Id, RecipientGroupId = rid });
            }
        }


        await _db.SaveChangesAsync(ct);
        return await GetProductBySlugAsync(prod.Slug, includeUnpublished: true, ct);
    }

    private async Task<List<Guid>> ValidateAndResolveOccasionIdsAsync(Guid? legacyOccasionId, IEnumerable<Guid>? occasionIds, CancellationToken ct)
    {
        var ordered = new List<Guid>();
        if (legacyOccasionId.HasValue)
        {
            if (legacyOccasionId.Value == Guid.Empty)
                throw new DomainException("INVALID_OCCASION", "OccasionId cannot be an empty GUID.", StatusCodes.Status400BadRequest);
            ordered.Add(legacyOccasionId.Value);
        }

        if (occasionIds is not null)
        {
            foreach (var oid in occasionIds)
            {
                if (oid == Guid.Empty)
                    throw new DomainException("INVALID_OCCASION", "OccasionIds cannot contain an empty GUID.", StatusCodes.Status400BadRequest);
                if (!ordered.Contains(oid))
                    ordered.Add(oid);
            }
        }

        if (ordered.Count > 0)
        {
            var existingCount = await _db.Occasions.CountAsync(o => ordered.Contains(o.Id), ct);
            if (existingCount != ordered.Count)
            {
                throw new DomainException("INVALID_OCCASION", "One or more specified occasion IDs do not exist.", StatusCodes.Status400BadRequest);
            }
        }

        return ordered;
    }

    private async Task<List<Guid>> ValidateAndResolveRecipientGroupIdsAsync(IEnumerable<Guid>? recipientGroupIds, CancellationToken ct)
    {
        var ordered = new List<Guid>();
        if (recipientGroupIds is not null)
        {
            foreach (var rid in recipientGroupIds)
            {
                if (rid == Guid.Empty)
                    throw new DomainException("INVALID_RECIPIENT_GROUP", "RecipientGroupIds cannot contain an empty GUID.", StatusCodes.Status400BadRequest);
                if (!ordered.Contains(rid))
                    ordered.Add(rid);
            }
        }

        if (ordered.Count > 0)
        {
            var existingCount = await _db.RecipientGroups.CountAsync(r => ordered.Contains(r.Id), ct);
            if (existingCount != ordered.Count)
            {
                throw new DomainException("INVALID_RECIPIENT_GROUP", "One or more specified recipient group IDs do not exist.", StatusCodes.Status400BadRequest);
            }
        }

        return ordered;
    }

    // --- Seller Catalog & Inventory Management ---
    public async Task<ProductDetailDto> CreateProductAsync(string sellerId, CreateProductRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        if (req.IsPublished)
        {
            var settings = await _db.StoreSettings.FirstOrDefaultAsync(ct);
            var missing = new List<string>();
            if (settings is null || string.IsNullOrWhiteSpace(settings.StoreNameVi)) missing.Add("StoreProfile");
            if (settings is null || string.IsNullOrWhiteSpace(settings.PickupAddressLine) || string.IsNullOrWhiteSpace(settings.PickupProvinceCode) || string.IsNullOrWhiteSpace(settings.PickupWardCode)) missing.Add("StorePickupLocality");
            if (!req.Variants.Any(v => v.PriceVnd > 0)) missing.Add("ActivePricedVariant");
            if (missing.Count > 0) throw new PrerequisiteMissingException("Cannot publish until required store setup and active variants are present.", missing, "/seller/settings");
        }
        if (await _db.Products.AnyAsync(p => p.Slug == req.Slug.Trim(), ct))
        {
            throw new DomainException("DUPLICATE_SLUG", "Product slug already exists.", StatusCodes.Status409Conflict);
        }

        var category = await _db.Categories.FindAsync(new object[] { req.CategoryId }, ct)
            ?? throw new KeyNotFoundException("Category not found.");

        var skus = req.Variants.Select(v => v.Sku.Trim().ToUpperInvariant()).ToList();
        if (skus.Distinct().Count() != skus.Count || await _db.ProductVariants.AnyAsync(v=>skus.Contains(v.Sku),ct))
            throw new DomainException("DUPLICATE_SKU", "Each variant must have a unique SKU.", StatusCodes.Status409Conflict);
        foreach (var variant in req.Variants) ValidateDepositOverride(variant.DepositModeOverride,variant.DepositPercentOverride,variant.DepositFixedVndOverride,variant.PriceVnd);
        var packingIds = req.Variants.Where(v=>v.PackingProfileId.HasValue).Select(v=>v.PackingProfileId!.Value).Distinct().ToList();
        if (await _db.PackingProfiles.CountAsync(x=>packingIds.Contains(x.Id),ct)!=packingIds.Count)
            throw new DomainException("INVALID_PACKING_PROFILE", "A selected packing profile is not available.");

        var validatedOccIds = await ValidateAndResolveOccasionIdsAsync(req.OccasionId, req.OccasionIds, ct);
        var validatedRecIds = await ValidateAndResolveRecipientGroupIdsAsync(req.RecipientGroupIds, ct);

        var prod = new Product
        {
            Slug = req.Slug.Trim(),
            NameVi = req.NameVi.Trim(),
            NameEn = req.NameEn.Trim(),
            DescriptionVi = req.DescriptionVi.Trim(),
            DescriptionEn = req.DescriptionEn.Trim(),
            NormalizedSearchText = TextNormalizer.NormalizeSearch($"{req.NameVi} {req.NameEn} {req.Slug}"),
            CategoryId = category.Id,
            OccasionId = validatedOccIds.Count > 0 ? validatedOccIds[0] : null,
            Kind = req.Kind,
            IsPublished = req.IsPublished
        };

        foreach (var oid in validatedOccIds)
        {
            prod.ProductOccasions.Add(new ProductOccasion { OccasionId = oid });
        }

        foreach (var rid in validatedRecIds)
        {
            prod.ProductRecipients.Add(new ProductRecipient { RecipientGroupId = rid });
        }

        foreach (var v in req.Variants)
        {
            prod.Variants.Add(new ProductVariant
            {
                Sku = v.Sku.Trim().ToUpperInvariant(),
                NameVi = v.NameVi.Trim(),
                NameEn = v.NameEn.Trim(),
                ColorCode = v.ColorCode?.Trim().ToLowerInvariant(),
                ColorNameVi = v.ColorNameVi?.Trim(),
                ColorNameEn = v.ColorNameEn?.Trim(),
                SizeCode = v.SizeCode?.Trim().ToUpperInvariant(),
                SizeNameVi = v.SizeNameVi?.Trim(),
                SizeNameEn = v.SizeNameEn?.Trim(),
                PriceVnd = v.PriceVnd,
                OnHandQty = v.OnHandQty,
                AllowBackorder = v.AllowBackorder,
                BackorderCapacityLimit = v.BackorderCapacityLimit,
                EstimatedLeadTimeDays = v.EstimatedLeadTimeDays,
                DepositModeOverride = v.DepositModeOverride,
                DepositPercentOverride = v.DepositPercentOverride,
                DepositFixedVndOverride = v.DepositFixedVndOverride,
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
        await tx.CommitAsync(ct);

        return await GetProductBySlugAsync(prod.Slug, includeUnpublished: true, ct);
    }

    public static void ValidateDepositOverride(DepositCalculationMode? mode, int? percentage, long? fixedVnd, long priceVnd)
    {
        if (mode is null && (percentage.HasValue || fixedVnd.HasValue))
            throw new DomainException("INVALID_DEPOSIT", "Choose a deposit mode or inherit the store policy.");
        if (mode == DepositCalculationMode.Percentage && (!percentage.HasValue || fixedVnd.HasValue))
            throw new DomainException("INVALID_DEPOSIT", "Specify only the deposit percentage.");
        if (mode == DepositCalculationMode.FixedPerUnit && (!fixedVnd.HasValue || percentage.HasValue || fixedVnd > priceVnd))
            throw new DomainException("INVALID_DEPOSIT", "Specify only a fixed deposit not above the unit price.");
        if (mode.HasValue && mode is not (DepositCalculationMode.Percentage or DepositCalculationMode.FixedPerUnit))
            throw new DomainException("INVALID_DEPOSIT", "Unsupported deposit mode.");
    }

    private static string VariantFingerprint(ProductVariant v) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { v.Sku, v.NameVi, v.NameEn, v.PriceVnd, v.IsActive, v.AllowBackorder,
                v.BackorderCapacityLimit, v.EstimatedLeadTimeDays, v.LowStockThreshold, v.PackingProfileId,
                v.ColorCode, v.ColorNameVi, v.ColorNameEn, v.SizeCode, v.SizeNameVi, v.SizeNameEn,
                v.DepositModeOverride, v.DepositPercentOverride, v.DepositFixedVndOverride })))).ToLowerInvariant();

    private static VariantManagementDto ToManagedVariant(ProductVariant v) => new(ToVariantDto(v),
        v.IsActive, v.OnHandQty, v.ReservedQty, v.CommittedQty, v.BackorderUsedQty,
        v.BackorderCapacityLimit, v.LowStockThreshold, v.PackingProfileId, VariantFingerprint(v));

    public async Task<IReadOnlyList<VariantManagementDto>> ListVariantManagementAsync(Guid productId, CancellationToken ct)
    {
        if (!await _db.Products.AnyAsync(p => p.Id == productId, ct)) throw new KeyNotFoundException("Product not found.");
        var rows = await _db.ProductVariants.Include(v => v.Product).Where(v => v.ProductId == productId)
            .OrderBy(v => v.Sku).ToListAsync(ct);
        return rows.Select(ToManagedVariant).ToList();
    }

    public async Task<VariantManagementDto> UpdateVariantManagementAsync(string sellerId, Guid variantId, UpdateVariantManagementRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var v = await _db.ProductVariants.Include(x => x.Product).SingleOrDefaultAsync(x => x.Id == variantId, ct)
            ?? throw new KeyNotFoundException("Variant not found.");
        if (v.Product.IsDiscontinued) throw new DomainException("PRODUCT_DISCONTINUED", "Discontinued product cannot be edited.", StatusCodes.Status409Conflict);
        if (!string.Equals(req.ExpectedFingerprint, VariantFingerprint(v), StringComparison.Ordinal))
            throw new DomainException("VARIANT_CHANGED", "Variant changed. Reload before saving.", StatusCodes.Status409Conflict);
        if (req.BackorderCapacityLimit < v.BackorderUsedQty)
            throw new DomainException("BACKORDER_CAPACITY_IN_USE", "Capacity cannot be less than already committed backorders.", StatusCodes.Status409Conflict);
        if (v.IsActive && !req.IsActive && v.Product.IsPublished &&
            !await _db.ProductVariants.AnyAsync(x => x.ProductId == v.ProductId && x.Id != v.Id && x.IsActive, ct))
            throw new DomainException("LAST_ACTIVE_VARIANT", "Hide the product before disabling its last active variant.", StatusCodes.Status409Conflict);
        if (req.PackingProfileId.HasValue && !await _db.PackingProfiles.AnyAsync(x => x.Id == req.PackingProfileId.Value, ct))
            throw new DomainException("INVALID_PACKING_PROFILE", "Selected packing profile does not exist.");
        if (v.PackingProfileId != req.PackingProfileId && (v.ReservedQty > 0 || v.CommittedQty > 0 || v.BackorderUsedQty > 0))
            throw new DomainException("PACKING_PROFILE_IN_USE", "Packing configuration cannot change while this variant has outstanding obligations.", StatusCodes.Status409Conflict);
        ValidateDepositOverride(req.DepositModeOverride,req.DepositPercentOverride,req.DepositFixedVndOverride,req.PriceVnd);
        v.NameVi = req.NameVi.Trim(); v.NameEn = req.NameEn.Trim(); v.PriceVnd = req.PriceVnd; v.IsActive = req.IsActive;
        v.AllowBackorder = req.AllowBackorder; v.BackorderCapacityLimit = req.BackorderCapacityLimit;
        v.EstimatedLeadTimeDays = req.EstimatedLeadTimeDays; v.LowStockThreshold = req.LowStockThreshold; v.PackingProfileId = req.PackingProfileId;
        v.ColorCode = req.ColorCode?.Trim().ToLowerInvariant(); v.ColorNameVi = req.ColorNameVi?.Trim(); v.ColorNameEn = req.ColorNameEn?.Trim();
        v.SizeCode = req.SizeCode?.Trim().ToUpperInvariant(); v.SizeNameVi = req.SizeNameVi?.Trim(); v.SizeNameEn = req.SizeNameEn?.Trim();
        v.DepositModeOverride = req.DepositModeOverride;
        v.DepositPercentOverride = req.DepositModeOverride == DepositCalculationMode.Percentage ? req.DepositPercentOverride : null;
        v.DepositFixedVndOverride = req.DepositModeOverride == DepositCalculationMode.FixedPerUnit ? req.DepositFixedVndOverride : null;
        _db.AuditEvents.Add(new AuditEvent { ActorUserId = sellerId, ActorRole = AppRoles.Seller, EntityType = "ProductVariant",
            EntityId = v.Id.ToString(), Action = "UpdateVariantSettings", DetailsJson = JsonSerializer.Serialize(new { v.PriceVnd, v.IsActive, v.BackorderCapacityLimit, v.EstimatedLeadTimeDays, v.PackingProfileId }) });
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToManagedVariant(v);
    }

    public async Task<ProductVariantDto> AdjustInventoryAsync(string sellerId, Guid variantId, AdjustInventoryRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var variant = await _db.ProductVariants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == variantId, ct)
            ?? throw new KeyNotFoundException("Variant not found.");

        var newOnHand = variant.OnHandQty + req.OnHandDelta;
        if (newOnHand < variant.ReservedQty + variant.CommittedQty)
        {
            throw new DomainException("NEGATIVE_AVAILABLE_STOCK", $"Cannot reduce on-hand stock below active reservations + committed unshipped ({variant.ReservedQty + variant.CommittedQty}).");
        }

        variant.OnHandQty = newOnHand;
        if (req.AllowBackorder.HasValue) variant.AllowBackorder = req.AllowBackorder.Value;
        if (req.BackorderCapacityLimit.HasValue)
        {
            if (req.BackorderCapacityLimit.Value < variant.BackorderUsedQty)
                throw new DomainException("BACKORDER_CAPACITY_IN_USE", "Capacity cannot be less than already committed backorders.", StatusCodes.Status409Conflict);
            variant.BackorderCapacityLimit = req.BackorderCapacityLimit.Value;
        }
        if (req.PriceVnd.HasValue)
        {
            if (variant.DepositModeOverride == DepositCalculationMode.FixedPerUnit && variant.DepositFixedVndOverride > req.PriceVnd.Value)
                throw new DomainException("INVALID_DEPOSIT", "Update the fixed deposit together with the reduced price.", StatusCodes.Status409Conflict);
            variant.PriceVnd = req.PriceVnd.Value;
        }


        // Append-only Stock Movement Ledger (C43 / G14)
        _db.InventoryMovements.Add(new InventoryMovement
        {
            VariantId = variant.Id,
            MovementType = req.OnHandDelta > 0 ? InventoryMovementType.Restock : InventoryMovementType.Adjust,
            QuantityDelta = req.OnHandDelta,
            OnHandAfter = variant.OnHandQty,
            ReservedAfter = variant.ReservedQty,
            BackorderUsedAfter = variant.BackorderUsedQty,
            ReferenceType = "ManualAdjustment",
            ReferenceId = variant.Id.ToString(),
            Reason = req.Reason.Trim(),
            ActorUserId = sellerId
        });

        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = sellerId,
            ActorRole = AppRoles.Seller,
            EntityType = "ProductVariant",
            EntityId = variant.Id.ToString(),
            Action = "AdjustInventory",
            DetailsJson = JsonSerializer.Serialize(new { req.OnHandDelta, variant.OnHandQty, variant.PriceVnd, req.Reason })
        });
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ToVariantDto(variant);
    }

    public async Task<IReadOnlyList<InventoryMovementDto>> ListInventoryMovementsAsync(Guid variantId, CancellationToken ct) =>
        await _db.InventoryMovements
            .Where(m => m.VariantId == variantId)
            .OrderByDescending(m => m.CreatedAtUtc)
            .Take(100)
            .Select(m => new InventoryMovementDto(m.Id, m.VariantId, m.MovementType, m.QuantityDelta, m.OnHandAfter,
                m.ReservedAfter, m.BackorderUsedAfter, m.ReferenceType, m.ReferenceId, m.Reason, m.ActorUserId, m.CreatedAtUtc))
            .ToListAsync(ct);

    // --- LargeQuantityRequest (C48 / C49: zero stock/capacity side effects before Seller proposal + Customer acceptance) ---
    public async Task<LargeQuantityRequestDto> CreateLargeQuantityRequestAsync(string customerId, CreateLargeQuantityRequest req, CancellationToken ct)
    {
        var variant = await _db.ProductVariants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == req.VariantId && v.IsActive, ct)
            ?? throw new KeyNotFoundException("Variant not found.");
        if (!CartRules.IsVisibleCatalogVariant(variant))
            throw new DomainException("PRODUCT_NOT_AVAILABLE_FOR_SALE", "Only publicly sellable catalog variants accept quantity requests.");
        if (string.IsNullOrWhiteSpace(req.CustomerNotes))
            throw new DomainException("INVALID_REQUEST_NOTES", "Describe the requested quantity and requirements.");
        if (req.DesiredDate.HasValue && req.DesiredDate.Value < DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)))
            throw new DomainException("INVALID_DESIRED_DATE", "Requested delivery date cannot be in the past.");

        var entity = new LargeQuantityRequest
        {
            CustomerId = customerId,
            VariantId = variant.Id,
            RequestedQty = req.RequestedQty,
            DesiredDate = req.DesiredDate,
            CustomerNotes = req.CustomerNotes.Trim(),
            Status = "Pending"
        };
        _db.LargeQuantityRequests.Add(entity);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N43", entity.Id.ToString(),
            "LargeQuantityRequest", entity.Id.ToString(), $"/seller/large-quantity/{entity.Id}",
            "Yêu cầu số lượng lớn mới", "New large quantity request", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        return ToLargeQtyDto(entity, variant.Sku);
    }

    public async Task<IReadOnlyList<LargeQuantityRequestDto>> ListLargeQuantityRequestsAsync(string userId, string role, CancellationToken ct)
    {
        var q = _db.LargeQuantityRequests.AsQueryable();
        if (role == AppRoles.Customer) q = q.Where(x => x.CustomerId == userId);
        else if (role != AppRoles.Seller) throw new UnauthorizedAccessException("Only owning Customer or Seller can view large-quantity requests.");

        var rows = await q.OrderByDescending(x => x.UpdatedAtUtc).Take(100).ToListAsync(ct);
        var variantIds = rows.Select(r => r.VariantId).Distinct().ToList();
        var skus = await _db.ProductVariants.Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Sku, ct);
        return rows.Select(r => ToLargeQtyDto(r, skus.GetValueOrDefault(r.VariantId, ""))).ToList();
    }

    public async Task<LargeQuantityRequestDto> ProposeLargeQuantityAsync(Guid id, string sellerId, ProposeLargeQuantityRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await _db.LargeQuantityRequests.FindAsync(new object[] { id }, ct)
            ?? throw new KeyNotFoundException("Large-quantity request not found.");
        if (entity.Status is "Accepted" or "Cancelled")
            throw new DomainException("INVALID_STATE", $"Cannot propose on request in state '{entity.Status}'.");

        if (req.ProposedDepositVnd > checked(req.ProposedUnitPriceVnd * entity.RequestedQty))
            throw new DomainException("INVALID_DEPOSIT", "Proposed deposit cannot exceed the merchandise total.");
        var previous = await _db.LargeQuantityProposals.Where(p => p.RequestId == entity.Id && p.Status == "Proposed").ToListAsync(ct);
        foreach (var p in previous) p.Status = "Superseded";
        entity.ProposalVersion++;
        var proposal = new LargeQuantityProposal { RequestId = entity.Id, Version = entity.ProposalVersion, UnitPriceVnd = req.ProposedUnitPriceVnd,
            DepositVnd = req.ProposedDepositVnd, LeadTimeDays = req.ProposedLeadTimeDays, Quantity = entity.RequestedQty, Notes = req.SellerNotes?.Trim() };
        _db.LargeQuantityProposals.Add(proposal);
        entity.ProposedUnitPriceVnd = req.ProposedUnitPriceVnd;
        entity.ProposedDepositVnd = req.ProposedDepositVnd;
        entity.ProposedLeadTimeDays = req.ProposedLeadTimeDays;
        entity.SellerNotes = req.SellerNotes?.Trim();
        entity.Status = "Proposed";
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, entity.CustomerId, AppRoles.Customer, "N44", proposal.Id.ToString(),
            "LargeQuantityRequest", entity.Id.ToString(), $"/account/large-quantity/{entity.Id}",
            "Đã có đề xuất số lượng lớn", "Large quantity proposal ready", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var sku = await _db.ProductVariants.Where(v => v.Id == entity.VariantId).Select(v => v.Sku).FirstOrDefaultAsync(ct) ?? "";
        return ToLargeQtyDto(entity, sku);
    }

    public async Task<LargeQuantityRequestDto> RespondLargeQuantityAsync(Guid id, string customerId, RespondLargeQuantityRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await _db.LargeQuantityRequests.FindAsync(new object[] { id }, ct)
            ?? throw new KeyNotFoundException("Large-quantity request not found.");
        if (entity.CustomerId != customerId) throw new UnauthorizedAccessException("Cannot respond to another customer's request.");
        if (entity.Status != "Proposed") throw new DomainException("INVALID_STATE", "Only proposed requests can be accepted or rejected.");

        if (req.ExpectedProposalVersion != entity.ProposalVersion)
            throw new DomainException("STALE_LARGE_QUANTITY_PROPOSAL", "Review the current quantity proposal before responding.", StatusCodes.Status409Conflict);
        var proposal = await _db.LargeQuantityProposals.SingleAsync(p => p.RequestId == entity.Id && p.Version == entity.ProposalVersion, ct);
        if (proposal.Status != "Proposed") throw new DomainException("INVALID_PROPOSAL_STATE", "Proposal is already decided.", StatusCodes.Status409Conflict);
        if (req.Accept && !await _db.ProductVariants.AnyAsync(v => v.Id == entity.VariantId && v.IsActive && v.Product.IsPublished && !v.Product.IsDiscontinued && v.Product.Kind != ProductKind.CustomTemplate, ct))
            throw new DomainException("VARIANT_UNAVAILABLE", "The proposed variant is no longer available.", StatusCodes.Status409Conflict);
        proposal.Status = req.Accept ? "Accepted" : "Rejected";
        proposal.RespondedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = req.Accept ? "Accepted" : "Rejected";
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N44", $"{proposal.Id}:decision",
            "LargeQuantityRequest", entity.Id.ToString(), $"/seller/large-quantity/{entity.Id}",
            req.Accept ? "Đề xuất số lượng lớn được chấp nhận" : "Đề xuất số lượng lớn bị từ chối",
            req.Accept ? "Large quantity proposal accepted" : "Large quantity proposal declined", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var sku = await _db.ProductVariants.Where(v => v.Id == entity.VariantId).Select(v => v.Sku).FirstOrDefaultAsync(ct) ?? "";
        return ToLargeQtyDto(entity, sku);
    }

    public async Task<IReadOnlyList<LargeQuantityProposalDto>> ListLargeQuantityProposalsAsync(Guid id, string userId, string role, CancellationToken ct)
    {
        var req = await _db.LargeQuantityRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException("Large-quantity request not found.");
        if (role != AppRoles.Seller && (role != AppRoles.Customer || req.CustomerId != userId)) throw new UnauthorizedAccessException("Private quantity proposal.");
        return await _db.LargeQuantityProposals.Where(p => p.RequestId == id).OrderByDescending(p => p.Version).Take(100)
            .Select(p => new LargeQuantityProposalDto(p.Id, p.Version, p.Quantity, p.UnitPriceVnd, p.DepositVnd, p.LeadTimeDays, p.Notes, p.Status, p.ProposedAtUtc, p.RespondedAtUtc)).ToListAsync(ct);
    }

    // --- Wishlist (Variant-scoped, in-app restock default ON, email opt-in) ---
    public async Task<IReadOnlyList<WishlistItemDto>> GetWishlistAsync(string customerId, CancellationToken ct)
    {
        var items = await _db.WishlistItems.Where(w => w.CustomerId == customerId).OrderByDescending(w => w.CreatedAtUtc).ToListAsync(ct);
        var variantIds = items.Select(i => i.VariantId).ToList();
        var variants = await _db.ProductVariants.Include(v => v.Product).Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);

        return items.Where(i => variants.ContainsKey(i.VariantId)).Select(i =>
        {
            var v = variants[i.VariantId];
            return new WishlistItemDto(i.Id, v.Id, v.ProductId, v.Product.Slug, v.Product.NameVi, v.Product.NameEn,
                v.Sku, v.NameVi, v.NameEn, v.PriceVnd, v.ComputeAvailability(), i.NotifyInAppOnRestock, i.NotifyEmailOnRestock, i.CreatedAtUtc);
        }).ToList();
    }

    public async Task<WishlistItemDto> UpsertWishlistItemAsync(string customerId, UpsertWishlistItemRequest req, CancellationToken ct)
    {
        var variant = await _db.ProductVariants.Include(v => v.Product).FirstOrDefaultAsync(v => v.Id == req.VariantId && v.IsActive, ct)
            ?? throw new KeyNotFoundException("Variant not found.");

        var item = await _db.WishlistItems.FirstOrDefaultAsync(w => w.CustomerId == customerId && w.VariantId == variant.Id, ct);
        if (item is null)
        {
            item = new WishlistItem { CustomerId = customerId, VariantId = variant.Id };
            _db.WishlistItems.Add(item);
        }
        item.NotifyInAppOnRestock = req.NotifyInAppOnRestock;
        item.NotifyEmailOnRestock = req.NotifyEmailOnRestock;
        await _db.SaveChangesAsync(ct);

        return new WishlistItemDto(item.Id, variant.Id, variant.ProductId, variant.Product.Slug, variant.Product.NameVi, variant.Product.NameEn,
            variant.Sku, variant.NameVi, variant.NameEn, variant.PriceVnd, variant.ComputeAvailability(), item.NotifyInAppOnRestock, item.NotifyEmailOnRestock, item.CreatedAtUtc);
    }

    public async Task RemoveWishlistItemAsync(string customerId, Guid variantId, CancellationToken ct)
    {
        var item = await _db.WishlistItems.FirstOrDefaultAsync(w => w.CustomerId == customerId && w.VariantId == variantId, ct);
        if (item is not null)
        {
            _db.WishlistItems.Remove(item);
            await _db.SaveChangesAsync(ct);
        }
    }

    // --- Custom Design Requests (Private Account-Scoped, Bounded Message History + Multi-Media) ---
    public async Task<CustomRequestDetailDto> CreateCustomRequestAsync(string customerId, CreateCustomRequestDto req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var refIds = NormalizeMediaIds(null, req.ReferenceMediaIds);
        var entity = new CustomDesignRequest
        {
            CustomerId = customerId,
            ReferenceProductId = req.ReferenceProductId,
            Title = req.Title.Trim(),
            BriefDescription = req.BriefDescription.Trim(),
            Quantity = Math.Max(1, req.Quantity),
            ReferenceMediaIdsJson = refIds.Count > 0 ? JsonSerializer.Serialize(refIds) : null,
            TargetBudgetVnd = req.TargetBudgetVnd,
            DesiredDate = req.DesiredDate,
            Status = CustomRequestStatus.Submitted
        };
        await PrivateMediaBinding.BindAsync(_db, refIds, customerId, entity.Id, MediaAccessScope.PrivateCustomRequest, false, ct);
        _db.CustomDesignRequests.Add(entity);
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N06", entity.Id.ToString(),
            "CustomDesignRequest", entity.Id.ToString(), $"/seller/custom-requests/{entity.Id}",
            "Yêu cầu thiết kế riêng mới", "New custom design request", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<IReadOnlyList<CustomRequestDetailDto>> ListCustomRequestsAsync(string userId, string role, CancellationToken ct)
    {
        // P0 #5: NEVER eager-load unbounded Messages in list view!
        var q = _db.CustomDesignRequests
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

        var list = await q.OrderByDescending(r => r.UpdatedAtUtc).Take(100).ToListAsync(ct);
        return list.Select(ToCustomDto).ToList();
    }

    public async Task<CustomRequestDetailDto> GetCustomRequestAsync(Guid requestId, string userId, string role, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, userId, role, ct);
        // P0 #5: Load at most the latest 50 messages via bounded DB query (no unbounded history load!)
        var latestMessages = await _db.CustomDesignMessages
            .Where(m => m.CustomRequestId == entity.Id)
            .OrderByDescending(m => m.SentAtUtc)
            .Take(50)
            .ToListAsync(ct);
        latestMessages.Reverse();
        entity.Messages = latestMessages;
        return ToCustomDto(entity);
    }

    public async Task<CustomDesignMessagePageDto> GetCustomMessagesAsync(
        Guid requestId, string userId, string role, DateTimeOffset? beforeUtc, int limit, CancellationToken ct)
    {
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, userId, role, ct);
        var pageSize = Math.Clamp(limit, 1, 50);

        var q = _db.CustomDesignMessages.Where(m => m.CustomRequestId == entity.Id);
        if (beforeUtc.HasValue)
        {
            q = q.Where(m => m.SentAtUtc < beforeUtc.Value);
        }

        var rows = await q.OrderByDescending(m => m.SentAtUtc).Take(pageSize + 1).ToListAsync(ct);
        var hasMore = rows.Count > pageSize;
        if (hasMore) rows = rows.Take(pageSize).ToList();
        rows.Reverse();

        var dtos = rows.Select(ToCustomMessageDto).ToList();
        DateTimeOffset? nextBefore = hasMore && dtos.Count > 0 ? dtos[0].SentAtUtc : null;
        return new CustomDesignMessagePageDto(dtos, hasMore, nextBefore);
    }

    public async Task<CustomDesignMessageDto> AddCustomMessageAsync(Guid requestId, string userId, string role, SendCustomMessageRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var threadLock = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"custom-thread:{requestId}")), 0);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({threadLock});", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, userId, role, ct);
        if (!string.IsNullOrWhiteSpace(req.ClientMessageId))
        {
            var dup = await _db.CustomDesignMessages.FirstOrDefaultAsync(
                m => m.CustomRequestId == entity.Id && m.ClientMessageId == req.ClientMessageId.Trim(), ct);
            if (dup is not null)
            {
                var expected = NormalizeMediaIds(req.AttachmentMediaId, req.AttachmentMediaIds).OrderBy(x => x);
                var previous = ParseMediaIds(dup.AttachmentMediaId, dup.AttachmentMediaIdsJson).OrderBy(x => x);
                if (dup.SenderUserId != userId || dup.Body != req.Body.Trim() || !previous.SequenceEqual(expected))
                    throw new DomainException("CLIENT_MESSAGE_ID_CONFLICT", "Message ID already identifies a different committed message.", StatusCodes.Status409Conflict);
                return ToCustomMessageDto(dup);
            }
        }

        var mediaIds = NormalizeMediaIds(req.AttachmentMediaId, req.AttachmentMediaIds);
        await PrivateMediaBinding.BindAsync(_db, mediaIds, userId, entity.Id, MediaAccessScope.PrivateCustomRequest, false, ct);
        var now = DateTimeOffset.UtcNow;
        var msg = new CustomDesignMessage
        {
            CustomRequestId = entity.Id,
            SenderUserId = userId,
            SenderRole = role,
            Body = req.Body.Trim(),
            AttachmentMediaId = mediaIds.FirstOrDefault() == Guid.Empty ? null : mediaIds.FirstOrDefault(),
            AttachmentMediaIdsJson = mediaIds.Count > 0 ? JsonSerializer.Serialize(mediaIds) : null,
            ClientMessageId = string.IsNullOrWhiteSpace(req.ClientMessageId) ? null : req.ClientMessageId.Trim(),
            SentAtUtc = now
        };
        _db.CustomDesignMessages.Add(msg);
        if (entity.Status == CustomRequestStatus.Submitted) entity.Status = CustomRequestStatus.InDiscussion;
        if (role == AppRoles.Customer) entity.CustomerLastReadAtUtc = now;
        else if (role == AppRoles.Seller) entity.SellerLastReadAtUtc = now;
        entity.UpdatedAtUtc = now;

        await CommerceNotifications.ToCounterpartyAsync(_db, role, entity.CustomerId, "N05", msg.Id.ToString(),
            "CustomDesignRequest", entity.Id.ToString(), $"/account/custom-requests/{entity.Id}", $"/seller/custom-requests/{entity.Id}",
            "Tin nhắn thiết kế riêng mới", "New custom design message", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = ToCustomMessageDto(msg);
        await _hub.Clients.Group($"custom:{entity.Id}").SendAsync("CustomMessageReceived", dto, ct);
        return dto;
    }

    public async Task<CustomDesignRevisionDto> ProposeDesignRevisionAsync(Guid requestId, string sellerId, ProposeDesignRevisionRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        if (entity.ConvertedOrderId.HasValue || entity.Status is not (CustomRequestStatus.Submitted or CustomRequestStatus.InDiscussion or CustomRequestStatus.DesignProposed or CustomRequestStatus.DesignApproved or CustomRequestStatus.Quoted))
            throw new DomainException("DESIGN_LOCKED", "Accepted or converted design requires a separate amendment.", StatusCodes.Status409Conflict);
        var mediaIds = NormalizeMediaIds(req.PreviewMediaId, req.PreviewMediaIds);
        await PrivateMediaBinding.BindAsync(_db, mediaIds, sellerId, entity.Id, MediaAccessScope.PrivateCustomRequest, false, ct);
        var nextVersion = entity.Revisions.Count + 1;
        var rev = new CustomDesignRevision
        {
            CustomRequestId = entity.Id,
            VersionNumber = nextVersion,
            Summary = req.Summary.Trim(),
            PreviewMediaId = mediaIds.Count > 0 ? mediaIds[0] : null,
            PreviewMediaIdsJson = mediaIds.Count > 0 ? JsonSerializer.Serialize(mediaIds) : null
        };
        _db.CustomDesignRevisions.Add(rev);
        entity.Status = CustomRequestStatus.DesignProposed;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, entity.CustomerId, AppRoles.Customer, "N07", rev.Id.ToString(),
            "CustomDesignRevision", rev.Id.ToString(), $"/account/custom-requests/{entity.Id}?revision={rev.Id}",
            "Mẫu thiết kế mới để duyệt", "New design revision ready to review", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new CustomDesignRevisionDto(rev.Id, rev.VersionNumber, rev.Summary, rev.PreviewMediaId, rev.IsApprovedByCustomer, rev.ApprovedAtUtc, mediaIds, rev.ChangesRequestedAtUtc, rev.ChangeRequestReason);
    }

    public async Task<CustomRequestDetailDto> ApproveDesignRevisionAsync(Guid requestId, Guid revisionId, string customerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var rev = entity.Revisions.FirstOrDefault(r => r.Id == revisionId)
            ?? throw new KeyNotFoundException("Design revision not found.");
        if (entity.Revisions.Any(r => r.VersionNumber > rev.VersionNumber) || rev.ChangesRequestedAtUtc.HasValue)
            throw new DomainException("STALE_DESIGN_REVISION", "Only the current unrejected revision can be approved.", StatusCodes.Status409Conflict);
        if (rev.IsApprovedByCustomer) return ToCustomDto(entity);
        if (entity.Status != CustomRequestStatus.DesignProposed || entity.ConvertedOrderId.HasValue)
            throw new DomainException("INVALID_DESIGN_STATE", "This revision is not awaiting approval.", StatusCodes.Status409Conflict);
        rev.IsApprovedByCustomer = true;
        rev.ApprovedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = CustomRequestStatus.DesignApproved;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<CustomQuoteDto> CreateCustomQuoteAsync(Guid requestId, string sellerId, CreateCustomQuoteRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        var approvedRev = entity.Revisions.OrderByDescending(r => r.VersionNumber).FirstOrDefault();
        if (approvedRev is null || !approvedRev.IsApprovedByCustomer || approvedRev.ChangesRequestedAtUtc.HasValue ||
            entity.Status is not (CustomRequestStatus.DesignApproved or CustomRequestStatus.Quoted) || entity.ConvertedOrderId.HasValue)
        {
            throw new DomainException("DESIGN_REVISION_APPROVAL_REQUIRED",
                "Customer must approve a DesignRevision before Seller can issue a binding CustomQuote (C46 / G17).",
                StatusCodes.Status409Conflict);
        }
        if (req.DepositRequiredVnd > req.ItemPriceVnd)
        {
            throw new DomainException("INVALID_DEPOSIT", "Deposit cannot exceed item price.");
        }

        var quote = new CustomQuote
        {
            CustomRequestId = entity.Id,
            ApprovedDesignRevisionId = approvedRev.Id,
            VersionNumber = entity.Quotes.Count + 1,
            ItemPriceVnd = req.ItemPriceVnd,
            EstimatedShippingVnd = req.EstimatedShippingVnd,
            DepositRequiredVnd = req.DepositRequiredVnd,
            EstimatedLeadTimeDays = req.EstimatedLeadTimeDays,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(req.ValidDays)
        };
        _db.CustomQuotes.Add(quote);
        entity.Status = CustomRequestStatus.Quoted;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, entity.CustomerId, AppRoles.Customer, "N09", quote.Id.ToString(),
            "CustomQuote", quote.Id.ToString(), $"/account/custom-requests/{entity.Id}?quote={quote.Id}",
            "Đã có báo giá thiết kế", "Your custom design quote is ready", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new CustomQuoteDto(quote.Id, quote.VersionNumber, quote.ItemPriceVnd, quote.EstimatedShippingVnd,
            quote.DepositRequiredVnd, quote.EstimatedLeadTimeDays, quote.ExpiresAtUtc, quote.IsAcceptedByCustomer, quote.AcceptedAtUtc, quote.ChangesRequestedAtUtc, quote.ChangeRequestReason);
    }

    public async Task<CustomRequestDetailDto> AcceptCustomQuoteAsync(Guid requestId, Guid quoteId, string customerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var quote = entity.Quotes.FirstOrDefault(q => q.Id == quoteId)
            ?? throw new KeyNotFoundException("Quote not found.");
        if (entity.Quotes.Any(q => q.VersionNumber > quote.VersionNumber) || quote.ChangesRequestedAtUtc.HasValue ||
            entity.Revisions.OrderByDescending(r => r.VersionNumber).FirstOrDefault()?.Id != quote.ApprovedDesignRevisionId)
            throw new DomainException("STALE_CUSTOM_QUOTE", "This quote is no longer the current approved design offer.", StatusCodes.Status409Conflict);
        if (quote.IsAcceptedByCustomer) return ToCustomDto(entity);
        if (entity.Status != CustomRequestStatus.Quoted || entity.ConvertedOrderId.HasValue)
            throw new DomainException("INVALID_QUOTE_STATE", "This quote is not awaiting acceptance.", StatusCodes.Status409Conflict);
        if (quote.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            throw new DomainException("QUOTE_EXPIRED", "This custom quote has expired.");
        }

        quote.IsAcceptedByCustomer = true;
        quote.AcceptedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = CustomRequestStatus.QuoteAccepted;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N10", quote.Id.ToString(),
            "CustomQuote", quote.Id.ToString(), $"/seller/custom-requests/{entity.Id}?quote={quote.Id}",
            "Báo giá được khách hàng chấp nhận", "Customer accepted custom quote", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<FinishedProofDto> SubmitFinishedProofAsync(Guid requestId, string sellerId, SubmitFinishedProofRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, sellerId, AppRoles.Seller, ct);
        if (!entity.ConvertedOrderId.HasValue || !entity.ProductionStartedAtUtc.HasValue || entity.PausedForAmendment ||
            entity.Status is not (CustomRequestStatus.InProduction or CustomRequestStatus.ProofSubmitted))
            throw new DomainException("PRODUCTION_REQUIRED", "Finished proof requires verified production and no pending amendment.", StatusCodes.Status409Conflict);
        var order = await _db.Orders.Include(o => o.Obligations).SingleAsync(o => o.Id == entity.ConvertedOrderId.Value, ct);
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Completed || order.Obligations.Any(o =>
            (o.Type == ObligationType.FixedDeposit || o.Type == ObligationType.MadeToOrderDeposit) && o.Status != ObligationStatus.Paid))
            throw new DomainException("DEPOSIT_NOT_VERIFIED", "A verified production deposit is required.", StatusCodes.Status409Conflict);
        var mediaIds = NormalizeMediaIds(req.ProofMediaId, req.ProofMediaIds);
        await PrivateMediaBinding.BindAsync(_db, mediaIds, sellerId, entity.Id, MediaAccessScope.PrivateCustomRequest, true, ct);
        var proof = new FinishedProductProof
        {
            CustomRequestId = entity.Id,
            VersionNumber = entity.Proofs.Count + 1,
            Notes = req.Notes.Trim(),
            ProofMediaId = mediaIds.Count > 0 ? mediaIds[0] : null,
            ProofMediaIdsJson = mediaIds.Count > 0 ? JsonSerializer.Serialize(mediaIds) : null
        };
        _db.FinishedProductProofs.Add(proof);
        entity.Status = CustomRequestStatus.ProofSubmitted;
        entity.ReminderCount = 0;
        entity.LastReminderSentAtUtc = null;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, entity.CustomerId, AppRoles.Customer, "N19", proof.Id.ToString(),
            "FinishedProductProof", proof.Id.ToString(), $"/account/custom-requests/{entity.Id}?proof={proof.Id}",
            "Đã có ảnh sản phẩm hoàn thiện", "Finished product proof ready", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new FinishedProofDto(proof.Id, proof.VersionNumber, proof.Notes, proof.ProofMediaId, proof.IsApprovedByCustomer, proof.ApprovedAtUtc, mediaIds, proof.ChangesRequestedAtUtc, proof.ChangeRequestReason);
    }

    public async Task<CustomRequestDetailDto> ApproveFinishedProofAsync(Guid requestId, Guid proofId, string customerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var proof = entity.Proofs.FirstOrDefault(p => p.Id == proofId)
            ?? throw new KeyNotFoundException("Finished proof not found.");
        if (entity.Proofs.Any(p => p.VersionNumber > proof.VersionNumber) || proof.ChangesRequestedAtUtc.HasValue)
            throw new DomainException("STALE_FINISHED_PROOF", "Only the latest unrejected proof can be approved.", StatusCodes.Status409Conflict);
        if (proof.IsApprovedByCustomer) return ToCustomDto(entity);
        if (entity.Status != CustomRequestStatus.ProofSubmitted || entity.PausedForAmendment || !entity.ConvertedOrderId.HasValue)
            throw new DomainException("INVALID_PROOF_STATE", "This proof is not awaiting approval.", StatusCodes.Status409Conflict);
        proof.IsApprovedByCustomer = true;
        proof.ApprovedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = CustomRequestStatus.ProofApproved;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N21", $"{proof.Id}:approved",
            "FinishedProductProof", proof.Id.ToString(), $"/seller/custom-requests/{entity.Id}?proof={proof.Id}",
            "Khách hàng đã duyệt sản phẩm", "Customer approved product proof", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCustomDto(entity);
    }

    public async Task<CustomRequestDetailDto> RequestVersionChangesAsync(Guid requestId, Guid versionId, string kind, string customerId, RequestCustomVersionChanges input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Reason)) throw new DomainException("CHANGE_REASON_REQUIRED", "A reason is required.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await LoadAuthorizedCustomRequestAsync(requestId, customerId, AppRoles.Customer, ct);
        var now = DateTimeOffset.UtcNow;
        string family, resourceType;
        switch (kind)
        {
            case "revision":
                var revision = entity.Revisions.OrderByDescending(x => x.VersionNumber).FirstOrDefault();
                if (revision is null || revision.Id != versionId || revision.IsApprovedByCustomer || entity.Status != CustomRequestStatus.DesignProposed || entity.ConvertedOrderId.HasValue)
                    throw new DomainException("STALE_DESIGN_REVISION", "Revision is no longer awaiting a decision.", StatusCodes.Status409Conflict);
                revision.ChangesRequestedAtUtc = now; revision.ChangeRequestReason = input.Reason.Trim();
                entity.Status = CustomRequestStatus.InDiscussion; family = "N08"; resourceType = "CustomDesignRevision"; break;
            case "quote":
                var quote = entity.Quotes.OrderByDescending(x => x.VersionNumber).FirstOrDefault();
                if (quote is null || quote.Id != versionId || quote.IsAcceptedByCustomer || entity.Status != CustomRequestStatus.Quoted || quote.ExpiresAtUtc <= now || entity.ConvertedOrderId.HasValue)
                    throw new DomainException("STALE_CUSTOM_QUOTE", "Quote is no longer awaiting a decision.", StatusCodes.Status409Conflict);
                quote.ChangesRequestedAtUtc = now; quote.ChangeRequestReason = input.Reason.Trim();
                entity.Status = CustomRequestStatus.DesignApproved; family = "N08"; resourceType = "CustomQuote"; break;
            case "proof":
                var proof = entity.Proofs.OrderByDescending(x => x.VersionNumber).FirstOrDefault();
                if (proof is null || proof.Id != versionId || proof.IsApprovedByCustomer || entity.Status != CustomRequestStatus.ProofSubmitted || !entity.ConvertedOrderId.HasValue)
                    throw new DomainException("STALE_FINISHED_PROOF", "Proof is no longer awaiting a decision.", StatusCodes.Status409Conflict);
                proof.ChangesRequestedAtUtc = now; proof.ChangeRequestReason = input.Reason.Trim();
                entity.Status = CustomRequestStatus.InProduction; family = "N21"; resourceType = "FinishedProductProof"; break;
            default: throw new DomainException("INVALID_VERSION_KIND", "Unknown version kind.");
        }
        entity.UpdatedAtUtc = now;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, family, $"{versionId}:changes", resourceType, versionId.ToString(),
            $"/seller/custom-requests/{entity.Id}?{kind}={versionId}", "Khách hàng yêu cầu chỉnh sửa", "Customer requested changes", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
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
        await CommerceNotifications.ToAccountAsync(_db, entity.CustomerId, AppRoles.Customer, "N41", $"{entity.CommercializationConsent.Id}:requested",
            "CommercializationConsent", entity.CommercializationConsent.Id.ToString(), $"/account/custom-requests/{entity.Id}",
            "Yêu cầu quyền sử dụng thiết kế", "Design commercialization consent requested", CommerceNotifications.EmailMode.Optional, ct);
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
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N42", $"{entity.CommercializationConsent.Id}:{entity.CommercializationConsent.UpdatedAtUtc:O}",
            "CommercializationConsent", entity.CommercializationConsent.Id.ToString(), $"/seller/custom-requests/{entity.Id}",
            "Khách hàng đã phản hồi quyền sử dụng thiết kế", "Customer responded to design commercialization consent", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        return ToCustomDto(entity);
    }

    private async Task<CustomDesignRequest> LoadAuthorizedCustomRequestAsync(Guid requestId, string userId, string role, CancellationToken ct)
    {
        // P0 #5: Do NOT eager-load unbounded Messages collection!
        var entity = await _db.CustomDesignRequests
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

    private static List<Guid> NormalizeMediaIds(Guid? single, List<Guid>? many)
    {
        var list = new List<Guid>();
        if (many is { Count: > 0 }) list.AddRange(many.Where(id => id != Guid.Empty));
        if (single.HasValue && single.Value != Guid.Empty && !list.Contains(single.Value)) list.Insert(0, single.Value);
        if (list.Count > 10)
            throw new DomainException("TOO_MANY_ATTACHMENTS", "At most 10 media attachments are allowed per item.");
        return list.Distinct().ToList();
    }

    private static List<Guid> ParseMediaIds(Guid? single, string? json)
    {
        var list = !string.IsNullOrWhiteSpace(json)
            ? (JsonSerializer.Deserialize<List<Guid>>(json) ?? new List<Guid>())
            : new List<Guid>();
        if (single.HasValue && single.Value != Guid.Empty && !list.Contains(single.Value)) list.Insert(0, single.Value);
        return list;
    }

    private static CustomDesignMessageDto ToCustomMessageDto(CustomDesignMessage m) =>
        new(m.Id, m.SenderUserId, m.SenderRole, m.Body, m.AttachmentMediaId, m.SentAtUtc,
            ParseMediaIds(m.AttachmentMediaId, m.AttachmentMediaIdsJson));

    private static List<string> ParseCsvLower(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? new List<string>()
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.ToLowerInvariant()).Distinct().ToList();

    private static LargeQuantityRequestDto ToLargeQtyDto(LargeQuantityRequest r, string sku) =>
        new(r.Id, r.CustomerId, r.VariantId, sku, r.RequestedQty, r.DesiredDate, r.CustomerNotes, r.Status,
            r.ProposedUnitPriceVnd, r.ProposedDepositVnd, r.ProposedLeadTimeDays, r.SellerNotes, r.CreatedAtUtc, r.UpdatedAtUtc, r.ProposalVersion, r.ConvertedOrderId);

    private static ProductVariantDto ToVariantDto(ProductVariant v) =>
        new(v.Id, v.Sku, v.NameVi, v.NameEn, v.PriceVnd,
            v.AvailableQty,
            v.AllowBackorder,
            Math.Max(0, v.BackorderCapacityLimit - v.BackorderUsedQty),
            v.EstimatedLeadTimeDays,
            v.ComputeAvailability(),
            v.ColorCode, v.ColorNameVi, v.ColorNameEn,
            v.SizeCode, v.SizeNameVi, v.SizeNameEn,
            v.DepositModeOverride, v.DepositPercentOverride, v.DepositFixedVndOverride);

    private static ProductDetailDto ToDetailDto(Product p) =>
        new(p.Id, p.Slug, p.NameVi, p.NameEn, p.DescriptionVi, p.DescriptionEn,
            new CategoryDto(p.Category.Id, p.Category.Slug, p.Category.NameVi, p.Category.NameEn),
            p.Occasion is null ? null : new OccasionDto(p.Occasion.Id, p.Occasion.Slug, p.Occasion.NameVi, p.Occasion.NameEn, p.Occasion.DisplayOrder),
            p.Kind, p.IsPublished, p.PrimaryImageUrl,
            p.Variants.Where(v => v.IsActive).OrderBy(v => v.PriceVnd).Select(ToVariantDto).ToList(),
            p.Images.OrderBy(i => i.DisplayOrder).Select(i => new ProductImageDto(i.Id, i.MediaId, i.ImageUrl, i.AltTextVi, i.AltTextEn, i.DisplayOrder, i.IsCover)).ToList(),
            p.ProductOccasions.Select(po => new OccasionDto(po.Occasion.Id, po.Occasion.Slug, po.Occasion.NameVi, po.Occasion.NameEn, po.Occasion.DisplayOrder)).ToList(),
            p.ProductRecipients.Select(pr => new RecipientGroupDto(pr.RecipientGroup.Id, pr.RecipientGroup.Slug, pr.RecipientGroup.NameVi, pr.RecipientGroup.NameEn, pr.RecipientGroup.DisplayOrder)).ToList());

    private static CustomRequestDetailDto ToCustomDto(CustomDesignRequest r) =>
        new(r.Id, r.CustomerId, r.Title, r.BriefDescription, r.TargetBudgetVnd, r.DesiredDate,
            r.Status, r.ConvertedOrderId,
            r.CommercializationConsent?.SellerRequested ?? false,
            r.CommercializationConsent?.CustomerGranted,
            r.CreatedAtUtc,
            r.Messages.OrderBy(m => m.SentAtUtc).Select(ToCustomMessageDto).ToList(),
            r.Revisions.OrderBy(v => v.VersionNumber).Select(v => new CustomDesignRevisionDto(v.Id, v.VersionNumber, v.Summary, v.PreviewMediaId, v.IsApprovedByCustomer, v.ApprovedAtUtc, ParseMediaIds(v.PreviewMediaId, v.PreviewMediaIdsJson), v.ChangesRequestedAtUtc, v.ChangeRequestReason)).ToList(),
            r.Quotes.OrderBy(q => q.VersionNumber).Select(q => new CustomQuoteDto(q.Id, q.VersionNumber, q.ItemPriceVnd, q.EstimatedShippingVnd, q.DepositRequiredVnd, q.EstimatedLeadTimeDays, q.ExpiresAtUtc, q.IsAcceptedByCustomer, q.AcceptedAtUtc, q.ChangesRequestedAtUtc, q.ChangeRequestReason)).ToList(),
            r.Proofs.OrderBy(p => p.VersionNumber).Select(p => new FinishedProofDto(p.Id, p.VersionNumber, p.Notes, p.ProofMediaId, p.IsApprovedByCustomer, p.ApprovedAtUtc, ParseMediaIds(p.ProofMediaId, p.ProofMediaIdsJson), p.ChangesRequestedAtUtc, p.ChangeRequestReason)).ToList(),
            r.Quantity,
            ParseMediaIds(null, r.ReferenceMediaIdsJson), r.CommitmentSatisfiedAtUtc, r.CommittedDeadlineUtc);
}
