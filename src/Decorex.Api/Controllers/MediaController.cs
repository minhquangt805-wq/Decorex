using System.Security.Claims;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Controllers;

public sealed record MediaAssetDto(
    Guid Id,
    MediaAccessScope Scope,
    Guid? RelatedEntityId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string DownloadUrl,
    DateTimeOffset UploadedAtUtc);

/// <summary>
/// ADR-06 Private Media Gateway:
/// Stores private custom-design / proof / after-sales files outside public static roots
/// and enforces server-side resource authorization on every download.
/// </summary>
[ApiController]
[Route("api/v1/media")]
[Tags("15. Public & Private Media Gateway (ADR-06)")]
public sealed class MediaController : ControllerBase
{
    private const long MaxUploadBytes = 10 * 1024 * 1024; // 10 MB (covers chat images up to 10MB per C01/C45)
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp", "application/pdf"
    };

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly string _mediaRoot;

    public MediaController(AppDbContext db, IWebHostEnvironment env, IConfiguration configuration)
    {
        _db = db;
        _env = env;
        _mediaRoot = configuration["Storage:MediaRoot"] is { Length: > 0 } root ? Path.GetFullPath(root) : Path.Combine(env.ContentRootPath, "private-media");
    }

    [HttpPost]
    [Authorize]
    [RequestSizeLimit(MaxUploadBytes)]
    [ProducesResponseType(typeof(MediaAssetDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<MediaAssetDto>> Upload(
        IFormFile file,
        [FromForm] MediaAccessScope scope = MediaAccessScope.PrivateCustomRequest,
        [FromForm] Guid? relatedEntityId = null,
        CancellationToken ct = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var isSeller = User.IsInRole(AppRoles.Seller);
        var isOwner = User.IsInRole(AppRoles.Owner);

        // Role & ADR-08 scope isolation on upload:
        // - PublicCatalog & PrivateShipmentProof: Seller only
        // - Private* commerce scopes: Owner strictly DENIED (zero private commerce access)
        if (scope == MediaAccessScope.PublicCatalog && !isSeller)
        {
            throw new UnauthorizedAccessException("Only Seller may upload public catalog product images.");
        }
        if (scope == MediaAccessScope.PrivateShipmentProof && !isSeller)
        {
            throw new UnauthorizedAccessException("Only Seller may upload private shipment proofs.");
        }
        if (IsPrivateCommerceScope(scope) && isOwner && !isSeller)
        {
            throw new UnauthorizedAccessException("Owner is not authorized to upload private commerce media.");
        }

        if (file is null || file.Length == 0)
        {
            throw new DomainException("EMPTY_FILE", "Uploaded file is empty.");
        }
        if (file.Length > MaxUploadBytes)
        {
            throw new DomainException("FILE_TOO_LARGE", "File exceeds the 10 MB limit.");
        }
        if (!AllowedContentTypes.Contains(file.ContentType))
        {
            throw new DomainException("UNSUPPORTED_MEDIA_TYPE", $"Content type '{file.ContentType}' is not allowed.");
        }

        // Strict purpose-based ContentType guard: PDF is blocked on image-only scopes
        if (file.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) &&
            scope is MediaAccessScope.PublicCatalog or MediaAccessScope.PublicReview or MediaAccessScope.PublicAvatar or MediaAccessScope.PrivateSupportChat)
        {
            throw new DomainException("UNSUPPORTED_SCOPE_MEDIA_TYPE", $"Scope '{scope}' accepts image files (JPEG, PNG, WebP) only.");
        }

        // Upload-side relatedEntityId ownership verification (prevents IDOR linking to another customer's entity!)
        if (relatedEntityId.HasValue && !isSeller)
        {
            var canAttach = scope switch
            {
                MediaAccessScope.PrivateCustomRequest => await _db.CustomDesignRequests
                    .AnyAsync(r => r.Id == relatedEntityId.Value && r.CustomerId == userId, ct),
                MediaAccessScope.PrivateSupportChat => await _db.SupportConversations
                    .AnyAsync(c => c.Id == relatedEntityId.Value && c.CustomerId == userId, ct),
                MediaAccessScope.PrivateAfterSales => await _db.AfterSalesCases
                    .Join(_db.Orders, c => c.OrderId, o => o.Id, (c, o) => new { c.Id, c.OpenedByUserId, o.CustomerId })
                    .AnyAsync(x => x.Id == relatedEntityId.Value && (x.OpenedByUserId == userId || x.CustomerId == userId), ct),
                MediaAccessScope.PublicReview => await _db.ProductReviews
                    .AnyAsync(r => r.Id == relatedEntityId.Value && r.CustomerId == userId, ct),
                _ => true
            };
            if (!canAttach)
            {
                throw new UnauthorizedAccessException("You are not authorized to attach media to the specified resource.");
            }
        }

        // Magic-byte verification so spoofed Content-Type headers are rejected
        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        if (!MatchesAllowedMagicBytes(file.ContentType, bytes))
        {
            throw new DomainException("INVALID_FILE_SIGNATURE", "File binary signature does not match the declared media type.");
        }

        var storageRoot = _mediaRoot;
        Directory.CreateDirectory(storageRoot);

        // Derive on-disk extension strictly from validated ContentType (never trust client filename extension!)
        var assetId = Guid.NewGuid();
        var canonicalExt = GetCanonicalExtension(file.ContentType);
        var storageKey = $"{assetId:N}{canonicalExt}";
        var fullPath = Path.Combine(storageRoot, storageKey);

        await System.IO.File.WriteAllBytesAsync(fullPath, bytes, ct);

        var asset = new PrivateMediaAsset
        {
            Id = assetId,
            Scope = scope,
            OwnerUserId = userId,
            RelatedEntityId = relatedEntityId,
            FileName = Path.GetFileName(file.FileName),
            ContentType = file.ContentType,
            StorageKey = storageKey,
            SizeBytes = file.Length
        };
        _db.PrivateMediaAssets.Add(asset);
        await _db.SaveChangesAsync(ct);

        var dto = new MediaAssetDto(
            asset.Id, asset.Scope, asset.RelatedEntityId, asset.FileName,
            asset.ContentType, asset.SizeBytes, $"/api/v1/media/{asset.Id}", asset.UploadedAtUtc);
        return CreatedAtAction(nameof(Download), new { mediaId = asset.Id }, dto);
    }

    [HttpGet("{mediaId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Download(Guid mediaId, CancellationToken ct)
    {
        var asset = await _db.PrivateMediaAssets.FirstOrDefaultAsync(m => m.Id == mediaId, ct)
            ?? throw new KeyNotFoundException("Media asset not found.");

        if (IsPrivateCommerceScope(asset.Scope))
        {
            Response.Headers.CacheControl = "no-store";
            if (User.Identity?.IsAuthenticated != true)
            {
                return Unauthorized();
            }

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var isSeller = User.IsInRole(AppRoles.Seller);
            var isOwner = User.IsInRole(AppRoles.Owner);
            if (isOwner && !isSeller)
            {
                throw new UnauthorizedAccessException("Owner is not authorized to access private commerce media.");
            }

            var isOwnerOfFile = asset.OwnerUserId == userId;
            var isRelatedCustomer = false;
            if (!isOwnerOfFile && !isSeller && asset.RelatedEntityId.HasValue)
            {
                isRelatedCustomer = asset.Scope switch
                {
                    MediaAccessScope.PrivateCustomRequest => await _db.CustomDesignRequests
                        .AnyAsync(r => r.Id == asset.RelatedEntityId.Value && r.CustomerId == userId, ct),
                    MediaAccessScope.PrivateAfterSales => await _db.AfterSalesCases
                        .Join(_db.Orders, c => c.OrderId, o => o.Id, (c, o) => new { c.Id, c.OpenedByUserId, o.CustomerId })
                        .AnyAsync(x => x.Id == asset.RelatedEntityId.Value && (x.OpenedByUserId == userId || x.CustomerId == userId), ct),
                    MediaAccessScope.PrivateShipmentProof => await _db.Shipments
                        .Join(_db.Orders, s => s.OrderId, o => o.Id, (s, o) => new { s.Id, o.CustomerId })
                        .AnyAsync(x => x.Id == asset.RelatedEntityId.Value && x.CustomerId == userId, ct),
                    MediaAccessScope.PrivateSupportChat => await _db.SupportConversations
                        .AnyAsync(c => c.Id == asset.RelatedEntityId.Value && c.CustomerId == userId, ct),
                    _ => false
                };
            }

            if (!isOwnerOfFile && !isSeller && !isRelatedCustomer)
            {
                throw new UnauthorizedAccessException("You are not authorized to access this private media asset.");
            }
        }
        else if (asset.Scope == MediaAccessScope.PublicCatalog && asset.RelatedEntityId.HasValue)
        {
            // Modern catalog uploads are bound to a product; a draft or deleted gallery reference is not a public asset.
            var productId = asset.RelatedEntityId.Value;
            var mediaUrl = $"/api/v1/media/{asset.Id}";
            var published = await _db.Products.AnyAsync(p=>p.Id==productId && p.IsPublished && !p.IsDiscontinued &&
                (p.PrimaryImageUrl==mediaUrl || p.Images.Any(i=>i.MediaId==asset.Id || i.ImageUrl==mediaUrl)),ct);
            Response.Headers.CacheControl = "no-cache";
            if (!published && !User.IsInRole(AppRoles.Seller)) return NotFound();
        }
        else if (asset.Scope == MediaAccessScope.PublicReview)
        {
            Response.Headers.CacheControl = "no-store";
            // Staged, hidden or media-moderated review assets are never public, even with a guessed file ID.
            var mediaIdStr = asset.Id.ToString();
            var review = await _db.ProductReviews.Where(r => (r.MediaIdsJson != null && r.MediaIdsJson.Contains(mediaIdStr)) ||
                (r.SupplementMediaIdsJson != null && r.SupplementMediaIdsJson.Contains(mediaIdStr)))
                .Select(r => new { r.CustomerId, r.IsHidden, r.IsMediaHidden }).FirstOrDefaultAsync(ct);
            if (review is null || review.IsHidden || review.IsMediaHidden)
            {
                var callerId = User.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
                var isSeller = User.IsInRole(AppRoles.Seller);
                if (!isSeller && callerId != (review?.CustomerId ?? asset.OwnerUserId)) return NotFound();
            }
        }

        var fullPath = Path.Combine(_mediaRoot, asset.StorageKey);
        if (!System.IO.File.Exists(fullPath))
        {
            throw new KeyNotFoundException("Media file content is missing from storage.");
        }

        var bytes = await System.IO.File.ReadAllBytesAsync(fullPath, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, asset.ContentType, asset.FileName);
    }

    private static bool IsPrivateCommerceScope(MediaAccessScope scope) =>
        scope is MediaAccessScope.PrivateCustomRequest
            or MediaAccessScope.PrivateAfterSales
            or MediaAccessScope.PrivateShipmentProof
            or MediaAccessScope.PrivateSupportChat;

    private static string GetCanonicalExtension(string contentType) =>
        contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "application/pdf" => ".pdf",
            _ => ".bin"
        };

    private static bool MatchesAllowedMagicBytes(string contentType, byte[] data)
    {
        if (data.Length < 4) return false;
        return contentType.ToLowerInvariant() switch
        {
            "image/png" => data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47,
            "image/jpeg" => data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            "application/pdf" => data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46,
            "image/webp" => data.Length >= 12 && data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46
                            && data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50,
            _ => false
        };
    }
}
