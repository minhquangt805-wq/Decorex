using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Cluster7_8_LoyaltyActionCenterTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Cluster7_8_LoyaltyActionCenterTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<HttpClient> LoginAsAsync(string email)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Cluster7_8_DerivedSpendLedger_PeriodEndCutoffGuard_EmptyHeader_ConsentProjection_And_ActionCenterQueue()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);

        var c1 = await customer1.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me", JsonOpts);
        var c2 = await customer2.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me", JsonOpts);
        var c1Addrs = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);

        // Customer1 opts OUT of public leaderboard; Customer2 opts IN with custom display name
        (await customer1.PutAsJsonAsync("/api/v1/auth/me",
            new UpdateProfileRequest(c1!.FullName, c1.PreferredLanguage, LeaderboardPublicConsent: false))).EnsureSuccessStatusCode();
        (await customer2.PutAsJsonAsync("/api/v1/auth/me",
            new UpdateProfileRequest(c2!.FullName, c2.PreferredLanguage, LeaderboardPublicConsent: true, LeaderboardDisplayName: "WoolKing"))).EnsureSuccessStatusCode();

        // 1. Derived spend ledger proof: real order -> dispatch -> confirm receipt -> SpendLedgerEntry derived automatically!
        var order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(c1Addrs![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(prod!.Variants[0].Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var ship = order!.Shipments[0];
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn, null, null, null))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/shipments/{ship.Id}/delivered", null)).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{ship.Id}/cod-collection", new RecordCodCollectionRequest(ship.CodExpectedVnd, "POD-LOYALTY-01"))).EnsureSuccessStatusCode();
        (await customer1.PostAsync($"/api/v1/shipments/{ship.Id}/confirm-receipt", null)).EnsureSuccessStatusCode();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var derived = await db.SpendLedgerEntries.FirstOrDefaultAsync(e => e.OrderId == order.Id);
            Assert.NotNull(derived);
            Assert.Equal(order.SubtotalVnd - order.VoucherDiscountVnd, derived!.SignedAmountVnd);
        }

        // 2. Premature finalization of CURRENT or FUTURE period MUST be rejected (409 PERIOD_NOT_ENDED)!
        var (currentWeekKey, _) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(DateTimeOffset.UtcNow);
        var prematureCurrent = await seller.PostAsJsonAsync("/api/v1/seller/leaderboard/finalize",
            new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, currentWeekKey));
        Assert.Equal(HttpStatusCode.Conflict, prematureCurrent.StatusCode);
        Assert.Contains("PERIOD_NOT_ENDED", await prematureCurrent.Content.ReadAsStringAsync());

        var prematureFuture = await seller.PostAsJsonAsync("/api/v1/seller/leaderboard/finalize",
            new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, "2028-W01"));
        Assert.Equal(HttpStatusCode.Conflict, prematureFuture.StatusCode);

        // 3. Past ENDED empty period creates a true persisted immutable LeaderboardPeriodHeader!
        var emptyPast = await (await seller.PostAsJsonAsync("/api/v1/seller/leaderboard/finalize",
            new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, "2025-W01")))
            .Content.ReadFromJsonAsync<FinalizeLeaderboardPeriodResponse>(JsonOpts);
        Assert.False(emptyPast!.AlreadyFinalized);
        Assert.Equal(0, emptyPast.RankedCustomersCount);
        var emptyPastRepeat = await (await seller.PostAsJsonAsync("/api/v1/seller/leaderboard/finalize",
            new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, "2025-W01")))
            .Content.ReadFromJsonAsync<FinalizeLeaderboardPeriodResponse>(JsonOpts);
        Assert.True(emptyPastRepeat!.AlreadyFinalized);

        // 4. Past ENDED populated period (seeded via verified DB derived ledger rows) proves earliest-attained tie-break,
        //    strict consent projection (opted-out hides name, spend, AND tier!), and idempotent private auto-reward!
        var pastT0 = new DateTimeOffset(2025, 3, 12, 4, 0, 0, TimeSpan.Zero); // 2025-W11 (ended)
        var (pastWeekKey, _) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(pastT0);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SpendLedgerEntries.AddRange(
                new SpendLedgerEntry
                {
                    CustomerId = c1.Id, SignedAmountVnd = 500_000, PeriodWeekKey = pastWeekKey, PeriodMonthKey = "2025-03",
                    Reason = "Historical completed order C1", IdempotencyKey = $"hist-c1-{Guid.NewGuid():N}", OccurredAtUtc = pastT0
                },
                new SpendLedgerEntry
                {
                    CustomerId = c2.Id, SignedAmountVnd = 500_000, PeriodWeekKey = pastWeekKey, PeriodMonthKey = "2025-03",
                    Reason = "Historical completed order C2", IdempotencyKey = $"hist-c2-{Guid.NewGuid():N}", OccurredAtUtc = pastT0.AddMinutes(10)
                });
            await db.SaveChangesAsync();
        }

        var board = await _guest.GetFromJsonAsync<List<LeaderboardPublicEntryDto>>(
            $"/api/v1/leaderboard/v2?period=Weekly&periodKey={pastWeekKey}", JsonOpts);
        Assert.Equal(2, board!.Count);
        Assert.Equal(1, board[0].RankPosition);
        Assert.True(board[0].IsOptedOut);
        Assert.Null(board[0].DisplayName);
        Assert.Null(board[0].ClampedSpendVnd);
        Assert.Null(board[0].TierCode); // Strictly no tier leak for opted-out users!

        Assert.Equal(2, board[1].RankPosition);
        Assert.False(board[1].IsOptedOut);
        Assert.Equal("WoolKing", board[1].DisplayName);
        Assert.Equal(500_000, board[1].ClampedSpendVnd);

        // Revised merchant rule: weekly standings are informational; only monthly #1 earns benefits for the following month.
        var reward = new UpsertLeaderboardRewardRuleRequest(LeaderboardPeriodType.Weekly, RankPosition: 1,
            VoucherDiscountType.FixedVnd, 15_000, null, 200_000, 30, true);
        Assert.Equal(HttpStatusCode.BadRequest,(await seller.PutAsJsonAsync("/api/v1/seller/leaderboard/reward-rules",reward)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await seller.PutAsJsonAsync("/api/v1/seller/leaderboard/reward-rules",reward with{PeriodType=LeaderboardPeriodType.Monthly,RankPosition=2})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await seller.PutAsJsonAsync("/api/v1/seller/leaderboard/reward-rules",reward with{PeriodType=LeaderboardPeriodType.Monthly,ValidDays=365})).StatusCode);
        (await seller.PutAsJsonAsync("/api/v1/seller/leaderboard/reward-rules",reward with{PeriodType=LeaderboardPeriodType.Monthly})).EnsureSuccessStatusCode();
        var fin1 = await (await seller.PostAsJsonAsync("/api/v1/seller/leaderboard/finalize",
            new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, pastWeekKey))).Content.ReadFromJsonAsync<FinalizeLeaderboardPeriodResponse>(JsonOpts);
        Assert.False(fin1!.AlreadyFinalized);Assert.Equal(0,fin1.RewardsGrantedCount);
        var fin2 = await (await seller.PostAsJsonAsync("/api/v1/seller/leaderboard/finalize",
            new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Weekly, pastWeekKey))).Content.ReadFromJsonAsync<FinalizeLeaderboardPeriodResponse>(JsonOpts);
        Assert.True(fin2!.AlreadyFinalized);
        using(var scope=_factory.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var engine=scope.ServiceProvider.GetRequiredService<LoyaltyLeaderboardService>();
            var cutoff=LoyaltyLeaderboardService.GetPeriodEndUtc(LeaderboardPeriodType.Monthly,"2025-03");
            var monthly=await engine.FinalizePeriodAndGrantRewardsAsync(new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Monthly,"2025-03"),default,cutoff.AddDays(1));
            Assert.Equal(1,monthly.RewardsGrantedCount);
            var grant=await db.LeaderboardRewardGrants.SingleAsync(g=>g.PeriodType==LeaderboardPeriodType.Monthly&&g.PeriodKey=="2025-03");
            Assert.Equal(c1.Id,grant.CustomerId);
            var v=await db.Vouchers.SingleAsync(v=>v.Id==grant.VoucherId);
            Assert.True(v.IsPrivate);Assert.Equal(cutoff.ToOffset(TimeSpan.FromHours(7)).AddMonths(1).ToUniversalTime(),v.ExpiresAtUtc);
            var again=await engine.FinalizePeriodAndGrantRewardsAsync(new FinalizeLeaderboardPeriodRequest(LeaderboardPeriodType.Monthly,"2025-03"),default,cutoff.AddDays(2));
            Assert.True(again.AlreadyFinalized);
        }
        var c1Wallet = await customer1.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers/my-wallet", JsonOpts);
        Assert.DoesNotContain(c1Wallet!, v => v.Code.StartsWith("LBW-")||v.Code.StartsWith("LBM-202503"));

        // 5. Actionable Seller Action Center Queue returns real per-resource items
        var queue = await seller.GetFromJsonAsync<List<ActionCenterItemDto>>("/api/v1/seller/action-center/queue", JsonOpts);
        Assert.NotEmpty(queue!);
    }
}
