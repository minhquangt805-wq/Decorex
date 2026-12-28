using System.Text.Json;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared.Security;

namespace Decorex.Api.Services;

internal static class PolicyPublication
{
    internal static async Task ActivateAsync(AppDbContext db, PolicyDocument doc, PolicyVersion version, DateTimeOffset now, CancellationToken ct)
    {
        if (version.VersionNumber <= doc.PublishedVersionNumber) return;
        if (version.EffectiveAtUtc > now) return;
        version.IsPublished = true;
        version.EffectiveAtUtc ??= now;
        doc.PublishedVersionNumber = version.VersionNumber;
        db.AuditEvents.Add(new AuditEvent { ActorUserId = version.EditedByUserId, ActorRole = version.EditedByRole,
            EntityType = "PolicyDocument", EntityId = doc.Slug, Action = "PolicyVersionEffective",
            DetailsJson = JsonSerializer.Serialize(new { version.Id, version.VersionNumber, version.RequiresReacceptance }) });
        if (version.RequiresReacceptance)
        {
            await CommerceNotifications.ToRoleAsync(db, AppRoles.Customer, "N38", version.Id.ToString(), "PolicyVersion", version.Id.ToString(),
                $"/policies/{doc.Slug}", "Chính sách đã được cập nhật", "Policy updated; review required", CommerceNotifications.EmailMode.Essential, ct);
            if (doc.AuthorityScope == PolicyAuthorityScope.OwnerLegal)
                await CommerceNotifications.ToRoleAsync(db, AppRoles.Seller, "N38", version.Id.ToString(), "PolicyVersion", version.Id.ToString(),
                    $"/policies/{doc.Slug}", "Chính sách đã được cập nhật", "Policy updated; review required", CommerceNotifications.EmailMode.Essential, ct);
        }
    }
}
