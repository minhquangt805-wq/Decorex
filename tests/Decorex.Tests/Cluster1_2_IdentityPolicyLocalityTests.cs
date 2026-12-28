using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Shared.Security;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Cluster1_2_IdentityPolicyLocalityTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Cluster1_2_IdentityPolicyLocalityTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<HttpClient> LoginAsAsync(string email, string password = DevelopmentDataSeeder.DevPassword, string? totp = null)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, false, totp));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Cluster1_RegistrationPolicyGate_EmailOtp_Cooldown_And_MfaLifecycle()
    {
        var email = $"c1-buyer-{Guid.NewGuid():N}@decorex.local";

        // 1. Registration without policy acceptance -> 400 POLICY_ACCEPTANCE_REQUIRED
        var noPolicy = await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, "BuyerPass@123", "Nguyen Van A", "vi"));
        Assert.Equal(HttpStatusCode.BadRequest, noPolicy.StatusCode);
        Assert.Contains("POLICY_ACCEPTANCE_REQUIRED", await noPolicy.Content.ReadAsStringAsync());

        // 2. Fetch required registration policies; outdated version -> 409 POLICY_VERSION_CHANGED
        var regPolicies = await _guest.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        Assert.NotNull(regPolicies);
        Assert.True(regPolicies!.Count >= 2);

        var stalePolicies = regPolicies.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber + 99)).ToList();
        var staleResp = await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, "BuyerPass@123", "Nguyen Van A", "vi", stalePolicies));
        Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);
        Assert.Contains("POLICY_VERSION_CHANGED", await staleResp.Content.ReadAsStringAsync());

        // 3. Valid policy acceptance -> 201 Created, NO JWT yet, DevVerificationOtp issued
        var validPolicies = regPolicies.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList();
        var regResp = await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, "BuyerPass@123", "Nguyen Van A", "vi", validPolicies));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regBody = await regResp.Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        Assert.True(regBody!.EmailVerificationRequired);
        Assert.NotNull(regBody.DevVerificationOtp);

        // 4. Unverified account CANNOT login -> 403 EMAIL_NOT_VERIFIED
        var unverifiedLogin = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "BuyerPass@123", false));
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedLogin.StatusCode);
        Assert.Contains("EMAIL_NOT_VERIFIED", await unverifiedLogin.Content.ReadAsStringAsync());

        // 5. Immediate resend hits 60s cooldown -> 429 OTP_RESEND_COOLDOWN
        var resendCooldown = await _guest.PostAsJsonAsync("/api/v1/auth/resend-verification", new ResendVerificationRequest(email));
        Assert.Equal(HttpStatusCode.TooManyRequests, resendCooldown.StatusCode);
        Assert.Contains("OTP_RESEND_COOLDOWN", await resendCooldown.Content.ReadAsStringAsync());

        // 6. Wrong OTP rejected -> 400 INVALID_OTP
        var wrongOtp = await _guest.PostAsJsonAsync("/api/v1/auth/verify-email", new VerifyEmailRequest(email, "000000", false));
        Assert.Equal(HttpStatusCode.BadRequest, wrongOtp.StatusCode);

        // 7. Correct OTP verifies email & returns active JWT
        var verifyResp = await _guest.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(email, regBody.DevVerificationOtp!, false));
        verifyResp.EnsureSuccessStatusCode();
        var verifiedAuth = await verifyResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        Assert.True(verifiedAuth!.User.EmailConfirmed);

        var buyerClient = _factory.CreateClient();
        buyerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", verifiedAuth.AccessToken);

        // 8. Profile update: avatar (PublicAvatar), phone, marketing & leaderboard consent
        using var avatarForm = new MultipartFormDataContent();
        var png = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 });
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        avatarForm.Add(png, "file", "avatar.png");
        avatarForm.Add(new StringContent("PublicAvatar"), "scope");
        var avatarMedia = await (await buyerClient.PostAsync("/api/v1/media", avatarForm))
            .Content.ReadFromJsonAsync<Decorex.Api.Controllers.MediaAssetDto>(JsonOpts);
        Assert.NotNull(avatarMedia);

        var updatedProfile = await (await buyerClient.PutAsJsonAsync("/api/v1/auth/me",
            new UpdateProfileRequest("Nguyen Van A", "en", "0912345678", avatarMedia!.Id, true, true, "WoolLover")))
            .Content.ReadFromJsonAsync<UserProfileDto>(JsonOpts);
        Assert.Equal(avatarMedia.Id, updatedProfile!.AvatarMediaId);
        Assert.True(updatedProfile.LeaderboardPublicConsent);
        Assert.Equal("WoolLover", updatedProfile.LeaderboardDisplayName);

        // 9. TOTP MFA setup (requires re-auth password) -> confirm (returns 8 recovery codes + rotates SecurityStamp) -> login without code fails -> login with TOTP succeeds -> disable
        var mfaSetup = await (await buyerClient.PostAsJsonAsync("/api/v1/auth/mfa/setup", new MfaSetupRequest("BuyerPass@123")))
            .Content.ReadFromJsonAsync<MfaSetupResponse>(JsonOpts);
        Assert.False(string.IsNullOrWhiteSpace(mfaSetup!.SharedSecret));

        var validTotp = TotpHelper.ComputeCode(mfaSetup.SharedSecret, DateTimeOffset.UtcNow);
        var mfaConfirmed = await (await buyerClient.PostAsJsonAsync("/api/v1/auth/mfa/confirm", new MfaConfirmRequest(validTotp)))
            .Content.ReadFromJsonAsync<MfaConfirmResponse>(JsonOpts);
        Assert.Equal(8, mfaConfirmed!.RecoveryCodes.Count);

        var loginNoTotp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "BuyerPass@123", false));
        Assert.Equal(HttpStatusCode.Unauthorized, loginNoTotp.StatusCode);
        Assert.Contains("MFA_REQUIRED", await loginNoTotp.Content.ReadAsStringAsync());

        var loginWithTotp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "BuyerPass@123", false, validTotp));
        loginWithTotp.EnsureSuccessStatusCode();
        var freshAuth = await loginWithTotp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        buyerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", freshAuth!.AccessToken);

        (await buyerClient.PostAsJsonAsync("/api/v1/auth/mfa/disable", new MfaDisableRequest("BuyerPass@123", validTotp))).EnsureSuccessStatusCode();
        (await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "BuyerPass@123", false))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Cluster2_34Provinces_AccentInsensitiveSearch_DraftPolicyIsolation_InviteRevoke_And_DevFixedHoldTtl()
    {
        var owner = await LoginAsAsync(DevelopmentDataSeeder.OwnerEmail);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);

        // 1. Authoritative official 34-province / 3,321-ward VN dataset + checksum meta + accent-insensitive search
        var meta = await _guest.GetFromJsonAsync<LocalityCatalogMetaDto>("/api/v1/localities/meta", JsonOpts);
        Assert.NotNull(meta);
        Assert.Equal(34, meta!.ProvinceCount);
        Assert.Equal(3321, meta.WardCount);
        Assert.False(string.IsNullOrWhiteSpace(meta.ChecksumSha256));

        var hcm = await _guest.GetFromJsonAsync<List<ProvinceDto>>("/api/v1/localities/provinces?search=ho%20chi%20minh", JsonOpts);
        Assert.Contains(hcm!, p => p.Code == "79");

        var dn = await _guest.GetFromJsonAsync<List<ProvinceDto>>("/api/v1/localities/provinces?search=da%20nang", JsonOpts);
        Assert.Contains(dn!, p => p.Code == "48");

        var wards = await _guest.GetFromJsonAsync<List<WardDto>>("/api/v1/localities/provinces/01/wards?search=ba%20dinh", JsonOpts);
        Assert.Contains(wards!, w => w.Code == "00004");

        // 2. Draft policy NEVER leaks to public callers
        var beforePublic = await _guest.GetFromJsonAsync<List<PolicyDocumentDto>>("/api/v1/policies", JsonOpts);
        var returnBefore = beforePublic!.First(p => p.Slug == "return-and-refund");
        var draftResp = await seller.PutAsJsonAsync("/api/v1/policies/return-and-refund",
            new UpdatePolicyRequest("SECRET DRAFT TITLE", "SECRET DRAFT TITLE", "Draft body", "Draft body", PublishNow: false));
        draftResp.EnsureSuccessStatusCode();

        var afterPublic = await _guest.GetFromJsonAsync<List<PolicyDocumentDto>>("/api/v1/policies", JsonOpts);
        var returnAfter = afterPublic!.First(p => p.Slug == "return-and-refund");
        Assert.Equal(returnBefore.TitleVi, returnAfter.TitleVi);
        Assert.DoesNotContain("SECRET DRAFT", returnAfter.TitleVi);

        // 3. Seller invitation: duplicate active invite rejected (409), revoke blocks acceptance, resend issues new valid token
        var invEmail = $"inv-{Guid.NewGuid():N}@decorex.local";
        var inv1 = await (await owner.PostAsJsonAsync("/api/v1/owner/sellers/invite", new InviteSellerRequest(invEmail, "Seller Invite Test")))
            .Content.ReadFromJsonAsync<InviteSellerResponse>(JsonOpts);
        var dupInv = await owner.PostAsJsonAsync("/api/v1/owner/sellers/invite", new InviteSellerRequest(invEmail, "Dup"));
        Assert.Equal(HttpStatusCode.Conflict, dupInv.StatusCode);

        (await owner.PostAsync($"/api/v1/owner/sellers/invitations/{inv1!.InvitationId}/revoke", null)).EnsureSuccessStatusCode();
        var revokedAccept = await _guest.PostAsJsonAsync("/api/v1/auth/accept-seller-invitation",
            new AcceptSellerInvitationRequest(invEmail, inv1.InvitationToken!, "SellerPass@123"));
        Assert.Equal(HttpStatusCode.BadRequest, revokedAccept.StatusCode);

        var inv2 = await (await owner.PostAsync($"/api/v1/owner/sellers/invitations/{inv1.InvitationId}/resend", null))
            .Content.ReadFromJsonAsync<InviteSellerResponse>(JsonOpts);
        Assert.NotEqual(inv1.InvitationId, inv2!.InvitationId);

        // 4. Dev-fixed PaymentHoldMinutes == 15 + side-effect-free VerifyProviderConnections
        var settings = await _guest.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings", JsonOpts);
        Assert.Equal(15, settings!.PaymentHoldMinutes);
        var verifyProv = await (await seller.PostAsync("/api/v1/store/verify-providers", null))
            .Content.ReadFromJsonAsync<ProviderConnectionStatusDto>(JsonOpts);
        Assert.True(verifyProv!.PaymentReady);
        Assert.True(verifyProv.PaymentIsSimulated);

        // 5. Default address deletion auto-promotes fallback address
        var addr1 = await (await customer.PostAsJsonAsync("/api/v1/addresses",
            new UpsertCustomerAddressRequest("Fallback User", "0901112223", "VN-HN", "VN-HN-001", "10 Trang Tien", IsDefault: false)))
            .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);
        var addr2 = await (await customer.PostAsJsonAsync("/api/v1/addresses",
            new UpsertCustomerAddressRequest("Temp Default", "0901112224", "VN-HCM", "VN-HCM-001", "20 Dong Khoi", IsDefault: true)))
            .Content.ReadFromJsonAsync<CustomerAddressDto>(JsonOpts);
        Assert.True(addr2!.IsDefault);
        (await customer.DeleteAsync($"/api/v1/addresses/{addr2.Id}")).EnsureSuccessStatusCode();

        var remaining = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        Assert.Contains(remaining!, a => a.IsDefault);
        // Clean up extra address
        await customer.DeleteAsync($"/api/v1/addresses/{addr1!.Id}");
    }
}
