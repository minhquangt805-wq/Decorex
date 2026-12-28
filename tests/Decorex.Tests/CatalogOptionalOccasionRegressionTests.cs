using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class CatalogOptionalOccasionRegressionTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public CatalogOptionalOccasionRegressionTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<HttpClient> LoginSellerAsync()
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(DevelopmentDataSeeder.SellerEmail, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task CreateAndEditProduct_OptionalOccasion_OmittedEmptyInvalidAndClearing_MaintainCoherentInvariant()
    {
        var seller = await LoginSellerAsync();
        var categories = await _guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var occasions = await _guest.GetFromJsonAsync<List<OccasionDto>>("/api/v1/catalog/occasions", JsonOpts);
        Assert.NotEmpty(categories!);
        Assert.NotEmpty(occasions!);

        var catId = categories![0].Id;
        var occ1 = occasions![0].Id;
        var missingOccId = Guid.NewGuid();
        var variant = new List<CreateProductVariantRequest>
        {
            new($"OCC-REG-{Guid.NewGuid():N}"[..16], "Mặc định", "Default", 150_000, 5, false, 0, 2, null)
        };

        // 1. Live UI regression: omitted/null occasionId + empty occasionIds=[] MUST succeed (201), NOT 500 FK error!
        var emptyArrResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"no-occ-empty-{Guid.NewGuid():N}"[..24], "Sản phẩm không dịp", "No Occasion Product",
            "Mô tả", "Description", catId, OccasionId: null, ProductKind.Stocked, IsPublished: false,
            Variants: variant, OccasionIds: new List<Guid>()));
        Assert.Equal(HttpStatusCode.Created, emptyArrResp.StatusCode);
        var createdEmpty = await emptyArrResp.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Null(createdEmpty!.Occasion);
        Assert.Empty(createdEmpty.Occasions!);

        // 2. Omitted/null occasionId + null occasionIds MUST also succeed (201)
        var omittedResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"no-occ-null-{Guid.NewGuid():N}"[..24], "Sản phẩm bỏ trống dịp", "Omitted Occasion Product",
            "Mô tả", "Description", catId, OccasionId: null, ProductKind.Stocked, IsPublished: false,
            Variants: new List<CreateProductVariantRequest>
            {
                new($"OCC-OM-{Guid.NewGuid():N}"[..16], "Mặc định", "Default", 160_000, 3, false, 0, 2, null)
            },
            OccasionIds: null));
        Assert.Equal(HttpStatusCode.Created, omittedResp.StatusCode);
        var createdNull = await omittedResp.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Null(createdNull!.Occasion);
        Assert.Empty(createdNull.Occasions!);

        // 3. Invalid / non-existent occasionId or occasionIds MUST return 400 INVALID_OCCASION (never 500!)
        var badLegacyResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"bad-occ-1-{Guid.NewGuid():N}"[..24], "Bad 1", "Bad 1", "Desc", "Desc", catId,
            OccasionId: missingOccId, ProductKind.Stocked, false,
            Variants: new List<CreateProductVariantRequest> { new($"BAD1-{Guid.NewGuid():N}"[..16], "V", "V", 100_000, 1, false, 0, 1, null) }));
        Assert.Equal(HttpStatusCode.BadRequest, badLegacyResp.StatusCode);
        Assert.Contains("INVALID_OCCASION", await badLegacyResp.Content.ReadAsStringAsync());

        var badListResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"bad-occ-2-{Guid.NewGuid():N}"[..24], "Bad 2", "Bad 2", "Desc", "Desc", catId,
            OccasionId: null, ProductKind.Stocked, false,
            Variants: new List<CreateProductVariantRequest> { new($"BAD2-{Guid.NewGuid():N}"[..16], "V", "V", 100_000, 1, false, 0, 1, null) },
            OccasionIds: new List<Guid> { occ1, missingOccId }));
        Assert.Equal(HttpStatusCode.BadRequest, badListResp.StatusCode);
        Assert.Contains("INVALID_OCCASION", await badListResp.Content.ReadAsStringAsync());

        var emptyGuidResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"bad-occ-3-{Guid.NewGuid():N}"[..24], "Bad 3", "Bad 3", "Desc", "Desc", catId,
            OccasionId: Guid.Empty, ProductKind.Stocked, false,
            Variants: new List<CreateProductVariantRequest> { new($"BAD3-{Guid.NewGuid():N}"[..16], "V", "V", 100_000, 1, false, 0, 1, null) }));
        Assert.Equal(HttpStatusCode.BadRequest, emptyGuidResp.StatusCode);
        Assert.Contains("INVALID_OCCASION", await emptyGuidResp.Content.ReadAsStringAsync());

        // 4. Tag update: set valid occasion -> both Occasion and Occasions updated; then clear with [] -> BOTH cleared (legacy pointer NOT preserved!)
        var tagged = await (await seller.PutAsJsonAsync($"/api/v1/catalog/products/{createdEmpty.Id}/tags",
            new UpdateProductTagsRequest(new List<Guid> { occ1 }, null)))
            .Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Equal(occ1, tagged!.Occasion!.Id);
        Assert.Single(tagged.Occasions!);

        var clearedViaTags = await (await seller.PutAsJsonAsync($"/api/v1/catalog/products/{createdEmpty.Id}/tags",
            new UpdateProductTagsRequest(new List<Guid>(), null)))
            .Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Null(clearedViaTags!.Occasion);
        Assert.Empty(clearedViaTags.Occasions!);

        // Invalid occasion on tags update -> 400 INVALID_OCCASION
        var badTagsResp = await seller.PutAsJsonAsync($"/api/v1/catalog/products/{createdEmpty.Id}/tags",
            new UpdateProductTagsRequest(new List<Guid> { missingOccId }, null));
        Assert.Equal(HttpStatusCode.BadRequest, badTagsResp.StatusCode);
        Assert.Contains("INVALID_OCCASION", await badTagsResp.Content.ReadAsStringAsync());

        // 5. PUT /api/v1/catalog/products/{id}: assign occasion -> coherent; clear with null + [] -> coherent; invalid -> 400!
        var editedWithOcc = await (await seller.PutAsJsonAsync($"/api/v1/catalog/products/{createdEmpty.Id}",
            new UpdateProductRequest("Updated Vi", "Updated En", "Desc Vi", "Desc En", catId, occ1, false, null, new List<Guid> { occ1 })))
            .Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Equal(occ1, editedWithOcc!.Occasion!.Id);
        Assert.Single(editedWithOcc.Occasions!);

        var editedCleared = await (await seller.PutAsJsonAsync($"/api/v1/catalog/products/{createdEmpty.Id}",
            new UpdateProductRequest("Updated Vi 2", "Updated En 2", "Desc Vi", "Desc En", catId, null, false, null, new List<Guid>())))
            .Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Null(editedCleared!.Occasion);
        Assert.Empty(editedCleared.Occasions!);

        var badEditResp = await seller.PutAsJsonAsync($"/api/v1/catalog/products/{createdEmpty.Id}",
            new UpdateProductRequest("Bad Edit", "Bad Edit", "Desc", "Desc", catId, missingOccId, false, null));
        Assert.Equal(HttpStatusCode.BadRequest, badEditResp.StatusCode);
        Assert.Contains("INVALID_OCCASION", await badEditResp.Content.ReadAsStringAsync());
    }
}
