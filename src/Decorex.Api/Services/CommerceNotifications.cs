using System.Security.Cryptography;
using System.Text;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

/// <summary>Stages durable notifications in the caller's unit of work. Never saves, sends email, or signals before commit.</summary>
internal static class CommerceNotifications
{
    internal enum EmailMode { None, Optional, Essential, Wishlist }

    internal static Task ToCounterpartyAsync(AppDbContext db, string senderRole, string customerId,
        string family, string eventId, string resourceType, string resourceId, string customerRoute, string sellerRoute,
        string vi, string en, EmailMode email, CancellationToken ct) => senderRole == AppRoles.Customer
        ? ToRoleAsync(db, AppRoles.Seller, family, eventId, resourceType, resourceId, sellerRoute, vi, en, email, ct)
        : ToAccountAsync(db, customerId, AppRoles.Customer, family, eventId, resourceType, resourceId, customerRoute, vi, en, email, ct);

    internal static async Task ToRoleAsync(AppDbContext db, string role, string family, string eventId,
        string resourceType, string resourceId, string route, string vi, string en, EmailMode email, CancellationToken ct,
        string? excludedUser = null)
    {
        var ids = await (from u in db.Users.AsNoTracking()
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where u.IsActive && r.Name == role && u.Id != excludedUser select u.Id).Distinct().ToListAsync(ct);
        foreach (var id in ids)
            await ToAccountAsync(db, id, role, family, eventId, resourceType, resourceId, route, vi, en, email, ct);
    }

    internal static async Task ToAccountAsync(AppDbContext db, string userId, string? requiredRole, string family,
        string eventId, string resourceType, string resourceId, string route, string vi, string en, EmailMode email,
        CancellationToken ct, bool webVisible = true, Guid? wishlistVariantId = null)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && (u.IsActive || (family == "N02" && u.ClosedAtUtc == null)), ct);
        if (user is null) return;
        if (requiredRole is not null && !await (from ur in db.UserRoles join role in db.Roles on ur.RoleId equals role.Id
            where ur.UserId == userId && role.Name == requiredRole select ur).AnyAsync(ct)) return;
        var key = $"{family}|{eventId}|{userId}|v1";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var id = new Guid(bytes.AsSpan(0, 16));
        if (db.Notifications.Local.Any(n => n.Id == id) || await db.Notifications.AnyAsync(n => n.Id == id, ct)) return;
        db.Notifications.Add(new Notification
        {
            Id = id, RecipientUserId = userId, Category = family == "N33" ? "Restock" : family, SourceEventId = eventId, IsWebVisible = webVisible,
            ResourceType = resourceType, ResourceId = resourceId, RequiredRole = requiredRole,
            TitleVi = vi, TitleEn = en, BodyVi = "Mở Decorex để xem chi tiết.", BodyEn = "Open Decorex for details.",
            ActionUrl = route
        });
        if (email == EmailMode.None || !user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email) ||
            (email == EmailMode.Optional && !user.TransactionalEmailOptIn)) return;
        var enPreferred = user.PreferredLanguage == "en";
        db.OutboxMessages.Add(new OutboxMessage
        {
            NotificationId = id, EventType = family, RecipientUserId = userId, RequiredRole = requiredRole,
            DedupeKey = $"notice:{id:N}:email:v1", RequiresTransactionalEmailConsent = email == EmailMode.Optional,
            WishlistVariantId = email == EmailMode.Wishlist ? wishlistVariantId : null,
            Subject = enPreferred ? en : vi,
            BodyText = enPreferred ? "Open your Decorex account for details." : "Mở tài khoản Decorex để xem chi tiết.",
            Channel = "Email"
        });
    }
}
