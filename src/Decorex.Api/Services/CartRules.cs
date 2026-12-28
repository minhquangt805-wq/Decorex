using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;

namespace Decorex.Api.Services;

internal static class CartRules
{
    // Matches the existing public AddCartItemRequest and UpdateCartItemQuantityRequest line cap.
    public static int ValidateLineQuantity(long quantity)
    {
        if (quantity is < 1 or > 100)
            throw new DomainException("CART_QUANTITY_LIMIT", "A cart line must contain between 1 and 100 units.");
        return (int)quantity;
    }

    public static bool IsVisibleCatalogVariant(ProductVariant variant) => variant.IsActive &&
        variant.Product.IsPublished && !variant.Product.IsDiscontinued && variant.Product.Kind != ProductKind.CustomTemplate;
}
