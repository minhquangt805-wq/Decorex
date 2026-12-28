using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Controllers;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave2D_MediaSecurityAndHiddenReviewTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Valid minimal 1x1 PNG magic header + bytes
    private static readonly byte[] MinimalPng =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
    };

    // Valid minimal PDF magic header
    private static readonly byte[] MinimalPdf =
    {
        0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34
    };

    public Wave2D_MediaSecurityAndHiddenReviewTests(DecorexApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(string email, string password = DevelopmentDataSeeder.DevPassword)
    {
        var c = _factory.CreateClient();
        var r = await c.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        r.EnsureSuccessStatusCode();
        var auth = (await r.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts))!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (c, auth);
    }

    private static MultipartFormDataContent BuildUploadForm(
        byte[] content, string fileName, string contentType, MediaAccessScope scope, Guid? relatedEntityId = null)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(scope.ToString()), "scope");
        if (relatedEntityId.HasValue)
            form.Add(new StringContent(relatedEntityId.Value.ToString()), "relatedEntityId");
        return form;
    }

    [Fact]
    public async Task Wave2D_UploadOwnership_PurposeRestrictions_And_OwnerPrivateDenial_Enforced()
    {
        var (owner, _) = await LoginAsync(DevelopmentDataSeeder.OwnerEmail);
        var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer1, _) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var (customer2, _) = await LoginAsync(DevelopmentDataSeeder.Customer2Email);

        // Customer1 creates a private custom request & opens own support conversation
        var customReq = await (await customer1.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("W2D Private Bear", "Custom knit bear", 350_000, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)))))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        var supportConv = await customer1.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", JsonOpts);

        // 1. Cross-customer upload IDOR: Customer2 MUST be denied (403) uploading media linked to Customer1's custom request or support conversation!
        var c2CustomUpload = await customer2.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPng, "hijack.png", "image/png", MediaAccessScope.PrivateCustomRequest, customReq!.Id));
        Assert.Equal(HttpStatusCode.Forbidden, c2CustomUpload.StatusCode);

        var c2SupportUpload = await customer2.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPng, "hijack.png", "image/png", MediaAccessScope.PrivateSupportChat, supportConv!.Id));
        Assert.Equal(HttpStatusCode.Forbidden, c2SupportUpload.StatusCode);

        // 2. Owner MUST be denied (403) uploading ANY private commerce media!
        var ownerPrivateUpload = await owner.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPng, "owner.png", "image/png", MediaAccessScope.PrivateCustomRequest, customReq.Id));
        Assert.Equal(HttpStatusCode.Forbidden, ownerPrivateUpload.StatusCode);

        // 3. PDF MUST be rejected (400) on image-only scopes: PublicCatalog, PublicReview, PublicAvatar!
        var pdfCatalog = await seller.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPdf, "doc.pdf", "application/pdf", MediaAccessScope.PublicCatalog));
        Assert.Equal(HttpStatusCode.BadRequest, pdfCatalog.StatusCode);

        var pdfReview = await customer1.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPdf, "doc.pdf", "application/pdf", MediaAccessScope.PublicReview));
        Assert.Equal(HttpStatusCode.BadRequest, pdfReview.StatusCode);

        // 4. Customer1 CAN upload to own custom request (201), and StorageKey extension is derived from ContentType (.png), NOT malicious filename (.html)!
        var c1UploadResp = await customer1.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPng, "evil.html", "image/png", MediaAccessScope.PrivateCustomRequest, customReq.Id));
        Assert.Equal(HttpStatusCode.Created, c1UploadResp.StatusCode);
        var uploaded = (await c1UploadResp.Content.ReadFromJsonAsync<MediaAssetDto>(JsonOpts))!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var asset = db.PrivateMediaAssets.Single(m => m.Id == uploaded.Id);
            Assert.EndsWith(".png", asset.StorageKey, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".html", asset.StorageKey, StringComparison.OrdinalIgnoreCase);
        }

        // 5. Owner & Customer2 MUST be denied (403) downloading Customer1's private media; Customer1 & Seller allowed (200)
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/media/{uploaded.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/media/{uploaded.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer1.GetAsync($"/api/v1/media/{uploaded.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/media/{uploaded.Id}")).StatusCode);
    }

    [Fact]
    public async Task Wave2D_HiddenReviewMedia_BlockedForPublicAndOtherUsers_And_PrivateAfterSalesAccessibleByOrderCustomer()
    {
        var guest = _factory.CreateClient();
        var (owner, _) = await LoginAsync(DevelopmentDataSeeder.OwnerEmail);
        var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer1, c1Auth) = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        var (customer2, _) = await LoginAsync(DevelopmentDataSeeder.Customer2Email);

        // 1. Customer1 uploads a PublicReview photo
        var revMediaResp = await customer1.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPng, "review-photo.png", "image/png", MediaAccessScope.PublicReview));
        revMediaResp.EnsureSuccessStatusCode();
        var revMedia = (await revMediaResp.Content.ReadFromJsonAsync<MediaAssetDto>(JsonOpts))!;

        Guid reviewId;
        Guid afterSalesCaseId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var product = db.Products.First();
            var order = db.Orders.FirstOrDefault(o => o.CustomerId == c1Auth.User.Id);
            if (order is null)
            {
                order = new Order
                {
                    OrderNumber = $"W2D-ORD-{Guid.NewGuid():N}"[..18],
                    CustomerId = c1Auth.User.Id,
                    Status = OrderStatus.Completed,
                    RecipientName = "Customer 1",
                    RecipientPhone = "0900000001",
                    StreetLineSnapshot = "123 Test",
                    ProvinceCode = "79",
                    WardCode = "26734",
                    SubtotalVnd = 200_000,
                    TotalAmountVnd = 200_000,
                    PaidAmountVnd = 200_000
                };
                db.Orders.Add(order);
                await db.SaveChangesAsync();
            }

            // Create a hidden-media review linked to revMedia
            var review = new ProductReview
            {
                ProductId = product.Id,
                OrderId = order.Id,
                CustomerId = c1Auth.User.Id,
                Rating = 5,
                Comment = "W2D review with moderated media",
                MediaIdsJson = JsonSerializer.Serialize(new[] { revMedia.Id }),
                IsHidden = false,
                IsMediaHidden = true
            };
            db.ProductReviews.Add(review);
            reviewId = review.Id;

            // Create an after-sales case opened by Seller for Customer1's order
            var asCase = new AfterSalesCase
            {
                OrderId = order.Id,
                OpenedByUserId = "seller-opened-w2d",
                Type = AfterSalesType.Return,
                Status = AfterSalesStatus.Open,
                Reason = "W2D inspection evidence check"
            };
            db.AfterSalesCases.Add(asCase);
            afterSalesCaseId = asCase.Id;

            await db.SaveChangesAsync();
        }

        // Hidden review media MUST NOT be downloadable by guest, Customer2, or Owner (404)!
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/v1/media/{revMedia.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await customer2.GetAsync($"/api/v1/media/{revMedia.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/v1/media/{revMedia.Id}")).StatusCode);

        // Review author (Customer1) and Seller CAN still inspect moderated media (200)
        Assert.Equal(HttpStatusCode.OK, (await customer1.GetAsync($"/api/v1/media/{revMedia.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/media/{revMedia.Id}")).StatusCode);

        // 2. Seller uploads PrivateAfterSales inspection evidence on Customer1's order case
        var sellerEvidenceResp = await seller.PostAsync("/api/v1/media",
            BuildUploadForm(MinimalPng, "inspection.png", "image/png", MediaAccessScope.PrivateAfterSales, afterSalesCaseId));
        sellerEvidenceResp.EnsureSuccessStatusCode();
        var sellerEvidence = (await sellerEvidenceResp.Content.ReadFromJsonAsync<MediaAssetDto>(JsonOpts))!;

        // Customer1 (order owner) MUST be able to download Seller's inspection evidence on their own case (200),
        // while Customer2 and Owner MUST be denied (403)!
        Assert.Equal(HttpStatusCode.OK, (await customer1.GetAsync($"/api/v1/media/{sellerEvidence.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/media/{sellerEvidence.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/media/{sellerEvidence.Id}")).StatusCode);

        // Suppress unused warning
        Assert.NotEqual(Guid.Empty, reviewId);
    }
}
