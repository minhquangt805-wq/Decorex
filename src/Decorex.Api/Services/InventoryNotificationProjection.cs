using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared.Security;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

/// <summary>Stage transition-driven notices in the inventory mutation unit of work, never on a mere read.</summary>
internal static class InventoryNotificationProjection
{
    internal static async Task StageChangedVariantsAsync(AppDbContext db, CancellationToken ct)
    {
        var changed = db.ChangeTracker.Entries<ProductVariant>().Where(e => e.State == EntityState.Modified &&
            (e.Property(v => v.OnHandQty).IsModified || e.Property(v => v.ReservedQty).IsModified || e.Property(v => v.CommittedQty).IsModified ||
             e.Property(v => v.AllowBackorder).IsModified || e.Property(v => v.BackorderCapacityLimit).IsModified || e.Property(v => v.BackorderUsedQty).IsModified ||
             e.Property(v => v.LowStockThreshold).IsModified || e.Property(v => v.IsActive).IsModified)).ToList();
        foreach (var entry in changed)
        {
            var v = entry.Entity;
            var product = db.Products.Local.FirstOrDefault(p => p.Id == v.ProductId) ??
                await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == v.ProductId, ct);
            if (product is null || !product.IsPublished || product.IsDiscontinued || product.Kind == ProductKind.CustomTemplate || !v.IsActive) continue;
            // A hidden->published or inactive->active change is not a restock event. Only actual stock/capacity transition.
            if (!entry.Property(x => x.IsActive).OriginalValue) continue;
            long beforeStock = Math.Max(0L, (long)entry.Property(x => x.OnHandQty).OriginalValue - entry.Property(x => x.ReservedQty).OriginalValue - entry.Property(x => x.CommittedQty).OriginalValue);
            long afterStock = v.AvailableQty;
            var beforeBuyable = beforeStock > 0 || (entry.Property(x => x.AllowBackorder).OriginalValue &&
                entry.Property(x => x.BackorderCapacityLimit).OriginalValue > entry.Property(x => x.BackorderUsedQty).OriginalValue);
            var afterBuyable = afterStock > 0 || (v.AllowBackorder && v.BackorderCapacityLimit > v.BackorderUsedQty);
            if (!beforeBuyable && afterBuyable)
            {
                v.AvailabilityEpisode++;
                var eventId = $"availability:{v.Id}:{v.AvailabilityEpisode}";
                var watches = await db.WishlistItems.Where(w => w.VariantId == v.Id && (w.NotifyInAppOnRestock || w.NotifyEmailOnRestock)).ToListAsync(ct);
                foreach (var watch in watches)
                {
                    if (watch.LastNotifiedEpisodeKey == eventId) continue;
                    watch.LastNotifiedEpisodeKey = eventId;
                    await CommerceNotifications.ToAccountAsync(db, watch.CustomerId, AppRoles.Customer, "N33", eventId,
                        "ProductVariant", v.Id.ToString(), $"/products/{product.Slug}?variant={v.Id}",
                        afterStock > 0 ? "Sản phẩm đã có hàng trở lại" : "Sản phẩm đã có thể đặt làm",
                        afterStock > 0 ? "Product is back in stock" : "Product is available to order",
                        watch.NotifyEmailOnRestock ? CommerceNotifications.EmailMode.Wishlist : CommerceNotifications.EmailMode.None,
                        ct, webVisible: watch.NotifyInAppOnRestock, wishlistVariantId: v.Id);
                }
            }
            var prevLow = beforeStock <= entry.Property(x => x.LowStockThreshold).OriginalValue;
            if (!prevLow && afterStock <= v.LowStockThreshold)
            {
                v.LowStockEpisode++;
                var eventId = $"low-stock:{v.Id}:{v.LowStockEpisode}";
                foreach (var role in new[] { AppRoles.Seller, AppRoles.Owner })
                    await CommerceNotifications.ToRoleAsync(db, role, "N32", eventId, "ProductVariant", v.Id.ToString(),
                        role == AppRoles.Seller ? $"/seller/catalog/{product.Id}" : "/owner/dashboard",
                        "Tồn kho đã xuống ngưỡng cảnh báo", "Available stock reached alert threshold", CommerceNotifications.EmailMode.None, ct);
            }
        }
    }
}
