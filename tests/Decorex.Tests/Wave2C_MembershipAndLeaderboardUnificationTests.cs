using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave2C_MembershipAndLeaderboardUnificationTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Wave2C_MembershipAndLeaderboardUnificationTests(DecorexApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginAsync(string email, string password = DevelopmentDataSeeder.DevPassword)
    {
        var c = _factory.CreateClient();
        var r = await c.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        r.EnsureSuccessStatusCode();
        var auth = (await r.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts))!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (c, auth);
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterAndVerifyCustomerAsync(string emailPrefix, string fullName)
    {
        var client = _factory.CreateClient();
        var reqPolicies = await client.GetFromJsonAsync<List<PolicyDocumentDto>>("/api/v1/policies", JsonOpts);
        var accepted = reqPolicies!.Where(p => p.RequiredForRegistration).Select(p => new AcceptedPolicyInput(p.Slug, p.PublishedVersionNumber)).ToList();
        var email = $"{emailPrefix}_{Guid.NewGuid():N}@decorex.local";

        var reg = await (await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterCustomerRequest(email, "BuyerPass@123", fullName, "vi", accepted)))
            .Content.ReadFromJsonAsync<RegisterCustomerResponse>(JsonOpts);

        var verify = await (await client.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(email, reg!.DevVerificationOtp!)))
            .Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", verify!.AccessToken);
        return (client, verify);
    }

    [Fact]
    public async Task Wave2C_Membership_UsesSignedSpendLedger_ExcludesShippingAndDeposits_ClampsZero_AndPreservesFinalizedSnapshot()
    {
        var (seller, _) = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer, custAuth) = await RegisterAndVerifyCustomerAsync("w2c_member", "Wave2C Member");

        var nowUtc = DateTimeOffset.UtcNow;
        var (curWeekKey, curMonthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(nowUtc);
        var vnNow = nowUtc.ToOffset(TimeSpan.FromHours(7));
        var prevMonthDt = new DateTimeOffset(vnNow.Year, vnNow.Month, 1, 0, 0, 0, TimeSpan.FromHours(7)).AddMonths(-1);
        var prevMonthKey = $"{prevMonthDt.Year:D4}-{prevMonthDt.Month:D2}";

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // 1. Seed a finalized previous-month GOLD snapshot (must remain immutable & provide active tier!)
            db.MembershipSnapshots.Add(new MembershipSnapshot
            {
                CustomerId = custAuth.User.Id,
                YearMonth = prevMonthKey,
                QualifyingNetSpendVnd = 3_500_000,
                TierCode = "GOLD",
                CalculatedAtUtc = prevMonthDt.AddMonths(1).AddMinutes(5).ToUniversalTime()
            });

            // 2. Seed an UNCOMPLETED order with huge paid deposit + huge shipping fee in current month
            //    Must NOT be counted toward membership spend!
            db.Orders.Add(new Order
            {
                OrderNumber = $"W2C-UNCOMP-{Guid.NewGuid():N}"[..20],
                CustomerId = custAuth.User.Id,
                Status = OrderStatus.Confirmed,
                RecipientName = "Wave2C Member",
                RecipientPhone = "0900000001",
                StreetLineSnapshot = "123 Test",
                ProvinceCode = "79",
                WardCode = "26734",
                SubtotalVnd = 4_000_000,
                AgreedShippingFeeVnd = 500_000,
                TotalAmountVnd = 4_500_000,
                PaidAmountVnd = 4_500_000,
                CreatedAtUtc = nowUtc
            });

            // 3. Seed current-month signed SpendLedgerEntries where refund exceeds spend -> MUST clamp to 0 (no negative!)
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = custAuth.User.Id,
                SignedAmountVnd = 300_000,
                PeriodWeekKey = curWeekKey,
                PeriodMonthKey = curMonthKey,
                Reason = "W2C completed order",
                IdempotencyKey = $"w2c-pos1:{Guid.NewGuid():N}",
                OccurredAtUtc = nowUtc.AddMinutes(-10)
            });
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = custAuth.User.Id,
                SignedAmountVnd = -500_000,
                PeriodWeekKey = curWeekKey,
                PeriodMonthKey = curMonthKey,
                Reason = "W2C refund reversal",
                IdempotencyKey = $"w2c-neg1:{Guid.NewGuid():N}",
                OccurredAtUtc = nowUtc.AddMinutes(-5)
            });
            await db.SaveChangesAsync();
        }

        // Verify GET /api/v1/membership/me:
        // - Active tier comes from finalized previous-month snapshot ("GOLD")
        // - Current-month spend is clamped to 0 (NOT -200,000 and NOT 4,500,000 from uncompleted order/shipping!)
        var summary1 = await customer.GetFromJsonAsync<MembershipSummaryDto>("/api/v1/membership/me", JsonOpts);
        Assert.NotNull(summary1);
        Assert.Equal(curMonthKey, summary1!.YearMonth);
        Assert.Equal(0, summary1.QualifyingNetSpendVnd);
        Assert.Equal("GOLD", summary1.CurrentTierCode);

        // Attempt to recalculate the already-finalized previous month -> must NOT overwrite or downgrade GOLD snapshot!
        using (var scope = _factory.Services.CreateScope())
        {
            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await ops.RecalculateMonthlyMembershipSnapshotsAsync(prevMonthKey, CancellationToken.None);

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var snap = db.MembershipSnapshots.Single(s => s.CustomerId == custAuth.User.Id && s.YearMonth == prevMonthKey);
            Assert.Equal("GOLD", snap.TierCode);
            Assert.Equal(3_500_000, snap.QualifyingNetSpendVnd);
        }

        // Now add another +1,000,000 net merchandise ledger entry in current month -> net = 300k - 500k + 1M = 800,000 (still excludes uncompleted order/shipping!)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = custAuth.User.Id,
                SignedAmountVnd = 1_000_000,
                PeriodWeekKey = curWeekKey,
                PeriodMonthKey = curMonthKey,
                Reason = "W2C second completed order",
                IdempotencyKey = $"w2c-pos2:{Guid.NewGuid():N}",
                OccurredAtUtc = nowUtc
            });
            await db.SaveChangesAsync();
        }

        var summary2 = await customer.GetFromJsonAsync<MembershipSummaryDto>("/api/v1/membership/me", JsonOpts);
        Assert.Equal(800_000, summary2!.QualifyingNetSpendVnd);
        Assert.Equal("GOLD", summary2.CurrentTierCode);
    }

    [Fact]
    public async Task Wave2C_LegacyLeaderboardEndpoints_DelegateToCanonicalSpendLedger_WithStrictConsent()
    {
        var (optInClient, optInAuth) = await RegisterAndVerifyCustomerAsync("w2c_optin", "Real OptIn Name");
        var (optOutClient, optOutAuth) = await RegisterAndVerifyCustomerAsync("w2c_optout", "Secret OptOut Name");

        // Opt-in customer sets public consent + custom display name; opt-out stays false
        (await optInClient.PutAsJsonAsync("/api/v1/auth/me",
            new UpdateProfileRequest("Real OptIn Name", "vi", null, null, null, LeaderboardPublicConsent: true, LeaderboardDisplayName: "LenXinhW2C")))
            .EnsureSuccessStatusCode();
        (await optOutClient.PutAsJsonAsync("/api/v1/auth/me",
            new UpdateProfileRequest("Secret OptOut Name", "vi", null, null, null, LeaderboardPublicConsent: false, LeaderboardDisplayName: null)))
            .EnsureSuccessStatusCode();

        var nowUtc = DateTimeOffset.UtcNow;
        var (curWeekKey, curMonthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(nowUtc);

        // Insert ONLY SpendLedgerEntries (NO Orders rows!) with huge distinctive amounts so they top the board
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = optOutAuth.User.Id,
                SignedAmountVnd = 88_000_000,
                PeriodWeekKey = curWeekKey,
                PeriodMonthKey = curMonthKey,
                Reason = "W2C opt-out leader",
                IdempotencyKey = $"w2c-lb-out:{Guid.NewGuid():N}",
                OccurredAtUtc = nowUtc.AddMinutes(-2)
            });
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = optInAuth.User.Id,
                SignedAmountVnd = 77_000_000,
                PeriodWeekKey = curWeekKey,
                PeriodMonthKey = curMonthKey,
                Reason = "W2C opt-in runner-up",
                IdempotencyKey = $"w2c-lb-in:{Guid.NewGuid():N}",
                OccurredAtUtc = nowUtc.AddMinutes(-1)
            });
            await db.SaveChangesAsync();
        }

        var guest = _factory.CreateClient();
        var legacyMonthly = await guest.GetFromJsonAsync<List<LeaderboardEntryDto>>("/api/v1/leaderboard", JsonOpts);
        var legacyWeekly = await guest.GetFromJsonAsync<List<LeaderboardEntryDto>>("/api/v1/leaderboard/weekly", JsonOpts);
        var canonicalMonthly = await guest.GetFromJsonAsync<List<LeaderboardPublicEntryDto>>("/api/v1/leaderboard/v2?period=Monthly", JsonOpts);
        var canonicalWeekly = await guest.GetFromJsonAsync<List<LeaderboardPublicEntryDto>>("/api/v1/leaderboard/v2?period=Weekly", JsonOpts);

        Assert.NotNull(legacyMonthly);
        Assert.NotNull(legacyWeekly);
        Assert.NotNull(canonicalMonthly);
        Assert.NotNull(canonicalWeekly);

        // Legacy monthly & weekly MUST match canonical v2 (including ledger-only customers with zero Orders rows!)
        Assert.Equal(canonicalMonthly!.Count, legacyMonthly!.Count);
        Assert.Equal(canonicalWeekly!.Count, legacyWeekly!.Count);

        // Opt-out leader (#1) must be masked with 0 spend and NEVER leak "Secret OptOut Name"
        Assert.Equal(1, legacyMonthly[0].Rank);
        Assert.DoesNotContain("Secret OptOut Name", legacyMonthly[0].MaskedCustomerName);
        Assert.Equal(0, legacyMonthly[0].QualifyingSpendVnd);

        // Opt-in runner-up (#2) must show custom display name and exact ledger spend on BOTH legacy monthly & weekly
        Assert.Contains(legacyMonthly, e => e.MaskedCustomerName == "LenXinhW2C" && e.QualifyingSpendVnd == 77_000_000);
        Assert.Contains(legacyWeekly, e => e.MaskedCustomerName == "LenXinhW2C" && e.QualifyingSpendVnd == 77_000_000);
    }
}
