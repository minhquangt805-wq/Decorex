using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class P0_4_SessionsCsrfEmailClosureCapabilitiesTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public P0_4_SessionsCsrfEmailClosureCapabilitiesTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(string email, string password = DevelopmentDataSeeder.DevPassword)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task PerDeviceSessions_RevokeSingle_And_RevokeAll_EnforcedImmediately()
    {
        var (deviceA, _) = await LoginAsync(DevelopmentDataSeeder.Customer2Email);
        var (deviceB, _) = await LoginAsync(DevelopmentDataSeeder.Customer2Email);

        var sessions = await deviceA.GetFromJsonAsync<List<UserSessionDto>>("/api/v1/auth/sessions", JsonOpts);
        Assert.NotNull(sessions);
        var currentA = sessions!.First(s => s.IsCurrent);

        // Revoke ONLY Device A
        (await deviceA.PostAsync($"/api/v1/auth/sessions/{currentA.SessionId}/revoke", null)).EnsureSuccessStatusCode();

        // Device A is IMMEDIATELY rejected (401), while Device B remains valid (200)!
        Assert.Equal(HttpStatusCode.Unauthorized, (await deviceA.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deviceB.GetAsync("/api/v1/auth/me")).StatusCode);

        // Revoke-all terminates Device B too
        (await deviceB.PostAsync("/api/v1/auth/sessions/revoke-all", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await deviceB.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task CookieAuthenticatedMutatingRequest_EnforcesFailClosedCsrfToken()
    {
        var cookieClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });

        // Login with Cookie (NO Bearer token)
        var loginResp = await cookieClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(DevelopmentDataSeeder.Customer1Email, DevelopmentDataSeeder.DevPassword, IssueCookie: true));
        loginResp.EnsureSuccessStatusCode();

        // GET works with cookie
        Assert.Equal(HttpStatusCode.OK, (await cookieClient.GetAsync("/api/v1/auth/me")).StatusCode);

        // Mutating POST WITHOUT X-CSRF-TOKEN MUST fail closed (403 CSRF_TOKEN_INVALID)!
        var noCsrfResp = await cookieClient.PostAsync("/api/v1/auth/logout", null);
        Assert.Equal(HttpStatusCode.Forbidden, noCsrfResp.StatusCode);
        Assert.Contains("CSRF_TOKEN_INVALID", await noCsrfResp.Content.ReadAsStringAsync());

        // Fetch CSRF token and retry with X-CSRF-TOKEN header -> 204 NoContent!
        var csrf = await cookieClient.GetFromJsonAsync<CsrfTokenResponse>("/api/v1/auth/csrf-token", JsonOpts);
        Assert.NotNull(csrf);
        Assert.False(string.IsNullOrWhiteSpace(csrf!.Token));

        using var withCsrf = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        withCsrf.Headers.Add(csrf.HeaderName, csrf.Token);
        var okResp = await cookieClient.SendAsync(withCsrf);
        Assert.Equal(HttpStatusCode.NoContent, okResp.StatusCode);
    }

    [Fact]
    public async Task EmailChange_And_AccountClosure_EnforceOtpReauthAndPendingObligationGuard()
    {
        var policies = await _guest.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        var email1 = $"p04-user-{Guid.NewGuid():N}@decorex.local";
        var email2 = $"p04-new-{Guid.NewGuid():N}@decorex.local";
        var pwd = "StrongPassword@123";

        // Register & verify
        var reg = await (await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email1, pwd, "P04 Test User", "vi",
                AcceptedPolicies: policies!.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList())))
            .Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        var verified = await (await _guest.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(email1, reg!.DevVerificationOtp!, false)))
            .Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);

        var oldClient = _factory.CreateClient();
        oldClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", verified!.AccessToken);

        // Request email change with password re-auth
        var reqChange = await (await oldClient.PostAsJsonAsync("/api/v1/auth/change-email/request",
            new RequestEmailChangeRequest(pwd, email2)))
            .Content.ReadFromJsonAsync<RequestEmailChangeResponse>(JsonOpts);
        Assert.Equal(email2, reqChange!.PendingNewEmail);
        Assert.False(string.IsNullOrWhiteSpace(reqChange.DevVerificationOtp));

        // Confirm email change -> rotates SecurityStamp (oldClient becomes 401), returns new valid JWT
        var confirmed = await (await oldClient.PostAsJsonAsync("/api/v1/auth/change-email/confirm",
            new ConfirmEmailChangeRequest(email2, reqChange.DevVerificationOtp!)))
            .Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        Assert.Equal(email2, confirmed!.User.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("/api/v1/auth/me")).StatusCode);

        var newClient = _factory.CreateClient();
        newClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", confirmed.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await newClient.GetAsync("/api/v1/auth/me")).StatusCode);

        // Add address & place pending order -> account closure MUST be blocked (409 ACCOUNT_CLOSURE_BLOCKED_PENDING_OBLIGATIONS)!
        var addr = await (await newClient.PostAsJsonAsync("/api/v1/addresses",
            new UpsertCustomerAddressRequest("P04 User", "0909123456", "VN-HN", "VN-HN-001", "10 Street", true)))
            .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        (await newClient.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addr!.Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(prod!.Variants[0].Id, 1)))).EnsureSuccessStatusCode();

        var blockedClose = await newClient.PostAsJsonAsync("/api/v1/auth/close-account",
            new CloseAccountRequest(pwd, "Leaving with pending order"));
        Assert.Equal(HttpStatusCode.Conflict, blockedClose.StatusCode);
        Assert.Contains("ACCOUNT_CLOSURE_BLOCKED_PENDING_OBLIGATIONS", await blockedClose.Content.ReadAsStringAsync());

        // Fresh user with ZERO active orders closes account cleanly -> subsequent token & login blocked!
        var email3 = $"p04-close-{Guid.NewGuid():N}@decorex.local";
        var reg3 = await (await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email3, pwd, "Close Cleanly", "vi",
                AcceptedPolicies: policies!.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList())))
            .Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        var ver3 = await (await _guest.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(email3, reg3!.DevVerificationOtp!, false)))
            .Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client3 = _factory.CreateClient();
        client3.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ver3!.AccessToken);

        var okClose = await client3.PostAsJsonAsync("/api/v1/auth/close-account",
            new CloseAccountRequest(pwd, "No longer needed"));
        Assert.Equal(HttpStatusCode.NoContent, okClose.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client3.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task OwnerAssignedPrivilegedIntegrationCapability_EnforcedWithoutGivingOwnerCommercialAccess()
    {
        var (owner, _) = await LoginAsync(DevelopmentDataSeeder.OwnerEmail);
        var (seller, sellerAuth) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);

        // Owner CANNOT call Seller provider rotation directly (403)
        var ownerDirect = await owner.PostAsJsonAsync("/api/v1/store/integrations/rotate-config",
            new RotateProviderConfigRequest("payment", "LocalSimulation"));
        Assert.Equal(HttpStatusCode.Forbidden, ownerDirect.StatusCode);

        // Owner revokes Seller's privileged integration capability
        (await owner.PutAsJsonAsync($"/api/v1/owner/sellers/{sellerAuth.User.Id}/capabilities",
            new UpdateSellerCapabilitiesRequest(CanManageProviderIntegrations: false, Reason: "Audit pause"))).EnsureSuccessStatusCode();

        // Seller is now blocked from rotating provider config (403 PRIVILEGED_CAPABILITY_REQUIRED)
        var blockedSeller = await seller.PostAsJsonAsync("/api/v1/store/integrations/rotate-config",
            new RotateProviderConfigRequest("payment", "LocalSimulation"));
        Assert.Equal(HttpStatusCode.Forbidden, blockedSeller.StatusCode);
        Assert.Contains("PRIVILEGED_CAPABILITY_REQUIRED", await blockedSeller.Content.ReadAsStringAsync());

        // Owner re-grants capability -> Seller succeeds (200)
        (await owner.PutAsJsonAsync($"/api/v1/owner/sellers/{sellerAuth.User.Id}/capabilities",
            new UpdateSellerCapabilitiesRequest(CanManageProviderIntegrations: true, Reason: "Restored"))).EnsureSuccessStatusCode();

        var okSeller = await seller.PostAsJsonAsync("/api/v1/store/integrations/rotate-config",
            new RotateProviderConfigRequest("payment", "LocalSimulation", "sim-key-v2"));
        okSeller.EnsureSuccessStatusCode();
    }
}
