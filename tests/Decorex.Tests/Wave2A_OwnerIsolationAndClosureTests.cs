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
public sealed class Wave2A_OwnerIsolationAndClosureTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Wave2A_OwnerIsolationAndClosureTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<HttpClient> LoginAsAsync(string email, string password = DevelopmentDataSeeder.DevPassword)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Wave2A_OwnerDeniedAllPrivateCommerceReads_WhileAggregateAnalyticsRemainAllowed()
    {
        var owner = await LoginAsAsync(DevelopmentDataSeeder.OwnerEmail);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);

        var addrs = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(prod!.Variants[0].Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        // Owner MUST be denied (403) on ALL private commerce lists & detail routes!
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/v1/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/orders/{order!.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/orders/{order.Id}/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/v1/after-sales/cases")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/v1/refunds")).StatusCode);

        // Cross-customer denied (403) on order detail & payments
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/orders/{order.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/orders/{order.Id}/payments")).StatusCode);

        // Seller & owning Customer allowed (200)
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/orders/{order.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer1.GetAsync($"/api/v1/orders/{order.Id}")).StatusCode);

        // Owner aggregate analytics still allowed (200)
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/analytics/summary")).StatusCode);
    }

    [Fact]
    public async Task Wave2A_CloseAccount_BlocksOwnerSoleSeller_PendingRefunds_And_ActiveCustomRequests()
    {
        var owner = await LoginAsAsync(DevelopmentDataSeeder.OwnerEmail);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);

        // 1. Owner CANNOT self-close (409 PRIVILEGED_ACCOUNT_CLOSURE_BLOCKED)
        var ownerClose = await owner.PostAsJsonAsync("/api/v1/auth/close-account",
            new CloseAccountRequest(DevelopmentDataSeeder.DevPassword, "Owner attempt"));
        Assert.Equal(HttpStatusCode.Conflict, ownerClose.StatusCode);
        Assert.Contains("PRIVILEGED_ACCOUNT_CLOSURE_BLOCKED", await ownerClose.Content.ReadAsStringAsync());

        // 2. Sole active Seller CANNOT self-close (409 PRIVILEGED_ACCOUNT_CLOSURE_BLOCKED)
        var sellerClose = await seller.PostAsJsonAsync("/api/v1/auth/close-account",
            new CloseAccountRequest(DevelopmentDataSeeder.DevPassword, "Seller attempt"));
        Assert.Equal(HttpStatusCode.Conflict, sellerClose.StatusCode);
        Assert.Contains("PRIVILEGED_ACCOUNT_CLOSURE_BLOCKED", await sellerClose.Content.ReadAsStringAsync());

        // 3. Fresh customer with an active CustomDesignRequest CANNOT close account (409)
        var policies = await _guest.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        var email = $"w2a-close-{Guid.NewGuid():N}@decorex.local";
        var pwd = "StrongPassword@123";
        var reg = await (await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, pwd, "W2A Close User", "vi",
                policies!.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList())))
            .Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        var ver = await (await _guest.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(email, reg!.DevVerificationOtp!, false)))
            .Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);

        var custClient = _factory.CreateClient();
        custClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ver!.AccessToken);

        var custom = await (await custClient.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Active Custom Blanket", "Wool blanket", 500_000, null)))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);

        var closeWithCustom = await custClient.PostAsJsonAsync("/api/v1/auth/close-account",
            new CloseAccountRequest(pwd, "Try close with active custom"));
        Assert.Equal(HttpStatusCode.Conflict, closeWithCustom.StatusCode);
        Assert.Contains("ACCOUNT_CLOSURE_BLOCKED_PENDING_OBLIGATIONS", await closeWithCustom.Content.ReadAsStringAsync());

        // Cancel custom request -> now customer has NO active orders/customs/refunds -> closure succeeds (204)!
        (await custClient.PostAsync($"/api/v1/custom-requests/{custom!.Id}/cancel", null)).EnsureSuccessStatusCode();
        var closeOk = await custClient.PostAsJsonAsync("/api/v1/auth/close-account",
            new CloseAccountRequest(pwd, "Clean closure"));
        Assert.Equal(HttpStatusCode.NoContent, closeOk.StatusCode);
    }
}
