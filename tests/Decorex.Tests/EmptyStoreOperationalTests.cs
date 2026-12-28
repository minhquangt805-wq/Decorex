using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Controllers;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Decorex.Tests;

/// <summary>
/// Targeted Empty Store Operational Acceptance Test:
/// - Starts from a completely empty PostgreSQL database (`decorex_empty_test`) with DevSeed:Enabled=false
/// - Bootstraps ONLY Roles, Vietnam reference localities, and the initial Owner account
/// - Verifies ZERO sample products/categories/occasions/orders exist on fresh startup
/// - Executes all 9 operational steps strictly through public & authenticated HTTP APIs
///   (zero direct DB inserts for business data!)
/// </summary>
public sealed class EmptyStoreOperationalTests
{
    private const string BootstrapOwnerEmail = "bootstrap-owner@decorex.local";
    private const string BootstrapOwnerPass = "BootstrapOwner@123";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static string EmptyStoreConnectionString =>
        (Environment.GetEnvironmentVariable("DECOREX_TEST_CONNECTION")
         ?? "Host=127.0.0.1;Port=55440;Database=decorex_test;Username=postgres;Password=postgres_dev_only")
        .Replace("Database=decorex_test", "Database=decorex_empty_test", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task EmptyStore_Full9StepOperationalWorkflow_And_MediaSeparation_PassEndToEnd()
    {
        // Clean empty database first (ensures zero leftover business rows)
        await using var prepFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:DefaultConnection", EmptyStoreConnectionString);
            b.UseSetting("Bootstrap:AutoMigrate", "false");
            b.UseSetting("DevSeed:Enabled", "false");
        });
        using (var prepScope = prepFactory.Services.CreateScope())
        {
            var db = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureDeletedAsync();
        }

