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
[Authorize]
[Tags("15. Private Media Gateway (ADR-06)")]
public sealed class MediaController : ControllerBase
{
    private const long MaxUploadBytes = 5 * 1024 * 1024; // 5 MB
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp", "application/pdf"
    };

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;

    public MediaController(AppDbContext db, IWebHostEnvironment env)
    {
        _db = db;
        _env = env;
    }

    [HttpPost]
    [RequestSizeLimit(MaxUploadBytes)]
    [ProducesResponseType(typeof(MediaAssetDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<MediaAssetDto>> Upload(
        IFormFile file,
        [FromForm] MediaAccessScope scope = MediaAccessScope.PrivateCustomRequest,
        [FromForm] Guid? relatedEntityId = null,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
        {
            throw new DomainException("EMPTY_FILE", "Uploaded file is empty.");
        }
        if (file.Length > MaxUploadBytes)
        {
            throw new DomainException("FILE_TOO_LARGE", "File exceeds the 5 MB limit.");
        }
        if (!AllowedContentTypes.Contains(file.ContentType))
        {
            throw new DomainException("UNSUPPORTED_MEDIA_TYPE", $"Content type '{file.ContentType}' is not allowed.");
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var storageRoot = Path.Combine(_env.ContentRootPath, "private-media");
        Directory.CreateDirectory(storageRoot);

        var assetId = Guid.NewGuid();
        var safeExt = Path.GetExtension(file.FileName);
        var storageKey = $"{assetId:N}{safeExt}";
        var fullPath = Path.Combine(storageRoot, storageKey);

        await using (var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await file.CopyToAsync(fs, ct);
        }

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
    public async Task<IActionResult> Download(Guid mediaId, CancellationToken ct)
    {
        var asset = await _db.PrivateMediaAssets.FirstOrDefaultAsync(m => m.Id == mediaId, ct)
            ?? throw new KeyNotFoundException("Media asset not found.");

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var isSeller = User.IsInRole(AppRoles.Seller);

        if (asset.Scope is MediaAccessScope.PrivateCustomRequest or MediaAccessScope.PrivateAfterSales or MediaAccessScope.PrivateShipmentProof)
        {
            var isOwnerOfFile = asset.OwnerUserId == userId;
            var isRelatedCustomCustomer = false;
            if (!isOwnerOfFile && !isSeller && asset.RelatedEntityId.HasValue && asset.Scope == MediaAccessScope.PrivateCustomRequest)
            {
                isRelatedCustomCustomer = await _db.CustomDesignRequests
                    .AnyAsync(r => r.Id == asset.RelatedEntityId.Value && r.CustomerId == userId, ct);
            }

            if (!isOwnerOfFile && !isSeller && !isRelatedCustomCustomer)
            {
                throw new UnauthorizedAccessException("You are not authorized to access this private media asset.");
            }
        }

        var fullPath = Path.Combine(_env.ContentRootPath, "private-media", asset.StorageKey);
        if (!System.IO.File.Exists(fullPath))
        {
            throw new KeyNotFoundException("Media file content is missing from storage.");
        }

        var bytes = await System.IO.File.ReadAllBytesAsync(fullPath, ct);
        return File(bytes, asset.ContentType, asset.FileName);
    }
}
