using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

internal static class PrivateMediaBinding
{
    internal static async Task BindAsync(AppDbContext db, IReadOnlyList<Guid> ids, string actorId, Guid resourceId,
        MediaAccessScope scope, bool imagesOnly, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        // All binding and staging cleanup share this transaction-scoped lock.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042030);", ct);
        var assets = await db.PrivateMediaAssets.Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        if (assets.Count != ids.Count) throw new DomainException("INVALID_ATTACHMENT", "An attachment does not exist.");
        foreach (var asset in assets)
        {
            if (asset.OwnerUserId != actorId || asset.Scope != scope || (asset.RelatedEntityId.HasValue && asset.RelatedEntityId != resourceId))
                throw new UnauthorizedAccessException("Attachment must belong to the sender, correct scope and this resource.");
            if (imagesOnly && !asset.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new DomainException("INVALID_ATTACHMENT_TYPE", "This attachment must be an image.");
            asset.RelatedEntityId = resourceId;
        }
    }
}