        // Boot fresh Empty Store with DevSeed:Enabled=false and ONLY BootstrapOwner configured
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:DefaultConnection", EmptyStoreConnectionString);
            b.UseSetting("Bootstrap:AutoMigrate", "true");
            b.UseSetting("DevSeed:Enabled", "false");
            b.UseSetting("BootstrapOwner:Email", BootstrapOwnerEmail);
            b.UseSetting("BootstrapOwner:TemporaryPassword", BootstrapOwnerPass);
            b.UseSetting("Providers:PaymentMode", "LocalSimulation");
            b.UseSetting("Providers:ShippingMode", "LocalSimulation");
            b.UseSetting("Providers:EmailMode", "LocalSimulation");
            b.UseSetting("Providers:AiMode", "LocalSimulation");
            b.UseSetting("Providers:SePayWebhookSecret", "empty-store-webhook-secret");
        });

        var guest = factory.CreateClient();

        // Verify ZERO dev sample products, categories, or occasions exist on fresh bootstrap!
        var initialProducts = await guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>("/api/v1/catalog/products", JsonOpts);
        var initialCategories = await guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var initialOccasions = await guest.GetFromJsonAsync<List<OccasionDto>>("/api/v1/catalog/occasions", JsonOpts);
        Assert.Empty(initialProducts!.Items);
        Assert.Empty(initialCategories!);
        Assert.Empty(initialOccasions!);

        // Reference localities ARE bootstrapped
        var provinces = await guest.GetFromJsonAsync<List<ProvinceDto>>("/api/v1/localities/provinces", JsonOpts);
        Assert.NotEmpty(provinces!);

        // --- STEP 1: Owner logs in & creates/invites Seller account ---
        var owner = await LoginAsync(factory, BootstrapOwnerEmail, BootstrapOwnerPass);
        var ownerChecklistBefore = await owner.GetFromJsonAsync<OnboardingChecklistDto>("/api/v1/onboarding/checklist", JsonOpts);
        Assert.False(ownerChecklistBefore!.Completed);

        var inv = await (await owner.PostAsJsonAsync("/api/v1/owner/sellers/invite",
            new InviteSellerRequest("founder-seller@decorex.local", "Founder Crochet Seller")))
            .Content.ReadFromJsonAsync<InviteSellerResponse>(JsonOpts);
        Assert.NotNull(inv);

        var acceptResp = await guest.PostAsJsonAsync("/api/v1/auth/accept-seller-invitation",
            new AcceptSellerInvitationRequest("founder-seller@decorex.local", inv!.InvitationToken!, "SellerSecret@123"));
        acceptResp.EnsureSuccessStatusCode();

        // --- STEP 2 & 3: Seller first-login onboarding & store configuration ---
        var seller = await LoginAsync(factory, "founder-seller@decorex.local", "SellerSecret@123");
        var sellerChecklistBefore = await seller.GetFromJsonAsync<OnboardingChecklistDto>("/api/v1/onboarding/checklist", JsonOpts);
        Assert.False(sellerChecklistBefore!.Completed);

        // Step 4 (part A): Seller creates Category, Occasion, PackingProfile BEFORE store setup to test draft->publish prerequisite gate
        var cat = await (await seller.PostAsJsonAsync("/api/v1/catalog/categories",
            new UpsertCategoryRequest("crochet-bags", "Túi Len Thủ Công", "Handmade Crochet Bags")))
            .Content.ReadFromJsonAsync<CategoryDto>(JsonOpts);
        var occ = await (await seller.PostAsJsonAsync("/api/v1/catalog/occasions",
            new UpsertOccasionRequest("summer-trip", "Du Lịch Hè", "Summer Trip", 1)))
            .Content.ReadFromJsonAsync<OccasionDto>(JsonOpts);
        var pack = await (await seller.PostAsJsonAsync("/api/v1/catalog/packing-profiles",
            new UpsertPackingProfileRequest("Tote Bag Box 450g", 450, 28, 22, 10, true)))
            .Content.ReadFromJsonAsync<PackingProfileDto>(JsonOpts);

        // --- STEP 5 & 6: Seller uploads public product image & saves product as DRAFT ---
        using var publicImgForm = new MultipartFormDataContent();
        var pngHeader = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 });
        pngHeader.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        publicImgForm.Add(pngHeader, "file", "daisy-tote.png");
        publicImgForm.Add(new StringContent("PublicCatalog"), "scope");

        var publicUploadResp = await seller.PostAsync("/api/v1/media", publicImgForm);
        Assert.Equal(HttpStatusCode.Created, publicUploadResp.StatusCode);
        var publicMedia = await publicUploadResp.Content.ReadFromJsonAsync<MediaAssetDto>(JsonOpts);

        // Guest CAN download public product image (200 OK) without authentication!
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(publicMedia!.DownloadUrl)).StatusCode);

        // Create product as DRAFT (IsPublished = false)
        var draftProdResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            "daisy-crochet-tote", "Túi Tote Hoa Cúc Len", "Daisy Crochet Tote Bag",
            "Móc tay 100% từ sợi cotton mềm.", "100% hand-crocheted cotton tote.",
            cat!.Id, occ!.Id, ProductKind.Stocked, IsPublished: false,
            new List<CreateProductVariantRequest>
            {
                new("TOTE-DSY-M", "Size M - Kem", "Size M - Cream", 390_000, 5, AllowBackorder: true, BackorderCapacityLimit: 10, EstimatedLeadTimeDays: 4, pack!.Id)
            }));
        Assert.Equal(HttpStatusCode.Created, draftProdResp.StatusCode);
        var draftProd = await draftProdResp.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);

        // Attach uploaded public image to draft product
        (await seller.PutAsJsonAsync($"/api/v1/catalog/products/{draftProd!.Id}", new UpdateProductRequest(
            draftProd.NameVi, draftProd.NameEn, draftProd.DescriptionVi, draftProd.DescriptionEn,
            cat.Id, occ.Id, IsPublished: false, PrimaryImageUrl: publicMedia.DownloadUrl))).EnsureSuccessStatusCode();

        // Draft product is NOT visible to Guest yet & CANNOT be published before store profile/pickup is configured (409 PREREQUISITE_MISSING!)
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/v1/catalog/products/daisy-crochet-tote")).StatusCode);
        var publishBeforeConfig = await seller.PostAsync($"/api/v1/catalog/products/{draftProd.Id}/publish", null);
        Assert.Equal(HttpStatusCode.Conflict, publishBeforeConfig.StatusCode);
        Assert.Contains("PREREQUISITE_MISSING", await publishBeforeConfig.Content.ReadAsStringAsync());

        // Seller now configures Store Settings (brand, contact, official 2-tier pickup locality, deposits, COD) & verifies providers
        (await seller.PutAsJsonAsync("/api/v1/store/settings", new UpdateStoreSettingsRequest(
            "Tiệm Len Mới Khai Trương", "Fresh Handmade Wool Studio",
            "0909888777", "founder-seller@decorex.local",
            "25 Lý Thường Kiệt", "01", "00004",
            IsStorePaused: false, CodEnabled: true, MaxCodAmountVnd: 1_500_000,
            DefaultCatalogDepositPercent: 0, MadeToOrderDepositPercent: 30, CustomOrderDepositPercent: 50,
            GlobalBackorderCapacityLimit: 20,
            ManualAlternateCarrierEnabled: false, LoyaltyProgramEnabled: true, FreeAiAssistantEnabled: true))).EnsureSuccessStatusCode();
        (await seller.PostAsync("/api/v1/store/verify-providers", null)).EnsureSuccessStatusCode();

        // Seller publishes product AFTER prerequisites satisfied -> 200 OK
        var publishAfterConfig = await seller.PostAsync($"/api/v1/catalog/products/{draftProd.Id}/publish", null);
        publishAfterConfig.EnsureSuccessStatusCode();

        var sellerChecklistAfter = await seller.GetFromJsonAsync<OnboardingChecklistDto>("/api/v1/onboarding/checklist", JsonOpts);
        Assert.True(sellerChecklistAfter!.Completed);

        // --- STEP 7: Customer registers with required policies + verifies email OTP, discovers published product, places & pays order ---
        var regPolicies = await guest.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        Assert.NotNull(regPolicies);
        Assert.NotEmpty(regPolicies!);
        var regResp = await guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest("first-buyer@decorex.local", "BuyerPass@123", "Pham Thao Vy", "vi",
                regPolicies.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList()));
        regResp.EnsureSuccessStatusCode();
        var regBody = await regResp.Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        Assert.True(regBody!.EmailVerificationRequired);
        Assert.NotNull(regBody.DevVerificationOtp);
        (await guest.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest("first-buyer@decorex.local", regBody.DevVerificationOtp!, IssueCookie: false))).EnsureSuccessStatusCode();
        var customer = await LoginAsync(factory, "first-buyer@decorex.local", "BuyerPass@123");

        // Customer cannot upload PublicCatalog media (403 Forbidden!)
        using var illegalPubForm = new MultipartFormDataContent();
        var png2 = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 });
        png2.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        illegalPubForm.Add(png2, "file", "unauthorized-catalog.png");
        illegalPubForm.Add(new StringContent("PublicCatalog"), "scope");
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsync("/api/v1/media", illegalPubForm)).StatusCode);

        // Customer uploads PRIVATE custom-design media -> Guest gets 401, Owner gets 403, Customer & Seller get 200!
        using var privForm = new MultipartFormDataContent();
        var png3 = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 });
        png3.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        privForm.Add(png3, "file", "my-private-sketch.png");
        privForm.Add(new StringContent("PrivateCustomRequest"), "scope");
        var privMedia = await (await customer.PostAsync("/api/v1/media", privForm))
            .Content.ReadFromJsonAsync<MediaAssetDto>(JsonOpts);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(privMedia!.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(privMedia.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer.GetAsync(privMedia.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync(privMedia.DownloadUrl)).StatusCode);

        // Customer discovers published product, adds address, adds to cart, places order
        var discovered = await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/daisy-crochet-tote", JsonOpts);
        Assert.NotNull(discovered);
        Assert.Equal(publicMedia.DownloadUrl, discovered!.PrimaryImageUrl);

        var hcmWards = await guest.GetFromJsonAsync<List<WardDto>>("/api/v1/localities/provinces/79/wards?limit=5", JsonOpts);
        Assert.NotNull(hcmWards);
        Assert.NotEmpty(hcmWards!);
        var custAddr = await (await customer.PostAsJsonAsync("/api/v1/addresses",
            new UpsertCustomerAddressRequest("Pham Thao Vy", "0955555555", "79", hcmWards[0].Code, "99 Dong Khoi", true)))
            .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);

        (await customer.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(discovered.Variants[0].Id, 1))).EnsureSuccessStatusCode();
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(custAddr!.Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(390_000, order!.Items[0].UnitPriceVnd);

        // --- STEP 8: Simulated payment settles order, Seller processes order & updates inventory ---
        var ob = order.Obligations[0];
        using var whReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay")
        {
            Content = JsonContent.Create(new SePayWebhookPayload($"EMPTY-PAY-{Guid.NewGuid():N}", "in", ob.AmountVnd, $"CK {ob.PaymentReference}", "SIM", "000"))
        };
        whReq.Headers.TryAddWithoutValidation("Authorization", "Apikey empty-store-webhook-secret");
        (await guest.SendAsync(whReq)).EnsureSuccessStatusCode();

        (await seller.PatchAsJsonAsync($"/api/v1/orders/{order.Id}/items/{order.Items[0].Id}/preparation-status",
            new UpdateItemPreparationRequest(ItemPreparationStatus.ReadyToShip))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{order.Shipments[0].Id}/dispatch",
            new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PatchAsJsonAsync($"/api/v1/catalog/variants/{discovered.Variants[0].Id}/inventory",
            new AdjustInventoryRequest(OnHandDelta: 10, AllowBackorder: true, BackorderCapacityLimit: 15, PriceVnd: 450_000, Reason: "Restock & price update"))).EnsureSuccessStatusCode();

        // --- STEP 9: Seller edits, hides, republishes, and discontinues product WITHOUT corrupting existing order ---
        (await seller.PutAsJsonAsync($"/api/v1/catalog/products/{draftProd.Id}", new UpdateProductRequest(
            "Túi Tote Hoa Cúc (Bản Mới)", "Daisy Crochet Tote v2", draftProd.DescriptionVi, draftProd.DescriptionEn,
            cat.Id, occ.Id, IsPublished: true, PrimaryImageUrl: publicMedia.DownloadUrl))).EnsureSuccessStatusCode();

        // Hide -> hidden from Guest (404)
        (await seller.PostAsync($"/api/v1/catalog/products/{draftProd.Id}/hide", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/v1/catalog/products/daisy-crochet-tote")).StatusCode);

        // Republish -> visible to Guest again (200)
        (await seller.PostAsync($"/api/v1/catalog/products/{draftProd.Id}/publish", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/v1/catalog/products/daisy-crochet-tote")).StatusCode);

        // Discontinue -> hidden from Guest (404), cannot be republished (400), cannot be added to cart (404/400)
        (await seller.PostAsync($"/api/v1/catalog/products/{draftProd.Id}/discontinue", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/v1/catalog/products/daisy-crochet-tote")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await seller.PostAsync($"/api/v1/catalog/products/{draftProd.Id}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await customer.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(discovered.Variants[0].Id, 1))).StatusCode);

        // Existing order snapshots remain 100% uncorrupted (original name & original 390,000 VND unit price!)
        var historicalOrder = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(390_000, historicalOrder!.Items[0].UnitPriceVnd);
        Assert.Contains("Túi Tote Hoa Cúc Len", historicalOrder.Items[0].ProductNameSnapshot);
        Assert.Equal(order.TotalAmountVnd, historicalOrder.TotalAmountVnd);
    }

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> factory, string email, string password)
    {
        var c = factory.CreateClient();
        var resp = await c.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, IssueCookie: false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return c;
    }
}
