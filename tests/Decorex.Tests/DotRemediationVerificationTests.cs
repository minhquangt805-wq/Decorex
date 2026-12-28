using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class DotRemediationVerificationTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public DotRemediationVerificationTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    [Fact]
    public async Task OfficialVietnamLocalityDataset_HasExact34Provinces_3321Wards_ValidParents_NoFakeGhnMappings_And_IsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // 1. Exact official counts: 34 provinces, 3,321 commune-level units (2,599 Xã, 709 Phường, 13 Đặc khu)
        var officialProvinces = await db.LocalityProvinces.Where(p => p.IsOfficial).ToListAsync();
        var officialWards = await db.LocalityWards.Where(w => w.IsOfficial).ToListAsync();

        Assert.Equal(34, officialProvinces.Count);
        Assert.Equal(3321, officialWards.Count);
        Assert.Equal(2599, officialWards.Count(w => w.UnitType == "Xã"));
        Assert.Equal(709, officialWards.Count(w => w.UnitType == "Phường"));
        Assert.Equal(13, officialWards.Count(w => w.UnitType == "Đặc khu"));

        // 2. All official codes are 2-digit / 5-digit strings, unique, and every ward references a valid official province
        var pSet = officialProvinces.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(34, pSet.Count);
        Assert.All(officialProvinces, p => Assert.True(p.Code.Length == 2 && p.Code.All(char.IsDigit)));

        var wSet = officialWards.Select(w => w.Code).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(3321, wSet.Count);
        Assert.All(officialWards, w =>
        {
            Assert.True(w.Code.Length == 5 && w.Code.All(char.IsDigit));
            Assert.Contains(w.ProvinceCode, pSet);
        });

        // 3. ZERO fabricated GHN mappings for official 5-digit ward codes!
        var fakeOfficialGhn = await db.ProviderLocalityMappings.CountAsync(m => wSet.Contains(m.WardCode));
        Assert.Equal(0, fakeOfficialGhn);

        // 4. Re-running SyncVietnamLocalitiesAsync is strictly idempotent
        await CoreBootstrapSeeder.SyncVietnamLocalitiesAsync(db);
        Assert.Equal(34, await db.LocalityProvinces.CountAsync(p => p.IsOfficial));
        Assert.Equal(3321, await db.LocalityWards.CountAsync(w => w.IsOfficial));

        // 5. Public metadata matches official file checksum
        var meta = await _guest.GetFromJsonAsync<LocalityCatalogMetaDto>("/api/v1/localities/meta", JsonOpts);
        Assert.Equal(34, meta!.ProvinceCount);
        Assert.Equal(3321, meta.WardCount);
        Assert.Equal("927e467498a2af2f490fd97cda90f7ccdd4482b8fbd5b18a435b0aef1fa450fa", meta.ChecksumSha256);
    }

    [Fact]
    public async Task OtpAtomicConcurrency_KeyedHmac_FailClosedPolicy_And_EncryptedMfaWithRecoveryCodes()
    {
        var email = $"dot-rem-{Guid.NewGuid():N}@decorex.local";
        var regPolicies = await _guest.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", JsonOpts);
        var accepted = regPolicies!.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList();

        // 1. Fail-closed mandatory policy test: unpublish terms-of-service -> register returns 503 MANDATORY_POLICY_UNAVAILABLE
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tos = await db.PolicyDocuments.FirstAsync(d => d.Slug == "terms-of-service");
            var savedVer = tos.PublishedVersionNumber;
            tos.PublishedVersionNumber = 0;
            await db.SaveChangesAsync();
            try
            {
                var failClosed = await _guest.PostAsJsonAsync("/api/v1/auth/register",
                    new RegisterCustomerRequest(email, "SecurePass@123", "Fail Closed User", "vi", accepted));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, failClosed.StatusCode);
                Assert.Contains("MANDATORY_POLICY_UNAVAILABLE", await failClosed.Content.ReadAsStringAsync());
            }
            finally
            {
                tos.PublishedVersionNumber = savedVer;
                await db.SaveChangesAsync();
            }
        }

        // 2. Register cleanly -> verify OTP stored with salt + keyed HMAC (NOT plain SHA-256!)
        var reg = await (await _guest.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, "SecurePass@123", "Dot Verified User", "vi", accepted)))
            .Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);
        Assert.NotNull(reg!.DevVerificationOtp);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var otpRow = await db.EmailVerificationTokens.OrderByDescending(t => t.CreatedAtUtc).FirstAsync(t => t.Email == email);
            Assert.False(string.IsNullOrWhiteSpace(otpRow.CodeSalt));
            var plainSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reg.DevVerificationOtp!)));
            Assert.NotEqual(plainSha256, otpRow.CodeHash);
        }

        // 3. Atomic single-use OTP concurrency race: 4 parallel verify requests -> EXACTLY 1 succeeds!
        var raceResults = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            _guest.PostAsJsonAsync("/api/v1/auth/verify-email", new VerifyEmailRequest(email, reg.DevVerificationOtp!, false))));
        Assert.Equal(1, raceResults.Count(r => r.StatusCode == HttpStatusCode.OK));

        var okAuth = await raceResults.First(r => r.StatusCode == HttpStatusCode.OK).Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", okAuth!.AccessToken);

        // 4. MFA encryption at rest + pending setup isolation + re-auth + SecurityStamp rotation + single-use recovery code
        var badReauth = await client.PostAsJsonAsync("/api/v1/auth/mfa/setup", new MfaSetupRequest("WrongPassword!"));
        Assert.Equal(HttpStatusCode.Unauthorized, badReauth.StatusCode);

        var setup = await (await client.PostAsJsonAsync("/api/v1/auth/mfa/setup", new MfaSetupRequest("SecurePass@123")))
            .Content.ReadFromJsonAsync<MfaSetupResponse>(JsonOpts);

        var totpCode = TotpHelper.ComputeCode(setup!.SharedSecret, DateTimeOffset.UtcNow);
        var confirm = await (await client.PostAsJsonAsync("/api/v1/auth/mfa/confirm", new MfaConfirmRequest(totpCode)))
            .Content.ReadFromJsonAsync<MfaConfirmResponse>(JsonOpts);
        Assert.Equal(8, confirm!.RecoveryCodes.Count);

        // Verify stored secret in PostgreSQL is encrypted (NOT plaintext Base32)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbUser = await db.Users.FirstAsync(u => u.Email == email);
            Assert.True(dbUser.MfaEnabled);
            Assert.NotEqual(setup.SharedSecret, dbUser.MfaSecretProtected);
            Assert.Null(dbUser.MfaPendingSecretProtected);
        }

        // Old JWT invalidated immediately by SecurityStamp rotation on MFA confirm -> 401!
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        // Login with one-time RecoveryCode succeeds ONCE, then reusing same RecoveryCode fails (401)!
        var oneTimeRecovery = confirm.RecoveryCodes[0];
        var recLogin1 = await _guest.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, "SecurePass@123", false, TotpCode: null, RecoveryCode: oneTimeRecovery));
        recLogin1.EnsureSuccessStatusCode();

        var recLogin2 = await _guest.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, "SecurePass@123", false, TotpCode: null, RecoveryCode: oneTimeRecovery));
        Assert.Equal(HttpStatusCode.Unauthorized, recLogin2.StatusCode);

        // Re-setup while MFA active requires current TOTP code (401 MFA_REAUTH_REQUIRED)
        var recAuth = await recLogin1.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recAuth!.AccessToken);
        var reSetupNoTotp = await client.PostAsJsonAsync("/api/v1/auth/mfa/setup", new MfaSetupRequest("SecurePass@123"));
        Assert.Equal(HttpStatusCode.Unauthorized, reSetupNoTotp.StatusCode);
    }
}
